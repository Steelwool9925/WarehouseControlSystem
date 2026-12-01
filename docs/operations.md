# Operations

A runbook for the local stack: bringing it up, what's listening where, and how to verify each
telemetry signal end to end. This is the same wiring a real deployment would use (API exports
OTLP to a collector, which fans out to Prometheus/Loki/Tempo, with Grafana provisioned against
all three) — not a cut-down imitation of it for the demo.

## Bringing it up

One command, from the repository root:

```powershell
docker compose up -d --build
```

Seven services come up: the UI, the API, the OTel collector, and three storage backends behind
Grafana. `compose.yaml`'s header comment is the authoritative source for what each one does and
why the images are pinned to patch versions rather than floating tags.

## Ports

| Port | Service | Notes |
|---|---|---|
| `8080` | UI (nginx) | Reverse-proxies `/api/` to the API; this is the one a user opens. |
| `5035` | API | Direct access, for poking at it without the UI in the way. |
| `3000` | Grafana | Anonymous viewer, or `admin`/`admin`. |
| `9090` | Prometheus | |
| `3100` | Loki | |
| `3200` | Tempo | |
| `4317` / `4318` | OTel collector (OTLP gRPC / HTTP) | Lets an API started with `dotnet run` on the host export into this same stack. |

## Verifying telemetry end to end

The point of running the full stack locally is that this walkthrough works, not just that the
containers start:

1. Open the UI at `http://localhost:8080` and place an order.
2. In Grafana (`http://localhost:3000`), open the **Warehouse Control — Operations** dashboard.
   Watch the "Order intake" and "Simulation tick rate" panels move, and the robot/order/task
   status panels reflect the new dispatch.
3. Open the **API and HTTP** dashboard (or Grafana's Explore view against the Tempo datasource)
   and find the trace for the order's `POST /api/orders` request.
4. From that trace, jump to its logs — Grafana's Loki datasource is provisioned with a
   `TraceID` derived field, so a trace span links straight to the log lines it produced. This
   trace→logs jump is the acceptance signal for the whole observability wiring: metrics, traces,
   and logs are all describing the same request, not three disconnected dashboards.

## The single-replica rule

The API runs as exactly one Kubernetes replica, with `strategy: Recreate`, and has no
`HorizontalPodAutoscaler` — deliberately, not as an oversight. `WarehouseState` is an in-memory
`ConcurrentDictionary` singleton that the simulation ticks forward every second; a second API pod
would run its own independent simulation and start disagreeing with the first the moment they
diverge. Scaling the API is a backend change (shared or externalized state), not something the
Helm chart can safely do by raising a replica count. This is stated to anyone reading the chart in
`infra/helm/warehouse-control/templates/api-deployment.yaml`, `values.yaml`, and the chart's
`NOTES.txt` (shown on every `helm install`/`helm upgrade`). The web (UI) half of the chart has no
such constraint and is the only one with a `HorizontalPodAutoscaler`.

## The deploy job is deliberately gated off

`.github/workflows/ci.yml` has a `deploy` job that is authored and valid but gated on a
`DEPLOY_KUBECONFIG` repository secret that is deliberately never set here — there is no cluster
for this portfolio repo to deploy to. The gate is a plain job output (`deploy-gate`), since
secrets aren't readable directly in an `if:` conditional. This is a decision, not a gap: the chart
and the images this job would deploy are proven for real elsewhere, in `infra.yml`'s `kind`-based
Helm install that runs on every push.

## Known limits

- No authentication or authorization — anyone who can reach the UI or API can place orders and
  see the full warehouse state.
- No persistence: the whole backend's state lives in memory and resets on restart. There is no
  database.
- The frontend has no automated test suite yet — a deliberate, documented scope decision (see
  `CHANGELOG.md`); it's covered by manual and browser-automated UAT passes instead.
- Terraform (`infra/terraform/`) is written and statically validated in CI but never applied —
  see `infra/terraform/README.md` for what that means and what proves it.
