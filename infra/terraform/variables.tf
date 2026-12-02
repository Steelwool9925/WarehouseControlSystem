# Every variable below has a default so `terraform validate` runs in CI with no -var flags and
# no credentials of any kind. The defaults are placeholders, not real identifiers — see
# terraform.tfvars.example and README.md for what a real apply would actually supply.

variable "subscription_id" {
  description = "Azure subscription id the provider authenticates against. Never set this to a real value in a committed file."
  type        = string
  default     = "00000000-0000-0000-0000-000000000000"

  validation {
    condition     = can(regex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", var.subscription_id))
    error_message = "subscription_id must be a well-formed GUID."
  }
}

variable "project_name" {
  description = "Short name used as a prefix for every resource this configuration creates."
  type        = string
  default     = "warehouse-control"

  validation {
    condition     = can(regex("^[a-z][a-z0-9-]{1,22}[a-z0-9]$", var.project_name))
    error_message = "project_name must be 3-24 lowercase alphanumeric characters or hyphens, starting with a letter."
  }
}

variable "environment" {
  description = "Deployment environment name, folded into resource names and tags."
  type        = string
  default     = "dev"

  validation {
    condition     = contains(["dev", "staging", "production"], var.environment)
    error_message = "environment must be one of: dev, staging, production."
  }
}

variable "location" {
  description = "Azure region for every resource."
  type        = string
  default     = "eastus2"

  validation {
    condition     = can(regex("^[a-z0-9]+$", var.location))
    error_message = "location must be an Azure region short name, e.g. \"eastus2\"."
  }
}

variable "aks_node_count" {
  description = "Node count for the AKS default system node pool."
  type        = number
  default     = 2

  validation {
    condition     = var.aks_node_count >= 1 && var.aks_node_count <= 10
    error_message = "aks_node_count must be between 1 and 10."
  }
}

variable "aks_node_vm_size" {
  description = "VM size for the AKS default system node pool."
  type        = string
  default     = "Standard_D2s_v5"
}

variable "aks_kubernetes_version" {
  description = "Kubernetes minor version to pin the AKS control plane and node pool to. Leave null to track whatever AKS currently defaults to."
  type        = string
  default     = null
}

variable "log_retention_days" {
  description = "Retention period for the Log Analytics workspace AKS diagnostics feed."
  type        = number
  default     = 30

  validation {
    condition     = var.log_retention_days >= 30 && var.log_retention_days <= 730
    error_message = "log_retention_days must be between 30 and 730 (Log Analytics' own supported range)."
  }
}

variable "aks_api_server_authorized_ip_ranges" {
  description = "CIDR ranges allowed to reach the AKS API server. The default is a placeholder private range, not a real allowlist — see terraform.tfvars.example and README.md; a real deployment overrides this with its own office/VPN ranges."
  type        = list(string)
  default     = ["10.0.0.0/8"]

  validation {
    condition     = length(var.aks_api_server_authorized_ip_ranges) > 0
    error_message = "aks_api_server_authorized_ip_ranges must not be empty — the API server must be reachable from somewhere."
  }
}

variable "acr_sku" {
  description = "Azure Container Registry SKU."
  type        = string
  default     = "Standard"

  validation {
    condition     = contains(["Basic", "Standard", "Premium"], var.acr_sku)
    error_message = "acr_sku must be one of: Basic, Standard, Premium."
  }
}

variable "tags" {
  description = "Tags applied to every resource this configuration creates."
  type        = map(string)
  default = {
    project = "warehouse-control"
    managed = "terraform"
  }
}
