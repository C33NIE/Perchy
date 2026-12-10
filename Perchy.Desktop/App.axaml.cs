using System;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;

namespace Perchy
{
    public partial class App : Application
    {
        private Mutex _singleInstance;
        private Mutex _runningMarker; // lets the Windows installer see Perchy is open
        private TrayIcon _tray;
        private NativeMenuItem _trayTopmost;
        public MainWindow Board { get; private set; }

        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                _singleInstance = new Mutex(true, "Perchy.SingleInstance." + Math.Abs(PlatformServices.DataFolder.GetHashCode()), out bool first);
                if (!first)
                {
                    desktop.Shutdown();
                    return;
                }

                if (OperatingSystem.IsWindows()) _runningMarker = new Mutex(false, "DesktopDisplayBoard.Running");
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Board = new MainWindow();
                desktop.MainWindow = Board;
                desktop.ShutdownRequested += (s, e) => Board?.SaveAll(); // ⌘Q / log out
                Board.Show();
                SetupTray();
                PlatformServices.StartGlobalHotkey(() => Board?.ShowAndFocusQuickAdd());

                // macOS: clicking the Dock icon brings the board back
                if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
                    activatable.Activated += (s, e) => { if (e.Kind == ActivationKind.Reopen) Board?.ShowBoard(); };
            }
            base.OnFrameworkInitializationCompleted();
        }

        private void SetupTray()
        {
            try
            {
                bool mac = PlatformServices.IsMac;
                var icon = new WindowIcon(AssetLoader.Open(new Uri(mac ? "avares://Perchy/Assets/tray.png" : "avares://Perchy/Assets/logo.ico")));
                var menu = new NativeMenu();
                var show = new NativeMenuItem("Show Perchy");
                show.Click += (s, e) => Board.ShowBoard();
                var add = new NativeMenuItem("Add a task…");
                add.Click += (s, e) => Board.ShowAndFocusQuickAdd();
                _trayTopmost = new NativeMenuItem("Always on top") { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = Board.IsTopmostSetting };
                _trayTopmost.Click += (s, e) => Board.SetTopmost(!Board.IsTopmostSetting);
                var spot = new NativeMenuItem("Move to a free spot");
                spot.Click += (s, e) => { Board.ShowBoard(); Board.MoveToFreeSpot(); };
                var quit = new NativeMenuItem("Quit Perchy");
                quit.Click += (s, e) => Board.Quit();
                menu.Items.Add(show);
                menu.Items.Add(add);
                menu.Items.Add(_trayTopmost);
                menu.Items.Add(spot);
                menu.Items.Add(new NativeMenuItemSeparator());
                menu.Items.Add(quit);

                _tray = new TrayIcon { Icon = icon, ToolTipText = "Perchy", Menu = menu, IsVisible = true };
                if (mac) MacOSProperties.SetIsTemplateIcon(_tray, true);
                _tray.Clicked += (s, e) => Board.ToggleBoard(); // Windows/Linux left-click
                TrayIcon.SetIcons(this, new TrayIcons { _tray });
            }
            catch { /* no tray on this desktop — the window still works */ }
        }

        public void SyncTrayTopmost(bool on)
        {
            if (_trayTopmost != null) _trayTopmost.IsChecked = on;
        }

        public void RemoveTray()
        {
            if (_tray != null) _tray.IsVisible = false;
        }
    }
}
