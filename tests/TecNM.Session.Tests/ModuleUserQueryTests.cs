using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TecNM.Api.Data;
using TecNM.Api.Modules.ModuleAccess;
using Xunit;

namespace TecNM.Session.Tests;

public sealed class ModuleUserQueryTests
{
    private static string ConnectionString() =>
        Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
        ?? throw new InvalidOperationException("Falta SESSION_TEST_DATABASE.");

    private static TecNMDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(ConnectionString()).Options);

    private static async Task<WebApplication> StartServerAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.Configuration.Sources.Clear();
        builder.Services.AddControllers().AddApplicationPart(typeof(ModuleUserQueryController).Assembly);
        builder.Services.AddScoped<ModuleUserQueryService>();
        builder.Services.AddDbContext<TecNMDbContext>(options => options.UseNpgsql(ConnectionString()));

        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage AuthorizedGet(string path, Guid moduleId, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Add("X-Module-Id", moduleId.ToString());
        return request;
    }

    private static void AssertNoSensitiveFieldsAndValidNoStore(HttpResponseMessage response, JsonElement userElement)
    {
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var propertyNames = userElement.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("userType", propertyNames);
        Assert.DoesNotContain("googleSubject", propertyNames);
        Assert.DoesNotContain("microsoftTenantId", propertyNames);
        Assert.DoesNotContain("microsoftObjectId", propertyNames);
    }

    [Fact]
    public async Task QueryEndpointsSupportLookupsFiltersConditionalPayloadAndExcludedUsers()
    {
        await using var db = CreateDb();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var defaultTypeId = Guid.Parse("00000000-0000-4000-8000-000000000004");
        var docenteTypeId = Guid.Parse("00000000-0000-4000-8000-000000000003");
        var adminTypeId = Guid.Parse("00000000-0000-4000-8000-000000000002");
        var superadminTypeId = Guid.Parse("00000000-0000-4000-8000-000000000001");

        var enrollmentWithDetails = $"q{Random.Shared.Next(10000000, 100000000)}";
        var enrollmentNullDetails = $"r{Random.Shared.Next(10000000, 100000000)}";
        var docenteStudentEnrollment = $"t{Random.Shared.Next(10000000, 100000000)}";

        var studentDetailed = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Ana María",
            PaternalLastName = "García",
            MaternalLastName = "López",
            GoogleEmail = $"{enrollmentWithDetails}@itsmva.edu.mx",
            GoogleSubject = $"q-sub-1-{suffix}",
            MicrosoftEmail = $"{enrollmentWithDetails}@monclova.tecnm.mx",
            MicrosoftTenantId = tenant,
            MicrosoftObjectId = Guid.NewGuid(),
            Student = new Student
            {
                EnrollmentNumber = enrollmentWithDetails,
                CareerId = Guid.Parse("00000000-0000-4000-8000-000000000101"),
                Semester = 7
            }
        };

        var studentNullFieldsExcluded = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Carlos",
            PaternalLastName = "Pérez",
            MaternalLastName = null,
            GoogleEmail = $"{enrollmentNullDetails}@itsmva.edu.mx",
            GoogleSubject = $"q-sub-2-{suffix}",
            Student = new Student
            {
                EnrollmentNumber = enrollmentNullDetails,
                CareerId = null,
                Semester = null
            }
        };

        var defaultWithoutStudent = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Lucía",
            PaternalLastName = "Méndez",
            GoogleEmail = $"sin-alumno-{suffix}@itsmva.edu.mx",
            GoogleSubject = $"q-sub-3-{suffix}"
        };

        var docenteUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = docenteTypeId,
            FirstNames = "Roberto",
            PaternalLastName = "Sánchez",
            MicrosoftEmail = $"roberto-{suffix}@monclova.tecnm.mx",
            MicrosoftTenantId = tenant,
            MicrosoftObjectId = Guid.NewGuid(),
            Student = new Student
            {
                EnrollmentNumber = docenteStudentEnrollment,
                CareerId = Guid.Parse("00000000-0000-4000-8000-000000000102"),
                Semester = 2
            }
        };

        var adminUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = adminTypeId,
            FirstNames = "Elena",
            PaternalLastName = "Torres",
            GoogleEmail = $"elena-{suffix}@itsmva.edu.mx"
        };

        var superadminUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = superadminTypeId,
            FirstNames = "Héctor",
            PaternalLastName = "Salazar",
            GoogleEmail = $"hector-{suffix}@itsmva.edu.mx"
        };

        var activeApiKey = ModuleAdminService.NewSecret();
        var activeModule = new ExternalModule
        {
            Id = Guid.NewGuid(),
            Name = $"QueryActive-{suffix}",
            EntryUrl = "https://query.example.test",
            ApiKeyHash = ModuleAdminService.Hash(activeApiKey),
            IsActive = true,
            AdminOnly = true
        };

        db.AddRange(studentDetailed, studentNullFieldsExcluded, defaultWithoutStudent, docenteUser, adminUser, superadminUser, activeModule);
        await db.SaveChangesAsync();

        db.Add(new UserModule
        {
            UserId = studentNullFieldsExcluded.Id,
            ModuleId = activeModule.Id,
            IsActive = false
        });
        await db.SaveChangesAsync();

        await using var app = await StartServerAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        try
        {
            // 1. GET /api/modules/users/{id} - default with student details
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/{studentDetailed.Id}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var root = doc.RootElement;
                AssertNoSensitiveFieldsAndValidNoStore(resp, root);
                Assert.Equal(studentDetailed.Id, root.GetProperty("id").GetGuid());
                Assert.Equal("Ana María", root.GetProperty("firstNames").GetString());
                Assert.Equal("García", root.GetProperty("paternalLastName").GetString());
                Assert.Equal("López", root.GetProperty("maternalLastName").GetString());
                Assert.Equal(studentDetailed.GoogleEmail, root.GetProperty("googleEmail").GetString());
                Assert.Equal(studentDetailed.MicrosoftEmail, root.GetProperty("microsoftEmail").GetString());
                Assert.True(root.TryGetProperty("student", out var studentProp));
                Assert.Equal(enrollmentWithDetails, studentProp.GetProperty("enrollmentNumber").GetString());
                Assert.Equal(Guid.Parse("00000000-0000-4000-8000-000000000101"), studentProp.GetProperty("careerId").GetGuid());
                Assert.Equal("Ingeniería Informática", studentProp.GetProperty("careerName").GetString());
                Assert.Equal(7, studentProp.GetProperty("semester").GetInt32());
            }

            // 2. Excluded user in user_modules returns 200 with null career/semester in student
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/{studentNullFieldsExcluded.Id}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var root = doc.RootElement;
                AssertNoSensitiveFieldsAndValidNoStore(resp, root);
                Assert.True(root.TryGetProperty("student", out var studentProp));
                Assert.Equal(enrollmentNullDetails, studentProp.GetProperty("enrollmentNumber").GetString());
                Assert.Equal(JsonValueKind.Null, studentProp.GetProperty("careerId").ValueKind);
                Assert.Equal(JsonValueKind.Null, studentProp.GetProperty("careerName").ValueKind);
                Assert.Equal(JsonValueKind.Null, studentProp.GetProperty("semester").ValueKind);
            }

            // 3. Roles docente, admin, superadmin and default-without-student completely omit student property
            foreach (var nonStudentId in new[] { defaultWithoutStudent.Id, docenteUser.Id, adminUser.Id, superadminUser.Id })
            {
                using var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/{nonStudentId}", activeModule.Id, activeApiKey));
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var root = doc.RootElement;
                AssertNoSensitiveFieldsAndValidNoStore(resp, root);
                Assert.False(root.TryGetProperty("student", out _));
            }

            // 4. GET /api/modules/users/by-email (Google and Microsoft, case-insensitive)
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/by-email?email={Uri.EscapeDataString($"  {studentDetailed.MicrosoftEmail!.ToUpperInvariant()}  ")}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                AssertNoSensitiveFieldsAndValidNoStore(resp, doc.RootElement);
                Assert.Equal(studentDetailed.Id, doc.RootElement.GetProperty("id").GetGuid());
            }

            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/by-email?email={Uri.EscapeDataString(studentNullFieldsExcluded.GoogleEmail!.ToUpperInvariant())}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                AssertNoSensitiveFieldsAndValidNoStore(resp, doc.RootElement);
                Assert.Equal(studentNullFieldsExcluded.Id, doc.RootElement.GetProperty("id").GetGuid());
            }

            // 5. GET /api/modules/users/by-enrollment/{enrollment} (case-insensitive, including excluded user)
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/by-enrollment/{enrollmentNullDetails.ToUpperInvariant()}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                AssertNoSensitiveFieldsAndValidNoStore(resp, doc.RootElement);
                Assert.Equal(studentNullFieldsExcluded.Id, doc.RootElement.GetProperty("id").GetGuid());
                Assert.True(doc.RootElement.TryGetProperty("student", out _));
            }

            // 6. GET /api/modules/users with single filters: id, email, enrollment, fullName
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users?id={adminUser.Id}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var users = doc.RootElement.GetProperty("users").EnumerateArray().ToList();
                var item = Assert.Single(users);
                AssertNoSensitiveFieldsAndValidNoStore(resp, item);
                Assert.Equal(adminUser.Id, item.GetProperty("id").GetGuid());
                Assert.False(item.TryGetProperty("student", out _));
            }

            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users?email={Uri.EscapeDataString(docenteUser.MicrosoftEmail!.ToUpperInvariant())}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var item = Assert.Single(doc.RootElement.GetProperty("users").EnumerateArray());
                AssertNoSensitiveFieldsAndValidNoStore(resp, item);
                Assert.Equal(docenteUser.Id, item.GetProperty("id").GetGuid());
                Assert.False(item.TryGetProperty("student", out _));
            }

            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users?enrollment={enrollmentWithDetails.ToUpperInvariant()}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var item = Assert.Single(doc.RootElement.GetProperty("users").EnumerateArray());
                AssertNoSensitiveFieldsAndValidNoStore(resp, item);
                Assert.Equal(studentDetailed.Id, item.GetProperty("id").GetGuid());
                Assert.True(item.TryGetProperty("student", out _));
            }

            // fullName normalized: spaces/case stripped, works with and without maternalLastName
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users?fullName={Uri.EscapeDataString("  ANA MARÍA   garcía lópez ")}", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var users = doc.RootElement.GetProperty("users").EnumerateArray().ToList();
                Assert.Contains(users, u => u.GetProperty("id").GetGuid() == studentDetailed.Id);
                foreach (var u in users) AssertNoSensitiveFieldsAndValidNoStore(resp, u);
            }

            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users?fullName=carlospérez", activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var users = doc.RootElement.GetProperty("users").EnumerateArray().ToList();
                Assert.Contains(users, u => u.GetProperty("id").GetGuid() == studentNullFieldsExcluded.Id);
            }

            // 7. AND filter combinations: matching vs mismatching
            using (var resp = await client.SendAsync(AuthorizedGet(
                $"/api/modules/users?id={studentDetailed.Id}&email={Uri.EscapeDataString(studentDetailed.GoogleEmail!)}&enrollment={enrollmentWithDetails}&fullName=anamariagarcialopez",
                activeModule.Id, activeApiKey)))
            {
                // Note: accent-sensitive exact lower match ("maría" vs "maria"), check exact accent match first and mismatch below
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                Assert.Empty(doc.RootElement.GetProperty("users").EnumerateArray());
            }

            using (var resp = await client.SendAsync(AuthorizedGet(
                $"/api/modules/users?id={studentDetailed.Id}&email={Uri.EscapeDataString(studentDetailed.GoogleEmail!)}&enrollment={enrollmentWithDetails}&fullName={Uri.EscapeDataString("anamaríagarcíalópez")}",
                activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var item = Assert.Single(doc.RootElement.GetProperty("users").EnumerateArray());
                Assert.Equal(studentDetailed.Id, item.GetProperty("id").GetGuid());
                Assert.True(item.TryGetProperty("student", out _));
            }

            using (var resp = await client.SendAsync(AuthorizedGet(
                $"/api/modules/users?enrollment={enrollmentWithDetails}&email={Uri.EscapeDataString(studentNullFieldsExcluded.GoogleEmail!)}",
                activeModule.Id, activeApiKey)))
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                Assert.Empty(doc.RootElement.GetProperty("users").EnumerateArray());
            }
        }
        finally
        {
            db.ChangeTracker.Clear();
            var exclusion = await db.Set<UserModule>().SingleOrDefaultAsync(x => x.UserId == studentNullFieldsExcluded.Id && x.ModuleId == activeModule.Id);
            if (exclusion is not null) db.Remove(exclusion);
            var mod = await db.Set<ExternalModule>().SingleOrDefaultAsync(m => m.Id == activeModule.Id);
            if (mod is not null) db.Remove(mod);
            foreach (var id in new[] { studentDetailed.Id, studentNullFieldsExcluded.Id, defaultWithoutStudent.Id, docenteUser.Id, adminUser.Id, superadminUser.Id })
            {
                var u = await db.Set<User>().SingleOrDefaultAsync(x => x.Id == id);
                if (u is not null) db.Remove(u);
            }
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task QueryEndpointsEnforceAuthInactiveModule403BadRequest400AndNotFound404()
    {
        await using var db = CreateDb();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var activeKey = ModuleAdminService.NewSecret();
        var inactiveKey = ModuleAdminService.NewSecret();
        var activeModule = new ExternalModule
        {
            Id = Guid.NewGuid(),
            Name = $"AuthActive-{suffix}",
            EntryUrl = "https://active.example.test",
            ApiKeyHash = ModuleAdminService.Hash(activeKey),
            IsActive = true,
            AdminOnly = false
        };
        var inactiveModule = new ExternalModule
        {
            Id = Guid.NewGuid(),
            Name = $"AuthInactive-{suffix}",
            EntryUrl = "https://inactive.example.test",
            ApiKeyHash = ModuleAdminService.Hash(inactiveKey),
            IsActive = false,
            AdminOnly = false
        };
        db.AddRange(activeModule, inactiveModule);
        await db.SaveChangesAsync();

        await using var app = await StartServerAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        try
        {
            // 401: Missing Authorization
            using (var req = new HttpRequestMessage(HttpMethod.Get, $"/api/modules/users/{Guid.NewGuid()}"))
            {
                req.Headers.Add("X-Module-Id", activeModule.Id.ToString());
                using var resp = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }

            // 401: Missing X-Module-Id
            using (var req = new HttpRequestMessage(HttpMethod.Get, $"/api/modules/users/{Guid.NewGuid()}"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeKey);
                using var resp = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }

            // 401: Wrong API key (same 64-char format)
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/{Guid.NewGuid()}", activeModule.Id, ModuleAdminService.NewSecret())))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }

            // 401: Wrong API key length / non-existent module / invalid X-Module-Id
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/{Guid.NewGuid()}", activeModule.Id, "short-key")))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/{Guid.NewGuid()}", Guid.NewGuid(), activeKey)))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }
            using (var req = new HttpRequestMessage(HttpMethod.Get, $"/api/modules/users/{Guid.NewGuid()}"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeKey);
                req.Headers.Add("X-Module-Id", "not-a-guid");
                using var resp = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }

            // 403: Inactive module
            using (var resp = await client.SendAsync(AuthorizedGet($"/api/modules/users/{Guid.NewGuid()}", inactiveModule.Id, inactiveKey)))
            {
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            }
            using (var resp = await client.SendAsync(AuthorizedGet("/api/modules/users?email=nadie@itsmva.edu.mx", inactiveModule.Id, inactiveKey)))
            {
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            }

            // 400: Invalid id on /{id} and ?id=..., missing/empty filters on /api/modules/users, empty email/enrollment
            foreach (var badRequestPath in new[]
            {
                "/api/modules/users/not-a-guid",
                $"/api/modules/users/{Guid.Empty}",
                "/api/modules/users",
                "/api/modules/users?email=%20%20",
                "/api/modules/users?id=not-a-guid",
                $"/api/modules/users?id={Guid.Empty}",
                "/api/modules/users?fullName=%20%20",
                "/api/modules/users/by-email",
                "/api/modules/users/by-email?email=%20%20",
                "/api/modules/users/by-enrollment",
                "/api/modules/users/by-enrollment/%20%20"
            })
            {
                using var resp = await client.SendAsync(AuthorizedGet(badRequestPath, activeModule.Id, activeKey));
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            }

            // 404: Nonexistent valid lookups
            foreach (var notFoundPath in new[]
            {
                $"/api/modules/users/{Guid.NewGuid()}",
                $"/api/modules/users/by-email?email=inexistente-{suffix}@itsmva.edu.mx",
                "/api/modules/users/by-enrollment/z99999999"
            })
            {
                using var resp = await client.SendAsync(AuthorizedGet(notFoundPath, activeModule.Id, activeKey));
                Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
            }
        }
        finally
        {
            db.ChangeTracker.Clear();
            foreach (var id in new[] { activeModule.Id, inactiveModule.Id })
            {
                var mod = await db.Set<ExternalModule>().SingleOrDefaultAsync(m => m.Id == id);
                if (mod is not null) db.Remove(mod);
            }
            await db.SaveChangesAsync();
        }
    }
}
