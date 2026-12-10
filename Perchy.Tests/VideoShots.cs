using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using DesktopDisplayBoard.Models;
using Perchy;

/// <summary>
/// Renders crisp 2x frames of real Perchy boards for the promo video (tools/make-video.py).
/// Usage: dotnet run --project Perchy.Tests -- &lt;folder&gt; --video
/// Each frame is a PNG plus a .json with where every card is (in frame pixels).
/// </summary>
static class VideoShots
{
    static string Dir;

    /// <summary>Draws the window at twice the size without changing its layout.</summary>
    static void MakeHiRes(Window w)
    {
        var content = (Control)w.Content;
        w.Content = null;
        w.Content = new LayoutTransformControl { LayoutTransform = new ScaleTransform(2, 2), Child = content };
        w.Width *= 2; w.Height *= 2;
        P.Pump(400);
    }

    static void Frame(Window w, string name, int pump = 250)
    {
        P.Pump(pump);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        P.Pump(30);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        w.CaptureRenderedFrame()?.Save(Path.Combine(Dir, name + ".png"));

        var cards = new Dictionary<string, double[]>();
        foreach (var b in w.GetVisualDescendants().OfType<Border>())
        {
            string title = (b.DataContext as TaskItem)?.Title ?? (b.DataContext as Assignment)?.Title;
            if (title == null || !(b.Classes.Contains("card") || b.Classes.Contains("nowcard")) || !b.IsEffectivelyVisible) continue;
            var tl = b.TranslatePoint(new Point(0, 0), w);
            var br = b.TranslatePoint(new Point(b.Bounds.Width, b.Bounds.Height), w);
            if (tl.HasValue && br.HasValue) cards[title] = new[] { tl.Value.X, tl.Value.Y, br.Value.X, br.Value.Y };
        }
        // a few fixed parts of the board the video points at
        var parts = new Dictionary<string, double[]>();
        void Part(string key, Control c)
        {
            if (c == null || !c.IsEffectivelyVisible) return;
            var a = c.TranslatePoint(new Point(0, 0), w); var z = c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), w);
            if (a.HasValue && z.HasValue) parts[key] = new[] { a.Value.X, a.Value.Y, z.Value.X, z.Value.Y };
        }
        Part("done", w.FindControl<Control>("DoneHeader"));
        Part("ring", w.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Arc>().FirstOrDefault(x => x.Classes.Contains("ring")));
        var quick = w.FindControl<Control>("QuickAddBorder");
        var q1 = quick.TranslatePoint(new Point(0, 0), w); var q2 = quick.TranslatePoint(new Point(quick.Bounds.Width, quick.Bounds.Height), w);
        File.WriteAllText(Path.Combine(Dir, name + ".json"), JsonSerializer.Serialize(new
        {
            width = w.Bounds.Width, height = w.Bounds.Height, cards, parts,
            quick = new[] { q1.Value.X, q1.Value.Y, q2.Value.X, q2.Value.Y },
        }));
        Console.WriteLine("  frame " + name);
    }

    static void Board(BoardState s, params TaskItem[] tasks)
    {
        s.CurrentTasks.Clear();
        s.CompletedTasks.Clear();
        foreach (var t in tasks) (t.IsDone ? s.CompletedTasks : s.CurrentTasks).Add(t);
    }

    public static int Run(string outDir, string root, string teamRoot)
    {
        // the app's font (Inter, SIL Open Font License) for the video titles
        var fonts = Path.Combine(outDir, "fonts");
        Directory.CreateDirectory(fonts);
        foreach (var uri in Avalonia.Platform.AssetLoader.GetAssets(new Uri("avares://Avalonia.Fonts.Inter/Assets"), null))
        {
            using var src = Avalonia.Platform.AssetLoader.Open(uri);
            using var dst = File.Create(Path.Combine(fonts, Path.GetFileName(uri.AbsolutePath)));
            src.CopyTo(dst);
        }

        Dir = Path.Combine(outDir, "frames");
        if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        Directory.CreateDirectory(Dir);

        // manager + employee in one team (same steps a real person takes)
        var boss = P.Open(Path.Combine(root, "vboss"));
        P.Ctl<TextBox>(boss, "WelcomeName").Text = "Sarah Khan";
        P.Call(boss, "WelcomeDone_Click", null, null);
        P.Call(boss, "WelcomeManager_Click", null, null);
        P.Wait((Task<bool>)P.Call(boss, "CreateTeamAsync", "Acme Studio", teamRoot));
        P.Call(boss, "FinishWelcome", false);
        P.Call(boss, "CloseOverlays");
        var bs = P.Get<BoardState>(boss, "_s");

        var emp = P.Open(Path.Combine(root, "vemp"));
        P.Ctl<TextBox>(emp, "WelcomeName").Text = "Ali Raza";
        P.Call(emp, "WelcomeDone_Click", null, null);
        P.Call(emp, "WelcomeMember_Click", null, null);
        P.Wait((Task<bool>)P.Call(emp, "JoinByCodeAsync", bs.InviteCode));
        P.Call(emp, "FinishWelcome", false);
        P.Call(emp, "CloseOverlays");
        var es = P.Get<BoardState>(emp, "_s");
        P.Call(emp, "HideToast"); P.Call(boss, "HideToast");

        var today = DateTime.Today;
        int toFriday = ((int)DayOfWeek.Friday - (int)today.DayOfWeek + 7) % 7; if (toFriday < 2) toFriday += 7;
        var report = new TaskItem { Title = "Send the Q3 report", DueDate = today, IsImportant = true };
        var newsletter = new TaskItem { Title = "Draft the December newsletter", IsDoing = true, Notes = "Lead with the new office photos" };
        Board(es,
            report,
            new TaskItem { Title = "Book flights for the offsite", DueDate = today.AddDays(toFriday) },
            new TaskItem { Title = "Review Maya's homepage design" },
            newsletter,
            new TaskItem { Title = "Plan the team lunch", DueDate = today.AddDays(1) },
            new TaskItem { Title = "Reply to the landlord", IsDone = true, CompletedAt = DateTime.Now.AddHours(-2) },
            new TaskItem { Title = "Renew the domain", IsDone = true, CompletedAt = DateTime.Now.AddHours(-5) });
        Board(bs,
            new TaskItem { Title = "Interview the new designer", DueDate = today.AddDays(1).AddHours(10), HasTime = true },
            new TaskItem { Title = "Approve the budget", IsImportant = true, DueDate = today.AddDays(1) },
            new TaskItem { Title = "Weekly update to the board", IsDoing = true },
            new TaskItem { Title = "Sign the studio lease", IsDone = true, CompletedAt = DateTime.Now.AddHours(-1) });
        P.Wait((Task)P.Call(boss, "SyncTeamAsync"));
        P.Wait((Task)P.Call(emp, "SyncTeamAsync"));
        P.Call(emp, "HideToast"); P.Call(boss, "HideToast");

        MakeHiRes(emp);
        MakeHiRes(boss);

        // 1. the board (slim, and wide)
        Frame(emp, "board");
        emp.Width = 1520; P.Pump(400);
        Frame(emp, "board_wide");
        emp.Width = 800; P.Pump(400);

        // 2. typing a task
        var box = P.Ctl<TextBox>(emp, "QuickAddBox");
        box.Focus();
        string typed = "Pick up the new laptop";
        for (int i = 0; i <= typed.Length; i++) { box.Text = typed.Substring(0, i); box.CaretIndex = i; Frame(emp, $"type_{i:00}", 60); }
        P.Call(emp, "AddFromQuickBox");
        emp.FocusManager?.ClearFocus();
        Frame(emp, "added", 400);

        // 3. To do -> Doing
        es.CurrentTasks.Remove(report);
        Frame(emp, "move1_base");
        P.Call(emp, "MoveTask", report, 1, 0); P.Call(emp, "HideToast");
        Frame(emp, "move1_after", 400);

        // 4. Doing -> Done
        es.CurrentTasks.Remove(newsletter);
        Frame(emp, "move2_base");
        P.Call(emp, "MoveTask", newsletter, 2, 0); P.Call(emp, "HideToast");
        Frame(emp, "move2_after", 400);

        // 5. manager sends a task to Ali
        var ali = bs.Members.First(m => !m.IsMe);
        var bbox = P.Ctl<TextBox>(boss, "QuickAddBox");
        P.Call(boss, "SetQuickFor", ali.Id, ali.Name);
        bbox.Focus();
        string task = "Prepare the client deck";
        for (int i = 0; i <= task.Length; i += 2) { bbox.Text = task.Substring(0, i); bbox.CaretIndex = i; Frame(boss, $"mtype_{i:00}", 60); }
        bbox.Text = task; Frame(boss, "mtype_full", 60);
        P.Call(boss, "AddFromQuickBox"); P.Call(boss, "HideToast");
        boss.FocusManager?.ClearFocus();
        P.Call(boss, "SentTab_Click", null, null);
        Frame(boss, "msent", 400);
        P.Wait((Task)P.Call(emp, "SyncTeamAsync"));
        Frame(emp, "received", 500);
        P.Call(emp, "HideToast");

        // panels for the README
        P.Call(boss, "OpenTeam_Click", null, null);
        Frame(boss, "panel_team", 400);
        P.Call(boss, "CloseOverlays");
        P.Call(emp, "OpenSettings_Click", null, null);
        Frame(emp, "panel_settings", 400);
        P.Call(emp, "CloseOverlays");

        // 6. themes
        foreach (var th in new[] { "Daylight", "Retro", "Notebook", "Forest", "Midnight" })
        {
            P.Call(emp, "ApplyTheme", th, false);
            P.Call(emp, "HideToast");
            Frame(emp, "theme_" + th, 300);
        }
        Console.WriteLine("frames done");
        return 0;
    }
}
