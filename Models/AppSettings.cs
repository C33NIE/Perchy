using System;
using System.Collections.Generic;

namespace DesktopDisplayBoard.Models
{
    public class AppSettings
    {
        public string UserId { get; set; } = Guid.NewGuid().ToString("N");
        public string UserName { get; set; } = "";

        public string Theme { get; set; } = "Midnight";
        public bool Topmost { get; set; } = true;
        public double WindowOpacity { get; set; } = 1.0;
        public bool StartWithWindows { get; set; }
        public bool ShowCompleted { get; set; } = true;
        public bool HasSeenTrayTip { get; set; }
        /// <summary>Whether the Done list is unfolded in a narrow window.</summary>
        public bool DoneOpen { get; set; }
        /// <summary>Fade and let clicks through while you work in a window under Perchy (Windows).</summary>
        public bool FadeWhenBusy { get; set; } = true;

        public double Left { get; set; } = double.NaN;
        public double Top { get; set; } = double.NaN;
        public double Width { get; set; } = 400;
        public double Height { get; set; } = 620;
        /// <summary>2 = the kanban board (2.2), 3 = the Now / Next / Done perch (2.3). Older settings get resized once.</summary>
        public int BoardVersion { get; set; }

        /// <summary>Shared folder that holds the team (OneDrive, SharePoint, Google Drive, network drive…).</summary>
        public string TeamFolder { get; set; }

        /// <summary>An invite code entered before the team folder had synced here; Perchy keeps looking and joins when it arrives.</summary>
        public string PendingTeamCode { get; set; }
        /// <summary>The drive link from the pasted invite, kept while waiting so it can be opened again.</summary>
        public string PendingShareLink { get; set; }

        /// <summary>Assignments already copied onto this board, so clearing them doesn't bring them back.</summary>
        public List<string> KnownAssignmentIds { get; set; } = new List<string>();

        /// <summary>Sent assignments the manager has cleared from their Sent list.</summary>
        public List<string> HiddenSentIds { get; set; } = new List<string>();
    }
}
