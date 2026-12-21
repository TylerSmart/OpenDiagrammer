using App.Core.Authentication;

namespace App.Data.Entities;

public sealed class UserNotificationPreference : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public bool NotifyOnGeneral { get; set; } = true;

    public bool NotifyOnBoardShared { get; set; } = true;

    public bool NotifyOnBoardRoleUpdated { get; set; } = true;

    public bool NotifyOnBoardRemoved { get; set; } = true;

    public bool NotifyOnOwnershipTransferred { get; set; } = true;

    public bool EnableWebPush { get; set; } = true;

    public int? QuietHoursStartUtc { get; set; }

    public int? QuietHoursEndUtc { get; set; }

    public string? TimeZoneId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;
}
