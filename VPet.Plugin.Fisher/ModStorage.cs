using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.Fisher;

internal static class ModStorage
{
    static readonly object writer = new();

    // Different host windows can share ModData/Fisher. Never replace the file with a stale view.
    public static Journal Append(FishInstance fish)
    {
        lock (writer)
        {
            var journal = Load();
            if (journal.Catches.Any(c => c.Id == fish.Id)) return journal;
            journal.Catches.Add(fish);
            Save(journal);
            return journal;
        }
    }

    static bool Valid(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 129) return false;
        if (id.Length == 2) return id[0] is >= '0' and <= '2' && id[1] is >= '0' and <= '9';
        return id.IndexOf(':') is >0 and <=80 && !id.StartsWith("core.", System.StringComparison.Ordinal) &&
            Regex.IsMatch(id,@"\A[a-z][a-z0-9_-]{0,30}(\.[a-z][a-z0-9_-]{0,30})+:[a-z][a-z0-9_-]{0,47}\z");
    }
    static void Validate(Journal journal)
    {
        if (journal is not { Version: 1, Catches: not null } || journal.Catches.Any(f => f == null || !Valid(f.SpeciesId)))
            throw new InvalidDataException();
    }

    public static Journal Load()
    {
        var file = Path.Combine(ExtensionValue.GetMODStorage("Fisher"), "journal.json");
        if (!File.Exists(file)) return new();
        var journal = JsonSerializer.Deserialize<Journal>(File.ReadAllBytes(file));
        Validate(journal);
        return journal;
    }

    public static void Save(Journal journal)
    {
        Validate(journal);
        var directory = ExtensionValue.GetMODStorage("Fisher");
        var file = Path.Combine(directory, "journal.json");
        var temp = Path.Combine(directory, "journal.json.tmp");
        var backup = Path.Combine(directory, "journal.json.bak");
        var legacy = Path.Combine(directory,"journal.pre-0.3.2.json");
        if (journal.Catches.Any(f=>f.SpeciesId.Length > 2) && !File.Exists(legacy))
        {
            // Preserve the exact prior v1 bytes. A first-ever external catch gets an empty v1 fallback.
            var prior = File.Exists(file) ? File.ReadAllBytes(file) : JsonSerializer.SerializeToUtf8Bytes(new Journal());
            var original = JsonSerializer.Deserialize<Journal>(prior);
            Validate(original);
            if (original.Catches.Any(f=>f.SpeciesId.Length > 2))
                prior = JsonSerializer.SerializeToUtf8Bytes(new Journal { Catches=original.Catches.Where(f=>f.SpeciesId.Length==2).ToList() });
            File.WriteAllBytes(legacy+".tmp",prior);
            File.Move(legacy+".tmp",legacy);
        }
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(journal));
        if (File.Exists(file)) File.Replace(temp, file, backup);
        else File.Move(temp, file);
    }
}
