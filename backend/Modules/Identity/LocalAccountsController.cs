using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Identity;

[ApiController, Route("api/v1")]
public sealed class LocalAccountsController(OperationsDbContext db, Access access, Changes changes,
    IConfiguration configuration, IHostEnvironment environment,
    IPasswordHasher<LocalCredential>? hasher = null) : ControllerBase
{
    [HttpPost("accounts/local")]
    [ProducesResponseType<LocalAccountCreatedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(LocalAccountRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        RequireLocal();
        if (!await db.People.AnyAsync(p => p.Id == request.PersonId && p.DeletedAt == null, ct)) throw DomainException.NotFound();
        return await ProvisionAsync(request, null, ct);
    }

    [HttpPost("buildings/{buildingId:guid}/resident-invitations/local")]
    [ProducesResponseType<LocalAccountCreatedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Invite(Guid buildingId, LocalAccountRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        RequireLocal();
        await access.RequireResidentPersonAsync(buildingId, request.PersonId, ct);
        return await ProvisionAsync(request, buildingId, ct);
    }

    private void RequireLocal()
    {
        if (!LocalAuthentication.Enabled(configuration, environment)) throw DomainException.NotFound();
    }

    private async Task<IActionResult> ProvisionAsync(LocalAccountRequest request, Guid? residentBuilding, CancellationToken ct)
    {
        var userName = request.UserName.Trim();
        var normalized = userName.ToUpperInvariant();
        if (await db.LocalCredentials.AnyAsync(c => c.NormalizedUserName == normalized, ct))
            throw DomainException.Conflict("username_in_use", "Choose a different local username.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await access.LockActivePersonAsync(request.PersonId, ct);
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.PersonId == request.PersonId, ct);
        if (account is not null && (residentBuilding != null || !account.Enabled ||
            await db.LocalCredentials.AnyAsync(c => c.UserAccountId == account.Id, ct)))
            throw DomainException.Conflict("account_exists", "This person already has an account. Use their existing login or ask an administrator to manage it.");
        if (account is null)
        {
            account = new UserAccount { PersonId = request.PersonId, ObjectId = Guid.NewGuid() };
            db.Accounts.Add(account);
        }
        var credential = new LocalCredential { UserAccountId = account.Id, UserName = userName, NormalizedUserName = normalized };
        credential.PasswordHash = (hasher ?? throw new InvalidOperationException("Local password hashing is not configured."))
            .HashPassword(credential, request.Password);
        db.LocalCredentials.Add(credential);
        if (residentBuilding is { } building)
        {
            db.Roles.Add(new RoleAssignment { UserAccountId = account.Id, Role = Role.Resident, BuildingId = building });
            changes.Notify($"resident-local-invited:{account.Id}:{building}", "resident.invited", building, account.Id);
        }
        await changes.RecordAsync("account.local_provisioned", account.Id, residentBuilding, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        var location = residentBuilding is { } buildingId
            ? $"/api/v1/buildings/{buildingId}/resident-invitations/{account.Id}"
            : $"/api/v1/accounts/{account.Id}/local";
        return Created(location, new LocalAccountCreatedResponse(account.Id, userName, EmailSent: false));
    }
}

public sealed record LocalAccountCreatedResponse(Guid Id, string UserName, bool EmailSent);
public sealed record LocalAccountRequest(Guid PersonId,
    [Required, StringLength(64, MinimumLength = 1), RegularExpression(@"[a-zA-Z0-9._-]+")] string UserName,
    [Required, StringLength(128, MinimumLength = 8)] string Password);
