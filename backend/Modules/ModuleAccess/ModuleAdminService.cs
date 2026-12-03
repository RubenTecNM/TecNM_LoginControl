using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TecNM.Api.Data;

namespace TecNM.Api.Modules.ModuleAccess;

public sealed record ModuleInput(string Name, string EntryUrl, [property: JsonRequired] bool IsActive, bool AdminOnly = false);
public sealed record ModuleView(
    Guid Id,
    string Name,
    string EntryUrl,
    bool IsActive,
    bool AdminOnly = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DebugWarning = null);
public sealed record ModuleCreated(ModuleView Module, string ApiKey);
public sealed record AssignmentInput([property: JsonRequired] bool IsActive);
public sealed record AssignmentBatch(string Mode, Guid[]? UserIds, [property: JsonRequired] bool IsActive);
public sealed record BatchResult(int Created, int Changed, int Unchanged);
public sealed class ModuleAccessException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class ModuleAdminService(TecNMDbContext db, IHostEnvironment? environment = null)
{
    private bool IsDevelopment => environment?.IsDevelopment() == true;

    public static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    public static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
    public static ModuleView View(ExternalModule x, bool isDevelopment = false) =>
        new(x.Id, x.Name, x.EntryUrl, x.IsActive, x.AdminOnly, GetDebugWarning(x.EntryUrl, isDevelopment));

    public async Task<List<ModuleView>> ListAsync(CancellationToken ct)
    {
        var modules = await db.Set<ExternalModule>().AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync(ct);
        return modules.Select(x => View(x, IsDevelopment)).ToList();
    }

    public static string? GetDebugWarning(string entryUrl, bool isDevelopment)
    {
        if (!isDevelopment || TryNormalizeEntryUrl(entryUrl, out _, out var scheme)) return null;
        return string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            ? "Inaccesible por falta de certificado HTTPS (usa HTTP y requiere HTTPS)."
            : "Inaccesible: la URL registrada debe ser un sitio base HTTPS válido.";
    }

    public static string ResolveRemoteLoginUrl(string entryUrl) =>
        $"{NormalizeEntryUrl(entryUrl)}/auth/remote-login";

    private static bool TryNormalizeEntryUrl(string entryUrl, out string normalized, out string? scheme)
    {
        normalized = "";
        scheme = null;
        if (string.IsNullOrWhiteSpace(entryUrl)
            || entryUrl.Contains('?')
            || entryUrl.Contains('#')
            || !Uri.TryCreate(entryUrl.Trim(), UriKind.Absolute, out var uri))
            return false;
        scheme = uri.Scheme;
        if (uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.Query)
            || uri.AbsolutePath != "/")
            return false;
        normalized = uri.GetLeftPart(UriPartial.Authority);
        return true;
    }

    private static string NormalizeEntryUrl(string entryUrl) =>
        TryNormalizeEntryUrl(entryUrl, out var normalized, out _)
            ? normalized
            : throw new ModuleAccessException(400, "Nombre o URL de módulo inválidos.");

    private static string Validate(ModuleInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 150)
            throw new ModuleAccessException(400, "Nombre o URL de módulo inválidos.");
        return NormalizeEntryUrl(input.EntryUrl);
    }

    public async Task<ModuleCreated> CreateAsync(ModuleInput input, CancellationToken ct)
    {
        var entryUrl = Validate(input); var key = NewSecret();
        var module = new ExternalModule { Id = Guid.NewGuid(), Name = input.Name.Trim(), EntryUrl = entryUrl, IsActive = input.IsActive, AdminOnly = input.AdminOnly, ApiKeyHash = Hash(key) };
        db.Add(module); await db.SaveChangesAsync(ct); return new(View(module, IsDevelopment), key);
    }
    public async Task<ModuleView> UpdateAsync(Guid id, ModuleInput input, CancellationToken ct)
    {
        var entryUrl = Validate(input); await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var module = await RequireModule(id, ct);
        if (module.EntryUrl != entryUrl) await InvalidateAsync(id, ct);
        module.Name = input.Name.Trim(); module.EntryUrl = entryUrl; module.IsActive = input.IsActive; module.AdminOnly = input.AdminOnly;
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return View(module, IsDevelopment);
    }
    public async Task<string> RotateAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var module = await RequireModule(id, ct); var key = NewSecret(); module.ApiKeyHash = Hash(key);
        await InvalidateAsync(id, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return key;
    }
    private Task<int> InvalidateAsync(Guid moduleId, CancellationToken ct) => db.Set<ModuleAuthToken>()
        .Where(x => x.ModuleId == moduleId && x.UsedAt == null).ExecuteUpdateAsync(update => update.SetProperty(x => x.UsedAt, DateTimeOffset.UtcNow), ct);
    private async Task<ExternalModule> RequireModule(Guid id, CancellationToken ct) =>
        await db.Set<ExternalModule>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ModuleAccessException(404, "Módulo no encontrado.");
    public async Task<object> UsersAsync(string? search, CancellationToken ct)
    {
        var query = db.Set<User>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim().ToLowerInvariant(); query = query.Where(x => x.FirstNames.ToLower().Contains(term) || x.PaternalLastName.ToLower().Contains(term) || (x.GoogleEmail != null && x.GoogleEmail.ToLower().Contains(term)) || (x.MicrosoftEmail != null && x.MicrosoftEmail.ToLower().Contains(term))); }
        return await query.OrderBy(x => x.FirstNames).ThenBy(x => x.Id).Select(x => new { x.Id, x.FirstNames, x.PaternalLastName, x.MaternalLastName, x.GoogleEmail, x.MicrosoftEmail }).ToListAsync(ct);
    }
    public async Task<object> UserModulesAsync(Guid userId, CancellationToken ct)
    {
        var userInfo = await db.Set<User>().AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => new { IsAdmin = x.UserType.Code == "admin" || x.UserType.Code == "superadmin" })
            .SingleOrDefaultAsync(ct) ?? throw new ModuleAccessException(404, "Usuario no encontrado.");
        return await db.Set<ExternalModule>().AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.EntryUrl,
                ModuleActive = x.IsActive,
                x.AdminOnly,
                IsActive = (!x.AdminOnly || userInfo.IsAdmin) && !db.Set<UserModule>().Any(a => a.ModuleId == x.Id && a.UserId == userId && !a.IsActive)
            }).ToListAsync(ct);
    }
    public async Task<object> ModuleUsersAsync(Guid moduleId, CancellationToken ct)
    {
        var module = await RequireModule(moduleId, ct);
        return await db.Set<User>().AsNoTracking().OrderBy(x => x.FirstNames).ThenBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.FirstNames,
                x.PaternalLastName,
                x.MaternalLastName,
                x.GoogleEmail,
                x.MicrosoftEmail,
                IsActive = (!module.AdminOnly || x.UserType.Code == "admin" || x.UserType.Code == "superadmin")
                    && !db.Set<UserModule>().Any(a => a.ModuleId == moduleId && a.UserId == x.Id && !a.IsActive)
            }).ToListAsync(ct);
    }
    public async Task<BatchResult> SetAssignmentAsync(Guid userId, Guid moduleId, bool active, CancellationToken ct)
    {
        if (!await db.Set<User>().AnyAsync(x => x.Id == userId, ct)) throw new ModuleAccessException(404, "Usuario no encontrado.");
        return await BulkAsync(moduleId, new("selected", [userId], active), ct);
    }
    public async Task<BatchResult> BulkAsync(Guid moduleId, AssignmentBatch input, CancellationToken ct)
    {
        if (input.Mode is not ("all" or "selected") || (input.Mode == "selected" && (input.UserIds is null || input.UserIds.Length == 0)) || (input.Mode == "all" && input.UserIds is { Length: > 0 }))
            throw new ModuleAccessException(400, "Selecciona usuarios o el alcance completo de forma explícita.");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            try
            {
                await RequireModule(moduleId, ct);
                var ids = input.Mode == "all" ? await db.Set<User>().Select(x => x.Id).ToArrayAsync(ct) : input.UserIds!.Distinct().ToArray();
                if (input.Mode == "selected" && await db.Set<User>().CountAsync(x => ids.Contains(x.Id), ct) != ids.Length) throw new ModuleAccessException(400, "La selección contiene usuarios inexistentes.");
                var existing = await db.Set<UserModule>().Where(x => x.ModuleId == moduleId && ids.Contains(x.UserId)).ToDictionaryAsync(x => x.UserId, ct);
                var created = 0; var changed = 0; var unchanged = 0;
                foreach (var id in ids)
                {
                    if (existing.TryGetValue(id, out var row)) { if (row.IsActive == input.IsActive) unchanged++; else { row.IsActive = input.IsActive; changed++; } }
                    else if (!input.IsActive) { db.Add(new UserModule { UserId = id, ModuleId = moduleId, IsActive = false }); created++; }
                    // Under opt-out access, users without a user_modules row already have access, so enabling stays a no-op.
                    else unchanged++;
                }
                await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return new(created, changed, unchanged);
            }
            catch (Exception e) when (IsSerializationConflict(e, includeUniqueViolation: true))
            {
                await transaction.RollbackAsync(ct); db.ChangeTracker.Clear();
                if (attempt == 2) throw new ModuleAccessException(409, "La asignación cambió simultáneamente. Inténtalo nuevamente.");
            }
        }
        throw new ModuleAccessException(409, "No fue posible actualizar las asignaciones.");
    }

    internal static bool IsSerializationConflict(Exception ex, bool includeUniqueViolation = false)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is PostgresException pg && (pg.SqlState is "40001" or "40P01" || (includeUniqueViolation && pg.SqlState == "23505")))
                return true;
        }
        return false;
    }
}
