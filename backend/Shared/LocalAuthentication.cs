using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public static class LocalAuthentication
{
    public const string Scheme = "Local";
    public const string CookieName = "buildingops.local";
    public const string CsrfHeader = "X-CSRF-TOKEN";

    public static bool Enabled(IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = configuration["Auth:Mode"] ?? "Entra";
        if (mode is not ("Local" or "Entra"))
            throw new InvalidOperationException("Auth:Mode must be Local or Entra.");
        if (mode == "Local" && !environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("Local authentication is restricted to Development and Testing.");
        return mode == "Local";
    }

    public static void Configure(IServiceCollection services)
    {
        services.AddAntiforgery(options => options.HeaderName = CsrfHeader);
        services.AddScoped<IPasswordHasher<LocalCredential>, PasswordHasher<LocalCredential>>();
        services.AddAuthentication(Scheme).AddCookie(Scheme, options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; },
                OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; },
                OnValidatePrincipal = async context =>
                {
                    var db = context.HttpContext.RequestServices.GetRequiredService<OperationsDbContext>();
                    if (!Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ||
                        !await db.Accounts.AnyAsync(a => a.Id == id && a.Enabled, context.HttpContext.RequestAborted))
                        context.RejectPrincipal();
                }
            };
        });
    }
}
