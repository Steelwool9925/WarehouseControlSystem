# Pinned so `terraform init`/`validate` in CI, and anyone applying this by hand later,
# resolve the exact same provider behavior this code was written against.
terraform {
  required_version = ">= 1.13.0, < 2.0.0"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.15"
    }
  }
}
