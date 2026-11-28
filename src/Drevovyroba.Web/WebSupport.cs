using System.Security.Claims;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Security;
using Drevovyroba.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;

namespace Drevovyroba.Web;

/// <summary>Převod doménových výjimek na HTTP odpovědi (UI dostane jen bezpečnou hlášku).</summary>
public sealed class ErrorHandlingMiddleware(RequestDelegate next, AppServices app)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (Exception ex) when (!ctx.Response.HasStarted)
        {
            var (status, message) = ex switch
            {
                AuthorizationException a => (403, a.Message),
                NotFoundException n => (404, n.Message),
                DomainException d => (400, d.Message),
                AntiforgeryValidationException => (400, "Neplatný bezpečnostní token formuláře. Obnovte stránku."),
                BadHttpRequestException => (400, "Neplatný požadavek."),
                _ => (500, "Nastala technická chyba. Zkuste to prosím později.")
            };
            if (status == 500) app.Logger.Error($"{ctx.Request.Method} {ctx.Request.Path}", ex);
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(new { error = message });
        }
    }
}

public static class UserClaims
{
    public static ClaimsPrincipal ToPrincipal(CurrentUser u) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, u.Id?.ToString() ?? ""),
        new Claim(ClaimTypes.Name, u.Login),
        new Claim(ClaimTypes.Role, u.Role.ToString()),
        new Claim("display_name", u.DisplayName)
    ], Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme));

    /// <summary>Přihlášený uživatel z cookie (null = nepřihlášen).</summary>
    public static CurrentUser? Current(this HttpContext ctx)
    {
        var p = ctx.User;
        if (p.Identity?.IsAuthenticated != true) return null;
        return new CurrentUser(int.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null,
            p.FindFirstValue(ClaimTypes.Name) ?? "", Enum.Parse<Role>(p.FindFirstValue(ClaimTypes.Role) ?? nameof(Role.Customer)),
            p.FindFirstValue("display_name") ?? "");
    }

    public static CurrentUser RequireUser(this HttpContext ctx) => ctx.Current() ?? throw new AuthorizationException("Nejste přihlášen.");
}

/// <summary>Filtr endpointů: ověří antiforgery token v hlavičce X-CSRF-TOKEN (ochrana proti CSRF).</summary>
public sealed class AntiforgeryFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        await antiforgery.ValidateRequestAsync(context.HttpContext);
        return await next(context);
    }
}

/// <summary>Aktor Čas: na pozadí pravidelně spouští UC-20 a UC-21 (interval v appsettings.json, 0 = vypnuto).</summary>
public sealed class TimeActorService(AppServices app) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = app.Config.TimeActorIntervalMinutes;
        if (minutes <= 0) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var a = app.Inventory.RunMinimumStockCheck(CurrentUser.System);
                var b = app.Logistics.RecalculateDelayedOrders(CurrentUser.System);
                app.Logger.Info("TimeActor", $"{a.Message} | {b.Message}");
            }
            catch (Exception ex) { app.Logger.Error("TimeActor", ex); }
        }
    }
}
