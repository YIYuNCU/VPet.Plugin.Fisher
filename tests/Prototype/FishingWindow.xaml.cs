using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace VPet.Plugin.Fisher;
public partial class FishingWindow : Window
{
    const string Url="https://lake.example/index.html";
    readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromMilliseconds(33) };
    readonly Stopwatch clock=Stopwatch.StartNew();
    FishingRound round=new();
    static bool loaderSet;
    bool held, closed, ready;
    double previous, unlock, castStart;
    string reason="";
    int count,grams;
    public CoreWebView2 View => Browser.CoreWebView2;
    public string State => round.State.ToString();
    public double Tension => round.Tension;
    public int Count => count;
    public string Error {get;private set;}
    public bool LoadedPage => ready;
    double Now => clock.Elapsed.TotalSeconds;
    public FishingWindow()
    {
        InitializeComponent();
        ContentRendered+=Start;
        timer.Tick+=(_,_)=>Step();
        Deactivated+=(_,_)=>held=false;
        Closed+=(_,_)=>{ closed=true; timer.Stop(); Browser.Dispose(); };
    }
    async void Start(object sender, EventArgs args)
    {
        ContentRendered-=Start;
        try
        {
            var plugin=Path.GetDirectoryName(typeof(FishingWindow).Assembly.Location);
            var native=Path.Combine(plugin,"runtimes","win-x64","native");
            if(!loaderSet){
                CoreWebView2Environment.SetLoaderDllFolderPath(native);
                loaderSet=true;
            }
            var data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FisherPreviewB","Profile");
            var env=await CoreWebView2Environment.CreateAsync(null,data);
            if(closed)return;
            await Browser.EnsureCoreWebView2Async(env);
            if(closed)return;
            View.Settings.AreHostObjectsAllowed=false;
            View.Settings.AreDevToolsEnabled=false;
            View.Settings.AreDefaultContextMenusEnabled=false;
            View.Settings.IsZoomControlEnabled=false;
            View.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=Url;
            View.NewWindowRequested+=(_,e)=>e.Handled=true;
            View.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            View.DownloadStarting+=(_,e)=>e.Cancel=true;
            View.WebMessageReceived+=(_,e)=>{
                if(e.Source!=Url)return;
                switch(e.WebMessageAsJson){
                    case "\"ready\"": ready=true; previous=Now; timer.Start(); break;
                    case "\"down\"": Input(true);break;
                    case "\"up\"": Input(false);break;
                    case "\"cancel\"": held=false;break;
                    case "\"close\"":
                        if(!round.Active && round.State!=Phase.Ready && Now>=unlock){
                            held=false; round=new(); unlock=Now+.35; reason=""; Send();
                        } break;
                }
            };
            var root=Path.Combine(plugin,"Web");
            View.SetVirtualHostNameToFolderMapping("lake.example",root,CoreWebView2HostResourceAccessKind.DenyCors);
            View.Navigate(Url);
        }
        catch(Exception ex){Error=ex.GetType().Name; if(!closed){Browser.Visibility=Visibility.Hidden; Notice.Text="无法启动 WebView2 · "+Error;}}
    }
    void Input(bool down)
    {
        if(!ready || Now<unlock || down==held)return;
        Step();
        if(round.State!=Phase.Ready && !round.Active)return;
        held=down;
        if(round.State==Phase.Ready){
            if(down)castStart=Now;
            else round.Cast(Waters.At(0,0,DateTime.Now),Species.All[1],Math.Min(1,Now-castStart));
        }else if(down){
            if(round.State==Phase.Waiting)reason=round.TestingBait?"鱼儿还在试探，等浮漂完全下沉。":"提竿太早了，鱼儿还没咬钩。";
            round.Press();
            if(!round.Active)Finish();
        }
        Send();
    }
    void Finish(){
        held=false; unlock=Now+.35;
        if(round.State==Phase.Caught){ count++; grams=Random.Shared.Next(200,1501); }
        if(round.State==Phase.Broken)reason="鱼线断了，下次早点松手。";
    }
    void Step(){
        double t=Now, dt=t-previous; previous=t;
        if(!round.Active)return;
        var before=round.State;
        round.Tick(dt,held);
        if(!round.Active){
            if(round.State==Phase.Escaped)reason=before==Phase.Bite?"错过了提竿时机，浮漂下沉时要快一点。":"鱼线太松，鱼儿脱钩了。";
            Finish();
        }
        if(before!=round.State || round.State==Phase.Fighting || before==Phase.Waiting)Send();
    }
    void Send()=>View.PostWebMessageAsJson(JsonSerializer.Serialize(new {state=State,held,reason,count,grams,tension=round.Tension,hp=round.Stamina,test=round.TestingBait}));
}

