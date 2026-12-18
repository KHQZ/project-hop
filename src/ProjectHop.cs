// Project Hop: shows every folder inside your projects folder as a card and opens the one you pick
// in a new VS Code or Antigravity window. No network access of its own, no telemetry (see PhoneLink.cs for the optional phone link).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public class Proj
{
    public string Name { get; set; }
    public string Path { get; set; }
    public string Initials { get; set; }
    public Brush Tile { get; set; }
    public Brush Ink { get; set; }
    public string Ago { get; set; }
    public string OpenText { get; set; }
    public ImageSource EdIcon { get; set; }
    public int Hue;
    public string Meta { get; set; }
    public bool Sel { get; set; }
    public DateTime Last;
}

// One editor we can open folders in (VS Code and its forks share the same command line).
public class EditorInfo
{
    public string Id, Name;
    public string[] Candidates;
    public string Exe { get { foreach (string c in Candidates) if (File.Exists(c)) return c; return null; } }
}

public static class ProjectHop
{
    static bool Ar = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";   // settings.ini "lang=ar|en" overrides
    static string T(string ar, string en) { return Ar ? ar : en; }

    static readonly string Here = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string SettingsFile = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProjectHop", "settings.ini");

    static EditorInfo[] Editors;
    static string Folder, EditorId, Lang, PhonePage;   // PhonePage: settings.ini "page=https://claude.ai/artifact/..."

    static Window W;
    static ItemsControl HeroList, WeekList, OldList;
    static TextBox Search;
    static TextBlock Ph, Count, Empty, WeekLbl, OldLbl;
    static Button EdVs, EdAg, PhoneBtn;
    static List<Proj> All = new List<Proj>();
    static List<Proj> View = new List<Proj>();
    static int Sel;
    static bool Busy, Stay, Closing;
    static bool Phone;                  // settings.ini "mobile=1"
    static EventWaitHandle ShowSignal;  // held by the background copy; a second copy sets it to pop the window up
    static RegisteredWaitHandle ShowWait;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--make-icon") { MakeIcon(args[1]); return 0; }
        Stay = args.Length > 0 && args[0] == "--stay";   // keeps the window open (for screenshots)

        string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Editors = new[]
        {
            new EditorInfo { Id = "vscode", Name = "VS Code", Candidates = new[] {
                System.IO.Path.Combine(lad, @"Programs\Microsoft VS Code\Code.exe"),
                System.IO.Path.Combine(pf, @"Microsoft VS Code\Code.exe") } },
            new EditorInfo { Id = "antigravity", Name = "Antigravity", Candidates = new[] {
                System.IO.Path.Combine(lad, @"Programs\Antigravity IDE\Antigravity IDE.exe"),
                System.IO.Path.Combine(lad, @"Programs\Antigravity\Antigravity.exe"),
                System.IO.Path.Combine(pf, @"Antigravity\Antigravity.exe") } },
        };

        bool background = args.Length > 0 && args[0] == "--background";   // started by Windows: no window until asked

        LoadSettings();
        if (string.IsNullOrEmpty(PhonePage) || Stay) Phone = false;   // --stay is a preview: no phone link beside the real copy
        if (background && !Phone) return 0;
        if (Phone && !BecomeResident())
        {
            if (!background) { PhoneLink.AllowSetForegroundWindow(-1); ShowSignal.Set(); }
            return 0;
        }
        if (string.IsNullOrEmpty(Folder) || !Directory.Exists(Folder))
        {
            Folder = PickFolder(Folder);
            if (Folder == null) return 0;
        }
        if (Ed() == null || Ed().Exe == null)
        {
            EditorInfo found = Editors.FirstOrDefault(e => e.Exe != null);
            EditorId = found != null ? found.Id : "vscode";
        }
        if (!Stay) { SaveSettings(); EnsureStartMenuShortcut(); }

        PhoneLink.UnpackLibraries();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using (Stream s = typeof(ProjectHop).Assembly.GetManifestResourceStream("Main.xaml"))
            W = (Window)XamlReader.Load(s);
        W.FlowDirection = Ar ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        HeroList = (ItemsControl)W.FindName("HeroList");
        WeekList = (ItemsControl)W.FindName("WeekList");
        OldList = (ItemsControl)W.FindName("OldList");
        WeekLbl = (TextBlock)W.FindName("WeekLbl");
        OldLbl = (TextBlock)W.FindName("OldLbl");
        Search = (TextBox)W.FindName("Search");
        Ph = (TextBlock)W.FindName("Ph");
        Count = (TextBlock)W.FindName("Count");
        Empty = (TextBlock)W.FindName("Empty");
        EdVs = (Button)W.FindName("EdVs");
        EdAg = (Button)W.FindName("EdAg");
        PhoneBtn = (Button)W.FindName("PhoneBtn");
        ApplyTexts();
        SetLogo((Image)W.FindName("LogoImg"));

        LoadProjects();
        Filter("");
        UpdateEditorButtons();

        ((Panel)W.FindName("Lists")).AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object o, RoutedEventArgs e)
        {
            var b = e.OriginalSource as Button;
            if (b != null && b.DataContext is Proj) Open((Proj)b.DataContext);
        }));
        EdVs.Click += delegate { ChooseEditor("vscode"); };
        EdAg.Click += delegate { ChooseEditor("antigravity"); };
        ((Button)W.FindName("CloseBtn")).Click += delegate { CloseUi(); };
        PhoneBtn.Click += delegate { TogglePhone(); };
        PhoneBtn.ToolTipOpening += delegate { UpdatePhoneButton(); };
        ((Button)W.FindName("FolderBtn")).Click += delegate { ChangeFolder(); };
        ((FrameworkElement)W.FindName("Header")).MouseLeftButtonDown += delegate { W.DragMove(); };
        Search.TextChanged += delegate
        {
            Ph.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Filter(Search.Text.Trim());
        };
        W.PreviewKeyDown += OnKey;
        W.Loaded += delegate { W.Activate(); Search.Focus(); };
        W.Deactivated += delegate { if (!Busy && !Stay) CloseUi(); };
        W.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e)
        {
            if (Phone) { e.Cancel = true; W.Dispatcher.BeginInvoke(new Action(CloseUi)); }
            else Closing = true;
        };
        W.Closed += delegate { app.Shutdown(); };

        UpdatePhoneButton();
        if (Phone) StartPhone();
        if (!background) W.Show();
        int code = app.Run();
        PhoneLink.Stop();
        return code;
    }

    // ---------- background + phone link ----------

    // False when a background copy is already running.
    static bool BecomeResident()
    {
        bool created;
        ShowSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "ProjectHop.Show", out created);
        return created;
    }

    static void StartPhone()
    {
        ShowWait = ThreadPool.RegisterWaitForSingleObject(ShowSignal,
            delegate { W.Dispatcher.BeginInvoke(new Action(ShowUi)); }, null, -1, false);
        try { PhoneLink.Autostart(true); } catch { }
        PhoneLink.Projects = PhoneList;
        PhoneLink.Open = PhoneOpen;
        PhoneLink.Changed = UpdatePhoneButton;
        W.Dispatcher.BeginInvoke(new Action(delegate { PhoneLink.Start(PhonePage); }));
    }

    static object PhoneList()
    {
        LoadProjects();
        return All.Select(p =>
        {
            return new { name = p.Name, initials = p.Initials, last = (long)(p.Last.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalMilliseconds,
                         c1 = Palette[p.Hue][0], c2 = Palette[p.Hue][1] };
        }).ToList();
    }

    static string PhoneOpen(string name)
    {
        LoadProjects();
        Proj p = All.FirstOrDefault(x => x.Name == name);
        if (p == null) return T("المشروع مو موجود", "Project not found");
        EditorInfo ed = Ed();
        if (ed == null || ed.Exe == null) return T("المحرر مو مثبّت على البي سي", "The editor is not installed on this PC");
        try { Launch(ed.Exe, p.Path); return null; }
        catch (Exception e) { return e.Message; }
    }

    // Off -> on (and sign in). On but not linked -> sign in again. Linked -> off.
    static void TogglePhone()
    {
        if (string.IsNullOrEmpty(PhonePage)) return;
        if (!Phone)
        {
            if (!BecomeResident()) return;
            Phone = true;
            StartPhone();
            PhoneLink.ShowSignIn();
        }
        else if (!PhoneLink.Linked) { PhoneLink.ShowSignIn(); return; }
        else
        {
            Phone = false;
            ShowWait.Unregister(null);
            ShowSignal.Close();
            try { PhoneLink.Autostart(false); } catch { }
            PhoneLink.Stop();
        }
        SaveSettings();
        UpdatePhoneButton();
        Search.Focus();
    }

    static void UpdatePhoneButton()
    {
        bool linked = PhoneLink.Linked;
        PhoneBtn.Visibility = string.IsNullOrEmpty(PhonePage) ? Visibility.Collapsed : Visibility.Visible;
        PhoneBtn.Foreground = !Phone ? Hex("#8A847A") : linked ? Hex("#D97757") : Hex("#EFE9DE");
        PhoneBtn.ToolTip = !Phone ? T("ربط الجوال مطفي. اضغط لتشغيله", "Phone link is off. Click to turn it on")
            : linked ? T("الجوال مربوط. اضغط للإيقاف", "Phone linked. Click to turn off")
            : T("الجوال مو مربوط. اضغط وسجّل دخولك في Claude", "Phone not linked. Click to sign in to Claude");
    }

    static void ShowUi()
    {
        if (!W.IsVisible)
        {
            LoadProjects();
            Search.Text = "";
            Filter("");
            UpdatePhoneButton();
            Busy = false;
            W.Show();
        }
        W.Activate();
        Search.Focus();
    }

    // Hides the window while the phone link is on, otherwise quits.
    static void CloseUi()
    {
        if (Closing) return;
        if (Phone) { if (W.IsVisible) W.Hide(); Busy = false; }
        else W.Close();
    }

    // ---------- settings ----------

    static EditorInfo Ed() { return Editors.FirstOrDefault(e => e.Id == EditorId); }

    static void LoadSettings()
    {
        if (!File.Exists(SettingsFile)) return;
        foreach (string line in File.ReadAllLines(SettingsFile))
        {
            int i = line.IndexOf('=');
            if (i < 0) continue;
            string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
            if (k == "folder") Folder = v;
            else if (k == "editor") EditorId = v;
            else if (k == "page") PhonePage = Uri.IsWellFormedUriString(v, UriKind.Absolute) && v.StartsWith("https://claude.ai/") ? v : null;
            else if (k == "mobile") Phone = v == "1";
            else if (k == "lang") { Lang = v; Ar = v == "ar"; }
        }
    }

    static void SaveSettings()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile));
        var lines = new List<string> { "folder=" + Folder, "editor=" + EditorId };
        if (!string.IsNullOrEmpty(PhonePage)) lines.Add("page=" + PhonePage);
        if (Phone) lines.Add("mobile=1");
        if (!string.IsNullOrEmpty(Lang)) lines.Add("lang=" + Lang);
        File.WriteAllLines(SettingsFile, lines);
    }

    // The modern Windows folder picker (same look as File Explorer).
    static string PickFolder(string current)
    {
        var dlg = (Shell.IFileDialog)new Shell.FileOpenDialog();
        try
        {
            uint opts;
            dlg.GetOptions(out opts);
            dlg.SetOptions(opts | Shell.FOS_PICKFOLDERS | Shell.FOS_FORCEFILESYSTEM | Shell.FOS_PATHMUSTEXIST);
            dlg.SetTitle(T("اختر المجلد اللي فيه مشاريعك (كل مجلد داخله = مشروع)",
                           "Choose the folder that holds your projects (each folder inside it = one project)"));
            dlg.SetOkButtonLabel(T("اختر هذا المجلد", "Use this folder"));
            if (!string.IsNullOrEmpty(current) && Directory.Exists(current))
            {
                Shell.IShellItem start;
                Guid iid = typeof(Shell.IShellItem).GUID;
                if (Shell.SHCreateItemFromParsingName(current, IntPtr.Zero, ref iid, out start) == 0) dlg.SetFolder(start);
            }
            if (dlg.Show(IntPtr.Zero) != 0) return null;   // cancelled
            Shell.IShellItem item;
            dlg.GetResult(out item);
            string path;
            item.GetDisplayName(Shell.SIGDN_FILESYSPATH, out path);
            return path;
        }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(dlg); }
    }

    static void ChangeFolder()
    {
        Busy = true;
        W.Hide();
        string f = PickFolder(Folder);
        if (f != null)
        {
            Folder = f;
            SaveSettings();
            LoadProjects();
            Search.Text = "";
            Filter("");
        }
        W.Show();
        W.Activate();
        Search.Focus();
        Busy = false;
    }

    static void ChooseEditor(string id)
    {
        EditorInfo e = Editors.First(x => x.Id == id);
        if (e.Exe == null) return;
        EditorId = id;
        SaveSettings();
        UpdateEditorButtons();
        Search.Focus();
    }

    // So people can find it in Start and pin it to the taskbar.
    static void EnsureStartMenuShortcut()
    {
        try
        {
            string exe = typeof(ProjectHop).Assembly.Location;
            string lnk = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Project Hop.lnk");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic sc = shell.CreateShortcut(lnk);
            if (File.Exists(lnk) && string.Equals((string)sc.TargetPath, exe, StringComparison.OrdinalIgnoreCase)) return;
            sc.TargetPath = exe;
            sc.WorkingDirectory = System.IO.Path.GetDirectoryName(exe);
            sc.Description = "Project Hop";
            sc.Save();
        }
        catch { }
    }

    // ---------- UI ----------

    static void ApplyTexts()
    {
        Ph.Text = T("ابحث", "Search");
        Empty.Text = T("ما فيه مشروع بهالاسم", "No project with that name");
        ((TextBlock)W.FindName("HintOpen")).Text = T("فتح", "open");
        ((TextBlock)W.FindName("HintMove")).Text = T("تنقّل", "move");
        ((TextBlock)W.FindName("HintClose")).Text = T("إغلاق", "close");
        ((TextBlock)W.FindName("OpenWith")).Text = T("افتح في", "Open in");
        ((Button)W.FindName("CloseBtn")).ToolTip = T("إغلاق (Esc)", "Close (Esc)");
    }

    static void UpdateEditorButtons()
    {
        foreach (var pair in new[] { Tuple.Create(EdVs, "vscode"), Tuple.Create(EdAg, "antigravity") })
        {
            Button b = pair.Item1;
            EditorInfo e = Editors.First(x => x.Id == pair.Item2);
            bool on = e.Id == EditorId, installed = e.Exe != null;
            b.Background = on ? Hex("#302D29") : Brushes.Transparent;
            b.Foreground = on ? Hex("#EFE9DE") : Hex("#8A847A");
            b.Opacity = installed ? 1 : 0.35;
            b.Cursor = installed ? Cursors.Hand : Cursors.Arrow;
            b.ToolTip = installed ? e.Exe : T("مو مثبّت على جهازك", "Not installed on this PC");
        }
        if (View != null) Refresh();   // the big card's button names the editor
        ((Button)W.FindName("FolderBtn")).ToolTip = T("غيّر مجلد المشاريع", "Change projects folder") + "\n" + Folder;
    }

    static void SetLogo(Image logo)
    {
        string custom = System.IO.Path.Combine(Here, "custom.png");   // your own picture, if you built with one
        if (File.Exists(custom))
        {
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(custom); bi.EndInit();
            logo.Source = bi;
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.NearestNeighbor);
        }
        else logo.Source = RenderLogo(112);
    }

    static void OnKey(object sender, KeyEventArgs e)
    {
        int move = 0;
        bool emptySearch = Search.Text.Length == 0;
        int side = Ar ? -1 : 1;   // the grid runs right-to-left in Arabic
        switch (e.Key)
        {
            case Key.Escape:
                if (!emptySearch) Search.Text = ""; else CloseUi();
                e.Handled = true; return;
            case Key.Enter:
                if (View.Count > 0) Open(View[Sel]);
                e.Handled = true; return;
            case Key.Down: move = 1; break;
            case Key.Up: move = -1; break;
            case Key.Left: if (emptySearch) move = -side; break;
            case Key.Right: if (emptySearch) move = side; break;
        }
        if (move == 0 || View.Count == 0) return;
        Sel = Math.Max(0, Math.Min(View.Count - 1, Sel + move));
        Refresh();
        e.Handled = true;
    }

    // ---------- projects ----------

    static void LoadProjects()
    {
        All.Clear();
        string claude = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        if (!Directory.Exists(Folder)) return;
        foreach (string dir in Directory.GetDirectories(Folder))
        {
            string name = System.IO.Path.GetFileName(dir);
            if (name.StartsWith(".")) continue;
            DateTime last = Directory.GetLastWriteTime(dir);
            int chats = 0;
            try
            {
                // If you use Claude Code, its chats live in ~/.claude/projects/<path with symbols turned into ->
                string cd = System.IO.Path.Combine(claude, Regex.Replace(dir, "[^a-zA-Z0-9]", "-"));
                if (Directory.Exists(cd))
                    foreach (string f in Directory.GetFiles(cd, "*.jsonl"))
                    {
                        chats++;
                        DateTime t = File.GetLastWriteTime(f);
                        if (t > last) last = t;
                    }
            }
            catch { }
            string meta = Ago(last);
            string c = Chats(chats);
            if (c.Length > 0) meta += "  ·  " + c;
            All.Add(new Proj { Name = name, Path = dir, Initials = Initials(name), Meta = meta, Ago = Ago(last), Last = last });
        }
        // colours follow alphabetical order, so each project keeps its colour and neighbours differ
        var abc = All.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        for (int i = 0; i < abc.Count; i++)
        {
            string[] c = Palette[i % Palette.Length];
            abc[i].Hue = i % Palette.Length;
            abc[i].Ink = Hex(c[0]);
            abc[i].Tile = Hex("#2E" + c[1].Substring(1));   // the hue at 18% over the card: calm, still tells projects apart
        }
        All = All.OrderByDescending(p => p.Last).ToList();
    }

    static void Filter(string q)
    {
        View = All.Where(p => q.Length == 0 || p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        Sel = 0;
        Refresh();
    }

    static void Refresh()
    {
        for (int i = 0; i < View.Count; i++) View[i].Sel = i == Sel;
        // design 4: the newest project big, the next four as cards, the rest as a list
        if (View.Count > 0)
        {
            EditorInfo ed = Ed();
            View[0].OpenText = T("افتح في ", "Open in ") + (ed == null ? "" : ed.Name);
            View[0].EdIcon = EditorIcon(ed);
        }
        List<Proj> week = View.Skip(1).Take(4).ToList(), old = View.Skip(5).ToList();
        HeroList.ItemsSource = null; HeroList.ItemsSource = View.Take(1).ToList();
        WeekList.ItemsSource = null; WeekList.ItemsSource = week;
        OldList.ItemsSource = null; OldList.ItemsSource = old;
        bool searching = Search.Text.Length > 0;
        WeekLbl.Text = week.All(p => (DateTime.Now - p.Last).TotalDays < 7) ? T("هالأسبوع", "This week") : T("بعده", "Next");
        OldLbl.Text = T("أقدم", "Older");
        WeekLbl.Visibility = week.Count > 0 && !searching ? Visibility.Visible : Visibility.Collapsed;
        OldLbl.Visibility = old.Count > 0 && !searching ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = View.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int n = View.Count;
        Count.Text = Ar ? (n == 1 ? "مشروع واحد" : n == 2 ? "مشروعين" : (n >= 3 && n <= 10) ? n + " مشاريع" : n + " مشروع")
                        : (n == 1 ? "1 project" : n + " projects");
    }

    static void Open(Proj p)
    {
        EditorInfo ed = Ed();
        string exe = ed == null ? null : ed.Exe;
        if (exe == null)
        {
            Busy = true;
            MessageBox.Show(W, T("ما لقيت " + ed.Name + " على جهازك.", "Could not find " + ed.Name + " on this PC."), "Project Hop");
            Busy = false;
            return;
        }
        Busy = true;
        Launch(exe, p.Path);
        CloseUi();
    }

    static void Launch(string exe, string folder)
    {
        string cli = FindCli(System.IO.Path.GetDirectoryName(exe));
        var psi = new ProcessStartInfo(exe);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.EnvironmentVariables.Remove("VSCODE_DEV");
        if (File.Exists(cli))
        {
            // same as running the editor's own "code -n <folder>" command
            psi.EnvironmentVariables["ELECTRON_RUN_AS_NODE"] = "1";
            psi.Arguments = Q(cli) + " -n " + Q(folder);
        }
        else psi.Arguments = "-n " + Q(folder);
        Process.Start(psi);
    }

    // cli.js sits in resources\app\out, or (newer VS Code) inside a version folder such as bdd88df003\resources\app\out.
    static string FindCli(string dir)
    {
        const string rel = @"resources\app\out\cli.js";
        string direct = System.IO.Path.Combine(dir, rel);
        if (File.Exists(direct)) return direct;
        try
        {
            return Directory.GetDirectories(dir)
                .Select(d => System.IO.Path.Combine(d, rel))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTime)
                .FirstOrDefault();
        }
        catch { return null; }
    }

    static string Q(string s) { return "\"" + s + "\""; }

    static string Initials(string name)
    {
        string[] parts = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        if (parts.Length == 1 || parts[0][0] > 127) return parts[0].Substring(0, 1).ToUpperInvariant();   // Arabic + Latin letters side by side read garbled
        return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
    }

    static readonly string[][] Palette =
    {
        new[] { "#E8916F", "#C25E3C" }, // orange
        new[] { "#5EC4B6", "#2E8C80" }, // teal
        new[] { "#9F8CF0", "#6A55C9" }, // violet
        new[] { "#6FA8F5", "#3D74C7" }, // blue
        new[] { "#EE8AA8", "#C2506F" }, // rose
        new[] { "#E9C46A", "#BF912C" }, // amber
        new[] { "#7FCB8A", "#45945A" }, // green
    };

    static readonly Dictionary<string, ImageSource> Icons = new Dictionary<string, ImageSource>();

    // The editor's own icon, read from its exe once.
    static ImageSource EditorIcon(EditorInfo ed)
    {
        if (ed == null || ed.Exe == null) return null;
        ImageSource img;
        if (Icons.TryGetValue(ed.Exe, out img)) return img;
        try
        {
            using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(ed.Exe))
                img = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            img.Freeze();
        }
        catch { img = null; }
        return Icons[ed.Exe] = img;
    }

    static string Ago(DateTime t)
    {
        TimeSpan d = DateTime.Now - t;
        int m = (int)d.TotalMinutes, h = (int)d.TotalHours, days = (int)d.TotalDays;
        if (Ar)
        {
            if (m < 2) return "الحين";
            if (m < 3) return "قبل دقيقتين";
            if (m < 11) return "قبل " + m + " دقايق";
            if (m < 60) return "قبل " + m + " دقيقة";
            if (h < 2) return "قبل ساعة";
            if (h < 3) return "قبل ساعتين";
            if (h < 11) return "قبل " + h + " ساعات";
            if (h < 24) return "قبل " + h + " ساعة";
            if (days < 2) return "أمس";
            if (days < 3) return "قبل يومين";
            if (days < 11) return "قبل " + days + " أيام";
            if (days < 30) return "قبل " + days + " يوم";
        }
        else
        {
            if (m < 2) return "just now";
            if (m < 60) return m + " min ago";
            if (h < 24) return h == 1 ? "1 hour ago" : h + " hours ago";
            if (days < 2) return "yesterday";
            if (days < 30) return days + " days ago";
        }
        return t.ToString("d MMM", CultureInfo.InvariantCulture);
    }

    static string Chats(int n)
    {
        if (n == 0) return "";
        if (!Ar) return n == 1 ? "1 Claude chat" : n + " Claude chats";
        if (n == 1) return "محادثة وحدة";
        if (n == 2) return "محادثتين";
        if (n <= 10) return n + " محادثات";
        return n + " محادثة";
    }

    // ---------- logo ----------

    // The pixel buddy: round blocky body, antenna, big eyes, cheeks, two feet.
    // A = antenna light, S = antenna stick, B = body, W = eye white, P = pupil, K = cheek, M = mouth
    static readonly string[] Buddy =
    {
        "......A......",
        "......S......",
        "...BBBBBBB...",
        "..BBBBBBBBB..",
        ".BBBBBBBBBBB.",
        ".BBWWBBBWWBB.",
        ".BBWPBBBWPBB.",
        ".BKBBMMMBBKB.",
        "..BBBBBBBBB..",
        "...BB...BB...",
    };

    static Brush Hex(string h) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); b.Freeze(); return b; }

    // Draws the buddy on whole device pixels (k px per block) so the pixel art stays crisp.
    static void DrawBuddy(DrawingContext dc, int x0, int y0, int k)
    {
        var colors = new Dictionary<char, Brush>
        {
            { 'A', Hex("#FFD9A8") }, { 'S', Hex("#B4593A") }, { 'B', Hex("#DE7650") },
            { 'W', Hex("#FFF8F0") }, { 'P', Hex("#1A1715") }, { 'K', Hex("#F2A39A") }, { 'M', Hex("#5A2416") },
        };
        for (int r = 0; r < Buddy.Length; r++)
            for (int c = 0; c < Buddy[r].Length; c++)
            {
                Brush b;
                if (colors.TryGetValue(Buddy[r][c], out b))
                    dc.DrawRectangle(b, null, new Rect(x0 + c * k, y0 + r * k, k, k));
            }
    }

    // Icon art: dark tile, warm glow, the pixel buddy in the middle.
    static void DrawLogo(DrawingContext dc, double s)
    {
        bool small = s <= 32;
        dc.PushTransform(new ScaleTransform(s / 100, s / 100));
        var tile = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#2E2925"),
                                           (Color)ColorConverter.ConvertFromString("#141312"), new Point(0, 0), new Point(0.6, 1));
        double pad = small ? 0 : 3;
        dc.DrawRoundedRectangle(tile, null, new Rect(pad, pad, 100 - 2 * pad, 100 - 2 * pad), 22, 22);
        var glow = new RadialGradientBrush((Color)ColorConverter.ConvertFromString("#70D97757"), Colors.Transparent);
        glow.Center = glow.GradientOrigin = new Point(0.5, 0.32); glow.RadiusX = glow.RadiusY = 0.55;
        dc.DrawRoundedRectangle(glow, null, new Rect(pad, pad, 100 - 2 * pad, 100 - 2 * pad), 22, 22);
        if (!small)   // soft shadow under the feet
        {
            var sh = new RadialGradientBrush(Color.FromArgb(150, 0, 0, 0), Colors.Transparent);
            dc.DrawEllipse(sh, null, new Point(50, 79), 28, 4.5);
        }
        dc.Pop();

        int si = (int)s;
        int k = Math.Max(1, (int)((small ? si - 2 : si * 0.74) / 13));
        DrawBuddy(dc, (si - 13 * k) / 2, (si - 10 * k) / 2 - (small ? 0 : k / 3), k);
    }

    static RenderTargetBitmap RenderLogo(int s)
    {
        var dv = new DrawingVisual();
        if (s <= 32) RenderOptions.SetEdgeMode(dv, EdgeMode.Aliased);
        using (DrawingContext dc = dv.RenderOpen()) DrawLogo(dc, s);
        var bmp = new RenderTargetBitmap(s, s, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        return bmp;
    }

    // Writes the logo at several sizes into one .ico file (PNG frames).
    static void MakeIcon(string path)
    {
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (int s in sizes)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(RenderLogo(s)));
            using (var ms = new MemoryStream()) { enc.Save(ms); pngs.Add(ms.ToArray()); }
        }
        WriteIco(path, sizes, pngs);
    }

    public static void WriteIco(string path, int[] sizes, List<byte[]> pngs)
    {
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (byte[] p in pngs) w.Write(p);
        }
    }
}

// Windows shell COM interfaces for the modern folder picker (IFileOpenDialog).
static class Shell
{
    public const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_PATHMUSTEXIST = 0x800;
    public const uint SIGDN_FILESYSPATH = 0x80058000;

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, PreserveSig = true)]
    public static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItem item);

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    public class FileOpenDialog { }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("42f85136-db7e-439c-85f1-e4075d135fc8"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileDialog
    {
        [System.Runtime.InteropServices.PreserveSig] int Show(IntPtr parent);           // IModalWindow
        void SetFileTypes(uint count, IntPtr specs);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem item);
        void SetFolder(IShellItem item);
        void GetFolder(out IShellItem item);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name);
        void GetFileName([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] out string name);
        void SetTitle([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint sigdn, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] out string name);
    }
}
