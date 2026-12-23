using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    private static byte[] ReadingPng() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aYZkAAAAASUVORK5CYII=");

    [Fact]
    public async Task ReadingPhotoPersistsAtomicallyAndDownloadsOnlyThroughAuthorizedMeterScope()
    {
        var meter = await PeriodMeterAsync("Photo meter");
        var otherMeter = await PeriodMeterAsync("Other photo meter");
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var photo = ReadingPng();
        using var created = await resident.PostAsJsonAsync($"/api/v1/meters/{meter}/readings",
            new { date = until, value = 15, periodFrom = until.AddMonths(-1), periodUntil = until, photo });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.TryGetProperty("photo", out _));
        var id = body.GetProperty("id").GetGuid();
        var path = $"/api/v1/meters/{meter}/readings/{id}/photo";
        foreach (var actor in new[] { ApiFactory.ResidentOid, ApiFactory.ManagerOid, ApiFactory.AdminOid })
        {
            using var allowed = factory.Client(actor);
            using var response = await allowed.GetAsync(path);
            response.EnsureSuccessStatusCode();
            Assert.Equal(photo, await response.Content.ReadAsByteArrayAsync());
            Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Contains(id.ToString(), response.Content.Headers.ContentDisposition?.FileName);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        }
        foreach (var actor in new[] { ApiFactory.OutsiderOid, ApiFactory.TechnicianOid })
        {
            using var denied = factory.Client(actor);
            await ReadProblemAsync(await denied.GetAsync(path), HttpStatusCode.Forbidden);
        }
        using var anonymous = factory.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        await ReadProblemAsync(await resident.GetAsync($"/api/v1/meters/{otherMeter}/readings/{id}/photo"), HttpStatusCode.NotFound);
        var list = await resident.GetStringAsync($"/api/v1/meters/{meter}/readings");
        Assert.Contains("\"photoContentType\":\"image/png\"", list);
        Assert.DoesNotContain(Convert.ToBase64String(photo), list);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var stored = await db.Readings.SingleAsync(r => r.Id == id);
        Assert.Equal(photo, stored.Photo);
        var audit = await db.Audit.Where(a => a.ResourceId == id).ToListAsync();
        Assert.NotEmpty(audit);
        Assert.DoesNotContain(Convert.ToBase64String(photo), JsonSerializer.Serialize(audit));
    }

    [Fact]
    public async Task ReadingPhotoRejectsEmptySpoofedTruncatedAndOversizedContentWithoutWritingReading()
    {
        var meter = await PeriodMeterAsync("Rejected photos");
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var path = $"/api/v1/meters/{meter}/readings";
        foreach (var photo in new[] { Array.Empty<byte>(), "<svg onload='alert(1)'/>"u8.ToArray(),
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, ReadingPng()[..^1], new byte[2_097_153] })
        {
            using var response = await resident.PostAsJsonAsync(path,
                new { date = until, value = 10, periodFrom = until.AddMonths(-1), periodUntil = until, photo });
            await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        }
        using var malformed = await resident.PostAsJsonAsync(path,
            new { date = until, value = 10, periodFrom = until.AddMonths(-1), periodUntil = until, photo = "not-base64!" });
        await ReadProblemAsync(malformed, HttpStatusCode.BadRequest);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.False(await db.Readings.AnyAsync(r => r.MeterId == meter));
        using var optional = await resident.PostAsJsonAsync(path,
            new { date = until, value = 10, periodFrom = until.AddMonths(-1), periodUntil = until });
        optional.EnsureSuccessStatusCode();
        var id = (await optional.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await ReadProblemAsync(await resident.GetAsync($"/api/v1/meters/{meter}/readings/{id}/photo"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ReadingPhotoSharedMetersRemainManagerOnlyForResidentAccessAndAdministratorWrites()
    {
        Guid meter;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            var shared = new Meter { BuildingId = factory.BuildingId, SerialNumber = "Shared photo", Utility = "water" };
            db.Meters.Add(shared);
            await db.SaveChangesAsync();
            meter = shared.Id;
        }
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var input = new { date = until, value = 10, periodFrom = until.AddMonths(-1), periodUntil = until, photo = ReadingPng() };
        var path = $"/api/v1/meters/{meter}/readings";
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var created = await manager.PostAsJsonAsync(path, input);
        created.EnsureSuccessStatusCode();
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        await ReadProblemAsync(await resident.GetAsync($"{path}/{id}/photo"), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await resident.PostAsJsonAsync(path, input), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await admin.PostAsJsonAsync(path, input), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ReadingPhotoCannotBypassDuplicatePeriodOrChangeExistingPhoto()
    {
        var meter = await PeriodMeterAsync("Immutable photo");
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var input = new { date = until, value = 10, periodFrom = until.AddMonths(-1), periodUntil = until, photo = ReadingPng() };
        var path = $"/api/v1/meters/{meter}/readings";
        (await resident.PostAsJsonAsync(path, input)).EnsureSuccessStatusCode();
        await ReadProblemAsync(await resident.PostAsJsonAsync(path, input), HttpStatusCode.Conflict);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var reading = await db.Readings.SingleAsync(r => r.MeterId == meter);
        reading.Photo = null;
        reading.PhotoContentType = null;
        await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync());
    }
}
