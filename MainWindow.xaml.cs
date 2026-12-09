using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopDisplayBoard.Models;
using DesktopDisplayBoard.Services;
using Forms = System.Windows.Forms;

namespace DesktopDisplayBoard
{
    public class ThemeChoice
    {
        public Theme Theme { get; set; }
        public bool IsSelected { get; set; }
    }

    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        // ── storage ────────────────────────────────────────────────────
        private readonly string _dataFolder;
        private readonly string _tasksPath;
        private readonly string _settingsPath;
        private AppSettings _settings;

        // ── timers & system hooks ─────────────────────────────────────
        private readonly DispatcherTimer _clockTimer;
        private readonly DispatcherTimer _syncTimer;
        private readonly DispatcherTimer _heartbeatTimer;
        private readonly DispatcherTimer _watchDebounce;
        private readonly DispatcherTimer _toastTimer;
        private FileSystemWatcher _watcher;
        private Forms.NotifyIcon _tray;
        private Forms.ToolStripMenuItem _trayTopmostItem;
        private GlobalHotKey _hotKey;
        private bool _quitting;

        // ── team ───────────────────────────────────────────────────────
        private TeamService _team;
        private TeamInfo _teamInfo;
        private bool _syncing;
        private bool _teamUnreachableShown;
        private readonly Dictionary<string, AssignmentStatus> _lastSentStatus = new Dictionary<string, AssignmentStatus>();
        private bool _sentStatusPrimed;
        private readonly HashSet<string> _dueNotified = new HashSet<string>();

        // ── editor state ───────────────────────────────────────────────
        private TaskItem _editingTask;
        private Assignment _editingAssignment;
        private DateTime? _editorDue;
        private List<AssignTarget> _assignTargets = new List<AssignTarget>();

        // ── undo ───────────────────────────────────────────────────────
        private TaskItem _undoTask;
        private bool _undoWasCompleted;
        private int _undoIndex;

        private Action _confirmAction;

        public ObservableCollection<TaskItem> CurrentTasks { get; } = new ObservableCollection<TaskItem>();
        public ObservableCollection<TaskItem> CompletedTasks { get; } = new ObservableCollection<TaskItem>();
        public ObservableCollection<Assignment> SentItems { get; } = new ObservableCollection<Assignment>();
        public ObservableCollection<TeamMember> Members { get; } = new ObservableCollection<TeamMember>();
        public List<ThemeChoice> ThemeChoices { get; private set; }
        public ObservableCollection<FoundTeam> FoundTeams { get; } = new ObservableCollection<FoundTeam>();

        // quick-add options
        private string _quickForId;      // null = me
        private string _quickForName;
        private TaskItem _cardDownTask;
        private (string path, string label)? _createLocation;

        // ═══ Bindable state ═════════════════════════════════════════════

        public string Greeting
        {
            get
            {
                int h = DateTime.Now.Hour;
                string part = h < 5 ? "Working late" : h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening";
                return string.IsNullOrWhiteSpace(_settings?.UserName) ? part : part + ", " + FirstName(_settings.UserName);
            }
        }

        public string VersionText => "TaskDock " + System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().Select(a => a.InformationalVersion).FirstOrDefault();

        public string DateTitle => DateTime.Now.ToString("ddd d MMM", CultureInfo.CurrentCulture);

        public bool HasAnyTasks => CurrentTasks.Count + CompletedTasks.Count > 0;
        public bool HasCurrentTasks => CurrentTasks.Count > 0;
        public bool HasCompletedTasks => CompletedTasks.Count > 0;
        public double ProgressValue => HasAnyTasks ? (double)CompletedTasks.Count / (CurrentTasks.Count + CompletedTasks.Count) : 0;
        public string ProgressText => CurrentTasks.Count == 0 && HasAnyTasks
            ? "All done!"
            : $"{CompletedTasks.Count} of {CurrentTasks.Count + CompletedTasks.Count} done";

        public string EmptyTitle => HasCompletedTasks ? "All clear — nice work!" : "Nothing on your list";
        public string EmptySubtitle => HasCompletedTasks
            ? "Everything's ticked off. Add something new above whenever you're ready."
            : "Type a task above and press Enter. It'll stay right here on your desktop.";

        public bool ShowCompleted => _settings?.ShowCompleted ?? true;
        public string CompletedChevron => ShowCompleted ? "\uE70D" : "\uE76C";

        public bool IsInTeam => _team != null;
        public bool IsManager => _team != null && _teamInfo.IsManager(_settings.UserId);
        public string TeamName => _teamInfo?.Name ?? "";
        public string TeamFolder => _team?.Folder ?? "";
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

        private bool _isSentTab;
        public bool IsSentTab => _isSentTab && IsManager;
        public string MineCountText => CurrentTasks.Count > 0 ? "  " + CurrentTasks.Count : "";
        public string SentCountText
        {
            get
            {
                int open = SentItems.Count(a => a.Status == AssignmentStatus.Sent);
                return open > 0 ? "  " + open : "";
            }
        }
        public bool HasSentItems => SentItems.Count > 0;

        public string QuickAddHint => _quickForId != null ? "Task for " + FirstName(_quickForName) + "…" : "Add a task…";

        /// <summary>Managers with at least one other person in the team get the "For:" picker.</summary>
        public bool CanAssign => IsManager && Members.Any(m => !m.IsMe);
        public string InviteCode => TeamService.FormatCode(_teamInfo?.TeamId);
        public string CreateWhereText => _createLocation.HasValue
            ? "It's saved in your " + _createLocation.Value.label + " so you can share it with your team."
            : "You'll choose a shared folder for it — e.g. in OneDrive, Google Drive or a network drive.";

        public string PinGlyph => Topmost ? "\uE840" : "\uE718";
        public string PinTooltip => Topmost ? "Pinned on top of other apps — click to unpin" : "Click to keep on top of other apps";

        public event PropertyChangedEventHandler PropertyChanged;
        private void RefreshBindings() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        // ═══ Startup ════════════════════════════════════════════════════

        /// <summary>Where tasks/settings live. DDB_DATA_DIR overrides it (handy for running two profiles side by side).</summary>
        public static string DataFolder
        {
            get
            {
                string over = Environment.GetEnvironmentVariable("DDB_DATA_DIR");
                return !string.IsNullOrWhiteSpace(over)
                    ? over
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopDisplayBoard");
            }
        }

        public MainWindow()
        {
            _dataFolder = DataFolder;
            Directory.CreateDirectory(_dataFolder);
            _tasksPath = Path.Combine(_dataFolder, "tasks.xml");
            _settingsPath = Path.Combine(_dataFolder, "settings.xml");

            _settings = XmlStore.Load<AppSettings>(_settingsPath) ?? new AppSettings();
            if (string.IsNullOrEmpty(_settings.UserId)) _settings.UserId = Guid.NewGuid().ToString("N");
            if (_settings.KnownAssignmentIds == null) _settings.KnownAssignmentIds = new List<string>();
            if (_settings.HiddenSentIds == null) _settings.HiddenSentIds = new List<string>();

            ThemeManager.Apply(_settings.Theme);
            BuildThemeChoices();

            InitializeComponent();
            DataContext = this;

            CurrentTasks.CollectionChanged += (s, e) => RefreshBindings();
            CompletedTasks.CollectionChanged += (s, e) => RefreshBindings();
            SentItems.CollectionChanged += (s, e) => RefreshBindings();

            Topmost = _settings.Topmost;
            Opacity = Clamp(_settings.WindowOpacity, 0.6, 1.0);
            PlaceWindow();
            LoadTasks();

            _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _clockTimer.Tick += (s, e) => OnClockTick();
            _clockTimer.Start();

            _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _syncTimer.Tick += async (s, e) => await SyncTeamAsync();

            _heartbeatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            _heartbeatTimer.Tick += (s, e) => SendHeartbeat();

            _watchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _watchDebounce.Tick += async (s, e) => { _watchDebounce.Stop(); await SyncTeamAsync(); };

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _toastTimer.Tick += (s, e) => HideToast();

            SetupTray();
            Loaded += OnLoaded;
            PreviewKeyDown += OnPreviewKeyDown;
            LocationChanged += (s, e) => RememberBounds();
            SizeChanged += (s, e) => RememberBounds();
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            _hotKey = new GlobalHotKey(this, GlobalHotKey.MOD_CONTROL | GlobalHotKey.MOD_ALT, 0x4E /* N */, ShowAndFocusQuickAdd);

            if (string.IsNullOrWhiteSpace(_settings.UserName))
            {
                ShowWelcomeStep(WelcomeStepName);
                WelcomeOverlay.Visibility = Visibility.Visible;
                WelcomeName.Text = FriendlyWindowsName();
                WelcomeName.SelectAll();
                WelcomeName.Focus();
            }

            if (StartupManager.IsEnabled()) StartupManager.Apply(true);
            _createLocation = await Task.Run(() => TeamService.DefaultCreateLocation());

            if (!string.IsNullOrEmpty(_settings.TeamFolder))
            {
                _team = TeamService.Open(_settings.TeamFolder);
                if (_team != null) await StartTeamAsync();
                else ShowToast("Can't reach your team folder right now. Your own tasks still work.", "\uE7BA");
            }
            else
            {
                _ = RefreshFoundTeamsAsync();
            }
            RefreshBindings();
        }

        private void PlaceWindow()
        {
            Width = Clamp(_settings.Width, MinWidth, 900);
            Height = Clamp(_settings.Height, MinHeight, 1400);

            var work = SystemParameters.WorkArea;
            double left = _settings.Left, top = _settings.Top;
            bool onScreen = !double.IsNaN(left) && !double.IsNaN(top)
                && left > SystemParameters.VirtualScreenLeft - 50
                && top > SystemParameters.VirtualScreenTop - 20
                && left + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
                && top + 60 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
            if (!onScreen)
            {
                // top-right corner of the main screen
                left = work.Right - Width - 4;
                top = work.Top + 4;
            }
            Left = left;
            Top = top;
        }

        private void RememberBounds()
        {
            if (!IsLoaded || WindowState != WindowState.Normal) return;
            _settings.Left = Left; _settings.Top = Top;
            _settings.Width = Width; _settings.Height = Height;
        }

        private void OnClockTick()
        {
            foreach (var t in CurrentTasks.Concat(CompletedTasks)) t.RefreshDue();
            RefreshBindings();

            // gentle reminder when a timed task becomes due
            foreach (var t in CurrentTasks.Where(t => t.HasTime && t.DueDate.HasValue))
            {
                var due = t.DueDate.Value;
                if (due <= DateTime.Now && DateTime.Now - due < TimeSpan.FromMinutes(10) && _dueNotified.Add(t.Id))
                    Notify("Due now", t.Title);
            }
        }

        // ═══ Window chrome ══════════════════════════════════════════════

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 1 && e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch (InvalidOperationException) { }
            }
        }

        private void Pin_Click(object sender, RoutedEventArgs e) => SetTopmost(!Topmost);

        private void SetTopmost(bool on)
        {
            Topmost = on;
            _settings.Topmost = on;
            if (_trayTopmostItem != null) _trayTopmostItem.Checked = on;
            TopmostSwitch.IsChecked = on;
            SaveSettings();
            RefreshBindings();
            ShowToast(on ? "Pinned — stays on top of your other apps" : "Unpinned — other windows can cover it", on ? "\uE840" : "\uE77A");
        }

        private void Close_Click(object sender, RoutedEventArgs e) => HideToTray();

        private void HideToTray()
        {
            Hide();
            SaveAll();
            if (!_settings.HasSeenTrayTip)
            {
                _settings.HasSeenTrayTip = true;
                SaveSettings();
                Notify("Still here", "TaskDock is running in the tray. Click its icon (or press Ctrl+Alt+N) to bring it back.");
            }
        }

        private void ShowBoard()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (!Topmost) { Topmost = true; Topmost = false; } // bring to front without staying there
        }

        private void ShowAndFocusQuickAdd()
        {
            ShowBoard();
            CloseOverlays();
            if (_isSentTab) MineTab.IsChecked = true;
            QuickAddBox.Focus();
            Keyboard.Focus(QuickAddBox);
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (WelcomeOverlay.Visibility == Visibility.Visible) return;
                if (AnyOverlayOpen()) { CloseOverlays(); e.Handled = true; }
                else if (QuickAddBox.IsKeyboardFocused && QuickAddBox.Text.Length > 0) { QuickAddBox.Clear(); e.Handled = true; }
            }
            else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
            {
                ShowAndFocusQuickAdd();
                e.Handled = true;
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_quitting)
            {
                // Alt+F4 etc. — keep running in the tray
                e.Cancel = true;
                HideToTray();
                return;
            }
            base.OnClosing(e);
        }

        private void Quit_Click(object sender, RoutedEventArgs e) => Quit();

        private void Quit()
        {
            _quitting = true;
            SaveAll();
            _hotKey?.Dispose();
            _watcher?.Dispose();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Close();
            Application.Current.Shutdown();
        }

        // ═══ Tray icon ══════════════════════════════════════════════════

        private void SetupTray()
        {
            _tray = new Forms.NotifyIcon { Text = "TaskDock", Visible = true };
            try
            {
                var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/logo.ico"));
                if (res != null) _tray.Icon = new System.Drawing.Icon(res.Stream, Forms.SystemInformation.SmallIconSize);
            }
            catch { _tray.Icon = System.Drawing.SystemIcons.Application; }

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Show board", null, (s, e) => ShowBoard());
            menu.Items.Add("Add a task…", null, (s, e) => ShowAndFocusQuickAdd());
            _trayTopmostItem = new Forms.ToolStripMenuItem("Always on top", null, (s, e) => SetTopmost(!Topmost)) { Checked = _settings.Topmost };
            menu.Items.Add(_trayTopmostItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit", null, (s, e) => Quit());
            _tray.ContextMenuStrip = menu;

            _tray.MouseClick += (s, e) =>
            {
                if (e.Button != Forms.MouseButtons.Left) return;
                if (IsVisible && WindowState != WindowState.Minimized && IsActive) HideToTray();
                else ShowBoard();
            };
            _tray.BalloonTipClicked += (s, e) => ShowBoard();
        }

        private void Notify(string title, string text)
        {
            try { _tray?.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.None); } catch { }
        }

        // ═══ Quick add ══════════════════════════════════════════════════

        private void QuickAddBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                if (Keyboard.Modifiers == ModifierKeys.Shift || Keyboard.Modifiers == ModifierKeys.Control) OpenEditorForNew(null);
                else AddFromQuickBox();
                e.Handled = true;
            }
        }

        private void QuickAddButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(QuickAddBox.Text)) { QuickAddBox.Focus(); return; }
            AddFromQuickBox();
        }

        private void QuickAddBox_FocusChanged(object sender, KeyboardFocusChangedEventArgs e)
        {
            QuickAddBorder.SetResourceReference(Border.BorderBrushProperty, QuickAddBox.IsKeyboardFocused ? "AccentBrush" : "LineBrush");
            UpdateQuickOptions();
        }

        private void QuickAddBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateQuickOptions();

        /// <summary>The option chips appear while you're adding a task and tuck away otherwise.</summary>
        private void UpdateQuickOptions()
        {
            if (QuickOptions == null) return;
            bool active = QuickAddBox.IsKeyboardFocused || QuickAddBox.Text.Length > 0 || ForPopup.IsOpen
                          || QuickToday.IsChecked == true || QuickTomorrow.IsChecked == true
                          || QuickImportant.IsChecked == true || _quickForId != null;
            QuickOptions.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        private void QuickDue_Click(object sender, RoutedEventArgs e)
        {
            if (sender == QuickToday && QuickToday.IsChecked == true) QuickTomorrow.IsChecked = false;
            if (sender == QuickTomorrow && QuickTomorrow.IsChecked == true) QuickToday.IsChecked = false;
            QuickAddBox.Focus();
        }

        private List<AssignTarget> BuildTargets(string selectedId)
        {
            var list = new List<AssignTarget> { new AssignTarget { Id = _settings.UserId, Name = _settings.UserName, IsMe = true } };
            list.AddRange(Members.Where(m => !m.IsMe).Select(m => new AssignTarget { Id = m.Id, Name = m.Name }));
            var sel = list.FirstOrDefault(t => t.Id == selectedId) ?? list[0];
            sel.IsSelected = true;
            return list;
        }

        private void QuickFor_Click(object sender, RoutedEventArgs e)
        {
            ForList.ItemsSource = BuildTargets(_quickForId ?? _settings.UserId);
            ForPopup.IsOpen = true;
        }

        private void ForPerson_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is AssignTarget t)
                SetQuickFor(t.IsMe ? null : t.Id, t.Name);
            ForPopup.IsOpen = false;
            QuickAddBox.Focus();
        }

        private void ForPopup_Closed(object sender, EventArgs e) => SetQuickFor(_quickForId, _quickForName);

        private void SetQuickFor(string id, string name)
        {
            _quickForId = id;
            _quickForName = id == null ? null : name;
            QuickFor.IsChecked = id != null;
            QuickForText.Text = id == null ? "For: Me" : "For: " + FirstName(name);
            QuickAddGlyph.Text = id == null ? "\uE710" : "\uE724";
            UpdateQuickOptions();
            RefreshBindings();
        }

        private void ResetQuickOptions()
        {
            QuickToday.IsChecked = false;
            QuickTomorrow.IsChecked = false;
            QuickImportant.IsChecked = false;
            SetQuickFor(null, null);
        }

        private void QuickMore_Click(object sender, RoutedEventArgs e)
        {
            if (sender is ToggleButton tb) tb.IsChecked = false;
            DateTime? due = QuickToday.IsChecked == true ? DateTime.Today
                          : QuickTomorrow.IsChecked == true ? DateTime.Today.AddDays(1) : (DateTime?)null;
            bool important = QuickImportant.IsChecked == true;
            OpenEditorForNew(_quickForId);
            SetEditorDue(due);
            ImportantToggle.IsChecked = important;
        }

        private void AddFromQuickBox()
        {
            string text = QuickAddBox.Text.Trim();
            if (text.Length == 0) return;

            bool important = QuickImportant.IsChecked == true;
            DateTime? due = QuickToday.IsChecked == true ? DateTime.Today
                          : QuickTomorrow.IsChecked == true ? DateTime.Today.AddDays(1) : (DateTime?)null;
            if (text.StartsWith("!"))
            {
                important = true;
                text = text.TrimStart('!').Trim();
            }
            if (EndsWithWord(ref text, "today")) due = DateTime.Today;
            else if (EndsWithWord(ref text, "tomorrow")) due = DateTime.Today.AddDays(1);
            if (text.Length == 0) return;

            if (_quickForId != null)
            {
                SendAssignment(_quickForId, _quickForName, text, "", due, false, important);
            }
            else
            {
                if (_isSentTab) MineTab.IsChecked = true;
                CurrentTasks.Insert(0, new TaskItem { Title = text, DueDate = due, IsImportant = important });
                SaveTasks();
                TaskScrollViewer.ScrollToTop();
            }
            QuickAddBox.Clear();
            ResetQuickOptions();
        }

        private static bool EndsWithWord(ref string text, string word)
        {
            if (text.Length > word.Length && text.EndsWith(" " + word, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(0, text.Length - word.Length).Trim();
                return true;
            }
            return false;
        }

        // ═══ Task card interactions ═════════════════════════════════════

        private static TaskItem TaskOf(object sender) => (sender as FrameworkElement)?.DataContext as TaskItem;

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _cardDownTask = TaskOf(sender);
        }

        /// <summary>A plain click on a task opens it.</summary>
        private void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var task = TaskOf(sender);
            bool sameCard = task != null && task == _cardDownTask;
            _cardDownTask = null;
            if (!sameCard || _isDragging) return;
            if (task.IsNew) { task.IsNew = false; SaveTasks(); }
            OpenEditorForTask(task);
            e.Handled = true;
        }

        private void TaskCheck_Click(object sender, RoutedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task == null) return;
            // the TwoWay binding has already flipped IsDone
            CompleteTask(task, task.IsDone);
        }

        private void CompleteTask(TaskItem task, bool done)
        {
            task.IsDone = done;
            task.IsNew = false;
            task.CompletedAt = done ? DateTime.Now : (DateTime?)null;

            if (task.IsAssigned && _team != null)
            {
                string id = task.AssignmentId;
                RunTeamWrite(t => t.UpdateAssignment(id, a =>
                {
                    a.Status = done ? AssignmentStatus.Done : AssignmentStatus.Sent;
                    a.CompletedAt = done ? DateTime.Now : (DateTime?)null;
                    a.Seen = true;
                }));
            }

            // let the tick animation show before the card moves
            var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(done ? 380 : 120) };
            delay.Tick += (s, e) =>
            {
                delay.Stop();
                MoveToSection(task);
                SaveTasks();
                if (done && CurrentTasks.Count == 0) ShowToast("Everything's done — great work!", "\uE735");
                else if (done && task.IsAssigned) ShowToast($"Nice! {FirstName(task.AssignedByName)} will see it's done.", "\uE73E");
            };
            delay.Start();
        }

        private void MoveToSection(TaskItem task)
        {
            if (task.IsDone)
            {
                if (CurrentTasks.Remove(task)) CompletedTasks.Insert(0, task);
            }
            else
            {
                if (CompletedTasks.Remove(task)) CurrentTasks.Add(task);
            }
        }

        private void StarTask_Click(object sender, RoutedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task == null) return;
            task.IsImportant = !task.IsImportant;
            SaveTasks();
        }

        private void EditTask_Click(object sender, RoutedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task != null) OpenEditorForTask(task);
        }

        private void DeleteTask_Click(object sender, RoutedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task == null) return;

            if (task.IsAssigned && !task.IsDone && _team != null)
            {
                Confirm("Decline this task?",
                    $"{task.AssignedByName} gave you “{task.Title}”. Declining removes it and lets them know.",
                    "Decline", () =>
                    {
                        string id = task.AssignmentId;
                        RunTeamWrite(t => t.UpdateAssignment(id, a => a.Status = AssignmentStatus.Declined));
                        CurrentTasks.Remove(task);
                        SaveTasks();
                        ShowToast($"Declined — {FirstName(task.AssignedByName)} has been told.", "\uE711");
                    });
                return;
            }

            _undoWasCompleted = task.IsDone;
            var list = task.IsDone ? CompletedTasks : CurrentTasks;
            _undoIndex = list.IndexOf(task);
            _undoTask = task;
            list.Remove(task);
            SaveTasks();
            ShowToast("Task deleted", "\uE74D", showUndo: true);
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            if (_undoTask == null) return;
            var list = _undoWasCompleted ? CompletedTasks : CurrentTasks;
            list.Insert(Math.Max(0, Math.Min(_undoIndex, list.Count)), _undoTask);
            _undoTask = null;
            SaveTasks();
            HideToast();
        }

        private void ToggleCompleted_Click(object sender, RoutedEventArgs e)
        {
            _settings.ShowCompleted = !_settings.ShowCompleted;
            SaveSettings();
            RefreshBindings();
        }

        private void ClearCompleted_Click(object sender, RoutedEventArgs e)
        {
            int n = CompletedTasks.Count;
            if (n == 0) return;
            Confirm("Clear completed tasks?", $"This removes {n} completed {(n == 1 ? "task" : "tasks")} from your board.", "Clear", () =>
            {
                CompletedTasks.Clear();
                SaveTasks();
                ShowToast("Completed tasks cleared", "\uE74D");
            });
        }

        // ═══ Tabs ═══════════════════════════════════════════════════════

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            _isSentTab = sender == SentTab;
            RefreshBindings();
        }

        // ═══ Editor ═════════════════════════════════════════════════════

        private void OpenNewTaskEditor_Click(object sender, RoutedEventArgs e) => OpenEditorForNew(null);

        private void OpenEditorForNew(string assignToId)
        {
            _editingTask = null;
            _editingAssignment = null;
            EditorHeading.Text = "New task";
            EditorFromText.Visibility = Visibility.Collapsed;
            EditTitle.Text = QuickAddBox.Text.Trim();
            EditNotes.Text = "";
            EditTime.Text = "";
            ImportantToggle.IsChecked = false;
            SetEditorDue(null);

            if (IsManager)
            {
                _assignTargets = BuildTargets(assignToId ?? _settings.UserId);
                AssignList.ItemsSource = null;
                AssignList.ItemsSource = _assignTargets;
                AssignSection.Visibility = _assignTargets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                _assignTargets = new List<AssignTarget>();
                AssignSection.Visibility = Visibility.Collapsed;
            }
            UpdateSaveButton();
            ShowOverlay(EditorOverlay);
            FocusLater(EditTitle);
        }

        private void OpenEditorForTask(TaskItem task)
        {
            _editingTask = task;
            _editingAssignment = null;
            EditorHeading.Text = "Edit task";
            EditorFromText.Text = task.IsAssigned ? "Assigned to you by " + task.AssignedByName : "";
            EditorFromText.Visibility = task.IsAssigned ? Visibility.Visible : Visibility.Collapsed;
            EditTitle.Text = task.Title;
            EditNotes.Text = task.Notes;
            ImportantToggle.IsChecked = task.IsImportant;
            SetEditorDue(task.DueDate?.Date);
            EditTime.Text = task.HasTime && task.DueDate.HasValue ? task.DueDate.Value.ToString("t", CultureInfo.CurrentCulture) : "";
            _assignTargets = new List<AssignTarget>();
            AssignSection.Visibility = Visibility.Collapsed;
            UpdateSaveButton();
            ShowOverlay(EditorOverlay);
            FocusLater(EditTitle);
        }

        private void OpenEditorForAssignment(Assignment a)
        {
            _editingTask = null;
            _editingAssignment = a;
            EditorHeading.Text = "Edit assigned task";
            EditorFromText.Text = "Assigned to " + a.ToName + " — they'll see your changes";
            EditorFromText.Visibility = Visibility.Visible;
            EditTitle.Text = a.Title;
            EditNotes.Text = a.Notes;
            ImportantToggle.IsChecked = a.IsImportant;
            SetEditorDue(a.DueDate?.Date);
            EditTime.Text = a.HasTime && a.DueDate.HasValue ? a.DueDate.Value.ToString("t", CultureInfo.CurrentCulture) : "";
            _assignTargets = new List<AssignTarget>();
            AssignSection.Visibility = Visibility.Collapsed;
            UpdateSaveButton();
            ShowOverlay(EditorOverlay);
            FocusLater(EditTitle);
        }

        private void EditTitle_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { SaveEditor_Click(sender, e); e.Handled = true; }
        }

        private void AssignTarget_Checked(object sender, RoutedEventArgs e) => UpdateSaveButton();

        private AssignTarget SelectedTarget => _assignTargets.FirstOrDefault(t => t.IsSelected);

        private void UpdateSaveButton()
        {
            EditorError.Visibility = Visibility.Collapsed;
            if (_editingTask != null || _editingAssignment != null) { SaveButton.Content = "Save"; return; }
            var target = SelectedTarget;
            SaveButton.Content = target == null || target.IsMe ? "Add task" : "Send to " + FirstName(target.Name);
        }

        private void SetEditorDue(DateTime? date)
        {
            _editorDue = date?.Date;
            var today = DateTime.Today;
            DuePickText.Text = "Pick a date";
            if (!_editorDue.HasValue) DueNone.IsChecked = true;
            else if (_editorDue == today) DueToday.IsChecked = true;
            else if (_editorDue == today.AddDays(1)) DueTomorrow.IsChecked = true;
            else
            {
                DuePick.IsChecked = true;
                DuePickText.Text = _editorDue.Value.ToString("ddd d MMM", CultureInfo.CurrentCulture);
            }
            EditTime.Visibility = _editorDue.HasValue ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Due_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            if (sender == DueNone) _editorDue = null;
            else if (sender == DueToday) _editorDue = DateTime.Today;
            else if (sender == DueTomorrow) _editorDue = DateTime.Today.AddDays(1);
            DuePickText.Text = "Pick a date";
            EditTime.Visibility = _editorDue.HasValue ? Visibility.Visible : Visibility.Collapsed;
        }

        private void DuePick_Click(object sender, RoutedEventArgs e)
        {
            DueCalendar.SelectedDate = null;
            DueCalendar.DisplayDate = _editorDue ?? DateTime.Today;
            DatePopup.Closed -= DatePopup_Closed;
            DatePopup.Closed += DatePopup_Closed;
            DatePopup.IsOpen = true;
        }

        private void DatePopup_Closed(object sender, EventArgs e) => SetEditorDue(_editorDue); // revert chip if nothing picked

        private void DueCalendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DueCalendar.SelectedDate is DateTime d)
            {
                _editorDue = d.Date;
                DatePopup.IsOpen = false;
                Mouse.Capture(null); // Calendar keeps mouse capture after a click
            }
        }

        private bool TryReadEditorDue(out DateTime? due, out bool hasTime)
        {
            due = _editorDue;
            hasTime = false;
            if (!due.HasValue) return true;
            string t = EditTime.Text.Trim();
            if (t.Length == 0) return true;
            if (!TryParseTime(t, out var time))
            {
                EditorError.Text = "I couldn't understand that time. Try something like 3pm or 15:30.";
                EditorError.Visibility = Visibility.Visible;
                return false;
            }
            due = due.Value.Date + time;
            hasTime = true;
            return true;
        }

        private void SaveEditor_Click(object sender, RoutedEventArgs e)
        {
            string title = EditTitle.Text.Trim();
            if (title.Length == 0)
            {
                EditorError.Text = "Give the task a name first.";
                EditorError.Visibility = Visibility.Visible;
                EditTitle.Focus();
                return;
            }
            if (!TryReadEditorDue(out var due, out bool hasTime)) return;
            bool important = ImportantToggle.IsChecked == true;
            string notes = EditNotes.Text.Trim();

            if (_editingAssignment != null)
            {
                string id = _editingAssignment.Id;
                RunTeamWrite(t => t.UpdateAssignment(id, a =>
                {
                    a.Title = title; a.Notes = notes; a.DueDate = due; a.HasTime = hasTime; a.IsImportant = important;
                    a.UpdatedAt = DateTime.Now;
                }), then: () => _ = SyncTeamAsync());
                ShowToast("Updated — " + FirstName(_editingAssignment.ToName) + " will see the changes", "\uE73E");
            }
            else if (_editingTask != null)
            {
                var t = _editingTask;
                t.Title = title; t.Notes = notes; t.HasTime = hasTime; t.DueDate = due; t.IsImportant = important;
                t.RefreshDue();
                _dueNotified.Remove(t.Id);
                SaveTasks();
            }
            else
            {
                var target = SelectedTarget;
                if (target != null && !target.IsMe)
                {
                    SendAssignment(target.Id, target.Name, title, notes, due, hasTime, important);
                }
                else
                {
                    if (_isSentTab) MineTab.IsChecked = true;
                    CurrentTasks.Insert(0, new TaskItem { Title = title, Notes = notes, HasTime = hasTime, DueDate = due, IsImportant = important });
                    SaveTasks();
                    TaskScrollViewer.ScrollToTop();
                }
                QuickAddBox.Clear();
                ResetQuickOptions();
            }
            CloseOverlays();
        }

        private void SendAssignment(string toId, string toName, string title, string notes, DateTime? due, bool hasTime, bool important)
        {
            var a = new Assignment
            {
                FromId = _settings.UserId, FromName = _settings.UserName,
                ToId = toId, ToName = toName,
                Title = title, Notes = notes ?? "", DueDate = due, HasTime = hasTime, IsImportant = important,
            };
            _lastSentStatus[a.Id] = a.Status;
            SentItems.Insert(0, a);
            RunTeamWrite(svc => svc.SaveAssignment(a));
            ShowToast("Sent to " + toName + " — track it under “Assigned by me”", "\uE724");
        }

        private void CloseEditor_Click(object sender, RoutedEventArgs e) => CloseOverlays();

        internal static bool TryParseTime(string input, out TimeSpan time)
        {
            time = TimeSpan.Zero;
            string s = input.Trim().ToUpperInvariant().Replace(" ", "").Replace(".", ":");
            if (s.EndsWith("A") || s.EndsWith("P")) s += "M";
            string[] formats = { "htt", "hhtt", "h:mmtt", "hh:mmtt", "H:mm", "HH:mm", "H", "HH", "Hmm", "HHmm" };
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                time = dt.TimeOfDay;
                return true;
            }
            if (DateTime.TryParse(input, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out dt))
            {
                time = dt.TimeOfDay;
                return true;
            }
            return false;
        }

        // ═══ Sent (assigned by me) ══════════════════════════════════════

        private static Assignment AssignmentOf(object sender) => (sender as FrameworkElement)?.DataContext as Assignment;

        private void SentCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var a = AssignmentOf(sender);
            if (a != null && a.Status == AssignmentStatus.Sent) OpenEditorForAssignment(a);
        }

        private void EditSent_Click(object sender, RoutedEventArgs e)
        {
            var a = AssignmentOf(sender);
            if (a != null) OpenEditorForAssignment(a);
        }

        private void RemoveSent_Click(object sender, RoutedEventArgs e)
        {
            var a = AssignmentOf(sender);
            if (a == null) return;
            if (a.Status == AssignmentStatus.Sent)
            {
                Confirm("Cancel this task?", $"“{a.Title}” will be removed from {a.ToName}'s board.", "Cancel task", () =>
                {
                    string id = a.Id;
                    RunTeamWrite(t => t.UpdateAssignment(id, x => { x.Cancelled = true; x.UpdatedAt = DateTime.Now; }));
                    SentItems.Remove(a);
                    ShowToast("Task cancelled", "\uE711");
                }, cancelText: "Keep it");
            }
            else
            {
                _settings.HiddenSentIds.Add(a.Id);
                SentItems.Remove(a);
                SaveSettings();
            }
        }

        // ═══ Team: sync ═════════════════════════════════════════════════

        private async Task StartTeamAsync()
        {
            var team = _team;
            string me = _settings.UserId;
            _teamInfo = await Task.Run(() =>
            {
                var info = team.LoadTeam();
                if (info != null && string.IsNullOrEmpty(info.TeamId) && info.IsManager(me)) info = team.EnsureTeamId();
                return info;
            }) ?? new TeamInfo();
            FoundTeams.Clear();
            SendHeartbeat();
            StartWatcher();
            _syncTimer.Start();
            _heartbeatTimer.Start();
            await SyncTeamAsync();
            _ = Task.Run(() => { try { _team?.Prune(); } catch { } });
        }

        private void StopTeam()
        {
            _syncTimer.Stop();
            _heartbeatTimer.Stop();
            _watcher?.Dispose();
            _watcher = null;
            _team = null;
            _teamInfo = null;
            Members.Clear();
            SentItems.Clear();
            _lastSentStatus.Clear();
            _sentStatusPrimed = false;
            if (_isSentTab) MineTab.IsChecked = true;
            RefreshBindings();
        }

        private void StartWatcher()
        {
            try
            {
                _watcher?.Dispose();
                _watcher = new FileSystemWatcher(_team.Folder, "*.xml")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
                };
                FileSystemEventHandler kick = (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _watchDebounce.Stop();
                    _watchDebounce.Start();
                }));
                _watcher.Changed += kick;
                _watcher.Created += kick;
                _watcher.Deleted += kick;
                _watcher.Renamed += (s, e) => kick(s, e);
                _watcher.EnableRaisingEvents = true;
            }
            catch { /* some network shares don't support watching — polling still works */ }
        }

        private void SendHeartbeat()
        {
            var team = _team;
            string id = _settings.UserId, name = _settings.UserName;
            if (team == null || string.IsNullOrWhiteSpace(name)) return;
            Task.Run(() => { try { team.Heartbeat(id, name); } catch { } });
        }

        /// <summary>Run a write against the team folder off the UI thread; report failures gently.</summary>
        private void RunTeamWrite(Action<TeamService> write, Action then = null)
        {
            var team = _team;
            if (team == null) return;
            Task.Run(() => write(team)).ContinueWith(t =>
            {
                if (t.IsFaulted) ShowToast("Couldn't reach the team folder — will retry when it's back.", "\uE7BA");
                then?.Invoke();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private async Task SyncTeamAsync()
        {
            if (_team == null || _syncing) return;
            _syncing = true;
            try
            {
                var team = _team;
                var data = await Task.Run(() =>
                {
                    try { return (info: team.LoadTeam(), members: team.LoadMembers(), assignments: team.LoadAssignments()); }
                    catch { return (info: (TeamInfo)null, members: (List<TeamMember>)null, assignments: (List<Assignment>)null); }
                });
                if (team != _team) return; // left the team while loading

                if (data.info == null)
                {
                    if (!_teamUnreachableShown) ShowToast("Can't reach the team folder right now.", "\uE7BA");
                    _teamUnreachableShown = true;
                    return;
                }
                _teamUnreachableShown = false;
                _teamInfo = data.info;

                ApplyMembers(data.members);
                bool changed = ApplyIncoming(data.assignments);
                ApplySent(data.assignments);

                if (changed) { SaveTasks(); SaveSettings(); }
                RefreshBindings();
            }
            finally { _syncing = false; }
        }

        private void ApplyMembers(List<TeamMember> members)
        {
            bool iAmManager = _teamInfo.IsManager(_settings.UserId);
            foreach (var m in members)
            {
                m.IsMe = m.Id == _settings.UserId;
                m.IsManager = _teamInfo.IsManager(m.Id);
                m.CanManage = iAmManager && !m.IsMe;
            }
            if (!members.Any(m => m.IsMe))
                members.Add(new TeamMember { Id = _settings.UserId, Name = _settings.UserName, LastSeen = DateTime.Now, IsMe = true, IsManager = iAmManager });

            Members.Clear();
            foreach (var m in members.Ordered()) Members.Add(m);
        }

        private bool ApplyIncoming(List<Assignment> assignments)
        {
            bool changed = false;
            var fresh = new List<Assignment>();
            string me = _settings.UserId;

            foreach (var a in assignments.Where(x => x.ToId == me))
            {
                var local = CurrentTasks.Concat(CompletedTasks).FirstOrDefault(t => t.AssignmentId == a.Id);

                if (a.Cancelled)
                {
                    if (local != null && !local.IsDone)
                    {
                        CurrentTasks.Remove(local);
                        changed = true;
                        ShowToast($"{FirstName(a.FromName)} cancelled “{a.Title}”", "\uE711");
                    }
                    continue;
                }
                if (a.Status == AssignmentStatus.Declined) continue;

                if (local == null)
                {
                    if (_settings.KnownAssignmentIds.Contains(a.Id)) continue;
                    local = new TaskItem
                    {
                        AssignmentId = a.Id, AssignedById = a.FromId, AssignedByName = a.FromName,
                        Title = a.Title, Notes = a.Notes, HasTime = a.HasTime, DueDate = a.DueDate, IsImportant = a.IsImportant,
                        IsDone = a.Status == AssignmentStatus.Done, CompletedAt = a.CompletedAt,
                        IsNew = a.Status != AssignmentStatus.Done, AssignmentStamp = a.UpdatedAt,
                    };
                    if (local.IsDone) CompletedTasks.Insert(0, local); else CurrentTasks.Insert(0, local);
                    _settings.KnownAssignmentIds.Add(a.Id);
                    changed = true;
                    if (!a.Seen) fresh.Add(a);
                }
                else if (a.UpdatedAt > local.AssignmentStamp)
                {
                    local.Title = a.Title; local.Notes = a.Notes; local.HasTime = a.HasTime; local.DueDate = a.DueDate;
                    local.IsImportant = a.IsImportant; local.AssignmentStamp = a.UpdatedAt;
                    if (!local.IsDone) local.IsNew = true;
                    changed = true;
                    ShowToast($"{FirstName(a.FromName)} updated “{a.Title}”", "\uE70F");
                }
            }

            if (fresh.Count > 0)
            {
                var ids = fresh.Select(f => f.Id).ToList();
                RunTeamWrite(t => { foreach (var id in ids) t.UpdateAssignment(id, x => x.Seen = true); });

                if (fresh.Count == 1)
                    Notify($"New task from {fresh[0].FromName}", fresh[0].Title);
                else
                    Notify("New tasks from your team", $"{fresh.Count} tasks were added to your board.");
                ShowToast(fresh.Count == 1 ? $"{FirstName(fresh[0].FromName)} sent you a task" : $"{fresh.Count} new tasks from your team", "\uE724");
                if (_isSentTab) MineTab.IsChecked = true;
            }
            return changed;
        }

        private void ApplySent(List<Assignment> assignments)
        {
            var mine = assignments
                .Where(a => a.FromId == _settings.UserId && !a.Cancelled && !_settings.HiddenSentIds.Contains(a.Id))
                .OrderBy(a => a.Status == AssignmentStatus.Sent ? 0 : 1)
                .ThenByDescending(a => a.Status == AssignmentStatus.Sent ? a.CreatedAt : (a.CompletedAt ?? a.UpdatedAt))
                .ToList();

            if (_sentStatusPrimed)
            {
                foreach (var a in mine)
                {
                    if (_lastSentStatus.TryGetValue(a.Id, out var before) && before != a.Status)
                    {
                        if (a.Status == AssignmentStatus.Done)
                        {
                            Notify($"{a.ToName} finished a task", a.Title);
                            ShowToast($"{FirstName(a.ToName)} finished “{a.Title}”", "\uE73E");
                        }
                        else if (a.Status == AssignmentStatus.Declined)
                        {
                            Notify($"{a.ToName} declined a task", a.Title);
                            ShowToast($"{FirstName(a.ToName)} declined “{a.Title}”", "\uE711");
                        }
                    }
                }
            }
            _lastSentStatus.Clear();
            foreach (var a in mine) _lastSentStatus[a.Id] = a.Status;
            _sentStatusPrimed = true;

            SentItems.Clear();
            foreach (var a in mine) SentItems.Add(a);
        }

        // ═══ Team: create / join / manage ═══════════════════════════════

        private string PickFolder(string description)
        {
            bool wasTop = Topmost;
            Topmost = false; // keep the dialog from hiding behind us
            try
            {
                using (var dlg = new Forms.FolderBrowserDialog { Description = description, ShowNewFolderButton = true })
                    return dlg.ShowDialog() == Forms.DialogResult.OK ? dlg.SelectedPath : null;
            }
            finally { Topmost = wasTop; }
        }

        private async void CreateTeam_Click(object sender, RoutedEventArgs e)
        {
            if (await CreateTeamAsync(NewTeamName.Text)) NewTeamName.Clear();
        }

        private void NewTeamName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { CreateTeam_Click(sender, e); e.Handled = true; }
        }

        /// <summary>Creates the team folder (in OneDrive etc. when we can find one) and opens the invite panel.</summary>
        private async Task<bool> CreateTeamAsync(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0)
            {
                ShowToast("Type a team name first", "\uE946");
                return false;
            }

            string parent = _createLocation?.path
                ?? PickFolder("Choose where to keep the team folder. Pick a place your team can reach — e.g. OneDrive, Google Drive or a shared network drive.");
            if (parent == null) return false;

            string folder = TeamService.IsTeamFolder(parent) ? parent : Path.Combine(parent, SafeFileName(name) + " (TaskDock)");
            try
            {
                _team = TeamService.IsTeamFolder(folder)
                    ? TeamService.Open(folder)
                    : await Task.Run(() => TeamService.Create(folder, name, _settings.UserId));
            }
            catch (Exception ex)
            {
                ShowToast("Couldn't create the team there: " + ex.Message, "\uE7BA");
                return false;
            }

            _settings.TeamFolder = folder;
            SaveSettings();
            await StartTeamAsync();
            CloseOverlays();
            ShowOverlay(TeamOverlay);
            ShowToast("Team created! Now invite your people.", "\uE716");
            return true;
        }

        private async void JoinTeam_Click(object sender, RoutedEventArgs e)
        {
            string folder = PickFolder("Choose the team folder your manager shared with you.");
            if (folder == null) return;

            if (!TeamService.IsTeamFolder(folder))
            {
                // be forgiving: they may have picked the parent folder
                var child = SafeSubfolders(folder).FirstOrDefault(TeamService.IsTeamFolder);
                if (child == null)
                {
                    ShowToast("That folder isn't a TaskDock team. Ask your manager which folder to pick.", "\uE946");
                    return;
                }
                folder = child;
            }
            if (await JoinFolderAsync(folder)) FinishWelcome();
        }

        private async void JoinFound_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is FoundTeam t && await JoinFolderAsync(t.Folder)) FinishWelcome();
        }

        private async void JoinByCode_Click(object sender, RoutedEventArgs e)
        {
            if (await JoinByCodeAsync(JoinCodeBox.Text)) JoinCodeBox.Clear();
        }

        private void JoinCodeBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { JoinByCode_Click(sender, e); e.Handled = true; }
        }

        private async Task<bool> JoinFolderAsync(string folder)
        {
            var team = TeamService.Open(folder);
            if (team == null)
            {
                ShowToast("Can't open that team folder.", "\uE7BA");
                return false;
            }
            _team = team;
            _settings.TeamFolder = folder;
            SaveSettings();
            await StartTeamAsync();
            CloseOverlays();
            ShowToast("You joined " + TeamName + "! Tasks from your manager will appear here.", "\uE716");
            return true;
        }

        /// <summary>Finds the team with this invite code among the team folders synced to this PC.</summary>
        private async Task<bool> JoinByCodeAsync(string code)
        {
            string id = TeamService.NormalizeCode(code);
            if (id.Length != 8)
            {
                ShowToast("Invite codes have 8 letters and numbers, like K7Q2-9XMA.", "\uE946");
                return false;
            }
            ShowToast("Looking for your team…", "\uE721");
            var match = FoundTeams.FirstOrDefault(t => t.TeamId == id);
            if (match == null)
            {
                var all = await Task.Run(() => TeamService.FindTeams());
                match = all.FirstOrDefault(t => t.TeamId == id);
            }
            if (match == null)
            {
                ShowToast("Couldn't find that team on this PC yet. Make sure the folder your manager shared is synced here, then try again.", "\uE946");
                return false;
            }
            return await JoinFolderAsync(match.Folder);
        }

        private async Task RefreshFoundTeamsAsync()
        {
            var found = await Task.Run(() => { try { return TeamService.FindTeams(); } catch { return new List<FoundTeam>(); } });
            FoundTeams.Clear();
            if (_team != null) return;
            foreach (var t in found) FoundTeams.Add(t);
        }

        private void CopyInvite_Click(object sender, RoutedEventArgs e)
        {
            string folderName = Path.GetFileName(TeamFolder.TrimEnd(Path.DirectorySeparatorChar));
            string message =
                "Join our team “" + TeamName + "” on TaskDock so I can send you tasks:\r\n\r\n" +
                "1. Open the shared folder “" + folderName + "” I sent you and make sure it syncs to your PC " +
                "(OneDrive: choose “Add shortcut to My files”; Google Drive and Dropbox sync it automatically).\r\n" +
                "2. Open TaskDock → Settings → Join your team, and enter this code:\r\n\r\n" +
                "    " + InviteCode + "\r\n";
            try { Clipboard.SetText(message); ShowToast("Invite copied — paste it into an email or chat", "\uE8C8"); }
            catch { ShowToast("Couldn't copy — the code is " + InviteCode, "\uE946"); }
        }

        private void LeaveTeam_Click(object sender, RoutedEventArgs e)
        {
            Confirm("Leave " + TeamName + "?", "You'll stop receiving tasks from this team. Tasks already on your board stay.", "Leave team", () =>
            {
                var team = _team;
                string id = _settings.UserId;
                Task.Run(() => team?.RemoveMember(id));
                _settings.TeamFolder = null;
                SaveSettings();
                StopTeam();
                ShowToast("You left the team", "\uE716");
            });
        }

        private void OpenTeam_Click(object sender, RoutedEventArgs e)
        {
            CloseOverlays();
            _ = SyncTeamAsync();
            ShowOverlay(TeamOverlay);
        }

        private void AssignToMember_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TeamMember m)
            {
                CloseOverlays();
                OpenEditorForNew(m.Id);
            }
        }

        private void MemberMore_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.ContextMenu != null)
            {
                b.ContextMenu.DataContext = b.DataContext;
                b.ContextMenu.PlacementTarget = b;
                b.ContextMenu.Placement = PlacementMode.Bottom;
                b.ContextMenu.IsOpen = true;
            }
        }

        private void ToggleManager_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is TeamMember m) || !IsManager) return;
            bool makeManager = !m.IsManager;
            string id = m.Id;
            RunTeamWrite(t =>
            {
                var info = t.LoadTeam() ?? new TeamInfo();
                info.ManagerIds.RemoveAll(x => x == id);
                if (makeManager) info.ManagerIds.Add(id);
                t.SaveTeam(info);
            }, then: () => _ = SyncTeamAsync());
            ShowToast(makeManager ? $"{FirstName(m.Name)} is now a manager" : $"{FirstName(m.Name)} is no longer a manager", "\uE716");
        }

        private void CopyTeamPath_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(TeamFolder); ShowToast("Folder path copied", "\uE8C8"); } catch { }
        }

        private void OpenTeamFolder_Click(object sender, RoutedEventArgs e)
        {
            // select the folder in Explorer so it's one right-click away from Share
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + TeamFolder.TrimEnd(Path.DirectorySeparatorChar) + "\""); } catch { }
        }

        // ═══ Settings ═══════════════════════════════════════════════════

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            CloseOverlays();
            SettingsName.Text = _settings.UserName;
            TopmostSwitch.IsChecked = Topmost;
            _settings.StartWithWindows = StartupManager.IsEnabled();
            StartupSwitch.IsChecked = _settings.StartWithWindows;
            double o = _settings.WindowOpacity;
            (o > 0.97 ? OpacitySolid : o > 0.87 ? OpacitySoft : OpacityGlass).IsChecked = true;
            ShowOverlay(SettingsOverlay);
            if (_team == null) _ = RefreshFoundTeamsAsync();
        }

        private void SettingsName_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            string name = SettingsName.Text.Trim();
            if (name.Length == 0 || name == _settings.UserName) return;
            _settings.UserName = name;
            SaveSettings();
            SendHeartbeat();
            RefreshBindings();
        }

        private void ThemeChoice_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ThemeChoice c) ApplyTheme(c.Theme.Name, toast: false);
        }

        private void NextTheme_Click(object sender, RoutedEventArgs e)
        {
            var list = ThemeManager.Themes;
            int i = list.ToList().FindIndex(t => t.Name == ThemeManager.Current?.Name);
            ApplyTheme(list[(i + 1) % list.Count].Name, toast: true);
        }

        private void ApplyTheme(string name, bool toast)
        {
            ThemeManager.Apply(name);
            _settings.Theme = name;
            SaveSettings();
            BuildThemeChoices();
            RefreshBindings();
            if (toast) ShowToast("Theme: " + name, "\uE790");
        }

        private void BuildThemeChoices()
        {
            ThemeChoices = ThemeManager.Themes
                .Select(t => new ThemeChoice { Theme = t, IsSelected = t.Name == ThemeManager.Current?.Name })
                .ToList();
        }

        private void TopmostSwitch_Click(object sender, RoutedEventArgs e) => SetTopmost(TopmostSwitch.IsChecked == true);

        private void StartupSwitch_Click(object sender, RoutedEventArgs e)
        {
            _settings.StartWithWindows = StartupSwitch.IsChecked == true;
            StartupManager.Apply(_settings.StartWithWindows);
            SaveSettings();
        }

        private void Opacity_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && double.TryParse(fe.Tag as string, NumberStyles.Float, CultureInfo.InvariantCulture, out double o))
            {
                Opacity = o;
                _settings.WindowOpacity = o;
                SaveSettings();
            }
        }

        // ═══ Welcome ════════════════════════════════════════════════════

        private void WelcomeName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { WelcomeDone_Click(sender, e); e.Handled = true; }
        }

        private void WelcomeDone_Click(object sender, RoutedEventArgs e)
        {
            string name = WelcomeName.Text.Trim();
            if (name.Length == 0) { WelcomeName.Focus(); return; }
            _settings.UserName = name;
            SaveSettings();
            SendHeartbeat();
            RefreshBindings();
            if (_team != null) FinishWelcome();
            else ShowWelcomeStep(WelcomeStepMode);
        }

        private void ShowWelcomeStep(FrameworkElement step)
        {
            foreach (var el in new FrameworkElement[] { WelcomeStepName, WelcomeStepMode, WelcomeStepJoin, WelcomeStepCreate })
                el.Visibility = el == step ? Visibility.Visible : Visibility.Collapsed;
            ((Storyboard)FindResource("FadeIn")).Begin(step);
        }

        private void WelcomeSolo_Click(object sender, RoutedEventArgs e) => FinishWelcome();

        private void WelcomeMember_Click(object sender, RoutedEventArgs e)
        {
            ShowWelcomeStep(WelcomeStepJoin);
            _ = RefreshFoundTeamsAsync();
            FocusLater(WelcomeCode);
        }

        private void WelcomeManager_Click(object sender, RoutedEventArgs e)
        {
            ShowWelcomeStep(WelcomeStepCreate);
            FocusLater(WelcomeTeamName);
        }

        private void WelcomeBack_Click(object sender, RoutedEventArgs e) => ShowWelcomeStep(WelcomeStepMode);

        private async void WelcomeJoin_Click(object sender, RoutedEventArgs e)
        {
            if (await JoinByCodeAsync(WelcomeCode.Text)) FinishWelcome();
        }

        private void WelcomeCode_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { WelcomeJoin_Click(sender, e); e.Handled = true; }
        }

        private async void WelcomeCreate_Click(object sender, RoutedEventArgs e)
        {
            if (await CreateTeamAsync(WelcomeTeamName.Text))
            {
                FinishWelcome(focusQuickAdd: false);
                ShowOverlay(TeamOverlay); // straight to the invite steps
            }
        }

        private void WelcomeTeamName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { WelcomeCreate_Click(sender, e); e.Handled = true; }
        }

        private void FinishWelcome(bool focusQuickAdd = true)
        {
            if (WelcomeOverlay.Visibility != Visibility.Visible) return;
            WelcomeOverlay.Visibility = Visibility.Collapsed;
            RefreshBindings();
            if (CurrentTasks.Count == 0 && CompletedTasks.Count == 0)
            {
                CurrentTasks.Add(new TaskItem { Title = "Tick the circle when you finish a task", DueDate = DateTime.Today });
                CurrentTasks.Add(new TaskItem { Title = "Click a task to add a date, time or notes" });
                CurrentTasks.Add(new TaskItem { Title = "Try a new look with the palette button up top", IsImportant = true });
                SaveTasks();
            }
            if (focusQuickAdd) QuickAddBox.Focus();
        }

        // ═══ Overlays, confirm, toast ═══════════════════════════════════

        private void ShowOverlay(FrameworkElement overlay)
        {
            overlay.Visibility = Visibility.Visible;
            ((Storyboard)FindResource("FadeIn")).Begin(overlay);
        }

        private bool AnyOverlayOpen() =>
            EditorOverlay.IsVisible || SettingsOverlay.IsVisible || TeamOverlay.IsVisible || ConfirmOverlay.IsVisible;

        private void CloseOverlays()
        {
            if (SettingsOverlay.IsVisible) SettingsName_LostFocus(null, null);
            EditorOverlay.Visibility = Visibility.Collapsed;
            SettingsOverlay.Visibility = Visibility.Collapsed;
            TeamOverlay.Visibility = Visibility.Collapsed;
            ConfirmOverlay.Visibility = Visibility.Collapsed;
            DatePopup.IsOpen = false;
        }

        private void CloseOverlays_Click(object sender, RoutedEventArgs e) => CloseOverlays();

        private void Scrim_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == sender) CloseOverlays();
        }

        private void Sheet_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { /* swallow so the scrim doesn't close */ }

        private void Confirm(string title, string message, string okText, Action onOk, string cancelText = "Cancel")
        {
            ConfirmTitle.Text = title;
            ConfirmMessage.Text = message;
            ConfirmOk.Content = okText;
            ConfirmCancel.Content = cancelText;
            _confirmAction = onOk;
            ShowOverlay(ConfirmOverlay);
        }

        private void ConfirmOk_Click(object sender, RoutedEventArgs e)
        {
            var action = _confirmAction;
            _confirmAction = null;
            CloseOverlays();
            action?.Invoke();
        }

        private void ConfirmCancel_Click(object sender, RoutedEventArgs e)
        {
            _confirmAction = null;
            ConfirmOverlay.Visibility = Visibility.Collapsed;
        }

        private void ShowToast(string text, string glyph = "\uE73E", bool showUndo = false)
        {
            ToastText.Text = text;
            ToastIcon.Text = glyph;
            ToastUndo.Visibility = showUndo ? Visibility.Visible : Visibility.Collapsed;
            if (!showUndo) _undoTask = null;
            Toast.IsHitTestVisible = true;
            Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(showUndo ? 6 : 3.5);
            _toastTimer.Start();
        }

        private void HideToast()
        {
            _toastTimer.Stop();
            Toast.IsHitTestVisible = false;
            Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)));
        }

        // ═══ Drag & drop reordering ═════════════════════════════════════

        private TaskItem _draggedTask;
        private Point _dragStartPoint;
        private bool _isDragging;
        private Border _sourceCard;
        private Image _ghostImage;
        private Border _insertionLine;
        private TaskItem _dropTarget;
        private bool _insertBefore;

        private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = e.GetPosition(this);
            _draggedTask = TaskOf(sender);
            _sourceCard = FindAncestorCard((DependencyObject)sender);
            ((UIElement)sender).CaptureMouse();
            e.Handled = true;
        }

        private void DragHandle_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _draggedTask == null) return;
            var pos = e.GetPosition(this);

            if (!_isDragging)
            {
                if (Math.Abs(pos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(pos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                _isDragging = true;
                StartDragVisuals();
            }

            if (_ghostImage != null)
            {
                var op = e.GetPosition(DragOverlay);
                Canvas.SetLeft(_ghostImage, 12);
                Canvas.SetTop(_ghostImage, op.Y - _ghostImage.Height / 2);
            }

            // auto-scroll near the edges
            var sp = e.GetPosition(TaskScrollViewer);
            if (sp.Y < 24) TaskScrollViewer.ScrollToVerticalOffset(TaskScrollViewer.VerticalOffset - 8);
            else if (sp.Y > TaskScrollViewer.ActualHeight - 24) TaskScrollViewer.ScrollToVerticalOffset(TaskScrollViewer.VerticalOffset + 8);

            var target = FindCardAt(e);
            if (target?.DataContext is TaskItem t && t != _draggedTask && t.IsDone == _draggedTask.IsDone)
            {
                _insertBefore = e.GetPosition(target).Y < target.ActualHeight / 2;
                _dropTarget = t;
                ShowInsertionLine(target, _insertBefore);
            }
            else
            {
                _dropTarget = null;
                HideInsertionLine();
            }
        }

        private void DragHandle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            ((UIElement)sender).ReleaseMouseCapture();
            CommitDrop();
            CleanupDrag();
            e.Handled = true; // don't let the card treat a drag as a click
        }

        private void DragHandle_LostMouseCapture(object sender, MouseEventArgs e) => CleanupDrag();

        private static bool IsCard(DependencyObject d) => d is Border b && (b.Tag as string) == "card" && b.DataContext is TaskItem;

        private static Border FindAncestorCard(DependencyObject element)
        {
            var el = element;
            while (el != null)
            {
                if (IsCard(el)) return (Border)el;
                el = VisualTreeHelper.GetParent(el);
            }
            return null;
        }

        private Border FindCardAt(MouseEventArgs e)
        {
            var pos = e.GetPosition(TaskScrollViewer);
            if (pos.X < 0 || pos.Y < 0 || pos.X > TaskScrollViewer.ActualWidth || pos.Y > TaskScrollViewer.ActualHeight) return null;
            Border found = null;
            VisualTreeHelper.HitTest(TaskScrollViewer, null, r =>
            {
                var card = FindAncestorCard(r.VisualHit);
                if (card != null && card.DataContext != _draggedTask) { found = card; return HitTestResultBehavior.Stop; }
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(pos));
            return found;
        }

        private void StartDragVisuals()
        {
            if (_sourceCard == null) return;
            _sourceCard.Opacity = 0.3;
            try
            {
                var src = PresentationSource.FromVisual(this);
                double dpiX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double dpiY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                var bmp = new RenderTargetBitmap((int)(_sourceCard.ActualWidth * dpiX), (int)(_sourceCard.ActualHeight * dpiY),
                                                 96 * dpiX, 96 * dpiY, PixelFormats.Pbgra32);
                bmp.Render(_sourceCard);
                _ghostImage = new Image
                {
                    Source = bmp, Width = _sourceCard.ActualWidth, Height = _sourceCard.ActualHeight, Opacity = 0.9,
                    IsHitTestVisible = false,
                    Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Opacity = 0.4 }
                };
                DragOverlay.Children.Add(_ghostImage);
            }
            catch { }
        }

        private void ShowInsertionLine(Border targetCard, bool above)
        {
            if (_insertionLine == null)
            {
                _insertionLine = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), IsHitTestVisible = false };
                _insertionLine.SetResourceReference(Border.BackgroundProperty, "AccentGradientBrush");
                DragOverlay.Children.Add(_insertionLine);
            }
            var p = targetCard.TranslatePoint(new Point(0, 0), DragOverlay);
            Canvas.SetLeft(_insertionLine, p.X);
            Canvas.SetTop(_insertionLine, above ? p.Y - 4.5 : p.Y + targetCard.ActualHeight + 1.5);
            _insertionLine.Width = targetCard.ActualWidth;
        }

        private void HideInsertionLine()
        {
            if (_insertionLine == null) return;
            DragOverlay.Children.Remove(_insertionLine);
            _insertionLine = null;
        }

        private void CommitDrop()
        {
            if (_draggedTask == null || _dropTarget == null || _draggedTask.IsDone != _dropTarget.IsDone) return;
            var list = _draggedTask.IsDone ? CompletedTasks : CurrentTasks;
            int from = list.IndexOf(_draggedTask), to = list.IndexOf(_dropTarget);
            if (from < 0 || to < 0) return;
            int insertAt = _insertBefore ? (from < to ? to - 1 : to) : (from < to ? to : to + 1);
            insertAt = Math.Max(0, Math.Min(insertAt, list.Count - 1));
            if (insertAt != from) { list.Move(from, insertAt); SaveTasks(); }
        }

        private void CleanupDrag()
        {
            if (_sourceCard != null) _sourceCard.Opacity = 1.0;
            HideInsertionLine();
            if (_ghostImage != null) { DragOverlay.Children.Remove(_ghostImage); _ghostImage = null; }
            _isDragging = false;
            _draggedTask = null;
            _sourceCard = null;
            _dropTarget = null;
        }

        // ═══ Persistence ════════════════════════════════════════════════

        private void LoadTasks()
        {
            if (!File.Exists(_tasksPath)) return;
            var loaded = XmlStore.Load<List<TaskItem>>(_tasksPath);
            if (loaded == null)
            {
                // keep a copy of anything we couldn't read rather than overwriting it
                try { File.Copy(_tasksPath, _tasksPath + ".unreadable-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak", true); } catch { }
                return;
            }
            foreach (var t in loaded)
            {
                t.Migrate();
                if (t.IsDone) CompletedTasks.Add(t); else CurrentTasks.Add(t);
            }
        }

        private void SaveTasks()
        {
            try { XmlStore.Save(_tasksPath, CurrentTasks.Concat(CompletedTasks).ToList()); }
            catch (Exception ex) { ShowToast("Couldn't save your tasks: " + ex.Message, "\uE7BA"); }
        }

        private void SaveSettings()
        {
            try { XmlStore.Save(_settingsPath, _settings); } catch { }
        }

        private void SaveAll()
        {
            RememberBounds();
            SaveTasks();
            SaveSettings();
        }

        // ═══ Helpers ════════════════════════════════════════════════════

        private static double Clamp(double v, double min, double max)
            => double.IsNaN(v) ? min : Math.Max(min, Math.Min(max, v));

        private static string FirstName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "They";
            return name.Trim().Split(' ')[0];
        }

        private static string FriendlyWindowsName()
        {
            try
            {
                string n = Environment.UserName ?? "";
                return n.Length > 0 ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(n.Replace('.', ' ').Replace('_', ' ').ToLowerInvariant()) : "";
            }
            catch { return ""; }
        }

        private static string SafeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '-');
            return s.Trim();
        }

        private static IEnumerable<string> SafeSubfolders(string folder)
        {
            try { return Directory.GetDirectories(folder); } catch { return Enumerable.Empty<string>(); }
        }

        private void FocusLater(UIElement element)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                element.Focus();
                if (element is TextBox tb) tb.CaretIndex = tb.Text.Length;
            }));
        }
    }
}
