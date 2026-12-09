using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using DesktopDisplayBoard.Models;
using DesktopDisplayBoard.Services;

namespace Perchy
{
    /// <summary>Everything the board shows. The window changes the fields, then calls Refresh().</summary>
    public class BoardState : INotifyPropertyChanged
    {
        public AppSettings Settings;
        public TeamService Team;
        public TeamInfo TeamInfo;
        public bool Pinned;
        public bool SentTabSelected;
        public string QuickForId;      // null = me
        public string QuickForName;
        public (string path, string label)? CreateLocation;

        public ObservableCollection<TaskItem> CurrentTasks { get; } = new ObservableCollection<TaskItem>();
        public ObservableCollection<TaskItem> CompletedTasks { get; } = new ObservableCollection<TaskItem>();
        public ObservableCollection<Assignment> SentItems { get; } = new ObservableCollection<Assignment>();
        public ObservableCollection<TeamMember> Members { get; } = new ObservableCollection<TeamMember>();
        public ObservableCollection<FoundTeam> FoundTeams { get; } = new ObservableCollection<FoundTeam>();
        public List<ThemeChoice> ThemeChoices { get; private set; } = new List<ThemeChoice>();

        public BoardState()
        {
            CurrentTasks.CollectionChanged += (s, e) => Refresh();
            CompletedTasks.CollectionChanged += (s, e) => Refresh();
            SentItems.CollectionChanged += (s, e) => Refresh();
            FoundTeams.CollectionChanged += (s, e) => Refresh();
        }

        public static string FirstName(string name)
            => string.IsNullOrWhiteSpace(name) ? "They" : name.Trim().Split(' ')[0];

        public string Greeting
        {
            get
            {
                int h = DateTime.Now.Hour;
                string part = h < 5 ? "Working late" : h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening";
                return string.IsNullOrWhiteSpace(Settings?.UserName) ? part : part + ", " + FirstName(Settings.UserName);
            }
        }

        public string DateTitle => DateTime.Now.ToString("ddd d MMM", CultureInfo.CurrentCulture);
        public string VersionText => "Perchy " + (Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];

        public bool HasAnyTasks => CurrentTasks.Count + CompletedTasks.Count > 0;
        public bool HasCurrentTasks => CurrentTasks.Count > 0;
        public bool HasCompletedTasks => CompletedTasks.Count > 0;
        public double ProgressValue => HasAnyTasks ? 100.0 * CompletedTasks.Count / (CurrentTasks.Count + CompletedTasks.Count) : 0;
        public string ProgressText => CurrentTasks.Count == 0 && HasAnyTasks
            ? "All done!" : $"{CompletedTasks.Count} of {CurrentTasks.Count + CompletedTasks.Count} done";
        public string CompletedHeader => "Completed  " + CompletedTasks.Count;

        public string EmptyTitle => HasCompletedTasks ? "All clear — nice work!" : "Nothing on your list";
        public string EmptySubtitle => HasCompletedTasks
            ? "Everything's ticked off. Add something new above whenever you're ready."
            : "Type a task above and press Enter. It'll stay right here on your desktop.";

        public bool ShowCompleted => Settings?.ShowCompleted ?? true;
        public bool ShowCompletedList => ShowCompleted && HasCompletedTasks;

        public bool IsInTeam => Team != null;
        public bool IsManager => Team != null && TeamInfo.IsManager(Settings.UserId);
        public string TeamName => TeamInfo?.Name ?? "";
        public string TeamFolder => Team?.Folder ?? "";
        public string TeamRoleText => IsManager ? "You're a manager — you can assign tasks to anyone." : "You're a member — your manager can send you tasks.";
        public string TeamSummary
        {
            get
            {
                int online = Members.Count(m => m.IsOnline);
                return $"{Members.Count} {(Members.Count == 1 ? "person" : "people")} · {online} online";
            }
        }
        public bool AnyoneElseOnline => Members.Any(m => !m.IsMe && m.IsOnline);

        public bool IsSentTab => SentTabSelected && IsManager;
        public bool IsMineTab => !IsSentTab;
        public string MineTabText => "My tasks" + (CurrentTasks.Count > 0 ? "  " + CurrentTasks.Count : "");
        public string SentTabText
        {
            get
            {
                int open = SentItems.Count(a => a.Status == AssignmentStatus.Sent);
                return "Assigned by me" + (open > 0 ? "  " + open : "");
            }
        }
        public bool HasSentItems => SentItems.Count > 0;

        public string QuickAddHint => QuickForId != null ? "Task for " + FirstName(QuickForName) + "…" : "Add a task…";
        public string QuickForText => QuickForId == null ? "For: Me" : "For: " + FirstName(QuickForName);
        public bool IsQuickForSomeone => QuickForId != null;

        /// <summary>Managers with at least one other person in the team get the "For:" picker.</summary>
        public bool CanAssign => IsManager && Members.Any(m => !m.IsMe);
        public string InviteCode => TeamService.FormatCode(TeamInfo?.TeamId);
        public bool HasInviteCode => !string.IsNullOrEmpty(InviteCode);
        public bool HasFoundTeams => FoundTeams.Count > 0;
        public string CreateWhereText => CreateLocation.HasValue
            ? "It's saved in your " + CreateLocation.Value.label + " so you can share it with your team."
            : "You'll choose a shared folder for it — e.g. in OneDrive, Google Drive, Dropbox or a network drive.";

        public bool IsPinned => Pinned;
        public string PinTooltip => Pinned ? "Pinned on top of other apps — click to unpin" : "Click to keep on top of other apps";

        public string StartupText => PlatformServices.StartupText;
        public string ShortcutTip => PlatformServices.ShortcutText;
        public string JoinHelpText => PlatformServices.IsMac
            ? "The team folder your manager shared needs to be on this Mac — open their share link in OneDrive, Google Drive or Dropbox and add it to your files."
            : "The team folder your manager shared needs to be on this PC (for OneDrive: open their share link and choose “Add shortcut to My files”).";
        public string ShareStepText => PlatformServices.IsMac
            ? "Share the team folder with them (in Finder: right-click it → Share)."
            : "Share the team folder with them (right-click it → Share).";

        public void BuildThemeChoices()
        {
            ThemeChoices = ThemeManager.Themes
                .Select(t => new ThemeChoice { Theme = t, IsSelected = t.Name == ThemeManager.Current?.Name })
                .ToList();
        }

        // ── change notification ───────────────────────────────────────

        public event PropertyChangedEventHandler PropertyChanged;

        private static readonly string[] Names = typeof(BoardState)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToArray();

        /// <summary>Re-reads every property (cheap: a few dozen values).</summary>
        public void Refresh()
        {
            var h = PropertyChanged;
            if (h == null) return;
            foreach (var n in Names) h(this, new PropertyChangedEventArgs(n));
        }
    }
}
