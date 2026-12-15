using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace BuildingOperations.Shared;

public static class MicrosoftAuthentication
{
    public static void Configure(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var tenant = configuration["Entra:TenantId"];
        var client = configuration["Entra:ClientId"];
        var secret = configuration["Entra:ClientSecret"];
        var origin = configuration["Auth:PublicOrigin"];
        if (!environment.IsEnvironment("Testing") &&
            (!Guid.TryParse(tenant, out _) || !Guid.TryParse(client, out _) || string.IsNullOrWhiteSpace(secret) ||
             !Uri.TryCreate(origin, UriKind.Absolute, out var address) || address.Scheme != "https" ||
             address.AbsolutePath != "/" || !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment)))
            throw new InvalidOperationException("Configure Entra:TenantId, Entra:ClientId, Entra:ClientSecret and an HTTPS Auth:PublicOrigin for server-side Microsoft sign-in.");
        services.AddAuthentication().AddOpenIdConnect("Microsoft", options =>
        {
            options.Authority = $"https://login.microsoftonline.com/{tenant}/v2.0";
            options.ClientId = string.IsNullOrEmpty(client) ? "test-client" : client;
            options.ClientSecret = secret;
            options.SignInScheme = SessionAuthentication.Scheme;
            options.ResponseType = "code";
            options.ResponseMode = "query";
            options.UsePkce = true;
            options.SaveTokens = false;
            options.UseTokenLifetime = false;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.CallbackPath = "/api/v1/auth/microsoft/callback";
            options.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(5);
            options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;
            options.NonceCookie.SameSite = SameSiteMode.Lax;
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = true;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = $"https://login.microsoftonline.com/{tenant}/v2.0",
                ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
                NameClaimType = "oid", ClockSkew = TimeSpan.FromMinutes(1)
            };
            options.Events = new OpenIdConnectEvents
            {
                OnRedirectToIdentityProvider = context =>
                {
                    context.ProtocolMessage.RedirectUri = $"{origin?.TrimEnd('/')}/api/v1/auth/microsoft/callback";
                    context.ProtocolMessage.Prompt = "select_account";
                    return Task.CompletedTask;
                },
                OnTicketReceived = async context =>
                {
                    var principal = context.Principal!;
                    if (principal.FindFirstValue("tid") != tenant ||
                        !Guid.TryParse(principal.FindFirstValue("oid"), out var oid))
                    { context.HandleResponse(); await SignInFailureAsync(context.Response); return; }
                    var scoped = context.HttpContext.RequestServices;
                    var db = scoped.GetRequiredService<OperationsDbContext>();
                    var account = await db.Accounts.SingleOrDefaultAsync(a => a.ObjectId == oid && a.Enabled, context.HttpContext.RequestAborted);
                    if (account is null) { context.HandleResponse(); await SignInFailureAsync(context.Response); return; }
                    var name = await db.People.Where(p => p.Id == account.PersonId).Select(p => p.DisplayName).SingleAsync();
                    var ticket = await scoped.GetRequiredService<SessionService>().CreateAsync(context.HttpContext, account, name, context.HttpContext.RequestAborted);
                    context.Principal = ticket.Principal;
                    context.Properties = ticket.Properties;
                },
                OnRemoteFailure = async context =>
                {
                    context.HandleResponse();
                    await SignInFailureAsync(context.Response);
                }
            };
        });
    }

    private static async Task SignInFailureAsync(HttpResponse response)
    {
        await response.HttpContext.RequestServices.GetRequiredService<AuditFailureWriter>().WriteAsync(
            response.HttpContext, new AuditOperationAttribute("session.signed_in", nameof(UserAccount)),
            401, "microsoft_sign_in_failed");
        response.StatusCode = 401;
        response.Headers.CacheControl = "no-store";
        var context = response.HttpContext;
        if (context.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
            statusPages.Enabled = false;
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(MicrosoftAuthentication))
            .LogWarning("Microsoft sign-in failed ({CorrelationId})", context.TraceIdentifier);
        await context.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = 401,
                Title = "microsoft_sign_in_failed",
                Type = "urn:building-operations:problem:microsoft_sign_in_failed",
                Detail = "Sign in again or ask an administrator to verify your enabled account and sign-in configuration."
            }
        });
    }
}
