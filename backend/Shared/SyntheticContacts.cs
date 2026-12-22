namespace BuildingOperations.Shared;

public static class SyntheticContacts
{
    public const string Phone = "+1 202-555-0100";
    public static string Email(Guid personId) => $"person-{personId:N}@example.invalid";
}
