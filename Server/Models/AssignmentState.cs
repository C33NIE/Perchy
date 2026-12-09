namespace DesktopDisplayBoard.Server.Models;

public enum AssignmentState
{
    None,       // normal task, never assigned
    Sent,       // sender's read-only receipt — awaiting response
    Accepted,   // sender's receipt — recipient accepted
    Rejected,   // sender's receipt — recipient rejected
    Incoming    // recipient's card — not yet accepted or rejected
}
