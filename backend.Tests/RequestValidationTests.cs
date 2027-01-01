using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Theory]
    [InlineData(" ", "valid@example.invalid", "+12025550100", "DisplayName", "required")]
    [InlineData("Synthetic contact", "invalid-address", "+12025550100", "Email", "email")]
    [InlineData("Synthetic contact", "valid@example.invalid", "letters-only", "Phone", "phone")]
    public async Task Px03ContactValidationUsesTheSharedSafePolicy(
        string name, string email, string phone, string field, string rule)
    {
        using var client = factory.Client(ApiFactory.AdminOid);
        using var response = await client.PostAsJsonAsync("/api/v1/people", new { displayName = name, email, phone });
        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
        var errors = problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(value => value.GetString());
        Assert.Contains(RequestValidation.Messages[rule], errors);
    }

    [Fact]
    public async Task Px03LengthAndNumericBoundsKeepTheirLimitsAndSharedMessages()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var name = await admin.PostAsJsonAsync("/api/v1/people",
            new { displayName = new string('N', 121), email = "valid@example.invalid", phone = "+12025550100" });
        var nameProblem = await ReadProblemAsync(name, HttpStatusCode.BadRequest);
        Assert.Equal("Use at most 120 characters.",
            nameProblem.GetProperty("errors").GetProperty("DisplayName")[0].GetString());

        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var rate = await manager.PostAsJsonAsync("/api/v1/tariffs",
            new { buildingId = factory.BuildingId, utility = "water", effectiveFrom = "2026-01-01", rate = -1 });
        var rateProblem = await ReadProblemAsync(rate, HttpStatusCode.BadRequest);
        Assert.Equal(string.Format(CultureInfo.InvariantCulture, RequestValidation.Messages["range"], "Rate", 0, 1000000),
            rateProblem.GetProperty("errors").GetProperty("Rate")[0].GetString());
    }

    [Fact]
    public async Task Px03NestedRequestErrorsKeepTheirArrayIndex()
    {
        using var client = factory.Client(ApiFactory.ManagerOid);
        using var response = await client.PostAsJsonAsync("/api/v1/billing-runs/preview", new
        {
            buildingId = factory.BuildingId,
            from = "2026-01-01",
            until = "2026-02-01",
            sharedCost = 0,
            allocation = "Equal",
            expenses = new[] { new { name = "Synthetic expense", amount = 1 }, new { name = " ", amount = 1 } }
        });
        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        var errors = problem.GetProperty("errors");
        var error = Assert.Single(errors.EnumerateObject(), value =>
            value.Name.Equals("Expenses[1].Name", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(RequestValidation.Messages["required"], error.Value[0].GetString());
        Assert.DoesNotContain(errors.EnumerateObject(), value =>
            value.Name.Equals("Expenses[0].Name", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("valid_name", "short", "Password", "Use at least 8 characters.")]
    [InlineData("invalid name", "synthetic-password", "UserName", "Enter a value in the required format.")]
    public async Task Px03AccountConstraintsKeepTheirBoundsAndPattern(
        string userName, string password, string field, string expected)
    {
        using var client = factory.Client(ApiFactory.AdminOid);
        using var response = await client.PostAsJsonAsync("/api/v1/accounts/local",
            new { personId = Guid.NewGuid(), userName, password });
        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Contains(expected, problem.GetProperty("errors").GetProperty(field)
            .EnumerateArray().Select(value => value.GetString()));
    }

    [Theory]
    [InlineData(1, "Use at least 8 items.")]
    [InlineData(9, "Use at most 8 items.")]
    public async Task Px03BinaryVersionBoundsUseItemMessages(int length, string expected)
    {
        using var client = factory.Client(ApiFactory.AdminOid);
        using var response = await client.PutAsJsonAsync($"/api/v1/people/{Guid.NewGuid()}", new
        {
            displayName = "Synthetic contact",
            email = "version@example.invalid",
            phone = "+12025550100",
            version = Convert.ToBase64String(new byte[length])
        });
        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Contains(expected, problem.GetProperty("errors").GetProperty("Version")
            .EnumerateArray().Select(value => value.GetString()));
    }

    [Theory]
    [InlineData("123 ext. 456")]
    [InlineData("+1 (202) 555-0100 x123")]
    [InlineData("１２３４５")]
    public async Task Px03ContactFormatPolicyDoesNotTightenExistingPhoneAcceptance(string phone)
    {
        using var client = factory.Client(ApiFactory.AdminOid);
        using var response = await client.PostAsJsonAsync("/api/v1/people",
            new { displayName = "Synthetic phone contact", email = "phone@example.invalid", phone });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Px03OpenApiPublishesExactlyTheServerMessagePolicy()
    {
        using var client = factory.Client(ApiFactory.AdminOid);
        using var document = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, document.StatusCode);
        var contract = await document.Content.ReadFromJsonAsync<JsonElement>();
        var policy = contract.GetProperty("x-validation-messages");
        Assert.Equal(RequestValidation.Messages.Count, policy.EnumerateObject().Count());
        foreach (var (key, value) in RequestValidation.Messages)
            Assert.Equal(value, policy.GetProperty(key).GetString());
    }
}
