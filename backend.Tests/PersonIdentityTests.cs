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
    [Fact]
    public async Task SelfProfileReturnsOnlyTheSignedInPersonsContactAndDisablesCaching()
    {
        const string endpoint = "/api/v1/me/profile";
        var path = $"{endpoint}?expectedAccountId={factory.ResidentId}";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var resident = await db.Accounts.SingleAsync(a => a.Id == factory.ResidentId);
        var other = await db.Accounts.SingleAsync(a => a.Id == factory.TechnicianId);
        var person = await db.People.SingleAsync(p => p.Id == resident.PersonId);
        person.DisplayName = "Synthetic resident profile";
        person.Email = "resident-profile@example.invalid";
        person.Phone = "+1 202-555-0101";
        await db.SaveChangesAsync();

        using var anonymous = factory.Client();
        using var denied = await anonymous.GetAsync(path);
        await ReadProblemAsync(denied, HttpStatusCode.Unauthorized);

        using var client = factory.Client(ApiFactory.ResidentOid);
        using var missing = await client.GetAsync(endpoint);
        using var malformed = await client.GetAsync($"{endpoint}?expectedAccountId=invalid");
        await ReadProblemAsync(missing, HttpStatusCode.BadRequest);
        await ReadProblemAsync(malformed, HttpStatusCode.BadRequest);

        using var response = await client.GetAsync($"{path}&personId={other.PersonId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        var data = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "displayName", "email", "phone" },
            data.EnumerateObject().Select(field => field.Name).Order().ToArray());
        Assert.Equal(person.DisplayName, data.GetProperty("displayName").GetString());
        Assert.Equal(person.Email, data.GetProperty("email").GetString());
        Assert.Equal(person.Phone, data.GetProperty("phone").GetString());

        // A's workspace expects A, but the profile request arrives with B's session.
        using var otherClient = factory.Client(ApiFactory.TechnicianOid);
        using var switched = await otherClient.GetAsync(path);
        await AssertForbidden(switched);

        resident.Enabled = false;
        await db.SaveChangesAsync();
        using var disabled = await client.GetAsync(path);
        await AssertForbidden(disabled);

        resident.Enabled = true;
        person.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        using var deleted = await client.GetAsync(path);
        await AssertForbidden(deleted);

        using var unprovisioned = factory.Client(Guid.NewGuid());
        using var unmapped = await unprovisioned.GetAsync(path);
        await AssertForbidden(unmapped);

        static async Task AssertForbidden(HttpResponseMessage deniedResponse)
        {
            var problem = await ReadProblemAsync(deniedResponse, HttpStatusCode.Forbidden);
            Assert.Equal("urn:building-operations:problem:forbidden", problem.GetProperty("type").GetString());
        }
    }

    private static Task<HttpResponseMessage> DeleteContactAsync(HttpClient client, Guid id, object body, CancellationToken ct = default) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/people/{id}")
        { Content = JsonContent.Create(body) }, ct);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ContactDeletionAndAccountProvisioningSerializeOnTheSamePerson(bool deletionWins)
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var observerScope = factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var observer = observerScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = new Person
        {
            DisplayName = "Concurrent contact",
            Email = "concurrent-contact@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        first.People.Add(person);
        await first.SaveChangesAsync();
        var account = new UserAccount { PersonId = person.Id, ObjectId = Guid.NewGuid() };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        await using var tx = await first.Database.BeginTransactionAsync(ct);
        await firstScope.ServiceProvider.GetRequiredService<Access>().LockActivePersonAsync(person.Id, ct);
        var holder = await first.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync(ct);
        var pending = deletionWins
            ? admin.PostAsJsonAsync("/api/v1/accounts", new { personId = person.Id, objectId = account.ObjectId }, ct)
            : DeleteContactAsync(admin, person.Id, new { version = Convert.ToBase64String(person.Version) }, ct);
        var blocked = false;
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline && !pending.IsCompleted)
            {
                blocked = await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE blocking_session_id = {holder}
                    """).SingleAsync(ct) > 0;
                if (blocked) break;
                await Task.Delay(25, ct);
            }
            if (deletionWins) person.DeletedAt = DateTimeOffset.UtcNow;
            else first.Accounts.Add(account);
            await first.SaveChangesAsync(ct);
        }
        finally { await tx.CommitAsync(ct); }
        using var response = await pending;
        Assert.True(blocked, "Provisioning and deletion must wait on the same contact-row lock.");
        if (deletionWins)
        {
            await ReadProblemAsync(response, HttpStatusCode.NotFound);
            Assert.False(await observer.Accounts.AnyAsync(a => a.PersonId == person.Id, ct));
        }
        else
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.False((await observer.Accounts.SingleAsync(a => a.Id == account.Id, ct)).Enabled);
        }
        Assert.NotNull((await observer.People.SingleAsync(p => p.Id == person.Id, ct)).DeletedAt);
    }

    [Fact]
    public async Task ContactDeletionPreservesHistoryDisablesLoginAndRevokesSessionsAtomically()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = new Person
        {
            DisplayName = $"Deleted-{Guid.NewGuid():N}",
            Email = "deleted@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        var account = new UserAccount { PersonId = person.Id, ObjectId = Guid.NewGuid() };
        var member = new HouseholdMember { PersonId = person.Id, HouseholdId = factory.HouseholdId, From = new DateOnly(2020, 1, 1) };
        var owner = new UnitOwnership { PersonId = person.Id, UnitId = factory.UnitId, From = new DateOnly(2020, 1, 1) };
        var session = new UserSession
        {
            UserAccountId = account.Id,
            CreatedAt = DateTimeOffset.UtcNow,
            LastSeenAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        var work = new WorkOrder
        {
            BuildingId = factory.BuildingId,
            UnitId = factory.UnitId,
            ReportedBy = account.Id,
            Title = "Retained contact history",
            Description = "Synthetic history"
        };
        db.People.Add(person);
        db.Accounts.Add(account);
        db.Members.Add(member);
        db.Ownerships.Add(owner);
        db.Sessions.Add(session);
        db.Roles.Add(new RoleAssignment { UserAccountId = account.Id, Role = Role.Resident, BuildingId = factory.BuildingId });
        db.Roles.Add(new RoleAssignment { UserAccountId = account.Id, Role = Role.Technician, BuildingId = factory.BuildingId });
        db.WorkOrders.Add(work);
        await db.SaveChangesAsync();
        var originalVersion = Convert.ToBase64String(person.Version);
        var directories = new[] {
            (Path: $"/api/v1/buildings/{factory.BuildingId}/people", Id: person.Id),
            (Path: $"/api/v1/buildings/{factory.BuildingId}/residents", Id: person.Id),
            (Path: $"/api/v1/buildings/{factory.BuildingId}/technicians", Id: account.Id),
            (Path: "/api/v1/accounts", Id: account.Id)
        };
        foreach (var directory in directories)
            Assert.True(await ContainsDirectoryEntityAsync(directory.Path, directory.Id));
        using var login = factory.Client(account.ObjectId);
        (await login.GetAsync("/api/v1/me")).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/v1/people/{person.Id}", new
        {
            person.DisplayName,
            person.Email,
            person.Phone,
            version = originalVersion
        })).EnsureSuccessStatusCode();
        using (var stale = await DeleteContactAsync(admin, person.Id, new { version = originalVersion }))
            Assert.Equal("concurrent_change", (await ReadProblemAsync(stale, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        db.ChangeTracker.Clear();
        Assert.Null((await db.People.FindAsync(person.Id))!.DeletedAt);
        Assert.True((await db.Accounts.FindAsync(account.Id))!.Enabled);
        Assert.Null((await db.Sessions.FindAsync(session.Id))!.RevokedAt);
        Assert.False(await db.Audit.AnyAsync(a => a.ResourceId == person.Id && a.Action == "person.deleted"));
        var current = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people/{person.Id}");
        using (var deleted = await DeleteContactAsync(admin, person.Id, new { version = current.GetProperty("version").GetString() }))
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        db.ChangeTracker.Clear();
        Assert.NotNull((await db.People.FindAsync(person.Id))!.DeletedAt);
        Assert.False((await db.Accounts.FindAsync(account.Id))!.Enabled);
        Assert.NotNull((await db.Sessions.FindAsync(session.Id))!.RevokedAt);
        Assert.True(await db.Members.AnyAsync(m => m.Id == member.Id));
        Assert.True(await db.Ownerships.AnyAsync(o => o.Id == owner.Id));
        Assert.True(await db.WorkOrders.AnyAsync(w => w.Id == work.Id && w.ReportedBy == account.Id));
        Assert.True(await db.Roles.AnyAsync(r => r.UserAccountId == account.Id));
        Assert.Equal(HttpStatusCode.Forbidden, (await login.GetAsync("/api/v1/me")).StatusCode);
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == person.Id && a.Action == "person.deleted");
        Assert.Contains("DeletedAt", audit.ChangesJson);
        Assert.DoesNotContain(person.Email, audit.ChangesJson);
        foreach (var group in new[] { "", "&group=management", "&group=residents" })
        {
            var directory = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people?q={person.DisplayName}{group}");
            Assert.Equal(0, directory.GetProperty("total").GetInt32());
        }
        foreach (var directory in directories)
            Assert.False(await ContainsDirectoryEntityAsync(directory.Path, directory.Id));
        var members = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/households/{factory.HouseholdId}/members?pageSize=100");
        Assert.Contains(members.GetProperty("items").EnumerateArray(), m =>
            m.GetProperty("id").GetGuid() == member.Id && m.GetProperty("personName").GetString() == person.DisplayName);
        var owners = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/units/{factory.UnitId}/owners?pageSize=100");
        Assert.Contains(owners.GetProperty("items").EnumerateArray(), o =>
            o.GetProperty("id").GetGuid() == owner.Id && o.GetProperty("personName").GetString() == person.DisplayName);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/people/{person.Id}")).StatusCode);
        using (var repeated = await DeleteContactAsync(admin, person.Id, new { version = current.GetProperty("version").GetString() }))
            await ReadProblemAsync(repeated, HttpStatusCode.NotFound);
        var updatedAccount = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == account.Id);
        using var reenable = await admin.PutAsJsonAsync($"/api/v1/accounts/{account.Id}/status",
            new { enabled = true, version = Convert.ToBase64String(updatedAccount.Version) });
        Assert.Equal("contact_deleted", (await ReadProblemAsync(reenable, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        using var roles = await admin.PostAsJsonAsync($"/api/v1/accounts/{account.Id}/roles",
            new { role = "Technician", buildingId = factory.BuildingId });
        await ReadProblemAsync(roles, HttpStatusCode.NotFound);
        using var edit = await admin.PutAsJsonAsync($"/api/v1/people/{person.Id}", new
        {
            person.DisplayName,
            person.Email,
            person.Phone,
            version = current.GetProperty("version").GetString()
        });
        await ReadProblemAsync(edit, HttpStatusCode.NotFound);

        async Task<bool> ContainsDirectoryEntityAsync(string path, Guid target)
        {
            for (var page = 1; ; page++)
            {
                var people = await admin.GetFromJsonAsync<JsonElement>($"{path}?page={page}&pageSize=100");
                if (people.GetProperty("items").EnumerateArray().Any(p => p.GetProperty("id").GetGuid() == target))
                    return true;
                if (page * 100 >= people.GetProperty("total").GetInt32()) return false;
            }
        }
    }

    [Fact]
    public async Task ContactDeletionProtectsSelfAuthorizationVersionAndMissingTargets()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var self = await db.Accounts.AsNoTracking().SingleAsync(a => a.ObjectId == ApiFactory.AdminOid);
        var person = await db.People.AsNoTracking().SingleAsync(p => p.Id == self.PersonId);
        using (var response = await DeleteContactAsync(admin, person.Id, new { version = Convert.ToBase64String(person.Version) }))
            Assert.Equal("self_delete", (await ReadProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        foreach (var identity in new[] { ApiFactory.ManagerOid, ApiFactory.ResidentOid })
        {
            using var forbidden = factory.Client(identity);
            using var response = await DeleteContactAsync(forbidden, person.Id, new { version = Convert.ToBase64String(person.Version) });
            await ReadProblemAsync(response, HttpStatusCode.Forbidden);
        }
        foreach (var body in new object[] { new { }, new { version = "bad" }, new { version = Convert.ToBase64String(new byte[7]) } })
        {
            using var invalid = await DeleteContactAsync(admin, Guid.NewGuid(), body);
            await ReadProblemAsync(invalid, HttpStatusCode.BadRequest);
        }
        using var missing = await DeleteContactAsync(admin, Guid.NewGuid(), new { version = Convert.ToBase64String(new byte[8]) });
        await ReadProblemAsync(missing, HttpStatusCode.NotFound);
        Assert.Null((await db.People.AsNoTracking().SingleAsync(p => p.Id == person.Id)).DeletedAt);
        Assert.True((await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == self.Id)).Enabled);
    }

    [Fact]
    public async Task DeletedAccountlessContactsCannotBeProvisionedOrReassigned()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var created = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/people", new
        {
            displayName = "Deleted accountless contact",
            email = "accountless@example.invalid",
            phone = SyntheticContacts.Phone
        });
        var person = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = person.GetProperty("id").GetGuid();
        using (var deleted = await DeleteContactAsync(admin, id, new { version = person.GetProperty("version").GetString() }))
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using (var entra = await admin.PostAsJsonAsync("/api/v1/accounts", new { personId = id, objectId = Guid.NewGuid() }))
            await ReadProblemAsync(entra, HttpStatusCode.NotFound);
        using (var member = await manager.PostAsJsonAsync($"/api/v1/households/{factory.HouseholdId}/members",
            new { personId = id, from = "2090-01-01" }))
            await ReadProblemAsync(member, HttpStatusCode.Forbidden);
        using (var owner = await manager.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/owners",
            new { personId = id, from = "2090-01-01" }))
            await ReadProblemAsync(owner, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PeopleDirectoryGroupsOwnersMembersAndAdditiveRolesWithoutChangingAccess()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        var prefix = $"Directory-{Guid.NewGuid():N}";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var cases = new (string Name, Role[] Roles, int? OwnershipOffset, bool Member, bool Enabled)[]
        {
            ("Administrator", [Role.Administrator], null, false, true),
            ("Manager", [Role.BuildingManager], null, false, true),
            ("Technician", [Role.Technician], null, false, true),
            ("Resident", [Role.Resident], null, false, true),
            ("PastOwner", [], -30, false, true),
            ("FutureOwner", [], 30, false, true),
            ("CurrentOwner", [], 0, false, true),
            ("MixedRoles", [Role.Resident, Role.Technician], null, false, true),
            ("OwnerMember", [], 0, true, true),
            ("MemberOnly", [], null, true, true),
            ("Unassigned", [], null, false, true),
            ("DisabledManager", [Role.BuildingManager], null, false, false),
        };
        var ids = new Dictionary<string, Guid>();
        foreach (var item in cases)
        {
            var person = new Person { DisplayName = $"{prefix}-{item.Name}", Email = $"{item.Name}@example.invalid", Phone = SyntheticContacts.Phone };
            db.People.Add(person);
            ids[item.Name] = person.Id;
            if (item.Roles.Length > 0)
            {
                var account = new UserAccount { PersonId = person.Id, ObjectId = Guid.NewGuid(), Enabled = item.Enabled };
                db.Accounts.Add(account);
                foreach (var role in item.Roles)
                    db.Roles.Add(new RoleAssignment
                    {
                        UserAccountId = account.Id,
                        Role = role,
                        BuildingId = role == Role.Administrator ? null : factory.BuildingId
                    });
            }
            if (item.OwnershipOffset is { } offset)
            {
                var from = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(offset);
                db.Ownerships.Add(new UnitOwnership
                {
                    PersonId = person.Id,
                    UnitId = factory.UnitId,
                    From = from,
                    Until = offset < 0 ? from.AddDays(1) : null
                });
            }
            if (item.Member)
                db.Members.Add(new HouseholdMember { PersonId = person.Id, HouseholdId = factory.HouseholdId, From = new DateOnly(2020, 1, 1) });
        }
        await db.SaveChangesAsync();
        var counts = (await db.Accounts.CountAsync(), await db.Roles.CountAsync(), await db.Ownerships.CountAsync());

        async Task<HashSet<Guid>> Group(string group)
        {
            var result = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people?group={group}&q={prefix}&pageSize=100");
            return result.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToHashSet();
        }
        var management = await Group("management");
        var residents = await Group("residents");
        Assert.True(management.SetEquals(new[] { "Administrator", "Manager", "Technician", "PastOwner", "FutureOwner",
            "CurrentOwner", "MixedRoles", "OwnerMember", "DisabledManager" }.Select(name => ids[name])));
        Assert.True(residents.SetEquals(new[] { "Resident", "MixedRoles", "OwnerMember", "MemberOnly", "Unassigned" }.Select(name => ids[name])));
        Assert.Equal(ids.Values.Order(), management.Union(residents).Order());
        var owner = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people/{ids["PastOwner"]}");
        Assert.True(owner.GetProperty("isOwner").GetBoolean());
        Assert.Equal(JsonValueKind.Null, owner.GetProperty("account").ValueKind);
        Assert.False(owner.GetProperty("isResident").GetBoolean());
        var disabled = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people/{ids["DisabledManager"]}");
        Assert.False(disabled.GetProperty("account").GetProperty("enabled").GetBoolean());
        Assert.Equal(8, Convert.FromBase64String(disabled.GetProperty("account").GetProperty("version").GetString()!).Length);
        Assert.False(disabled.GetProperty("account").TryGetProperty("objectId", out _));
        Assert.Equal(counts, (await db.Accounts.CountAsync(), await db.Roles.CountAsync(), await db.Ownerships.CountAsync()));

        foreach (var identity in new[] { ApiFactory.ManagerOid, ApiFactory.ResidentOid })
        {
            using var forbidden = factory.Client(identity);
            Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.GetAsync("/api/v1/people?group=management")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.GetAsync($"/api/v1/people/{ids["PastOwner"]}")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/people/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/v1/people?group=unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/v1/people?q={new string('x', 255)}")).StatusCode);
    }

    [Fact]
    public async Task PeopleDirectorySearchesAllPagesAndReturnsCurrentSelectedContact()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var prefix = $"lookup-{Guid.NewGuid():N}";
        var people = Enumerable.Range(0, 7).Select(i => new Person
        {
            DisplayName = prefix,
            Email = $"{prefix}+{i}@example.invalid",
            Phone = $"+1202555010{i}"
        }).ToArray();
        people[6].Email = new string('x', 238) + "@example.invalid";
        db.People.AddRange(people);
        var account = new UserAccount { PersonId = people[6].Id, ObjectId = Guid.NewGuid() };
        db.Accounts.Add(account);
        db.LocalCredentials.Add(new LocalCredential
        {
            UserAccountId = account.Id,
            UserName = $"{prefix}-login",
            NormalizedUserName = $"{prefix}-login".ToUpperInvariant(),
            PasswordHash = "not-used-for-authentication"
        });
        await db.SaveChangesAsync();
        var expected = people.Select(p => p.Id).Order().ToArray();
        var found = new List<Guid>();
        for (var page = 1; page <= 4; page++)
        {
            var response = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people?group=residents&q={prefix}&page={page}&pageSize=2");
            Assert.Equal(7, response.GetProperty("total").GetInt32());
            found.AddRange(response.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
        }
        // SQL Server's uniqueidentifier ordering differs from Guid.CompareTo; only stability and uniqueness matter here.
        Assert.Equal(expected, found.Order());
        var repeated = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people?q={prefix}&pageSize=2");
        Assert.Equal(found.Take(2), repeated.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
        foreach (var (search, personId) in new[] { (people[6].Email, people[6].Id),
            ($"  {people[0].Email}  ", people[0].Id), ($"{prefix}-login", people[6].Id), (people[6].Phone, people[6].Id) })
        {
            var response = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people?group=residents&q={Uri.EscapeDataString(search)}");
            Assert.Equal(personId, Assert.Single(response.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        }
        var literal = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people?q={Uri.EscapeDataString(prefix + "%_")}");
        Assert.Equal(0, literal.GetProperty("total").GetInt32());
        var current = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people/{people[6].Id}");
        (await admin.PutAsJsonAsync($"/api/v1/people/{people[6].Id}", new
        {
            displayName = prefix,
            email = $"{prefix}@example.invalid",
            phone = "+12025550199",
            version = current.GetProperty("version").GetString()
        })).EnsureSuccessStatusCode();
        var refreshed = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/people/{people[6].Id}");
        Assert.Equal("+12025550199", refreshed.GetProperty("phone").GetString());
        Assert.NotEqual(current.GetProperty("version").GetString(), refreshed.GetProperty("version").GetString());
    }

    [Fact]
    public async Task PersonContactsAccountAndAdditiveRolesHaveIndependentLifecycles()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var peoplePath = $"/api/v1/buildings/{factory.BuildingId}/people";
        var contact = new
        {
            displayName = "  Synthetic household member  ",
            email = "household@example.invalid",
            phone = SyntheticContacts.Phone
        };
        var created = await manager.PostAsJsonAsync(peoplePath, contact);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var person = await created.Content.ReadFromJsonAsync<JsonElement>();
        var personId = person.GetProperty("id").GetGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal("Synthetic household member", person.GetProperty("displayName").GetString());
        Assert.False(await db.Accounts.AnyAsync(a => a.PersonId == personId));
        (await manager.PostAsJsonAsync($"/api/v1/households/{factory.HouseholdId}/members",
            new { personId, from = DateOnly.FromDateTime(DateTime.UtcNow) })).EnsureSuccessStatusCode();
        Assert.True(await db.Members.AnyAsync(m => m.PersonId == personId));
        Assert.False(await db.Accounts.AnyAsync(a => a.PersonId == personId));

        var objectId = Guid.NewGuid();
        var accountResponse = await admin.PostAsJsonAsync("/api/v1/accounts", new { personId, objectId });
        Assert.Equal(HttpStatusCode.Created, accountResponse.StatusCode);
        var accountId = (await accountResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Empty(await db.Roles.Where(r => r.UserAccountId == accountId).ToListAsync());
        foreach (var role in new[] { "Resident", "Technician" })
            Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync($"/api/v1/accounts/{accountId}/roles",
                new { role, buildingId = factory.BuildingId })).StatusCode);
        var grants = await db.Roles.AsNoTracking().Where(r => r.UserAccountId == accountId).OrderBy(r => r.Id).ToListAsync();
        var originalAccount = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == accountId);
        using var personLogin = factory.Client(objectId);
        var me = await personLogin.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.Equal(2, me.GetProperty("roles").GetArrayLength());

        var update = new
        {
            displayName = "Updated household member",
            email = "updated@example.invalid",
            phone = "+44 (20) 7946 0958",
            version = person.GetProperty("version").GetString()
        };
        var saved = await manager.PutAsJsonAsync($"{peoplePath}/{personId}", update);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(update.email, (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("email").GetString());
        using var stale = await manager.PutAsJsonAsync($"{peoplePath}/{personId}", update);
        Assert.Equal("concurrent_change",
            (await ReadProblemAsync(stale, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == accountId);
        Assert.Equal(originalAccount.ObjectId, account.ObjectId);
        Assert.Equal(originalAccount.Version, account.Version);
        Assert.True(account.Enabled);
        var savedGrants = await db.Roles.AsNoTracking().Where(r => r.UserAccountId == accountId).OrderBy(r => r.Id).ToListAsync();
        Assert.Equal(grants.Select(r => (r.Id, r.Role, r.BuildingId, Convert.ToBase64String(r.Version))),
            savedGrants.Select(r => (r.Id, r.Role, r.BuildingId, Convert.ToBase64String(r.Version))));
        var audit = await db.Audit.Where(a => a.ResourceId == personId && a.Action == "person.updated")
            .Select(a => a.ChangesJson).SingleAsync();
        Assert.DoesNotContain(update.email, audit);
        Assert.DoesNotContain(update.phone, audit);
        Assert.Contains("\"Email\":\"[redacted]\"", audit);
        Assert.Contains("\"Phone\":\"[redacted]\"", audit);

        (await admin.PutAsJsonAsync($"/api/v1/accounts/{accountId}/status",
            new { enabled = false, version = Convert.ToBase64String(account.Version) })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await personLogin.GetAsync("/api/v1/me")).StatusCode);
        Assert.True(await db.People.AnyAsync(p => p.Id == personId && p.Email == update.email));
        Assert.Equal(2, await db.Roles.CountAsync(r => r.UserAccountId == accountId));
        Assert.True(await db.Members.AnyAsync(m => m.PersonId == personId));
        Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == accountId && a.Action == "account.disabled"));
    }

    [Fact]
    public async Task AllPersonWritersRejectMissingBlankMalformedAndOversizedContactsWithoutPartialWrites()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var count = await db.People.CountAsync();
        var households = await db.Households.CountAsync();
        foreach (var (field, invalid) in new (string, object?)[]
        {
            ("email", null), ("email", ""), ("email", "   "), ("email", "not-an-email"),
            ("email", new string('a', 243) + "@example.invalid"),
            ("phone", null), ("phone", ""), ("phone", "   "), ("phone", "call me"),
            ("phone", new string('1', 51))
        })
        {
            foreach (var (client, path) in new[]
            {
                (admin, "/api/v1/people"),
                (manager, $"/api/v1/buildings/{factory.BuildingId}/people"),
                (manager, $"/api/v1/buildings/{factory.BuildingId}/residents")
            })
            {
                var body = new Dictionary<string, object?>
                {
                    ["displayName"] = "Validation example",
                    ["email"] = "valid@example.invalid",
                    ["phone"] = SyntheticContacts.Phone,
                    ["unitId"] = factory.UnitId,
                    ["householdName"] = "Validation household",
                    ["from"] = "2090-01-01",
                    ["until"] = "2091-01-01",
                    ["monthlyRent"] = 100
                };
                if (invalid is null) body.Remove(field);
                else body[field] = invalid;
                using var response = await client.PostAsJsonAsync(path, body);
                var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
                Assert.True(problem.TryGetProperty("errors", out _));
                Assert.DoesNotContain("valid@example.invalid", problem.ToString());
            }
        }
        Assert.Equal(count, await db.People.CountAsync());
        Assert.Equal(households, await db.Households.CountAsync());
    }

    [Fact]
    public async Task SharedContactsAreAllowedButAccountsAndExternalIdentitiesCannotBeDuplicated()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        var ids = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            var response = await admin.PostAsJsonAsync("/api/v1/people", new
            {
                displayName = "Shared contact",
                email = "shared@example.invalid",
                phone = SyntheticContacts.Phone
            });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            ids.Add((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        }
        var objectId = Guid.NewGuid();
        (await admin.PostAsJsonAsync("/api/v1/accounts", new { personId = ids[0], objectId })).EnsureSuccessStatusCode();
        using var duplicatePerson = await admin.PostAsJsonAsync("/api/v1/accounts",
            new { personId = ids[0], objectId = Guid.NewGuid() });
        Assert.Equal("account_exists",
            (await ReadProblemAsync(duplicatePerson, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        using var duplicateIdentity = await admin.PostAsJsonAsync("/api/v1/accounts", new { personId = ids[1], objectId });
        Assert.Equal("identity_in_use",
            (await ReadProblemAsync(duplicateIdentity, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        var attempts = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            admin.PostAsJsonAsync("/api/v1/accounts", new { personId = ids[2], objectId = Guid.NewGuid() })));
        Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.Created);
        var conflict = Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.Conflict);
        await ReadProblemAsync(conflict, HttpStatusCode.Conflict);
        foreach (var response in attempts) response.Dispose();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(2, await db.Accounts.CountAsync(a => ids.Contains(a.PersonId)));
    }

    [Fact]
    public async Task PersonEditsRequireValidVersionsAndConcurrentEditsHaveOneWinner()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var created = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/people",
            new { displayName = "Concurrent contact", email = "concurrent@example.invalid", phone = SyntheticContacts.Phone });
        created.EnsureSuccessStatusCode();
        var person = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = person.GetProperty("id").GetGuid();
        var version = person.GetProperty("version").GetString();
        var paths = new[] { $"/api/v1/people/{id}", $"/api/v1/buildings/{factory.BuildingId}/people/{id}" };
        foreach (var (client, path) in new[] { (admin, paths[0]), (manager, paths[1]) })
        {
            foreach (var invalidVersion in new[] { null, "", "not base64", Convert.ToBase64String(new byte[7]), Convert.ToBase64String(new byte[9]) })
            {
                var invalid = await client.PutAsJsonAsync(path, new
                {
                    displayName = "Invalid version",
                    email = "valid@example.invalid",
                    phone = SyntheticContacts.Phone,
                    version = invalidVersion
                });
                await ReadProblemAsync(invalid, HttpStatusCode.BadRequest);
            }
        }
        var results = await Task.WhenAll(
            admin.PutAsJsonAsync(paths[0], new { displayName = "Administrator edit", email = "admin@example.invalid", phone = SyntheticContacts.Phone, version }),
            manager.PutAsJsonAsync(paths[1], new { displayName = "Manager edit", email = "manager@example.invalid", phone = SyntheticContacts.Phone, version }));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        await ReadProblemAsync(Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict);
        foreach (var result in results) result.Dispose();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "person.updated"));
        Assert.False(await db.Accounts.AnyAsync(a => a.PersonId == id));
    }

    [Fact]
    public async Task ContactReadsAndEditsRetainPersonAndBuildingAuthorization()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}/people";
        var own = await resident.GetFromJsonAsync<JsonElement>(path);
        var person = Assert.Single(own.GetProperty("items").EnumerateArray());
        Assert.False(string.IsNullOrWhiteSpace(person.GetProperty("email").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(person.GetProperty("phone").GetString()));
        var body = new
        {
            displayName = "Authorized edit",
            email = "authorized@example.invalid",
            phone = SyntheticContacts.Phone,
            version = person.GetProperty("version").GetString()
        };
        var id = person.GetProperty("id").GetGuid();
        foreach (var denied in new[] { resident, technician, outsider })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PutAsJsonAsync($"{path}/{id}", body)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync("/api/v1/people")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PutAsJsonAsync($"/api/v1/people/{id}", body)).StatusCode);
        }
        Assert.Empty((await outsider.GetFromJsonAsync<JsonElement>(path)).GetProperty("items").EnumerateArray());
        Assert.Empty((await technician.GetFromJsonAsync<JsonElement>(path)).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync($"/api/v1/people/{id}", body)).StatusCode);
        var saved = await admin.PutAsJsonAsync($"/api/v1/people/{id}", body);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var stale = await admin.PutAsJsonAsync($"/api/v1/people/{id}", body);
        Assert.Equal("concurrent_change",
            (await ReadProblemAsync(stale, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        foreach (var updatePath in new[] { $"{path}/{id}", $"/api/v1/people/{id}" })
        {
            using var invalid = await admin.PutAsJsonAsync(updatePath,
                new { body.displayName, email = "", body.phone, body.version });
            await ReadProblemAsync(invalid, HttpStatusCode.BadRequest);
        }
    }
}
