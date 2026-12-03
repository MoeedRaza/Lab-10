using System.Threading.RateLimiting;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddCors(options =>
{
    options.AddPolicy("Storefront", policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
    options.AddPolicy("StoreSession", policy => policy
        .WithOrigins("http://localhost:5500", "http://127.0.0.1:5500")
        .WithMethods("GET", "POST", "PUT", "DELETE").WithHeaders("Content-Type").AllowCredentials());
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "lootify.account";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
});
builder.Services.Configure<PasswordHasherOptions>(options => options.IterationCount = 220_000);
builder.Services.AddSingleton<IPasswordHasher<string>, PasswordHasher<string>>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AccountAttempts", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});
var connectionString = builder.Configuration.GetConnectionString("Store");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Set ConnectionStrings__Store to the PostgreSQL connection string for project_db.");

builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton<StoreService>();
builder.Services.AddSingleton<AccountService>();

var app = builder.Build();
await app.Services.GetRequiredService<StoreService>().InitializeAsync();

// Logging wraps exception handling so it records the final response status.
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseRouting();
app.UseCors("Storefront");
app.UseRateLimiter();
app.UseAuthentication();
app.MapAccountEndpoints();
app.MapShoppingEndpoints();

app.MapGet("/", () => Results.Ok(new
{
    message = "Welcome to Lootify .NET API",
    endpoints = new[] { "/products", "/categories", "/cart", "/orders" }
}));

app.MapGet("/products", async (StoreService store) => Results.Ok(await store.GetProductsAsync()));
app.MapGet("/products/{id:int}", async (int id, StoreService store) =>
{
    var product = await store.GetProductAsync(id);
    return product is null ? (IResult)Results.NotFound(new ApiError("Product not found")) : Results.Ok(product);
});
app.MapPost("/products", async (ProductInput? input, StoreService store) =>
{
    if (input is null) return Results.BadRequest(new ApiError("Product details are required"));
    var error = ValidateProduct(input);
    if (error is not null) return Results.BadRequest(new ApiError(error));
    var product = await store.AddProductAsync(input);
    return Results.Created($"/products/{product.Id}", product);
});

app.MapGet("/categories", async (StoreService store) => Results.Ok(await store.GetCategoriesAsync()));
app.MapPost("/categories", async (CategoryInput? input, StoreService store) =>
{
    if (string.IsNullOrWhiteSpace(input?.Name)) return Results.BadRequest(new ApiError("Category name is required"));
    var category = input.Name.Trim();
    await store.AddCategoryAsync(category);
    return Results.Created("/categories", new { name = category });
});

app.MapFallback(() => Results.NotFound(new ApiError("Route not found")));
app.Run();

static string? ValidateProduct(ProductInput? input)
{
    if (input is null || string.IsNullOrWhiteSpace(input.Game) || string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.Category))
        return "Game, name, and category are required";
    if (input.Price <= 0) return "Price must be greater than zero";
    return null;
}

public sealed record ProductInput(string Game, string Name, string Category, decimal Price);
public sealed record CategoryInput(string Name);
public sealed record CartInput(int ProductId, int Quantity = 1);
public sealed record CustomerInput(string FirstName, string LastName, string Email, string LootifyUsername,
    string Platform, string Region, string? GameAccountId = null);
public sealed record OrderInput(CustomerInput? Customer);
public sealed record Product(int Id, string Game, string Name, string Category, decimal Price);
public sealed record CartItem(int ProductId, string Game, string Name, decimal Price, int Quantity, decimal Total);
public sealed record Order(int Id, int OrderNumber, CustomerInput Customer, IReadOnlyList<CartItem> Items, decimal Subtotal,
    decimal ServiceFee, decimal Total, string Status, DateTime CreatedAt);
public sealed record ApiError(string Error);
public sealed record CartResult(IReadOnlyList<CartItem> Items, string? Error = null,
    int ErrorStatus = StatusCodes.Status404NotFound);
public sealed record OrderResult(Order? Order, string? Error = null);

public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try { await next(context); }
        catch (BadHttpRequestException exception) when (exception.StatusCode is >= 400 and < 500)
        {
            context.Response.StatusCode = exception.StatusCode;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new ApiError("Invalid request body"));
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unhandled request failure for {Path}", context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new ApiError("An unexpected server error occurred"));
        }
    }
}

public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var started = DateTime.UtcNow;
        await next(context);
        logger.LogInformation("{Method} {Path} returned {StatusCode} in {ElapsedMs} ms",
            context.Request.Method, context.Request.Path, context.Response.StatusCode,
            (DateTime.UtcNow - started).TotalMilliseconds);
    }
}
