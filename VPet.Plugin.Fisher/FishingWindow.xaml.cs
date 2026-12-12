using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using LinePutScript.Localization.WPF;
using Microsoft.Web.WebView2.Core;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.Fisher;

public partial class FishingWindow : Window
{
    const string Url = "https://fisher.example/index.html";
    readonly DispatcherTimer watchdog = new() { Interval = TimeSpan.FromSeconds(25) };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Journal journal;
    readonly bool readOnly;
    static bool loaderSet;
    static Task<CoreWebView2Environment> sharedEnvironment;
    FishingRound round = new();
    bool closed, failed, ready, held, dirty, paused, disposed;
    double previous, unlock, castStart, power;
    int site, bait, minute = -1;
    object result;
    string reason = "";
    double Now => clock.Elapsed.TotalSeconds;
    CoreWebView2 View => Browser.CoreWebView2;
    static readonly string[] Ranks = { "普通", "优秀", "稀有", "史诗", "传说", "鱼王" };
    static readonly string[] Weather = { "晴天", "多云", "小雨", "大雨", "大雾", "特殊天气" };
    static readonly string[] Sites = { "萝莉湖畔", "枫叶溪谷", "晴空海岸" };
    static readonly string[] Baits = { "面包屑", "蚯蚓", "花蜜团" };
    static readonly string[] Labels = { "收起", "关闭", "钓鱼成功", "鱼儿跑了", "抛竿力度", "新纪录", "收线中", "鱼儿在试探", "钓场", "鱼饵", "闪光", "青竹竿", "未发现", "抛竿", "等一等", "提竿！", "按住收线", "鱼体力", "鱼线张力", "按住蓄力，松开抛竿。", "浮漂下沉再提竿。", "咬钩了，快提竿！", "按住收线，松开放线。保持在绿色或金色区域。", "图鉴", "已收集", "渔获", "渔获未保存" };

    public FishingWindow()
    {
        InitializeComponent();
        try { journal = ModStorage.Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            journal = new();
            readOnly = true;
        }
        watchdog.Tick += OnTimeout;
        ContentRendered += Start;
        timer.Tick += OnTick;
        Deactivated += (_, _) => CancelInput();
        StateChanged += (_, _) => UpdateVisibility();
        IsVisibleChanged += (_, _) => UpdateVisibility();
        Activated += (_, _) => { if (ready && !closed) SendTheme(); };
        Closed += (_, _) =>
        {
            closed = true;
            StopBrowser();
            Save();
        };
    }

    void OnTick(object sender, EventArgs args) => Step();
    void OnTimeout(object sender, EventArgs args) => Fail();

    void StopBrowser()
    {
        if (disposed) return;
        disposed = true;
        ready = held = false;
        watchdog.Stop();
        timer.Stop();
        watchdog.Tick -= OnTimeout;
        timer.Tick -= OnTick;
        ContentRendered -= Start;
        if (Browser.CoreWebView2 is { } view)
        {
            view.NavigationStarting -= Navigating;
            view.NavigationCompleted -= Navigated;
            view.ProcessFailed -= ProcessFailed;
            view.WebMessageReceived -= Receive;
        }
        if (Browser.Parent is System.Windows.Controls.Panel panel) panel.Children.Remove(Browser);
        Browser.Dispose();
    }

    void Navigating(object sender, CoreWebView2NavigationStartingEventArgs e)
    {
        e.Cancel = e.Uri != Url;
        if (e.Cancel || !ready) return;
        held = ready = false;
        timer.Stop();
        watchdog.Start();
    }

    void Navigated(object sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Fail();
    }

    void ProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited) Fail();
    }

    void UpdateVisibility()
    {
        if (!ready || closed) return;
        paused = !IsVisible || WindowState == WindowState.Minimized;
        previous = Now;
        if (paused)
        {
            timer.Stop();
            CancelInput();
        }
        else timer.Start();
        Post(new { type="visibility", paused });
    }

    async void Start(object sender, EventArgs args)
    {
        ContentRendered -= Start;
        watchdog.Start();
        try
        {
            string plugin = Path.GetDirectoryName(typeof(FishingWindow).Assembly.Location);
            if (!loaderSet)
            {
                var arch = Environment.Is64BitProcess ? "win-x64" : "win-x86";
                try { CoreWebView2Environment.SetLoaderDllFolderPath(Path.Combine(plugin,"runtimes",arch,"native")); }
                catch (InvalidOperationException) { /* Another plugin already initialized the loader. */ }
                loaderSet = true;
            }
            // One environment per plugin, with separate disposable controls for each window.
            if (sharedEnvironment == null || sharedEnvironment.IsFaulted || sharedEnvironment.IsCanceled)
                sharedEnvironment = CoreWebView2Environment.CreateAsync(null, Path.Combine(ExtensionValue.GetMODStorage("Fisher"),"WebView2"));
            var env = await sharedEnvironment;
            if (closed || failed) return;
            await Browser.EnsureCoreWebView2Async(env);
            if (closed || failed) return;
            View.Settings.AreHostObjectsAllowed = false;
            View.Settings.AreDevToolsEnabled = false;
            View.Settings.AreDefaultContextMenusEnabled = false;
            View.Settings.IsZoomControlEnabled = false;
            View.Settings.AreBrowserAcceleratorKeysEnabled = false;
            View.NavigationStarting += Navigating;
            View.NavigationCompleted += Navigated;
            View.NewWindowRequested += (_, e) => e.Handled = true;
            View.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            View.DownloadStarting += (_, e) => e.Cancel = true;
            View.ProcessFailed += ProcessFailed;
            View.WebMessageReceived += Receive;
            View.SetVirtualHostNameToFolderMapping("fisher.example", Path.Combine(plugin,"Web"), CoreWebView2HostResourceAccessKind.DenyCors);
            View.Navigate(Url);
        }
        catch (Exception e) { Debug.WriteLine(e.GetType().Name); if (!closed) Fail(); }
    }

    void Fail()
    {
        if (closed || failed) return;
        failed = true;
        StopBrowser();
        Notice.Text = "无法打开钓场，请检查 WebView2 运行时及模组文件。".Translate();
    }

    void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closed || failed || e.Source != Url) return;
        var cmd = e.WebMessageAsJson;
        if (cmd == "\"error\"") { Fail(); return; }
        if (cmd == "\"ready\"")
        {
            if (ready) return;
            watchdog.Stop();
            ready = true;
            SendTheme();
            Post(new { type="init", sites=Sites.Select(s=>s.Translate()), baits=Baits.Select(s=>s.Translate()), labels=Labels.ToDictionary(s=>s,s=>s.Translate()) });
            SendInfo(); Send(); UpdateVisibility();
            return;
        }
        if (!ready || paused) return;
        switch (cmd)
        {
            case "\"down\"": Input(true); return;
            case "\"up\"": Input(false); return;
            case "\"cancel\"": CancelInput(); return;
            case "\"close\"":
                if (!round.Active && round.State!=Phase.Ready)
                {
                    held=false; round=new(); unlock=Now+.35; reason=""; result=null;
                    SendInfo(); Send();
                }
                return;
        }
        if (held || round.State!=Phase.Ready) return;
        switch(cmd)
        {
            case "\"site0\"": site=0; break;
            case "\"site1\"": site=1; break;
            case "\"site2\"": site=2; break;
            case "\"bait0\"": bait=0; break;
            case "\"bait1\"": bait=1; break;
            case "\"bait2\"": bait=2; break;
            default: return;
        }
        SendInfo();
    }

    void CancelInput()
    {
        if (!held || !ready || closed) return;
        held=false; Send();
    }

    void Input(bool down)
    {
        if (Now<unlock || down==held) return;
        if (!Step()) return;
        if (round.State!=Phase.Ready && !round.Active) return;
        held=down;
        if (round.State==Phase.Ready)
        {
            if (down) castStart=Now;
            else
            {
                power=Math.Clamp(Now-castStart,0,1);
                var water=Waters.At(site,bait,DateTime.Now);
                round.Cast(water,water.Choose(Random.Shared,power),power);
                SendInfo();
            }
        }
        else if (down)
        {
            if (round.State==Phase.Waiting)
                reason=(round.TestingBait ? "鱼儿还在试探，等浮漂完全下沉。" : "提竿太早了，鱼儿还没咬钩。").Translate();
            round.Press();
            if (!round.Active) Finish();
        }
        Send();
    }

    bool Step()
    {
        if (!ready || paused || closed) return false;
        double t=Now, dt=t-previous;
        previous=t;
        // Ignore time spent in system suspend or a stalled dispatcher.
        if (dt > 2) { CancelInput(); return false; }
        if (DateTime.Now.Minute!=minute) SendInfo();
        if (!round.Active) return true;
        var before=round.State;
        bool nibble=round.TestingBait;
        round.Tick(dt,held);
        if (!round.Active)
        {
            if (round.State==Phase.Escaped)
                reason=(before==Phase.Bite ? "错过了提竿时机，浮漂下沉时要快一点。" : "鱼线太松，鱼儿脱钩了。").Translate();
            Finish();
        }
        if (before!=round.State || round.State==Phase.Fighting || nibble!=round.TestingBait) Send();
        return true;
    }

    void Save()
    {
        if (!dirty || readOnly) return;
        try { ModStorage.Save(journal); dirty=false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { dirty=true; }
    }

    void Finish()
    {
        held=false;
        if (round.State==Phase.Broken) reason="鱼线断了，下次早点松手。".Translate();
        if (round.State!=Phase.Caught) return;
        var f=round.Target;
        var fish=new FishInstance(Guid.NewGuid(),f.Id,Random.Shared.Next(f.Min,f.Max+1),DateTimeOffset.Now,Random.Shared.Next(200)==0);
        bool record=!journal.Catches.Any(c=>c.SpeciesId==f.Id && c.Grams>=fish.Grams);
        journal.Catches.Add(fish);
        dirty=true;
        Save();
        result=new { id=f.Id, name=f.Name.Translate(), rank=Ranks[f.Rank].Translate(), grams=fish.Grams, shiny=fish.Shiny, record };
        SendInfo();
    }

    void Post(object value)
    {
        if (!ready || closed) return;
        try { View.PostWebMessageAsJson(JsonSerializer.Serialize(value)); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { Fail(); }
    }
    void SendTheme()
    {
        string ColorOf(string key,string fallback) => TryFindResource(key) is SolidColorBrush b ? $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}" : fallback;
        Post(new {type="theme", accent=ColorOf("DARKPrimary","#039be5"), light=ColorOf("PrimaryLighter","#c1ebff"), primary=ColorOf("Primary","#81d4fa"), text=ColorOf("DARKPrimaryText","#ffffff"), ink=ColorOf("PrimaryText","#000000")});
    }
    void SendInfo()
    {
        var now=DateTime.Now;
        minute=now.Minute;
        var w=round.Active ? round.Water : Waters.At(site,bait,now);
        var log=journal.Catches.ToLookup(c=>c.SpeciesId);
        var cards=Species.All.Skip(site*10).Take(10).Select(f=>new {
            id=f.Id, name=f.Name.Translate(), rank=Ranks[f.Rank].Translate(), count=log[f.Id].Count(),
            best=log[f.Id].Select(c=>c.Grams).DefaultIfEmpty().Max() });
        Post(new {type="info",site,bait,weather=w.Weather,weatherName=Weather[w.Weather].Translate(),
            tide=site==2 ? (w.HighTide?"涨潮":"退潮").Translate() : "", count=journal.Catches.Count,
            unique=log.Count, cards, unsaved=readOnly||dirty});
    }
    void Send()=>Post(new {type="state",state=round.State.ToString(),held,power,reason,result,tension=round.Tension,
        hp=round.Stamina/(round.Target?.Energy??1),test=round.TestingBait});
}
