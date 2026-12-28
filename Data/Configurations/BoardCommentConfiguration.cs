using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class BoardCommentConfiguration : IEntityTypeConfiguration<BoardComment>
{
    public void Configure(EntityTypeBuilder<BoardComment> builder)
    {
        builder.ToTable("BoardComments");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Body).IsRequired().HasMaxLength(2000);

        builder.Property(c => c.ShapeId).HasMaxLength(128);

        builder.Property(c => c.CreatedBy).IsRequired().HasMaxLength(256);

        builder.Property(c => c.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(c => new
        {
            c.BoardId,
            c.ParentCommentId,
            c.CreatedAt,
        });

        builder
            .HasOne(c => c.Board)
            .WithMany(b => b.Comments)
            .HasForeignKey(c => c.BoardId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(c => c.ParentComment)
            .WithMany(c => c.Replies)
            .HasForeignKey(c => c.ParentCommentId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(c => c.Author)
            .WithMany()
            .HasForeignKey(c => c.AuthorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne(c => c.ResolvedBy)
            .WithMany()
            .HasForeignKey(c => c.ResolvedById)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
