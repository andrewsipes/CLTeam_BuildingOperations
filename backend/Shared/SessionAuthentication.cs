using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public sealed record SessionPolicy(TimeSpan IdleTimeout, TimeSpan MaximumLifetime)
{
    public static SessionPolicy Read(IConfiguration configuration)
    {
        var idle = configuration.GetValue("Auth:IdleTimeoutMinutes", 30);
        var maximum = configuration.GetValue("Auth:MaximumLifetimeMinutes", 60);
        if (idle < 1 || maximum < idle || maximum > 1440)
            throw new InvalidOperationException("Session limits require 1 <= idle timeout <= maximum lifetime <= 1440 minutes.");
        return new(TimeSpan.FromMinutes(idle), TimeSpan.FromMinutes(maximum));
    }
}

public static class SessionAuthentication
{
    public const string Scheme = "Session";
    public const string CookieName = "__Host-buildingops.session";
    public const string CsrfHeader = "X-CSRF-TOKEN";
    public const string SessionClaim = "buildingops_session";
    public const string ExpiryHeader = "X-Session-Expires-At";

    public static void Configure(IServiceCollection services, SessionPolicy policy, bool localHttp)
    {
        services.AddSingleton(policy);
        services.AddScoped<SessionService>();
        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfHeader;
            options.Cookie.Name = localHttp ? "buildingops.local.csrf" : "__Host-buildingops.csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = localHttp ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = Scheme;
            options.DefaultSignInScheme = Scheme;
            options.DefaultChallengeScheme = Scheme;
        }).AddCookie(Scheme, options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = policy.MaximumLifetime;
            options.SlidingExpiration = false;
            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; },
                OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; },
                OnValidatePrincipal = async context =>
                {
                    if (!await context.HttpContext.RequestServices.GetRequiredService<SessionService>()
                        .ValidateAsync(context.HttpContext, context.Principal!, context.HttpContext.RequestAborted))
                        context.RejectPrincipal();
                }
            };
        });
    }
}

public sealed class SessionService(OperationsDbContext db, TimeProvider time, SessionPolicy policy)
{
    public async Task<AuthenticationTicket> CreateAsync(HttpContext context, UserAccount account, string name, CancellationToken ct)
    {
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct) : null;
        if (!await db.Accounts.FromSqlInterpolated(
                $"SELECT * FROM [Accounts] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {account.Id} AND [Enabled] = 1")
            .AsNoTracking().AnyAsync(a => db.People.Any(p => p.Id == a.PersonId && p.DeletedAt == null), ct))
            throw new DomainException(401, "account_disabled", "An enabled account is required to sign in.");
        await RevokeAsync(context.User, ct);
        var now = time.GetUtcNow();
        var session = new UserSession
        {
            UserAccountId = account.Id,
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + policy.MaximumLifetime
        };
        db.Sessions.Add(session);
        db.Audit.Add(new AuditEntry
        {
            ActorId = account.Id,
            ActorType = "Account",
            EntityType = nameof(UserAccount),
            Action = "session.signed_in",
            ResourceId = account.Id,
            At = now,
            CorrelationId = context.TraceIdentifier,
            ChangesJson = "{\"before\":{\"signedIn\":false},\"after\":{\"signedIn\":true}}"
        });
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
            AuditRequestState.MarkCommitted(context);
        }
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()), new Claim(ClaimTypes.Name, name),
            new Claim(SessionAuthentication.SessionClaim, session.Id.ToString())
        ], SessionAuthentication.Scheme));
        SetDeadline(context, now, session.ExpiresAt);
        return new AuthenticationTicket(principal, new AuthenticationProperties
        {
            IssuedUtc = now,
            ExpiresUtc = session.ExpiresAt,
            IsPersistent = true,
            AllowRefresh = false
        }, SessionAuthentication.Scheme);
    }

    public async Task<bool> ValidateAsync(HttpContext context, ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!Guid.TryParse(principal.FindFirstValue(SessionAuthentication.SessionClaim), out var id) ||
            !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId)) return false;
        var now = time.GetUtcNow();
        var cutoff = now - policy.IdleTimeout;
        var query = db.Sessions.Where(s => s.Id == id && s.UserAccountId == accountId && s.RevokedAt == null &&
            s.ExpiresAt > now && s.LastSeenAt > cutoff && db.Accounts.Any(a => a.Id == accountId && a.Enabled &&
                db.People.Any(p => p.Id == a.PersonId && p.DeletedAt == null)));
        var session = await query.AsNoTracking().SingleOrDefaultAsync(ct);
        if (session is null) return false;
        if (await query.ExecuteUpdateAsync(update => update.SetProperty(s => s.LastSeenAt,
            s => s.LastSeenAt < now ? now : s.LastSeenAt), ct) != 1) return false;
        SetDeadline(context, now, session.ExpiresAt);
        return true;
    }

    public async Task RevokeAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!Guid.TryParse(principal.FindFirstValue(SessionAuthentication.SessionClaim), out var id)) return;
        await db.Sessions.Where(s => s.Id == id && s.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(s => s.RevokedAt, time.GetUtcNow()), ct);
    }

    private void SetDeadline(HttpContext context, DateTimeOffset now, DateTimeOffset absolute)
    {
        var idle = now + policy.IdleTimeout;
        context.Response.Headers[SessionAuthentication.ExpiryHeader] = (idle < absolute ? idle : absolute).ToString("O");
        context.Response.Headers.CacheControl = "no-store";
    }
}
