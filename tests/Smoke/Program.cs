using System;
using System.IO;
using System.Linq;
using VPet.Plugin.Fisher;

PackTests.Run();

static FishingRound Bite()
{
    var round = new FishingRound();
    round.Cast(new Waters(0,0,0,false,false), Species.All[1], .5);
    for (int n = 0; n < 130 && round.State == Phase.Waiting; n++) round.Tick(0.1, false);
    if (round.State != Phase.Bite) throw new Exception("No bite");
    return round;
}
var timeout = Bite();
timeout.Tick(3.3, false);
if (timeout.State != Phase.Escaped) throw new Exception("Timeout");
foreach (bool hold in new[] { true, false })
{
    var r = Bite();
    r.Press();
    r.Tick(6, hold);
    if (r.State != (hold ? Phase.Broken : Phase.Escaped)) throw new Exception("Tension limits");
}
foreach (int fps in new[] { 15, 30, 60 })
{
    var r = Bite();
    r.Press();
    for (int i = 0; i < 6 * fps; i++) r.Tick(1.0 / fps, r.Tension < 50);
    if (r.State != Phase.Caught || r.CatchCount != 1) throw new Exception("Catch");
}
Console.WriteLine("6 checks passed");

var local = new DateTime(2026,12,12,17,0,0);
if (!Waters.At(2,0,local).BossAllowed || Waters.At(2,0,local.AddMinutes(30)).BossAllowed || Waters.At(2,0,local.AddHours(3)).BossAllowed) throw new Exception("Tide or dusk");
if (Waters.At(1,1,local) != Waters.At(1,1,local.AddMinutes(29))) throw new Exception("Weather");
if (Species.All.Length!=30 || Species.All.Select(f=>f.Id).Distinct().Count()!=30) throw new Exception("Catalog");
var rng = new Random(123);
for (int site=0; site<3; site++)
{
    var w = new Waters(site,2-site,2,true,true);
    var seen = new int[10];
    for (int i=0;i<50000;i++)
    {
        var fish = w.Choose(rng,.5);
        if (fish.Index/10!=site || (w with { DawnOrDusk=false }).Choose(rng,.5).Rank==5) throw new Exception("Wrong pool");
        seen[fish.Index%10]++;
    }
    if(seen.Min()==0) throw new Exception("Missing species");
    foreach (var fish in Species.All.Skip(site*10).Take(10))
    {
        var r = new FishingRound();
        r.Cast(w,fish,.5);
        for(int i=0;i<130 && r.State==Phase.Waiting;i++) r.Tick(.1,false);
        r.Press();
        for(int i=0;i<1200;i++) r.Tick(1d/30,r.Tension<50);
        if (r.CatchCount!=1) throw new Exception("Uncatchable " +fish.Id);
    }
}
var file = Path.Combine(AppContext.BaseDirectory,"ModData","Fisher","journal.json");
var book=new Journal();
var caught=new FishInstance(Guid.NewGuid(),"01",500,DateTimeOffset.Now,true);
book.Catches.Add(caught);
ModStorage.Save(book);
book.Catches.Add(caught with { Id=Guid.NewGuid() });
ModStorage.Save(book);
if(ModStorage.Load().Catches.Count!=2 || System.Text.Json.JsonSerializer.Deserialize<Journal>(File.ReadAllBytes(file+".bak")).Catches.Single()!=caught) throw new Exception("Journal");
Console.WriteLine("Weather, tides, 300000 draws, all 30 fights, journal and backup passed");
// Verify that the original v0.2 catalog and the new typed data are identical.
var fixture = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory,"Fish.psv"));
if (fixture.Length != Species.All.Length) throw new Exception("Catalog length changed");
for (int i=0; i<fixture.Length; i++)
{
    var fields = fixture[i].Split('|');
    if (Species.All[i] != new Species(i,fields[0],int.Parse(fields[3]),int.Parse(fields[4])))
        throw new Exception("Incompatible species id " + i);
}
Console.WriteLine("Catalog matches v0.2 save IDs and weights");
