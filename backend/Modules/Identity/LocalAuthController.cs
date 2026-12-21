using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Identity;

[ApiController, Route("api/v1/auth"), AllowAnonymous]
public sealed class LocalAuthController(OperationsDbContext db, IConfiguration configuration, IHostEnvironment environment,
    SessionService sessions, TimeProvider time,
    IPasswordHasher<LocalCredential>? hasher = null) : ControllerBase
{
    private static readonly LocalCredential Dummy = new();
    private static readonly string DummyHash = new PasswordHasher<LocalCredential>()
        .HashPassword(Dummy, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    [HttpGet("csrf")]
    public IActionResult Csrf()
    {
        Response.Headers.CacheControl = "no-store";
        var antiforgery = HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
        return Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });
    }

    [HttpGet("session")]
    [ProducesResponseType<SessionResponse>(StatusCodes.Status200OK)]
    public IActionResult Session()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(new SessionResponse(User.Identity?.IsAuthenticated == true, User.Identity?.Name ?? ""));
    }

    [HttpPost("login"), EnableRateLimiting("login")]
    [AuditOperation("session.signed_in", nameof(UserAccount))]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        RequireLocal();
        var normalized = request.UserName.Trim().ToUpperInvariant();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var credential = await db.LocalCredentials.FromSqlInterpolated(
            $"SELECT * FROM [LocalCredentials] WITH (UPDLOCK, HOLDLOCK) WHERE [NormalizedUserName] = {normalized}")
            .SingleOrDefaultAsync(ct);
        var passwordHasher = hasher ?? throw new InvalidOperationException("Local password hashing is not configured.");
        var result = passwordHasher.VerifyHashedPassword(credential ?? Dummy, credential?.PasswordHash ?? DummyHash, request.Password);
        var now = time.GetUtcNow();
        var account = credential is null ? null : await db.Accounts.SingleAsync(a => a.Id == credential.UserAccountId, ct);
        if (credential is null || account?.Enabled != true || credential.LockedUntil > now ||
            result == PasswordVerificationResult.Failed)
        {
            if (credential is not null && credential.LockedUntil <= now)
            {
                credential.FailedAttempts = 0;
                credential.LockedUntil = null;
            }
            if (credential is not null && !(credential.LockedUntil > now))
            {
                credential.FailedAttempts++;
                if (credential.FailedAttempts >= 5) credential.LockedUntil = now.AddMinutes(5);
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            throw new DomainException(401, "invalid_credentials", "Invalid username or password, or the account is temporarily locked.");
        }
        credential.FailedAttempts = 0;
        credential.LockedUntil = null;
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
            credential.PasswordHash = passwordHasher.HashPassword(credential, request.Password);
        await db.SaveChangesAsync(ct);
        var ticket = await sessions.CreateAsync(HttpContext, account, credential.UserName, ct);
        await tx.CommitAsync(ct);
        AuditRequestState.MarkCommitted(HttpContext);
        await HttpContext.SignInAsync(ticket.AuthenticationScheme, ticket.Principal, ticket.Properties);
        return Ok(new LoginResponse(credential.UserName));
    }

    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        await sessions.RevokeAsync(User, ct);
        await HttpContext.SignOutAsync(LocalAuthentication.Scheme);
        Response.Headers.Remove(SessionAuthentication.ExpiryHeader);
        return NoContent();
    }

    [HttpGet("microsoft")]
    public IActionResult MicrosoftSignIn([FromQuery] string? next, [FromQuery] string? repair, [FromQuery] string? buildingId,
        [FromQuery] string? unit = null, [FromQuery] string? leaseId = null)
    {
        if (LocalAuthentication.Enabled(configuration, environment)) throw DomainException.NotFound();
        return Challenge(new AuthenticationProperties { RedirectUri = WorkspaceSignInDestination(next, repair, buildingId, unit, leaseId) }, "Microsoft");
    }

    private static string WorkspaceSignInDestination(string? next, string? repair, string? buildingId, string? unit, string? leaseId)
    {
        if (next is not ("dashboard" or "properties" or "map" or "residents" or "work-orders" or
            "billing" or "announcements" or "notifications" or "audit" or "administration" or "settings"))
            return "/";

        var path = next == "work-orders" && Guid.TryParseExact(repair, "D", out var id)
            ? $"/work-orders/{id:D}" : next == "map" && Guid.TryParseExact(unit, "D", out var unitId)
                ? $"/map/{unitId:D}" : $"/{next}";
        var target = Guid.TryParseExact(buildingId, "D", out var building)
            ? QueryString.Create("buildingId", building.ToString("D")) : QueryString.Empty;
        if (next == "residents" && Guid.TryParseExact(leaseId, "D", out var lease))
            target = target.Add("leaseId", lease.ToString("D"));
        return path + target;
    }

    private void RequireLocal()
    {
        if (!LocalAuthentication.Enabled(configuration, environment)) throw DomainException.NotFound();
        Response.Headers.CacheControl = "no-store";
    }
}

public sealed record LoginRequest([Required, StringLength(64)] string UserName, [Required, StringLength(128)] string Password);
public sealed record SessionResponse(bool SignedIn, string Name);
public sealed record LoginResponse(string Name);
