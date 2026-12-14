using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Identity;

[ApiController, Route("api/v1/settings/catalog")]
public sealed class ConfigurationController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        await access.RequireConfigurationReaderAsync(ct);
        return Ok(await db.ConfigurationEntries.AsNoTracking().OrderBy(c => c.Kind).ThenBy(c => c.Name).ToListAsync(ct));
    }

    [HttpGet("/api/v1/maintenance-categories")]
    public async Task<IActionResult> Categories(CancellationToken ct)
    {
        await access.AccountAsync(ct);
        return Ok(await db.ConfigurationEntries.AsNoTracking().Where(c => c.Kind == ConfigurationKind.Category && c.Enabled)
            .OrderBy(c => c.Name).Select(c => new { c.Id, c.Name }).ToListAsync(ct));
    }

    [HttpPost]
    [ProducesResponseType<ConfigurationEntry>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CatalogRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        Validate(request);
        var entry = new ConfigurationEntry { Kind = request.Kind, Name = request.Name.Trim().ToLowerInvariant(), Enabled = request.Enabled };
        db.ConfigurationEntries.Add(entry);
        await changes.RecordAsync("configuration.created", entry.Id, null, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/settings/catalog/{entry.Id}", entry);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, CatalogRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        Validate(request);
        var entry = await db.ConfigurationEntries.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw DomainException.NotFound();
        if (entry.Kind != request.Kind || entry.Name != request.Name.Trim().ToLowerInvariant())
            throw DomainException.Conflict("catalog_identity", "Names and types are stable references. Disable this entry and create a replacement.");
        entry.Enabled = request.Enabled;
        await changes.RecordAsync("configuration.updated", entry.Id, null, ct);
        await changes.SaveAsync(ct);
        return Ok(entry);
    }

    private static void Validate(CatalogRequest request)
    {
        if (!Enum.IsDefined(request.Kind) || string.IsNullOrWhiteSpace(request.Name))
            throw new DomainException(400, "invalid_configuration", "Choose a valid type and nonempty name.");
    }
}

public sealed record CatalogRequest(ConfigurationKind Kind, [Required, StringLength(30)] string Name, bool Enabled = true);
