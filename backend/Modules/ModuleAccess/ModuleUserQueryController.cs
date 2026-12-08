using Microsoft.AspNetCore.Mvc;

namespace TecNM.Api.Modules.ModuleAccess;

/// <summary>
/// Exposes user lookup endpoints for authenticated external modules.
/// </summary>
[ApiController]
[Route("api/modules/users")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ModuleUserQueryController(ModuleUserQueryService queries) : ControllerBase
{
    [HttpGet("{id}")]
    public Task<IActionResult> GetById(string id, CancellationToken ct) =>
        ExecuteAsync(async (moduleId, apiKey) =>
        {
            var user = await queries.GetByIdAsync(moduleId, apiKey, id, ct);
            return user is null
                ? NotFound(new { message = "Usuario no encontrado." })
                : Ok(user);
        });

    [HttpGet("by-email")]
    public Task<IActionResult> GetByEmail([FromQuery] string? email, CancellationToken ct) =>
        ExecuteAsync(async (moduleId, apiKey) =>
        {
            var user = await queries.GetByEmailAsync(moduleId, apiKey, email, ct);
            return user is null
                ? NotFound(new { message = "Usuario no encontrado." })
                : Ok(user);
        });

    [HttpGet("by-enrollment/{enrollment?}")]
    public Task<IActionResult> GetByEnrollment(string? enrollment, CancellationToken ct) =>
        ExecuteAsync(async (moduleId, apiKey) =>
        {
            var user = await queries.GetByEnrollmentAsync(moduleId, apiKey, enrollment, ct);
            return user is null
                ? NotFound(new { message = "Usuario no encontrado." })
                : Ok(user);
        });

    [HttpGet]
    public Task<IActionResult> Search(
        [FromQuery] string? id,
        [FromQuery] string? email,
        [FromQuery] string? enrollment,
        [FromQuery] string? fullName,
        CancellationToken ct) =>
        ExecuteAsync(async (moduleId, apiKey) =>
        {
            var users = await queries.SearchAsync(moduleId, apiKey, id, email, enrollment, fullName, ct);
            return Ok(new { users });
        });

    private async Task<IActionResult> ExecuteAsync(Func<Guid, string, Task<IActionResult>> action)
    {
        if (!TryReadModuleCredentials(out var moduleId, out var apiKey))
        {
            return Unauthorized(new { message = "No fue posible autorizar el acceso." });
        }

        try
        {
            return await action(moduleId, apiKey);
        }
        catch (ModuleAccessException e)
        {
            return StatusCode(e.StatusCode, new { message = e.Message });
        }
    }

    private bool TryReadModuleCredentials(out Guid moduleId, out string apiKey)
    {
        moduleId = Guid.Empty;
        apiKey = string.Empty;

        if (Request.Headers.Authorization.Count != 1 || Request.Headers["X-Module-Id"].Count != 1)
        {
            return false;
        }

        var authorizationHeader = Request.Headers.Authorization.ToString();
        if (!authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidateKey = authorizationHeader[7..];
        if (string.IsNullOrWhiteSpace(candidateKey)
            || candidateKey.Length != 64
            || candidateKey.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var moduleIdHeader = Request.Headers["X-Module-Id"].ToString().Trim();
        if (!Guid.TryParse(moduleIdHeader, out moduleId) || moduleId == Guid.Empty)
        {
            return false;
        }

        apiKey = candidateKey;
        return true;
    }
}
