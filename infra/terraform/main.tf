locals {
  name_prefix = "${var.project_name}-${var.environment}"
  # ACR names must be globally unique and alphanumeric only (no hyphens).
  acr_name = replace("acr${var.project_name}${var.environment}", "-", "")
}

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
}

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

  default_node_pool {
    name       = "system"
    node_count = var.aks_node_count
    vm_size    = var.aks_node_vm_size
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
}

# Lets the cluster's own kubelet identity pull images from the registry without a shared
# admin credential — the thing azurerm_container_registry.admin_enabled = false deliberately
# doesn't provide.
resource "azurerm_role_assignment" "acr_pull" {
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_kubernetes_cluster.main.kubelet_identity[0].object_id
}
