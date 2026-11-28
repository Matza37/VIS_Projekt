using Drevovyroba.Web;
using Drevovyroba.Web.Endpoints;
using Drevovyroba.Infrastructure;
using Drevovyroba.Infrastructure.Configuration;
using Microsoft.AspNetCore.Authentication.Cookies;

// IS Dřevovýroba – webový e-shop pro zákazníky (Minimal API + statické HTML/JS).
// Parametry: --storage sql|json   --external stub|gateway   --reset

var builder = WebApplication.CreateBuilder(args);

var app = new AppServices(AppConfig.Load(args));
app.EnsureData();
builder.Services.AddSingleton(app);
builder.Services.AddHostedService<TimeActorService>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "drevovyroba.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        // API vrací 401/403 místo přesměrování na přihlašovací stránku
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
    });
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");

var web = builder.Build();

web.UseMiddleware<ErrorHandlingMiddleware>();
web.UseDefaultFiles();
web.UseStaticFiles();
web.UseAuthentication();
web.UseAuthorization();

web.MapApi();

web.Logger.LogInformation("IS Dřevovýroba – e-shop běží. Úložiště: {Storage}", app.DataStore.Name);
web.Run();
