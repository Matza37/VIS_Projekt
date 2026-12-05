using Drevovyroba.Web;
using Drevovyroba.Web.Endpoints;
using Drevovyroba.Infrastructure;
using Drevovyroba.Infrastructure.Configuration;
using Microsoft.AspNetCore.Authentication.Cookies;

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
