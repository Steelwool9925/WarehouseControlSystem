output "resource_group_name" {
  description = "Resource group containing every resource this configuration creates."
  value       = azurerm_resource_group.main.name
}

output "acr_login_server" {
  description = "Registry hostname images would be pushed to and AKS pulls them from."
  value       = azurerm_container_registry.main.login_server
}

output "aks_cluster_name" {
  description = "Name to pass to `az aks get-credentials`."
  value       = azurerm_kubernetes_cluster.main.name
}

output "aks_oidc_issuer_url" {
  description = "Federate workload identity against this issuer for any pod that needs its own Azure credentials."
  value       = azurerm_kubernetes_cluster.main.oidc_issuer_url
}

# Nothing else is exposed: admin_enabled = false on the registry and the system-assigned
# cluster identity mean there is no shared credential this configuration could output in the
# first place, let alone needs to mark sensitive.
