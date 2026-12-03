using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddCors(options => options.AddPolicy("Storefront", policy =>
    policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddSingleton<StoreService>();

var app = builder.Build();

// Logging wraps exception handling so it records the final response status.
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseRouting();
app.UseCors("Storefront");

app.MapGet("/", () => Results.Ok(new
{
    message = "Welcome to Lootify .NET API",
    endpoints = new[] { "/products", "/categories", "/cart", "/orders" }
}));

app.MapGet("/products", (StoreService store) => Results.Ok(store.Products));
app.MapGet("/products/{id:int}", (int id, StoreService store) =>
{
    var product = store.Products.FirstOrDefault(item => item.Id == id);
    return product is null ? (IResult)Results.NotFound(new ApiError("Product not found")) : Results.Ok(product);
});
app.MapPost("/products", (ProductInput? input, StoreService store) =>
{
    if (input is null) return Results.BadRequest(new ApiError("Product details are required"));
    var error = ValidateProduct(input);
    if (error is not null) return Results.BadRequest(new ApiError(error));
    return Results.Created($"/products/{store.AddProduct(input)}", store.Products[^1]);
});

app.MapGet("/categories", (StoreService store) => Results.Ok(store.Categories));
app.MapPost("/categories", (CategoryInput? input, StoreService store) =>
{
    if (string.IsNullOrWhiteSpace(input?.Name)) return Results.BadRequest(new ApiError("Category name is required"));
    var category = store.AddCategory(input.Name.Trim());
    return Results.Created("/categories", new { name = category });
});

app.MapGet("/cart", (StoreService store) => Results.Ok(store.GetCart()));
app.MapPost("/cart", (CartInput? input, StoreService store) =>
{
    if (input is null || input.ProductId <= 0 || input.Quantity <= 0)
        return Results.BadRequest(new ApiError("Product ID and quantity must be positive integers"));
    var result = store.AddToCart(input.ProductId, input.Quantity);
    if (result.Error is not null) return Results.NotFound(new ApiError(result.Error));
    return Results.Created("/cart", result.Items);
});
app.MapDelete("/cart", (StoreService store) =>
{
    store.ClearCart();
    return Results.NoContent();
});

app.MapGet("/orders", (StoreService store) => Results.Ok(store.Orders));
app.MapPost("/orders", (OrderInput? input, StoreService store) =>
{
    var error = ValidateCustomer(input?.Customer);
    if (error is not null) return Results.BadRequest(new ApiError(error));
    var result = store.CreateOrder(input!.Customer);
    if (result.Error is not null) return Results.BadRequest(new ApiError(result.Error));
    return Results.Created($"/orders/{result.Order!.Id}", result.Order);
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

static string? ValidateCustomer(CustomerInput? customer)
{
    if (customer is null || string.IsNullOrWhiteSpace(customer.FirstName) || string.IsNullOrWhiteSpace(customer.LastName) ||
        string.IsNullOrWhiteSpace(customer.Email) || !new EmailAddressAttribute().IsValid(customer.Email) ||
        string.IsNullOrWhiteSpace(customer.LootifyUsername) || string.IsNullOrWhiteSpace(customer.Platform) ||
        string.IsNullOrWhiteSpace(customer.Region))
        return "Valid name, email, Lootify username, platform, and region are required";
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
public sealed record Order(int Id, CustomerInput Customer, IReadOnlyList<CartItem> Items, decimal Subtotal,
    decimal ServiceFee, decimal Total, string Status, DateTime CreatedAt);
public sealed record ApiError(string Error);
public sealed record CartResult(IReadOnlyList<CartItem> Items, string? Error = null);
public sealed record OrderResult(Order? Order, string? Error = null);

public sealed class StoreService
{
    private readonly List<Product> _products =
    [
        new(1, "Valorant", "2,050 Valorant Points", "FPS", 5490),
        new(2, "Call of Duty", "2,400 COD Points", "FPS", 5650),
        new(3, "Apex Legends", "2,250 Apex Coins", "FPS", 5250),
        new(4, "Rainbow Six Siege", "2,670 R6 Credits", "FPS", 6190),
        new(5, "Fortnite", "2,800 V-Bucks", "FPS", 6450),
        new(6, "Overwatch 2", "2,200 Overwatch Coins", "FPS", 5590),
        new(7, "Counter-Strike 2", "Steam Wallet Credit", "FPS", 5000),
        new(8, "League of Legends", "2,800 RP", "MOBA", 6250),
        new(9, "Dota 2", "Dota Plus - 1 Month", "MOBA", 1150),
        new(10, "Rocket League", "3,000 Credits", "Sports", 6950),
        new(11, "EA SPORTS FC 26", "2,800 FC Points", "Sports", 7250)
    ];
    private readonly List<string> _categories = ["FPS", "MOBA", "Sports"];
    private readonly Dictionary<int, int> _cart = [];
    private readonly List<Order> _orders = [];
    public IReadOnlyList<Product> Products => _products;
    public IReadOnlyList<string> Categories => _categories;
    public IReadOnlyList<Order> Orders => _orders;

    public int AddProduct(ProductInput input)
    {
        var id = _products.Count == 0 ? 1 : _products.Max(product => product.Id) + 1;
        _products.Add(new Product(id, input.Game.Trim(), input.Name.Trim(), input.Category.Trim(), input.Price));
        if (!_categories.Contains(input.Category.Trim(), StringComparer.OrdinalIgnoreCase)) _categories.Add(input.Category.Trim());
        return id;
    }

    public string AddCategory(string name)
    {
        if (!_categories.Contains(name, StringComparer.OrdinalIgnoreCase)) _categories.Add(name);
        return name;
    }

    public CartResult AddToCart(int productId, int quantity)
    {
        if (_products.All(product => product.Id != productId)) return new CartResult([], "Product not found");
        _cart[productId] = _cart.GetValueOrDefault(productId) + quantity;
        return new CartResult(GetCart());
    }

    public IReadOnlyList<CartItem> GetCart() => _cart.Select(entry =>
    {
        var product = _products.First(item => item.Id == entry.Key);
        return new CartItem(product.Id, product.Game, product.Name, product.Price, entry.Value, product.Price * entry.Value);
    }).ToList();

    public void ClearCart() => _cart.Clear();

    public OrderResult CreateOrder(CustomerInput? customer)
    {
        if (customer is null) return new OrderResult(null, "Customer information is required");
        var items = GetCart();
        if (items.Count == 0) return new OrderResult(null, "Cart is empty");
        var subtotal = items.Sum(item => item.Total);
        var order = new Order(_orders.Count + 1, customer, items, subtotal, 100, subtotal + 100, "Pending", DateTime.UtcNow);
        _orders.Add(order);
        ClearCart();
        return new OrderResult(order);
    }
}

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
