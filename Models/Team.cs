using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Serialization;

namespace DesktopDisplayBoard.Models
{
    /// <summary>team.xml in the shared folder.</summary>
    public class TeamInfo
    {
        /// <summary>Short code people type to join, e.g. K7Q2-9XMA.</summary>
        public string TeamId { get; set; }
        public string Name { get; set; } = "My team";
        public List<string> ManagerIds { get; set; } = new List<string>();
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        /// <summary>The drive's share link for the team folder, pasted in by a manager; goes into the invite.</summary>
        public string ShareLink { get; set; }
        /// <summary>Set once the folder is shared through Dropbox, so an invite can add it for the teammate.</summary>
        public string DropboxFolderId { get; set; }
    }

    /// <summary>members/&lt;id&gt;.xml — each person writes only their own file.</summary>
    public class TeamMember
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public DateTime LastSeen { get; set; }

        [XmlIgnore] public bool IsManager { get; set; }
        [XmlIgnore] public bool IsMe { get; set; }
        [XmlIgnore] public bool CanManage { get; set; }   // viewer is a manager and this isn't them
        [XmlIgnore] public bool IsOnline => DateTime.Now - LastSeen < TimeSpan.FromMinutes(3);
        [XmlIgnore] public string RoleText => IsManager ? "Manager" : "Member";
        [XmlIgnore] public string DisplayName => IsMe ? Name + " (you)" : Name;
        [XmlIgnore] public string LastSeenText => IsOnline ? "Online" : "Last seen " + Ago(LastSeen);
        [XmlIgnore] public string ManagerToggleText => IsManager ? "Remove manager" : "Make manager";

        [XmlIgnore]
        public string Initials
        {
            get
            {
                var parts = (Name ?? "?").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return "?";
                if (parts.Length == 1) return parts[0].Substring(0, 1).ToUpperInvariant();
                return (parts[0].Substring(0, 1) + parts[parts.Length - 1].Substring(0, 1)).ToUpperInvariant();
            }
        }

        public static string Ago(DateTime t)
        {
            var span = DateTime.Now - t;
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalMinutes < 60) return (int)span.TotalMinutes + " min ago";
            if (span.TotalHours < 24) return (int)span.TotalHours + " h ago";
            if (span.TotalDays < 30) return (int)span.TotalDays + " d ago";
            return t.ToString("d MMM");
        }
    }

    public enum AssignmentStatus { Sent, Done, Declined }

    /// <summary>assignments/&lt;id&gt;.xml — a task a manager gave to someone.</summary>
    public class Assignment
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string FromId { get; set; }
        public string FromName { get; set; }
        public string ToId { get; set; }
        public string ToName { get; set; }

        public string Title { get; set; } = "";
        public string Notes { get; set; } = "";
        public DateTime? DueDate { get; set; }
        public bool HasTime { get; set; }
        public bool IsImportant { get; set; }

        public AssignmentStatus Status { get; set; } = AssignmentStatus.Sent;
        public bool Cancelled { get; set; }
        public bool Seen { get; set; }
        /// <summary>The person moved it to "Doing". (Older versions ignore this.)</summary>
        public bool Started { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;
        /// <summary>Changed by the sender when they edit the task.</summary>
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
        public DateTime? CompletedAt { get; set; }

        [XmlIgnore] public bool HasDueDate => DueDate.HasValue;
        [XmlIgnore] public string DueText => TaskItem.FormatDue(DueDate, HasTime, Status == AssignmentStatus.Done);
        [XmlIgnore] public string DueStatus => TaskItem.GetDueStatus(DueDate, HasTime, Status == AssignmentStatus.Done);
        [XmlIgnore] public bool IsDone => Status == AssignmentStatus.Done;
        [XmlIgnore] public bool IsDeclined => Status == AssignmentStatus.Declined;
        [XmlIgnore] public bool IsOpen => Status == AssignmentStatus.Sent;
        [XmlIgnore] public bool IsSeen => Status == AssignmentStatus.Sent && Seen;
        [XmlIgnore] public bool IsStarted => Status == AssignmentStatus.Sent && Started;
        [XmlIgnore] public bool IsOverdue => DueStatus == "Overdue";
        [XmlIgnore] public bool IsDueToday => DueStatus == "Today";

        [XmlIgnore]
        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case AssignmentStatus.Done:
                        return "Done" + (CompletedAt.HasValue ? " · " + TeamMember.Ago(CompletedAt.Value) : "");
                    case AssignmentStatus.Declined: return "Declined";
                    default: return Started ? "Working on it" : Seen ? "Seen" : "Delivered";
                }
            }
        }

        [XmlIgnore] public string StatusKey => Status == AssignmentStatus.Sent ? (Seen ? "Seen" : "Sent") : Status.ToString();
    }

    /// <summary>A team folder found on this PC.</summary>
    public class FoundTeam
    {
        public string Name { get; set; }
        public string TeamId { get; set; }
        public string Folder { get; set; }
        public string Where { get; set; }
    }

    /// <summary>A choice in the "Assign to" picker.</summary>
    public class AssignTarget
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool IsMe { get; set; }
        public bool IsSelected { get; set; }
        public string Label => IsMe ? "Me" : Name;
        public string Initials => new TeamMember { Name = Name }.Initials;
    }

    public static class TeamExtensions
    {
        public static bool IsManager(this TeamInfo team, string userId)
            => team != null && team.ManagerIds != null && team.ManagerIds.Contains(userId);

        public static List<TeamMember> Ordered(this IEnumerable<TeamMember> members)
            => members.OrderByDescending(m => m.IsMe).ThenByDescending(m => m.IsManager)
                      .ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
