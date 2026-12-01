using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Users.Domain.Players;

namespace Users.Infrastructure.Persistence.Configurations;

internal sealed class PlayerConfiguration : IEntityTypeConfiguration<Player>
{
    public void Configure(EntityTypeBuilder<Player> builder)
    {
        builder.ToTable("Players");

        builder.HasKey(player => player.Id);

        builder.Property(player => player.SubjectId)
            .HasMaxLength(Player.SubjectIdMaxLength)
            .IsRequired();

        // One profile per identity provider subject.
        builder.HasIndex(player => player.SubjectId).IsUnique();

        builder.Property(player => player.DisplayName)
            .HasMaxLength(Player.DisplayNameMaxLength)
            .IsRequired();

        builder.Property(player => player.Email)
            .HasMaxLength(Player.EmailMaxLength)
            .IsRequired();

        builder.Property(player => player.CreatedAt).IsRequired();
        builder.Property(player => player.UpdatedAt).IsRequired();
    }
}
