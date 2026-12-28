namespace App.Data.Entities;

public sealed class BoardComment : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BoardId { get; set; }

    public Board Board { get; set; } = null!;

    public Guid? ParentCommentId { get; set; }

    public BoardComment? ParentComment { get; set; }

    public ICollection<BoardComment> Replies { get; set; } = new List<BoardComment>();

    public string? ShapeId { get; set; }

    public double WorldX { get; set; }

    public double WorldY { get; set; }

    public string Body { get; set; } = string.Empty;

    public Guid AuthorId { get; set; }

    public User Author { get; set; } = null!;

    public bool IsResolved { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public Guid? ResolvedById { get; set; }

    public User? ResolvedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
