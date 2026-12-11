using BuildingOperations.Modules.Identity;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Occupancy;

[ApiController, Route("api/v1/buildings/{buildingId:guid}/people")]
public sealed class BuildingPeopleController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var user = await access.AccountAsync(ct);
        var query = access.BuildingPeople(buildingId).AsNoTracking();
        if (!await access.IsPropertyEditorAsync(buildingId, ct))
            query = query.Where(p => p.Id == user.PersonId && db.Roles.Any(r => r.UserAccountId == user.Id &&
                r.Role == Role.Resident && r.BuildingId == buildingId));
        return Ok(await query.OrderBy(p => p.DisplayName).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.DisplayName }).PageAsync(page, pageSize, ct));
    }

    [HttpPost]
    [ProducesResponseType<PersonCreatedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(Guid buildingId, PersonRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        if (!await db.Buildings.AnyAsync(b => b.Id == buildingId, ct)) throw DomainException.NotFound();
        var person = new Person { DisplayName = request.DisplayName.Trim(), BuildingId = buildingId };
        db.People.Add(person);
        await changes.RecordAsync("person.created", person.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/buildings/{buildingId}/people/{person.Id}",
            new PersonCreatedResponse(person.Id, person.DisplayName));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid buildingId, Guid id, PersonRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        var person = await access.BuildingPeople(buildingId).SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw DomainException.NotFound();
        person.DisplayName = request.DisplayName.Trim();
        await changes.RecordAsync("person.updated", person.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(new { person.Id, person.DisplayName });
    }
}
