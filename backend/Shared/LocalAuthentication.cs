using Microsoft.AspNetCore.Identity;

namespace BuildingOperations.Shared;

public static class LocalAuthentication
{
    public const string Scheme = SessionAuthentication.Scheme;

    public static bool Enabled(IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = configuration["Auth:Mode"] ?? "Entra";
        if (mode is not ("Local" or "Entra"))
            throw new InvalidOperationException("Auth:Mode must be Local or Entra.");
        if (mode == "Local" && !environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("Local authentication is restricted to Development and Testing.");
        return mode == "Local";
    }

    public static void Configure(IServiceCollection services)
    {
        services.AddScoped<IPasswordHasher<LocalCredential>, PasswordHasher<LocalCredential>>();
    }
}
