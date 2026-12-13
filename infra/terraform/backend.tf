# Partial backend: every value below is supplied at `terraform init -backend-config=...` time
# (or via a gitignored backend.hcl), never committed. Nothing here runs init with a real backend —
# validation uses `-backend=false` — so this block exists only to document the intended
# remote-state story for whoever applies this for real.
terraform {
  backend "azurerm" {
    # resource_group_name  = "<set at init>"
    # storage_account_name = "<set at init>"
    # container_name       = "<set at init>"
    # key                  = "warehouse-control.tfstate"
  }
}
