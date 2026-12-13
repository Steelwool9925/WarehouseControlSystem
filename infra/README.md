# Infra

Everything under this directory is the platform layer around the app in `backend/` and
`frontend/`. This page is a map of the four subdirectories; each one documents itself in more
depth than is worth repeating here.

## `observability/`

Config for the local telemetry stack that `compose.yaml` wires up: the OTel collector, Prometheus,
Loki, Tempo, and Grafana's datasource/dashboard provisioning. `compose.yaml`'s own header comment
is the authoritative description of what each service does and every port it exposes; see
`../docs/operations.md` for the runbook and the end-to-end verification walkthrough.

## `helm/warehouse-control/`

The Kubernetes chart for the app. `values.yaml` and `templates/api-deployment.yaml` document the
chart's one real asymmetry inline — the API is pinned to a single replica with no autoscaler,
while the UI has both — and `templates/NOTES.txt` restates that to anyone running `helm install`
or `helm upgrade` against a real cluster. It can be installed
against a local `kind` cluster (see `kind/` below); nothing installs it automatically.

## `terraform/`

The Azure substrate (resource group, AKS, ACR, the role assignment connecting them) the chart
above would run on in production. **See `terraform/README.md`** — it's a complete statement of
what this configuration provisions, that it has never been applied, and what applying it for
real would require.

## `kind/`

`cluster.yaml`: a single-node `kind` cluster definition for trying the Helm chart above locally
against real container images. Its own
header comment explains why the port mappings exist even though no ingress controller is
installed against them yet.
