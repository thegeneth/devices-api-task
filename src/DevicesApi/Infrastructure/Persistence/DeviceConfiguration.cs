using DevicesApi.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DevicesApi.Infrastructure.Persistence;

internal sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> builder)
    {
        builder.ToTable("devices");

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(d => d.Name).HasColumnName("name").HasMaxLength(Device.NameMaxLength).IsRequired();

        builder.Property(d => d.Brand)
            .HasColumnName("brand")
            .HasMaxLength(Device.BrandMaxLength)
            .UseCollation(AppDbContext.CaseInsensitiveCollation)
            .IsRequired();

        // Stored as text ("Available", "InUse", "Inactive") so the table is readable and
        // reordering enum members can never corrupt data.
        builder.Property(d => d.State)
            .HasColumnName("state")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(d => d.CreationTime)
            .HasColumnName("creation_time")
            .IsRequired()
            .ValueGeneratedNever();

        // Never written by an UPDATE statement, even if someone tries to modify it.
        builder.Property(d => d.CreationTime).Metadata.SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Throw);

        // Maps to PostgreSQL's xmin system column: concurrent updates fail instead of silently overwriting.
        builder.Property(d => d.Version).IsRowVersion();

        builder.Ignore(d => d.IsInUse);

        builder.HasIndex(d => d.Brand).HasDatabaseName("ix_devices_brand");
        builder.HasIndex(d => d.State).HasDatabaseName("ix_devices_state");
        builder.HasIndex(d => new { d.CreationTime, d.Id }).HasDatabaseName("ix_devices_creation_time_id");
    }
}
