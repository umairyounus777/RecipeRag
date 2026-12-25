# Continental Recipe RAG Assistant

Incremental ASP.NET Core + Angular monorepo for a recipe RAG proof of concept.

## Phase 3 status - Wikibooks recipe search and reviewed imports

- The local catalog uses PostgreSQL and pgvector; local recipes can be browsed and searched.
- `POST /api/v1/recipes/search` implements the two-step search flow: the backend asks the configured LLM for schema-constrained JSON parameters, validates and normalizes them, then calls the fixed English Wikibooks MediaWiki endpoint and fetches the matching revision content. The user request never supplies a URL or arbitrary MediaWiki parameter.
- Search result count is limited to 1-20 and each fetched wikitext page is capped at 100 KB. The endpoint is rate-limited to 20 requests per client IP per minute.
- The UI displays matching Wikibooks page titles and snippets. `POST /api/v1/ingestion/import-wikibooks` accepts a Wikibooks page ID, fetches the page server-side, parses common recipe sections, deduplicates it, and creates a `NeedsReview` import. The UI exposes this as `Send to review` after entering the ingestion key; it never sends wikitext from the browser.
- The UI also includes a protected review queue where an operator can inspect ingredients and instructions, open the source, and approve or reject pending imports.
- Operator actions use an HTTP-only, SameSite cookie session. Configure `ADMIN_USERNAME` and `ADMIN_PASSWORD` for the UI login. The ingestion API key remains available for trusted machine-to-machine imports.
- `POST /api/v1/ingestion/import` separately accepts supplied Schema.org Recipe JSON-LD. It does not fetch URLs. Imports require an HTTPS source URL on the configured allowlist and an API key, are deduplicated, and enter `NeedsReview` status.
- `GET /api/v1/ingestion/review` lists pending imports. `POST /api/v1/ingestion/review/{id}/approve` publishes one; `/reject` rejects it. Send `X-Recipe-Ingestion-Key` for those ingestion/review endpoints.
- Public recipe listing, detail, and local catalog chat only include `Published` recipes. The legacy grounded catalog chat endpoint remains at `POST /api/v1/chat`.
- The local embedding provider is a deterministic keyword-oriented stand-in, not a semantic language-model embedding.

## Prerequisites

Install the .NET SDK matching `global.json`, Docker Desktop, and Node.js.

## Run the local services

The Wikibooks search endpoint needs an OpenAI API key. Keep it server-side and do not put it in Angular code or commit it. In PowerShell, set it before starting Compose:

```powershell
$env:OPENAI_API_KEY = "your-private-openai-api-key"
$env:OPENAI_MODEL = "gpt-6.2-astra"
$env:POSTGRES_PASSWORD = "replace-with-a-private-database-password"
$env:ADMIN_USERNAME = "operator"
$env:ADMIN_PASSWORD = "replace-with-a-long-random-password"
docker compose up --build
```

Open the app at http://localhost:4200. The web container proxies `/api/*` and `/health` to the API service, so the browser uses one same-origin URL in local Docker and production deployments. The API is also available directly at http://localhost:8080, and PostgreSQL listens on port `5432`.

To stop the services, press `Ctrl+C`, or run `docker compose down` from the repository root. PostgreSQL data is stored in the named `recipe-rag-postgres-data` volume and survives normal Compose restarts. Back it up before production use.

For a production deployment, set `CORS_ALLOWED_ORIGINS` to the exact browser origins that are allowed to call the API directly. The Docker web proxy uses same-origin requests and does not require CORS for normal browser traffic.

Example request to test the API directly:

```powershell
Invoke-RestMethod -Method Post -Uri "http://localhost:8080/api/v1/recipes/search" -ContentType "application/json" -Body '{"query":"Find me a chicken biryani recipe"}'
```

## Enable the optional JSON-LD review import endpoint

Set an approved domain list and a separate private ingestion API key before starting Compose. These values apply to machine-to-machine `/api/v1/ingestion/*` calls; browser operator actions use the admin login session. The Wikibooks search endpoint uses the fixed host in backend code.

```powershell
$env:RECIPE_INGESTION_APPROVED_DOMAINS = "recipes.example.com"
$env:RECIPE_INGESTION_API_KEY = "replace-with-a-long-random-secret"
docker compose up --build
```

Submit supplied JSON-LD with `POST /api/v1/ingestion/import`, `Content-Type: application/json`, and `X-Recipe-Ingestion-Key`. The request body is `{ "sourceUrl": "https://recipes.example.com/dish", "sourceName": "Example Recipes", "licenseInfo": "...", "jsonLd": "{...}" }`. Review imports before approving them into local search and chat.

Wikibooks content is generally licensed under CC BY-SA 4.0, with possible page-level exceptions. Preserve attribution, source links, and applicable license details for any recipe content reused. See the [Wikibooks copyright policy](https://en.wikibooks.org/wiki/Wikibooks:Copyrights).

## Manual verification

1. Start the services with Docker Compose and open http://localhost:4200.
2. Search for a dish such as `chicken biryani`; confirm the page list includes Wikibooks source links.
3. Call `POST /api/v1/recipes/search` with an unclear request and confirm the response asks a clarifying question without making the Wikibooks search call.
4. Open http://localhost:8080/api/v1/recipes to verify the local catalog remains available.

## Automated verification

Run the backend unit tests from the repository root:

```powershell
dotnet test tests/RecipeRag.Api.Tests/RecipeRag.Api.Tests.csproj
```

The test suite covers Wikibooks recipe parsing, malformed and oversized content rejection, recipe validation, and unsafe source URL rejection.

The repository also includes [`.github/workflows/ci.yml`](./.github/workflows/ci.yml), which runs the backend tests, Angular production build, and Terraform provider/configuration validation on pushes to `main` and pull requests.

Azure deployment scaffolding is in [`infra/terraform/environments/demo`](./infra/terraform/environments/demo). It provisions Container Apps, managed PostgreSQL, Log Analytics, secrets, and public web/API ingress. Supply container image names and secrets through a local, uncommitted `terraform.tfvars` file.
