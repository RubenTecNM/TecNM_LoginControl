using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TecNM.Api.Data;

public sealed class CareerConfiguration : IEntityTypeConfiguration<Career>
{
    public void Configure(EntityTypeBuilder<Career> builder)
    {
        builder.ToTable("careers");
        builder.HasKey(career => career.Id);
        builder.Property(career => career.Id).HasColumnName("id");
        builder.Property(career => career.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
        builder.HasIndex(career => career.Name).IsUnique();
    }
}
