using System.ComponentModel.DataAnnotations;

namespace DesktopDisplayBoard.Server.Models;

public class TaskRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // Whose board this card lives on (always the Azure AD object ID of the board owner)
    [Required, MaxLength(128)]
    public string OwnerId { get; set; } = string.Empty;

    [Required, MaxLength(256)]
    public string OwnerName { get; set; } = string.Empty;

    [Required, MaxLength(500)]
    public string Title { get; set; } = string.Empty;

    // null = no due date; otherwise UTC datetime
    public DateTime? DueDate { get; set; }

    public bool IsDone { get; set; }
    public bool IsPrivate { get; set; }

    public AssignmentState AssignmentState { get; set; } = AssignmentState.None;

    // Set on the sender's Sent Receipt record
    [MaxLength(128)] public string? AssignedToId { get; set; }
    [MaxLength(256)] public string? AssignedToName { get; set; }

    // Set on the recipient's Incoming/Accepted record
    [MaxLength(128)] public string? AssignedFromId { get; set; }
    [MaxLength(256)] public string? AssignedFromName { get; set; }

    // Recipient's record links back to the sender's record for propagating Accept/Reject
    public Guid? LinkedTaskId { get; set; }

    // Position within the owner's current task list (lower = higher in list)
    public int SortOrder { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
