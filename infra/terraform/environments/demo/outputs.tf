output "web_url" {
  value       = "https://${azurerm_container_app.web.ingress[0].fqdn}"
  description = "Public RecipeRag web URL."
}

output "api_url" {
  value       = "https://${azurerm_container_app.api.ingress[0].fqdn}"
  description = "Public RecipeRag API URL."
}

output "database_host" {
  value       = azurerm_postgresql_flexible_server.this.fqdn
  description = "Managed PostgreSQL hostname."
}

output "log_analytics_workspace_id" {
  value       = azurerm_log_analytics_workspace.this.id
  description = "Log Analytics workspace resource ID."
}
