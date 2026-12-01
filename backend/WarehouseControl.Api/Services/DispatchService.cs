using System.Diagnostics;
using WarehouseControl.Api.Domain;
using WarehouseControl.Api.Observability;
using WarehouseControl.Api.State;

namespace WarehouseControl.Api.Services;

/// <summary>
/// Turns orders into pick tasks and assigns pending tasks to the nearest eligible robot.
/// </summary>
public sealed class DispatchService(
    WarehouseState state,
    WarehouseMetrics metrics,
    ILogger<DispatchService> logger)
{
    /// <summary>
    /// Robots below this battery percent are never assigned a new task, and route home to
    /// <see cref="RobotStatus.Charging"/> instead of <see cref="RobotStatus.ReturningToStation"/>
    /// once their current task completes.
    /// </summary>
    public const double LowBatteryThreshold = 20;

    // RunDispatchCycle is a check-then-act over shared ConcurrentDictionary-backed state: it
    // reads which robots are Idle, then mutates the chosen ones. That read-then-write isn't
    // atomic on its own, and this service is a singleton the background tick calls every second
    // while a future POST /api/dispatch/run endpoint can call it concurrently from a request
    // thread — without this lock, two overlapping calls could both pick the same "Idle" robot
    // before either writes MovingToPick, double-assigning it. Serializing the whole cycle is
    // cheap at this fleet size and removes the race entirely.
    private readonly Lock _dispatchLock = new();

    /// <summary>
    /// Validates every SKU exists in inventory, then creates the order and one pending pick
    /// task per line item. No side effects on validation failure.
    /// </summary>
    public CreateOrderResult CreateOrder(string? customerReference, IReadOnlyList<string>? skus)
    {
        // A child of whichever request span is in flight, so a trace shows order acceptance as
        // its own named step carrying the order id, rather than as an opaque stretch of handler
        // time. Null — and free — when nothing is listening for traces.
        using var activity = WarehouseTelemetry.Source.StartActivity(
            WarehouseTelemetry.CreateOrderActivity);

        // skus arrives from JSON request binding, where a missing or explicit-null "skus"
        // property deserializes to a null list, not an empty one — a client's malformed
        // request must produce a clean 400 here, not an unhandled NullReferenceException.
        if (skus is null || skus.Count == 0)
        {
            return Reject(
                activity, WarehouseMetrics.ReasonNoSkus, "An order needs at least one SKU.");
        }

        foreach (var sku in skus)
        {
            if (string.IsNullOrWhiteSpace(sku))
            {
                return Reject(
                    activity, WarehouseMetrics.ReasonBlankSku, "SKUs cannot be null or blank.");
            }

            if (!state.Inventory.ContainsKey(sku))
            {
                return Reject(
                    activity, WarehouseMetrics.ReasonUnknownSku, $"Unknown SKU: '{sku}'.");
            }
        }

        var now = DateTimeOffset.UtcNow;
        var order = new Order
        {
            Id = Guid.NewGuid(),
            CustomerReference = customerReference,
            LineItemSkus = new List<string>(skus),
            CreatedAt = now,
        };
        state.Orders[order.Id] = order;

        foreach (var sku in skus)
        {
            // Inventory lookup already proven to succeed above; ContainsKey and this
            // TryGetValue share the same OrdinalIgnoreCase-keyed dictionary.
            state.Inventory.TryGetValue(sku, out var location);
            var task = new PickTask
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                Sku = sku,
                TargetLocation = location!.Position,
                CreatedAt = now,
            };
            state.Tasks[task.Id] = task;
        }

        metrics.RecordOrderCreated();
        activity?.SetTag("warehouse.order.id", order.Id);
        activity?.SetTag("warehouse.order.line_items", skus.Count);

        // Structured parameters, not an interpolated sentence: the log pipeline keeps OrderId
        // and LineItems as queryable fields, and the record carries the current trace id, which
        // is what makes a trace in Tempo one click from its own log lines in Loki.
        logger.LogInformation(
            "Order {OrderId} accepted for {CustomerReference} with {LineItems} line item(s)",
            order.Id,
            customerReference ?? "(none)",
            skus.Count);

        return CreateOrderResult.Success(order);
    }

    /// <summary>
    /// Records a refused order on every signal at once — the rejection counter by reason, an
    /// error status on the span, and a log line — then returns the failure the caller turns into
    /// a 400. One place, so a new validation rule cannot be added with the counter forgotten.
    /// </summary>
    private CreateOrderResult Reject(Activity? activity, string reason, string message)
    {
        metrics.RecordOrderRejected(reason);
        activity?.SetStatus(ActivityStatusCode.Error, message);
        logger.LogInformation("Order rejected ({Reason}): {Message}", reason, message);

        return CreateOrderResult.Failure(message);
    }

    /// <summary>
    /// Assigns each pending task (oldest first, ties broken by task Id for full determinism) to
    /// the nearest idle, sufficiently-charged robot. Returns the number of tasks assigned.
    /// </summary>
    public int RunDispatchCycle()
    {
        lock (_dispatchLock)
        {
            var pendingTasks = new List<PickTask>();
            foreach (var task in state.Tasks.Values)
            {
                if (task.Status == PickTaskStatus.Pending)
                {
                    pendingTasks.Add(task);
                }
            }

            if (pendingTasks.Count == 0)
            {
                return 0;
            }

            // Started only once there is work to place. The simulation calls this every second
            // forever, so an unconditional span would bury the interesting traces under
            // thousands of identical empty ones; this way the trace list reads as a record of
            // dispatch decisions. From the POST /api/dispatch/run endpoint it lands as a child
            // of that request instead of as a root span.
            using var activity = WarehouseTelemetry.Source.StartActivity(
                WarehouseTelemetry.DispatchCycleActivity);

            // Secondary sort key (task Id) matters once an order has enough line items that
            // List<T>.Sort's introsort stops being stable (its insertion-sort fallback only
            // holds for small partitions) — every task from one CreateOrder call shares the
            // same CreatedAt, so without this, tie order isn't guaranteed reproducible.
            pendingTasks.Sort(static (a, b) =>
            {
                var byCreatedAt = a.CreatedAt.CompareTo(b.CreatedAt);
                return byCreatedAt != 0 ? byCreatedAt : a.Id.CompareTo(b.Id);
            });

            var assignedCount = 0;

            foreach (var task in pendingTasks)
            {
                var best = FindNearestEligibleRobot(task);
                if (best is null)
                {
                    // Counted, because this is the state worth alerting on: work is waiting and
                    // the fleet cannot take it — every robot busy, or below the low-battery
                    // threshold. Nothing else about it is observable from outside, since the
                    // task simply stays Pending and no other counter moves.
                    metrics.RecordUnassignableTask();
                    continue;
                }

                task.Status = PickTaskStatus.Assigned;
                task.AssignedRobotId = best.Id;
                task.AssignedAt = DateTimeOffset.UtcNow;

                // Flips best to non-Idle immediately, so the next iteration's
                // FindNearestEligibleRobot call naturally excludes it — no separate
                // already-claimed tracking needed.
                best.Status = RobotStatus.MovingToPick;
                best.CurrentTaskId = task.Id;
                assignedCount++;
                metrics.RecordAssignment(best.Name);

                if (state.Orders.TryGetValue(task.OrderId, out var order) &&
                    order.Status == OrderStatus.Pending)
                {
                    order.Status = OrderStatus.InProgress;
                }
            }

            activity?.SetTag("warehouse.dispatch.pending_tasks", pendingTasks.Count);
            activity?.SetTag("warehouse.dispatch.assignments", assignedCount);

            if (assignedCount > 0)
            {
                logger.LogInformation(
                    "Dispatch assigned {Assigned} of {Pending} pending pick task(s)",
                    assignedCount,
                    pendingTasks.Count);
            }

            return assignedCount;
        }
    }

    private Robot? FindNearestEligibleRobot(PickTask task)
    {
        Robot? best = null;
        var bestDistance = int.MaxValue;

        foreach (var robot in state.Robots.Values)
        {
            if (robot.Status != RobotStatus.Idle || robot.BatteryPercent < LowBatteryThreshold)
            {
                continue;
            }

            var distance = robot.Position.ManhattanDistanceTo(task.TargetLocation);

            // Ties broken by robot Id for a deterministic, reproducible assignment.
            if (distance < bestDistance ||
                (distance == bestDistance && best is not null && robot.Id.CompareTo(best.Id) < 0))
            {
                best = robot;
                bestDistance = distance;
            }
        }

        return best;
    }
}

public sealed record CreateOrderResult(bool IsSuccess, Order? Order, string? Error)
{
    public static CreateOrderResult Success(Order order) => new(true, order, null);

    public static CreateOrderResult Failure(string error) => new(false, null, error);
}
