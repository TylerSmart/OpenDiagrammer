namespace App.Core.Authentication;

/// <summary>
/// OpenDiagrammer role catalog defining Guests, standard Users, and Administrators.
/// </summary>
public sealed class OpenDiagrammerRoleCatalog : IRoleCatalog
{
    public const string GuestRole = "Guest";

    private static readonly IReadOnlyList<AppRoleDefinition> Roles =
    [
        new(
            GuestRole,
            "Guest",
            "Can access and collaborate on boards shared with them, but cannot create new boards.",
            IsAdmin: false
        ),
        new(
            AppRoles.User,
            "User",
            "Standard member who can create and collaborate on diagram boards.",
            IsAdmin: false
        ),
        new(
            AppRoles.Admin,
            "Administrator",
            "Instance administrator with user management and global board oversight.",
            IsAdmin: true
        ),
    ];

    public IReadOnlyList<AppRoleDefinition> GetRoles() => Roles;

    public bool TryGetRole(string? roleName, out AppRoleDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(roleName))
        {
            var trimmed = roleName.Trim();
            foreach (var role in Roles)
            {
                if (string.Equals(role.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    definition = role;
                    return true;
                }
            }
        }

        definition = Roles[1];
        return false;
    }

    public AppRoleDefinition GetRequiredRoleOrDefault(string? roleName) =>
        TryGetRole(roleName, out var definition) ? definition : Roles[1];
}
