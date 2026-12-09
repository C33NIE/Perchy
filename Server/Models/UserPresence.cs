using System.ComponentModel.DataAnnotations;

namespace DesktopDisplayBoard.Server.Models;

public class UserPresence
{
    [Key, MaxLength(128)]
    public string UserId { get; set; } = string.Empty;

    [Required, MaxLength(256)]
    public string DisplayName { get; set; } = string.Empty;

    public DateTime LastHeartbeat { get; set; } = DateTime.UtcNow;

    public bool IsOnline => DateTime.UtcNow - LastHeartbeat < TimeSpan.FromMinutes(5);
}
