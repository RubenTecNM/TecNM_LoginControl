using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.WebUtilities;
using TecNM.Api.Data;
using TecNM.Api.Modules.ModuleAccess;
using Xunit;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using TecNM.Api.Modules.Session;

namespace TecNM.Session.Tests;

public sealed class ModuleTests
{
    private static TecNMDbContext Database() => new(new DbContextOptionsBuilder<TecNMDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE") ?? throw new InvalidOperationException("Falta base aislada" )).Options);

    [Fact]
    public async Task AdministrationChecksCurrentRoleAndOrigin()
    {
        await using var db = Database();
        var user = new User { Id = Guid.NewGuid(), UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000001"), FirstNames = "Admin", PaternalLastName = "Prueba", GoogleEmail = $"{Guid.NewGuid():N}@itsmva.edu.mx" };
        db.Add(user); await db.SaveChangesAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
            ["Session:FrontendUrl"] = "https://localhost:5173", ["Session:Issuer"] = "issuer", ["Session:Audience"] = "audience", ["Session:SigningKey"] = Convert.ToBase64String(new byte[32]) }).Build();
        var sessions = new SessionService(db, configuration);
        var controller = new ModuleAdminController(new ModuleAdminService(db),sessions) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<UnauthorizedResult>(await controller.List(default));
        var loaded = await db.Set<User>().Include(x => x.UserType).SingleAsync(x => x.Id == user.Id);
        var token = sessions.CreateToken(loaded, out _);
        controller.Request.Headers.Cookie = $"{SessionService.CookieName}={token}";
        Assert.IsType<OkObjectResult>(await controller.List(default));
        Assert.Equal(403, ((StatusCodeResult)await controller.Create(new("X","https://example.test",true),default)).StatusCode);
        controller.Request.Headers.Origin = "https://localhost:5173";
        Assert.IsType<OkObjectResult>(await controller.Create(new("X","https://example.test",true),default));
        loaded.UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000002"); await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(403, ((StatusCodeResult)await controller.List(default)).StatusCode);
    }

    [Fact]
    public void MutationsRequireExplicitActiveField()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ModuleInput>("{\"name\":\"X\",\"entryUrl\":\"https://example.test\"}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AssignmentInput>("{}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AssignmentBatch>("{\"mode\":\"all\"}", options));
    }

    [Fact]
    public async Task ModuleUrlsRequireHttpsBaseSiteOnly()
    {
        Assert.Equal("https://example.test/auth/remote-login", ModuleAdminService.ResolveRemoteLoginUrl("https://example.test"));
        Assert.Equal("https://example.test/auth/remote-login", ModuleAdminService.ResolveRemoteLoginUrl("https://example.test/"));

        var admin = new ModuleAdminService(new TecNMDbContext(new DbContextOptions<TecNMDbContext>()));
        foreach (var url in new[]
        {
            "http://localhost:3000",
            "http://127.0.0.1:8080",
            "http://example.test",
            "https://example.test/custom",
            "https://example.test/receive",
            "https://example.test?foo=bar",
            "https://example.test/?",
            "https://example.test#frag",
            "https://user@example.test"
        })
        {
            var createEx = await Assert.ThrowsAsync<ModuleAccessException>(() => admin.CreateAsync(new("Modulo", url, true), default));
            Assert.Equal(400, createEx.StatusCode);

            var updateEx = await Assert.ThrowsAsync<ModuleAccessException>(() => admin.UpdateAsync(Guid.NewGuid(), new("Modulo", url, true), default));
            Assert.Equal(400, updateEx.StatusCode);

            var resolveEx = Assert.Throws<ModuleAccessException>(() => ModuleAdminService.ResolveRemoteLoginUrl(url));
            Assert.Equal(400, resolveEx.StatusCode);
        }
    }

    [Fact]
    public async Task AssignmentAndExchangeEnforceCurrentPermissionsAndSingleUse()
    {
        await using var db = Database();
        var user = new User { Id = Guid.NewGuid(), UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000004"), FirstNames = "Prueba", PaternalLastName = "Módulo", GoogleEmail = $"{Guid.NewGuid():N}@itsmva.edu.mx" };
        db.Add(user); await db.SaveChangesAsync();
        var admin = new ModuleAdminService(db);
        var module = await admin.CreateAsync(new("Prueba", "https://example.test/", true), default);
        Assert.Equal("https://example.test", module.Module.EntryUrl);
        Assert.False(module.Module.AdminOnly);
        var adminOnlyModule = await admin.CreateAsync(new("Solo Admin", "https://admin.example.test", true, AdminOnly: true), default);
        Assert.True(adminOnlyModule.Module.AdminOnly);
        var catalog = await admin.ListAsync(default);
        Assert.False(catalog.Single(m => m.Id == module.Module.Id).AdminOnly);
        Assert.True(catalog.Single(m => m.Id == adminOnlyModule.Module.Id).AdminOnly);

        var exchange = new ModuleExchangeService(db);
        var initialVisible = await exchange.ListAsync(user.Id, default);
        Assert.Contains(initialVisible, m => m.Id == module.Module.Id);
        Assert.DoesNotContain(initialVisible, m => m.Id == adminOnlyModule.Module.Id);
        Assert.Equal(403, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.LaunchAsync(user.Id, adminOnlyModule.Module.Id, default))).StatusCode);

        // Opt-out: enabling a user with no prior row is a no-op; disabling without a prior row inserts an exclusion.
        Assert.Equal(new BatchResult(0, 0, 1), await admin.SetAssignmentAsync(user.Id, module.Module.Id, true, default));
        Assert.Equal(new BatchResult(1, 0, 0), await admin.BulkAsync(module.Module.Id, new("selected", [user.Id, user.Id], false), default));
        Assert.DoesNotContain(await exchange.ListAsync(user.Id, default), m => m.Id == module.Module.Id);
        Assert.Equal(403, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.LaunchAsync(user.Id, module.Module.Id, default))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<ModuleAccessException>(() => admin.BulkAsync(module.Module.Id, new("selected", [user.Id, Guid.NewGuid()], false), default))).StatusCode);

        Assert.Equal(new BatchResult(0, 1, 0), await admin.SetAssignmentAsync(user.Id, module.Module.Id, true, default));
        Assert.Equal(new BatchResult(0, 0, 1), await admin.SetAssignmentAsync(user.Id, module.Module.Id, true, default));
        Assert.Contains(await exchange.ListAsync(user.Id, default), m => m.Id == module.Module.Id);

        var later = new User { Id = Guid.NewGuid(), UserTypeId = user.UserTypeId, FirstNames = "Nueva", PaternalLastName = "Persona", GoogleEmail = $"{Guid.NewGuid():N}@itsmva.edu.mx" };
        db.Add(later); await db.SaveChangesAsync();
        var laterVisible = await exchange.ListAsync(later.Id, default);
        Assert.Contains(laterVisible, m => m.Id == module.Module.Id);
        Assert.DoesNotContain(laterVisible, m => m.Id == adminOnlyModule.Module.Id);
        await admin.SetAssignmentAsync(later.Id, module.Module.Id, false, default);
        Assert.DoesNotContain(await exchange.ListAsync(later.Id, default), m => m.Id == module.Module.Id);

        var sessionId = Guid.NewGuid();
        var sessionExpiry = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds());
        async Task<string> Launch()
        {
            var launchUrl = await exchange.LaunchAsync(user.Id, module.Module.Id, default);
            var launchUri = new Uri(launchUrl);
            Assert.Equal("https://example.test", launchUri.GetLeftPart(UriPartial.Authority));
            Assert.Equal("/auth/remote-login", launchUri.AbsolutePath);
            var ticket = QueryHelpers.ParseQuery(launchUri.Query)["ticket"].ToString();
            Assert.False(string.IsNullOrEmpty(ticket));
            var state = new string('a', 32);
            Assert.Equal(400, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.AuthorizeAsync(Guid.NewGuid(), sessionId, sessionExpiry, ticket, state, default))).StatusCode);
            var authorizeUrl = await exchange.AuthorizeAsync(user.Id, sessionId, sessionExpiry, ticket, state, default);
            var authorizeUri = new Uri(authorizeUrl);
            Assert.Equal("https://example.test", authorizeUri.GetLeftPart(UriPartial.Authority));
            Assert.Equal("/auth/remote-login", authorizeUri.AbsolutePath);
            var authorizeQuery = QueryHelpers.ParseQuery(authorizeUri.Query);
            Assert.Equal(state, authorizeQuery["state"].ToString());
            return authorizeQuery["code"].ToString();
        }
        var code = await Launch();
        Assert.Equal(401, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.ExchangeAsync(module.Module.Id,"invalid",code,default))).StatusCode);
        var result = JsonSerializer.Serialize(await exchange.ExchangeAsync(module.Module.Id,module.ApiKey,code,default));
        using var json = JsonDocument.Parse(result);
        Assert.Equal(user.Id, json.RootElement.GetProperty("user").GetProperty("Id").GetGuid());
        Assert.Equal(6, json.RootElement.GetProperty("user").EnumerateObject().Count());
        Assert.Equal(sessionId, json.RootElement.GetProperty("session").GetProperty("id").GetGuid());
        var validation = new ValidateSessionInput(module.Module.Id, user.Id, sessionId, sessionExpiry);
        Assert.True(await exchange.ValidateSessionAsync(validation, module.ApiKey, default));
        db.Add(new RevokedSession { Id = sessionId, ExpiresAt = sessionExpiry }); await db.SaveChangesAsync();
        Assert.False(await exchange.ValidateSessionAsync(validation, module.ApiKey, default));
        db.Remove(await db.Set<RevokedSession>().SingleAsync(s => s.Id == sessionId)); await db.SaveChangesAsync();
        Assert.Equal(400, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.ExchangeAsync(module.Module.Id,module.ApiKey,code,default))).StatusCode);
        code = await Launch();
        var concurrentCode = code;
        async Task<bool> Redeem()
        {
            await using var context = Database();
            try { await new ModuleExchangeService(context).ExchangeAsync(module.Module.Id,module.ApiKey,concurrentCode,default); return true; }
            catch (ModuleAccessException) { return false; }
        }
        Assert.Single(await Task.WhenAll(Redeem(), Redeem()), success => success);
        code = await Launch();
        var pending = await db.Set<ModuleAuthToken>().SingleAsync(t => t.TokenHash == ModuleAdminService.Hash(code));
        pending.CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-2); pending.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1); await db.SaveChangesAsync();
        Assert.Equal(400, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.ExchangeAsync(module.Module.Id,module.ApiKey,code,default))).StatusCode);
        code = await Launch();
        await admin.SetAssignmentAsync(user.Id,module.Module.Id,false,default);
        Assert.Equal(403, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.ExchangeAsync(module.Module.Id,module.ApiKey,code,default))).StatusCode);
        await admin.SetAssignmentAsync(user.Id,module.Module.Id,true,default);
        var key = await admin.RotateAsync(module.Module.Id,default);
        Assert.Equal(401, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.ExchangeAsync(module.Module.Id,module.ApiKey,code,default))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<ModuleAccessException>(() => exchange.ExchangeAsync(module.Module.Id,key,code,default))).StatusCode);
    }

    [Fact]
    public async Task NonHttpsModulesShowDebugWarningOnlyInDevelopment()
    {
        await using var db = Database();
        var user = new User { Id = Guid.NewGuid(), UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000004"), FirstNames = "Debug", PaternalLastName = "Prueba", GoogleEmail = $"{Guid.NewGuid():N}@itsmva.edu.mx" };
        var httpModule = new ExternalModule { Id = Guid.NewGuid(), Name = $"HttpPendiente-{Guid.NewGuid():N}", EntryUrl = "http://10.12.13.141:6030", IsActive = true, ApiKeyHash = ModuleAdminService.Hash(ModuleAdminService.NewSecret()) };
        var httpsModule = new ExternalModule { Id = Guid.NewGuid(), Name = $"HttpsOk-{Guid.NewGuid():N}", EntryUrl = "https://example.test", IsActive = true, ApiKeyHash = ModuleAdminService.Hash(ModuleAdminService.NewSecret()) };
        db.AddRange(user, httpModule, httpsModule);
        await db.SaveChangesAsync();

        try
        {
            var devEnv = new TestHostEnvironment(Environments.Development);
            var prodEnv = new TestHostEnvironment(Environments.Production);
            var webJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);

            var devAdmin = await new ModuleAdminService(db, devEnv).ListAsync(default);
            var devExchange = await new ModuleExchangeService(db, devEnv).ListAsync(user.Id, default);
            var httpDev = Assert.Single(devAdmin, m => m.Id == httpModule.Id);
            Assert.Contains("HTTPS", httpDev.DebugWarning);
            Assert.Contains("certificado", httpDev.DebugWarning);
            Assert.Equal(httpDev.DebugWarning, Assert.Single(devExchange, m => m.Id == httpModule.Id).DebugWarning);
            Assert.Null(Assert.Single(devAdmin, m => m.Id == httpsModule.Id).DebugWarning);
            Assert.Contains("\"debugWarning\":", JsonSerializer.Serialize(httpDev, webJson));

            var prodAdmin = await new ModuleAdminService(db, prodEnv).ListAsync(default);
            var prodExchange = await new ModuleExchangeService(db, prodEnv).ListAsync(user.Id, default);
            var httpProd = Assert.Single(prodAdmin, m => m.Id == httpModule.Id);
            Assert.Null(httpProd.DebugWarning);
            Assert.Null(Assert.Single(prodExchange, m => m.Id == httpModule.Id).DebugWarning);
            Assert.DoesNotContain("debugWarning", JsonSerializer.Serialize(httpProd, webJson));
        }
        finally
        {
            db.RemoveRange(httpModule, httpsModule, user);
            await db.SaveChangesAsync();
        }
    }

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "TecNM.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
