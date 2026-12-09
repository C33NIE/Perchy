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

        public double Left { get; set; } = double.NaN;
        public double Top { get; set; } = double.NaN;
        public double Width { get; set; } = 760;
        public double Height { get; set; } = 540;
        /// <summary>2 = the kanban board (2.2+). Older settings get the wider window once.</summary>
        public int BoardVersion { get; set; }

        /// <summary>Shared folder that holds the team (OneDrive, SharePoint, Google Drive, network drive…).</summary>
        public string TeamFolder { get; set; }

        /// <summary>Assignments already copied onto this board, so clearing them doesn't bring them back.</summary>
        public List<string> KnownAssignmentIds { get; set; } = new List<string>();

        /// <summary>Sent assignments the manager has cleared from their Sent list.</summary>
        public List<string> HiddenSentIds { get; set; } = new List<string>();
    }
}
