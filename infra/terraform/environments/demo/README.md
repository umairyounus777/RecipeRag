# Azure demo environment

This environment provisions:

- Azure Container Apps Environment with Log Analytics.
- RecipeRag API and web Container Apps.
- PostgreSQL Flexible Server and the `recipe_rag` database.
- Container App secrets for OpenAI, admin login, ingestion, and database credentials.
- Public HTTPS ingress for the web and API apps.

The API and web images must already be published to a registry accessible by Azure Container Apps.

## Deploy

```powershell
az login
terraform init
Copy-Item terraform.tfvars.example terraform.tfvars
# Edit terraform.tfvars with image names and secrets.
terraform validate
terraform plan -out=tfplan
terraform apply tfplan
terraform output
```

The demo uses public PostgreSQL access with Azure services enabled. For production, use a private network/private endpoint and store Terraform state in an encrypted remote backend. Never commit `terraform.tfvars`, credentials, plan files, or state files.
