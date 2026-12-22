using System.ComponentModel.DataAnnotations;

namespace BuildingOperations.Modules.Occupancy;

public sealed class LeaseTermsRequest(string currency, decimal? deposit = null, string? notes = null)
{
    [Required, RegularExpression("^[A-Za-z]{3}$")]
    public string Currency { get; init; } = currency;

    [Range(typeof(decimal), "0", "100000000")]
    public decimal? Deposit { get; init; } = deposit;

    [StringLength(1000)]
    public string? Notes { get; init; } = notes;

    internal string CurrencyCode => Currency.ToUpperInvariant();
    internal decimal? StoredDeposit => Deposit is { } amount
        ? decimal.Round(amount, 4, MidpointRounding.AwayFromZero) : null;
    internal string? StoredNotes => string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
}
