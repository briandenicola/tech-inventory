using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TechInventory.Domain.Entities;

namespace TechInventory.Infrastructure.Persistence.Configurations;

public sealed class NotificationReadMarkerConfiguration : IEntityTypeConfiguration<NotificationReadMarker>
{
    public void Configure(EntityTypeBuilder<NotificationReadMarker> builder)
    {
        builder.ToTable("NotificationReadMarkers");
        builder.HasKey(entity => entity.Id);

        builder.Property(entity => entity.Id)
            .ValueGeneratedNever();

        builder.Property(entity => entity.PrincipalId)
            .HasMaxLength(NotificationReadMarker.PrincipalIdMaxLength)
            .UseCollation("NOCASE")
            .IsRequired();

        builder.Property(entity => entity.LastSeenAt)
            .IsRequired();

        builder.Property(entity => entity.CreatedAt)
            .IsRequired();

        builder.Property(entity => entity.CreatedBy)
            .HasMaxLength(256);

        builder.Property(entity => entity.ModifiedAt)
            .IsRequired();

        builder.Property(entity => entity.ModifiedBy)
            .HasMaxLength(256);

        // One marker per principal; also the lookup key for every feed request.
        builder.HasIndex(entity => entity.PrincipalId)
            .IsUnique();
    }
}
