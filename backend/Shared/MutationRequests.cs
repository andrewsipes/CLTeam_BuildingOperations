using System.ComponentModel.DataAnnotations;

namespace BuildingOperations.Shared;

public sealed record VersionRequest([Required, MinLength(8), MaxLength(8)] byte[] Version);
