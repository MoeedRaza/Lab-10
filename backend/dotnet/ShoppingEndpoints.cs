using System.ComponentModel.DataAnnotations;
using System.Security.Claims;

public sealed record CartOwner(int? UserId, Guid? GuestKey);

public static class ShoppingEndpoints
{
    private const string GuestCookie = "lootify.guest";

    public static void MapShoppingEndpoints(this WebApplication app)
    {
        var shopping = app.MapGroup("").RequireCors("StoreSession").AddEndpointFilter((context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return next(context);
        });

        shopping.MapGet("/cart", async (HttpContext context, StoreService store) =>
        {
            var cartId = await store.FindCartAsync(GetOwner(context, createGuest: true));
            return Results.Ok(cartId is long id ? await store.GetCartAsync(id) : []);
        });
        shopping.MapPost("/cart", async (CartInput? input, HttpContext context, StoreService store) =>
        {
            if (input is null || input.ProductId <= 0 || input.Quantity <= 0)
                return Results.BadRequest(new ApiError("Product ID and quantity must be positive integers"));
            var cartId = await store.GetOrCreateCartAsync(GetOwner(context, createGuest: true));
            var result = await store.AddToCartAsync(cartId, input.ProductId, input.Quantity);
            return result.Error is null ? Results.Created("/cart", result.Items)
                : Results.Json(new ApiError(result.Error), statusCode: result.ErrorStatus);
        });
        shopping.MapPut("/cart/{productId:int}", async (int productId, QuantityInput? input, HttpContext context, StoreService store) =>
        {
            if (productId <= 0 || input is null || input.Quantity <= 0)
                return Results.BadRequest(new ApiError("Product ID and quantity must be positive integers"));
            var cartId = await store.FindCartAsync(GetOwner(context));
            var items = cartId is long id ? await store.UpdateCartItemAsync(id, productId, input.Quantity) : null;
            return items is null ? Results.NotFound(new ApiError("Cart item not found")) : Results.Ok(items);
        });
        shopping.MapDelete("/cart/{productId:int}", async (int productId, HttpContext context, StoreService store) =>
        {
            var cartId = await store.FindCartAsync(GetOwner(context));
            if (cartId is not long id)
                return Results.Ok(Array.Empty<CartItem>());
            var items = await store.UpdateCartItemAsync(id, productId, null);
            return Results.Ok(items ?? await store.GetCartAsync(id));
        });
        shopping.MapDelete("/cart", async (HttpContext context, StoreService store) =>
        {
            var cartId = await store.FindCartAsync(GetOwner(context));
            if (cartId is long id)
                await store.ClearCartAsync(id);
            return Results.NoContent();
        });

        shopping.MapGet("/orders", async (HttpContext context, StoreService store) =>
        {
            var cartId = await store.FindCartAsync(GetOwner(context));
            return Results.Ok(cartId is long id ? await store.GetOrdersAsync(id) : []);
        });
        shopping.MapGet("/orders/{orderId:int}", async (int orderId, HttpContext context, StoreService store) =>
        {
            var cartId = await store.FindCartAsync(GetOwner(context));
            var orders = cartId is long id ? await store.GetOrdersAsync(id, orderId) : [];
            return orders.Count == 0 ? Results.NotFound(new ApiError("Order not found")) : Results.Ok(orders[0]);
        });
        shopping.MapPost("/orders", async (OrderInput? input, HttpContext context, StoreService store) =>
        {
            var customer = input?.Customer;
            if (!IsValidCustomer(customer))
                return Results.BadRequest(new ApiError("Valid name, email, Lootify username, platform, and region are required"));
            var cartId = await store.FindCartAsync(GetOwner(context));
            if (cartId is null)
                return Results.BadRequest(new ApiError("Cart is empty"));
            var result = await store.CreateOrderAsync(cartId.Value, customer!);
            return result.Error is null ? Results.Created($"/orders/{result.Order!.Id}", result.Order)
                : Results.BadRequest(new ApiError(result.Error));
        });
    }

    private static CartOwner GetOwner(HttpContext context, bool createGuest = false)
    {
        if (int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return new CartOwner(userId, null);
        if (Guid.TryParseExact(context.Request.Cookies[GuestCookie], "N", out var guestKey) && guestKey != Guid.Empty)
            return new CartOwner(null, guestKey);
        if (!createGuest)
            return new CartOwner(null, null);

        guestKey = Guid.NewGuid();
        context.Response.Cookies.Append(GuestCookie, guestKey.ToString("N"), new CookieOptions
        {
            Path = "/",
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            MaxAge = TimeSpan.FromDays(30)
        });
        return new CartOwner(null, guestKey);
    }

    private static bool IsValidCustomer(CustomerInput? customer) =>
        customer is not null &&
        HasText(customer.FirstName, 100) && HasText(customer.LastName, 100) &&
        HasText(customer.Email, 254) && new EmailAddressAttribute().IsValid(customer.Email) &&
        HasText(customer.LootifyUsername, 100) && HasText(customer.Platform, 50) && HasText(customer.Region, 50) &&
        (customer.GameAccountId?.Length ?? 0) <= 128;

    private static bool HasText(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximumLength;

    private sealed record QuantityInput(int Quantity);
}
