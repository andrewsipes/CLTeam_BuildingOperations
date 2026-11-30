using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Identity;

[ApiController, Route("api/v1")]
public sealed class IdentityController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
{
    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var account = await access.AccountAsync(ct);
        return Ok(new
        {
            account.Id,
            account.PersonId,
            Roles = await db.Roles.Where(r => r.UserAccountId == account.Id)
                .Select(r => new { r.Id, r.Role, r.BuildingId }).ToListAsync(ct)
        });
    }

    [HttpPost("people")]
    public async Task<IActionResult> CreatePerson(PersonRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var person = new Person { DisplayName = request.DisplayName.Trim() };
        db.People.Add(person);
        await changes.RecordAsync("person.created", person.Id, null, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/people/{person.Id}", new { person.Id, person.DisplayName });
    }

    [HttpGet("people")]
    public async Task<IActionResult> People(CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireAdminAsync(ct);
        return Ok(await db.People.AsNoTracking().OrderBy(p => p.DisplayName).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.DisplayName }).PageAsync(page, pageSize, ct));
    }

    [HttpPost("accounts")]
    public async Task<IActionResult> CreateAccount(AccountRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        if (request.ObjectId == Guid.Empty)
            throw new DomainException(400, "invalid_identity", "A nonempty Entra user object ID is required.");
        if (!await db.People.AnyAsync(p => p.Id == request.PersonId, ct)) throw DomainException.NotFound();
        var account = new UserAccount { ObjectId = request.ObjectId, PersonId = request.PersonId };
        db.Accounts.Add(account);
        await changes.RecordAsync("account.created", account.Id, null, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/accounts/{account.Id}", new { account.Id, account.PersonId });
    }

    [HttpGet("buildings/{buildingId:guid}/technicians")]
    public async Task<IActionResult> Technicians(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireManagerAsync(buildingId, ct);
        var query = from account in db.Accounts.AsNoTracking()
                    join person in db.People on account.PersonId equals person.Id
                    where account.Enabled && db.Roles.Any(r => r.UserAccountId == account.Id &&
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
            .OrderBy(r => r.Role).Select(r => new { r.Id, r.Role, r.BuildingId }).ToListAsync(ct));
    }

    [HttpGet("accounts")]
    public async Task<IActionResult> Accounts(CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireAdminAsync(ct);
        return Ok(await db.Accounts.AsNoTracking().OrderBy(a => a.Id)
            .Select(a => new { a.Id, a.PersonId, a.ObjectId, a.Enabled }).PageAsync(page, pageSize, ct));
    }

    [HttpPost("accounts/{id:guid}/roles")]
    public async Task<IActionResult> Grant(Guid id, RoleRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        if (!Enum.IsDefined(request.Role) ||
            (request.Role == Role.Administrator) != (request.BuildingId == null))
            throw new DomainException(400, "invalid_scope", "Only Administrator is global; other roles require a building.");
        if (!await db.Accounts.AnyAsync(a => a.Id == id && a.Enabled, ct)) throw DomainException.NotFound();
        if (request.BuildingId is { } building && !await db.Buildings.AnyAsync(b => b.Id == building, ct))
            throw DomainException.NotFound();
        var assignment = new RoleAssignment { UserAccountId = id, Role = request.Role, BuildingId = request.BuildingId };
        db.Roles.Add(assignment);
        await changes.RecordAsync("role.granted", assignment.Id, request.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(new { assignment.Id, assignment.Role, assignment.BuildingId });
    }

    [HttpDelete("accounts/{id:guid}/roles/{roleId:guid}")]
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
}

public sealed record PersonRequest([Required, StringLength(120, MinimumLength = 1)] string DisplayName);
public sealed record AccountRequest(Guid ObjectId, Guid PersonId);
public sealed record RoleRequest(Role Role, Guid? BuildingId);
