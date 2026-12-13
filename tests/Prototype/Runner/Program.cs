using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using VPet.Plugin.Fisher;
class Program
{
    static FishingWindow window;
    static async Task Until(Func<bool> check,int seconds=20){
        var clock=Stopwatch.StartNew();
        while(!check()){
            if(window.Error!=null || clock.Elapsed.TotalSeconds>seconds)throw new Exception(window.Error??"Timeout in "+window.State);
            await Task.Delay(20);
        }
    }
    static Task<string> JS(string code)=>window.View.ExecuteScriptAsync(code);
    static async Task Shot(string name){
        await Task.Delay(120);
        using var stream=File.Create(Path.Combine("docs","images",name+".png"));
        await window.View.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
    }
    static async Task Input(string action){
        await JS("send('"+action+"')");
        await Task.Delay(30);
    }
    static async Task Check(){
        await Until(()=>window.LoadedPage);
        Console.WriteLine("WebView2 "+window.View.Environment.BrowserVersionString);
        await Input("down");await Task.Delay(410);await Input("up");
        await Until(()=>window.State=="Waiting");
        await Task.Delay(620);await Shot("06-lake");
        var frames=await JS("frames");await Task.Delay(1000);
        Console.WriteLine("Frames in ~1s: "+(int.Parse(await JS("frames"))-int.Parse(frames)));
        await Until(()=>window.State=="Bite");await Input("down");
        await Until(()=>window.State=="Fighting");await Shot("06-fight");
        bool held=true;
        while(window.State=="Fighting"){
            if(held && window.Tension>55){await Input("up");held=false;}
            if(!held && window.Tension<46){await Input("down");held=true;}
            await Task.Delay(25);
        }
        await Task.Delay(400);
        await JS("send('up');send('down');send('up')");
        await Shot("06-result");
        if(window.Count!=1 || window.State!="Caught" || await JS("card.open")!="true")throw new Exception("result lock");
        await JS("$('#x').click();send('down');send('up')");await Task.Delay(450);
        if(window.State!="Ready" || await JS("card.open")!="false")throw new Exception("dismiss");
        window.Width=690;window.Height=470;await Task.Delay(400);
        await Input("down");await Input("up");await Input("down");await Input("up");
        await Task.Delay(450); Console.WriteLine(await JS("$('p').textContent"));
        if(window.State!="Escaped")throw new Exception("early hook");
        await JS("$('#ok').click()");await Until(()=>window.State=="Ready");
        foreach(var scenario in new[]{"试探","错过","太松","断了"}){
            await Task.Delay(440);
            await Input("down");await Input("up");
            if(scenario=="试探"){
                for(int i=0;i<300 && await JS("!!game.test")!="true";i++) await Task.Delay(50);
                await Input("down");
            }else{
                await Until(()=>window.State=="Bite");
                if(scenario!="错过")await Input("down");
                if(scenario=="太松")await Input("up");
            }
            await Until(()=>window.State=="Escaped"||window.State=="Broken");
            await Task.Delay(440);
            string message=await JS("$('p').textContent");Console.WriteLine(message);
            if(!message.Contains(scenario))throw new Exception("Wrong failure: "+scenario);
            await JS("card.dispatchEvent(new Event('cancel',{cancelable:true}))");
            await Until(()=>window.State=="Ready");
        }
        Console.WriteLine("PASS: cast, bite, reel, result input lock, dismiss, resize, early hook");
    }
    [STAThread] static int Main(string[] args){
        var app=new Application();window=new FishingWindow();
        if(args.Length==1 && args[0]=="--check")window.Loaded+=async (_,_)=>{
            try{await Check();app.Shutdown(0);}
            catch(Exception e){Console.WriteLine(e);app.Shutdown(1);}
        };
        return app.Run(window);
    }
}

