using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Identity;

[ApiController, Route("api/v1/me/dashboard-layout")]
public sealed class DashboardLayoutController(OperationsDbContext db, Access access) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [HttpGet]
    [ProducesResponseType<DashboardLayoutResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var account = await access.AccountAsync(ct);
        var preference = await db.DashboardPreferences.AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserAccountId == account.Id, ct);
        return Ok(new DashboardLayoutResponse(preference is null ? new([], new(), [])
            : JsonSerializer.Deserialize<DashboardLayout>(preference.LayoutJson, JsonOptions)
                ?? throw new InvalidOperationException("Stored dashboard layout is missing."),
            preference?.Version));
    }

    [HttpPut]
    [ProducesResponseType<DashboardLayoutResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Put(DashboardLayoutRequest request, CancellationToken ct)
    {
        var account = await access.AccountAsync(ct);
        var preference = await db.DashboardPreferences.SingleOrDefaultAsync(p => p.UserAccountId == account.Id, ct);
        if ((preference is null) != (request.Version is null))
            throw DomainException.Conflict("dashboard_layout_changed", "Your dashboard layout changed elsewhere. Reload before saving.");
        if (preference is null)
        {
            preference = new DashboardPreference { UserAccountId = account.Id };
            db.DashboardPreferences.Add(preference);
        }
        else
        {
            db.Entry(preference).Property(p => p.Version).OriginalValue = request.Version!;
            db.Entry(preference).Property(p => p.LayoutJson).IsModified = true;
        }
        preference.LayoutJson = JsonSerializer.Serialize(request.Layout, JsonOptions);
        await db.SaveChangesAsync(ct);
        return Ok(new DashboardLayoutResponse(request.Layout, preference.Version));
    }
}

public sealed record DashboardLayoutRequest([Required] DashboardLayout Layout,
    [MinLength(8), MaxLength(8)] byte[]? Version);
public sealed record DashboardLayoutResponse(DashboardLayout Layout, byte[]? Version);
public sealed record DashboardModuleSize([Required] string Width, [Required] string Height);
public sealed record DashboardLayout(
    [Required, MaxLength(100)] string[] Order,
    [Required] Dictionary<string, DashboardModuleSize> Sizes,
    [Required, MaxLength(100)] string[] Hidden) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Order is null || Sizes is null || Hidden is null) yield break;
        if (Sizes.Count > 100 || Order.Concat(Hidden).Concat(Sizes.Keys)
            .Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 120) ||
            Order.Distinct().Count() != Order.Length || Hidden.Distinct().Count() != Hidden.Length ||
            Sizes.Values.Any(s => s is null || s.Width is not ("small" or "medium" or "full") ||
                s.Height is not ("auto" or "short" or "tall")))
            yield return new ValidationResult("Use valid, unique module names and supported dashboard sizes.");
    }
}
