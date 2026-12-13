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
                if (scan.Packs.Count != 0 || !scan.Issues.Any(i => i.Path == field))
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
            File.WriteAllText(Path.Combine(folder.FullName,"assets/fish/amber.png"), "broken");
            Reject(source, "$.fish[0].image");
            Console.WriteLine("PASS pack schema, PNG, limits, conflicts and isolation");
        }
        finally { root.Delete(true); }
    }
}
