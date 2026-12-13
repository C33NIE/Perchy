using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DesktopDisplayBoard.Models;

namespace DesktopDisplayBoard.Services
{
    /// <summary>
    /// A team lives in a shared folder that every member can read and write
    /// (OneDrive/SharePoint/Google Drive shared folder or a network drive):
    ///
    ///   team.xml                 team name + manager ids
    ///   members/&lt;userId&gt;.xml     name + last seen (each person writes only their own)
    ///   assignments/&lt;id&gt;.xml     tasks managers hand out; recipients update the status
    /// </summary>
    public class TeamService
    {
        public string Folder { get; }

        private string TeamFile => Path.Combine(Folder, "team.xml");
        private string MembersDir => Path.Combine(Folder, "members");
        private string AssignmentsDir => Path.Combine(Folder, "assignments");

        private TeamService(string folder) { Folder = folder; }

        public static bool IsTeamFolder(string folder)
            => !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "team.xml"));

        public static TeamService Open(string folder)
            => IsTeamFolder(folder) ? new TeamService(folder) : null;

        public static TeamService Create(string folder, string teamName, string creatorId)
        {
            var svc = new TeamService(folder);
            Directory.CreateDirectory(svc.MembersDir);
            Directory.CreateDirectory(svc.AssignmentsDir);
            svc.SaveTeam(new TeamInfo { TeamId = NewTeamId(), Name = teamName, ManagerIds = new List<string> { creatorId } });
            return svc;
        }

        // ── Invite codes ──────────────────────────────────────────────

        private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I/L

        public static string NewTeamId()
        {
            var rng = new Random(Guid.NewGuid().GetHashCode());
            var chars = new char[8];
            for (int i = 0; i < chars.Length; i++) chars[i] = CodeAlphabet[rng.Next(CodeAlphabet.Length)];
            return new string(chars);
        }

        public static string FormatCode(string teamId)
            => string.IsNullOrEmpty(teamId) || teamId.Length != 8 ? teamId ?? "" : teamId.Substring(0, 4) + "-" + teamId.Substring(4);

        public static string NormalizeCode(string code)
            => new string((code ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

        /// <summary>Gives older teams an invite code the first time a manager opens them.</summary>
        public TeamInfo EnsureTeamId()
        {
            var info = LoadTeam();
            if (info != null && string.IsNullOrEmpty(info.TeamId))
            {
                info.TeamId = NewTeamId();
                SaveTeam(info);
            }
            return info;
        }

        // ── Finding teams on this PC ──────────────────────────────────

        /// <summary>Places a shared team folder usually syncs to: OneDrive, Google Drive, Dropbox, Box…</summary>
        public static List<(string path, string label)> CloudRoots()
        {
            var roots = new List<(string, string)>();
            void Add(string path, string label)
            {
                if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
                if (roots.Any(r => string.Equals(r.Item1.TrimEnd(Path.DirectorySeparatorChar), path.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))) return;
                roots.Add((path, label));
            }

            Add(Environment.GetEnvironmentVariable("OneDriveCommercial"), "OneDrive (work)");
            Add(Environment.GetEnvironmentVariable("OneDriveConsumer"), "OneDrive");
            Add(Environment.GetEnvironmentVariable("OneDrive"), "OneDrive");

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try
            {
                foreach (var dir in Directory.GetDirectories(profile))
                {
                    string name = Path.GetFileName(dir);
                    if (name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)) Add(dir, name);
                    else if (name.StartsWith("Dropbox", StringComparison.OrdinalIgnoreCase)) Add(dir, "Dropbox");
                    else if (name.Equals("Box", StringComparison.OrdinalIgnoreCase)) Add(dir, "Box");
                    else if (name.StartsWith("Google Drive", StringComparison.OrdinalIgnoreCase)) Add(dir, "Google Drive");
                }
            }
            catch { }

            // Google Drive in mirror mode keeps a normal folder in the profile
            Add(Path.Combine(profile, "My Drive"), "Google Drive");

            // macOS: OneDrive, Google Drive, Dropbox and Box sync into ~/Library/CloudStorage
            try
            {
                string cloud = Path.Combine(profile, "Library", "CloudStorage");
                if (Directory.Exists(cloud))
                {
                    foreach (var dir in Directory.GetDirectories(cloud))
                    {
                        string name = Path.GetFileName(dir);
                        if (name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)) Add(dir, name.Replace("-", " "));
                        else if (name.StartsWith("GoogleDrive", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var (path, label) in GoogleDriveFolders(dir)) Add(path, label);
                        }
                        else if (name.StartsWith("Dropbox", StringComparison.OrdinalIgnoreCase)) Add(dir, "Dropbox");
                        else if (name.StartsWith("Box", StringComparison.OrdinalIgnoreCase)) Add(dir, "Box");
                    }
                }
            }
            catch { }

            // Google Drive for desktop mounts as its own drive letter
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady) continue;
                    foreach (var (path, label) in GoogleDriveFolders(drive.RootDirectory.FullName)) Add(path, label);
                }
            }
            catch { }

            return roots;
        }

        /// <summary>Mapped network drives (Windows) and mounted network shares (Mac).</summary>
        private static List<string> NetworkRoots()
        {
            var roots = new List<string>();
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try { if (drive.DriveType == DriveType.Network && drive.IsReady) roots.Add(drive.RootDirectory.FullName); }
                    catch { }
                }
            }
            catch { }
            return roots;
        }

        private const string GoogleShortcutTargets = ".shortcut-targets-by-id";

        /// <summary>
        /// Where Drive for desktop puts things. A shortcut to someone else's folder is only a link file in
        /// My Drive; the folder itself appears under the hidden .shortcut-targets-by-id.
        /// </summary>
        public static (string path, string label)[] GoogleDriveFolders(string mount) => new[]
        {
            (Path.Combine(mount, "My Drive"), "Google Drive"),
            (Path.Combine(mount, "Shared drives"), "Google shared drives"),
            (Path.Combine(mount, GoogleShortcutTargets), "Google Drive")
        };

        /// <summary>Which drive (OneDrive, Google Drive, Dropbox…) a folder lives in, or null.</summary>
        public static string DriveOf(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            string f = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var (path, label) in CloudRoots())
                if (f.StartsWith(path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return label;
            return null;
        }

        /// <summary>The one thing a teammate does so a shared folder lands on their computer, for this drive.</summary>
        public static string AddFolderStep(string drive)
        {
            drive ??= "";
            if (drive.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase))
                return "open the shared folder in OneDrive and click \u201cAdd shortcut to My files\u201d";
            if (drive.StartsWith("Google", StringComparison.OrdinalIgnoreCase))
                return "open the shared folder in Google Drive, right-click it and choose Organize \u2192 Add shortcut \u2192 My Drive";
            if (drive.StartsWith("Dropbox", StringComparison.OrdinalIgnoreCase))
                return "accept the shared folder in Dropbox so it's added to your Dropbox";
            if (drive.StartsWith("Box", StringComparison.OrdinalIgnoreCase))
                return "accept the shared folder in Box";
            return "make sure the shared folder syncs to your computer";
        }

        /// <summary>Just the step left to do while Perchy waits for the folder, worded for the drives on this computer.</summary>
        public static string WaitingHelp(string machine, IEnumerable<string> driveLabels = null)
        {
            var drives = (driveLabels ?? CloudRoots().Select(r => r.label)).Where(l => !l.StartsWith("Google shared"))
                .Select(l => l.StartsWith("OneDrive") ? "OneDrive" : l).Distinct().ToList();
            if (drives.Count == 0)
                return $"Install your team's drive app (OneDrive, Google Drive or Dropbox) on this {machine} and sign in, or connect to your team's network drive.";
            if (drives.Count == 1)
                return "If you haven't yet: " + AddFolderStep(drives[0]) + ".";
            return "If you haven't yet, add the shared folder to your drive. " +
                   string.Join(" ", drives.Select(d => d + ": " + AddFolderStep(d) + "."));
        }

        /// <summary>What a teammate needs to do before joining, worded for the drives on this computer.</summary>
        public static string JoinHelp(string machine, IEnumerable<string> driveLabels = null)
        {
            var drives = (driveLabels ?? CloudRoots().Select(r => r.label)).Where(l => !l.StartsWith("Google shared"))
                .Select(l => l.StartsWith("OneDrive") ? "OneDrive" : l).Distinct().ToList();
            if (drives.Count == 0)
                return $"First install your team's drive app (OneDrive, Google Drive or Dropbox) on this {machine} and sign in. Perchy finds the team folder through it. A network drive works too.";
            if (drives.Count == 1)
                return $"Before you join: {AddFolderStep(drives[0])}. You can enter the code straight away; Perchy joins by itself once the folder arrives.";
            return "Before you join, add the folder your manager shared to your drive. " +
                   string.Join(" ", drives.Select(d => d + ": " + AddFolderStep(d) + ".")) +
                   " Perchy joins by itself once the folder arrives.";
        }

        /// <summary>One place per drive where a new team can be kept, in default order.</summary>
        public static List<(string path, string label)> CreateLocations(IEnumerable<(string path, string label)> roots = null)
            => (roots ?? CloudRoots()).Where(r => !r.label.StartsWith("Google shared"))
                .GroupBy(r => r.label).Select(g => g.First()).ToList();

        /// <summary>Where a new team folder goes by default (work OneDrive first), or null if there's no cloud folder.</summary>
        public static (string path, string label)? DefaultCreateLocation()
        {
            var roots = CloudRoots().Where(r => !r.label.StartsWith("Google shared")).ToList();
            if (roots.Count == 0) return null;
            return roots[0];
        }

        /// <summary>Looks a few folders deep in the cloud roots (plus any extra folders) for team.xml files.</summary>
        public static List<FoundTeam> FindTeams(IEnumerable<string> extraFolders = null, IEnumerable<string> networkRoots = null)
        {
            var found = new List<FoundTeam>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int budget = 4000; // directories to look at, so a huge drive can't stall us

            void Check(string dir, string label)
            {
                if (!seen.Add(dir) || !IsTeamFolder(dir)) return;
                var info = XmlStore.Load<TeamInfo>(Path.Combine(dir, "team.xml"));
                if (info != null) found.Add(new FoundTeam { Name = info.Name, TeamId = info.TeamId, Folder = dir, Where = label });
            }

            void Walk(string dir, string label, int depth)
            {
                if (budget-- <= 0) return;
                Check(dir, label);
                if (depth == 0) return;
                IEnumerable<string> children;
                try { children = Directory.EnumerateDirectories(dir); } catch { return; }
                foreach (var child in children)
                {
                    string name = Path.GetFileName(child);
                    if (name.StartsWith(".") || name.StartsWith("$")) continue;
                    if (name == "members" || name == "assignments") continue;
                    Walk(child, label, depth - 1);
                    if (budget <= 0) return;
                }
            }

            // folders shared with you through Google Drive go first: there are few, and they're the likely match
            foreach (var (path, label) in CloudRoots().OrderByDescending(r => r.path.EndsWith(GoogleShortcutTargets))) Walk(path, label, 3);

            // network drives get their own allowance, so a big cloud drive can't use it all up
            budget = 2000;
            foreach (var root in networkRoots ?? NetworkRoots()) Walk(root, "Network drive", 3);
            budget = 2000;

            // extra places to look, separated by ';'
            string extra = Environment.GetEnvironmentVariable("DDB_TEAM_SEARCH");
            if (!string.IsNullOrWhiteSpace(extra))
                extraFolders = (extraFolders ?? Enumerable.Empty<string>()).Concat(extra.Split(';'));
            if (extraFolders != null)
                foreach (var f in extraFolders.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f))) Walk(f, Path.GetFileName(f), 2);

            return found;
        }

        public TeamInfo LoadTeam() => XmlStore.Load<TeamInfo>(TeamFile);

        public void SaveTeam(TeamInfo team) => XmlStore.Save(TeamFile, team);

        public void Heartbeat(string userId, string name)
            => XmlStore.Save(Path.Combine(MembersDir, userId + ".xml"),
                             new TeamMember { Id = userId, Name = name, LastSeen = DateTime.Now });

        public void RemoveMember(string userId)
        {
            try { File.Delete(Path.Combine(MembersDir, userId + ".xml")); } catch { }
        }

        public List<TeamMember> LoadMembers()
        {
            if (!Directory.Exists(MembersDir)) return new List<TeamMember>();
            return Directory.GetFiles(MembersDir, "*.xml")
                .Select(XmlStore.Load<TeamMember>)
                .Where(m => m != null && !string.IsNullOrEmpty(m.Id))
                .ToList();
        }

        public List<Assignment> LoadAssignments()
        {
            if (!Directory.Exists(AssignmentsDir)) return new List<Assignment>();
            return Directory.GetFiles(AssignmentsDir, "*.xml")
                .Select(XmlStore.Load<Assignment>)
                .Where(a => a != null && !string.IsNullOrEmpty(a.Id))
                .ToList();
        }

        public Assignment LoadAssignment(string id)
            => XmlStore.Load<Assignment>(Path.Combine(AssignmentsDir, id + ".xml"));

        public void SaveAssignment(Assignment a)
            => XmlStore.Save(Path.Combine(AssignmentsDir, a.Id + ".xml"), a);

        /// <summary>Read-modify-write a single assignment so we don't clobber the other side's changes.</summary>
        public Assignment UpdateAssignment(string id, Action<Assignment> change)
        {
            var a = LoadAssignment(id);
            if (a == null) return null;
            change(a);
            SaveAssignment(a);
            return a;
        }

        /// <summary>Deletes finished assignment files older than 60 days to keep the folder small.</summary>
        public void Prune()
        {
            foreach (var a in LoadAssignments())
            {
                bool finished = a.Cancelled || a.Status != AssignmentStatus.Sent;
                var when = a.CompletedAt ?? a.UpdatedAt;
                if (finished && DateTime.Now - when > TimeSpan.FromDays(60))
                {
                    try { File.Delete(Path.Combine(AssignmentsDir, a.Id + ".xml")); } catch { }
                }
            }
        }
    }
}
