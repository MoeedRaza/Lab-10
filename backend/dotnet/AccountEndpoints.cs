using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

public static class AccountEndpoints
{
    public static void MapAccountEndpoints(this WebApplication app)
    {
        var accounts = app.MapGroup("/auth").RequireCors("StoreSession")
            .AddEndpointFilter((context, next) =>
            {
                var http = context.HttpContext;
                http.Response.Headers.CacheControl = "no-store";
                if (HttpMethods.IsPost(http.Request.Method) && !http.Request.HasJsonContentType())
                    return ValueTask.FromResult<object?>(
                        Results.Json(new ApiError("A JSON request is required"), statusCode: 415));
                return next(context);
            });
        accounts.MapPost("/signup", SignUpAsync).RequireRateLimiting("AccountAttempts");
        accounts.MapPost("/login", LoginAsync).RequireRateLimiting("AccountAttempts");
        accounts.MapGet("/me", (HttpContext context) =>
        {
            var username = context.User.Identity?.Name;
            return username is null
                ? Results.Json(new ApiError("You are not signed in"), statusCode: 401)
                : Results.Ok(new { username });
        });
        accounts.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> SignUpAsync(SignUpInput? input, AccountService accounts, HttpContext context)
    {
        var username = input?.Username?.Trim();
        var email = input?.Email?.Trim();
        var password = input?.Password;
        if (username is null || !Regex.IsMatch(username, @"\A[A-Za-z0-9_-]{3,32}\z"))
            return Results.BadRequest(new ApiError("Use 3–32 letters, numbers, underscores, or hyphens for your username."));
        if (string.IsNullOrEmpty(email) || email.Length > 254 || !new EmailAddressAttribute().IsValid(email))
            return Results.BadRequest(new ApiError("Enter a valid email address."));
        if (password is null || password.Length is < 12 or > 128)
            return Results.BadRequest(new ApiError("Use a password between 12 and 128 characters."));

        var account = await accounts.RegisterAsync(username, email, password);
        if (account is null)
            return Results.Conflict(new ApiError("That username or email is already in use."));

        await SignInAsync(context, account);
        return Results.Created("/auth/me", new { account.Username });
    }

    private static async Task<IResult> LoginAsync(LoginInput? input, AccountService accounts, HttpContext context)
    {
        var username = input?.Username?.Trim();
        var password = input?.Password;
        if (!string.IsNullOrEmpty(username) && username.Length <= 32 && !string.IsNullOrEmpty(password) && password.Length <= 128)
        {
            var account = await accounts.LoginAsync(username, password);
            if (account is not null)
            {
                await SignInAsync(context, account);
                return Results.Ok(new { account.Username });
            }
        }
        return Results.Json(new ApiError("Invalid username or password."), statusCode: 401);
    }

    private static Task SignInAsync(HttpContext context, StoreAccount account)
    {
        var scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()), new Claim(ClaimTypes.Name, account.Username)], scheme);
        return context.SignInAsync(scheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
    }

    private sealed record SignUpInput(string? Username, string? Email, string? Password);
    private sealed record LoginInput(string? Username, string? Password);
}
