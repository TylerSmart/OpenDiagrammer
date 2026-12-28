using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class BoardFavoriteConfiguration : IEntityTypeConfiguration<BoardFavorite>
{
    public void Configure(EntityTypeBuilder<BoardFavorite> builder)
    {
        builder.ToTable("BoardFavorites");

        builder.HasKey(f => f.Id);

        builder.HasIndex(f => new { f.UserId, f.BoardId }).IsUnique();

        builder
            .HasOne(f => f.Board)
            .WithMany(b => b.Favorites)
            .HasForeignKey(f => f.BoardId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(f => f.User)
            .WithMany()
            .HasForeignKey(f => f.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
