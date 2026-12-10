using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using DesktopDisplayBoard.Models;
using Perchy;

/// <summary>
/// End-to-end check of Perchy with two people on one machine: a manager creates a team, an employee joins
/// with the invite code, gets an assigned task and completes it. Saves screenshots of each step.
/// Usage: dotnet run --project Perchy.Tests -- <output folder>
/// </summary>
static class P
{
    internal static string Out;
    internal static void Pump(int ms = 200)
    {
        var end = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < end) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }
    internal static void Wait(Task t)
    {
        var end = DateTime.Now.AddSeconds(30);
        while (!t.IsCompleted && DateTime.Now < end) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        if (t.IsFaulted) throw t.Exception;
        Pump(150);
    }
    internal static object Call(object o, string name, params object[] args)
    {
        var m = o.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .First(x => x.Name == name && x.GetParameters().Length == args.Length);
        return m.Invoke(o, args);
    }
    internal static T Get<T>(object o, string field) => (T)o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o);
    internal static T Ctl<T>(Window w, string name) where T : Control => w.FindControl<T>(name);
    internal static void Snap(Window w, string name)
    {
        Pump(400);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = w.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Out, name + ".png"));
        if (Environment.GetEnvironmentVariable("PERCHY_HIRES") == "1" && w.Content is Control root)
        {
            // 2x picture of the window contents (for the website / video)
            var size = new PixelSize((int)(root.Bounds.Width * 2), (int)(root.Bounds.Height * 2));
            using var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(size, new Vector(192, 192));
            rtb.Render(root);
            rtb.Save(Path.Combine(Out, name + "@2x.png"));
        }
        Console.WriteLine("  snap " + name);
    }
    internal static MainWindow Open(string dir)
    {
        Environment.SetEnvironmentVariable("DDB_DATA_DIR", dir);
        var w = new MainWindow();
        w.Show();
        Pump(600);
        return w;
    }

    [STAThread]
    static int Main(string[] args)
    {
        Out = args[0];
        string root = Path.Combine(Out, "run");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        string teamRoot = Path.Combine(root, "SharedDrive");
        Directory.CreateDirectory(teamRoot);
        Environment.SetEnvironmentVariable("DDB_TEAM_SEARCH", teamRoot);
        Environment.SetEnvironmentVariable("PERCHY_NO_NOTIFY", "1");

        AppBuilder.Configure<App>().UseSkia().WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        if (args.Length > 1 && args[1] == "--video") return VideoShots.Run(Out, root, teamRoot);
        if (args.Length > 1 && args[1] == "--join") return JoinTests.Run(root, teamRoot);

        // ── manager ──
        var boss = Open(Path.Combine(root, "boss"));
        Snap(boss, "m01_welcome");
        Ctl<TextBox>(boss, "WelcomeName").Text = "Sarah Khan";
        Call(boss, "WelcomeDone_Click", null, null); Pump();
        Snap(boss, "m02_mode");
        Call(boss, "WelcomeManager_Click", null, null); Pump();
        Wait((Task<bool>)Call(boss, "CreateTeamAsync", "Acme Marketing", teamRoot));
        Call(boss, "FinishWelcome", false); Pump();
        var bs = Get<BoardState>(boss, "_s");
        string code = bs.InviteCode;
        Console.WriteLine("team=" + bs.TeamName + " code=" + code + " manager=" + bs.IsManager);
        Snap(boss, "m03_team_invite");
        Call(boss, "CloseOverlays"); Pump();
        Snap(boss, "m04_board");

        // ── employee joins with a sloppy code ──
        var emp = Open(Path.Combine(root, "emp"));
        Ctl<TextBox>(emp, "WelcomeName").Text = "Ali Raza";
        Call(emp, "WelcomeDone_Click", null, null);
        string notYet = Path.Combine(root, "NotSyncedYet"); Directory.CreateDirectory(notYet);
        Environment.SetEnvironmentVariable("DDB_TEAM_SEARCH", notYet);
        Call(emp, "WelcomeMember_Click", null, null); Pump();
        Snap(emp, "e01_join");
        // the shared folder hasn't synced to Ali's PC yet: Perchy should wait, then join by itself
        var jt = (Task<bool>)Call(emp, "JoinByCodeAsync", code.ToLowerInvariant().Replace("-", " "));
        Wait(jt);
        Call(emp, "FinishWelcome", true); Pump();
        var es = Get<BoardState>(emp, "_s");
        bool waited = jt.Result && es.IsWaitingForTeam && !es.IsInTeam;
        Call(emp, "OpenSettings_Click", null, null); Pump(400);
        Snap(emp, "e01b_waiting");
        Call(emp, "CloseOverlays"); Pump();
        Environment.SetEnvironmentVariable("DDB_TEAM_SEARCH", teamRoot);   // the folder arrives
        Wait((Task)Call(emp, "CheckPendingAsync"));
        bool autoJoined = es.IsInTeam && !es.IsWaitingForTeam;
        Console.WriteLine("pending join: waited=" + waited + " autoJoined=" + autoJoined);
        Console.WriteLine("invite message:\n" + (string)Call(boss, "InviteMessage"));
        Console.WriteLine("emp joined=" + jt.Result + " inTeam=" + es.IsInTeam + " team=" + es.TeamName);

        // ── manager assigns from the quick-add bar ──
        Wait((Task)Call(boss, "SyncTeamAsync"));
        var ali = bs.Members.First(m => !m.IsMe);
        Console.WriteLine("boss sees members: " + string.Join(", ", bs.Members.Select(m => m.DisplayName)) + " canAssign=" + bs.CanAssign);
        Ctl<TextBox>(boss, "QuickAddBox").Text = "Send the invoice to Acme tomorrow";
        Call(boss, "SetQuickFor", ali.Id, ali.Name); Pump();
        Ctl<TextBox>(boss, "QuickAddBox").Focus(); Pump();
        Snap(boss, "m05_quick_assign");
        Call(boss, "AddFromQuickBox"); Pump(800);
        Console.WriteLine("boss sent=" + bs.SentItems.Count + " hint='" + bs.QuickAddHint + "'");

        // ── employee receives ──
        Wait((Task)Call(emp, "SyncTeamAsync"));
        foreach (var t in es.CurrentTasks) Console.WriteLine("  emp task: " + t.Title + " from=" + t.AssignedByName + " due=" + t.DueText + " new=" + t.IsNew);
        Snap(emp, "e02_received");
        var got = es.CurrentTasks.First(t => t.IsAssigned);
        Call(emp, "OpenEditorForTask", got); Pump();
        Snap(emp, "e03_editor");
        Call(emp, "CloseOverlays");

        // employee starts it: To do -> Doing, manager sees "Working on it"
        Call(emp, "MoveTask", got, 1, 0); Pump(300);
        Snap(emp, "e03b_doing");
        Thread.Sleep(200);
        Wait((Task)Call(boss, "SyncTeamAsync"));
        bool startedSeen = bs.SentDoing.Any(a => a.Title.StartsWith("Send the invoice"));
        Console.WriteLine("boss sees started: " + startedSeen + " (" + string.Join("; ", bs.SentItems.Select(a => a.StatusText)) + ")");
        Call(boss, "SentTab_Click", null, null); Pump();
        Snap(boss, "m05b_sent_started");
        Call(boss, "MineTab_Click", null, null);

        Call(emp, "CompleteTask", got, true); Pump(900);
        Console.WriteLine("emp completed: current=" + es.CurrentTasks.Count + " done=" + es.CompletedTasks.Count);

        // ── manager sees it done ──
        Thread.Sleep(300);
        Wait((Task)Call(boss, "SyncTeamAsync"));
        Console.WriteLine("boss sees: " + string.Join("; ", bs.SentItems.Select(a => a.Title + " -> " + a.StatusText)));
        Call(boss, "SentTab_Click", null, null); Pump();
        Snap(boss, "m06_sent_done");
        Call(boss, "MineTab_Click", null, null);

        // ── settings + themes ──
        Call(emp, "OpenSettings_Click", null, null); Pump();
        Snap(emp, "e04_settings");
        Call(emp, "CloseOverlays");
        es.CurrentTasks.Insert(0, new TaskItem { Title = "Overdue example", DueDate = DateTime.Today.AddDays(-1) });
        es.CurrentTasks.Insert(0, new TaskItem { Title = "Call the printer at 3pm", DueDate = DateTime.Today.AddHours(15), HasTime = true, IsImportant = true, Notes = "Ask about the proofs" });
        foreach (var th in new[] { "Daylight", "Ocean", "Lavender", "Retro", "Notebook", "Midnight" })
        {
            Call(emp, "ApplyTheme", th, false); Pump();
            Snap(emp, "t_" + th);
        }
        // a slim window stacks Now / Next / Done; Done folds open
        emp.Width = 400; Pump(500);
        Snap(emp, "n01_slim");
        bool foldedAtFirst = !es.DoneOpen;
        Call(emp, "ToggleDone"); Pump(300);
        Snap(emp, "n02_slim_done_open");
        Console.WriteLine("slim: wide=" + es.IsWide + " doneOpen=" + es.DoneOpen);
        bool narrowOk = !es.IsWide && foldedAtFirst && es.DoneOpen;
        Call(emp, "ToggleDone"); Pump(200);
        emp.Width = 760; Pump(400);
        Snap(emp, "n03_wide");

        bool ok = startedSeen && narrowOk && jt.Result && waited && autoJoined && got.AssignedByName == "Sarah Khan" && bs.SentItems.Any(a => a.Status == AssignmentStatus.Done);
        Console.WriteLine(ok ? "PASS" : "FAIL");
        return ok ? 0 : 1;
    }
}
