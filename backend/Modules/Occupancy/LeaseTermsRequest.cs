using System.ComponentModel.DataAnnotations;

namespace BuildingOperations.Modules.Occupancy;

public sealed record LeaseTermsRequest(
    [Required, RegularExpression("^[A-Za-z]{3}$")] string Currency,
    [Range(typeof(decimal), "0", "100000000")] decimal? Deposit = null,
    [StringLength(1000)] string? Notes = null)
{
    internal string CurrencyCode => Currency.ToUpperInvariant();
    internal decimal? StoredDeposit => Deposit is { } amount
        ? decimal.Round(amount, 4, MidpointRounding.AwayFromZero) : null;
    internal string? StoredNotes => string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
}
