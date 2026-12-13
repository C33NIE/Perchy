using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DesktopDisplayBoard.Models;
using DesktopDisplayBoard.Services;

namespace Perchy
{
    public partial class MainWindow : Window
    {
        // ── storage ────────────────────────────────────────────────────
        private readonly string _tasksPath;
        private readonly string _settingsPath;
        private readonly BoardState _s = new BoardState();
        private AppSettings Settings => _s.Settings;

        // ── timers ─────────────────────────────────────────────────────
        private readonly DispatcherTimer _clockTimer;
        private readonly DispatcherTimer _syncTimer;
        private readonly DispatcherTimer _heartbeatTimer;
        private readonly DispatcherTimer _watchDebounce;
        private readonly DispatcherTimer _toastTimer;
        private FileSystemWatcher _watcher;
        private bool _quitting;

        // ── team ───────────────────────────────────────────────────────
        private bool _syncing;
        private bool _teamUnreachableShown;
        private readonly Dictionary<string, AssignmentStatus> _lastSentStatus = new Dictionary<string, AssignmentStatus>();
        private bool _sentStatusPrimed;
        private readonly HashSet<string> _dueNotified = new HashSet<string>();

        // ── editor ─────────────────────────────────────────────────────
        private TaskItem _editingTask;
        private Assignment _editingAssignment;
        private DateTime? _editorDue;
        private List<AssignTarget> _assignTargets = new List<AssignTarget>();

        // ── undo / confirm ─────────────────────────────────────────────
        private TaskItem _undoTask;
        private bool _undoWasCompleted;
        private int _undoIndex;
        private Action _confirmAction;

        public bool IsTopmostSetting => Settings.Topmost;

        public MainWindow()
        {
            string data = PlatformServices.DataFolder;
            Directory.CreateDirectory(data);
            _tasksPath = Path.Combine(data, "tasks.xml");
            _settingsPath = Path.Combine(data, "settings.xml");

            _s.Settings = XmlStore.Load<AppSettings>(_settingsPath) ?? new AppSettings();
            if (string.IsNullOrEmpty(Settings.UserId)) Settings.UserId = Guid.NewGuid().ToString("N");
            Settings.KnownAssignmentIds ??= new List<string>();
            Settings.HiddenSentIds ??= new List<string>();
            if (Settings.BoardVersion < 3)
            {
                // 2.3 stacks Now / Next / Done: a slim, tall window that sits out of the way. Resize older ones once,
                // and let Perchy find a free spot for it.
                Settings.Width = 400;
                Settings.Height = Math.Max(Settings.Height, 600);
                Settings.Left = double.NaN; Settings.Top = double.NaN;
                Settings.BoardVersion = 3;
            }

            ThemeManager.Apply(Settings.Theme);
            _s.BuildThemeChoices();

            InitializeComponent();
            ApplyLookClasses();
            DataContext = _s;
            try { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Perchy/Assets/logo.ico"))); } catch { }

            _s.Pinned = Settings.Topmost;
            Topmost = Settings.Topmost;
            Opacity = Clamp(Settings.WindowOpacity, 0.6, 1.0);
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

            Opened += OnOpened;
            AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
            PositionChanged += (s, e) => RememberBounds();
            SizeChanged += (s, e) => RememberBounds();
            QuickAddBox.GotFocus += (s, e) => QuickAddFocusChanged();
            QuickAddBox.LostFocus += (s, e) => QuickAddFocusChanged();
            QuickAddBox.TextChanged += (s, e) => UpdateQuickOptions();
            Root.SizeChanged += (s, e) => UpdateBoardLayout();
            _s.SyncColumns();
            StartDeskWatch();
        }

        private async void OnOpened(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(Settings.UserName))
            {
                ShowWelcomeStep(WelcomeStepName);
                WelcomeOverlay.IsVisible = true;
                WelcomeName.Text = await Task.Run(PlatformServices.FriendlyUserName);
                WelcomeName.SelectAll();
                WelcomeName.Focus();
            }

            if (PlatformServices.IsStartupEnabled()) PlatformServices.SetStartup(true); // keep pointing at this copy
            _s.SetCreateLocations(await Task.Run(() => TeamService.CreateLocations()));

            if (!string.IsNullOrEmpty(Settings.TeamFolder))
            {
                _s.Team = TeamService.Open(Settings.TeamFolder);
                if (_s.Team != null) await StartTeamAsync();
                else ShowToast("Can't reach your team folder right now. Your own tasks still work.", "I.Warn");
            }
            else
            {
                _ = RefreshFoundTeamsAsync();
                if (_s.IsWaitingForTeam) StartPendingWatch();
            }
            _s.Refresh();

            string snap = Environment.GetEnvironmentVariable("PERCHY_SNAPSHOT");
            if (!string.IsNullOrEmpty(snap)) _ = SnapshotAndMaybeQuitAsync(snap);
        }

        /// <summary>Used by the release build check: renders the window to a PNG (and quits if asked).</summary>
        private async Task SnapshotAndMaybeQuitAsync(string path)
        {
            await Task.Delay(2500);
            try
            {
                var size = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
                using var rtb = new RenderTargetBitmap(size, new Vector(96, 96));
                rtb.Render(this);
                rtb.Save(path);
                File.WriteAllText(path + ".txt", $"ok {Bounds.Width}x{Bounds.Height} theme={ThemeManager.Current?.Name} os={Environment.OSVersion}");
            }
            catch (Exception ex) { try { File.WriteAllText(path + ".txt", "error " + ex); } catch { } }
            if (Environment.GetEnvironmentVariable("PERCHY_SNAPSHOT_EXIT") == "1") Quit();
        }

        private void PlaceWindow()
        {
            Width = Clamp(Settings.Width, MinWidth, 1800);
            Height = Clamp(Settings.Height, MinHeight, 1400);
            var screen = Screens?.Primary;
            if (screen == null) return;
            double sc = screen.Scaling;
            double left = Settings.Left, top = Settings.Top;
            bool onScreen = !double.IsNaN(left) && !double.IsNaN(top) &&
                            Screens.All.Any(s => s.WorkingArea.Contains(new PixelPoint((int)left + 100, (int)top + 30)));
            if (!onScreen)
            {
                var spot = FreeSpot();
                left = spot.X; top = spot.Y;
            }
            Position = new PixelPoint((int)left, (int)top);
        }

        /// <summary>The emptiest corner: on a second screen if there is one, else the least covered corner of this one.</summary>
        private PixelPoint FreeSpot()
        {
            var all = Screens.All;
            var primary = Screens.Primary ?? all.First();
            var target = all.Count > 1 ? all.First(s => !s.IsPrimary) : primary;
            double sc = target.Scaling;
            var size = new PixelSize((int)(Width * sc), (int)(Height * sc));
            var screens = all.Select(s => (s.WorkingArea, s.IsPrimary)).ToList();
            var windows = DeskAware.OtherWindows(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
            return DeskAware.FreeSpot(screens, size, (int)(-8 * sc), windows); // the shell sits 12px inside the window, so it lands ~4px from the edge
        }

        /// <summary>Tray menu / settings: hop to the emptiest corner now.</summary>
        public void MoveToFreeSpot()
        {
            Position = FreeSpot();
            RememberBounds();
            SaveSettings();
        }

        private void FreeSpot_Click(object sender, RoutedEventArgs e)
        {
            MoveToFreeSpot();
            ShowToast("Moved to the emptiest spot I could find.", "I.Check");
        }

        // ═══ fade while you work under it (Windows) ═══════════════════════

        private DispatcherTimer _deskTimer, _fadeAnim;
        private bool _faded, _awake;
        private PixelPoint _lastCursor;
        private DateTime _restSince;
        private const double FadedOpacity = 0.28;

        private void StartDeskWatch()
        {
            if (!DeskAware.Supported) return;
            _deskTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _deskTimer.Tick += (s, e) => DeskTick();
            _deskTimer.Start();
        }

        private void DeskTick()
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero || !IsVisible || WindowState != WindowState.Normal || !Settings.FadeWhenBusy || !Topmost
                || _isDragging || AnyOverlayOpen() || WelcomeOverlay.IsVisible || DeskAware.PerchyIsActive())
            {
                _awake = false;
                SetFaded(false, handle);
                return;
            }
            // the visible board, without the transparent shadow margin around it
            double sc = RenderScaling;
            int m = (int)(12 * sc);
            var mine = new PixelRect(Position.X + m, Position.Y + m,
                                     Math.Max(1, (int)(Bounds.Width * sc) - 2 * m), Math.Max(1, (int)(Bounds.Height * sc) - 2 * m));
            var cur = DeskAware.Cursor() ?? new PixelPoint(-99999, -99999);

            // resting the mouse on Perchy for a moment brings it back
            if (mine.Contains(cur))
            {
                if (Math.Abs(cur.X - _lastCursor.X) > 3 || Math.Abs(cur.Y - _lastCursor.Y) > 3) _restSince = DateTime.UtcNow;
                else if ((DateTime.UtcNow - _restSince).TotalMilliseconds > 380) _awake = true;
            }
            else
            {
                int g = (int)(10 * sc);
                if (!new PixelRect(mine.X - g, mine.Y - g, mine.Width + 2 * g, mine.Height + 2 * g).Contains(cur)) _awake = false;
            }
            _lastCursor = cur;

            SetFaded(!_awake && DeskAware.ForegroundOverlaps(handle, mine), handle);
        }

        private void SetFaded(bool faded, IntPtr handle)
        {
            if (faded == _faded) return;
            _faded = faded;
            DeskAware.SetClickThrough(handle, faded);
            double target = faded ? FadedOpacity : Clamp(Settings.WindowOpacity, 0.6, 1.0);
            _fadeAnim?.Stop();
            _fadeAnim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _fadeAnim.Tick += (s, e) =>
            {
                double step = faded ? 0.07 : 0.12; // fade out gently, come back quickly
                Opacity = Opacity < target ? Math.Min(target, Opacity + step) : Math.Max(target, Opacity - step);
                if (Math.Abs(Opacity - target) < 0.001) _fadeAnim.Stop();
            };
            _fadeAnim.Start();
        }

        private void FadeSwitch_Click(object sender, RoutedEventArgs e)
        {
            Settings.FadeWhenBusy = FadeSwitch.IsChecked == true;
            SaveSettings();
        }

        private void RememberBounds()
        {
            if (!IsVisible || WindowState != WindowState.Normal) return;
            Settings.Left = Position.X; Settings.Top = Position.Y;
            Settings.Width = Width; Settings.Height = Height;
        }

        private void OnClockTick()
        {
            foreach (var t in _s.CurrentTasks.Concat(_s.CompletedTasks)) t.RefreshDue();
            _s.Refresh();
            foreach (var t in _s.CurrentTasks.Where(t => t.HasTime && t.DueDate.HasValue))
            {
                var due = t.DueDate.Value;
                if (due <= DateTime.Now && DateTime.Now - due < TimeSpan.FromMinutes(10) && _dueNotified.Add(t.Id))
                {
                    PlatformServices.Notify("Due now", t.Title);
                    ShowToast("Due now: " + t.Title, "I.Calendar");
                }
            }
        }

        // ═══ window chrome ══════════════════════════════════════════════

        private void Header_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        }

        private void Resize_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is Control c && Enum.TryParse(c.Tag as string, out WindowEdge edge) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginResizeDrag(edge, e);
        }

        private void Pin_Click(object sender, RoutedEventArgs e) => SetTopmost(!Settings.Topmost);

        public void SetTopmost(bool on)
        {
            Topmost = on;
            Settings.Topmost = on;
            _s.Pinned = on;
            TopmostSwitch.IsChecked = on;
            (Application.Current as App)?.SyncTrayTopmost(on);
            SaveSettings();
            _s.Refresh();
            ShowToast(on ? "Pinned — stays on top of your other apps" : "Unpinned — other windows can cover it", on ? "I.Pin" : "I.Unpin");
        }

        private void Close_Click(object sender, RoutedEventArgs e) => HideToTray();

        private void HideToTray()
        {
            Hide();
            SaveAll();
            if (!Settings.HasSeenTrayTip)
            {
                Settings.HasSeenTrayTip = true;
                SaveSettings();
                PlatformServices.Notify("Perchy is still here", "Click the Perchy icon in the " + PlatformServices.TrayText + " to bring it back.");
            }
        }

        public void ShowBoard()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        public void ToggleBoard()
        {
            if (IsVisible && IsActive) HideToTray(); else ShowBoard();
        }

        public void ShowAndFocusQuickAdd()
        {
            ShowBoard();
            CloseOverlays();
            if (_s.SentTabSelected) { _s.SentTabSelected = false; _s.Refresh(); }
            Dispatcher.UIThread.Post(() => QuickAddBox.Focus(), DispatcherPriority.Input);
        }

        private KeyModifiers CommandKey => PlatformServices.IsMac ? KeyModifiers.Meta : KeyModifiers.Control;

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (WelcomeOverlay.IsVisible) return;
                if (AnyOverlayOpen()) { CloseOverlays(); e.Handled = true; }
                else if (QuickAddBox.IsFocused && !string.IsNullOrEmpty(QuickAddBox.Text)) { QuickAddBox.Text = ""; e.Handled = true; }
            }
            else if (e.Key == Key.N && e.KeyModifiers == CommandKey)
            {
                ShowAndFocusQuickAdd();
                e.Handled = true;
            }
            else if (e.Key == Key.W && e.KeyModifiers == CommandKey)
            {
                HideToTray();
                e.Handled = true;
            }
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            if (!_quitting)
            {
                e.Cancel = true;   // keep running in the menu bar / tray
                HideToTray();
                return;
            }
            base.OnClosing(e);
        }

        private void Quit_Click(object sender, RoutedEventArgs e) => Quit();

        public void Quit()
        {
            _quitting = true;
            SaveAll();
            _watcher?.Dispose();
            (Application.Current as App)?.RemoveTray();
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.Shutdown();
        }

        // ═══ quick add ══════════════════════════════════════════════════

        private void QuickAddBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            if (e.KeyModifiers == KeyModifiers.Shift || e.KeyModifiers == CommandKey) OpenEditorForNew(null);
            else AddFromQuickBox();
            e.Handled = true;
        }

        private void QuickAddButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(QuickAddBox.Text)) { QuickAddBox.Focus(); return; }
            AddFromQuickBox();
        }

        private void QuickAddFocusChanged()
        {
            QuickAddBorder.BorderBrush = (IBrush)this.FindResource(QuickAddBox.IsFocused ? "AccentBrush" : "LineBrush");
            UpdateQuickOptions();
        }

        private bool _forFlyoutOpen;

        /// <summary>The option chips appear while you're adding a task and tuck away otherwise.</summary>
        private void UpdateQuickOptions()
        {
            bool active = QuickAddBox.IsFocused || !string.IsNullOrEmpty(QuickAddBox.Text) || _forFlyoutOpen
                          || QuickToday.IsChecked == true || QuickTomorrow.IsChecked == true
                          || QuickImportant.IsChecked == true || _s.QuickForId != null;
            if (!active && QuickOptions.IsKeyboardFocusWithin) active = true;
            QuickOptions.IsVisible = active;
        }

        private void QuickDue_Click(object sender, RoutedEventArgs e)
        {
            if (sender == QuickToday && QuickToday.IsChecked == true) QuickTomorrow.IsChecked = false;
            if (sender == QuickTomorrow && QuickTomorrow.IsChecked == true) QuickToday.IsChecked = false;
            QuickAddBox.Focus();
        }

        private void QuickChip_Click(object sender, RoutedEventArgs e) => QuickAddBox.Focus();

        private List<AssignTarget> BuildTargets(string selectedId)
        {
            var list = new List<AssignTarget> { new AssignTarget { Id = Settings.UserId, Name = Settings.UserName, IsMe = true } };
            list.AddRange(_s.Members.Where(m => !m.IsMe).Select(m => new AssignTarget { Id = m.Id, Name = m.Name }));
            (list.FirstOrDefault(t => t.Id == selectedId) ?? list[0]).IsSelected = true;
            return list;
        }

        private void QuickFor_Click(object sender, RoutedEventArgs e)
        {
            var panel = new StackPanel { MinWidth = 180 };
            panel.Children.Add(new TextBlock { Text = "WHO IS IT FOR?", Classes = { "section" }, Margin = new Thickness(8, 4, 0, 4) });
            var flyout = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var t in BuildTargets(_s.QuickForId ?? Settings.UserId))
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                row.Children.Add(Avatar(t.Initials, 24, 10));
                var label = new TextBlock { Text = t.Label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
                Grid.SetColumn(label, 1);
                row.Children.Add(label);
                if (t.IsSelected)
                {
                    var tick = new Perchy.Icon { Data = Geo("I.Check"), Size = 12, Thickness = 2, Margin = new Thickness(10, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
                    tick.Bind(Perchy.Icon.ForegroundProperty, this.GetResourceObservable("AccentBrush"));
                    Grid.SetColumn(tick, 2);
                    row.Children.Add(tick);
                }
                var b = new Button { Content = row, Classes = { "plain" } };
                var target = t;
                b.Click += (s, a) =>
                {
                    SetQuickFor(target.IsMe ? null : target.Id, target.Name);
                    flyout.Hide();
                    QuickAddBox.Focus();
                };
                panel.Children.Add(b);
            }
            flyout.Opened += (s, a) => _forFlyoutOpen = true;
            flyout.Closed += (s, a) => { _forFlyoutOpen = false; UpdateQuickOptions(); };
            flyout.ShowAt(QuickFor);
        }

        private Control Avatar(string initials, double size, double fontSize)
        {
            var p = new Panel { Width = size, Height = size };
            var ell = new Avalonia.Controls.Shapes.Ellipse();
            ell.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, this.GetResourceObservable("AccentGradientBrush"));
            p.Children.Add(ell);
            p.Children.Add(new TextBlock
            {
                Text = initials, FontSize = fontSize, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });
            return p;
        }

        private void SetQuickFor(string id, string name)
        {
            _s.QuickForId = id;
            _s.QuickForName = id == null ? null : name;
            UpdateQuickOptions();
            _s.Refresh();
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
            DateTime? due = QuickToday.IsChecked == true ? DateTime.Today
                          : QuickTomorrow.IsChecked == true ? DateTime.Today.AddDays(1) : (DateTime?)null;
            bool important = QuickImportant.IsChecked == true;
            OpenEditorForNew(_s.QuickForId);
            SetEditorDue(due);
            ImportantToggle.IsChecked = important;
        }

        internal void AddFromQuickBox()
        {
            string text = (QuickAddBox.Text ?? "").Trim();
            if (text.Length == 0) return;

            bool important = QuickImportant.IsChecked == true;
            DateTime? due = QuickToday.IsChecked == true ? DateTime.Today
                          : QuickTomorrow.IsChecked == true ? DateTime.Today.AddDays(1) : (DateTime?)null;
            if (text.StartsWith("!")) { important = true; text = text.TrimStart('!').Trim(); }
            if (EndsWithWord(ref text, "today")) due = DateTime.Today;
            else if (EndsWithWord(ref text, "tomorrow")) due = DateTime.Today.AddDays(1);
            if (text.Length == 0) return;

            if (_s.QuickForId != null)
                SendAssignment(_s.QuickForId, _s.QuickForName, text, "", due, false, important);
            else
            {
                ShowMineTab();
                _s.CurrentTasks.Insert(0, new TaskItem { Title = text, DueDate = due, IsImportant = important });
                SaveTasks();
                TodoScroll.Offset = new Vector(0, 0);
            }
            QuickAddBox.Text = "";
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

        // ═══ task cards ═════════════════════════════════════════════════

        private static TaskItem TaskOf(object sender) => (sender as Control)?.DataContext as TaskItem;

        private void Card_ContextRequested(object sender, ContextRequestedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task == null || !(sender is Control c)) return;
            var menu = new MenuFlyout();
            menu.Items.Add(MenuItemFor("Edit", () => OpenEditorForTask(task)));
            if (!task.IsDoing && !task.IsDone) menu.Items.Add(MenuItemFor("Start it now", () => MoveTask(task, 1, int.MaxValue)));
            if (task.IsDone || task.IsDoing) menu.Items.Add(MenuItemFor("Move back to Next", () => MoveTask(task, 0, int.MaxValue)));
            if (!task.IsDone) menu.Items.Add(MenuItemFor("Mark as done", () => CompleteTask(task, true)));
            menu.Items.Add(MenuItemFor(task.IsImportant ? "Not important" : "Mark important", () => { task.IsImportant = !task.IsImportant; SaveTasks(); }));
            menu.Items.Add(MenuItemFor(task.IsAssigned && !task.IsDone ? "Decline…" : "Delete", () => DeleteTask(task)));
            menu.ShowAt(c, true);
            e.Handled = true;
        }

        private static MenuItem MenuItemFor(string header, Action onClick)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => onClick();
            return mi;
        }

        private void TaskCheck_Click(object sender, RoutedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task != null) CompleteTask(task, task.IsDone); // the TwoWay binding already flipped IsDone
        }

        internal void CompleteTask(TaskItem task, bool done)
        {
            task.IsDone = done;
            task.IsNew = false;
            task.CompletedAt = done ? DateTime.Now : (DateTime?)null;
            WriteAssignmentState(task);

            DispatcherTimer.RunOnce(() =>
            {
                MoveToSection(task);
                SaveTasks();
                if (done && _s.CurrentTasks.Count == 0) ShowToast("Everything's done — great work!", "I.Star");
                else if (done && task.IsAssigned) ShowToast($"Nice! {BoardState.FirstName(task.AssignedByName)} will see it's done.", "I.Check");
            }, TimeSpan.FromMilliseconds(done ? 380 : 120));
        }

        private void MoveToSection(TaskItem task)
        {
            if (task.IsDone) { if (_s.CurrentTasks.Remove(task)) { task.IsDoing = false; _s.CompletedTasks.Insert(0, task); } }
            else { if (_s.CompletedTasks.Remove(task)) _s.CurrentTasks.Add(task); }
        }

        /// <summary>Tells the person who sent the task which column it's in now.</summary>
        private void WriteAssignmentState(TaskItem task)
        {
            if (!task.IsAssigned || _s.Team == null) return;
            string id = task.AssignmentId;
            bool done = task.IsDone, doing = task.IsDoing;
            var at = task.CompletedAt;
            RunTeamWrite(t => t.UpdateAssignment(id, a =>
            {
                a.Status = done ? AssignmentStatus.Done : AssignmentStatus.Sent;
                a.CompletedAt = done ? at : null;
                a.Started = done || doing;
                a.Seen = true;
            }));
        }

        /// <summary>Puts a task into a column (0 to do, 1 doing, 2 done) at a position in that column.</summary>
        internal void MoveTask(TaskItem task, int column, int index)
        {
            bool wasDone = task.IsDone, wasDoing = task.IsDoing;
            _s.CurrentTasks.Remove(task);
            _s.CompletedTasks.Remove(task);
            task.IsNew = false;

            if (column == 2)
            {
                task.IsDoing = false;
                task.IsDone = true;
                if (!wasDone) task.CompletedAt = DateTime.Now;
                _s.CompletedTasks.Insert(Math.Max(0, Math.Min(index, _s.CompletedTasks.Count)), task);
                if (!wasDone)
                {
                    WriteAssignmentState(task);
                    if (_s.CurrentTasks.Count == 0) ShowToast("Everything's done — great work!", "I.Star");
                    else if (task.IsAssigned) ShowToast($"Nice! {BoardState.FirstName(task.AssignedByName)} will see it's done.", "I.Check");
                }
            }
            else
            {
                bool doing = column == 1;
                task.IsDone = false;
                task.CompletedAt = null;
                task.IsDoing = doing;
                var peers = _s.CurrentTasks.Where(t => t.IsDoing == doing).ToList();
                int at = index < peers.Count ? _s.CurrentTasks.IndexOf(peers[Math.Max(0, index)])
                       : peers.Count > 0 ? _s.CurrentTasks.IndexOf(peers[peers.Count - 1]) + 1
                       : doing ? _s.CurrentTasks.Count : 0;
                _s.CurrentTasks.Insert(at, task);
                if (wasDone || wasDoing != doing) WriteAssignmentState(task);
                if (doing && !wasDoing && task.IsAssigned)
                    ShowToast($"{BoardState.FirstName(task.AssignedByName)} will see you've started it.", "I.Check");
            }
            SaveTasks();
        }

        /// <summary>The → button on a card: To do → Doing → Done.</summary>
        private void Advance_Click(object sender, RoutedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task == null) return;
            if (task.IsDoing) CompleteTask(task, true);
            else MoveTask(task, 1, int.MaxValue);
        }

        // ═══ board layout ═══════════════════════════════════════════════

        /// <summary>From this width, Next moves into its own column beside Now and Done.</summary>
        private const double WideBoard = 640;

        private void UpdateBoardLayout()
        {
            double w = Root.Bounds.Width, h = Root.Bounds.Height;
            bool wide = w >= WideBoard;
            if (wide)
            {
                BoardGrid.ColumnDefinitions = new ColumnDefinitions("1.1*,*");
                Place(DoingColumn, 0, 0, 1, new Thickness(0, 0, 14, 6));
                Place(DoneColumn, 1, 0, 2, new Thickness(0, 6, 14, 0));
                Place(TodoColumn, 0, 1, 3, new Thickness(0));
                DoneScroll.MaxHeight = double.PositiveInfinity;
                DoingScroll.MaxHeight = Math.Max(160, h * 0.55);
            }
            else
            {
                BoardGrid.ColumnDefinitions = new ColumnDefinitions("*");
                Place(DoingColumn, 0, 0, 1, new Thickness(0, 0, 0, 6));
                Place(TodoColumn, 1, 0, 1, new Thickness(0));
                Place(DoneColumn, 2, 0, 1, new Thickness(0, 6, 0, 0));
                DoneScroll.MaxHeight = Math.Max(90, h * 0.28);
                DoingScroll.MaxHeight = Math.Max(150, h * 0.42);
            }
            if (wide != _s.IsWide) { _s.IsWide = wide; _s.Refresh(); }
        }

        private static void Place(Control c, int row, int col, int rowSpan, Thickness margin)
        {
            Grid.SetRow(c, row); Grid.SetColumn(c, col); Grid.SetRowSpan(c, rowSpan);
            c.Margin = margin;
        }

        /// <summary>Folds the Done list away, or opens it (narrow windows).</summary>
        private void ToggleDone()
        {
            if (_s.IsWide || _s.DoneCount == 0) return;
            Settings.DoneOpen = !Settings.DoneOpen;
            SaveSettings();
            _s.Refresh();
        }

        private void ToggleDone_Click(object sender, RoutedEventArgs e) => ToggleDone();

        private void DoneHeader_PointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (e.InitialPressMouseButton == MouseButton.Left) ToggleDone();
        }

        /// <summary>The old-school themes restyle the window itself (square corners, bevels, a ruled margin).</summary>
        private void ApplyLookClasses()
        {
            string look = ThemeManager.Current?.Look ?? "";
            Classes.Set("retro", look == "retro");
            Classes.Set("notebook", look == "notebook");
        }

        private void StarTask_Click(object sender, RoutedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task == null) return;
            task.IsImportant = !task.IsImportant;
            SaveTasks();
        }

        private void DeleteTask_Click(object sender, RoutedEventArgs e)
        {
            var task = TaskOf(sender);
            if (task != null) DeleteTask(task);
        }

        private void DeleteTask(TaskItem task)
        {
            if (task.IsAssigned && !task.IsDone && _s.Team != null)
            {
                Confirm("Decline this task?",
                    $"{task.AssignedByName} gave you “{task.Title}”. Declining removes it and lets them know.",
                    "Decline", () =>
                    {
                        string id = task.AssignmentId;
                        RunTeamWrite(t => t.UpdateAssignment(id, a => a.Status = AssignmentStatus.Declined));
                        _s.CurrentTasks.Remove(task);
                        SaveTasks();
                        ShowToast($"Declined — {BoardState.FirstName(task.AssignedByName)} has been told.", "I.Close");
                    });
                return;
            }
            _undoWasCompleted = task.IsDone;
            var list = task.IsDone ? _s.CompletedTasks : _s.CurrentTasks;
            _undoIndex = list.IndexOf(task);
            list.Remove(task);
            SaveTasks();
            ShowToast("Task deleted", "I.Trash", showUndo: true);
            _undoTask = task;
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            if (_undoTask == null) return;
            var list = _undoWasCompleted ? _s.CompletedTasks : _s.CurrentTasks;
            list.Insert(Math.Max(0, Math.Min(_undoIndex, list.Count)), _undoTask);
            _undoTask = null;
            SaveTasks();
            HideToast();
        }

        private void ClearCompleted_Click(object sender, RoutedEventArgs e)
        {
            int n = _s.CompletedTasks.Count;
            if (n == 0) return;
            Confirm("Clear completed tasks?", $"This removes {n} completed {(n == 1 ? "task" : "tasks")} from your board.", "Clear", () =>
            {
                _s.CompletedTasks.Clear();
                SaveTasks();
                ShowToast("Completed tasks cleared", "I.Trash");
            });
        }

        // ═══ tabs ═══════════════════════════════════════════════════════

        private void MineTab_Click(object sender, RoutedEventArgs e) => ShowMineTab();
        private void SentTab_Click(object sender, RoutedEventArgs e) { _s.SentTabSelected = true; _s.Refresh(); }

        private void ShowMineTab()
        {
            if (!_s.SentTabSelected) return;
            _s.SentTabSelected = false;
            _s.Refresh();
        }

        // ═══ editor ═════════════════════════════════════════════════════

        internal void OpenEditorForNew(string assignToId)
        {
            _editingTask = null;
            _editingAssignment = null;
            EditorHeading.Text = "New task";
            EditorFromText.IsVisible = false;
            EditTitle.Text = (QuickAddBox.Text ?? "").Trim();
            EditNotes.Text = "";
            EditTime.Text = "";
            ImportantToggle.IsChecked = false;
            SetEditorDue(null);
            _assignTargets = _s.IsManager ? BuildTargets(assignToId ?? Settings.UserId) : new List<AssignTarget>();
            BuildAssignChips();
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
            EditorFromText.IsVisible = task.IsAssigned;
            EditTitle.Text = task.Title;
            EditNotes.Text = task.Notes;
            ImportantToggle.IsChecked = task.IsImportant;
            SetEditorDue(task.DueDate?.Date);
            EditTime.Text = task.HasTime && task.DueDate.HasValue ? task.DueDate.Value.ToString("t", CultureInfo.CurrentCulture) : "";
            _assignTargets = new List<AssignTarget>();
            BuildAssignChips();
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
            EditorFromText.IsVisible = true;
            EditTitle.Text = a.Title;
            EditNotes.Text = a.Notes;
            ImportantToggle.IsChecked = a.IsImportant;
            SetEditorDue(a.DueDate?.Date);
            EditTime.Text = a.HasTime && a.DueDate.HasValue ? a.DueDate.Value.ToString("t", CultureInfo.CurrentCulture) : "";
            _assignTargets = new List<AssignTarget>();
            BuildAssignChips();
            UpdateSaveButton();
            ShowOverlay(EditorOverlay);
            FocusLater(EditTitle);
        }

        private void BuildAssignChips()
        {
            AssignList.Children.Clear();
            AssignSection.IsVisible = _assignTargets.Count > 1;
            foreach (var t in _assignTargets)
            {
                var chip = new RadioButton { Content = t.Label, GroupName = "assign", IsChecked = t.IsSelected, Classes = { "chip" } };
                var target = t;
                chip.Click += (s, e) =>
                {
                    foreach (var x in _assignTargets) x.IsSelected = x == target;
                    UpdateSaveButton();
                };
                AssignList.Children.Add(chip);
            }
        }

        private void EditTitle_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { SaveEditor_Click(sender, e); e.Handled = true; }
        }

        private AssignTarget SelectedTarget => _assignTargets.FirstOrDefault(t => t.IsSelected);

        private void UpdateSaveButton()
        {
            EditorError.IsVisible = false;
            if (_editingTask != null || _editingAssignment != null) { SaveButton.Content = "Save"; return; }
            var target = SelectedTarget;
            SaveButton.Content = target == null || target.IsMe ? "Add task" : "Send to " + BoardState.FirstName(target.Name);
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
            EditTime.IsVisible = _editorDue.HasValue;
        }

        private void Due_Click(object sender, RoutedEventArgs e)
        {
            if (sender == DueNone) _editorDue = null;
            else if (sender == DueToday) _editorDue = DateTime.Today;
            else if (sender == DueTomorrow) _editorDue = DateTime.Today.AddDays(1);
            DuePickText.Text = "Pick a date";
            EditTime.IsVisible = _editorDue.HasValue;
        }

        private void DuePick_Click(object sender, RoutedEventArgs e)
        {
            var cal = new Avalonia.Controls.Calendar { SelectionMode = CalendarSelectionMode.SingleDate, DisplayDate = _editorDue ?? DateTime.Today };
            var flyout = new Flyout { Content = cal, Placement = PlacementMode.BottomEdgeAlignedLeft };
            cal.SelectedDatesChanged += (s, a) =>
            {
                if (cal.SelectedDate is DateTime d) { _editorDue = d.Date; flyout.Hide(); }
            };
            flyout.Closed += (s, a) => SetEditorDue(_editorDue); // revert the chip if nothing was picked
            flyout.ShowAt(DuePick);
        }

        private bool TryReadEditorDue(out DateTime? due, out bool hasTime)
        {
            due = _editorDue;
            hasTime = false;
            if (!due.HasValue) return true;
            string t = (EditTime.Text ?? "").Trim();
            if (t.Length == 0) return true;
            if (!TryParseTime(t, out var time))
            {
                EditorError.Text = "I couldn't understand that time. Try something like 3pm or 15:30.";
                EditorError.IsVisible = true;
                return false;
            }
            due = due.Value.Date + time;
            hasTime = true;
            return true;
        }

        private void SaveEditor_Click(object sender, RoutedEventArgs e)
        {
            string title = (EditTitle.Text ?? "").Trim();
            if (title.Length == 0)
            {
                EditorError.Text = "Give the task a name first.";
                EditorError.IsVisible = true;
                EditTitle.Focus();
                return;
            }
            if (!TryReadEditorDue(out var due, out bool hasTime)) return;
            bool important = ImportantToggle.IsChecked == true;
            string notes = (EditNotes.Text ?? "").Trim();

            if (_editingAssignment != null)
            {
                string id = _editingAssignment.Id;
                RunTeamWrite(t => t.UpdateAssignment(id, a =>
                {
                    a.Title = title; a.Notes = notes; a.DueDate = due; a.HasTime = hasTime; a.IsImportant = important;
                    a.UpdatedAt = DateTime.Now;
                }), then: () => _ = SyncTeamAsync());
                ShowToast("Updated — " + BoardState.FirstName(_editingAssignment.ToName) + " will see the changes", "I.Check");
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
                    SendAssignment(target.Id, target.Name, title, notes, due, hasTime, important);
                else
                {
                    ShowMineTab();
                    _s.CurrentTasks.Insert(0, new TaskItem { Title = title, Notes = notes, HasTime = hasTime, DueDate = due, IsImportant = important });
                    SaveTasks();
                    TodoScroll.Offset = new Vector(0, 0);
                }
                QuickAddBox.Text = "";
                ResetQuickOptions();
            }
            CloseOverlays();
        }

        internal void SendAssignment(string toId, string toName, string title, string notes, DateTime? due, bool hasTime, bool important)
        {
            var a = new Assignment
            {
                FromId = Settings.UserId, FromName = Settings.UserName,
                ToId = toId, ToName = toName,
                Title = title, Notes = notes ?? "", DueDate = due, HasTime = hasTime, IsImportant = important,
            };
            _lastSentStatus[a.Id] = a.Status;
            _s.SentItems.Insert(0, a);
            RunTeamWrite(svc => svc.SaveAssignment(a));
            ShowToast("Sent to " + toName + " — track it under “Assigned by me”", "I.Send");
        }

        internal static bool TryParseTime(string input, out TimeSpan time)
        {
            time = TimeSpan.Zero;
            string s = input.Trim().ToUpperInvariant().Replace(" ", "").Replace(".", ":");
            if (s.EndsWith("A") || s.EndsWith("P")) s += "M";
            string[] formats = { "htt", "hhtt", "h:mmtt", "hh:mmtt", "H:mm", "HH:mm", "H", "HH", "Hmm", "HHmm" };
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) { time = dt.TimeOfDay; return true; }
            if (DateTime.TryParse(input, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out dt)) { time = dt.TimeOfDay; return true; }
            return false;
        }

        // ═══ assigned by me ═════════════════════════════════════════════

        private static Assignment AssignmentOf(object sender) => (sender as Control)?.DataContext as Assignment;

        private void SentCard_PointerReleased(object sender, PointerReleasedEventArgs e)
        {
            var a = AssignmentOf(sender);
            if (a != null && a.Status == AssignmentStatus.Sent && e.InitialPressMouseButton == MouseButton.Left) OpenEditorForAssignment(a);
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
                    _s.SentItems.Remove(a);
                    ShowToast("Task cancelled", "I.Close");
                }, cancelText: "Keep it");
            }
            else
            {
                Settings.HiddenSentIds.Add(a.Id);
                _s.SentItems.Remove(a);
                SaveSettings();
            }
        }

        // ═══ team: sync ═════════════════════════════════════════════════

        private async Task StartTeamAsync()
        {
            var team = _s.Team;
            string me = Settings.UserId;
            _s.TeamInfo = await Task.Run(() =>
            {
                var info = team.LoadTeam();
                if (info != null && string.IsNullOrEmpty(info.TeamId) && info.IsManager(me)) info = team.EnsureTeamId();
                return info;
            }) ?? new TeamInfo();
            _s.FoundTeams.Clear();
            _s.TeamDrive = await Task.Run(() => TeamService.DriveOf(team.Folder)) ?? "";
            SendHeartbeat();
            StartWatcher();
            _syncTimer.Start();
            _heartbeatTimer.Start();
            await SyncTeamAsync();
            _ = Task.Run(() => { try { _s.Team?.Prune(); } catch { } });
        }

        private void StopTeam()
        {
            _syncTimer.Stop();
            _heartbeatTimer.Stop();
            _watcher?.Dispose();
            _watcher = null;
            _s.Team = null;
            _s.TeamInfo = null;
            _s.Members.Clear();
            _s.SentItems.Clear();
            _lastSentStatus.Clear();
            _sentStatusPrimed = false;
            _s.SentTabSelected = false;
            _s.Refresh();
        }

        private void StartWatcher()
        {
            try
            {
                _watcher?.Dispose();
                _watcher = new FileSystemWatcher(_s.Team.Folder, "*.xml")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
                };
                FileSystemEventHandler kick = (s, e) => Dispatcher.UIThread.Post(() => { _watchDebounce.Stop(); _watchDebounce.Start(); });
                _watcher.Changed += kick;
                _watcher.Created += kick;
                _watcher.Deleted += kick;
                _watcher.Renamed += (s, e) => kick(s, e);
                _watcher.EnableRaisingEvents = true;
            }
            catch { /* some shares can't be watched — polling still works */ }
        }

        private void SendHeartbeat()
        {
            var team = _s.Team;
            string id = Settings.UserId, name = Settings.UserName;
            if (team == null || string.IsNullOrWhiteSpace(name)) return;
            Task.Run(() => { try { team.Heartbeat(id, name); } catch { } });
        }

        /// <summary>Writes to the team folder off the UI thread; failures are reported gently.</summary>
        private void RunTeamWrite(Action<TeamService> write, Action then = null)
        {
            var team = _s.Team;
            if (team == null) return;
            Task.Run(() => write(team)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
            {
                if (t.IsFaulted) ShowToast("Couldn't reach the team folder — will retry when it's back.", "I.Warn");
                then?.Invoke();
            }));
        }

        internal async Task SyncTeamAsync()
        {
            if (_s.Team == null || _syncing) return;
            _syncing = true;
            try
            {
                var team = _s.Team;
                var data = await Task.Run(() =>
                {
                    try { return (info: team.LoadTeam(), members: team.LoadMembers(), assignments: team.LoadAssignments()); }
                    catch { return (info: (TeamInfo)null, members: (List<TeamMember>)null, assignments: (List<Assignment>)null); }
                });
                if (team != _s.Team) return;

                if (data.info == null)
                {
                    if (!_teamUnreachableShown) ShowToast("Can't reach the team folder right now.", "I.Warn");
                    _teamUnreachableShown = true;
                    return;
                }
                _teamUnreachableShown = false;
                _s.TeamInfo = data.info;

                ApplyMembers(data.members);
                bool changed = ApplyIncoming(data.assignments);
                ApplySent(data.assignments);
                if (changed) { SaveTasks(); SaveSettings(); }
                _s.Refresh();
            }
            finally { _syncing = false; }
        }

        private void ApplyMembers(List<TeamMember> members)
        {
            bool iAmManager = _s.TeamInfo.IsManager(Settings.UserId);
            foreach (var m in members)
            {
                m.IsMe = m.Id == Settings.UserId;
                m.IsManager = _s.TeamInfo.IsManager(m.Id);
                m.CanManage = iAmManager && !m.IsMe;
            }
            if (!members.Any(m => m.IsMe))
                members.Add(new TeamMember { Id = Settings.UserId, Name = Settings.UserName, LastSeen = DateTime.Now, IsMe = true, IsManager = iAmManager });
            _s.Members.Clear();
            foreach (var m in members.Ordered()) _s.Members.Add(m);
        }

        private bool ApplyIncoming(List<Assignment> assignments)
        {
            bool changed = false;
            var fresh = new List<Assignment>();
            string me = Settings.UserId;

            foreach (var a in assignments.Where(x => x.ToId == me))
            {
                var local = _s.CurrentTasks.Concat(_s.CompletedTasks).FirstOrDefault(t => t.AssignmentId == a.Id);
                if (a.Cancelled)
                {
                    if (local != null && !local.IsDone)
                    {
                        _s.CurrentTasks.Remove(local);
                        changed = true;
                        ShowToast($"{BoardState.FirstName(a.FromName)} cancelled “{a.Title}”", "I.Close");
                    }
                    continue;
                }
                if (a.Status == AssignmentStatus.Declined) continue;

                if (local == null)
                {
                    if (Settings.KnownAssignmentIds.Contains(a.Id)) continue;
                    local = new TaskItem
                    {
                        AssignmentId = a.Id, AssignedById = a.FromId, AssignedByName = a.FromName,
                        Title = a.Title, Notes = a.Notes, HasTime = a.HasTime, DueDate = a.DueDate, IsImportant = a.IsImportant,
                        IsDone = a.Status == AssignmentStatus.Done, CompletedAt = a.CompletedAt,
                        IsNew = a.Status != AssignmentStatus.Done, AssignmentStamp = a.UpdatedAt,
                    };
                    if (local.IsDone) _s.CompletedTasks.Insert(0, local); else _s.CurrentTasks.Insert(0, local);
                    Settings.KnownAssignmentIds.Add(a.Id);
                    changed = true;
                    if (!a.Seen) fresh.Add(a);
                }
                else if (a.UpdatedAt > local.AssignmentStamp)
                {
                    local.Title = a.Title; local.Notes = a.Notes; local.HasTime = a.HasTime; local.DueDate = a.DueDate;
                    local.IsImportant = a.IsImportant; local.AssignmentStamp = a.UpdatedAt;
                    local.RefreshDue();
                    if (!local.IsDone) local.IsNew = true;
                    changed = true;
                    ShowToast($"{BoardState.FirstName(a.FromName)} updated “{a.Title}”", "I.Edit");
                }
            }

            if (fresh.Count > 0)
            {
                var ids = fresh.Select(f => f.Id).ToList();
                RunTeamWrite(t => { foreach (var id in ids) t.UpdateAssignment(id, x => x.Seen = true); });
                if (fresh.Count == 1) PlatformServices.Notify($"New task from {fresh[0].FromName}", fresh[0].Title);
                else PlatformServices.Notify("New tasks from your team", $"{fresh.Count} tasks were added to your board.");
                ShowToast(fresh.Count == 1 ? $"{BoardState.FirstName(fresh[0].FromName)} sent you a task" : $"{fresh.Count} new tasks from your team", "I.Send");
                _s.SentTabSelected = false;
            }
            return changed;
        }

        private void ApplySent(List<Assignment> assignments)
        {
            var mine = assignments
                .Where(a => a.FromId == Settings.UserId && !a.Cancelled && !Settings.HiddenSentIds.Contains(a.Id))
                .OrderBy(a => a.Status == AssignmentStatus.Sent ? 0 : 1)
                .ThenByDescending(a => a.Status == AssignmentStatus.Sent ? a.CreatedAt : (a.CompletedAt ?? a.UpdatedAt))
                .ToList();

            if (_sentStatusPrimed)
            {
                foreach (var a in mine)
                {
                    if (!_lastSentStatus.TryGetValue(a.Id, out var before) || before == a.Status) continue;
                    if (a.Status == AssignmentStatus.Done)
                    {
                        PlatformServices.Notify($"{a.ToName} finished a task", a.Title);
                        ShowToast($"{BoardState.FirstName(a.ToName)} finished “{a.Title}”", "I.Check");
                    }
                    else if (a.Status == AssignmentStatus.Declined)
                    {
                        PlatformServices.Notify($"{a.ToName} declined a task", a.Title);
                        ShowToast($"{BoardState.FirstName(a.ToName)} declined “{a.Title}”", "I.Close");
                    }
                }
            }
            _lastSentStatus.Clear();
            foreach (var a in mine) _lastSentStatus[a.Id] = a.Status;
            _sentStatusPrimed = true;

            _s.SentItems.Clear();
            foreach (var a in mine) _s.SentItems.Add(a);
        }

        // ═══ team: create / join / manage ═══════════════════════════════

        private async Task<string> PickFolderAsync(string title)
        {
            bool wasTop = Topmost;
            Topmost = false; // keep the dialog from hiding behind us
            try
            {
                var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
                return picked.FirstOrDefault()?.TryGetLocalPath();
            }
            catch { return null; }
            finally { Topmost = wasTop; }
        }

        private async void CreateTeam_Click(object sender, RoutedEventArgs e)
        {
            if (await CreateTeamAsync(NewTeamName.Text)) NewTeamName.Text = "";
        }

        private void NewTeamName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { CreateTeam_Click(sender, e); e.Handled = true; }
        }

        /// <summary>Creates the team folder (in OneDrive/Google Drive/Dropbox when we find one) and opens the invite panel.</summary>
        internal async Task<bool> CreateTeamAsync(string name, string parentOverride = null)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) { ShowToast("Type a team name first", "I.Info"); return false; }

            string parent = parentOverride ?? _s.CreateLocation?.path
                ?? await PickFolderAsync("Choose where to keep the team folder — somewhere your team can reach, like OneDrive, Google Drive or Dropbox");
            if (parent == null) return false;

            string folder = TeamService.IsTeamFolder(parent) ? parent : Path.Combine(parent, SafeFileName(name) + " (Perchy)");
            try
            {
                _s.Team = TeamService.IsTeamFolder(folder)
                    ? TeamService.Open(folder)
                    : await Task.Run(() => TeamService.Create(folder, name, Settings.UserId));
            }
            catch (Exception ex)
            {
                ShowToast("Couldn't create the team there: " + ex.Message, "I.Warn");
                return false;
            }
            Settings.TeamFolder = folder;
            SaveSettings();
            await StartTeamAsync();
            CloseOverlays();
            ShowOverlay(TeamOverlay);
            ShowToast("Team created! Now invite your people.", "I.People");
            return true;
        }

        private async void JoinTeam_Click(object sender, RoutedEventArgs e)
        {
            string folder = await PickFolderAsync("Choose the team folder your manager shared with you");
            if (folder == null) return;
            if (!TeamService.IsTeamFolder(folder))
            {
                var child = SafeSubfolders(folder).FirstOrDefault(TeamService.IsTeamFolder);
                if (child == null) { ShowToast("That folder isn't a Perchy team. Ask your manager which folder to pick.", "I.Info"); return; }
                folder = child;
            }
            if (await JoinFolderAsync(folder)) FinishWelcome();
        }

        private async void JoinFound_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is FoundTeam t && await JoinFolderAsync(t.Folder)) FinishWelcome();
        }

        private async void JoinByCode_Click(object sender, RoutedEventArgs e)
        {
            if (await JoinFromInputAsync(JoinCodeBox.Text)) JoinCodeBox.Text = "";
        }

        private void JoinCodeBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { JoinByCode_Click(sender, e); e.Handled = true; }
        }

        internal async Task<bool> JoinFolderAsync(string folder)
        {
            var team = TeamService.Open(folder);
            if (team == null) { ShowToast("Can't open that team folder.", "I.Warn"); return false; }
            _s.Team = team;
            Settings.TeamFolder = folder;
            Settings.PendingTeamCode = null;
            Settings.PendingShareLink = null;
            _pendingTimer?.Stop();
            SaveSettings();
            await StartTeamAsync();
            CloseOverlays();
            ShowToast("You joined " + _s.TeamName + "! Tasks from your manager will appear here.", "I.People");
            return true;
        }

        /// <summary>Finds the team with this invite code among the team folders synced to this machine.</summary>
        internal async Task<bool> JoinByCodeAsync(string code)
        {
            string id = TeamService.NormalizeCode(code);
            if (id.Length != 8) { ShowToast("Invite codes have 8 letters and numbers, like K7Q2-9XMA.", "I.Info"); return false; }
            ShowToast("Looking for your team…", "I.Search");
            var match = _s.FoundTeams.FirstOrDefault(t => t.TeamId == id);
            if (match == null)
            {
                var all = await Task.Run(() => TeamService.FindTeams());
                match = all.FirstOrDefault(t => t.TeamId == id);
            }
            if (match == null)
            {
                // the folder hasn't synced here yet: remember the code and keep looking
                Settings.PendingTeamCode = id;
                SaveSettings();
                StartPendingWatch();
                _s.Refresh();
                ShowToast("Got it. Perchy will join your team as soon as the shared folder arrives on this " + PlatformServices.MachineText + ".", "I.People");
                return true;
            }
            return await JoinFolderAsync(match.Folder);
        }

        // ── joining from a pasted or copied invite ─────────────────────

        /// <summary>Replaced in tests, so they don't open a real browser.</summary>
        internal Action<string> OpenLink = PlatformServices.OpenUrl;
        private string _inviteCode, _inviteLink, _inviteFolderId;

        /// <summary>Remembers a whole invite and returns its code; anything else comes back unchanged.</summary>
        private string ReadInvite(string text)
        {
            string code = InviteText.FindCode(text);
            if (code == null) return text;
            _inviteCode = TeamService.NormalizeCode(code);
            _inviteLink = InviteText.FindShareLink(text);
            _inviteFolderId = InviteText.FindDropboxFolder(text);
            return code;
        }

        /// <summary>Joins with a code or a whole invite. If the folder isn't here yet, opens its drive page.</summary>
        internal async Task<bool> JoinFromInputAsync(string input)
        {
            string code = ReadInvite(input);
            if (!await JoinByCodeAsync(code)) return false;
            string id = TeamService.NormalizeCode(code);
            if (_s.Team != null || id != _inviteCode) return true;
            if (_inviteLink != null)
            {
                Settings.PendingShareLink = _inviteLink;
                SaveSettings();
                _s.Refresh();
            }
            // not awaited: signing in happens in the browser and can take a while
            if (_inviteFolderId != null && DropboxClient.IsConfigured) DropboxTask = AddFromDropboxAsync(_inviteFolderId, _inviteLink);
            else if (_inviteLink != null) OpenShare(_inviteLink);
            return true;
        }

        private void OpenShare(string link)
        {
            OpenLink(link);
            ShowToast("Add the shared folder to your drive on the page that just opened. Perchy joins by itself.", "I.People");
        }

        // ── one-click with Dropbox ─────────────────────────────────────

        private DropboxClient _dropbox;
        private DropboxClient Dropbox => _dropbox ??= new DropboxClient(url => OpenLink(url));
        /// <summary>The Dropbox work in progress, if any.</summary>
        internal Task DropboxTask;

        private async Task AddFromDropboxAsync(string folderId, string fallbackLink)
        {
            try
            {
                ShowToast("Sign in to Dropbox in your browser, and Perchy adds the team folder for you.", "I.People");
                await Dropbox.MountAsync(folderId);
                ShowToast("Team folder added to your Dropbox. Perchy joins as soon as it syncs.", "I.People");
                await CheckPendingAsync();
            }
            catch (Exception ex)
            {
                ShowToast(ex is DropboxException ? ex.Message : "Couldn't reach Dropbox. Check your connection.", "I.Warn");
                if (fallbackLink != null) OpenLink(fallbackLink);
            }
        }

        /// <summary>"/Folder" as the Dropbox API names it, or null when it isn't inside Dropbox.</summary>
        internal static string PathInDropbox(string folder, IEnumerable<string> roots)
        {
            foreach (var root in roots)
            {
                string prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return "/" + folder.Substring(prefix.Length).Replace(Path.DirectorySeparatorChar, '/').TrimEnd('/');
            }
            return null;
        }

        /// <summary>Replaced in tests, which have no real Dropbox folder.</summary>
        internal Func<IEnumerable<string>> DropboxRoots = () => TeamService.CloudRoots().Where(r => r.label == "Dropbox").Select(r => r.path);

        private void DropboxAdd_Click(object sender, RoutedEventArgs e) => DropboxTask = AddWithDropboxAsync(DropboxEmail.Text);

        private async Task AddWithDropboxAsync(string email)
        {
            email = (email ?? "").Trim();
            if (email.IndexOf('@') < 1) { ShowToast("Type your teammate's Dropbox email first", "I.Info"); return; }
            if (_s.Team == null || !_s.IsManager) return;
            var team = _s.Team;
            string path = PathInDropbox(_s.TeamFolder, DropboxRoots());
            if (path == null) { ShowToast("This team folder isn't inside your Dropbox.", "I.Info"); return; }
            try
            {
                ShowToast("Sharing with " + email + "…", "I.People");
                string id = await Dropbox.InviteAsync(path, email);
                var info = team.LoadTeam() ?? _s.TeamInfo;
                info.DropboxFolderId = id;
                team.SaveTeam(info);
                _s.TeamInfo.DropboxFolderId = id;
                DropboxEmail.Text = "";
                ShowToast("Added " + email + ". Now copy the invite and send it to them.", "I.Check");
            }
            catch (Exception ex)
            {
                ShowToast(ex is DropboxException ? ex.Message : "Couldn't reach Dropbox. Check your connection.", "I.Warn");
            }
        }

        /// <summary>On the join screen only: if a Perchy invite was copied, fill in its code.</summary>
        internal async Task FillFromClipboardAsync()
        {
            try
            {
                if (Clipboard == null || !WelcomeOverlay.IsVisible || !WelcomeStepJoin.IsVisible) return;
                string text = await Clipboard.TryGetTextAsync();
                if (InviteText.FindCode(text) == null) return;
                WelcomeCode.Text = ReadInvite(text);
                ShowToast("Found your invite. Click Join team.", "I.People");
            }
            catch { }
        }

        /// <summary>A whole invite pasted into a code box becomes just the code.</summary>
        private async void Code_Pasting(object sender, RoutedEventArgs e)
        {
            if (sender is not TextBox box || Clipboard == null) return;
            e.Handled = true; // decide after reading the clipboard
            try
            {
                string text = await Clipboard.TryGetTextAsync();
                if (!string.IsNullOrEmpty(text)) box.Text = ReadInvite(text).Trim();
                box.CaretIndex = box.Text?.Length ?? 0;
            }
            catch { }
        }

        private void OpenShare_Click(object sender, RoutedEventArgs e)
        {
            if (InviteText.IsDriveLink(Settings.PendingShareLink)) OpenLink(Settings.PendingShareLink);
        }

        private DispatcherTimer _pendingTimer;
        private bool _pendingBusy;

        /// <summary>Checks every 15 seconds whether the team folder for the pending invite code has synced here.</summary>
        private void StartPendingWatch()
        {
            if (_pendingTimer == null)
            {
                _pendingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
                _pendingTimer.Tick += async (s, e) => await CheckPendingAsync();
            }
            _pendingTimer.Start();
        }

        internal async Task CheckPendingAsync()
        {
            string id = Settings.PendingTeamCode;
            if (_s.Team != null || string.IsNullOrEmpty(id)) { _pendingTimer?.Stop(); return; }
            if (_pendingBusy) return;
            _pendingBusy = true;
            try
            {
                var all = await Task.Run(() => { try { return TeamService.FindTeams(); } catch { return new List<FoundTeam>(); } });
                var match = all.FirstOrDefault(t => t.TeamId == id);
                if (match != null && Settings.PendingTeamCode == id) await JoinFolderAsync(match.Folder);
            }
            finally { _pendingBusy = false; }
        }

        private void StopWaiting_Click(object sender, RoutedEventArgs e)
        {
            Settings.PendingTeamCode = null;
            Settings.PendingShareLink = null;
            _pendingTimer?.Stop();
            SaveSettings();
            _s.Refresh();
        }

        private async Task RefreshFoundTeamsAsync()
        {
            string machine = PlatformServices.MachineText;
            _s.JoinHelpText = await Task.Run(() => { try { return TeamService.JoinHelp(machine); } catch { return ""; } });
            _s.WaitingHelpText = await Task.Run(() => { try { return TeamService.WaitingHelp(machine); } catch { return ""; } });
            _s.Refresh();
            var found = await Task.Run(() => { try { return TeamService.FindTeams(); } catch { return new List<FoundTeam>(); } });
            _s.FoundTeams.Clear();
            if (_s.Team != null) return;
            foreach (var t in found) _s.FoundTeams.Add(t);
        }

        /// <summary>The whole invite, ready to paste into a chat or email.</summary>
        internal string InviteMessage()
        {
            SaveShareLink();
            string folderName = Path.GetFileName(_s.TeamFolder.TrimEnd(Path.DirectorySeparatorChar));
            string drive = string.IsNullOrEmpty(_s.TeamDrive) ? null : _s.TeamDrive.Replace(" (work)", "");
            string nl = Environment.NewLine;
            string step1 = string.IsNullOrWhiteSpace(_s.ShareLink)
                ? "1. I've shared the folder “" + folderName + "” with you" + (drive != null ? " in " + drive : "") + ". " +
                  Capital(TeamService.AddFolderStep(drive)) + "."
                : "1. Open this link, then " + TeamService.AddFolderStep(drive) + ":" + nl + "   " + _s.ShareLink.Trim();
            return
                "Join my team “" + _s.TeamName + "” on Perchy so I can send you tasks." + nl + nl +
                step1 + nl +
                "2. Install Perchy: https://github.com/C33NIE/Perchy/releases/latest" + nl +
                "3. Copy this whole message, then in Perchy choose “My team uses it” and click Join team." + nl +
                "   Or go to Settings → Join your team and enter: " + _s.InviteCode + nl + nl +
                (string.IsNullOrEmpty(_s.TeamInfo?.DropboxFolderId) ? "" :
                    "Perchy can add the folder for you: sign in with the Dropbox account I added when it asks." + nl +
                    "Dropbox folder: " + _s.TeamInfo.DropboxFolderId + nl + nl) +
                "That's it. Perchy joins the team by itself once the folder has synced. " +
                "If it doesn't, choose “Find the team folder myself” and pick the folder." + nl;
        }

        private async void CopyInvite_Click(object sender, RoutedEventArgs e)
        {
            string message = InviteMessage();
            try
            {
                await Clipboard.SetTextAsync(message);
                ShowToast("Invite copied — paste it into an email or chat", "I.Copy");
            }
            catch { ShowToast("Couldn't copy — the code is " + _s.InviteCode, "I.Info"); }
        }

        private void LeaveTeam_Click(object sender, RoutedEventArgs e)
        {
            Confirm("Leave " + _s.TeamName + "?", "You'll stop receiving tasks from this team. Tasks already on your board stay.", "Leave team", () =>
            {
                var team = _s.Team;
                string id = Settings.UserId;
                Task.Run(() => team?.RemoveMember(id));
                Settings.TeamFolder = null;
                SaveSettings();
                StopTeam();
                ShowToast("You left the team", "I.People");
            });
        }

        private static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1);

        /// <summary>Saves the share link a manager pasted, so it goes into every invite (for all managers).</summary>
        private void SaveShareLink()
        {
            if (_s.Team == null || !_s.IsManager || ShareLinkBox == null) return;
            string link = (ShareLinkBox.Text ?? "").Trim();
            if (link == (_s.TeamInfo?.ShareLink ?? "")) return;
            try
            {
                var info = _s.Team.LoadTeam() ?? _s.TeamInfo;
                info.ShareLink = link;
                _s.Team.SaveTeam(info);
                _s.TeamInfo.ShareLink = link;
            }
            catch { }
        }

        private void ShareLinkBox_LostFocus(object sender, RoutedEventArgs e) => SaveShareLink();

        private void ShareLinkBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { SaveShareLink(); ShowToast("Link saved, it'll go in your invites", "I.Check"); e.Handled = true; }
        }

        private void OpenTeam_Click(object sender, RoutedEventArgs e)
        {
            CloseOverlays();
            ShareLinkBox.Text = _s.ShareLink;
            _ = SyncTeamAsync();
            ShowOverlay(TeamOverlay);
        }

        private void AssignToMember_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is TeamMember m)
            {
                CloseOverlays();
                OpenEditorForNew(m.Id);
            }
        }

        private void MemberMore_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.DataContext is TeamMember m) || !(sender is Control c)) return;
            var menu = new MenuFlyout();
            menu.Items.Add(MenuItemFor(m.ManagerToggleText, () => ToggleManager(m)));
            menu.ShowAt(c);
        }

        private void ToggleManager(TeamMember m)
        {
            if (!_s.IsManager) return;
            bool makeManager = !m.IsManager;
            string id = m.Id;
            RunTeamWrite(t =>
            {
                var info = t.LoadTeam() ?? new TeamInfo();
                info.ManagerIds.RemoveAll(x => x == id);
                if (makeManager) info.ManagerIds.Add(id);
                t.SaveTeam(info);
            }, then: () => _ = SyncTeamAsync());
            ShowToast(makeManager ? $"{BoardState.FirstName(m.Name)} is now a manager" : $"{BoardState.FirstName(m.Name)} is no longer a manager", "I.People");
        }

        private void OpenTeamFolder_Click(object sender, RoutedEventArgs e) => PlatformServices.RevealFolder(_s.TeamFolder);

        // ═══ settings ═══════════════════════════════════════════════════

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            CloseOverlays();
            SettingsName.Text = Settings.UserName;
            TopmostSwitch.IsChecked = Topmost;
            FadeSwitch.IsChecked = Settings.FadeWhenBusy;
            Settings.StartWithWindows = PlatformServices.IsStartupEnabled();
            StartupSwitch.IsChecked = Settings.StartWithWindows;
            double o = Settings.WindowOpacity;
            (o > 0.97 ? OpacitySolid : o > 0.87 ? OpacitySoft : OpacityGlass).IsChecked = true;
            ShowOverlay(SettingsOverlay);
            if (_s.Team == null) _ = RefreshFoundTeamsAsync();
        }

        private void SettingsName_LostFocus(object sender, RoutedEventArgs e) => SaveSettingsName();

        private void SaveSettingsName()
        {
            string name = (SettingsName.Text ?? "").Trim();
            if (name.Length == 0 || name == Settings.UserName) return;
            Settings.UserName = name;
            SaveSettings();
            SendHeartbeat();
            _s.Refresh();
        }

        private void ThemeChoice_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is ThemeChoice c) ApplyTheme(c.Theme.Name, toast: false);
        }

        private void NextTheme_Click(object sender, RoutedEventArgs e)
        {
            var list = ThemeManager.Themes;
            int i = list.ToList().FindIndex(t => t.Name == ThemeManager.Current?.Name);
            ApplyTheme(list[(i + 1) % list.Count].Name, toast: true);
        }

        internal void ApplyTheme(string name, bool toast)
        {
            ThemeManager.Apply(name);
            ApplyLookClasses();
            Settings.Theme = name;
            SaveSettings();
            _s.BuildThemeChoices();
            QuickAddFocusChanged();
            _s.Refresh();
            if (toast) ShowToast("Theme: " + name, "I.Palette");
        }

        private void TopmostSwitch_Click(object sender, RoutedEventArgs e) => SetTopmost(TopmostSwitch.IsChecked == true);

        private void StartupSwitch_Click(object sender, RoutedEventArgs e)
        {
            Settings.StartWithWindows = StartupSwitch.IsChecked == true;
            PlatformServices.SetStartup(Settings.StartWithWindows);
            SaveSettings();
        }

        private void Opacity_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Control c && double.TryParse(c.Tag as string, NumberStyles.Float, CultureInfo.InvariantCulture, out double o))
            {
                if (!_faded) Opacity = o;
                Settings.WindowOpacity = o;
                SaveSettings();
            }
        }

        // ═══ welcome ════════════════════════════════════════════════════

        private void WelcomeName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { WelcomeDone_Click(sender, e); e.Handled = true; }
        }

        private void WelcomeDone_Click(object sender, RoutedEventArgs e)
        {
            string name = (WelcomeName.Text ?? "").Trim();
            if (name.Length == 0) { WelcomeName.Focus(); return; }
            Settings.UserName = name;
            SaveSettings();
            SendHeartbeat();
            _s.Refresh();
            if (_s.Team != null) FinishWelcome();
            else ShowWelcomeStep(WelcomeStepMode);
        }

        private void ShowWelcomeStep(Control step)
        {
            foreach (var el in new Control[] { WelcomeStepName, WelcomeStepMode, WelcomeStepJoin, WelcomeStepCreate })
                el.IsVisible = el == step;
        }

        private void WelcomeSolo_Click(object sender, RoutedEventArgs e) => FinishWelcome();

        private void WelcomeMember_Click(object sender, RoutedEventArgs e)
        {
            ShowWelcomeStep(WelcomeStepJoin);
            _ = RefreshFoundTeamsAsync();
            _ = FillFromClipboardAsync();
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
            if (await JoinFromInputAsync(WelcomeCode.Text)) FinishWelcome();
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
                ShowOverlay(TeamOverlay);
            }
        }

        private void WelcomeTeamName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { WelcomeCreate_Click(sender, e); e.Handled = true; }
        }

        internal void FinishWelcome(bool focusQuickAdd = true)
        {
            if (!WelcomeOverlay.IsVisible) return;
            WelcomeOverlay.IsVisible = false;
            _s.Refresh();
            if (_s.CurrentTasks.Count == 0 && _s.CompletedTasks.Count == 0)
            {
                _s.CurrentTasks.Add(new TaskItem { Title = "Drag a card to Doing when you start it", IsImportant = true });
                _s.CurrentTasks.Add(new TaskItem { Title = "Click a task to add a date, time or notes" });
                _s.CurrentTasks.Add(new TaskItem { Title = "Tick the circle when you finish a task", DueDate = DateTime.Today, IsDoing = true });
                SaveTasks();
            }
            if (focusQuickAdd) FocusLater(QuickAddBox);
        }

        // ═══ overlays, confirm, toast ═══════════════════════════════════

        private void ShowOverlay(Control overlay)
        {
            overlay.Opacity = 0;
            overlay.IsVisible = true;
            Dispatcher.UIThread.Post(() => overlay.Opacity = 1, DispatcherPriority.Background);
        }

        private bool AnyOverlayOpen() =>
            EditorOverlay.IsVisible || SettingsOverlay.IsVisible || TeamOverlay.IsVisible || ConfirmOverlay.IsVisible;

        private void CloseOverlays()
        {
            if (SettingsOverlay.IsVisible) SaveSettingsName();
            EditorOverlay.IsVisible = false;
            SettingsOverlay.IsVisible = false;
            TeamOverlay.IsVisible = false;
            ConfirmOverlay.IsVisible = false;
        }

        private void CloseOverlays_Click(object sender, RoutedEventArgs e) => CloseOverlays();

        private void Scrim_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.Source == sender) CloseOverlays(); // only clicks on the dimmed area, not the sheet
        }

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
            ConfirmOverlay.IsVisible = false;
        }

        private Geometry Geo(string key) => this.TryFindResource(key, out var v) ? v as Geometry : null;

        internal void ShowToast(string text, string icon = "I.Check", bool showUndo = false)
        {
            ToastText.Text = text;
            ToastIcon.Data = Geo(icon) ?? Geo("I.Check");
            ToastUndo.IsVisible = showUndo;
            if (!showUndo) _undoTask = null;
            Toast.IsHitTestVisible = true;
            Toast.Opacity = 1;
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(showUndo ? 6 : 3.5);
            _toastTimer.Start();
        }

        private void HideToast()
        {
            _toastTimer.Stop();
            Toast.IsHitTestVisible = false;
            Toast.Opacity = 0;
        }

        // ═══ drag cards within and between columns ═══════════════════

        private TaskItem _pressTask;
        private Control _sourceCard;
        private Point _pressPoint, _grabOffset;
        private bool _isDragging;
        private Border _ghost, _insertionLine, _dropColumnBorder;
        private int _dropColumn = -1, _dropIndex;

        private static bool IsCard(Visual v) => v is Border b && (b.Tag as string) == "card" && b.DataContext is TaskItem;

        private Border[] Columns => new[] { TodoColumn, DoingColumn, DoneColumn };
        private ItemsControl ListFor(int col) => col == 0 ? TodoList : col == 1 ? DoingList : DoneList;
        private ScrollViewer ScrollFor(int col) => col == 0 ? TodoScroll : col == 1 ? DoingScroll : DoneScroll;
        private IList<TaskItem> ItemsFor(int col) => col == 0 ? _s.TodoTasks : col == 1 ? _s.DoingTasks : (IList<TaskItem>)_s.CompletedTasks;

        private void Card_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            _pressTask = null;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _pressTask = TaskOf(sender);
            _sourceCard = sender as Control;
            _pressPoint = e.GetPosition(this);
            e.Pointer.Capture(_sourceCard);
        }

        private void Card_PointerMoved(object sender, PointerEventArgs e)
        {
            if (_pressTask == null || sender != _sourceCard) return;
            var pos = e.GetPosition(this);
            if (!_isDragging)
            {
                if (Math.Abs(pos.X - _pressPoint.X) < 5 && Math.Abs(pos.Y - _pressPoint.Y) < 5) return;
                StartDrag(e);
            }
            var op = e.GetPosition(DragOverlay);
            Canvas.SetLeft(_ghost, op.X - _grabOffset.X);
            Canvas.SetTop(_ghost, op.Y - _grabOffset.Y);
            UpdateDropTarget(op);
        }

        private void StartDrag(PointerEventArgs e)
        {
            _isDragging = true;
            var card = _sourceCard;
            _grabOffset = e.GetPosition(card);
            var title = new TextBlock { Text = _pressTask.Title, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 18 };
            _ghost = new Border
            {
                Width = card.Bounds.Width, MinHeight = card.Bounds.Height,
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(36, 9, 10, 9),
                IsHitTestVisible = false, Opacity = 0.96, Child = title,
                BoxShadow = BoxShadows.Parse("0 10 28 0 #45000000"),
                RenderTransform = new RotateTransform(2.5),
            };
            _ghost.Bind(Border.BackgroundProperty, this.GetResourceObservable("CardBrush"));
            _ghost.Bind(Border.BorderBrushProperty, this.GetResourceObservable("AccentBrush"));
            DragOverlay.Children.Add(_ghost);
            card.Opacity = 0.3;
        }

        private void UpdateDropTarget(Point op)
        {
            int col = -1;
            Border colBorder = null;
            for (int i = 0; i < 3; i++)
            {
                var b = Columns[i];
                if (!b.IsVisible || b.Bounds.Width < 1) continue;
                var tl = b.TranslatePoint(new Point(0, 0), DragOverlay);
                if (tl.HasValue && new Rect(tl.Value, b.Bounds.Size).Contains(op)) { col = i; colBorder = b; break; }
            }
            if (_dropColumnBorder != colBorder)
            {
                _dropColumnBorder?.Classes.Remove("drop");
                colBorder?.Classes.Add("drop");
                _dropColumnBorder = colBorder;
            }
            _dropColumn = col;
            if (col < 0) { HideInsertionLine(); return; }

            // scroll the column when near its top or bottom edge
            var sv = ScrollFor(col);
            var st = sv.TranslatePoint(new Point(0, 0), DragOverlay) ?? new Point();
            if (op.Y < st.Y + 22) sv.Offset = new Vector(0, Math.Max(0, sv.Offset.Y - 8));
            else if (op.Y > st.Y + sv.Bounds.Height - 22) sv.Offset = new Vector(0, sv.Offset.Y + 8);

            var list = ListFor(col);
            int index = 0;
            Control lineRef = null;
            bool above = true;
            foreach (var item in ItemsFor(col))
            {
                if (item == _pressTask) continue;
                if (!(list.ContainerFromItem(item) is Control c)) continue;
                var p = c.TranslatePoint(new Point(0, 0), DragOverlay) ?? new Point();
                if (op.Y < p.Y + c.Bounds.Height / 2) { lineRef = c; above = true; break; }
                index++;
                lineRef = c; above = false;
            }
            _dropIndex = index;
            if (lineRef != null) ShowInsertionLine(lineRef, above); else HideInsertionLine();
        }

        private void Card_PointerReleased(object sender, PointerReleasedEventArgs e)
        {
            var task = TaskOf(sender);
            var pressed = _pressTask;
            bool dragged = _isDragging;
            int col = _dropColumn, index = _dropIndex;
            e.Pointer.Capture(null);
            CleanupDrag();
            if (pressed == null || task != pressed) return;
            e.Handled = true;
            if (dragged)
            {
                if (col >= 0) MoveTask(pressed, col, index);
                return;
            }
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            if (task.IsNew) { task.IsNew = false; SaveTasks(); }
            OpenEditorForTask(task);
        }

        private void Card_CaptureLost(object sender, PointerCaptureLostEventArgs e) => CleanupDrag();

        private void ShowInsertionLine(Control card, bool above)
        {
            if (_insertionLine == null)
            {
                _insertionLine = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), IsHitTestVisible = false };
                _insertionLine.Bind(Border.BackgroundProperty, this.GetResourceObservable("AccentBrush"));
                DragOverlay.Children.Insert(0, _insertionLine);
            }
            var p = card.TranslatePoint(new Point(0, 0), DragOverlay) ?? new Point();
            Canvas.SetLeft(_insertionLine, p.X);
            Canvas.SetTop(_insertionLine, above ? p.Y - 4.5 : p.Y + card.Bounds.Height - 1.5);
            _insertionLine.Width = card.Bounds.Width;
        }

        private void HideInsertionLine()
        {
            if (_insertionLine == null) return;
            DragOverlay.Children.Remove(_insertionLine);
            _insertionLine = null;
        }

        private void CleanupDrag()
        {
            if (_sourceCard != null) _sourceCard.Opacity = 1.0;
            if (_ghost != null) DragOverlay.Children.Remove(_ghost);
            _dropColumnBorder?.Classes.Remove("drop");
            HideInsertionLine();
            _ghost = null;
            _dropColumnBorder = null;
            _isDragging = false;
            _pressTask = null;
            _sourceCard = null;
            _dropColumn = -1;
        }

        // ═══ persistence ════════════════════════════════════════════════

        private void LoadTasks()
        {
            if (!File.Exists(_tasksPath)) return;
            var loaded = XmlStore.Load<List<TaskItem>>(_tasksPath);
            if (loaded == null)
            {
                try { File.Copy(_tasksPath, _tasksPath + ".unreadable-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak", true); } catch { }
                return;
            }
            foreach (var t in loaded)
            {
                t.Migrate();
                if (t.IsDone) _s.CompletedTasks.Add(t); else _s.CurrentTasks.Add(t);
            }
        }

        private void SaveTasks()
        {
            try { XmlStore.Save(_tasksPath, _s.CurrentTasks.Concat(_s.CompletedTasks).ToList()); }
            catch (Exception ex) { ShowToast("Couldn't save your tasks: " + ex.Message, "I.Warn"); }
        }

        private void SaveSettings()
        {
            try { XmlStore.Save(_settingsPath, Settings); } catch { }
        }

        public void SaveAll()
        {
            RememberBounds();
            SaveTasks();
            SaveSettings();
        }

        // ═══ helpers ════════════════════════════════════════════════════

        private static double Clamp(double v, double min, double max) => double.IsNaN(v) ? min : Math.Max(min, Math.Min(max, v));

        private static string SafeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '-');
            return s.Replace(':', '-').Replace('/', '-').Trim();
        }

        private static IEnumerable<string> SafeSubfolders(string folder)
        {
            try { return Directory.GetDirectories(folder); } catch { return Enumerable.Empty<string>(); }
        }

        private static void FocusLater(Control element)
        {
            Dispatcher.UIThread.Post(() =>
            {
                element.Focus();
                if (element is TextBox tb) tb.CaretIndex = (tb.Text ?? "").Length;
            }, DispatcherPriority.Input);
        }
    }
}
