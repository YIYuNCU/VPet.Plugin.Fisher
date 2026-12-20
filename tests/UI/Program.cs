using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using Microsoft.Web.WebView2.Wpf;
using VPet.Plugin.Fisher;
using Microsoft.Web.WebView2.Core;

class Program
{
    static FishingWindow window;
    static bool retained;
    static WebView2 Browser => (WebView2)window.FindName("Browser");
    static FishingWindow NewTestWindow()
    {
        var store = new ContentStore();
        store.Refresh(FisherPlugin.PacksRoot, null, true);
        return new FishingWindow(store, new Setting { TestFixture = true });
    }
    static Task<string> JS(string script) => Browser.ExecuteScriptAsync(script);
    static async Task Wait(string condition, int limit=480, bool skipStory = true)
    {
        for(int i=0;i<limit;i++){
            if(skipStory && Browser.CoreWebView2!=null &&
                await JS("(()=>{const d=document.querySelector('#storyDialog');if(d&&d.open){const b=d.querySelector('#storySkipBtn');if(b)b.click();return true}return false})()") == "true"){ await Task.Delay(50); continue; }
            if(Browser.CoreWebView2!=null && await JS("(()=>{try{return !!("+condition+")}catch{return false}})()") == "true")return;
            await Task.Delay(50);
        }
        throw new TimeoutException(condition);
    }
    static async Task StoryCheck()
    {
        await Wait("photo && !loading && config && info.storyEvent && info.storyEvent.id==='vol1.prologue' && $('#storyDialog').open", 600, false);
        await Wait("document.querySelectorAll('#storyStage .storyFrame').length===2 && [...document.querySelectorAll('#storyStage .storyFrame')].every(i=>i.naturalWidth>0)", 300, false);
        if(string.IsNullOrWhiteSpace(await JS("$('#storyTitle').textContent"))) throw new Exception("Story title missing");
        await Shot("story-prologue");
        int lineCount=int.Parse(await JS("info.storyEvent.lines.length"));
        if(lineCount<2) throw new Exception("Story lines missing");
        for(int i=0;i<lineCount-1;i++){
            await JS("$('#storyNext').click()");
            await Wait($"storyIndex==={i+1}",100,false);
        }
        await Shot("story-prologue-last");
        await JS("$('#storyNext').click()");
        await Wait("$('#storyDialog').open && info.storyEvent && info.storyEvent.id==='vol1.ch1.intro'",300,false);
        await Wait("document.querySelectorAll('#storyStage .storyFrame').length===1 && document.querySelector('#storyStage .storyFrame').naturalWidth>0",300,false);
        await Shot("story-ch1-intro");
        await JS("$('#storySkipBtn').click()");
        await Wait("!$('#storyDialog').open && !info.storyEvent",300,false);
        await JS("$('#diary').click()");
        await Wait("$('#diaryDialog').open && document.querySelectorAll('#diaryBody .diaryChapter').length===3 && document.querySelectorAll('#diaryBody .objective').length===3 && document.querySelectorAll('#diaryBody .collectible').length===11 && document.querySelectorAll('#diaryBody .diaryChapter.locked').length===2",200,false);
        await Wait("info.story.chapters.filter(c=>!c.unlocked).length===2 && info.story.chapters.filter(c=>!c.unlocked).every(c=>!c.title&&!c.npc&&!c.clue&&!c.review&&c.objectives.length===0&&c.rewards.length===0) && !info.story.epilogue.unlocked && !info.story.epilogue.title && info.story.epilogue.lines.length===0 && info.story.collectibles.every(c=>!c.owned&&!c.name&&!c.description) && [...document.querySelectorAll('#diaryBody .diaryChapter.locked')].every(c=>!c.querySelector('.diaryNpc,.diaryClue,.diaryReview,.objectiveBox,.rewardBox'))",200,false);
        await Shot("story-diary");
        await JS("$('#diaryDialog .close').click()");
        await Wait("!$('#diaryDialog').open",100,false);
        await JS("$('#book').click()");
        await Wait("menu.open && menu.className==='book' && [...menu.querySelectorAll('.items button')].some(b=>b.classList.contains('stage-0')) && info.cards[0].name==='' && info.cards[0].clue.length>0",200,false);
        await Wait("[...menu.querySelectorAll('img')].every(i=>i.naturalWidth>0)",200,false);
        await Shot("story-book");
        await JS("menu.close()");
        Console.WriteLine("PASS story prologue frames, continue/skip, diary and three-stage book");
    }
    static async Task StoryGallery()
    {
        if(window!=null) window.Close();
        var events=new (string Id,string Shot,int Frames)[]{
            ("vol1.prologue","prologue",2),
            ("vol1.ch1.intro","ch1-intro",1),
            ("vol1.ch1.complete","ch1-complete",1),
            ("vol1.ch2.intro","ch2-intro",1),
            ("vol1.ch2.complete","ch2-complete",1),
            ("vol1.ch3.intro","ch3-intro",1),
            ("vol1.ch3.complete","ch3-complete",1),
            ("vol1.epilogue","epilogue",2),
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
            window=NewTestWindow();window.Show();
            await Wait($"photo && !loading && config && $('#storyDialog').open && info.storyEvent && info.storyEvent.id==='{item.Id}'",600,false);
            await Wait($"document.querySelectorAll('#storyStage .storyFrame').length==={item.Frames} && [...document.querySelectorAll('#storyStage .storyFrame')].every(i=>i.naturalWidth>0)",300,false);
            await Task.Delay(1100);
            await Shot("story-gallery-"+item.Shot);
            window.Close();
            await Task.Delay(100);
        }
        Console.WriteLine("PASS story gallery 11 events and 13 frames");
    }
    static async Task RetentionProbe()
    {
        await Wait("photo && !loading && config && info.cards.length===10 && petReady");
        await Stability();
        if(retained) throw new Exception("Closed window retained");
        Console.WriteLine("PASS retention probe");
    }
    static async Task Shot(string name){
        await Task.Delay(300);
        var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"shots"));
        using var stream=File.Create(Path.Combine(dir.FullName,name+".png"));
        await Browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
    }
    static async Task Stability()
    {
        await JS("send('down')");await Wait("game.held");
        await JS("window.dispatchEvent(new Event('blur'));send('up')");
        await Wait("!game.held && game.state==='Ready'");
        await JS("send('down')");await Wait("game.held");
        window.WindowState=WindowState.Minimized;
        await Task.Delay(650);
        window.WindowState=WindowState.Normal;
        await Wait("!game.held && !paused && game.state==='Ready'");
        await JS("send('down')");await Wait("game.held");
        Browser.Reload();
        await Task.Delay(600);
        await Wait("photo && !game.held && game.state==='Ready'");
        await JS("send('down');send('up')");await Wait("game.state==='Waiting'");
        window.WindowState=WindowState.Minimized;
        await Task.Delay(13000);
        window.WindowState=WindowState.Normal;
        await Wait("!paused && game.state==='Waiting'",40);
        Console.WriteLine("PASS blur, minimize, reload, 13s pause");
        await ReopenWindows(false);
    }

    static AutomationPeer[] ChildPeers()
    {
        var parent = UIElementAutomationPeer.CreatePeerForElement(window);
        parent.GetChildren();
        var browser = UIElementAutomationPeer.FromElement(Browser);
        var notice = UIElementAutomationPeer.FromElement((UIElement)window.FindName("Notice"));
        if (browser?.GetParent() != parent) throw new Exception("Browser not connected to window automation tree");
        if (notice?.GetParent() != parent) throw new Exception("Notice not connected to window automation tree");
        return [browser, notice];
    }

    static async Task ReopenWindows(bool holdPeers)
    {
        var refs=new List<WeakReference>();
        // Simulate a UI Automation client that outlives closed child peers.
        var peers = holdPeers ? new List<AutomationPeer>() : null;
        await Wait("lastFrame>0");
        for(int n=1;n<=20;n++){
            if (peers != null) peers.AddRange(ChildPeers());
            refs.Add(new WeakReference(window));
            window.Close();
            window=NewTestWindow();window.Show();
            if(n<20 && n%5==1) { await Task.Delay(25); continue; }
            await Wait("photo && !loading && config && info.cards.length===10 && petReady && lastFrame>0");
            await Task.Delay(300);
            if(n%5==0){
                await Task.Delay(250);
                GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                string alive=string.Join(",",Enumerable.Range(0,n).Where(i=>refs[i].IsAlive));
                Console.WriteLine($"reopens={n} alive=[{alive}] privateMiB={Process.GetCurrentProcess().PrivateMemorySize64/1048576}");
            }
        }
        // WPF and WebView2 post cleanup work to the dispatcher after Closed.
        for(int n=0; n<10 && refs.Any(r=>r.IsAlive); n++){
            await Task.Delay(500);
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        }
        Console.WriteLine($"After drain: {refs.Count(r=>r.IsAlive)} retained; {Application.Current.Windows.Count} WPF windows");
        if(refs.Any(r=>r.IsAlive) && int.TryParse(Environment.GetEnvironmentVariable("FISHER_RETENTION_PAUSE_MS"),out var pauseMs) && pauseMs>0){
            var marker=Path.Combine(AppContext.BaseDirectory,"retention-pid.txt");
            File.WriteAllText(marker,Environment.ProcessId.ToString());
            Console.WriteLine($"PAUSED_FOR_DUMP pid={Environment.ProcessId}");
            await Task.Delay(pauseMs);
            try{File.Delete(marker);}catch{}
        }
        foreach(var r in refs){
            if(r.Target is not FishingWindow old)continue;
            foreach(var field in typeof(FishingWindow).GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)){
                if(field.FieldType==typeof(System.Windows.Threading.DispatcherTimer))
                    Console.WriteLine($"{field.Name} enabled={((System.Windows.Threading.DispatcherTimer)field.GetValue(old)).IsEnabled}");
                if(field.Name=="disposed")Console.WriteLine($"browser disposed={field.GetValue(old)}");
            }
        }
        retained|=refs.Any(r=>r.IsAlive);
        GC.KeepAlive(peers);
    }
    static void Sample(string root)
    {
        var folder=Directory.CreateDirectory(Path.Combine(root,"ModData","Fisher","Packs","example.river"));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"pack.json"),Path.Combine(folder.FullName,"pack.json"));
        foreach (var name in new[]{"pet/wait_0","pet/wait_1","pet/cast","fish/amber","rod/reed","bait/mayfly"})
        {
            var path=Path.Combine(folder.FullName,"assets",name+".png");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.Copy(Path.Combine(AppContext.BaseDirectory,"Web","Fish","00.png"),path);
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
        await JS("$('#auto').click()");
        await Wait("setup.open && $('#begin').disabled");
        window.Close();
        ModStorage.Update(j => { j.Experience = 5000; return true; });
        var store = new ContentStore();
        var set = new Setting { TestFixture = true };
        var pet = new PetStatus(new object(), "");
        double clock = 0;
        var session = new FishingSession(store, () => pet, new AutoRandom(), () => clock, () => set.TestFixture);
        void Advance(int count) { for (int i=0;i<count;i++) { clock++; session.Pulse(); } }
        void Open()
        {
            window = new FishingWindow(store,set,null,session);
            window.Show();
        }
        Open();
        await Wait("photo && autoState.available && !loading");
        await JS("send('site creek')");
        await Wait("info.site===1 && !loading");
        await JS("$('#auto').click()");
        await Wait("setup.open && $('input[name=length]:checked').value==='30'");
        await Shot("auto-setup");
        await JS("window.stale=viewId+' '+roundId+' stop';$('#rare').click();$('#begin').click()");
        await Wait("autoState.running && $('#act').disabled && $('#bait').disabled");
        await JS("host.postMessage(stale);send('down');send('site lake');$('#pause').click()");
        await Wait("autoState.reason && info.site===1 && !game.held && !autoMotion");
        await Shot("auto-paused");
        await JS("$('#pause').click()");
        await Wait("autoMotion && autoPose(autoMotion.start+200).u<1 && autoPose(lastFrame).u===1");
        Advance(6);
        await Wait("autoPose(lastFrame).state==='Bite'");
        await Shot("auto-bite");
        await Wait("autoPose(lastFrame).state==='Fighting' && !card.open && game.state==='Ready'");
        Advance(2);
        await Wait("autoState.caught===1 && autoPose(lastFrame).fish?.naturalWidth>0 && !card.open");
        await Shot("auto-land");
        await Wait("autoState.attempts===1 && autoPose(lastFrame).state==='Waiting'");
        Advance(1);
        await Wait("autoState.elapsed===1 && autoPose(autoMotion.start+1000).u<1 && autoPose(autoMotion.start+1300).u===1");
        Advance(7);
        await Wait("autoState.attempts===2 && autoState.caught===1 && autoPose(lastFrame).state==='Reel' && !autoPose(lastFrame).fish");
        window.Close();
        Advance(3);
        Open();
        await Wait("photo && autoState.elapsed===3 && autoPose(lastFrame).u===1 && !autoMotion.reel");
        Console.WriteLine("PASS automatic cast, bite, fight, landing, recast, miss and mid-round reattach");
        var stale = await JS("viewId");
        window.Close();
        if (Application.Current.Windows.Count!=0 || !session.Running) throw new Exception("Window retained or session stopped");
        Advance(45);
        if (session.Caught < 1 || session.Caught != ModStorage.Load().Inventory.Count) throw new Exception("Background catch");
        pet=pet with {Activity=PauseReason.Sleeping};
        Advance(1);
        Open();
        await Wait($"photo && autoState.reason && info.site===1 && info.count==={session.Caught}");
        await JS($"host.postMessage({stale}+' '+roundId+' stop')");
        await Shot("auto-reopen");
        if (!session.Running || session.Pause!=PauseReason.Sleeping) throw new Exception("Old view command");
        pet=pet with {Activity=PauseReason.None};
        Advance(30);
        await Wait("autoState.running && !autoState.reason");
        await JS("$('#stop').click()");
        await Wait("!autoState.running && !autoMotion && !$('#act').disabled && !$('#report').hidden");
        await JS("send('down');send('up')");
        await Wait("game.state==='Waiting'");
        Console.WriteLine("PASS automatic controls, stale commands, pause, no-window settlement, sleep and reattach, stop and manual takeover");
    }
    static async Task Run()
    {
        if (Environment.GetCommandLineArgs().Contains("--story-only")) { await StoryCheck(); return; }
        if (Environment.GetCommandLineArgs().Contains("--story-gallery")) { await StoryGallery(); return; }
        if (Environment.GetCommandLineArgs().Contains("--retention-stress")) { await RetentionProbe(); return; }
        await Wait("photo && !loading && config && info.cards.length===10 && petReady");
        Console.WriteLine(await JS("[config.sites,labels['图鉴'],info.count,info.unsaved]"));
        var initial=int.Parse(await JS("info.count"));
        if (Environment.GetCommandLineArgs().Contains("--auto")) { await Automatic(); return; }
        if (Environment.GetCommandLineArgs().Contains("--hold-browser-peers"))
        {
            await ReopenWindows(true);
            if (retained) throw new Exception("Browser automation peer retained closed window");
            return;
        }
        if (!Environment.GetCommandLineArgs().Contains("--interaction-only"))
        {
            await Stability();
            await Stability();
        }
        await JS("$('#site').click()");
        await Wait("menu.open && $('.items').children.length===3 && $('.items').children[1].disabled && $('.items').children[2].disabled");
        await JS("$('.items').children[0].click()");
        await Wait("info.site===0 && !loading && info.cards[0].id==='core:00'");
        await JS("$('#bait').click();$('.items').children[0].click()");
        await Wait("info.bait==='core:bread'");
        await Shot("map0");
        window.Close();
        ModStorage.Update(j => { j.Experience = 5000; return true; });
        Sample(VPet_Simulator.Windows.Interface.ExtensionValue.BaseDirectory);
        window=NewTestWindow();window.Show();
        await Wait("photo && !loading && info.total===31");
        await Wait("petMode==='external' && petReady");
        await JS("$('#rod').click();$('.items').children[5].click()");
        await Wait("info.rod==='example.river:reed'",80);
        await Wait("$('#rod img').naturalWidth>0",80);
        await JS("$('#bait').click();$('.items').children[5].click()");
        await Wait("info.fit==='Refused' && !$('#notice').hidden");
        await JS("send('down');send('up')");
        await Wait("refusal.open && document.activeElement===$('#change')");
        await Shot("refused");
        await JS("$('#change').click()");
        await Wait("menu.open && !game.confirm");
        await JS("menu.close();send('down');send('up')");
        await Wait("refusal.open");
        await JS("$('#force').click()");
        await Wait("game.state==='NoBite' && !game.test");
        await JS("send('down');send('up')");
        await Wait($"card.open && game.state==='Retrieved' && info.count==={initial}");
        await JS("$('#ok').click()");
        await Wait("!card.open && game.state==='Ready'");
        await JS("$('#site').click();$('.items').children[1].click()");
        await Wait("info.cards.length===11 && !loading && info.fit==='Partial' && info.cards[10].id==='example.river:amber_dace'");
        await JS("$('#book').click()");
        await Wait("menu.open && [...menu.querySelectorAll('img')].every(i=>i.naturalWidth>0)");
        await Shot("book");
        await JS("menu.close();send('down')");await Task.Delay(500);await JS("send('up')");
        await Wait("game.state==='Waiting'");await Task.Delay(600);await Shot("casting");
        await Wait("game.state==='Bite'");await JS("send('down')");await Wait("game.state==='Fighting'");
        await JS("window.reel=setInterval(()=>{if(game.state!=='Fighting')clearInterval(window.reel);else if(game.tension>54&&game.held)send('up');else if(game.tension<46&&!game.held)send('down')},25)");
        await Wait("game.edges.join(',')==='30.8,42,58,74' && $('#range').style.getPropertyValue('--d')==='74%'");
        await Shot("fight");
        await Wait("card.open",900);
        await JS("send('up');send('down');send('up')");
        await Wait($"game.state==='Caught' && game.result.id==='example.river:amber_dace' && info.count==={initial+1} && !info.unsaved && $('#card img').naturalWidth>0");
        await Shot("result");
        await JS("$('#card .close').click()");
        await Wait("!card.open && game.state==='Ready' && !game.held");
        await JS("$('#bag').click()");
        await Wait("bagDialog.open && info.inventory.length===" + (initial+1) + " && document.querySelectorAll('#bagList .bag-item').length===" + (initial+1));
        await JS("$('#bagList .lock').click()");
        await Wait("info.inventory.some(f=>f.speciesId==='example.river:amber_dace' && f.locked===false)");
        await JS("$('#bagTools [data-sort=weight]').click();$('#bagDialog .close').click()");
        await Wait("!bagDialog.open");
        var grams=await JS("info.cards[10].best");
        window.Close();
        string manifest=Path.Combine(VPet_Simulator.Windows.Interface.ExtensionValue.BaseDirectory,"ModData","Fisher","Packs","example.river","pack.json");
        File.Move(manifest,manifest+".off");
        window=NewTestWindow();window.Show();
        await Wait($"photo && info.total===30 && info.missing[0].best==={grams} && info.missing[0].count===1");
        window.Close();
        File.Move(manifest+".off",manifest);
        window=NewTestWindow();window.Show();
        await Wait($"info.count==={initial+1} && photo && info.missing.length===0");
        await JS("send('site creek')");
        await Wait($"!loading && info.cards[10].best==={grams} && info.cards[10].count===1");
        if(await JS("info.inventory.find(f=>f.speciesId==='example.river:amber_dace').locked") != "false") throw new Exception("Lock did not persist");
        Console.WriteLine("PASS uninstall and reinstall with count and weight intact");
        await JS("send('down');send('up');send('down')");
        await Wait("card.open && game.state==='Escaped'");
        Console.WriteLine("PASS scenes, 31 species, rod, bait, zero-bite, bands, guide, catch, double-click, journal reload, early hook");
        if(retained) throw new Exception("Closed window retained");
    }
    [STAThread] static int Main(){
        VPet_Simulator.Windows.Interface.ExtensionValue.BaseDirectory=Directory.CreateTempSubdirectory("fisher-ui-").FullName;
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/VPet-Simulator.Core;component/Display/Theme.xaml")});
        app.Dispatcher.InvokeAsync(async ()=>{
            window=NewTestWindow();window.Show();
            try{await Run();app.Shutdown(0);}
            catch(Exception e){Console.WriteLine(e);try{if(Browser.CoreWebView2!=null)Console.WriteLine(await JS("[info.rod,info.bait,info.fit,game.state,$('#rod img').src]"));}catch{}app.Shutdown(1);}
        });
        return app.Run();
    }
}
