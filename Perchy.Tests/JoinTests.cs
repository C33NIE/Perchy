using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DesktopDisplayBoard.Models;
using DesktopDisplayBoard.Services;
using Perchy;

/// <summary>
/// Case-by-case checks of inviting and joining a team: the invite message, the share link,
/// drive-specific help, and waiting for a team folder that hasn't synced yet (including restarts and the real timer).
/// Usage: dotnet run --project Perchy.Tests -- <output folder> --join
/// </summary>
static class JoinTests
{
    static int _pass, _fail;

    static void Check(string what, bool ok, string detail = null)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what + (ok || detail == null ? "" : "   → " + detail));
    }

    static BoardState S(MainWindow w) => P.Get<BoardState>(w, "_s");
    static AppSettings Settings(MainWindow w) => S(w).Settings;
    static DispatcherTimer PendingTimer(MainWindow w) => P.Get<DispatcherTimer>(w, "_pendingTimer");

    static MainWindow NewPerson(string root, string folder, string name, bool member)
    {
        var w = P.Open(Path.Combine(root, folder));
        P.Ctl<TextBox>(w, "WelcomeName").Text = name;
        P.Call(w, "WelcomeDone_Click", null, null); P.Pump();
        if (member) { P.Call(w, member ? "WelcomeMember_Click" : "WelcomeManager_Click", null, null); P.Pump(400); }
        return w;
    }

    /// <summary>Simulates quitting: stop its timers and hide it so it can't write anything later.</summary>
    static void Quit(MainWindow w)
    {
        PendingTimer(w)?.Stop();
        foreach (var f in new[] { "_syncTimer", "_heartbeatTimer", "_clockTimer" }) P.Get<DispatcherTimer>(w, f)?.Stop();
        w.Hide();
        P.Pump(100);
    }

    /// <summary>Runs the real event loop for a while, so timers tick like they do in the app.</summary>
    static void Loop(int ms)
    {
        using var cts = new System.Threading.CancellationTokenSource(ms);
        Dispatcher.UIThread.MainLoop(cts.Token);
    }

    static void Search(params string[] folders) => Environment.SetEnvironmentVariable("DDB_TEAM_SEARCH", string.Join(";", folders));

    /// <summary>Stands in for Dropbox's servers; records every call.</summary>
    sealed class FakeDropbox : System.Net.Http.HttpMessageHandler
    {
        public readonly List<(string route, string body)> Calls = new();
        public Func<string, (int status, string json)> Answer;
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage r, System.Threading.CancellationToken ct)
        {
            string route = r.RequestUri.AbsolutePath, body = await r.Content.ReadAsStringAsync();
            Calls.Add((route, body));
            var (status, json) = route == "/oauth2/token" ? (200, "{\"access_token\":\"t\",\"expires_in\":14400}") : Answer(route);
            return new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)status) { Content = new System.Net.Http.StringContent(json) };
        }
    }

    static void Field(MainWindow w, string name, object value) => typeof(MainWindow)
        .GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(w, value);

    /// <summary>A "browser" that approves (or refuses) the sign-in by calling Perchy back on localhost.</summary>
    static Action<string> Browser(List<string> opened, bool approve) => url =>
    {
        opened.Add(url);
        if (!url.Contains("/oauth2/authorize")) return;
        string state = url.Substring(url.IndexOf("&state=") + 7);
        string back = DropboxClient.RedirectUri + "?state=" + state + (approve ? "&code=abc" : "&error=access_denied");
        Task.Run(async () => { using var http = new System.Net.Http.HttpClient(); await http.GetStringAsync(back); });
    };

    static void DropboxOneClick(string root, string teamRoot, MainWindow boss, string empty, string code)
    {
        Console.WriteLine("dropbox one-click");
        var bs = S(boss);
        bs.TeamDrive = "Dropbox";
        Check("this build has an app key", DropboxClient.IsConfigured);
        Environment.SetEnvironmentVariable("PERCHY_DROPBOX_APP_KEY", "testkey");
        Check("on for a manager with a Dropbox team", bs.CanAddWithDropbox);

        var fake = new FakeDropbox { Answer = route => route.EndsWith("share_folder")
            ? (409, "{\"error_summary\":\"bad_path/already_shared/..\",\"error\":{\".tag\":\"bad_path\",\"bad_path\":{\".tag\":\"already_shared\",\"shared_folder_id\":\"84528192421\"}}}")
            : (200, "null") };
        var opened = new List<string>();
        Field(boss, "OpenLink", Browser(opened, true));
        Field(boss, "DropboxRoots", (Func<IEnumerable<string>>)(() => new[] { teamRoot }));
        Field(boss, "_dropbox", new DropboxClient(Browser(opened, true), fake));
        P.Call(boss, "OpenTeam_Click", null, null); P.Pump(300);
        P.Ctl<TextBox>(boss, "DropboxEmail").Text = " ali@example.com ";
        P.Call(boss, "DropboxAdd_Click", null, null);
        P.Wait(P.Get<Task>(boss, "DropboxTask"));
        Check("sign-in asks with PKCE", opened.Count == 1 && opened[0].Contains("code_challenge_method=S256") && opened[0].Contains("client_id=testkey"), string.Join(",", opened));
        Check("the code is exchanged with the verifier", fake.Calls[0].body.Contains("code=abc") && fake.Calls[0].body.Contains("code_verifier="), fake.Calls[0].body);
        Check("shares the folder by its Dropbox path", fake.Calls[1].body.Contains("\"/Acme Studio (Perchy)\""), fake.Calls[1].body);
        var add = fake.Calls[fake.Calls.Count - 1];
        Check("adds the teammate as an editor", add.route.EndsWith("add_folder_member") && add.body.Contains("ali@example.com") && add.body.Contains("editor") && add.body.Contains("84528192421"), add.body);
        P.Snap(boss, "j04_dropbox_add");
        P.Call(boss, "CloseOverlays"); P.Pump();
        string invite = (string)P.Call(boss, "InviteMessage");
        Check("invite carries the Dropbox folder", InviteText.FindDropboxFolder(invite) == "84528192421" && InviteText.FindCode(invite) == code, invite);

        // the teammate: paste, approve in the browser, the folder is mounted
        Search(empty);
        var gus = NewPerson(root, "gus", "Gus Poe", member: true);
        var seen = new List<string>();
        var mount = new FakeDropbox { Answer = _ => { Search(teamRoot); return (200, "{}"); } };
        Field(gus, "OpenLink", Browser(seen, true));
        Field(gus, "_dropbox", new DropboxClient(Browser(seen, true), mount));
        P.Wait((Task<bool>)P.Call(gus, "JoinFromInputAsync", invite));
        P.Wait(P.Get<Task>(gus, "DropboxTask"));
        Check("mounts the folder", mount.Calls.Exists(c => c.route.EndsWith("mount_folder") && c.body.Contains("84528192421")));
        Check("…and joins the team", S(gus).IsInTeam && S(gus).TeamName == "Acme Studio", S(gus).TeamName);
        Quit(gus);

        // refused sign-in falls back to the drive page
        Search(empty);
        var hal = NewPerson(root, "hal", "Hal Oak", member: true);
        var pages = new List<string>();
        var none = new FakeDropbox { Answer = _ => (200, "{}") };
        string link = "https://www.dropbox.com/scl/fo/abc";
        Field(hal, "OpenLink", Browser(pages, false));
        Field(hal, "_dropbox", new DropboxClient(Browser(pages, false), none));
        P.Wait((Task<bool>)P.Call(hal, "JoinFromInputAsync", invite + "\n" + link));
        P.Wait(P.Get<Task>(hal, "DropboxTask"));
        Check("a refused sign-in calls no Dropbox API", none.Calls.Count == 0);
        Check("…and opens the drive page instead", pages.Count == 2 && pages[1] == InviteText.FindShareLink(invite + "\n" + link) && S(hal).IsWaitingForTeam, string.Join(",", pages));
        Quit(hal);

        Environment.SetEnvironmentVariable("PERCHY_DROPBOX_APP_KEY", null);
        Search(teamRoot);
        bs.TeamDrive = "";
    }

    public static int Run(string root, string teamRoot)
    {
        string empty = Path.Combine(root, "EmptyDrive"); Directory.CreateDirectory(empty);

        int ticks = 0;
        var probe = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        probe.Tick += (_, _) => ticks++;
        probe.Start(); Loop(2600); probe.Stop();
        Check("timers tick in this test (" + ticks + " ticks)", ticks >= 3);

        // ── 1. drive wording ──────────────────────────────────────────
        Console.WriteLine("drive wording");
        Check("OneDrive step", TeamService.AddFolderStep("OneDrive").Contains("Add shortcut to My files"));
        Check("OneDrive (work) step", TeamService.AddFolderStep("OneDrive (work)").Contains("Add shortcut to My files"));
        Check("OneDrive - Contoso step", TeamService.AddFolderStep("OneDrive - Contoso").Contains("Add shortcut to My files"));
        Check("Google Drive step", TeamService.AddFolderStep("Google Drive").Contains("Add shortcut") && TeamService.AddFolderStep("Google Drive").Contains("My Drive"));
        Check("Dropbox step", TeamService.AddFolderStep("Dropbox").Contains("Dropbox"));
        Check("Box step", TeamService.AddFolderStep("Box").Contains("Box"));
        Check("unknown drive step", TeamService.AddFolderStep(null).Contains("syncs to your computer"));
        Check("network share step", TeamService.AddFolderStep("SharedDrive").Contains("syncs to your computer"));

        string none = TeamService.JoinHelp("PC", new string[0]);
        Check("no drive → install a drive app", none.Contains("install your team's drive app") && none.Contains("PC"), none);
        string one = TeamService.JoinHelp("Mac", new[] { "Google Drive", "Google shared drives" });
        Check("only Google Drive → only its step", one.Contains("My Drive") && !one.Contains("OneDrive") && !one.Contains("Dropbox"), one);
        string dupes = TeamService.JoinHelp("PC", new[] { "OneDrive", "OneDrive (work)", "OneDrive - Contoso" });
        Check("several OneDrives count as one", dupes.StartsWith("Before you join:") && dupes.Split("Add shortcut to My files").Length == 2, dupes);
        string two = TeamService.JoinHelp("PC", new[] { "OneDrive", "Dropbox" });
        Check("two drives → a step for each", two.Contains("OneDrive:") && two.Contains("Dropbox:"), two);
        string w1 = TeamService.WaitingHelp("PC", new[] { "Dropbox" });
        Check("waiting help is just the step left", w1.StartsWith("If you haven't yet:") && w1.Contains("Dropbox") && !w1.Contains("straight away"), w1);
        Check("waiting help with no drive says install one", TeamService.WaitingHelp("Mac", new string[0]).Contains("Install your team's drive app"));
        string here = TeamService.JoinHelp("PC");
        Check("this PC's real drives give some help", here.Length > 20, here);
        Console.WriteLine("        (this PC: " + here + ")");

        string fakeOne = Path.Combine(root, "FakeOneDrive"); Directory.CreateDirectory(Path.Combine(fakeOne, "Team (Perchy)"));
        string realOneDrive = Environment.GetEnvironmentVariable("OneDrive");
        Environment.SetEnvironmentVariable("OneDrive", fakeOne);
        Check("DriveOf finds a folder inside OneDrive", TeamService.DriveOf(Path.Combine(fakeOne, "Team (Perchy)"))?.StartsWith("OneDrive") == true,
              TeamService.DriveOf(Path.Combine(fakeOne, "Team (Perchy)")));
        Check("DriveOf ignores a look-alike sibling folder", TeamService.DriveOf(fakeOne + "Old\\x") == null);
        Check("DriveOf of nothing is null", TeamService.DriveOf(null) == null && TeamService.DriveOf("") == null);
        Environment.SetEnvironmentVariable("OneDrive", realOneDrive);

        // a team on a network drive is found, even three folders down
        string share = Path.Combine(root, "NetworkDrive");
        var onShare = TeamService.Create(Path.Combine(share, "Dept", "Teams", "Night Shift (Perchy)"), "Night Shift", "u1");
        Search();
        var hits = TeamService.FindTeams(null, new[] { share });
        Check("code search covers network drives", hits.Exists(f => f.Name == "Night Shift" && f.Where == "Network drive"));
        Check("…and only when the drive is there", !TeamService.FindTeams(null, new string[0]).Exists(f => f.Name == "Night Shift"));

        // a folder someone shared through Google Drive sits under the hidden shortcut folder
        string gdrive = Path.Combine(root, "GoogleMount");
        TeamService.Create(Path.Combine(gdrive, ".shortcut-targets-by-id", "1AbC", "Day Shift (Perchy)"), "Day Shift", "u2");
        var targets = TeamService.GoogleDriveFolders(gdrive).Select(f => f.path).Where(Directory.Exists).ToArray();
        Check("Google's shortcut folder is one of the places searched", targets.Length == 1 && targets[0].EndsWith(".shortcut-targets-by-id"));
        Check("a team shared through Google Drive is found there", TeamService.FindTeams(targets, new string[0]).Exists(f => f.Name == "Day Shift"));

        // ── 2. the manager's invite ───────────────────────────────────
        Console.WriteLine("invite");
        Search(teamRoot);
        var boss = P.Open(Path.Combine(root, "boss"));
        P.Ctl<TextBox>(boss, "WelcomeName").Text = "Sarah Khan";
        P.Call(boss, "WelcomeDone_Click", null, null);
        P.Call(boss, "WelcomeManager_Click", null, null);
        P.Wait((Task<bool>)P.Call(boss, "CreateTeamAsync", "Acme Studio", teamRoot));
        P.Call(boss, "FinishWelcome", false); P.Pump();
        var bs = S(boss);
        string code = bs.InviteCode;
        Check("team has an invite code", code?.Length == 9, code);

        string Msg() => (string)P.Call(boss, "InviteMessage");
        bs.TeamDrive = "";
        string m0 = Msg();
        Check("plain invite has the code, download link and auto-join line",
              m0.Contains(code) && m0.Contains("releases/latest") && m0.Contains("joins the team by itself"), m0);
        Check("plain invite names the folder", m0.Contains("“Acme Studio (Perchy)”") || m0.Contains("Acme Studio"), m0);
        Check("invite says what to do if it doesn't join by itself", m0.Contains("Find the team folder myself"), m0);
        Check("plain invite has no stray drive words", !m0.Contains(" in .") && !m0.Contains(".."), m0);

        bs.TeamDrive = "OneDrive (work)";
        string mo = Msg();
        Check("OneDrive (work) invite says OneDrive, not (work)", mo.Contains("in OneDrive") && !mo.Contains("(work)") && mo.Contains("Add shortcut to My files"), mo);
        bs.TeamDrive = "Google Drive";
        string mg = Msg();
        Check("Google Drive invite gives the Google step", mg.Contains("in Google Drive") && mg.Contains("Organize"), mg);
        Check("Google Drive invite starts the step with a capital", mg.Contains(". Open the shared folder in Google Drive"), mg);
        Check("share step in the panel names the drive", bs.ShareStepText.Contains("in Google Drive"), bs.ShareStepText);

        // share link: typed + Enter saves it to team.xml and puts it in the invite
        P.Call(boss, "OpenTeam_Click", null, null); P.Pump(300);
        var linkBox = P.Ctl<TextBox>(boss, "ShareLinkBox");
        Check("manager sees the share-link box", linkBox.IsEffectivelyVisible);
        string link = "https://drive.google.com/drive/folders/1AbCdEf";
        linkBox.Text = "  " + link + "  ";
        P.Call(boss, "ShareLinkBox_KeyDown", linkBox, new KeyEventArgs { Key = Key.Enter, RoutedEvent = InputElement.KeyDownEvent });
        P.Pump();
        var onDisk = XmlStore.Load<TeamInfo>(Path.Combine(bs.TeamFolder, "team.xml"));
        Check("Enter saves the link (trimmed) to the team folder", onDisk?.ShareLink == link, onDisk?.ShareLink);
        string ml = Msg();
        Check("invite with a link puts the link on its own line", ml.Contains("Open this link, then") && ml.Contains("\n   " + link), ml);
        P.Snap(boss, "j01_invite_panel_with_link");

        // leaving the box (lost focus) also saves; clearing it falls back to the plain wording
        linkBox.Text = "";
        P.Call(boss, "ShareLinkBox_LostFocus", linkBox, new RoutedEventArgs());
        onDisk = XmlStore.Load<TeamInfo>(Path.Combine(bs.TeamFolder, "team.xml"));
        Check("clearing the link saves it empty", string.IsNullOrEmpty(onDisk?.ShareLink));
        Check("invite without a link falls back", Msg().Contains("I've shared the folder"));
        linkBox.Text = link;
        P.Call(boss, "ShareLinkBox_LostFocus", linkBox, new RoutedEventArgs());
        P.Call(boss, "CloseOverlays"); P.Pump();

        // Copy invite also saves whatever is in the box
        P.Call(boss, "OpenTeam_Click", null, null); P.Pump();
        Check("reopening the team panel shows the saved link", linkBox.Text == link, linkBox.Text);
        P.Call(boss, "CloseOverlays"); P.Pump();

        // after a restart the link is still there
        Quit(boss);
        boss = P.Open(Path.Combine(root, "boss")); bs = S(boss);
        P.Call(boss, "OpenTeam_Click", null, null); P.Pump(300);
        Check("link survives a restart", P.Ctl<TextBox>(boss, "ShareLinkBox").Text == link, P.Ctl<TextBox>(boss, "ShareLinkBox").Text);
        Check("team drive is filled in on open (not a drive here → empty)", bs.TeamDrive == "", bs.TeamDrive);
        P.Call(boss, "CloseOverlays"); P.Pump();

        // ── pasted invite ─────────────────────────────────────────────
        Console.WriteLine("pasted invite");
        string driveLink = "https://www.dropbox.com/scl/fo/abc123?rlkey=x&dl=0";
        string pasted = "Join my team on Perchy.\n1. Open this link:\n   " + driveLink + "\n2. https://github.com/C33NIE/Perchy\n3. enter: ABCD-2345\n";
        Check("code is read from a whole invite", InviteText.FindCode(pasted) == "ABCD-2345", InviteText.FindCode(pasted));
        Check("drive link is read, not the download link", InviteText.FindShareLink(pasted) == driveLink, InviteText.FindShareLink(pasted));
        Check("other text is not an invite", InviteText.FindCode("please enter: ABCD-2345") == null && InviteText.FindCode("ABCD-2345") == null);
        foreach (var bad in new[] { "http://dropbox.com/x", "https://evil.example/x", "https://dropbox.com.evil.example/x", "https://dropbox.com@evil.example/x", "file:///c:/x" })
            Check("not opened: " + bad, !InviteText.IsDriveLink(bad));

        Search(empty);
        var dee = NewPerson(root, "dee", "Dee Ray", member: true);
        var opened = new List<string>();
        typeof(MainWindow).GetField("OpenLink", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SetValue(dee, (Action<string>)opened.Add);
        P.Wait((Task<bool>)P.Call(dee, "JoinFromInputAsync", pasted));
        Check("waits and opens the drive page once", S(dee).IsWaitingForTeam && opened.Count == 1 && opened[0] == driveLink, string.Join(",", opened));
        Check("…and keeps the link to open again", S(dee).HasPendingLink && Settings(dee).PendingShareLink == driveLink);
        P.Call(dee, "StopWaiting_Click", null, null);
        Check("stop waiting forgets the link", !S(dee).HasPendingLink && Settings(dee).PendingShareLink == null);
        Quit(dee);

        var fay = NewPerson(root, "fay", "Fay Lee", member: false);
        P.Wait(fay.Clipboard.SetTextAsync(Msg()));
        P.Call(fay, "WelcomeMember_Click", null, null); P.Pump(500);
        Check("a copied invite fills in the code", P.Ctl<TextBox>(fay, "WelcomeCode").Text == code, P.Ctl<TextBox>(fay, "WelcomeCode").Text);
        Quit(fay);

        DropboxOneClick(root, teamRoot, boss, empty, code);

        // ── choosing the drive for a new team ─────────────────────────
        Console.WriteLine("drive choice");
        var places = TeamService.CreateLocations(new[] { ("a", "OneDrive"), ("b", "OneDrive"), ("c", "Google shared drives"), ("d", "Dropbox") });
        Check("one place per drive, no shared drives", places.Count == 2 && places[0].path == "a" && places[1].path == "d");
        string od = Path.Combine(root, "PickOneDrive"), db = Path.Combine(root, "PickDropbox");
        Directory.CreateDirectory(od); Directory.CreateDirectory(db);
        var ivy = NewPerson(root, "ivy", "Ivy Moss", member: false);
        S(ivy).SetCreateLocations(new[] { (od, "OneDrive") });
        Check("no picker with one drive", !S(ivy).HasDriveChoice);
        S(ivy).SetCreateLocations(new[] { (od, "OneDrive"), (db, "Dropbox") });
        P.Call(ivy, "WelcomeManager_Click", null, null); P.Pump(300);
        Check("picker offers both, OneDrive first", S(ivy).HasDriveChoice && S(ivy).SelectedDrive.Label == "OneDrive");
        var combo = ivy.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
        combo.SelectedIndex = 1; P.Pump(200);
        Check("choosing Dropbox updates the note", S(ivy).CreateWhereText.Contains("your Dropbox"), S(ivy).CreateWhereText);
        P.Snap(ivy, "j05_drive_choice");
        P.Wait((Task<bool>)P.Call(ivy, "CreateTeamAsync", "Picked", null));
        Check("the team is created in Dropbox", Directory.Exists(Path.Combine(db, "Picked (Perchy)")) && !Directory.Exists(Path.Combine(od, "Picked (Perchy)")));
        Quit(ivy);

        // ── 3. bad codes ──────────────────────────────────────────────
        Console.WriteLine("bad codes");
        Search(empty);
        var ann = NewPerson(root, "ann", "Ann Lee", member: true);
        var an = S(ann);
        foreach (var bad in new[] { "", "   ", "abc", "K7Q2-9XMA-EXTRA" })
        {
            bool r = ((Task<bool>)P.Call(ann, "JoinByCodeAsync", bad)).Result;
            Check($"\"{bad}\" is rejected without waiting", !r && !an.IsWaitingForTeam);
        }
        Check("join help is filled in on the join screen", an.JoinHelpText.Length > 20, an.JoinHelpText);
        P.Snap(ann, "j02_join_screen");

        // ── 4. code before the folder has synced → waits ──────────────
        Console.WriteLine("waiting for the folder");
        var jt = (Task<bool>)P.Call(ann, "JoinByCodeAsync", code.ToLowerInvariant());
        P.Wait(jt);
        Check("unsynced code is accepted", jt.Result);
        Check("…and Perchy is waiting", an.IsWaitingForTeam && !an.IsInTeam);
        Check("…with the code saved in settings", Settings(ann).PendingTeamCode == TeamService.NormalizeCode(code), Settings(ann).PendingTeamCode);
        Check("…and the 15-second check running", PendingTimer(ann)?.IsEnabled == true && PendingTimer(ann).Interval == TimeSpan.FromSeconds(15));
        Check("waiting text shows the code nicely", an.WaitingText.Contains(code) && an.WaitingText.Contains("PC"), an.WaitingText);
        Check("waiting card help doesn't repeat \"enter the code\"", an.WaitingHelpText.Length > 10 && !an.WaitingHelpText.Contains("straight away"), an.WaitingHelpText);
        P.Wait((Task)P.Call(ann, "CheckPendingAsync"));
        Check("a check while the folder is still missing keeps waiting", an.IsWaitingForTeam && !an.IsInTeam);

        P.Call(ann, "FinishWelcome", true);
        P.Call(ann, "OpenSettings_Click", null, null); P.Pump(300);
        P.Ctl<TextBox>(ann, "JoinCodeBox").BringIntoView(); P.Pump(300);
        P.Snap(ann, "j03_settings_waiting");
        P.Call(ann, "CloseOverlays"); P.Pump();

        // restart while waiting → still waiting, check running again
        Quit(ann);
        ann = P.Open(Path.Combine(root, "ann")); an = S(ann);
        Check("after a restart it's still waiting", an.IsWaitingForTeam && !an.IsInTeam);
        Check("after a restart the check is running again", PendingTimer(ann)?.IsEnabled == true);

        // the folder arrives → the real timer joins (no manual call)
        Search(teamRoot);
        var t0 = DateTime.Now;
        while (!an.IsInTeam && (DateTime.Now - t0).TotalSeconds < 25) Loop(250);
        double secs = (DateTime.Now - t0).TotalSeconds;
        Check($"the timer joined by itself ({secs:0.0}s)", an.IsInTeam && an.TeamName == "Acme Studio", an.TeamName);
        Check("…stopped waiting", !an.IsWaitingForTeam && string.IsNullOrEmpty(Settings(ann).PendingTeamCode));
        Check("…and stopped the check", PendingTimer(ann)?.IsEnabled != true);
        P.Wait((Task)P.Call(boss, "SyncTeamAsync"));
        Check("the manager sees Ann in the team", bs.Members.Any(m => m.DisplayName.StartsWith("Ann")),
              string.Join(", ", bs.Members.Select(m => m.DisplayName)));
        Check("Ann doesn't see the share-link box (not a manager)", !P.Ctl<TextBox>(ann, "ShareLinkBox").IsVisible || !an.IsManager);

        // a stray pending code while in a team does nothing
        Settings(ann).PendingTeamCode = "ZZZZZZZZ";
        Check("in a team, a leftover code doesn't show as waiting", !an.IsWaitingForTeam);
        P.Wait((Task)P.Call(ann, "CheckPendingAsync"));
        Check("…and a check leaves the team alone", an.IsInTeam && an.TeamName == "Acme Studio");
        Settings(ann).PendingTeamCode = null;

        // leaving the team doesn't bring the waiting back
        P.Call(ann, "LeaveTeam_Click", null, null); P.Pump();
        P.Call(ann, "ConfirmOk_Click", null, null); P.Pump(300);
        Check("after leaving: not in a team and not waiting", !an.IsInTeam && !an.IsWaitingForTeam);

        // ── 5. stop waiting ───────────────────────────────────────────
        Console.WriteLine("stop waiting");
        Search(empty);
        var ben = NewPerson(root, "ben", "Ben Ito", member: true);
        var be = S(ben);
        P.Wait((Task<bool>)P.Call(ben, "JoinByCodeAsync", "QQQQ-QQQQ"));
        Check("a code that never arrives waits", be.IsWaitingForTeam);
        P.Call(ben, "StopWaiting_Click", null, null); P.Pump();
        Check("Stop waiting clears it", !be.IsWaitingForTeam && string.IsNullOrEmpty(Settings(ben).PendingTeamCode));
        Check("…and stops the check", PendingTimer(ben)?.IsEnabled != true);
        Quit(ben);
        ben = P.Open(Path.Combine(root, "ben")); be = S(ben);
        Check("…and stays cleared after a restart", !be.IsWaitingForTeam && PendingTimer(ben)?.IsEnabled != true);

        // ── 6. waiting, then joining another way ──────────────────────
        Console.WriteLine("other ways in");
        P.Wait((Task<bool>)P.Call(ben, "JoinByCodeAsync", "QQQQ-QQQQ"));
        Check("waiting for an unknown team", be.IsWaitingForTeam);
        P.Wait((Task<bool>)P.Call(ben, "JoinFolderAsync", bs.TeamFolder));
        Check("joining a folder directly clears the waiting", be.IsInTeam && !be.IsWaitingForTeam && string.IsNullOrEmpty(Settings(ben).PendingTeamCode));

        // the Settings join box: unknown code clears the box and waits
        var cat = NewPerson(root, "cat", "Cat Diaz", member: false);
        P.Call(cat, "WelcomeSolo_Click", null, null); P.Pump();
        P.Call(cat, "OpenSettings_Click", null, null); P.Pump(300);
        P.Ctl<TextBox>(cat, "JoinCodeBox").Text = "QQQQ-QQQQ";
        P.Call(cat, "JoinByCode_Click", null, null);
        var t1 = DateTime.Now; while (!S(cat).IsWaitingForTeam && (DateTime.Now - t1).TotalSeconds < 10) P.Pump(100);
        Check("Settings join box: waits and clears the box", S(cat).IsWaitingForTeam && string.IsNullOrEmpty(P.Ctl<TextBox>(cat, "JoinCodeBox").Text));
        P.Call(cat, "CloseOverlays"); P.Pump();

        // the welcome screen: an unsynced code still finishes the welcome so they can use Perchy
        var dan = NewPerson(root, "dan", "Dan Wu", member: true);
        P.Ctl<TextBox>(dan, "WelcomeCode").Text = code;
        P.Call(dan, "WelcomeJoin_Click", null, null);
        var t2 = DateTime.Now; while (P.Ctl<Control>(dan, "WelcomeOverlay").IsVisible && (DateTime.Now - t2).TotalSeconds < 10) P.Pump(100);
        Check("welcome: an unsynced code closes the welcome and waits",
              !P.Ctl<Control>(dan, "WelcomeOverlay").IsVisible && S(dan).IsWaitingForTeam);
        Search(teamRoot);
        P.Wait((Task)P.Call(dan, "CheckPendingAsync"));
        Check("…and joins once it's there", S(dan).IsInTeam);

        // a synced code joins straight away, no waiting
        var eve = NewPerson(root, "eve", "Eve Park", member: true);
        var ej = (Task<bool>)P.Call(eve, "JoinByCodeAsync", code);
        P.Wait(ej);
        Check("a synced code joins straight away", ej.Result && S(eve).IsInTeam && !S(eve).IsWaitingForTeam && PendingTimer(eve)?.IsEnabled != true);

        Console.WriteLine($"{_pass} passed, {_fail} failed");
        Console.WriteLine(_fail == 0 ? "PASS" : "FAIL");
        return _fail == 0 ? 0 : 1;
    }
}
