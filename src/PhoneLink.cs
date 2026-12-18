// Phone link (off by default): keeps the owner's private "Project Hop" page (a Claude artifact, see "phone page") open in a
// browser view that stays off screen. Tapping a project on the phone reaches that page, which asks us to open the project here.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

public static class PhoneLink
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Claude = "https://claude.ai/";
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProjectHop");

    public static Func<object> Projects;        // what the phone shows
    public static Func<string, string> Open;    // project name -> error, or null when opened
    public static Action Changed;               // linked / not linked
    public static bool Linked { get; private set; }

    static Window Win;
    static WebView2 View;
    static DispatcherTimer Timer;
    static string Page, Origin;
    static bool SigningIn, WantSignIn;
    static DateTime LastHello, LastLoad, LastList;
    static string LastOpenId;

    // Only the top page (claude.ai) talks to Project Hop; it passes on messages from the artifact's frame.
    const string Bridge = @"if (window === window.top && location.origin === 'https://claude.ai')
        addEventListener('message', function (e) {
            if (e.source !== window && e.data && e.data.projectHop)
                chrome.webview.postMessage(JSON.stringify({ origin: e.origin, m: e.data.projectHop }));
        });";

    public static void Autostart(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (on) k.SetValue("ProjectHop", "\"" + typeof(PhoneLink).Assembly.Location + "\" --background");
            else k.DeleteValue("ProjectHop", false);
        }
    }

    // The WebView2 files travel inside the exe, so it stays one file.
    public static void UnpackLibraries()
    {
        string lib = Path.Combine(Dir, "lib");
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object o, ResolveEventArgs a)
        {
            string name = new System.Reflection.AssemblyName(a.Name).Name;
            if (!name.StartsWith("Microsoft.Web.WebView2.")) return null;
            return System.Reflection.Assembly.LoadFrom(Unpack(lib, name + ".dll"));
        };
        Unpack(lib, "WebView2Loader.dll");
    }

    static string Unpack(string lib, string file)
    {
        Directory.CreateDirectory(lib);
        string path = Path.Combine(lib, file);
        using (Stream s = typeof(PhoneLink).Assembly.GetManifestResourceStream(file))
        {
            var ms = new MemoryStream();
            s.CopyTo(ms);
            byte[] want = ms.ToArray();
            if (!File.Exists(path) || !System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(path), want)) File.WriteAllBytes(path, want);
        }
        return path;
    }

    public static async void Start(string page)
    {
        if (Win != null) return;
        Page = page;
        try
        {
            CoreWebView2Environment.SetLoaderDllFolderPath(Path.Combine(Dir, "lib"));
            View = new WebView2();
            Win = new Window { Title = "Project Hop", Width = 520, Height = 760, Content = View, WindowStyle = WindowStyle.ToolWindow,
                               ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = 0 };
            Window w = Win;
            Win.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e)
            {
                if (Win == w) { e.Cancel = true; SigningIn = WantSignIn = false; Win.Left = -32000; }
            };
            Win.Show();
            var opt = new CoreWebView2EnvironmentOptions("--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=CalculateNativeWinOcclusion");
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Dir, "browser"), opt);
            if (Win != w) return;
            await View.EnsureCoreWebView2Async(env);
            if (Win != w) return;
            CoreWebView2 c = View.CoreWebView2;
            await c.AddScriptToExecuteOnDocumentCreatedAsync(Bridge);
            if (Win != w) return;
            c.IsMuted = true;
            c.WebMessageReceived += OnMessage;
            c.SourceChanged += delegate { OnSource(); };
            c.ProcessFailed += delegate { LastHello = LastLoad = DateTime.MinValue; };   // the timer reloads it
            Timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            Timer.Tick += delegate { try { Tick(); } catch (Exception x) { Log(x.Message); } };
            Timer.Start();
            if (WantSignIn) ShowSignIn(); else Load();
        }
        catch (Exception x) { Log(x.ToString()); Stop(); }
    }

    public static void Stop()
    {
        if (Timer != null) { Timer.Stop(); Timer = null; }
        Window w = Win;
        Win = null;
        if (View != null) { View.Dispose(); View = null; }
        if (w != null) w.Close();
        SigningIn = WantSignIn = false;
        SetLinked(false);
    }

    static void Load() { LastLoad = DateTime.Now; View.CoreWebView2.Navigate(Page); }

    // Claude's own sign-in page, shown only when the user asks for it.
    public static void ShowSignIn()
    {
        WantSignIn = true;
        if (Win == null || View.CoreWebView2 == null) return;
        SigningIn = true;
        View.CoreWebView2.Navigate(Claude + "login");
        Win.Left = (SystemParameters.PrimaryScreenWidth - Win.Width) / 2;
        Win.Top = Math.Max(0, (SystemParameters.PrimaryScreenHeight - Win.Height) / 2);
        Win.Topmost = true; Win.Activate(); Win.Topmost = false;
    }

    static void OnSource()
    {
        string u = View.CoreWebView2.Source;
        Log("at " + u.Split('?', '#')[0]);
        // signed in: Claude leaves the login pages for its home page
        if (SigningIn && (u.TrimEnd('/') == Claude.TrimEnd('/') || u.StartsWith(Claude + "new") || u.StartsWith(Claude + "chat"))) Load();
    }

    static void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            if (!e.Source.StartsWith(Claude + "artifact/") && !e.Source.StartsWith(Claude + "code/artifact/")) return;
            var js = new JavaScriptSerializer();
            var d = (Dictionary<string, object>)js.DeserializeObject(e.TryGetWebMessageAsString());
            var m = (Dictionary<string, object>)d["m"];
            if (!((string)d["origin"]).EndsWith(".frame.claudeusercontent.com")) return;   // only an artifact's frame
            string type = (string)m["type"];
            if (Origin != (string)d["origin"]) Log("page origin " + (Origin = (string)d["origin"]));
            if (type == "hello")
            {
                LastHello = DateTime.Now;
                if (SigningIn || WantSignIn) { SigningIn = WantSignIn = false; Win.Left = -32000; }
                SetLinked(true);
                Tell(new { type = "welcome" });
                if ((DateTime.Now - LastList).TotalMinutes > 10) { LastList = DateTime.Now; Later(3, delegate { Tell(new { type = "projects", list = Projects() }); }); }
            }
            else if (type == "open")
            {
                string id = (string)m["id"];
                if (id == LastOpenId) return;
                LastOpenId = id;
                string err = Open((string)m["name"]);
                Log("open " + m["name"] + (err == null ? "" : ": " + err));
                Tell(new { type = "opened", id = id, error = err ?? "" });
            }
        }
        catch (Exception x) { Log(x.Message); }
    }

    // Sends a message to the artifact, which sits in a frame inside claude.ai.
    static void Tell(object msg)
    {
        if (View == null || View.CoreWebView2 == null) return;
        string json = new JavaScriptSerializer().Serialize(new { projectHopPc = msg });
        View.CoreWebView2.ExecuteScriptAsync("(function(m){(function go(w){for(var i=0;i<w.length;i++){w[i].postMessage(m,'*');go(w[i]);}})(window)})(" + json + ")");
    }

    static void Tick()
    {
        bool fresh = (DateTime.Now - LastHello).TotalSeconds < 100;
        SetLinked(fresh);
        if (!fresh && !SigningIn && (DateTime.Now - LastLoad).TotalMinutes > 3) Load();
    }

    static void SetLinked(bool v) { if (Linked == v) return; Linked = v; Log(v ? "linked" : "not linked"); if (Changed != null) Changed(); }

    static async void Later(int seconds, Action a) { await Task.Delay(seconds * 1000); try { a(); } catch (Exception x) { Log(x.Message); } }

    static void Log(string text)
    {
        try
        {
            string f = Path.Combine(Dir, "phone.log");
            if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
            File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine);
        }
        catch { }
    }

    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
}
