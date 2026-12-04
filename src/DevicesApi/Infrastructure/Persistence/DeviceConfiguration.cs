using DevicesApi.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DevicesApi.Infrastructure.Persistence;

internal sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    /// <summary>States are stored with their canonical API names ("available", "in-use", "inactive").</summary>
    public static readonly ValueConverter<DeviceState, string> StateConverter =
        new(state => state.ToName(), value => DeviceStateNames.Parse(value));

    public static readonly string StateCheckSql =
        $"state IN ({string.Join(", ", DeviceStateNames.All.Select(s => $"'{s}'"))})";

    public void Configure(EntityTypeBuilder<Device> builder)
    {
        builder.ToTable("devices", table => table.HasCheckConstraint("ck_devices_state", StateCheckSql));

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(d => d.Name).HasColumnName("name").HasMaxLength(Device.NameMaxLength).IsRequired();

        builder.Property(d => d.Brand)
            .HasColumnName("brand")
            .HasMaxLength(Device.BrandMaxLength)
            .UseCollation(AppDbContext.CaseInsensitiveCollation)
            .IsRequired();

        builder.Property(d => d.State)
            .HasColumnName("state")
            .HasConversion(StateConverter)
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(d => d.CreationTime)
            .HasColumnName("creation_time")
            .IsRequired()
            .ValueGeneratedNever()
            // Never written by an UPDATE statement, even if someone tries to modify it.
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);

        builder.Property(d => d.UpdatedAt).HasColumnName("updated_at").IsRequired();

        // Maps to PostgreSQL's xmin system column: concurrent updates fail instead of silently overwriting.
        builder.Property(d => d.Version).IsRowVersion();

        builder.Ignore(d => d.IsInUse);
        builder.Ignore(d => d.PendingStateChanges);

        builder.HasIndex(d => d.Brand).HasDatabaseName("ix_devices_brand");
        builder.HasIndex(d => d.State).HasDatabaseName("ix_devices_state");
        builder.HasIndex(d => new { d.CreationTime, d.Id }).HasDatabaseName("ix_devices_creation_time_id");
    }
}

internal sealed class DeviceStateHistoryConfiguration : IEntityTypeConfiguration<DeviceStateHistoryEntry>
{
    public void Configure(EntityTypeBuilder<DeviceStateHistoryEntry> builder)
    {
        // No foreign key on purpose: the audit trail must outlive deleted devices.
        builder.ToTable("device_state_history", table =>
        {
            table.HasCheckConstraint(
                "ck_device_state_history_from_state",
                "from_state IS NULL OR from_state IN ('available', 'in-use', 'inactive')");
            table.HasCheckConstraint(
                "ck_device_state_history_to_state",
                "to_state IN ('available', 'in-use', 'inactive')");
        });
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        builder.Property(h => h.DeviceId).HasColumnName("device_id");
        builder.Property(h => h.FromState).HasColumnName("from_state").HasConversion(DeviceConfiguration.StateConverter).HasMaxLength(16);
        builder.Property(h => h.ToState).HasColumnName("to_state").HasConversion(DeviceConfiguration.StateConverter).HasMaxLength(16).IsRequired();
        builder.Property(h => h.ChangedAt).HasColumnName("changed_at");
        builder.HasIndex(h => new { h.DeviceId, h.ChangedAt }).HasDatabaseName("ix_device_state_history_device_id_changed_at");
    }
}

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_keys");
        builder.HasKey(k => new { k.Scope, k.Key });
        builder.Property(k => k.Scope).HasColumnName("scope").HasMaxLength(100);
        builder.Property(k => k.Key).HasColumnName("key").HasMaxLength(IdempotencyStore.MaxKeyLength);
        builder.Property(k => k.RequestHash).HasColumnName("request_hash").HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(k => k.ResponseBody).HasColumnName("response_body").HasColumnType("jsonb");
        builder.Property(k => k.CreatedAt).HasColumnName("created_at");
        builder.Property(k => k.ExpiresAt).HasColumnName("expires_at");
        builder.Property(k => k.CompletedAt).HasColumnName("completed_at");
        builder.HasIndex(k => k.ExpiresAt).HasDatabaseName("ix_idempotency_keys_expires_at");
    }
}
