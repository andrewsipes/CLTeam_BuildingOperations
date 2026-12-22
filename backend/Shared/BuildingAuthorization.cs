using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public static class BuildingPolicies
{
    public const string Manager = "BuildingManager";
    public const string PropertyEditor = "PropertyEditor";

    internal static void Configure(AuthorizationOptions options)
    {
        options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        options.AddPolicy(Manager, policy =>
            policy.RequireAuthenticatedUser().AddRequirements(new BuildingAccessRequirement(false)));
        options.AddPolicy(PropertyEditor, policy =>
            policy.RequireAuthenticatedUser().AddRequirements(new BuildingAccessRequirement(true)));
    }
}

internal sealed record BuildingAccessRequirement(bool AllowAdministrator) : IAuthorizationRequirement;
public sealed record BuildingAccessResource(Guid BuildingId, CancellationToken CancellationToken);

internal sealed class BuildingAccessHandler(CurrentAccount accounts, OperationsDbContext db)
    : AuthorizationHandler<BuildingAccessRequirement, BuildingAccessResource>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,
        BuildingAccessRequirement requirement, BuildingAccessResource resource)
    {
        var account = await accounts.FindAsync(context.User, resource.CancellationToken);
        if (account is not null && await db.Roles.AnyAsync(r => r.UserAccountId == account.Id &&
            (r.Role == Role.BuildingManager && r.BuildingId == resource.BuildingId ||
             requirement.AllowAdministrator && r.Role == Role.Administrator), resource.CancellationToken))
            context.Succeed(requirement);
    }
}

public sealed class CurrentAccount(OperationsDbContext db)
{
    private ClaimsPrincipal? resolvedPrincipal;
    private UserAccount? account;

    public async Task<UserAccount?> FindAsync(ClaimsPrincipal? principal, CancellationToken ct)
    {
        if (principal?.Identity?.IsAuthenticated != true) return null;
        if (ReferenceEquals(resolvedPrincipal, principal)) return account;
        var local = principal.Identity.AuthenticationType == LocalAuthentication.Scheme;
        if (!Guid.TryParse(principal.FindFirstValue(local ? ClaimTypes.NameIdentifier : "oid"), out var id))
            return null;
        account = await db.Accounts.SingleOrDefaultAsync(x => (local ? x.Id == id : x.ObjectId == id) && x.Enabled &&
            db.People.Any(p => p.Id == x.PersonId && p.DeletedAt == null), ct);
        resolvedPrincipal = principal;
        return account;
    }
}
