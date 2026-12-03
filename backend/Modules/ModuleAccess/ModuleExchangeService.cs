using System.Data;
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TecNM.Api.Data;

namespace TecNM.Api.Modules.ModuleAccess;

public sealed record ExchangeInput(Guid ModuleId, string Code);
public sealed record ValidateSessionInput(Guid ModuleId, Guid UserId, Guid SessionId, DateTimeOffset ExpiresAt);
public sealed class ModuleExchangeService(TecNMDbContext db, IHostEnvironment? environment = null)
{
    private async Task<bool> IsAdminUserAsync(Guid userId, CancellationToken ct) =>
        await db.Set<User>().AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.UserType.Code == "admin" || u.UserType.Code == "superadmin")
            .SingleOrDefaultAsync(ct);

    private IQueryable<ExternalModule> AccessibleModulesQuery(Guid userId, bool isAdmin) =>
        db.Set<ExternalModule>().Where(m =>
            m.IsActive
            && (!m.AdminOnly || isAdmin)
            && !db.Set<UserModule>().Any(a => a.UserId == userId && a.ModuleId == m.Id && !a.IsActive));

    private async Task<bool> HasModuleAccessAsync(Guid userId, ExternalModule module, CancellationToken ct)
    {
        if (!module.IsActive) return false;
        if (module.AdminOnly && !await IsAdminUserAsync(userId, ct)) return false;
        return !await db.Set<UserModule>().AsNoTracking()
            .AnyAsync(a => a.UserId == userId && a.ModuleId == module.Id && !a.IsActive, ct);
    }

    public async Task<List<ModuleView>> ListAsync(Guid userId, CancellationToken ct)
    {
        var isAdmin = await IsAdminUserAsync(userId, ct);
        var isDevelopment = environment?.IsDevelopment() == true;
        var modules = await AccessibleModulesQuery(userId, isAdmin)
            .AsNoTracking()
            .OrderBy(m => m.Name)
            .ToListAsync(ct);
        return modules.Select(m => ModuleAdminService.View(m, isDevelopment)).ToList();
    }

    public async Task<string> LaunchAsync(Guid userId, Guid moduleId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var isAdmin = await IsAdminUserAsync(userId, ct);
            var module = await AccessibleModulesQuery(userId, isAdmin).SingleOrDefaultAsync(m => m.Id == moduleId, ct);
            if (module is null) throw new ModuleAccessException(403, "No fue posible autorizar el acceso.");
            var code = ModuleAdminService.NewSecret();
            var now = DateTimeOffset.UtcNow;
            db.Add(new ModuleAuthToken
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleId = moduleId,
                TokenHash = ModuleAdminService.Hash(code),
                CreatedAt = now,
                ExpiresAt = now.AddSeconds(60),
                BrowserConfirmed = false
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return QueryHelpers.AddQueryString(
                ModuleAdminService.ResolveRemoteLoginUrl(module.EntryUrl),
                "ticket",
                code);
        }
        catch (Exception e) when (ModuleAdminService.IsSerializationConflict(e))
        {
            throw new ModuleAccessException(409, "La operación cambió simultáneamente. Inténtalo nuevamente.");
        }
    }

    public async Task<string> AuthorizeAsync(Guid userId, Guid sessionId, DateTimeOffset sessionExpiresAt, string ticket, string state, CancellationToken ct)
    {
        if (ticket.Length != 64 || state.Length is < 32 or > 128 || state.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            throw new ModuleAccessException(400, "No fue posible autorizar el acceso.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var hash = ModuleAdminService.Hash(ticket);
            var now = DateTimeOffset.UtcNow;
            var token = await db.Set<ModuleAuthToken>()
                .SingleOrDefaultAsync(t => t.TokenHash == hash && t.UserId == userId && !t.BrowserConfirmed && t.UsedAt == null && t.ExpiresAt > now, ct);
            if (token is null) throw new ModuleAccessException(400, "No fue posible autorizar el acceso.");
            var isAdmin = await IsAdminUserAsync(userId, ct);
            var module = await AccessibleModulesQuery(userId, isAdmin).SingleOrDefaultAsync(m => m.Id == token.ModuleId, ct);
            if (module is null) throw new ModuleAccessException(403, "No fue posible autorizar el acceso.");
            var code = ModuleAdminService.NewSecret();
            token.UsedAt = now;
            db.Add(new ModuleAuthToken
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleId = module.Id,
                TokenHash = ModuleAdminService.Hash(code),
                CreatedAt = now,
                ExpiresAt = now.AddSeconds(60),
                BrowserConfirmed = true,
                CentralSessionId = sessionId,
                CentralSessionExpiresAt = sessionExpiresAt
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return QueryHelpers.AddQueryString(
                ModuleAdminService.ResolveRemoteLoginUrl(module.EntryUrl),
                new Dictionary<string, string?> { ["code"] = code, ["state"] = state });
        }
        catch (Exception e) when (ModuleAdminService.IsSerializationConflict(e))
        {
            throw new ModuleAccessException(409, "La operación cambió simultáneamente. Inténtalo nuevamente.");
        }
    }

    public async Task<object> ExchangeAsync(Guid moduleId, string apiKey, string code, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var module = await db.Set<ExternalModule>().SingleOrDefaultAsync(m => m.Id == moduleId, ct);
            if (module is null || !CryptographicOperations.FixedTimeEquals(module.ApiKeyHash, ModuleAdminService.Hash(apiKey)))
                throw new ModuleAccessException(401, "No fue posible autorizar el acceso.");
            if (!module.IsActive) throw new ModuleAccessException(403, "No fue posible autorizar el acceso.");
            var hash = ModuleAdminService.Hash(code);
            var now = DateTimeOffset.UtcNow;
            var token = await db.Set<ModuleAuthToken>()
                .SingleOrDefaultAsync(t => t.TokenHash == hash && t.ModuleId == moduleId && t.BrowserConfirmed && t.UsedAt == null && t.ExpiresAt > now, ct);
            if (token is null) throw new ModuleAccessException(400, "No fue posible autorizar el acceso.");
            if (token.CentralSessionId is not Guid sessionId || token.CentralSessionExpiresAt is not DateTimeOffset sessionExpiresAt
                || sessionExpiresAt <= now || await db.Set<RevokedSession>().AnyAsync(x => x.Id == sessionId, ct))
                throw new ModuleAccessException(403, "La sesión central ya no está vigente.");
            var user = await db.Set<User>().AsNoTracking().SingleOrDefaultAsync(u => u.Id == token.UserId, ct);
            if (user is null || !await HasModuleAccessAsync(user.Id, module, ct))
                throw new ModuleAccessException(403, "No fue posible autorizar el acceso.");
            token.UsedAt = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new
            {
                user = new { user.Id, user.FirstNames, user.PaternalLastName, user.MaternalLastName, user.GoogleEmail, user.MicrosoftEmail },
                session = new { id = sessionId, expiresAt = sessionExpiresAt }
            };
        }
        catch (Exception e) when (ModuleAdminService.IsSerializationConflict(e))
        {
            throw new ModuleAccessException(409, "La operación cambió simultáneamente. Inténtalo nuevamente.");
        }
    }

    public async Task<bool> ValidateSessionAsync(ValidateSessionInput input, string apiKey, CancellationToken ct)
    {
        var module = await db.Set<ExternalModule>().AsNoTracking().SingleOrDefaultAsync(m => m.Id == input.ModuleId, ct);
        if (module is null || !CryptographicOperations.FixedTimeEquals(module.ApiKeyHash, ModuleAdminService.Hash(apiKey)))
            throw new ModuleAccessException(401, "No fue posible autorizar el acceso.");
        if (!module.IsActive || input.SessionId == Guid.Empty || input.ExpiresAt <= DateTimeOffset.UtcNow) return false;
        if (!await HasModuleAccessAsync(input.UserId, module, ct)) return false;
        return await db.Set<ModuleAuthToken>().AsNoTracking().AnyAsync(t => t.ModuleId == input.ModuleId
            && t.UserId == input.UserId && t.CentralSessionId == input.SessionId
            && t.CentralSessionExpiresAt == input.ExpiresAt && t.BrowserConfirmed && t.UsedAt != null, ct)
            && !await db.Set<RevokedSession>().AsNoTracking().AnyAsync(r => r.Id == input.SessionId, ct);
    }
}
