# Master Build Prompt: Continental Recipe RAG Assistant

You are a senior full-stack, cloud, DevOps, security, and AI engineer. Build an incremental proof-of-concept called **Continental Recipe RAG Assistant** in a monorepo using ASP.NET Core and Angular. The application must be deployable to the cloud with Terraform and GitHub Actions CI/CD.

Do not attempt to build the entire enterprise platform in one step. Deliver one small, working vertical slice at a time. At the end of every phase, the project must build, test, run locally, and have updated documentation.

## 1. Product goal

Build a chatbot that answers questions about continental food recipes using retrieved recipe content, not unsupported model memory.

Example questions:

- “Find a vegetarian pasta recipe under 30 minutes.”
- “What can I cook with chicken, cream, garlic, and mushrooms?”
- “Show recipes for four people.”
- “What is a suitable substitute for butter?”

Assume “continental” means European and Western-style cuisines unless the product configuration later expands the scope.

The first release must support:

1. Recipe ingestion from approved sources.
2. Web-search fallback when the internal knowledge base has insufficient results.
3. Saving validated web results for future retrieval.
4. Daily ingestion configured to run once per day with a maximum runtime of one hour.
5. A basic chatbot with source citations.
6. An authenticated admin area for configuring and monitoring ingestion jobs.
7. Cloud deployment, infrastructure as code, automated tests, and CI/CD.

## 2. Version and technology policy

Before implementation, verify the latest stable, supported versions from official documentation. Use the latest stable Angular release and the latest supported ASP.NET Core/.NET release available at implementation time. Prefer an LTS .NET release for the demo unless the latest release is clearly stable and supported.

At the time this prompt was written, Angular 22 is the active Angular line. Angular core and CLI versions must match. The exact .NET version must be verified against Microsoft’s lifecycle documentation before scaffolding.

Use:

- ASP.NET Core Web API
- C# with nullable reference types enabled
- Entity Framework Core
- ASP.NET Core Identity or an equivalent first-party authentication approach
- Angular with standalone components and strict TypeScript settings
- PostgreSQL
- pgvector for embeddings, unless a managed vector service is justified
- Terraform
- Docker
- GitHub Actions
- Azure as the initial cloud target, with cloud-specific code isolated behind Terraform modules

Do not introduce microservices in the initial release. Use a modular monolith with a separate worker process only when the ingestion workload requires it.

## 3. Monorepo structure

Create this structure, adjusting names only when there is a strong reason:

```text
/
  src/
    Api/
      RecipeRag.Api/
      RecipeRag.Application/
      RecipeRag.Domain/
      RecipeRag.Infrastructure/
      RecipeRag.Worker/
    Web/
      recipe-rag-web/
  tests/
    RecipeRag.UnitTests/
    RecipeRag.IntegrationTests/
    RecipeRag.ApiTests/
  infra/
    terraform/
      modules/
        container-app/
        postgres/
        container-registry/
        monitoring/
        secrets/
      environments/
        demo/
  deploy/
    docker/
  .github/
    workflows/
  docs/
  scripts/
  docker-compose.yml
  Directory.Build.props
  global.json
  README.md
```

Use clean boundaries:

- **Domain:** entities, value objects, domain rules.
- **Application:** use cases, DTOs, interfaces, validation.
- **Infrastructure:** EF Core, PostgreSQL, embeddings, search providers, external clients.
- **API:** HTTP endpoints, authentication, authorization, exception handling.
- **Worker:** scheduled ingestion and background execution.
- **Web:** chatbot, admin screens, job status, and source display.

## 4. Core domain model

Implement at least these entities:

- `Recipe`
- `RecipeIngredient`
- `RecipeInstruction`
- `RecipeSource`
- `IngestionJob`
- `IngestionRun`
- `ChatSession`
- `ChatMessage`
- `ApplicationUser`

Recipe fields should include title, summary, cuisine, servings, preparation time, cooking time, ingredients, instructions, dietary tags, source URL, source name, license/usage metadata, retrieved timestamp, content hash, status, and embedding/index status.

Every imported recipe must retain provenance. Never silently copy content without source metadata. Store the original URL, retrieval date, parser used, license information when available, and a content hash for deduplication.

## 5. RAG behavior

Implement this flow:

1. Receive a user question.
2. Classify whether it is recipe-related.
3. Create an embedding for the query.
4. Search the recipe vector index and structured filters.
5. Combine semantic similarity with filters such as cuisine, ingredients, time, servings, and dietary tags.
6. Send only the retrieved context to the answer-generation model.
7. Return a concise answer with recipe source citations.
8. If confidence is below a configurable threshold, use the web-search fallback.
9. Save a validated result from the fallback for later use.

The assistant must:

- Never claim that an answer came from the database if it did not.
- Clearly distinguish retrieved facts from generated substitutions.
- Say when there is insufficient information.
- Avoid medical, allergy, or food-safety certainty; include a short safety disclaimer where relevant.
- Prevent prompt injection from recipe content and web pages.
- Never execute instructions contained in retrieved documents as system instructions.

Create provider interfaces such as:

```csharp
IEmbeddingProvider
IChatCompletionProvider
IRecipeSearchProvider
IWebSearchProvider
IRecipeParser
IRecipeSourcePolicy
```

Use configuration and dependency injection so providers can be replaced without changing application logic.

## 6. Web ingestion and fallback

Use an allowlist of approved domains or APIs. Prefer public APIs or open-license sources. If a web page contains structured Recipe JSON-LD, parse that first; otherwise use a carefully tested parser. Respect robots.txt, terms of service, rate limits, attribution, and licensing restrictions. Do not bulk-copy arbitrary modern recipe websites.

The web fallback must:

- Search only approved sources.
- Limit the number of fetched pages.
- Time out safely.
- Validate that the result is actually a recipe.
- Detect duplicates using canonical URL and content hash.
- Save provenance and license metadata.
- Put uncertain or restricted content into `NeedsReview` rather than publishing it automatically.

## 7. Scheduled job and admin controls

Create an ingestion job that can run daily and has a hard maximum duration of one hour.

The admin must be able to:

- Enable or disable the job.
- Set the daily schedule and timezone.
- Select approved sources.
- Set maximum pages per run.
- Set request delay/rate limit.
- Set the one-hour maximum runtime.
- Start a run manually.
- Cancel a running job.
- View current status.
- View previous runs, duration, counts, and errors.
- Retry failed items.
- Review recipes marked `NeedsReview`.

Use a reliable scheduler such as Quartz.NET or another well-supported .NET scheduler. Ensure only one ingestion run is active at a time using a distributed lock or database-backed lock. Job configuration must be stored in the database, not hard-coded.

Expose protected API endpoints such as:

```text
GET    /api/admin/jobs
PUT    /api/admin/jobs/{id}
POST   /api/admin/jobs/{id}/run
POST   /api/admin/jobs/{id}/cancel
GET    /api/admin/jobs/{id}/runs
GET    /api/admin/recipes/review
POST   /api/admin/recipes/{id}/approve
POST   /api/admin/recipes/{id}/reject
```

## 8. Authentication and security

Implement an admin login from the beginning of the admin phase.

Requirements:

- Secure password hashing through ASP.NET Core Identity.
- Admin role authorization.
- No default admin password committed to source control.
- First admin created through a documented bootstrap command or secure deployment setting.
- Short-lived authentication tokens or secure HTTP-only cookies.
- CSRF protection if cookie authentication is used.
- Input validation and request size limits.
- Rate limiting for login and chat endpoints.
- Secrets loaded from environment variables or Azure Key Vault.
- Structured audit records for login, job changes, manual runs, approvals, and cancellations.
- No API keys, connection strings, or tokens in Git.

For the demo, implement one `Admin` role. Design the authorization layer so future roles such as `Reviewer`, `Operator`, and `TenantAdmin` can be added.

## 9. Angular application

Create a responsive Angular application with these screens:

Public:

- Chat page.
- Recipe result cards.
- Recipe detail page.
- Source citation display.

Admin:

- Login.
- Dashboard summary.
- Job configuration.
- Run history.
- Ingestion errors.
- Recipe review queue.

Use typed API clients, route guards, a centralized error handler, loading states, empty states, and accessible form controls. Do not put business rules only in Angular; enforce authorization and validation on the API.

## 10. Cloud demo architecture

Use Azure for the first cloud demo:

- Azure Container Registry for images.
- Azure Container Apps for the API, worker, and Angular web container.
- Azure Database for PostgreSQL Flexible Server with pgvector support if available in the selected configuration; otherwise use a documented compatible vector option.
- Azure Key Vault for secrets.
- Log Analytics/Application Insights for logs and telemetry.
- Managed identity where supported.
- Storage only if required for raw documents or export files.

Keep the cloud deployment inexpensive and suitable for a demo. Add explicit cost notes and a destroy procedure to the documentation.

Terraform requirements:

- Remote state configuration documented.
- Separate `demo` variables.
- Reusable modules.
- Least-privilege identity configuration.
- Outputs for URLs, registry name, and resource identifiers.
- `terraform fmt`, `terraform validate`, and `terraform plan` in CI.
- No secrets stored in Terraform state intentionally; document any unavoidable limitation.

## 11. CI/CD

Create GitHub Actions workflows for:

### Pull requests

- Restore dependencies.
- Build backend.
- Run backend unit and integration tests.
- Build Angular.
- Run frontend tests and linting.
- Run `terraform fmt -check` and `terraform validate`.
- Run secret scanning and dependency vulnerability checks.
- Build Docker images without publishing them.

### Main branch

- Build and tag images with commit SHA.
- Push images to Azure Container Registry.
- Apply Terraform only through an explicit environment-controlled deployment step.
- Deploy API, worker, and web containers.
- Run database migrations safely.
- Execute smoke tests against the deployed URL.

Use GitHub OIDC federation instead of long-lived Azure client secrets. Separate plan and apply permissions. Never deploy from a developer laptop as the normal process.

## 12. Observability and operations

Add structured logs and correlation IDs. Track:

- Chat request count and latency.
- Retrieval count and similarity score.
- Web fallback count.
- Recipes imported, rejected, duplicated, and awaiting review.
- Job duration and failure rate.
- External provider failures.
- Token/model usage and estimated cost where available.

Do not log passwords, tokens, full user secrets, or unnecessary personal data.

## 13. Incremental delivery plan

Implement exactly in these phases:

### Phase 0 — Architecture and bootstrap

- Create the monorepo.
- Add version files and README.
- Scaffold API, worker, Angular app, tests, Docker Compose, and Terraform skeleton.
- Add health endpoints.
- Add local development instructions.

### Phase 1 — Recipe catalog without AI

- Add database schema and migrations.
- Add recipe CRUD/read endpoints.
- Seed a small, clearly attributed recipe dataset.
- Add Angular recipe list and detail page.
- Add unit and integration tests.

### Phase 2 — RAG chatbot

- Add embedding provider abstraction.
- Add pgvector storage and retrieval.
- Add chat endpoint.
- Add source citations and confidence handling.
- Add basic chat UI.

### Phase 3 — Web fallback and ingestion

- Add approved-source configuration.
- Add web-search provider abstraction.
- Add JSON-LD/HTML recipe parser.
- Add deduplication, provenance, license metadata, and review status.
- Save validated results for future retrieval.

### Phase 4 — Daily scheduled job

- Add persistent job configuration.
- Add Quartz.NET or equivalent scheduling.
- Add one-hour timeout, cancellation, retry, and single-run locking.
- Add ingestion run history and logs.

### Phase 5 — Admin authentication and UI

- Add ASP.NET Identity.
- Add admin bootstrap flow.
- Add admin APIs and Angular admin screens.
- Add authorization and audit records.

### Phase 6 — Cloud and Terraform

- Add Azure Terraform modules.
- Add managed database, registry, containers, secrets, and monitoring.
- Deploy manually once from a controlled environment to validate infrastructure.

### Phase 7 — CI/CD and demo hardening

- Add pull-request and deployment workflows.
- Add OIDC authentication.
- Add smoke tests, health checks, migration strategy, cost documentation, and rollback instructions.

Do not begin Phase 2 until Phase 1 is runnable. Do not begin cloud deployment until the local Docker Compose environment works.

## 14. Required quality gates

Every phase must include:

- Buildable source code.
- Automated tests for new behavior.
- Updated README or phase documentation.
- No secrets committed.
- API validation and error responses.
- A short manual verification checklist.
- A clear list of known limitations.

Before declaring completion, demonstrate:

1. A user can ask a recipe question and receive a cited answer.
2. A missing answer triggers controlled web fallback.
3. The fetched recipe is stored and retrievable later.
4. An admin can configure and manually start the job.
5. The daily job stops after one hour or earlier.
6. Only authenticated admins can manage jobs.
7. The application deploys through Terraform and GitHub Actions.
8. The deployed demo passes health and smoke tests.

When making design decisions, explain the trade-off briefly, keep the first implementation simple, and preserve an upgrade path toward a larger enterprise platform.

## 15. First task to execute

Start with Phase 0 only. Before writing code:

1. Verify current supported Angular and .NET versions from official documentation.
2. Propose the final directory tree.
3. Propose local development prerequisites.
4. Propose the minimal Azure demo resource list and approximate cost drivers.
5. Create a phase checklist.
6. Then scaffold the monorepo and prove that API, worker, Angular app, tests, and Docker Compose all start successfully.

Do not implement web scraping, RAG, authentication, or Terraform resources in Phase 0 beyond safe skeletons and health checks.
