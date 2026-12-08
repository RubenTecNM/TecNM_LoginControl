namespace TecNM.Api.Data;

public sealed class Student
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string EnrollmentNumber { get; set; } = string.Empty;
    public string? Career { get; set; }
    public int? Semester { get; set; }
}
