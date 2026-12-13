using System;
using System.IO;
using System.Linq;
using VPet.Plugin.Fisher;

var testRoot = VPet_Simulator.Windows.Interface.ExtensionValue.Root;
VPet_Simulator.Windows.Interface.ExtensionValue.Current = testRoot.CreateSubdirectory("automatic");
PackTests.Run();
SessionTests.Run();
VPet_Simulator.Windows.Interface.ExtensionValue.Current = testRoot;

var content = new ContentSnapshot(new([],[]));
var bamboo = content.Rods[0];
var bread = content.Baits[0];
var standard = content.Fish[1];
foreach (var left in Enumerable.Range(1,26))
foreach (var right in Enumerable.Range(1,30))
foreach (var k in new[]{.5m,.8m,1m,1.1m})
{
    var b = BandResolver.Resolve(new Scene(left,1), bamboo with {YellowRight=right}, standard with {BandFactor=k});
    if (b.A<10 || b.D>94 || b.B+b.C!=100 || b.Drain(b.A)!=12 || b.Drain(b.B)!=18 || b.Drain(b.C)!=18 || b.Drain(b.D)!=12 ||
        b.Drain(b.A-.001)!=0 || b.Drain(b.D+.001)!=0 || b.Drain(b.B-.001)!=12 || b.Drain(b.C+.001)!=12 ||
        b.A!=(double)(50-(10+left)*k) || b.D!=(double)(50+(10+right)*k)) throw new Exception("Bands");
}
foreach(var (site,right,k,expected) in new[]{(0,15,1m,new Bands(25,40,60,75)),(1,15,1m,new Bands(30,40,60,75)),
    (1,20,1m,new Bands(30,40,60,80)),(1,20,.8m,new Bands(34,42,58,74))})
    if (BandResolver.Resolve(Scene.At(site), bamboo with {YellowRight=right}, standard with {BandFactor=k}) != expected) throw new Exception("Example");
var zero = bread with {DefaultRate=0};
var lake = new Waters(0,bread.Id,0,false,false);
var refused = BaitResolver.Filter([standard],zero);
var special = standard with { BaitRates=standard.BaitRates.Add(bread.Id,2) };
if (BaitResolver.Filter([],zero).Fit!=Fit.Empty || refused.Fit!=Fit.Refused || refused.CanStart ||
    BaitResolver.Resolve(content,lake with {Bait="missing"}).Fit!=Fit.Invalid || BaitResolver.Filter([special,standard],zero).Fit!=Fit.Partial ||
    BaitResolver.Rate(special,zero)!=2 || BaitResolver.Rate(special,bread with {FishRates=bread.FishRates.Add(special.Id,0)})!=0 ||
    BaitResolver.Rate(standard,bread)!=1) throw new Exception("Bait priority");
foreach(bool manual in new[]{true,false})
{
    var r = new FishingRound();
    r.Cast(content,lake,bamboo,refused,Random.Shared);
    if (r.State!=Phase.Ready) throw new Exception("Unconfirmed");
    r.Cast(content,lake,bamboo,refused,Random.Shared,true);
    if (manual) r.Press();
    else
    {
        r.Tick(29.99,false);
        if (r.State!=Phase.NoBite || r.TestingBait) throw new Exception("NoBite");
        r.Tick(.01,false);
    }
    if (r.State!=Phase.Retrieved || r.CatchCount!=0 || r.Target!=null) throw new Exception("Retrieve");
}
Console.WriteLine("PASS 3120 bands, four examples, bait priority, no-bite confirmation/retrieve/timeout");

FishingRound Bite()
{
    var round = new FishingRound();
    round.Cast(content,lake,bamboo,BaitResolver.Filter([standard],bread),new Random(123));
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
if (!Waters.At(2,bread.Id,local).BossAllowed || Waters.At(2,bread.Id,local.AddMinutes(30)).BossAllowed || Waters.At(2,bread.Id,local.AddHours(3)).BossAllowed) throw new Exception("Tide or dusk");
if (Waters.At(1,bread.Id,local) != Waters.At(1,bread.Id,local.AddMinutes(29))) throw new Exception("Weather");
if (Species.All.Length!=30 || Species.All.Select(f=>f.Id).Distinct().Count()!=30) throw new Exception("Catalog");
var rng = new Random(123);
for (int site=0; site<3; site++)
{
    var bait = content.Baits[2-site];
    var w = new Waters(site,bait.Id,2,true,true);
    var eligible = BaitResolver.Resolve(content,w);
    var normal = BaitResolver.Resolve(content,w with { DawnOrDusk=false });
    if (BaitResolver.Resolve(content,w,true).Matches.Any(m=>m.Fish.Rank==5)) throw new Exception("Automatic king");
    var seen = new int[10];
    for (int i=0;i<50000;i++)
    {
        var fish = eligible.Choose(rng).Fish;
        if (!fish.Sites.Contains(site) || normal.Choose(rng).Fish.Rank==5) throw new Exception("Wrong pool");
        seen[int.Parse(fish.SaveId)%10]++;
    }
    if(seen.Min()==0) throw new Exception("Missing species");
    foreach (var fish in content.At(site))
    {
        var r = new FishingRound();
        r.Cast(content,w,bamboo,BaitResolver.Filter([fish],bait),rng);
        for(int i=0;i<180 && r.State==Phase.Waiting;i++) r.Tick(.1,false);
        r.Press();
        for(int i=0;i<1200;i++) r.Tick(1d/30,r.Tension<50);
        if (r.CatchCount!=1) throw new Exception("Uncatchable " +fish.Id);
    }
}
var root = VPet_Simulator.Windows.Interface.ExtensionValue.Root;
var file = Path.Combine(root.FullName,"Fisher","journal.json");
var book=new Journal();
var caught=new FishInstance(Guid.NewGuid(),"01",500,DateTimeOffset.Now,true);
book.Catches.Add(caught);
ModStorage.Save(book);
book.Catches.Add(caught with { Id=Guid.NewGuid() });
ModStorage.Save(book);
if(ModStorage.Load().Catches.Count!=2 || System.Text.Json.JsonSerializer.Deserialize<Journal>(File.ReadAllBytes(file+".bak")).Catches.Single()!=caught) throw new Exception("Journal");
Console.WriteLine("Weather, tides, 300000 draws, all 30 fights, journal and backup passed");
string legacy=Path.Combine(root.FullName,"Fisher","journal.pre-0.3.2.json");
var before=File.ReadAllBytes(file);
var external=caught with { Id=Guid.NewGuid(), SpeciesId="example.river:amber_dace" };
book.Catches.Add(external);
Directory.CreateDirectory(legacy);
try { ModStorage.Save(book); throw new Exception("Should fail backup"); }
catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
if (!File.ReadAllBytes(file).SequenceEqual(before)) throw new Exception("Overwritten");
Directory.Delete(legacy);
ModStorage.Save(book);
book.Catches.Add(external with { Id=Guid.NewGuid(), Grams=824 });
ModStorage.Save(book);
if(!File.ReadAllBytes(legacy).SequenceEqual(before) || ModStorage.Load().Catches[2]!=external) throw new Exception("Missing pack or backup");
foreach(string id in new[]{"core:01", "30", "example.river:../test", "core.fake:fish", "x", ""})
{
    book.Catches[0]=caught with {SpeciesId=id};
    File.WriteAllBytes(file,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(book));
    try { ModStorage.Load(); throw new Exception("Corrupt id"); } catch(InvalidDataException) { }
}
root.Delete(true);
Console.WriteLine("PASS external IDs, backup failure, immutable legacy backup, malformed journal");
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
