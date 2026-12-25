variable "name_prefix" {
  type        = string
  description = "Globally unique lowercase Azure resource prefix."
  default     = "reciperag-demo"
}

variable "resource_group_name" {
  type        = string
  description = "Resource group to create for the demo environment."
  default     = "rg-reciperag-demo"
}

variable "location" {
  type        = string
  description = "Azure region."
  default     = "eastus"
}

variable "api_image" {
  type        = string
  description = "Published RecipeRag API container image."
}

variable "web_image" {
  type        = string
  description = "Published RecipeRag web container image."
}

variable "openai_api_key" {
  type      = string
  sensitive = true
}

variable "openai_model" {
  type    = string
  default = "gpt-6.2-astra"
}

variable "admin_username" {
  type    = string
  default = "operator"
}

variable "admin_password" {
  type      = string
  sensitive = true
  validation {
    condition     = length(var.admin_password) >= 16
    error_message = "admin_password must contain at least 16 characters."
  }
}

variable "ingestion_api_key" {
  type      = string
  sensitive = true
  validation {
    condition     = length(var.ingestion_api_key) >= 32
    error_message = "ingestion_api_key must contain at least 32 characters."
  }
}

variable "approved_recipe_domains" {
  type        = string
  description = "Comma-separated HTTPS domains allowed for JSON-LD imports."
  default     = ""
}

variable "database_admin_login" {
  type    = string
  default = "recipeadmin"
}

variable "database_admin_password" {
  type      = string
  sensitive = true
  validation {
    condition     = can(regex("^[A-Za-z0-9]{16,}$", var.database_admin_password))
    error_message = "database_admin_password must be at least 16 alphanumeric characters so it is safe in the connection string."
  }
}

variable "database_storage_mb" {
  type    = number
  default = 32768
}

variable "database_sku" {
  type    = string
  default = "B_Standard_B1ms"
}

variable "operator_ip" {
  type        = string
  description = "Optional public IPv4 address allowed to connect directly to PostgreSQL for administration."
  default     = ""
}

variable "log_retention_days" {
  type    = number
  default = 30
}
