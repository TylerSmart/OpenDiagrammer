using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class BoardShareLinkConfiguration : IEntityTypeConfiguration<BoardShareLink>
{
    public void Configure(EntityTypeBuilder<BoardShareLink> builder)
    {
        builder.HasKey(l => l.Id);

        builder.Property(l => l.Token).IsRequired().HasMaxLength(128);
        builder.HasIndex(l => l.Token).IsUnique();

        builder.Property(l => l.Label).HasMaxLength(160);

        builder.Property(l => l.FrameId).HasMaxLength(120);

        builder
            .HasOne(l => l.Board)
            .WithMany(b => b.ShareLinks)
            .HasForeignKey(l => l.BoardId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(l => l.CreatedByUser)
            .WithMany()
            .HasForeignKey(l => l.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(l => new { l.BoardId, l.CreatedAt });
    }
}
