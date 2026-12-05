using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Drevovyroba.Web.Endpoints;

public static class ApiEndpoints
{
    public static void MapApi(this WebApplication web)
    {
        var api = web.MapGroup("/api");
        var secured = api.MapGroup("").AddEndpointFilter<AntiforgeryFilter>();

        api.MapGet("/antiforgery", (HttpContext ctx, IAntiforgery af) => new { token = af.GetAndStoreTokens(ctx).RequestToken });

        api.MapGet("/products", (AppServices app, string? search, string? type, string? material, decimal? priceFrom, decimal? priceTo) =>
            app.Catalog.GetProducts(new ProductFilter(search, type, material, priceFrom, priceTo)));
        api.MapGet("/products/{id:int}", (AppServices app, int id) => app.Catalog.GetProduct(id));

        secured.MapPost("/auth/register", async (HttpContext ctx, AppServices app, RegisterCustomerDto dto) =>
        {
            var user = app.Auth.RegisterCustomer(dto);
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, UserClaims.ToPrincipal(user));
            return Results.Ok(new { user.Login, user.DisplayName });
        });
        secured.MapPost("/auth/login", async (HttpContext ctx, AppServices app, LoginDto dto) =>
        {
            var user = app.Auth.Login(dto.Login, dto.Password);
            if (user.Role != Role.Customer) throw new DomainException("Do e-shopu se přihlašují zákazníci. Zaměstnanci používají konzolovou aplikaci.");
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, UserClaims.ToPrincipal(user));
            return Results.Ok(new { user.Login, user.DisplayName });
        });
        secured.MapPost("/auth/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok();
        });
        api.MapGet("/auth/me", (HttpContext ctx) => ctx.Current() is { } u
            ? Results.Ok(new { u.Login, u.DisplayName, Role = u.Role.ToString() })
            : Results.Ok(new { Login = (string?)null, DisplayName = (string?)null, Role = (string?)null }));

        secured.MapPost("/orders/quote", (HttpContext ctx, AppServices app, QuoteRequestDto dto) =>
            app.Orders.CreateQuote(ctx.RequireUser(), dto with { CustomerId = null }));
        secured.MapPost("/orders", (HttpContext ctx, AppServices app, PlaceOrderDto dto) =>
            app.Orders.PlaceOrder(ctx.RequireUser(), dto));

        api.MapGet("/orders/my", (HttpContext ctx, AppServices app) => app.Orders.GetMyOrders(ctx.RequireUser()));
        api.MapGet("/orders/{id:int}", (HttpContext ctx, AppServices app, int id) => app.Orders.GetOrderDetail(ctx.RequireUser(), id));

        api.MapGet("/profile", (HttpContext ctx, AppServices app) => app.Customers.GetProfile(ctx.RequireUser()));
        secured.MapPut("/profile", (HttpContext ctx, AppServices app, ProfileDto dto) => app.Customers.UpdateProfile(ctx.RequireUser(), dto));

        api.MapGet("/info", (AppServices app) => new { storage = app.DataStore.Name, external = app.External.Mode });
    }
}
