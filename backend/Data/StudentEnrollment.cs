using System.Text.RegularExpressions;

namespace TecNM.Api.Data;

public static partial class StudentEnrollment
{
    [GeneratedRegex("^[a-z]+[0-9]{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex EnrollmentRegex();

    public static string Normalize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Trim().ToLowerInvariant();
    }

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && EnrollmentRegex().IsMatch(Normalize(value));

    public static bool TryExtractFromEmail(string? email, out string enrollment)
    {
        enrollment = string.Empty;
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex == trimmed.Length - 1 || trimmed.LastIndexOf('@') != atIndex)
        {
            return false;
        }

        var candidate = Normalize(trimmed[..atIndex]);
        if (!EnrollmentRegex().IsMatch(candidate))
        {
            return false;
        }

        enrollment = candidate;
        return true;
    }
}
