using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Identity;

[ApiController, Route("api/v1")]
public sealed class IdentityController(OperationsDbContext db, Access access, Changes changes,
    IConfiguration configuration, IHostEnvironment environment, TimeProvider time) : ControllerBase
{
    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var account = await access.AccountAsync(ct);
        return Ok(new
        {
            account.Id,
            account.PersonId,
            LocalAccountsEnabled = LocalAuthentication.Enabled(configuration, environment),
            Roles = await db.Roles.Where(r => r.UserAccountId == account.Id)
                .Select(r => new { r.Id, r.Role, r.BuildingId }).ToListAsync(ct)
        });
    }

    [HttpGet("me/profile")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<SelfProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<ActionResult<SelfProfileResponse>> SelfProfile(
        [FromQuery, BindRequired] Guid expectedAccountId, CancellationToken ct)
    {
        var account = await access.AccountAsync(ct);
        if (account.Id != expectedAccountId) throw DomainException.Forbidden();
        var profile = await db.People.AsNoTracking()
            .Where(p => p.Id == account.PersonId && p.DeletedAt == null)
            .Select(p => new SelfProfileResponse(p.DisplayName, p.Email, p.Phone))
            .SingleOrDefaultAsync(ct) ?? throw DomainException.Forbidden();
        return Ok(profile);
    }

    [HttpPost("people")]
    [ProducesResponseType<PersonCreatedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreatePerson(PersonRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var person = new Person
        {
            DisplayName = request.DisplayName.Trim(),
            Email = request.Email.Trim(),
            Phone = request.Phone.Trim()
        };
        db.People.Add(person);
        await changes.RecordAsync("person.created", person.Id, null, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/people/{person.Id}", PersonCreatedResponse.From(person));
    }

    [HttpGet("people")]
    [ProducesResponseType<Page<PersonDirectoryResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> People(CancellationToken ct, int page = 1, int pageSize = 25,
        [RegularExpression("^(management|residents)$")] string? group = null,
        [StringLength(254)] string? q = null,
        [RegularExpression("^(name|name-desc|email)$")] string sort = "name")
    {
        await access.RequireAdminAsync(ct);
        var people = db.People.AsNoTracking().Where(p => p.DeletedAt == null);
        var management = db.People.Where(p => db.Ownerships.Any(o => o.PersonId == p.Id) ||
            db.Accounts.Any(a => a.PersonId == p.Id && db.Roles.Any(r => r.UserAccountId == a.Id &&
                (r.Role == Role.Administrator || r.Role == Role.BuildingManager || r.Role == Role.Technician))))
            .Select(p => p.Id);
        if (group == "management") people = people.Where(p => management.Contains(p.Id));
        if (group == "residents") people = people.Where(p => !management.Contains(p.Id) ||
            db.Members.Any(m => m.PersonId == p.Id) ||
            db.Accounts.Any(a => a.PersonId == p.Id && db.Roles.Any(r => r.UserAccountId == a.Id && r.Role == Role.Resident)));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var search = q.Trim();
            people = people.Where(p => p.DisplayName.Contains(search) || p.Email.Contains(search) || p.Phone.Contains(search) ||
                db.Accounts.Any(a => a.PersonId == p.Id && db.LocalCredentials.Any(c => c.UserAccountId == a.Id && c.UserName.Contains(search))));
        }
        var ordered = sort switch
        {
            "name-desc" => people.OrderByDescending(p => p.DisplayName).ThenBy(p => p.Id),
            "email" => people.OrderBy(p => p.Email).ThenBy(p => p.Id),
            _ => people.OrderBy(p => p.DisplayName).ThenBy(p => p.Id)
        };
        return Ok(await DirectoryPeople(ordered).PageAsync(page, pageSize, ct));
    }

    [HttpGet("people/{id:guid}")]
    [ProducesResponseType<PersonDirectoryResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PersonDetails(Guid id, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        return Ok(await DirectoryPeople(db.People.AsNoTracking().Where(p => p.Id == id && p.DeletedAt == null)).SingleOrDefaultAsync(ct)
            ?? throw DomainException.NotFound());
    }

    private IQueryable<PersonDirectoryResponse> DirectoryPeople(IQueryable<Person> people) =>
        people.Select(p => new PersonDirectoryResponse(p.Id, p.DisplayName, p.Email, p.Phone, p.Version,
            db.Ownerships.Any(o => o.PersonId == p.Id),
            db.Members.Any(m => m.PersonId == p.Id) ||
                db.Accounts.Any(a => a.PersonId == p.Id && db.Roles.Any(r => r.UserAccountId == a.Id && r.Role == Role.Resident)),
            db.Accounts.Where(a => a.PersonId == p.Id).Select(a => new DirectoryAccountResponse(a.Id, a.Enabled, a.Version,
                db.LocalCredentials.Where(c => c.UserAccountId == a.Id).Select(c => c.UserName).FirstOrDefault())).FirstOrDefault()));

    [HttpPut("people/{id:guid}")]
    [ProducesResponseType<PersonCreatedResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePerson(Guid id, UpdatePersonRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var person = await db.People.SingleOrDefaultAsync(p => p.Id == id && p.DeletedAt == null, ct) ?? throw DomainException.NotFound();
        db.Entry(person).Property(p => p.Version).OriginalValue = request.Version;
        person.DisplayName = request.DisplayName.Trim();
        person.Email = request.Email.Trim();
        person.Phone = request.Phone.Trim();
        db.Entry(person).Property(p => p.DisplayName).IsModified = true;
        await changes.RecordAsync("person.updated", person.Id, person.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(PersonCreatedResponse.From(person));
    }

    [HttpDelete("people/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeletePerson(Guid id, VersionRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var actor = await access.AccountAsync(ct);
        if (actor.PersonId == id)
            throw DomainException.Conflict("self_delete", "Administrators cannot delete their own contact.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var person = await access.LockActivePersonAsync(id, ct);
        db.Entry(person).Property(p => p.Version).OriginalValue = request.Version;
        person.DeletedAt = time.GetUtcNow();
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.PersonId == id, ct);
        if (account is not null)
        {
            account.Enabled = false;
            db.Entry(account).Property(a => a.Enabled).IsModified = true;
            await changes.RecordAsync("account.disabled", account.Id, null, ct);
        }
        await changes.RecordAsync("person.deleted", person.Id, person.BuildingId, ct);
        await changes.SaveAsync(ct);
        if (account is not null)
            await db.Sessions.Where(s => s.UserAccountId == account.Id && s.RevokedAt == null)
                .ExecuteUpdateAsync(update => update.SetProperty(s => s.RevokedAt, person.DeletedAt), ct);
        await changes.CommitAsync(tx, ct);
        return NoContent();
    }

    [HttpPost("accounts")]
    [ProducesResponseType<AccountCreatedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateAccount(AccountRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        if (request.ObjectId == Guid.Empty)
            throw new DomainException(400, "invalid_identity", "A nonempty Entra user object ID is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await access.LockActivePersonAsync(request.PersonId, ct);
        if (await db.Accounts.AnyAsync(a => a.PersonId == request.PersonId, ct))
            throw DomainException.Conflict("account_exists", "This person already has an account.");
        if (await db.Accounts.AnyAsync(a => a.ObjectId == request.ObjectId, ct))
            throw DomainException.Conflict("identity_in_use", "This identity is already linked to another person.");
        var account = new UserAccount { ObjectId = request.ObjectId, PersonId = request.PersonId };
        db.Accounts.Add(account);
        await changes.RecordAsync("account.created", account.Id, null, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/accounts/{account.Id}", new AccountCreatedResponse(account.Id, account.PersonId));
    }

    [HttpGet("buildings/{buildingId:guid}/technicians")]
    public async Task<IActionResult> Technicians(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireBuildingReaderAsync(buildingId, ct);
        var query = from account in db.Accounts.AsNoTracking()
                    join person in db.People on account.PersonId equals person.Id
                    where person.DeletedAt == null && account.Enabled && db.Roles.Any(r => r.UserAccountId == account.Id &&
                        r.BuildingId == buildingId && r.Role == Role.Technician)
                    orderby person.DisplayName, account.Id
                    select new { account.Id, person.DisplayName };
        return Ok(await query.PageAsync(page, pageSize, ct));
    }

    [HttpGet("accounts/{id:guid}/roles")]
    public async Task<IActionResult> Roles(Guid id, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        if (!await db.Accounts.AnyAsync(a => a.Id == id, ct)) throw DomainException.NotFound();
        return Ok(await db.Roles.AsNoTracking().Where(r => r.UserAccountId == id)
            .OrderBy(r => r.Role).Select(r => new { r.Id, r.Role, r.BuildingId, r.Version }).ToListAsync(ct));
    }

    [HttpGet("accounts")]
    public async Task<IActionResult> Accounts(CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireAdminAsync(ct);
        return Ok(await db.Accounts.AsNoTracking().Where(a => db.People.Any(p => p.Id == a.PersonId && p.DeletedAt == null)).OrderBy(a => a.Id)
            .Select(a => new
            {
                a.Id,
                a.PersonId,
                a.ObjectId,
                a.Enabled,
                a.Version,
                UserName = db.LocalCredentials.Where(c => c.UserAccountId == a.Id).Select(c => c.UserName).FirstOrDefault()
            })
            .PageAsync(page, pageSize, ct));
    }

    [HttpPut("accounts/{id:guid}/status")]
    public async Task<IActionResult> UpdateAccountStatus(Guid id, AccountStatusRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        if (request.Enabled is not { } enabled)
            throw new DomainException(400, "invalid_status", "An enabled or disabled account state is required.");
        var actor = await access.AccountAsync(ct);
        if (!enabled && id == actor.Id)
            throw DomainException.Conflict("self_disable", "Administrators cannot disable their own account.");
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == id, ct)
            ?? throw DomainException.NotFound();
        if (await db.People.AnyAsync(p => p.Id == account.PersonId && p.DeletedAt != null, ct))
            throw DomainException.Conflict("contact_deleted", "The contact has been deleted; its account cannot be changed.");
        db.Entry(account).Property(a => a.Version).OriginalValue = request.Version;
        account.Enabled = enabled;
        db.Entry(account).Property(a => a.Enabled).IsModified = true;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await changes.RecordAsync(enabled ? "account.enabled" : "account.disabled", account.Id, null, ct);
        await changes.SaveAsync(ct);
        if (!enabled)
            await db.Sessions.Where(s => s.UserAccountId == id && s.RevokedAt == null)
                .ExecuteUpdateAsync(update => update.SetProperty(s => s.RevokedAt, DateTimeOffset.UtcNow), ct);
        await changes.CommitAsync(tx, ct);
        return Ok(new { account.Id, account.Enabled, account.Version });
    }

    [HttpPost("buildings/{buildingId:guid}/resident-invitations")]
    [ProducesResponseType<ResidentInvitationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ResidentInvitationResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> InviteResident(Guid buildingId, AccountRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        if (request.ObjectId == Guid.Empty)
            throw new DomainException(400, "invalid_identity", "A nonempty Entra user object ID is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await access.RequireResidentPersonAsync(buildingId, request.PersonId, ct);
        await access.LockActivePersonAsync(request.PersonId, ct);
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.PersonId == request.PersonId, ct);
        if (account is not null && (!account.Enabled || account.ObjectId != request.ObjectId))
            throw DomainException.Conflict("identity_mismatch", "The resident already has a different or disabled account. Contact an administrator.");
        if (account is null)
        {
            if (await db.Accounts.AnyAsync(a => a.ObjectId == request.ObjectId, ct))
                throw DomainException.Conflict("identity_in_use", "This identity is already linked to another person.");
            account = new UserAccount { PersonId = request.PersonId, ObjectId = request.ObjectId };
            db.Accounts.Add(account);
        }
        var newGrant = !await db.Roles.AnyAsync(r => r.UserAccountId == account.Id &&
            r.Role == Role.Resident && r.BuildingId == buildingId, ct);
        if (newGrant)
        {
            var assignment = new RoleAssignment { UserAccountId = account.Id, Role = Role.Resident, BuildingId = buildingId };
            db.Roles.Add(assignment);
            changes.Notify($"resident-invited:{assignment.Id}", "resident.invited", buildingId, account.Id);
        }
        await changes.RecordAsync("resident.invited", account.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        var response = new ResidentInvitationResponse(account.Id, Role.Resident, buildingId, EmailSent: false);
        return newGrant ? Created($"/api/v1/buildings/{buildingId}/resident-invitations/{account.Id}", response)
            : Ok(response);
    }

    [HttpPost("accounts/{id:guid}/roles")]
    [AuditOperation("role.granted", nameof(UserAccount))]
    [ProducesResponseType<RoleGrantedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Grant(Guid id, RoleRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        await ValidateRoleAsync(id, request.Role, request.BuildingId, ct);
        var assignment = new RoleAssignment { UserAccountId = id, Role = request.Role, BuildingId = request.BuildingId };
        db.Roles.Add(assignment);
        await changes.RecordAsync("role.granted", assignment.Id, request.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/accounts/{id}/roles/{assignment.Id}",
            new RoleGrantedResponse(assignment.Id, assignment.Role, assignment.BuildingId));
    }

    [HttpPut("accounts/{id:guid}/roles/{roleId:guid}")]
    [AuditOperation("role.updated", nameof(RoleAssignment), "roleId")]
    public async Task<IActionResult> UpdateRole(Guid id, Guid roleId, UpdateRoleRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        await ValidateRoleAsync(id, request.Role, request.BuildingId, ct);
        var assignment = await db.Roles.SingleOrDefaultAsync(r => r.Id == roleId && r.UserAccountId == id, ct)
            ?? throw DomainException.NotFound();
        var actor = await access.AccountAsync(ct);
        if (assignment.Role == Role.Administrator && id == actor.Id && request.Role != Role.Administrator)
            throw DomainException.Conflict("self_revocation", "Administrators cannot remove their own administrator access.");
        db.Entry(assignment).Property(r => r.Version).OriginalValue = request.Version;
        assignment.Role = request.Role;
        assignment.BuildingId = request.BuildingId;
        await changes.RecordAsync("role.updated", assignment.Id, assignment.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(new { assignment.Id, assignment.Role, assignment.BuildingId, assignment.Version });
    }

    [HttpDelete("accounts/{id:guid}/roles/{roleId:guid}")]
    [AuditOperation("role.revoked", nameof(RoleAssignment), "roleId")]
    public async Task<IActionResult> Revoke(Guid id, Guid roleId, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var assignment = await db.Roles.SingleOrDefaultAsync(r => r.Id == roleId && r.UserAccountId == id, ct)
            ?? throw DomainException.NotFound();
        var actor = await access.AccountAsync(ct);
        if (assignment.Role == Role.Administrator && assignment.UserAccountId == actor.Id)
            throw DomainException.Conflict("self_revocation", "Administrators cannot revoke their own administrator access.");
        db.Roles.Remove(assignment);
        await changes.RecordAsync("role.revoked", assignment.Id, assignment.BuildingId, ct);
        await changes.SaveAsync(ct);
        return NoContent();
    }

    private async Task ValidateRoleAsync(Guid id, Role role, Guid? buildingId, CancellationToken ct)
    {
        if (!Enum.IsDefined(role) || (role == Role.Administrator) != (buildingId == null))
            throw new DomainException(400, "invalid_scope", "Only Administrator is global; other roles require a building.");
        if (!await db.Accounts.AnyAsync(a => a.Id == id && a.Enabled &&
            db.People.Any(p => p.Id == a.PersonId && p.DeletedAt == null), ct)) throw DomainException.NotFound();
        if (buildingId is { } building && !await db.Buildings.AnyAsync(b => b.Id == building, ct))
            throw DomainException.NotFound();
    }
}

public sealed record PersonCreatedResponse(Guid Id, string DisplayName, string Email, string Phone, byte[] Version)
{
    public static PersonCreatedResponse From(Person person) =>
        new(person.Id, person.DisplayName, person.Email, person.Phone, person.Version);
}
public sealed record PersonDirectoryResponse(Guid Id, string DisplayName, string Email, string Phone, byte[] Version,
    bool IsOwner, bool IsResident, DirectoryAccountResponse? Account);
public sealed record DirectoryAccountResponse(Guid Id, bool Enabled, byte[] Version, string? UserName);
public sealed record SelfProfileResponse(string DisplayName, string Email, string Phone);
public sealed record AccountCreatedResponse(Guid Id, Guid PersonId);
public sealed record ResidentInvitationResponse(Guid Id, Role Role, Guid BuildingId, bool EmailSent);
public sealed record RoleGrantedResponse(Guid Id, Role Role, Guid? BuildingId);
public sealed record PersonRequest([Required, StringLength(120, MinimumLength = 1)] string DisplayName,
    [Required, StringLength(254), EmailAddress] string Email,
    [Required, StringLength(50), Phone] string Phone);
public sealed record UpdatePersonRequest([Required, StringLength(120, MinimumLength = 1)] string DisplayName,
    [Required, StringLength(254), EmailAddress] string Email,
    [Required, StringLength(50), Phone] string Phone,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record AccountRequest(Guid ObjectId, Guid PersonId);
public sealed record AccountStatusRequest([Required] bool? Enabled,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record RoleRequest(Role Role, Guid? BuildingId);
public sealed record UpdateRoleRequest(Role Role, Guid? BuildingId,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
