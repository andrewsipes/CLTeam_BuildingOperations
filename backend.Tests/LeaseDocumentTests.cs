using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task M308LeaseDocumentIsPrivateAppendOnlyAndDownloadedUnmodified()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        var path = $"/api/v1/leases/{lease.Id}/document";
        var pdf = SyntheticLeasePdf();

        Assert.Equal(new LeaseDocumentMetadata(null, true), await manager.GetFromJsonAsync<LeaseDocumentMetadata>($"{path}/metadata"));
        Assert.Equal(new LeaseDocumentMetadata(null, false), await resident.GetFromJsonAsync<LeaseDocumentMetadata>($"{path}/metadata"));
        using var absent = await resident.GetAsync(path);
        await ReadProblemAsync(absent, HttpStatusCode.NotFound);
        foreach (var denied in new[] { resident, admin, technician, outsider })
        {
            using var rejected = await UploadLeasePdf(denied, path, pdf);
            await ReadProblemAsync(rejected, HttpStatusCode.Forbidden);
        }

        var simultaneous = await Task.WhenAll(UploadLeasePdf(manager, path, pdf), UploadLeasePdf(manager, path, pdf));
        using var created = Assert.Single(simultaneous, r => r.StatusCode == HttpStatusCode.Created);
        using var duplicate = Assert.Single(simultaneous, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("lease_document_exists", (await ReadProblemAsync(duplicate, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        var metadata = await created.Content.ReadFromJsonAsync<LeaseDocumentMetadata>();
        Assert.NotNull(metadata);
        var documentId = Assert.IsType<Guid>(metadata.DocumentId);
        Assert.False(metadata.CanUpload);
        Assert.Equal(path, created.Headers.Location?.ToString());

        foreach (var reader in new[] { manager, admin, resident })
        {
            using var info = await reader.GetAsync($"{path}/metadata");
            Assert.True(info.Headers.CacheControl?.NoStore);
            Assert.Equal(metadata, await info.Content.ReadFromJsonAsync<LeaseDocumentMetadata>());
            using var download = await reader.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.True(download.Headers.CacheControl?.NoStore);
            Assert.Equal("nosniff", Assert.Single(download.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
            var disposition = download.Content.Headers.ContentDisposition!;
            Assert.Equal("attachment", disposition.DispositionType);
            Assert.Equal($"lease-{documentId:D}.pdf", disposition.FileNameStar ?? disposition.FileName?.Trim('"'));
            Assert.Equal(pdf, await download.Content.ReadAsByteArrayAsync());
        }
        foreach (var denied in new[] { technician, outsider })
        {
            using var info = await denied.GetAsync($"{path}/metadata");
            await ReadProblemAsync(info, HttpStatusCode.NotFound);
            using var download = await denied.GetAsync(path);
            await ReadProblemAsync(download, HttpStatusCode.NotFound);
        }

        var stored = await db.LeaseDocuments.SingleAsync();
        Assert.Equal(lease.Id, stored.LeaseId);
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == stored.Id && a.Action == "lease.document_added");
        Assert.Equal(factory.BuildingId, audit.BuildingId);
        Assert.DoesNotContain("\"Content\"", audit.ChangesJson);
        Assert.DoesNotContain("client-name", audit.ChangesJson);
        var update = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [LeaseDocuments] SET [Content] = {new byte[] { 42 }} WHERE [Id] = {stored.Id}"));
        Assert.Equal(51001, update.Number);
        var delete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM [LeaseDocuments] WHERE [Id] = {stored.Id}"));
        Assert.Equal(51001, delete.Number);
    }

    [Fact]
    public async Task M308LeaseDocumentRejectsInvalidOrOversizedBytesAndDraftIds()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        var draft = new LeaseDraft { UnitId = lease.UnitId, HouseholdId = lease.HouseholdId, From = lease.From, Until = lease.Until };
        db.LeaseDrafts.Add(draft);
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/leases/{lease.Id}/document";
        var pdf = SyntheticLeasePdf();
        foreach (var content in new[]
        {
            "not a pdf"u8.ToArray(),
            "%PDF-1.7\nstartxref\n999999\n%%EOF\n"u8.ToArray(),
            pdf[..^6],
            new byte[LeasePdf.MaxSize + 1]
        })
        {
            using var rejected = await UploadLeasePdf(manager, path, content);
            Assert.Equal("invalid_file", (await ReadProblemAsync(rejected, HttpStatusCode.BadRequest)).GetProperty("title").GetString());
        }
        using var draftRejected = await UploadLeasePdf(manager, $"/api/v1/leases/{draft.Id}/document", pdf);
        await ReadProblemAsync(draftRejected, HttpStatusCode.NotFound);
        lease.Cancelled = true;
        await db.SaveChangesAsync();
        using var cancelled = await UploadLeasePdf(manager, path, pdf);
        Assert.Equal("lease_cancelled", (await ReadProblemAsync(cancelled, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        Assert.Empty(await db.LeaseDocuments.ToListAsync());
        Assert.False(await db.Audit.AnyAsync(a => a.Action == "lease.document_added" && a.Outcome == "Success"));
    }

    [Fact]
    public async Task M308ArchivedUnitKeepsLeaseDocumentsReadableButDoesNotOfferUpload()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var unit = await db.Units.SingleAsync(u => u.Id == factory.UnitId);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == unit.Id);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/leases/{lease.Id}/document";
        var pdf = SyntheticLeasePdf();
        var archivedAt = DateTimeOffset.UtcNow;

        unit.DeletedAt = archivedAt;
        await db.SaveChangesAsync();
        Assert.Equal(new LeaseDocumentMetadata(null, false), await manager.GetFromJsonAsync<LeaseDocumentMetadata>($"{path}/metadata"));
        using var rejected = await UploadLeasePdf(manager, path, pdf);
        Assert.Equal("unit_archived", (await ReadProblemAsync(rejected, HttpStatusCode.Conflict)).GetProperty("title").GetString());

        unit.DeletedAt = null;
        await db.SaveChangesAsync();
        using var created = await UploadLeasePdf(manager, path, pdf);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var metadata = await created.Content.ReadFromJsonAsync<LeaseDocumentMetadata>();
        Assert.NotNull(metadata?.DocumentId);

        unit.DeletedAt = archivedAt;
        await db.SaveChangesAsync();
        Assert.Equal(metadata, await manager.GetFromJsonAsync<LeaseDocumentMetadata>($"{path}/metadata"));
        Assert.Equal(pdf, await manager.GetByteArrayAsync(path));
    }

    [Theory]
    [InlineData("4 0 obj\t", true)]
    [InlineData("4\f0\0obj\n", true)]
    [InlineData("4 0object\t", false)]
    [InlineData("4 0 objx\t", false)]
    public void M308CrossReferenceStreamRequiresDelimitedObjectHeader(string objectHeader, bool accepted)
    {
        Assert.Equal(accepted, LeasePdf.HasExpectedStructure(SyntheticLeasePdf(objectHeader)));
    }

    private static async Task<HttpResponseMessage> UploadLeasePdf(HttpClient client, string path, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } },
            "file", "client-name.txt");
        return await client.PostAsync(path, form);
    }

    private static byte[] SyntheticLeasePdf(string? crossReferenceObjectHeader = null)
    {
        var document = new StringBuilder(crossReferenceObjectHeader is null ? "%PDF-1.4\n" : "%PDF-1.7\n");
        var offsets = new List<int>();
        foreach (var item in new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>"
        })
        {
            offsets.Add(document.Length);
            document.Append(CultureInfo.InvariantCulture, $"{offsets.Count} 0 obj\n{item}\nendobj\n");
        }
        var xref = document.Length;
        if (crossReferenceObjectHeader is not null)
        {
            var entries = new StringBuilder("000000FFFF");
            foreach (var offset in offsets.Append(xref))
                entries.Append(CultureInfo.InvariantCulture, $"01{offset:X4}0000");
            entries.Append('>');
            document.Append(CultureInfo.InvariantCulture, $"{crossReferenceObjectHeader}<< /Type /XRef /Size 5 /Root 1 0 R /W [1 2 2] /Filter /ASCIIHexDecode /Length {entries.Length} >>\nstream\n{entries}\nendstream\nendobj\nstartxref\n{xref}\n%%EOF\n");
            return Encoding.ASCII.GetBytes(document.ToString());
        }
        document.Append("xref\n0 4\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            document.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        document.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(document.ToString());
    }
}
