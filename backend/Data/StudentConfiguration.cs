using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TecNM.Api.Data;

public sealed class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> builder)
    {
        builder.ToTable("students");
        builder.HasKey(student => student.UserId);
        builder.Property(student => student.UserId).HasColumnName("user_id");
        builder.Property(student => student.EnrollmentNumber).HasColumnName("enrollment_number").HasMaxLength(32).IsRequired();
        builder.Property(student => student.CareerId).HasColumnName("career_id");
        builder.Property(student => student.Semester).HasColumnName("semester");
        builder.HasOne(student => student.Career)
            .WithMany()
            .HasForeignKey(student => student.CareerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(student => student.User)
            .WithOne(user => user.Student)
            .HasForeignKey<Student>(student => student.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
