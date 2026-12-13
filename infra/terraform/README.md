# Terraform — Azure substrate

This configuration provisions the Azure substrate the Helm chart in `../helm/warehouse-control`
would run on: a resource group, an AKS cluster (system-assigned identity, OIDC issuer and
workload identity enabled, Azure AD + Azure RBAC authorization with the static local admin
account disabled, Azure CNI with Azure's network policy, an API server reachable only from
`var.aks_api_server_authorized_ip_ranges`, the Azure Policy add-on, automatic patch upgrades,
diagnostics flowing to Log Analytics), an Azure Container Registry the cluster can pull from
without a shared admin credential, and the `AcrPull` role assignment that connects the two.

A handful of checkov findings are intentionally skipped with an inline `#checkov:skip=` comment
and reason at the resource they apply to — mostly controls that need a Premium ACR sku, a
private cluster's VPN/bastion, a second node pool, or a Key Vault this project has no other use
for. Grep `main.tf` for `checkov:skip` to see all of them and why.

## This has never been applied in this repository

No job, workflow, or session has ever run `terraform apply` against a real Azure
subscription. There is no subscription id, service principal, or state file committed anywhere
in this repo, and none is needed to read, lint, or statically validate this code.

Nothing runs these automatically. Run by hand, these checks prove what they can without an Azure account:

- `terraform fmt -check -recursive` — formatting is canonical.
- `terraform init -backend=false` — the module initializes and the provider resolves.
- `terraform validate` — the configuration is internally consistent (types, references,
  `validation` blocks on every variable).
- `tfsec` — static security scanning of the HCL itself.
- `checkov` — a second, independently-maintained policy scanner, catching anything tfsec's
  ruleset doesn't.

None of those steps touch a real Azure account. They prove this code is well-formed and free of
the misconfigurations each scanner knows about — not that it successfully provisions anything.

## What applying this for real would take

1. An actual Azure subscription, and `az login` (or a service principal) with rights to create
   resource groups, AKS clusters, ACR instances and role assignments in it.
2. A storage account and container for remote state, then:
   ```
   terraform init \
     -backend-config="resource_group_name=<existing rg>" \
     -backend-config="storage_account_name=<existing storage account>" \
     -backend-config="container_name=<existing container>"
   ```
3. `cp terraform.tfvars.example terraform.tfvars`, fill in a real `subscription_id` and any
   other values worth overriding, then `terraform plan` / `terraform apply`.

`terraform.tfvars` and every backend config value are gitignored — see `../../.gitignore`.
