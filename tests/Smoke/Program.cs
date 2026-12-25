using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using VPet.Plugin.Fisher;

var testRoot = VPet_Simulator.Windows.Interface.ExtensionValue.Root;
VPet_Simulator.Windows.Interface.ExtensionValue.Current = testRoot.CreateSubdirectory("automatic");
PackTests.Run();
VPet_Simulator.Windows.Interface.ExtensionValue.Current = testRoot.CreateSubdirectory("session");
SessionTests.Run();
VPet_Simulator.Windows.Interface.ExtensionValue.Current = testRoot;

var content = new ContentSnapshot(new([],[]));
var bamboo = content.Rods[0];
var bread = content.Baits[0];
foreach (var left in Enumerable.Range(1,26))
foreach (var right in Enumerable.Range(1,30))
foreach (var k in new[]{.5m,.8m,1m,1.1m})
{
    var b = BandResolver.Resolve(new Scene(left,1), bamboo with {YellowRight=right}, content.Fish[1] with {BandFactor=k});
    if (b.A<10 || b.D>94 || b.B+b.C!=100 || b.Drain(b.A)!=12 || b.Drain(b.B)!=18 || b.Drain(b.C)!=18 || b.Drain(b.D)!=12 ||
        b.Drain(b.A-.001)!=0 || b.Drain(b.D+.001)!=0 || b.Drain(b.B-.001)!=12 || b.Drain(b.C+.001)!=12 ||
        b.A!=(double)(50-(10+left)*k) || b.D!=(double)(50+(10+right)*k)) throw new Exception("Bands");
}
foreach(var (site,right,k,expected) in new[]{(0,15,1m,new Bands(22,40,60,75)),(1,15,1m,new Bands(26,40,60,75)),
    (1,20,1m,new Bands(26,40,60,80)),(1,20,.8m,new Bands(30.8,42,58,74))})
    if (BandResolver.Resolve(Scene.From(content.SiteAt(site switch { 0 => "lake", 1 => "creek", _ => "coast" })), bamboo with {YellowRight=right}, content.Fish[1] with {BandFactor=k}) != expected) throw new Exception("Example");
if (Scene.From(content.SiteAt("lake")).Left != 18 || Scene.From(content.SiteAt("creek")).Left != 14 || Scene.From(content.SiteAt("coast")).Left != 10 ||
    Scene.From(content.SiteAt("lake")).Pull != 1.0 || Scene.From(content.SiteAt("creek")).Pull != 1.12 || Scene.From(content.SiteAt("coast")).Pull != 1.25) throw new Exception("Scene table");
var zero = bread with {DefaultRate=0};
var lake = new Waters("lake",bread.Id,0,false,false) { Hour = 12 };
var standard = content.Fish[1] with { BaitRates = ImmutableDictionary<string,double>.Empty.Add("core:worm", 1.3) };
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
    round.Cast(content,lake,bamboo,BaitResolver.Filter([standard],bread,lake),new Random(123));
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
if (!new Waters("coast",ContentSnapshot.Shrimp,0,true,true).BossAllowed ||
    new Waters("coast",ContentSnapshot.Shrimp,0,true,false).BossAllowed ||
    new Waters("coast",ContentSnapshot.Shrimp,0,false,true).BossAllowed ||
    Waters.At("coast",ContentSnapshot.Shrimp,local.AddMinutes(29)).HighTide != true ||
    Waters.At("coast",ContentSnapshot.Shrimp,local.AddMinutes(30)).HighTide != false ||
    Waters.At("coast",ContentSnapshot.Shrimp,new DateTime(2026,12,12,19,59,0)).DawnOrDusk != true ||
    Waters.At("coast",ContentSnapshot.Shrimp,new DateTime(2026,12,12,20,0,0)).DawnOrDusk != false ||
    Waters.At("coast",ContentSnapshot.Shrimp,new DateTime(2026,12,12,7,59,0)).DawnOrDusk != true ||
    Waters.At("coast",ContentSnapshot.Shrimp,new DateTime(2026,12,12,8,0,0)).DawnOrDusk != false ||
    Waters.At("creek",bread.Id,new DateTime(2026,12,12,15,0,0)).Slot != Waters.At("creek",bread.Id,new DateTime(2026,12,12,17,59,0)).Slot) throw new Exception("Tide, dusk or weather block");
if (Species.All.Length!=30 || Species.All.Select(f=>f.Id).Distinct().Count()!=30) throw new Exception("Catalog");

DesktopTests.Run();
RulesTests.Run(content);
EconomyTests.Run(content);
JournalTests.Run(content);
UpgradeChainTests.Run(content);
MultiplayerTests.Run(content);
StoryTests.Run(content);
OrdersTests.Run(content);
ModeTests.Run(content);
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
ExtensionTests.Packs();
ExtensionTests.CommissionPacks();
ExtensionTests.Validation();
ExtensionTests.StableSiteIds();
ExtensionTests.CodeApi();
Console.WriteLine("PASS desktop wait/reel/land/miss choreography");
