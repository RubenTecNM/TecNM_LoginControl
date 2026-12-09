using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TecNM.Api.Data;

namespace TecNM.Api.Modules.ModuleAccess;

public sealed record ModuleUserStudentDto(
    string EnrollmentNumber,
    Guid? CareerId,
    string? CareerName,
    int? Semester);

public sealed record ModuleUserQueryDto(
    Guid Id,
    string FirstNames,
    string PaternalLastName,
    string? MaternalLastName,
    string? GoogleEmail,
    string? MicrosoftEmail,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModuleUserStudentDto? Student);

/// <summary>
/// Provides server-to-server user lookup queries for authenticated external modules.
/// </summary>
public sealed class ModuleUserQueryService(TecNMDbContext db)
{
    private const string UnauthorizedMessage = "No fue posible autorizar el acceso.";

    public async Task<ModuleUserQueryDto?> GetByIdAsync(Guid moduleId, string apiKey, string? id, CancellationToken ct)
    {
        await AuthorizeModuleAsync(moduleId, apiKey, ct);

        var userId = ParseUserId(id ?? string.Empty);

        var user = await BaseUsersQuery()
            .SingleOrDefaultAsync(u => u.Id == userId, ct);

        return user is null ? null : ToDto(user);
    }

    public async Task<ModuleUserQueryDto?> GetByEmailAsync(Guid moduleId, string apiKey, string? email, CancellationToken ct)
    {
        await AuthorizeModuleAsync(moduleId, apiKey, ct);

        if (string.IsNullOrWhiteSpace(email))
        {
            throw new ModuleAccessException(400, "El correo electrónico es obligatorio.");
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await BaseUsersQuery()
            .Where(u => (u.GoogleEmail != null && u.GoogleEmail.ToLower() == normalizedEmail)
                        || (u.MicrosoftEmail != null && u.MicrosoftEmail.ToLower() == normalizedEmail))
            .OrderBy(u => u.Id)
            .FirstOrDefaultAsync(ct);

        return user is null ? null : ToDto(user);
    }

    public async Task<ModuleUserQueryDto?> GetByEnrollmentAsync(Guid moduleId, string apiKey, string? enrollment, CancellationToken ct)
    {
        await AuthorizeModuleAsync(moduleId, apiKey, ct);

        if (string.IsNullOrWhiteSpace(enrollment))
        {
            throw new ModuleAccessException(400, "La matrícula es obligatoria.");
        }

        var normalizedEnrollment = StudentEnrollment.Normalize(enrollment);
        var user = await BaseUsersQuery()
            .SingleOrDefaultAsync(
                u => u.Student != null && u.Student.EnrollmentNumber.ToLower() == normalizedEnrollment,
                ct);

        return user is null ? null : ToDto(user);
    }

    public async Task<IReadOnlyList<ModuleUserQueryDto>> SearchAsync(
        Guid moduleId,
        string apiKey,
        string? id,
        string? email,
        string? enrollment,
        string? fullName,
        CancellationToken ct)
    {
        await AuthorizeModuleAsync(moduleId, apiKey, ct);

        Guid? parsedId = id is null ? null : ParseUserId(id);

        string? normalizedFullName = null;
        if (fullName is not null)
        {
            normalizedFullName = NormalizeFullName(fullName);
            if (normalizedFullName.Length == 0)
            {
                throw new ModuleAccessException(400, "El nombre completo no es válido.");
            }
        }

        var normalizedEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        var normalizedEnrollment = string.IsNullOrWhiteSpace(enrollment) ? null : StudentEnrollment.Normalize(enrollment);

        if (parsedId is null
            && normalizedEmail is null
            && normalizedEnrollment is null
            && normalizedFullName is null)
        {
            throw new ModuleAccessException(400, "Debes enviar al menos un filtro de búsqueda.");
        }

        var query = BaseUsersQuery();

        if (parsedId is Guid targetId)
        {
            query = query.Where(u => u.Id == targetId);
        }

        if (normalizedEmail is not null)
        {
            query = query.Where(u => (u.GoogleEmail != null && u.GoogleEmail.ToLower() == normalizedEmail)
                                     || (u.MicrosoftEmail != null && u.MicrosoftEmail.ToLower() == normalizedEmail));
        }

        if (normalizedEnrollment is not null)
        {
            query = query.Where(u => u.Student != null && u.Student.EnrollmentNumber.ToLower() == normalizedEnrollment);
        }

        if (normalizedFullName is not null)
        {
            query = query.Where(u =>
                ((u.FirstNames + u.PaternalLastName + (u.MaternalLastName ?? ""))
                    .Replace(" ", "")
                    .Replace("\t", "")
                    .Replace("\r", "")
                    .Replace("\n", "")
                    .ToLower()) == normalizedFullName);
        }

        var users = await query
            .OrderBy(u => u.Id)
            .ToListAsync(ct);

        return users.Select(ToDto).ToList();
    }

    private async Task AuthorizeModuleAsync(Guid moduleId, string apiKey, CancellationToken ct)
    {
        if (moduleId == Guid.Empty || string.IsNullOrWhiteSpace(apiKey) || apiKey.Length != 64)
        {
            throw new ModuleAccessException(401, UnauthorizedMessage);
        }

        var module = await db.Set<ExternalModule>()
            .AsNoTracking()
            .SingleOrDefaultAsync(m => m.Id == moduleId, ct);

        if (module is null || !CryptographicOperations.FixedTimeEquals(module.ApiKeyHash, ModuleAdminService.Hash(apiKey)))
        {
            throw new ModuleAccessException(401, UnauthorizedMessage);
        }

        if (!module.IsActive)
        {
            throw new ModuleAccessException(403, UnauthorizedMessage);
        }
    }

    private IQueryable<User> BaseUsersQuery() =>
        db.Set<User>()
            .Include(u => u.UserType)
            .Include(u => u.Student)
                .ThenInclude(s => s!.Career)
            .AsNoTracking();

    private static Guid ParseUserId(string id)
    {
        if (!Guid.TryParse(id.Trim(), out var candidateId) || candidateId == Guid.Empty)
        {
            throw new ModuleAccessException(400, "El identificador de usuario no es válido.");
        }

        return candidateId;
    }

    private static string NormalizeFullName(string fullName) =>
        string.Concat(fullName.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

    private static ModuleUserQueryDto ToDto(User user)
    {
        var student = user.UserType.Code == "default" && user.Student is not null
            ? new ModuleUserStudentDto(
                user.Student.EnrollmentNumber,
                user.Student.CareerId,
                user.Student.Career?.Name,
                user.Student.Semester)
            : null;

        return new ModuleUserQueryDto(
            user.Id,
            user.FirstNames,
            user.PaternalLastName,
            user.MaternalLastName,
            user.GoogleEmail,
            user.MicrosoftEmail,
            student);
    }
}
