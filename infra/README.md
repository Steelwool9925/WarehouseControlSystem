# Infra

Platform-engineering layer for the warehouse control system: the Helm chart that runs the
workload, the `kind` cluster config used to prove it, and the local observability stack (see
`observability/README.md` if present, or `docker-compose.observability.yaml` at the repo root).

## Helm chart — `helm/warehouse-control`

Installs both the API and web Deployments/Services, a ConfigMap wiring the web container's
`API_UPSTREAM` to the in-cluster API Service name, an optional Ingress, and an HPA on the web
Deployment only. The API runs as a single replica with `strategy: Recreate` and no HPA —
`WarehouseState` is an in-memory singleton, so a second replica would tick its own simulation and
serve different data. See `templates/NOTES.txt` for the same note where an operator sees it after
`helm install`.

```sh
helm lint helm/warehouse-control
helm template warehouse-control helm/warehouse-control -f helm/warehouse-control/ci/kind-values.yaml \
  --set api.image.digest=<sha256:...> --set web.image.digest=<sha256:...>
```

### Local verification status

The chart is schema/template-validated locally — `helm lint` and `helm template` both pass
cleanly against `ci/kind-values.yaml` with real image digests substituted, and the rendered
manifests were inspected by hand. A live local `kind create cluster` run was attempted twice on
this machine and failed both times before the API server came up (once on a kubeadm
rate-limiter timeout, once on a plain connection-refused against the API server port) — this
looks like host-local `kind`/Docker Desktop instability rather than a chart problem, since the
chart's own templates render and lint correctly. **A real install, `helm test`, and an
in-cluster request through the nginx proxy are proven for real in CI instead**, by the `helm`
job in `.github/workflows/infra.yml`, which stands up an ephemeral `kind` cluster on every push.
Do not take "verified" here to mean a local cluster run was observed working — it was not; CI is
the actual proof.

## `kind/cluster.yaml`

Single control-plane node config used both locally and in CI. `extraPortMappings` reserve
80→8081 and 443→8443 ("ingress-ready") even though no ingress controller is installed in this
cluster — the chart's `Ingress` template stays off (`ingress.enabled: false` in
`ci/kind-values.yaml`) since nginx itself already proxies `/api/` inside the web container.
