terraform {
  required_version = ">= 1.8.0"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0"
    }
  }
}

provider "azurerm" {
  features {}
}

resource "azurerm_resource_provider_registration" "container_apps" {
  name = "Microsoft.App"
}

resource "azurerm_resource_provider_registration" "postgresql" {
  name = "Microsoft.DBforPostgreSQL"
}

resource "azurerm_resource_group" "this" {
  name     = var.resource_group_name
  location = var.location
}

resource "azurerm_log_analytics_workspace" "this" {
  name                = "${var.name_prefix}-logs"
  location            = azurerm_resource_group.this.location
  resource_group_name = azurerm_resource_group.this.name
  sku                 = "PerGB2018"
  retention_in_days   = var.log_retention_days
}

resource "azurerm_container_app_environment" "this" {
  name                       = "${var.name_prefix}-env"
  location                   = azurerm_resource_group.this.location
  resource_group_name        = azurerm_resource_group.this.name
  log_analytics_workspace_id = azurerm_log_analytics_workspace.this.id

  depends_on = [azurerm_resource_provider_registration.container_apps]
}

resource "azurerm_postgresql_flexible_server" "this" {
  name                          = "${var.name_prefix}-pg"
  resource_group_name           = azurerm_resource_group.this.name
  location                      = azurerm_resource_group.this.location
  version                       = "16"
  administrator_login           = var.database_admin_login
  administrator_password        = var.database_admin_password
  storage_mb                    = var.database_storage_mb
  sku_name                      = var.database_sku
  zone                          = "1"
  public_network_access_enabled = true

  depends_on = [azurerm_resource_provider_registration.postgresql]
}

resource "azurerm_postgresql_flexible_server_database" "recipe_rag" {
  name      = "recipe_rag"
  server_id = azurerm_postgresql_flexible_server.this.id
  charset   = "UTF8"
  collation = "en_US.utf8"
}

resource "azurerm_postgresql_flexible_server_firewall_rule" "azure_services" {
  name             = "allow-azure-services"
  server_id        = azurerm_postgresql_flexible_server.this.id
  start_ip_address = "0.0.0.0"
  end_ip_address   = "0.0.0.0"
}

resource "azurerm_postgresql_flexible_server_firewall_rule" "operator" {
  count            = var.operator_ip == "" ? 0 : 1
  name             = "allow-operator"
  server_id        = azurerm_postgresql_flexible_server.this.id
  start_ip_address = var.operator_ip
  end_ip_address   = var.operator_ip
}

locals {
  database_connection = "Host=${azurerm_postgresql_flexible_server.this.fqdn};Port=5432;Database=recipe_rag;Username=${var.database_admin_login};Password=${var.database_admin_password};SSL Mode=Require"
}

resource "azurerm_container_app" "api" {
  name                         = "${var.name_prefix}-api"
  container_app_environment_id = azurerm_container_app_environment.this.id
  resource_group_name          = azurerm_resource_group.this.name
  revision_mode                = "Single"

  secret {
    name  = "database-connection"
    value = local.database_connection
  }
  secret {
    name  = "openai-api-key"
    value = var.openai_api_key
  }
  secret {
    name  = "admin-password"
    value = var.admin_password
  }
  secret {
    name  = "ingestion-api-key"
    value = var.ingestion_api_key
  }

  template {
    min_replicas = 1
    max_replicas = 2

    container {
      name   = "api"
      image  = var.api_image
      cpu    = 0.5
      memory = "1Gi"

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = "Production"
      }
      env {
        name        = "ConnectionStrings__RecipeDatabase"
        secret_name = "database-connection"
      }
      env {
        name        = "OpenAI__ApiKey"
        secret_name = "openai-api-key"
      }
      env {
        name  = "OpenAI__Model"
        value = var.openai_model
      }
      env {
        name  = "Admin__Username"
        value = var.admin_username
      }
      env {
        name        = "Admin__Password"
        secret_name = "admin-password"
      }
      env {
        name        = "RecipeIngestion__ApiKey"
        secret_name = "ingestion-api-key"
      }
      env {
        name  = "RecipeIngestion__ApprovedDomains"
        value = var.approved_recipe_domains
      }
      env {
        name  = "Cors__AllowedOrigins"
        value = ""
      }
    }
  }

  ingress {
    external_enabled           = true
    target_port                = 8080
    transport                  = "auto"
    allow_insecure_connections = false
    traffic_weight {
      percentage      = 100
      latest_revision = true
    }
  }
}

resource "azurerm_container_app" "web" {
  name                         = "${var.name_prefix}-web"
  container_app_environment_id = azurerm_container_app_environment.this.id
  resource_group_name          = azurerm_resource_group.this.name
  revision_mode                = "Single"

  template {
    min_replicas = 1
    max_replicas = 2

    container {
      name   = "web"
      image  = var.web_image
      cpu    = 0.25
      memory = "0.5Gi"
      env {
        name  = "API_PROXY_URL"
        value = "https://${azurerm_container_app.api.ingress[0].fqdn}"
      }
    }
  }

  ingress {
    external_enabled           = true
    target_port                = 80
    transport                  = "auto"
    allow_insecure_connections = false
    traffic_weight {
      percentage      = 100
      latest_revision = true
    }
  }
}
