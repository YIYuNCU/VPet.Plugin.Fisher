using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VPet.Plugin.Fisher;
using VPet_Simulator.Windows.Interface;

class Program
{
    static FishingWindow window;
    static ContentStore store;
    static FishingSession session;
    static Setting set;
    static readonly PetStatus pet = new(new object(),"");
    static void Open(bool fresh=true)
    {
        if (fresh)
        {
            store = new ContentStore();
            store.Refresh(FisherPlugin.PacksRoot,null,true);
            set = new Setting { TestFixture=!Environment.GetCommandLineArgs().Contains("--auto"), SoundEnabled=false, BackgroundMusicEnabled=false };
            session = new FishingSession(store,()=>pet,new Random(28),fixture:()=>set.TestFixture);
        }
        window = new FishingWindow(store,set,null,session) { ShowActivated=false, ShowInTaskbar=false };
        window.Show();
        window.UpdateLayout();
    }

    static void Assert(bool condition,string message)
    {
        if (!condition) throw new Exception(message);
    }

    static IEnumerable<T> Children<T>(DependencyObject element) where T : DependencyObject
    {
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
        {
            var child=VisualTreeHelper.GetChild(element,i);
            if (child is T item) yield return item;
            foreach (var nested in Children<T>(child)) yield return nested;
        }
    }
    static T[] Body<T>() where T : DependencyObject
    {
        window.UpdateLayout();
        return Children<T>(window.Body).ToArray();
    }
    static void Click(Button button)
    {
        window.UpdateLayout();
        Assert(button.IsVisible && button.IsEnabled,"Button unavailable "+button.Name+" "+button.Content);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        window.UpdateLayout();
    }
    static void Select(string name) => Click(Body<Button>().FirstOrDefault(b=>b.Content as string==name)
        ?? throw new Exception($"Button {name} missing in {window.PanelTitle.Text}; buttons={string.Join("|",Body<Button>().Select(b=>b.Content?.ToString()))}; state={session.Manual.State}"));
    static void SkipStory()
    {
        for (int i=0; i<16 && window.Overlay.IsVisible && Body<Button>().Any(b=>b.Content as string=="跳过对话");i++)
            Select("跳过对话");
    }
    static async Task Wait(Func<bool> condition,int limit=100)
    {
        while (!condition() && limit-->0) await Task.Delay(25);
        Assert(condition(),"Timed out "+session.Manual.State+" "+window.PanelTitle.Text);
    }

    static async Task Shot(string name,int delay=240)
    {
        await Task.Delay(delay);
        window.UpdateLayout();
        var root=window.Root;
        var bitmap=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(root);
        var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"shots"));
        using var stream=File.Create(Path.Combine(dir.FullName,name+".png"));
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        png.Save(stream);
    }

    static async Task StoryCheck()
    {
        Assert(window.PanelTitle.Text==StoryCatalog.PrologueTitle && Body<Image>().Count(i=>i.Source!=null)==2,"Prologue");
        await Shot("story-prologue",1100);
        var prologue = StoryCatalog.PrologueLines;
        Assert(prologue.Length >= 2,"Prologue lines");
        Assert(Body<TextBlock>().Any(t=>t.Text==prologue[0]),"Prologue first line");
        Select("继续");
        Assert(Body<TextBlock>().Any(t=>t.Text==prologue[1]),"Prologue second line");
        Select("上一幕");
        Assert(Body<TextBlock>().Any(t=>t.Text==prologue[0]),"Prologue previous line");
        Select("继续");
        for (int i=1;i<prologue.Length;i++)
        {
            Assert(Body<TextBlock>().Any(t=>t.Text==prologue[i]),"Story line "+i);
            Select("继续");
        }
        Assert(Body<Image>().Length==1 && Body<Image>()[0].Source!=null,"chapter illustration");
        await Shot("story-ch1-intro",620);
        SkipStory();
        Click(window.DiaryButton);
        var labels=Body<TextBlock>().Select(t=>t.Text).ToList();
        Assert(labels.Count(t=>t=="未获得")==14 && labels.Count(t=>t=="未解锁")==2,"Locked chapters");
        Assert(labels.Any(t=>t=="终局收集") && labels.Any(t=>t=="三鱼王拓印") &&
            labels.Any(t=>t=="首卷原生鱼 0/30 · 三鱼王 0/3") && labels.Count(t=>t=="未记录")==3,
            "Endgame collection locked");
        Assert(labels.Any(t=>t.Contains("等级 "+JournalRules.Level(session.Journal.Experience))&&t.Contains("章节进度")),"Diary level");
        Assert(!labels.Any(t=>t.Contains(StoryCatalog.Chapters[1].Title)),"Spoiler");
        await Shot("story-diary");
        int seenCount=session.Journal.Story?.SeenEvents.Count??0;
        int rewardCount=session.Journal.Story?.ClaimedRewards.Count??0;
        var replay=Body<Button>().FirstOrDefault(b=>(b.Content as string)==StoryCatalog.PrologueTitle);
        Assert(replay!=null,"Replay button");
        Click(replay);
        Assert(window.PanelTitle.Text==StoryCatalog.PrologueTitle && Body<Image>().Length==2,"Replay prologue");
        Assert(Body<TextBlock>().Any(t=>t.Text==prologue[0]),"Replay first line");
        Assert(Body<Button>().Any(b=>(b.Content as string)=="上一幕" && !b.IsEnabled),"Replay previous disabled");
        Select("跳过对话");
        Assert(window.PanelTitle.Text=="远游渔记","Back to diary after replay");
        Assert((session.Journal.Story?.SeenEvents.Count??0)==seenCount && (session.Journal.Story?.ClaimedRewards.Count??0)==rewardCount,"Replay side effects");
        Click(window.ClosePanel);
        Click(window.BookButton);
        Assert(Body<TextBlock>().Count(t=>t.Text=="未发现")==10,"Book stage zero");
        await Shot("book");
        Click(window.ClosePanel);
        window.Close();
        var stamp=new DateTimeOffset(2026,12,20,12,0,0,TimeSpan.FromHours(8));
        ModStorage.Update(j=>{
            foreach(var species in Species.All)
                j.Codex.Add(new CodexEntry(species.Id,1,500,stamp,0,true,stamp));
            j.Story??=new StoryState();
            j.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
            j.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
            j.Story.CompletedChapters.Add(StoryCatalog.Ch3Id);
            j.Story.CompletedChapters.Add(StoryCatalog.EpilogueEvent);
            StoryEngine.Evaluate(j,store.Current,stamp);
            return true;
        });
        Open();
        SkipStory();
        Click(window.DiaryButton);
        var endgameLabels=Body<TextBlock>().Select(t=>t.Text).ToList();
        Assert(endgameLabels.Any(t=>t=="首卷原生鱼 30/30 · 三鱼王 3/3"),"Endgame progress");
        Assert(endgameLabels.Count(t=>t.Contains("已记录"))==3,"Endgame recorded");
        Assert(endgameLabels.Any(t=>t.Contains("远游执笔人")),"Endgame reward title");
        Assert(Body<Image>().Count(i=>i.Source!=null)==3,"Endgame illustrations");
        Assert(endgameLabels.Any(t=>t.Contains(StoryCatalog.AfterwordTitle)) &&
            Body<Button>().Any(b=>(b.Content as string)==StoryCatalog.AfterwordTitle),"Afterword diary section and replay");
        window.Scroll.ScrollToEnd();
        await Shot("story-endgame");
        var afterwordReplay=Body<Button>().First(b=>(b.Content as string)==StoryCatalog.AfterwordTitle);
        Click(afterwordReplay);
        Assert(window.PanelTitle.Text==StoryCatalog.AfterwordTitle &&
            Body<TextBlock>().Any(t=>t.Text==StoryCatalog.AfterwordLines[0]),"Afterword replay");
        await Shot("story-afterword");
        Select("跳过对话");
        Assert(window.PanelTitle.Text=="远游渔记","Back to diary after afterword replay");
        Click(window.ClosePanel);
        Console.WriteLine("PASS story, gallery, diary, book and endgame collection");
    }

    static async Task StoryGallery()
    {
        window.Close();
        var events=new (string Id,string Shot,int Frames)[]{
            ("vol1.prologue","prologue",2),
            ("vol1.ch1.intro","ch1-intro",1),
            ("vol1.ch1.complete","ch1-complete",1),
            ("vol1.ch2.intro","ch2-intro",1),
            ("vol1.ch2.complete","ch2-complete",1),
            ("vol1.ch3.intro","ch3-intro",1),
            ("vol1.ch3.complete","ch3-complete",1),
            ("vol1.epilogue","epilogue",2),
            ("vol1.afterword","afterword",1),
            ("vol1.multiplayer.intro","multiplayer-intro",1),
            ("keepsake:lake_bottle","keepsake-lake",1),
            ("keepsake:creek_diary","keepsake-creek",1),
            ("keepsake:coast_key","keepsake-coast",1)
        };
        foreach(var item in events){
            ModStorage.Update(j=>{
                j.Story??=new StoryState();
                foreach(var notice in j.Story.PendingNotices) if(notice!=null) j.Story.SeenEvents.Add(notice.Id);
                j.Story.PendingNotices.Clear();
                j.Story.SeenEvents.Remove(item.Id);
                j.Story.PendingNotices.Add(new StoryNotice(item.Id,"gallery",DateTimeOffset.Now));
                return true;
            });

            Open();
            Assert(Body<Image>().Count(i=>i.Source!=null)==item.Frames,item.Id);
            await Shot("story-gallery-"+item.Shot,1050);
            window.Close();
        }
        Console.WriteLine("PASS story gallery 13 events / 15 frames");
    }

    static async Task Performance()
    {
        await Task.Delay(1200);
        using var p=Process.GetCurrentProcess();
        var start=p.TotalProcessorTime;
        var clock=Stopwatch.StartNew();
        await Task.Delay(5000);
        p.Refresh();
        Console.WriteLine($"Ready 5s CPU={(p.TotalProcessorTime-start).TotalSeconds/clock.Elapsed.TotalSeconds:P1} of one core, WS={p.WorkingSet64/1048576d:F1} MiB private={p.PrivateMemorySize64/1048576d:F1} MiB DPI={VisualTreeHelper.GetDpi(window).PixelsPerDip}");
        Assert(!AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetName().Name.Contains("WebView")),"Browser loaded");
    }

    static async Task Stability(bool hold)
    {
        var refs=new List<WeakReference>();
        var peers=new List<AutomationPeer>();
        for(int i=0;i<20;i++)
        {
            if (hold)
            {
                var parent=UIElementAutomationPeer.CreatePeerForElement(window);
                parent.GetChildren();
                peers.Add(UIElementAutomationPeer.CreatePeerForElement(window.Act));
                peers.Add(UIElementAutomationPeer.CreatePeerForElement(window.SiteName));
            }
            refs.Add(new WeakReference(window));
            window.Close();
            Open();
            await Task.Delay(60);
        }
        for(int i=0;i<8 && refs.Any(r=>r.IsAlive);i++)
        {
            await Task.Delay(200);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        }
        Console.WriteLine($"20 reopens, peers={peers.Count}, alive={refs.Count(r=>r.IsAlive)}");
        Assert(!refs.Any(r=>r.IsAlive),"Window retained");
        GC.KeepAlive(peers);
    }

    static object PrivateField(object target, string name) =>
        typeof(FishingWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target);

    static async Task AudioLifecycle()
    {
        window.Close();
        foreach (var site in new[] { "lake", "creek", "coast" })
            foreach (var boss in new[] { false, true })
                Assert(File.Exists(Path.Combine(AppContext.BaseDirectory, "Art", "Audio",
                    FishingWindow.BackgroundMusicFile(site, boss))), $"Missing BGM {site} boss={boss}");
        store = new ContentStore();
        store.Refresh(FisherPlugin.PacksRoot, null, true);
        set = new Setting
        {
            TestFixture = true,
            SoundEnabled = true,
            SoundVolume = 1,
            BackgroundMusicEnabled = true,
            BackgroundMusicVolume = 2
        };
        session = new FishingSession(store, () => pet, new Random(28), fixture: () => true);
        var windows = new List<WeakReference>();
        var players = new List<WeakReference>();
        var sites = new[] { "lake", "creek", "coast" };
        for (int i = 0; i < 12; i++)
        {
            Open(false);
            await Task.Delay(120);
            var splash = PrivateField(window, "splash");
            var caught = PrivateField(window, "caught");
            Assert(splash != null && caught != null, "Bite and catch sound players preloaded on window open");
            players.Add(new WeakReference(splash));
            players.Add(new WeakReference(caught));
            string before = sites[i % sites.Length];
            string after = sites[(i + 1) % sites.Length];
            session.SiteId = before;
            window.NotifySettingsChanged();
            await Task.Delay(80);
            var current = PrivateField(window, "bgm");
            Assert(current != null, "Background music player created");
            players.Add(new WeakReference(current));
            session.SiteId = after;
            window.NotifySettingsChanged();
            await Task.Delay(100);
            var outgoing = PrivateField(window, "bgmOutgoing");
            Assert(outgoing != null, "Old background music player kept only for crossfade");
            players.Add(new WeakReference(outgoing));
            players.Add(new WeakReference(PrivateField(window, "bgm")));
            windows.Add(new WeakReference(window));
            window.Close();
            await Task.Delay(30);
        }
        window = null;
        for (int i = 0; i < 10 && (windows.Any(r => r.IsAlive) || players.Any(r => r.IsAlive)); i++)
        {
            await Task.Delay(200);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        int aliveWindows = windows.Count(r => r.IsAlive);
        int alivePlayers = players.Count(r => r.IsAlive);
        Console.WriteLine($"audio lifecycle: 12 reopens with scene crossfade, windowsAlive={aliveWindows}, playersAlive={alivePlayers}");
        Assert(aliveWindows == 0, "Audio-enabled window retained");
        Assert(alivePlayers == 0, "Background music MediaPlayer retained after close");
    }

    static void Sample(string root)
    {
        var folder=Directory.CreateDirectory(Path.Combine(root,"ModData","Fisher","Packs","example.river"));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"pack.json"),Path.Combine(folder.FullName,"pack.json"));
        foreach (var name in new[]{"pet/wait_0","pet/wait_1","pet/cast","fish/amber","rod/reed","bait/mayfly"})
        {
            var path=Path.Combine(folder.FullName,"assets",name+".png");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.Copy(Path.Combine(AppContext.BaseDirectory,"Art","Fish","00.png"),path);
        }
    }
    sealed class AutoRandom : Random
    {
        int doubles;
        public override double NextDouble()
        {
            doubles++;
            // Attempt 1: choose tier/fish (2), wait (1), success (1) = 4 NextDouble calls.
            // Attempt 2: choose (2), wait (1), success (1) = call 8; force that attempt to miss.
            return doubles == 8 ? .99 : .5;
        }
        public override int Next(int maxValue) => maxValue == 200 ? 1 : 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    static async Task Automatic()
    {
        Click(window.AutoButton);
        Assert(!Body<Button>().Single().IsEnabled,"Device gate");
        Click(window.ClosePanel);
        window.Close();
        ModStorage.Update(j=>{j.Experience=5000; j.Coins=1000; j.Rods.Add(new(ContentSnapshot.SeaRod, 360)); return true;});
        set.Rod = ContentSnapshot.SeaRod;
        double clock=0;
        var status=pet;
        set.TestFixture=true;
        session=new FishingSession(store,()=>status,new AutoRandom(),()=>clock,()=>true);
        void Advance(int n){while(n-->0){ clock++; session.Pulse(); }}
        Open(false);
        Click(window.SiteButton);
        Click(Body<Button>()[2]);
        Assert(session.SiteId=="coast","Coast");
        await Shot("coast");
        Click(window.SiteButton);
        Click(Body<Button>()[1]);
        Click(window.AutoButton);
        Assert(Body<RadioButton>().Any(b=>b.IsChecked==true && (b.Content?.ToString() ?? "").StartsWith("30")),"Default duration");
        await Shot("auto-setup");
        Select("开始钓鱼");
        Assert(session.Running && !window.Act.IsEnabled && !window.BaitButton.IsEnabled,"Automatic");
        Click(window.Pause);
        Assert(session.Pause==PauseReason.User && window.ShopButton.IsEnabled,"pause");
        await Shot("auto-paused");
        Click(window.Pause);
        Advance(6);
        await Shot("auto-bite");
        Advance(2);
        Assert(session.Caught==1 && session.LastCatchImage!=null,"Auto catch");
        await Shot("auto-land");
        Advance(8);
        Assert(session.Attempts==2 && session.Caught==1 && session.LastCatchImage==null,"Auto miss");
        window.Close();
        Advance(3);
        Open(false);
        Assert(session.AttemptElapsed==3 && session.Running,"Reattach");
        window.Close();
        Advance(45);
        Assert(session.Caught==ModStorage.Load().Inventory.Count,"Background catch");
        status=pet with { Activity=PauseReason.Sleeping };
        Advance(1);
        Open(false);
        Assert(session.Pause==PauseReason.Sleeping && session.SiteId=="creek","Sleep");
        status=pet;
        Advance(30);
        Assert(session.Pause==PauseReason.None,"Resume");
        Click(window.Stop);
        SkipStory();
        window.Input(true);window.Input(false);
        Assert(session.Manual.State==Phase.Waiting,"Manual takeover");
        Console.WriteLine("PASS automatic controls, catch/miss, close, sleep and reattach");
    }

    static void OrdersCheck()
    {
        Click(window.OrderButton);
        Assert(window.PanelTitle.Text=="每日委托","Order panel title");
        var accept = Body<Button>().Where(b=>(b.Content as string)=="接取").ToArray();
        Assert(accept.Length==3,"Three daily orders available");
        foreach (var button in accept)
        {
            var parent = VisualTreeHelper.GetParent(button) as FrameworkElement;
            Assert(parent is StackPanel && Grid.GetColumn(parent)==1 && parent.HorizontalAlignment==HorizontalAlignment.Right,
                "Order action buttons are placed on the right");
        }
        Click(accept[0]);
        Assert(Body<TextBlock>().Any(t=>t.Text=="已接取委托"),"Order accepted notice");
        var submit = Body<Button>().FirstOrDefault(b=>(b.Content as string)=="提交渔获");
        Assert(submit!=null,"Accepted order shows submit button");
        Click(submit);
        Assert(window.PanelTitle.Text=="选择要提交的鱼","Order submit panel");
        Assert(Body<TextBlock>().Any(t=>t.Text=="没有符合条件的鱼。"),"Empty eligible fish notice");
        Click(window.ClosePanel);
        Assert(window.PanelTitle.Text=="每日委托","Back to order panel");
        Click(window.ClosePanel);
        Console.WriteLine("PASS order panel, right-aligned buttons, accept and empty submit selection");
    }

    static async Task Interaction()
    {
        OrdersCheck();
        Click(window.SiteButton);
        Assert(Body<Button>().Length==3 && !Body<Button>()[1].IsEnabled,"Site locks");
        Click(Body<Button>()[0]);
        await Shot("map0");
        var lake=store.Current.SiteAt("lake");
        foreach (var (sky,name) in new[] { (3,"rain"), (4,"fog") })
        {
            window.Lake.Configure(store.Current,lake,sky,"vup",set,window.Actions);
            await Shot(name);
        }
        set.ReduceMotion=true;
        set.ShowOperationHints=false;
        set.HighContrastHints=true;
        set.ShowChargePercent=false;
        window.NotifySettingsChanged();
        window.Input(true);
        Assert(!window.Hint.IsVisible && !window.Percent.IsVisible && window.Charge.Background==Brushes.Black,"Visual settings");
        window.Act.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount) { RoutedEvent=Mouse.LostMouseCaptureEvent });
        set.ReduceMotion=false;
        set.ShowOperationHints=true;
        set.HighContrastHints=false;
        set.ShowChargePercent=true;
        window.NotifySettingsChanged();
        window.Width=700; window.Height=470;
        await Shot("compact");
        window.Width=1000; window.Height=680;
        Click(window.ModeButton);
        Click(Body<Button>()[2]);
        Assert(!window.AutoButton.IsEnabled && set.FishingMode==FishingMode.Hard,"mode");
        Click(window.ModeButton);
        Assert(Body<TextBlock>().Any(t=>t.Text.Contains("自定义参数可在设置中调整")),"Custom settings hint");
        Assert(!Body<TextBox>().Any(),"Custom settings moved out of mode panel");
        await Shot("modes");
        Click(Body<Button>()[4]);
        Assert(set.FishingMode==FishingMode.Custom && !window.Overlay.IsVisible,"Custom mode applies directly");
        Assert(set.CustomWaitMin==8 && set.CustomWaitMax==20,"Custom settings unchanged in mode panel");
        Click(window.ModeButton); Click(Body<Button>()[0]);
        set.ShowPredictionRing=true;
        window.NotifySettingsChanged();
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
            { RoutedEvent=Mouse.PreviewMouseDownEvent };
        window.Act.RaiseEvent(down);
        Assert(window.Act.IsMouseCaptured && window.Charge.IsVisible,"Mouse capture and charge");
        window.Act.ReleaseMouseCapture();
        Assert(!window.Charge.IsVisible && session.Manual.State==Phase.Ready,"Lost capture cancels");
        window.Input(true);
        await Shot("charge",525);
        Assert(window.Charge.IsVisible && window.ChargeFill.Width>0,"Charge");
        window.WindowState=WindowState.Minimized;
        await Task.Delay(150);
        window.WindowState=WindowState.Normal;
        await Task.Delay(200);
        Assert(!window.Charge.IsVisible && session.Manual.State==Phase.Ready,"Minimize cancels");
        window.Close();
        ModStorage.Update(j=>{j.Experience=5000; j.Coins=1000; return true;});
        Sample(ExtensionValue.BaseDirectory);
        Open();
        SkipStory();
        Assert(store.Current.Fish.Length==31,"External pack");
        Assert(window.LevelCount.Text==JournalRules.Level(session.Journal.Experience).ToString(),"Main page level");
        Click(window.ShopButton);
        Assert(Body<TextBlock>().Any(t=>t.Text=="渔币兑换桌宠币") &&
            Body<TextBlock>().Any(t=>t.Text.StartsWith("当前兑换倍率：1 渔币 = ")) &&
            Body<TextBlock>().Any(t=>t.Text.StartsWith("今日额度：")),
            "Shop host exchange section");
        Assert(Body<TextBlock>().Any(t=>t.Text=="请先在设置中开启本体金钱联动"),"Shop exchange off hint");
        Assert(Body<Border>().Any(b=>b.Child is TextBox && b.CornerRadius.TopLeft > 0),"Styled exchange input");
        var exchange = Body<Button>().FirstOrDefault(b=>(b.Content as string)=="兑换");
        Assert(exchange!=null,"Exchange button in shop");
        Click(exchange);
        Assert(Body<TextBlock>().Any(t=>t.Text=="请先在设置中开启本体金钱联动"),"Exchange click off notice");
        await Shot("shop");
        Click(Body<Button>().First(b=>b.IsEnabled && b.Content.ToString()=="购买 (40)"));
        Select("确认购买");
        Assert(session.Journal.Coins==960,"Shop purchase");
        Click(window.ClosePanel);
        Click(window.RodButton); Click(Body<Button>()[5]);
        Click(window.BaitButton); Click(Body<Button>()[5]);
        Assert(window.RodImage.Source!=null && window.BaitImage.Source!=null,"External icons");
        window.Input(true);window.Input(false);
        await Shot("refused");
        Select("更换鱼饵"); Click(window.ClosePanel);
        window.Input(true);window.Input(false);
        Select("仍然抛竿");
        Assert(session.Manual.State==Phase.NoBite,"Refusal");
        window.Input(true);window.Input(false);
        Assert(session.Manual.State==Phase.Retrieved,"Retrieve");
        Select("收起");
        Click(window.SiteButton); Click(Body<Button>()[1]);
        Click(window.BookButton);
        Assert(Body<TextBlock>().Count(t=>t.Text=="未发现")==11,"External book");
        Click(window.ClosePanel);
        await Task.Delay(380);
        window.Input(true); await Task.Delay(500); window.Input(false);
        Assert(session.Manual.State==Phase.Waiting,$"Cast state={session.Manual.State} panel={window.PanelTitle.Text} bait={set.Bait} site={session.SiteId}");
        await Shot("casting",600);
        await Wait(()=>session.Manual.State==Phase.Bite,900);
        window.Input(true);
        Assert(session.Manual.State==Phase.Fighting && window.Gauge.Visibility==Visibility.Visible,"Fight");
        var gradient=(LinearGradientBrush)window.Range.Background;
        Assert(Math.Abs(gradient.GradientStops[^1].Offset-.74)<.001,"External bands");
        var shot=Shot("fight");
        for(int i=0;i<1800 && session.Manual.State==Phase.Fighting;i++)
        {
            if (session.Manual.Tension>54) window.Input(false);
            if (session.Manual.Tension<46) window.Input(true);
            await Task.Delay(25);
        }
        await shot;
        window.Input(false);window.Input(true);window.Input(false);
        Assert(session.Manual.State==Phase.Caught && session.Journal.Inventory.Count==1 && Body<Image>().Single().Source!=null,"Landing");
        await Shot("result");
        Select("收起");
        SkipStory();
        Click(window.BagButton);
        Select("解锁");Select("按重量");
        await Shot("bag");
        Assert(!session.Journal.Inventory.Single().Locked,"Unlock");
        Click(window.ClosePanel);
        window.Close();
        string path=Path.Combine(FisherPlugin.PacksRoot,"example.river","pack.json");
        File.Move(path,path+".off");
        Open();
        Click(window.BookButton);
        Assert(Body<TextBlock>().Any(t=>t.Text.Contains("未安装的鱼种")),"Missing pack");
        window.Close();
        File.Move(path+".off",path);
        Open();
        Assert(store.Current.Fish.Length==31 && !session.Journal.Inventory.Single().Locked,"Restore pack");
        Click(window.BagButton);
        var check=Body<CheckBox>().Single();
        check.IsChecked=true;check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Select("出售所选");Select("确认出售");
        Assert(session.Journal.Inventory.Count==0 && session.Journal.Coins>960,"Sale");
        Click(window.ClosePanel);
        long coinsAfterSale=session.Journal.Coins;
        var customDef=store.Current.Fish.First(f=>f.SaveId=="03");
        var customFish=session.Settlement.Commit(Guid.NewGuid(),customDef,new Random(1),FishOrigin.Manual,
            null,"lake",null,false,FishingMode.Custom);
        Assert(customFish!=null && customFish.Origin==FishOrigin.Custom,"Custom catch for UI");
        Click(window.BagButton);
        Assert(Body<TextBlock>().Any(t=>t.Text.Contains("闲时练竿的插曲")),"Custom donation story hint");
        Assert(Body<TextBlock>().Any(t=>t.Text=="仅可捐赠"),"Custom fish donate-only tag");
        var customCheck=Body<CheckBox>().Single();
        customCheck.IsChecked=true;customCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(!Body<Button>().First(b=>(string)b.Content=="出售所选").IsEnabled,"Custom fish sale disabled");
        await Shot("bag-custom");
        Select("捐赠所选");
        Assert(window.PanelTitle.Text=="确认捐赠" && Body<TextBlock>().Any(t=>t.Text.Contains("渡口放流池")),"Donate confirm");
        Select("确认捐赠");
        Assert(session.Journal.Inventory.Count==0 && session.Journal.Coins==coinsAfterSale,"Donate yields no coins");
        Assert(Body<TextBlock>().Any(t=>t.Text=="已捐赠 1 条自定义渔获，不获得渔币。"),"Donate notice");
        Click(window.ClosePanel);
        SkipStory();
        window.Input(true);window.Input(false);window.Input(true);
        Assert(session.Manual.State==Phase.Escaped,"Early");
        Console.WriteLine("PASS modes, charge, site locks, shop, gear, refusal, external fish, bands, landing, lock, reinstall, sale, early");
    }

    [STAThread] static int Main(string[] args)
    {
        ExtensionValue.BaseDirectory=Directory.CreateTempSubdirectory("fisher-ui-").FullName;
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/VPet-Simulator.Core;component/Display/Theme.xaml")});
        app.Dispatcher.InvokeAsync(async ()=>
        {
            try
            {
                Open();
                await Task.Delay(200);
                Assert(window.Lake.LoadedScene,"Scene");
                if (args.Contains("--audio-lifecycle")) await AudioLifecycle();
                else if (args.Contains("--multiplayer")) await MultiplayerUiCheck.Run(store, set);
                else if (args.Contains("--story-only")) await StoryCheck();
                else if (args.Contains("--story-gallery")) await StoryGallery();
                else
                {
                    SkipStory();
                    if (args.Contains("--auto")) await Automatic();
                    else if (args.Contains("--hold-peers")) await Stability(true);
                    else if (args.Contains("--perf")) await Performance();
                    else
                    {
                        if (!args.Contains("--interaction-only")) { await Stability(false); await Stability(false); }
                        await Interaction();
                    }
                }
                app.Shutdown(0);
            }
            catch(Exception e){Console.WriteLine(e);app.Shutdown(1);}
        });
        return app.Run();
    }
}
