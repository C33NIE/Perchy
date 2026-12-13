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
    public class DriveChoice
    {
        public string Path { get; set; }
        public string Label { get; set; }
        public override string ToString() => Label;
    }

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

        /// <summary>The drives a new team can be kept in; a picker shows when there's more than one.</summary>
        public List<DriveChoice> CreateChoices { get; private set; } = new List<DriveChoice>();
        public bool HasDriveChoice => CreateChoices.Count > 1;

        public DriveChoice SelectedDrive
        {
            get => CreateChoices.FirstOrDefault(c => c.Path == CreateLocation?.path);
            set
            {
                if (value == null || value.Path == CreateLocation?.path) return;
                CreateLocation = (value.Path, value.Label);
                Refresh();
            }
        }

        public void SetCreateLocations(IEnumerable<(string path, string label)> places)
        {
            CreateChoices = places.Select(p => new DriveChoice { Path = p.path, Label = p.label }).ToList();
            CreateLocation = CreateChoices.Count > 0 ? (CreateChoices[0].Path, CreateChoices[0].Label) : ((string, string)?)null;
            Refresh();
        }

        public ObservableCollection<TaskItem> CurrentTasks { get; } = new ObservableCollection<TaskItem>();
        public ObservableCollection<TaskItem> CompletedTasks { get; } = new ObservableCollection<TaskItem>();
        public ObservableCollection<Assignment> SentItems { get; } = new ObservableCollection<Assignment>();

        // The three board columns. CurrentTasks/CompletedTasks stay the saved lists;
        // these are views of them kept in the same order by SyncColumns().
        public ObservableCollection<TaskItem> TodoTasks { get; } = new ObservableCollection<TaskItem>();
        public ObservableCollection<TaskItem> DoingTasks { get; } = new ObservableCollection<TaskItem>();
        public ObservableCollection<Assignment> SentWaiting { get; } = new ObservableCollection<Assignment>();
        public ObservableCollection<Assignment> SentDoing { get; } = new ObservableCollection<Assignment>();
        public ObservableCollection<Assignment> SentDone { get; } = new ObservableCollection<Assignment>();

        /// <summary>Wide windows put Next beside Now; narrow ones stack Now, Next and Done.</summary>
        public bool IsWide = true;
        public ObservableCollection<TeamMember> Members { get; } = new ObservableCollection<TeamMember>();
        public ObservableCollection<FoundTeam> FoundTeams { get; } = new ObservableCollection<FoundTeam>();
        public List<ThemeChoice> ThemeChoices { get; private set; } = new List<ThemeChoice>();

        public BoardState()
        {
            CurrentTasks.CollectionChanged += (s, e) => { Watch(e); SyncColumns(); };
            CompletedTasks.CollectionChanged += (s, e) => Refresh();
            SentItems.CollectionChanged += (s, e) => SyncColumns();
            FoundTeams.CollectionChanged += (s, e) => Refresh();
        }

        private void Watch(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null) foreach (TaskItem t in e.OldItems) t.PropertyChanged -= TaskChanged;
            if (e.NewItems != null) foreach (TaskItem t in e.NewItems) { t.PropertyChanged -= TaskChanged; t.PropertyChanged += TaskChanged; }
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                foreach (var t in CurrentTasks) { t.PropertyChanged -= TaskChanged; t.PropertyChanged += TaskChanged; }
        }

        private void TaskChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TaskItem.IsDoing)) SyncColumns();
        }

        /// <summary>Makes the column lists match the saved lists, moving as few cards as possible.</summary>
        public void SyncColumns()
        {
            Match(TodoTasks, CurrentTasks.Where(t => !t.IsDoing).ToList());
            Match(DoingTasks, CurrentTasks.Where(t => t.IsDoing).ToList());
            Match(SentWaiting, SentItems.Where(a => a.IsOpen && !a.Started).ToList());
            Match(SentDoing, SentItems.Where(a => a.IsStarted).ToList());
            Match(SentDone, SentItems.Where(a => !a.IsOpen).ToList());
            Refresh();
        }

        private static void Match<T>(ObservableCollection<T> view, IList<T> target)
        {
            for (int i = 0; i < target.Count; i++)
            {
                var item = target[i];
                if (i < view.Count && Equals(view[i], item)) continue;
                int at = view.IndexOf(item);
                if (at >= 0) view.Move(at, i); else view.Insert(i, item);
            }
            while (view.Count > target.Count) view.RemoveAt(view.Count - 1);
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
        public string DayName => DateTime.Now.ToString("dddd", CultureInfo.CurrentCulture);
        public string DateLine => DateTime.Now.ToString("d MMMM", CultureInfo.CurrentCulture) + (IsWide ? " · " + Greeting : "");

        // ── today's progress (the ring in the header) ──
        public int DoneToday => CompletedTasks.Count(t => t.CompletedAt.HasValue && t.CompletedAt.Value.Date == DateTime.Today);
        public int TodayTotal => DoneToday + CurrentTasks.Count;
        public double ProgressSweep => TodayTotal == 0 ? 0 : Math.Max(0.001, 359.99 * DoneToday / TodayTotal);
        public bool HasProgress => IsMineTab && TodayTotal > 0;
        public string ProgressShort => $"{DoneToday}/{TodayTotal}";
        public string ProgressTip => CurrentTasks.Count == 0 && DoneToday > 0
            ? "Everything's done for today"
            : $"{DoneToday} of {TodayTotal} done today";
        public string VersionText => "Perchy " + (Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];

        public bool HasAnyTasks => CurrentTasks.Count + CompletedTasks.Count > 0;
        public bool HasCurrentTasks => CurrentTasks.Count > 0;
        public bool HasCompletedTasks => CompletedTasks.Count > 0;
        public double ProgressValue => HasAnyTasks ? 100.0 * CompletedTasks.Count / (CurrentTasks.Count + CompletedTasks.Count) : 0;
        public string ProgressText => CurrentTasks.Count == 0 && HasAnyTasks
            ? "All done!" : $"{CompletedTasks.Count} of {CurrentTasks.Count + CompletedTasks.Count} done";
        public string CompletedHeader => "Completed  " + CompletedTasks.Count;

        public int TodoCount => IsMineTab ? TodoTasks.Count : SentWaiting.Count;
        public int DoingCount => IsMineTab ? DoingTasks.Count : SentDoing.Count;
        public int DoneCount => IsMineTab ? CompletedTasks.Count : SentDone.Count;
        public string TodoTitle => IsMineTab ? "Next" : "Waiting";
        public string DoingTitle => IsMineTab ? "Now" : "Working on it";
        public string DoneTitle => "Done";
        public string TodoLabel => TodoTitle.ToUpperInvariant();
        public string DoingLabel => DoingTitle.ToUpperInvariant();
        public string DoneLabel => DoneTitle.ToUpperInvariant();
        public bool ManyDoing => DoingCount > 1;
        /// <summary>The Done list folds away to one line unless it's open (wide windows always show it).</summary>
        public bool DoneOpen => IsWide || (Settings?.DoneOpen ?? false);
        public bool ShowDoneItems => DoneOpen && DoneCount > 0;
        public bool CanToggleDone => !IsWide && DoneCount > 0;
        public string DoneToggleText => DoneOpen ? "Hide" : "Show";
        public bool TodoEmpty => TodoCount == 0;
        public bool DoingEmpty => DoingCount == 0;
        public bool DoneEmpty => DoneCount == 0;
        public string TodoEmptyText => IsMineTab
            ? (HasAnyTasks ? "All clear. Nice work!" : "Type a task above and press Enter.")
            : "Tasks you send appear here.";
        public string DoingEmptyText => IsMineTab
            ? (TodoTasks.Count > 0 ? "What are you working on? Drag a task up here." : "Nothing on the go.")
            : "Nobody has started one yet.";
        public string DoneEmptyText => IsMineTab ? "Tick a task to finish it." : "Finished tasks show up here.";
        public bool CanClearDone => IsMineTab && CompletedTasks.Count > 0;
        public bool CanClearDoneNow => CanClearDone && DoneOpen;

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
        public string MineTabText => "My board";
        public string SentTabText
        {
            get
            {
                int open = SentItems.Count(a => a.Status == AssignmentStatus.Sent);
                return "Sent to team" + (open > 0 ? "  " + open : "");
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
        public bool CanFade => DeskAware.Supported;
        public string PinTooltip => Pinned ? "Pinned on top of other apps — click to unpin" : "Click to keep on top of other apps";

        public string StartupText => PlatformServices.StartupText;
        public string ShortcutTip => PlatformServices.ShortcutText;
        /// <summary>Worded for the drives found on this computer (set when the join screens open).</summary>
        public string JoinHelpText { get; set; } = "";
        public string WaitingHelpText { get; set; } = "";
        public bool IsWaitingForTeam => Team == null && !string.IsNullOrEmpty(Settings?.PendingTeamCode);
        /// <summary>True when this build has a Dropbox app key.</summary>
        public bool DropboxReady => DropboxClient.IsConfigured;
        public bool CanAddWithDropbox => DropboxReady && IsManager && TeamDrive == "Dropbox";
        public bool HasPendingLink => IsWaitingForTeam && !string.IsNullOrEmpty(Settings?.PendingShareLink);
        public string WaitingText => "Waiting for the team folder for code " + TeamService.FormatCode(Settings?.PendingTeamCode) +
                                     " to arrive on this " + PlatformServices.MachineText + ". Perchy will join by itself as soon as it does.";
        public string ShareLink => TeamInfo?.ShareLink ?? "";
        /// <summary>The drive the team folder lives in (set when the team opens).</summary>
        public string TeamDrive { get; set; } = "";
        public string ShareStepText => CanAddWithDropbox ? "Add each person by their Dropbox email below." : "Share the team folder with them" + (string.IsNullOrEmpty(TeamDrive) ? "" : " in " + TeamDrive.Replace(" (work)", "")) +
                                       ": click Show folder, right-click it → Share, and add their emails.";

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
