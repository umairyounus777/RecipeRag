using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Threading.RateLimiting;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Security.Claims;
using Npgsql;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using RecipeRag.Api.Chat;
using RecipeRag.Api.Data;
using RecipeRag.Api.Ingestion;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("postgresql");
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "reciperag.operator";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.LoginPath = "/api/v1/auth/login";
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("recipe-search", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
});
builder.Services.AddSingleton<IEmbeddingProvider, LocalHashEmbeddingProvider>();
builder.Services.AddSingleton<JsonLdRecipeParser>();
builder.Services.AddSingleton<WikibooksRecipeParser>();
builder.Services.AddSingleton<RecipeSourcePolicy>();
builder.Services.AddSingleton<IRecipeSearchParameterGenerator, OpenAiRecipeSearchParameterGenerator>();
builder.Services.AddSingleton<RecipeSearchParameterValidator>();
builder.Services.AddHttpClient("openai", client =>
{
    client.BaseAddress = new Uri("https://api.openai.com/v1/");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHttpClient<WikibooksRecipeSearchClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
    client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("RecipeRag/1.0 (local recipe search app)");
});
builder.Services.AddDbContext<RecipeDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("RecipeDatabase")
        ?? "Host=localhost;Port=5432;Database=recipe_rag;Username=recipe_rag;Password=recipe_rag",
        npgsql => npgsql.UseVector()));
var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "")
    .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
if (allowedOrigins.Length == 0 && builder.Environment.IsDevelopment())
    allowedOrigins = ["http://localhost:4200", "http://127.0.0.1:4200"];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (allowedOrigins.Length > 0) policy.WithOrigins(allowedOrigins);
    policy.AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));

var app = builder.Build();
var forwardedHeaders = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
forwardedHeaders.KnownIPNetworks.Clear();
forwardedHeaders.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeaders);
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health");
app.MapGet("/api/v1/status", () => Results.Ok(new
{
    service = "recipe-rag-api",
    phase = 3,
    status = "ready"
}));

app.MapGet("/api/v1/database/status", async (RecipeDbContext db) =>
{
    var canConnect = await db.Database.CanConnectAsync();
    return Results.Ok(new { database = "postgresql", connected = canConnect });
});

app.MapPost("/api/v1/auth/login", async (LoginRequest request, HttpContext http, IConfiguration configuration) =>
{
    var expectedUsername = configuration["Admin:Username"];
    var expectedPassword = configuration["Admin:Password"];
    if (string.IsNullOrWhiteSpace(expectedUsername) || string.IsNullOrWhiteSpace(expectedPassword))
        return Results.Problem("Admin authentication is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
    if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password)
        || !SecureEquals(expectedUsername, request.Username) || !SecureEquals(expectedPassword, request.Password))
        return Results.Unauthorized();

    var claims = new[] { new Claim(ClaimTypes.Name, expectedUsername), new Claim(ClaimTypes.Role, "Operator") };
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
    return Results.Ok(new { authenticated = true, username = expectedUsername });
}).AllowAnonymous();

app.MapPost("/api/v1/auth/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.NoContent();
}).RequireAuthorization();

app.MapGet("/api/v1/auth/me", (HttpContext http) => Results.Ok(new
{
    authenticated = http.User.Identity?.IsAuthenticated == true,
    username = http.User.Identity?.Name
})).RequireAuthorization();

app.MapPost("/api/v1/recipes/search", async (RecipeSearchRequest request,
    IRecipeSearchParameterGenerator parameterGenerator,
    RecipeSearchParameterValidator validator,
    WikibooksRecipeSearchClient wikibooks,
    IConfiguration configuration,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Query))
        return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.Query)] = ["Recipe search query is required."] });
    if (request.Query.Length > 500)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.Query)] = ["Recipe search query must be 500 characters or fewer."] });
    if (string.IsNullOrWhiteSpace(configuration["OpenAI:ApiKey"]) || string.IsNullOrWhiteSpace(configuration["OpenAI:Model"]))
        return Results.Problem("Recipe search is not configured. Set OPENAI_API_KEY and OPENAI_MODEL for the API service.", statusCode: StatusCodes.Status503ServiceUnavailable);

    RecipeSearchParameters generated;
    try
    {
        generated = await parameterGenerator.GenerateAsync(request.Query, cancellationToken);
    }
    catch (HttpRequestException)
    {
        // Keep basic Wikibooks search available when the optional OpenAI enrichment is rate-limited or unavailable.
        generated = new RecipeSearchParameters(request.Query.Trim(), "Recipes", 10, "en", false, null);
    }
    catch (InvalidOperationException)
    {
        generated = new RecipeSearchParameters(request.Query.Trim(), "Recipes", 10, "en", false, null);
    }
    catch (JsonException)
    {
        generated = new RecipeSearchParameters(request.Query.Trim(), "Recipes", 10, "en", false, null);
    }

    if (!validator.TryValidate(generated, out var parameters, out var validationError))
        return Results.Problem(validationError, statusCode: StatusCodes.Status502BadGateway);
    if (parameters.NeedsClarification)
        return Results.Ok(new RecipeSearchResponse(parameters, []));

    try
    {
        var results = await wikibooks.SearchAndFetchAsync(parameters, cancellationToken);
        return Results.Ok(new RecipeSearchResponse(parameters, results));
    }
    catch (HttpRequestException)
    {
        return Results.Problem("Wikibooks search is temporarily unavailable.", statusCode: StatusCodes.Status502BadGateway);
    }
    catch (JsonException)
    {
        return Results.Problem("Wikibooks returned an invalid API response.", statusCode: StatusCodes.Status502BadGateway);
    }
}).WithName("SearchWikibooksRecipes").RequireRateLimiting("recipe-search")
  .Produces<RecipeSearchResponse>().ProducesValidationProblem();

var recipes = app.MapGroup("/api/v1/recipes");

recipes.MapGet("", async (RecipeDbContext db, string? search, string? cuisine, int? page, int? pageSize) =>
{
    var currentPage = Math.Max(1, page ?? 1);
    var size = Math.Clamp(pageSize ?? 20, 1, 100);
    var query = db.Recipes.AsNoTracking().Where(r => r.ReviewStatus == RecipeReviewStatus.Published);
    if (!string.IsNullOrWhiteSpace(search))
    {
        var term = $"%{search.Trim()}%";
        query = query.Where(r => EF.Functions.ILike(r.Name, term)
            || EF.Functions.ILike(r.Description, term)
            || EF.Functions.ILike(string.Join(" ", r.Ingredients), term));
    }
    if (!string.IsNullOrWhiteSpace(cuisine))
        query = query.Where(r => EF.Functions.ILike(r.Cuisine, cuisine.Trim()));

    var total = await query.CountAsync();
    var records = await query.OrderBy(r => r.Name)
        .Skip((currentPage - 1) * size).Take(size).ToListAsync();
    var items = records.Select(ToRecipe).ToList();
    return Results.Ok(new RecipePage(items, currentPage, size, total, (int)Math.Ceiling(total / (double)size)));
});

recipes.MapGet("/{id:guid}", async (RecipeDbContext db, Guid id) =>
{
    var recipe = await db.Recipes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.ReviewStatus == RecipeReviewStatus.Published);
    return recipe is null ? Results.NotFound() : Results.Ok(ToRecipe(recipe));
});

recipes.MapPost("", async (RecipeDbContext db, IEmbeddingProvider embeddings, RecipeRequest request) =>
{
    var errors = RecipeValidation.Validate(request);
    if (errors.Count > 0) return Results.ValidationProblem(errors);

    var now = DateTimeOffset.UtcNow;
    var record = ToRecord(request, now);
    record.Embedding = new Vector(embeddings.CreateEmbedding(EmbeddingText(record)));
    db.Recipes.Add(record);
    await db.SaveChangesAsync();
    return Results.Created($"/api/v1/recipes/{record.Id}", ToRecipe(record));
});

recipes.MapPut("/{id:guid}", async (RecipeDbContext db, IEmbeddingProvider embeddings, Guid id, RecipeRequest request) =>
{
    var errors = RecipeValidation.Validate(request);
    if (errors.Count > 0) return Results.ValidationProblem(errors);

    var record = await db.Recipes.FirstOrDefaultAsync(r => r.Id == id);
    if (record is null) return Results.NotFound();
    record.Name = request.Name.Trim();
    record.Cuisine = request.Cuisine.Trim();
    record.Description = request.Description.Trim();
    record.PrepMinutes = request.PrepMinutes;
    record.CookMinutes = request.CookMinutes;
    record.Servings = request.Servings;
    record.Ingredients = request.Ingredients.Select(i => i.Trim()).ToArray();
    record.Instructions = request.Instructions.Select(i => i.Trim()).ToArray();
    record.SourceName = request.SourceName.Trim();
    record.SourceUrl = NormalizeUrl(request.SourceUrl);
    record.Embedding = new Vector(embeddings.CreateEmbedding(EmbeddingText(record)));
    record.UpdatedAt = DateTimeOffset.UtcNow;
    await db.SaveChangesAsync();
    return Results.Ok(ToRecipe(record));
});

recipes.MapDelete("/{id:guid}", async (RecipeDbContext db, Guid id) =>
{
    var record = await db.Recipes.FirstOrDefaultAsync(r => r.Id == id);
    if (record is null) return Results.NotFound();
    db.Recipes.Remove(record);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.MapPost("/api/v1/chat", async (ChatRequest request, RecipeDbContext db, IEmbeddingProvider embeddings,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Question))
        return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.Question)] = ["Question is required."] });
    if (request.Question.Length > 500)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.Question)] = ["Question must be 500 characters or fewer."] });

    var queryVector = new Vector(embeddings.CreateEmbedding(request.Question));
    var matches = await db.Recipes.AsNoTracking()
        .Where(recipe => recipe.ReviewStatus == RecipeReviewStatus.Published && recipe.Embedding != null)
        .Select(recipe => new { Recipe = recipe, Distance = recipe.Embedding!.CosineDistance(queryVector) })
        .OrderBy(match => match.Distance)
        .Take(3)
        .ToListAsync(cancellationToken);

    var confidence = matches.Count == 0 ? 0d : Math.Clamp(1d - matches[0].Distance, 0d, 1d);
    const double confidenceThreshold = 0.15d;
    if (confidence < confidenceThreshold)
    {
        return Results.Ok(new ChatResponse(
            "I couldn't find a sufficiently relevant recipe in the catalog. Try asking about an ingredient, cuisine, or dish already in the collection.",
            false, confidence, []));
    }

    var best = matches[0].Recipe;
    var totalMinutes = best.PrepMinutes + best.CookMinutes;
    var answer = $"Based on the recipe catalog, {best.Name} is the closest match. It is {best.Cuisine} and takes about {totalMinutes} minutes total ({best.PrepMinutes} minutes prep, {best.CookMinutes} minutes cooking), serving {best.Servings}. Ingredients include {string.Join(", ", best.Ingredients)}.";
    var sources = matches.Where(match => 1d - match.Distance >= confidenceThreshold).Select(match => new ChatSource(
        match.Recipe.Id,
        match.Recipe.Name,
        match.Recipe.Cuisine,
        match.Recipe.SourceName,
        match.Recipe.SourceUrl,
        Math.Clamp(1d - match.Distance, 0d, 1d),
        match.Recipe.PrepMinutes + match.Recipe.CookMinutes)).ToArray();
    return Results.Ok(new ChatResponse(answer, true, confidence, sources));
}).WithName("AskRecipeChat").Produces<ChatResponse>().ProducesValidationProblem();

var ingestion = app.MapGroup("/api/v1/ingestion");
ingestion.MapPost("/import-wikibooks", async (HttpRequest http, ImportWikibooksRecipeRequest request,
    IConfiguration configuration, WikibooksRecipeSearchClient wikibooks, WikibooksRecipeParser parser,
    RecipeDbContext db, IEmbeddingProvider embeddings, CancellationToken cancellationToken) =>
{
    if (!IsAuthorized(http, configuration)) return Results.Unauthorized();
    if (request.PageId <= 0) return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.PageId)] = ["PageId must be positive."] });

    WikibooksRecipePage? page;
    try { page = await wikibooks.FetchPageAsync(request.PageId, cancellationToken); }
    catch (HttpRequestException) { return Results.Problem("Wikibooks is temporarily unavailable.", statusCode: StatusCodes.Status502BadGateway); }
    catch (JsonException) { return Results.Problem("Wikibooks returned an invalid API response.", statusCode: StatusCodes.Status502BadGateway); }
    if (page is null) return Results.NotFound(new { detail = "The Wikibooks page was not found." });

    ParsedRecipe parsed;
    try { parsed = parser.Parse(page.Title, page.Wikitext); }
    catch (FormatException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity); }

    var sourceUrl = page.SourceUrl;
    var contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parsed)))).ToLowerInvariant();
    var duplicate = await db.Recipes.AnyAsync(r => r.CanonicalSourceUrl == sourceUrl || r.ContentHash == contentHash, cancellationToken);
    if (duplicate) return Results.Conflict(new { detail = "This Wikibooks recipe has already been imported." });

    var now = DateTimeOffset.UtcNow;
    var record = new RecipeRecord
    {
        Id = Guid.NewGuid(), Name = parsed.Name, Cuisine = parsed.Cuisine, Description = parsed.Description,
        PrepMinutes = parsed.PrepMinutes, CookMinutes = parsed.CookMinutes, Servings = parsed.Servings,
        Ingredients = parsed.Ingredients, Instructions = parsed.Instructions,
        SourceName = "Wikibooks Cookbook", SourceUrl = sourceUrl, CanonicalSourceUrl = sourceUrl,
        ContentHash = contentHash, LicenseInfo = "CC BY-SA 4.0; verify page-level attribution and exceptions before publication.",
        ParserName = WikibooksRecipeParser.ParserName, RetrievedAt = now,
        ReviewStatus = RecipeReviewStatus.NeedsReview, CreatedAt = now, UpdatedAt = now,
        Embedding = new Vector(embeddings.CreateEmbedding(ParsedEmbeddingText(parsed)))
    };
    db.Recipes.Add(record);
    try { await db.SaveChangesAsync(cancellationToken); }
    catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
    { return Results.Conflict(new { detail = "This Wikibooks recipe has already been imported." }); }

    return Results.Created($"/api/v1/ingestion/review/{record.Id}", new
    {
        recipe = ToRecipe(record), record.ReviewStatus, record.CanonicalSourceUrl, record.LicenseInfo,
        record.ParserName, record.RetrievedAt
    });
}).WithName("ImportWikibooksRecipe");

ingestion.MapPost("/import", async (HttpRequest http, ImportRecipeRequest request, IConfiguration configuration,
    RecipeSourcePolicy sourcePolicy, JsonLdRecipeParser parser, RecipeDbContext db,
    IEmbeddingProvider embeddings, CancellationToken cancellationToken) =>
{
    if (!IsAuthorized(http, configuration))
        return Results.Unauthorized();
    if (string.IsNullOrWhiteSpace(configuration["RecipeIngestion:ApprovedDomains"]))
        return Results.Problem("No approved recipe source domains are configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
    if (!sourcePolicy.TryCanonicalize(request.SourceUrl, out var canonicalUri))
        return Results.Problem("SourceUrl must use HTTPS and belong to a configured approved domain.", statusCode: StatusCodes.Status403Forbidden);
    if (string.IsNullOrWhiteSpace(request.SourceName) || request.SourceName.Length > 200)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.SourceName)] = ["SourceName is required and must be 200 characters or fewer."] });
    if (request.LicenseInfo?.Length > 1000)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.LicenseInfo)] = ["LicenseInfo must be 1000 characters or fewer."] });

    ParsedRecipe parsed;
    try { parsed = parser.Parse(request.JsonLd ?? ""); }
    catch (JsonException) { return Results.Problem("JSON-LD is invalid.", statusCode: StatusCodes.Status400BadRequest); }
    catch (FormatException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest); }

    var contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parsed)))).ToLowerInvariant();
    var duplicate = await db.Recipes.AnyAsync(r => r.CanonicalSourceUrl == canonicalUri!.AbsoluteUri || r.ContentHash == contentHash, cancellationToken);
    if (duplicate) return Results.Conflict(new { detail = "This source URL or recipe content has already been imported." });

    var now = DateTimeOffset.UtcNow;
    var record = new RecipeRecord
    {
        Id = Guid.NewGuid(), Name = parsed.Name, Cuisine = parsed.Cuisine, Description = parsed.Description,
        PrepMinutes = parsed.PrepMinutes, CookMinutes = parsed.CookMinutes, Servings = parsed.Servings,
        Ingredients = parsed.Ingredients, Instructions = parsed.Instructions,
        SourceName = request.SourceName.Trim(), SourceUrl = request.SourceUrl!.Trim(),
        CanonicalSourceUrl = canonicalUri!.AbsoluteUri, ContentHash = contentHash,
        LicenseInfo = request.LicenseInfo?.Trim(), ParserName = JsonLdRecipeParser.ParserName,
        RetrievedAt = now, ReviewStatus = RecipeReviewStatus.NeedsReview, CreatedAt = now, UpdatedAt = now
    };
    record.Embedding = new Vector(embeddings.CreateEmbedding(EmbeddingText(record)));
    db.Recipes.Add(record);
    try { await db.SaveChangesAsync(cancellationToken); }
    catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
    {
        return Results.Conflict(new { detail = "This source URL or recipe content has already been imported." });
    }
    return Results.Created($"/api/v1/ingestion/review/{record.Id}", new
    {
        recipe = ToRecipe(record), record.ReviewStatus, record.CanonicalSourceUrl, record.LicenseInfo,
        record.ParserName, record.RetrievedAt
    });
});

ingestion.MapGet("/review", async (HttpRequest http, IConfiguration configuration, RecipeDbContext db) =>
{
    if (!IsAuthorized(http, configuration)) return Results.Unauthorized();
    var records = await db.Recipes.AsNoTracking().Where(r => r.ReviewStatus == RecipeReviewStatus.NeedsReview)
        .OrderBy(r => r.CreatedAt).ToListAsync();
    return Results.Ok(records.Select(r => new
    {
        recipe = ToRecipe(r), r.ReviewStatus, r.CanonicalSourceUrl, r.LicenseInfo, r.ParserName, r.RetrievedAt
    }));
});

ingestion.MapPost("/review/{id:guid}/approve", async (HttpRequest http, IConfiguration configuration,
    RecipeDbContext db, Guid id) =>
{
    if (!IsAuthorized(http, configuration)) return Results.Unauthorized();
    var record = await db.Recipes.FirstOrDefaultAsync(r => r.Id == id && r.ReviewStatus == RecipeReviewStatus.NeedsReview);
    if (record is null) return Results.NotFound();
    record.ReviewStatus = RecipeReviewStatus.Published;
    record.UpdatedAt = DateTimeOffset.UtcNow;
    await db.SaveChangesAsync();
    return Results.Ok(new { recipe = ToRecipe(record), record.ReviewStatus });
});

ingestion.MapPost("/review/{id:guid}/reject", async (HttpRequest http, IConfiguration configuration,
    RecipeDbContext db, Guid id) =>
{
    if (!IsAuthorized(http, configuration)) return Results.Unauthorized();
    var record = await db.Recipes.FirstOrDefaultAsync(r => r.Id == id && r.ReviewStatus == RecipeReviewStatus.NeedsReview);
    if (record is null) return Results.NotFound();
    record.ReviewStatus = RecipeReviewStatus.Rejected;
    record.UpdatedAt = DateTimeOffset.UtcNow;
    await db.SaveChangesAsync();
    return Results.NoContent();
});

try
{
    await using (var scope = app.Services.CreateAsyncScope())
    {
    var db = scope.ServiceProvider.GetRequiredService<RecipeDbContext>();
    var embeddings = scope.ServiceProvider.GetRequiredService<IEmbeddingProvider>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE EXTENSION IF NOT EXISTS vector;
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "SourceName" character varying(200) NOT NULL DEFAULT 'RecipeRag demo collection';
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "SourceUrl" character varying(2000);
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "CanonicalSourceUrl" character varying(2000);
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "ContentHash" character varying(64);
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "LicenseInfo" character varying(1000);
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "ParserName" character varying(100);
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "RetrievedAt" timestamp with time zone;
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "ReviewStatus" character varying(32) NOT NULL DEFAULT 'Published';
            ALTER TABLE "Recipes" ADD COLUMN IF NOT EXISTS "Embedding" vector(1536);
            """);
        await db.Database.MigrateAsync();
    await db.Database.OpenConnectionAsync();
    try
    {
        await ((NpgsqlConnection)db.Database.GetDbConnection()).ReloadTypesAsync();
    }
    finally
    {
        await db.Database.CloseConnectionAsync();
    }

    if (!await db.Recipes.AnyAsync())
    {
        var createdAt = DateTimeOffset.UtcNow;
        var seededRecipes = new[]
        {
            ToRecord(new RecipeRequest("Creamy Mushroom Pasta", "Italian", "A quick pasta with mushrooms, garlic, and parmesan.", 10, 20, 4,
                ["Pasta", "Mushrooms", "Garlic", "Cream", "Parmesan"],
                ["Cook the pasta according to its package instructions.", "Sauté mushrooms and garlic.", "Stir in cream and parmesan, then toss with pasta."],
                "RecipeRag demo collection", null), createdAt),
            ToRecord(new RecipeRequest("Lemon Herb Roast Chicken", "French", "Roast chicken with lemon, thyme, and vegetables.", 15, 55, 4,
                ["Chicken", "Lemon", "Thyme", "Olive oil", "Potatoes"],
                ["Heat the oven to 200°C.", "Season the chicken with lemon, thyme, and oil.", "Roast until fully cooked and the juices run clear."],
                "RecipeRag demo collection", null), createdAt)
        };
        foreach (var recipe in seededRecipes)
            recipe.Embedding = new Vector(embeddings.CreateEmbedding(EmbeddingText(recipe)));
        db.Recipes.AddRange(seededRecipes);
        await db.SaveChangesAsync();
    }

    var missingEmbeddings = await db.Recipes.Where(recipe => recipe.Embedding == null).ToListAsync();
    foreach (var recipe in missingEmbeddings)
        recipe.Embedding = new Vector(embeddings.CreateEmbedding(EmbeddingText(recipe)));
    if (missingEmbeddings.Count > 0)
        await db.SaveChangesAsync();
    }
}
catch (Exception exception)
{
    app.Logger.LogError(exception, "Database initialization failed; the API will remain online.");
}

app.Run();

static RecipeRecord ToRecord(RecipeRequest request, DateTimeOffset now) => new()
{
    Id = Guid.NewGuid(),
    Name = request.Name.Trim(),
    Cuisine = request.Cuisine.Trim(),
    Description = request.Description.Trim(),
    PrepMinutes = request.PrepMinutes,
    CookMinutes = request.CookMinutes,
    Servings = request.Servings,
    Ingredients = request.Ingredients.Select(i => i.Trim()).ToArray(),
    Instructions = request.Instructions.Select(i => i.Trim()).ToArray(),
    SourceName = request.SourceName.Trim(),
    SourceUrl = NormalizeUrl(request.SourceUrl),
    CreatedAt = now,
    UpdatedAt = now
};

static Recipe ToRecipe(RecipeRecord record) => new(record.Id, record.Name, record.Cuisine, record.Description,
    record.PrepMinutes, record.CookMinutes, record.Servings, record.Ingredients, record.Instructions,
    record.SourceName, record.SourceUrl, record.CreatedAt, record.UpdatedAt);

static string? NormalizeUrl(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

static string EmbeddingText(RecipeRecord recipe) =>
    $"{recipe.Name}. {recipe.Cuisine}. {recipe.Description}. Ingredients: {string.Join(", ", recipe.Ingredients)}.";

static string ParsedEmbeddingText(ParsedRecipe recipe) =>
    $"{recipe.Name}. {recipe.Cuisine}. {recipe.Description}. Ingredients: {string.Join(", ", recipe.Ingredients)}.";

static bool IsAuthorized(HttpRequest request, IConfiguration configuration)
{
    if (request.HttpContext.User.Identity?.IsAuthenticated == true) return true;
    var expected = configuration["RecipeIngestion:ApiKey"];
    var provided = request.Headers["X-Recipe-Ingestion-Key"].ToString();
    if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(provided)) return false;
    return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided));
}

static bool SecureEquals(string expected, string provided) =>
    CryptographicOperations.FixedTimeEquals(
        SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
        SHA256.HashData(Encoding.UTF8.GetBytes(provided)));

public sealed record Recipe(Guid Id, string Name, string Cuisine, string Description, int PrepMinutes, int CookMinutes,
    int Servings, IReadOnlyList<string> Ingredients, IReadOnlyList<string> Instructions, string SourceName,
    string? SourceUrl, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record RecipeRequest(string Name, string Cuisine, string Description, int PrepMinutes, int CookMinutes,
    int Servings, IReadOnlyList<string> Ingredients, IReadOnlyList<string> Instructions, string SourceName, string? SourceUrl);

public sealed record RecipePage(IReadOnlyList<Recipe> Items, int Page, int PageSize, int TotalItems, int TotalPages);

public sealed record ImportRecipeRequest(string? SourceUrl, string? SourceName, string? LicenseInfo, string? JsonLd);
public sealed record ImportWikibooksRecipeRequest(long PageId);
public sealed record LoginRequest(string? Username, string? Password);

public static class RecipeValidation
{
    public static Dictionary<string, string[]> Validate(RecipeRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name)) errors[nameof(request.Name)] = ["Name is required."];
        else if (request.Name.Length > 200) errors[nameof(request.Name)] = ["Name must be 200 characters or fewer."];
        if (string.IsNullOrWhiteSpace(request.Cuisine)) errors[nameof(request.Cuisine)] = ["Cuisine is required."];
        else if (request.Cuisine.Length > 100) errors[nameof(request.Cuisine)] = ["Cuisine must be 100 characters or fewer."];
        if (string.IsNullOrWhiteSpace(request.Description)) errors[nameof(request.Description)] = ["Description is required."];
        else if (request.Description.Length > 2000) errors[nameof(request.Description)] = ["Description must be 2000 characters or fewer."];
        if (request.PrepMinutes < 0) errors[nameof(request.PrepMinutes)] = ["PrepMinutes cannot be negative."];
        if (request.CookMinutes < 0) errors[nameof(request.CookMinutes)] = ["CookMinutes cannot be negative."];
        if (request.Servings < 1) errors[nameof(request.Servings)] = ["Servings must be at least 1."];
        if (request.Ingredients is null || request.Ingredients.Count == 0 || request.Ingredients.Any(string.IsNullOrWhiteSpace))
            errors[nameof(request.Ingredients)] = ["Provide at least one non-empty ingredient."];
        if (request.Instructions is null || request.Instructions.Count == 0 || request.Instructions.Any(string.IsNullOrWhiteSpace))
            errors[nameof(request.Instructions)] = ["Provide at least one non-empty instruction."];
        if (string.IsNullOrWhiteSpace(request.SourceName)) errors[nameof(request.SourceName)] = ["SourceName is required."];
        if (!string.IsNullOrWhiteSpace(request.SourceUrl)
            && (!Uri.TryCreate(request.SourceUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
            errors[nameof(request.SourceUrl)] = ["SourceUrl must be an absolute HTTP or HTTPS URL."];
        return errors;
    }
}

public sealed class DatabaseHealthCheck(RecipeDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("The recipe database is unavailable.");
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("The recipe database health check failed.", exception);
        }
    }
}

public partial class Program;
