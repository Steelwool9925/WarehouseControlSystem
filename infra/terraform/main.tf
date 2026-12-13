locals {
  name_prefix = "${var.project_name}-${var.environment}"
  # ACR names must be globally unique and alphanumeric only (no hyphens).
  acr_name = replace("acr${var.project_name}${var.environment}", "-", "")
}

data "azurerm_client_config" "current" {}

resource "azurerm_resource_group" "main" {
  name     = "rg-${local.name_prefix}"
  location = var.location
  tags     = var.tags
}

resource "azurerm_log_analytics_workspace" "main" {
  name                = "log-${local.name_prefix}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  sku                 = "PerGB2018"
  retention_in_days   = var.log_retention_days
  tags                = var.tags
}

resource "azurerm_container_registry" "main" {
  name                = local.acr_name
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  sku                 = var.acr_sku
  # No admin account: AKS authenticates to ACR via the role assignment below, not a shared
  # credential, so there is nothing credential-shaped for this configuration to output.
  admin_enabled = false
  tags          = var.tags

  # The checks below all require Premium sku (dedicated data endpoints, content-trust image
  # quarantine, geo-replication, zone redundancy, a private-networking-only registry) — real
  # hardening for a production registry, but a cost and complexity step up this demo substrate
  # (acr_sku defaults to Standard) doesn't need to take.
  #checkov:skip=CKV_AZURE_237:Dedicated data endpoints require Premium sku; this is a demo registry on the default Standard sku.
  #checkov:skip=CKV_AZURE_166:Image quarantine/content-trust requires Premium sku; out of scope for this demo registry.
  #checkov:skip=CKV_AZURE_167:Untagged-manifest retention policies require Premium sku; out of scope for this demo registry.
  #checkov:skip=CKV_AZURE_233:Zone redundancy requires Premium sku and a zone-supporting region; not justified for a demo registry.
  #checkov:skip=CKV_AZURE_165:Geo-replication requires Premium sku and a second region; this project deploys to a single region.
  #checkov:skip=CKV_AZURE_139:Disabling public networking requires Premium sku plus a private endpoint and the VNet peering to reach it from a build agent or AKS; out of scope here.
  #checkov:skip=CKV_AZURE_164:Trusted/signed images require Premium sku and an image-signing pipeline this project doesn't have.
}

# tfsec's azure-container-limit-authorized-ips check still pattern-matches on the deprecated
# top-level `api_server_authorized_ip_ranges` attribute that azurerm removed; the current
# provider (confirmed against the 5.15.0 docs) only exposes this via the `api_server_access_profile`
# block below, which is in fact set to a restrictive range, so the underlying control is
# satisfied. tfsec reports this resource's whole block as the finding location, so the ignore
# directive has to sit here rather than next to the nested block itself.
#tfsec:ignore:azure-container-limit-authorized-ips
resource "azurerm_kubernetes_cluster" "main" {
  name                = "aks-${local.name_prefix}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  dns_prefix          = local.name_prefix
  kubernetes_version  = var.aks_kubernetes_version

  # OIDC issuer + workload identity, not the older pod-identity add-on, so any workload that
  # later needs Azure credentials (e.g. a pod talking to ACR or Key Vault directly) federates
  # a token instead of handling a client secret.
  oidc_issuer_enabled       = true
  workload_identity_enabled = true

  # Explicit, not relied-on-as-default, matching this file's other deliberate choices: Azure
  # RBAC for Kubernetes authorization, no local (non-AAD) admin account, the API server
  # reachable only from the ranges below, Azure CNI with Azure's own network policy enforcing
  # any NetworkPolicy resources the workload later defines, cluster-wide policy enforcement via
  # the Azure Policy add-on, and automatic patch-level upgrades.
  role_based_access_control_enabled = true
  local_account_disabled            = true
  azure_policy_enabled              = true
  automatic_upgrade_channel         = "patch"

  # Required for local_account_disabled above: Azure only allows disabling the static admin
  # kubeconfig on a cluster where AAD identities (via Azure RBAC) can authenticate instead.
  azure_active_directory_role_based_access_control {
    tenant_id          = data.azurerm_client_config.current.tenant_id
    azure_rbac_enabled = true
  }

  api_server_access_profile {
    authorized_ip_ranges = var.aks_api_server_authorized_ip_ranges
  }

  network_profile {
    network_plugin = "azure"
    network_policy = "azure"
  }

  default_node_pool {
    name       = "system"
    node_count = var.aks_node_count
    vm_size    = var.aks_node_vm_size
    # 50 is the floor a production-sized node needs to host this project's workload plus
    # cluster system pods without crowding; see the max_pods guide linked by CKV_AZURE_168.
    max_pods = 50
  }

  # Manual, not Auto: this cluster's sizing is an explicit variable the way the Helm chart's
  # fixed API replica count is explicit (see ../helm/warehouse-control/templates/NOTES.txt) —
  # not something Azure's node auto-provisioner silently reinterprets.
  node_provisioning_profile {
    mode = "Manual"
  }

  identity {
    type = "SystemAssigned"
  }

  oms_agent {
    log_analytics_workspace_id = azurerm_log_analytics_workspace.main.id
  }

  tags = var.tags

  # A private cluster needs a VPN/bastion this project has no use for outside Azure — out of
  # scope for a demo substrate that's never actually been applied (see README.md).
  #checkov:skip=CKV_AZURE_115:Private cluster requires a VPN/bastion this project doesn't otherwise need.
  # Encryption-at-host is a per-subscription preview feature that must be registered outside
  # Terraform before it can be used; not something `terraform validate` can prove either way.
  #checkov:skip=CKV_AZURE_227:Encryption-at-host requires a subscription-level feature registration outside this configuration's control.
  # Ephemeral OS disk support depends on the chosen VM sku's local cache size — a live-API
  # constraint `terraform validate` can't check — so setting it here risks an apply-time
  # failure this configuration can't catch for itself.
  #checkov:skip=CKV_AZURE_226:Ephemeral OS disk compatibility depends on the VM sku's cache size and can't be verified without a live subscription.
  # The Paid sku's uptime SLA is a cost step up not justified for a demo cluster that's never
  # actually been applied.
  #checkov:skip=CKV_AZURE_170:Paid sku's uptime SLA is a cost increase not justified for a demo cluster.
  # Restricting the system pool to critical add-ons only requires a second, dedicated user node
  # pool to run the actual workload on — this single-pool demo cluster has nowhere else to put it.
  #checkov:skip=CKV_AZURE_232:Requires a separate user node pool this single-node-pool demo cluster doesn't have.
  # This project has no Key Vault and doesn't use the Secrets Store CSI driver at all.
  #checkov:skip=CKV_AZURE_172:No Key Vault or Secrets Store CSI driver usage in this project.
  # A customer-managed disk encryption set needs its own Key Vault and CMK, which this project
  # has no other use for; Azure's platform-managed encryption already covers data at rest.
  #checkov:skip=CKV_AZURE_117:Customer-managed disk encryption needs a Key Vault and CMK this project has no other use for.
}

# Lets the cluster's own kubelet identity pull images from the registry without a shared
# admin credential — the thing azurerm_container_registry.admin_enabled = false deliberately
# doesn't provide.
resource "azurerm_role_assignment" "acr_pull" {
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_kubernetes_cluster.main.kubelet_identity[0].object_id
}
