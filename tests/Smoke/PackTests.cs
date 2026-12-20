using System;
using System.IO;
using System.Linq;
using VPet.Plugin.Fisher;

internal static class PackTests
{
    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("fisher-test-");
        try
        {
            var folder = root.CreateSubdirectory("example.river");
            string manifest = Path.Combine(folder.FullName, "pack.json");
            string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "pack.json"));
            void Reject(string json, string field)
            {
                File.WriteAllText(manifest, json);
                var scan = PackLoader.Scan(root.FullName);
                if (scan.Packs.Any(p=>p.Id == folder.Name) || !scan.Issues.Any(i => i.Folder == folder.Name && i.Path == field))
                    throw new Exception(field + " " + string.Join(";", scan.Issues));
            }
            Reject(source, "$.animations[0].actions.wait.frames[0].image");
            foreach (var name in new[]{"pet/wait_0", "pet/wait_1", "pet/cast", "fish/amber", "rod/reed", "bait/mayfly"})
            {
                string path = Path.Combine(folder.FullName, "assets", name + ".png");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(Path.Combine(AppContext.BaseDirectory,"sample.png"),path);
            }
            Reject(source.Replace("assets/fish", "../fish"), "$.fish[0].image");
            Reject(source.Replace("\"reed\"", "\"amber_dace\""), "$.rods[0].id");
            Reject(source.Replace("\"api\": 1", "\"api\": 1,\"api\":1"), "$.api");
            Reject(source.Replace("yellowRight", "yellowLeft"), "$.rods[0].yellowLeft");
            Reject(source.Replace("0.8,", "1e999,"), "$.fish[0].bandFactor");
            Reject(source.Replace("120, 850", "851, 850"), "$.fish[0].grams");
            Reject(source.Replace("850, \"feet", "1, \"feet"), "$.animations[0].actions.wait.frames[0].ms");
            Reject(source.Replace("\"vup\"", "\"*\""), "$.animations[0].petId");
            Reject(new string(' ',1048577), "$");
            string bad = Path.Combine(root.CreateSubdirectory("bad.pack").FullName, "pack.json");
            File.WriteAllText(manifest, source);
            File.WriteAllText(bad, source);
            if (PackLoader.Scan(root.FullName).Packs.Count > 0) throw new Exception("Conflicting sources");
            File.WriteAllText(bad, "{");
            var loaded = PackLoader.Scan(root.FullName);
            if (loaded.Packs.Single().Images.Count != 6 || loaded.Issues.Count != 1) throw new Exception("Isolation");
            var store = new ContentStore();
            File.WriteAllText(manifest, source.Replace("example.river:amber_dace", "example.river:typo"));
            store.Refresh(root.FullName, null, true);
            if (store.Current.Fish.Length != 30 || store.Current.Issues.Length != 2) throw new Exception("Local typo");
            File.WriteAllText(manifest, source.Replace("\"core:bread\": 0", "\"bad.pack:extra\": 2, \"core:bread\": 0"));
            store.Refresh(root.FullName, null, false);
            if (store.Current.Fish.Length != 30 || !store.Pending) throw new Exception("Not idle");
            store.Publish();
            var old = store.Current;
            var amber = old.At("creek").Last();
            var extRod = old.Rods.Single(r => r.Id == "example.river:reed");
            var extBait = old.Baits.Single(b => b.Id == "example.river:mayfly");
            if (extRod.Builtin || extRod.MaxDurability != 100 || extRod.RepairPrice != 20 || extRod.Price != 0 ||
                extBait.Builtin || extBait.UsesPerPortion != 20 || extBait.Price != 40 || extBait.FreeRefill ||
                amber.Builtin || amber.Behavior != FishBehavior.Legacy || amber.Period != 2 || amber.Amplitude != .25 ||
                amber.Wear != 1 || amber.PriceBase != BuiltinRules.PriceBase[amber.Rank] ||
                amber.XpBase != BuiltinRules.XpBase[amber.Rank] || amber.LandingPref != Landing.Any ||
                amber.PreferredBait != null || extBait.DefaultRate != 0 ||
                BaitResolver.Rate(amber, extBait) != 1.5)
                throw new Exception("API 1 compatibility defaults");
            SessionTests.Extension(store);
            if (old.Fish.Length != 31 || old.At("lake").Count()!=10 || amber.Name.Text("ja", null) != "琥珀溪哥" ||
                amber.Name.Text("en", null) != "Amber Dace" || !old.Issues.Any(i=>i.Warning) || amber.BaitRates.ContainsKey("bad.pack:extra"))
                throw new Exception("Optional target or language fallback");
            Directory.CreateDirectory(Path.Combine(root.FullName,"bad.pack","assets"));
            File.Copy(Path.Combine(AppContext.BaseDirectory,"sample.png"),Path.Combine(root.FullName,"bad.pack","assets","extra.png"));
            File.WriteAllText(bad, """
                {"api":1,"id":"bad.pack","version":"1.0.0","name":{"zh-Hans":"补充"},"baits":[
                {"id":"extra","name":{"zh-Hans":"饵","zh-Hant":"餌"},"icon":"assets/extra.png","defaultRate":1,"fishRates":{"example.river:amber_dace":0}}]}
                """);
            store.Refresh(root.FullName, null, true);
            var extraBait = store.Current.Baits.Single(b => b.Id == "bad.pack:extra");
            if (store.Current.Issues.Count(i=>i.Warning && i.Path.EndsWith("desktopGraph")) != 2 || store.Current.Fish.Last().BaitRates["bad.pack:extra"] != 2 ||
                extraBait.Name.Text("zh-Hant",null)!="餌" || extraBait.Name.Text("ja",null)!="饵" || extraBait.FishRates[amber.Id] != 0 ||
                store.Current.OpenImage(amber.Image) != null || old.OpenImage(amber.Image) == null) throw new Exception("Two-pass resolution");
            var protocol=new ActionProtocol();
            var one=old.Animations.Single();
            var two=one with { Id="another.pack:wait" };
            if (ActionProtocol.Select([one,two],"vup","")!=null || ActionProtocol.Select([one,two],"vup",two.Id)!=two ||
                ActionProtocol.Select([one],"VUP",one.Id)!=null || protocol.Resolve(one,"other","cast")!=null ||
                protocol.Resolve(one,"vup","charge") is not {Key:"wait",Loop:true,DesktopGraph:null,Frames.Length:2} ||
                new ActionProtocol((pet,key)=>pet=="vup" && key=="ExampleRiver_Cast").Resolve(one,"vup","cast").DesktopGraph==null)
                throw new Exception("Action selection");
            int events=0;
            protocol.Changed+=e=>events++;
            foreach(string key in "ready charge cast wait nibble hook reel land miss end".Split(' ')) protocol.Emit(old,"vup","",key);
            var last=protocol.Current;
            protocol.Emit(old,"other","","ready");
            if(events!=11 || protocol.Current.Session==last.Session || protocol.IsCurrent(last) || protocol.Current.Clip!=null) throw new Exception("Stale binding");
            var current=protocol.Current;
            protocol.Cancel();
            if(protocol.IsCurrent(current)) throw new Exception("Cancelled action");
            Console.WriteLine("PASS pet selection, desktop allowlist, fallback, ten actions, stale sessions");
            store.Refresh(root.FullName, new System.Collections.Generic.HashSet<string>{"example.river"}, true);
            if (store.Current.Fish.Length!=30 || !store.Current.Issues.Single().Warning) throw new Exception("Disable");
            Console.WriteLine("PASS snapshot, 31 species, language fallback and cross-pack references");
            File.WriteAllText(Path.Combine(folder.FullName,"assets/fish/amber.png"), "broken");
            Reject(source, "$.fish[0].image");
            Console.WriteLine("PASS pack schema, PNG, limits, conflicts and isolation");
        }
        finally { root.Delete(true); }
    }
}
