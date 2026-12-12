using System.IO;
using System.Linq;
using System.Text.Json;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.Fisher;

internal static class ModStorage
{
    public static Journal Load()
    {
        var file = Path.Combine(ExtensionValue.GetMODStorage("Fisher"), "journal.json");
        if (!File.Exists(file)) return new();
        var journal = JsonSerializer.Deserialize<Journal>(File.ReadAllBytes(file));
        if (journal is not { Version: 1, Catches: not null } || journal.Catches.Any(f => f == null))
            throw new InvalidDataException();
        return journal;
    }

    public static void Save(Journal journal)
    {
        var directory = ExtensionValue.GetMODStorage("Fisher");
        var file = Path.Combine(directory, "journal.json");
        var temp = Path.Combine(directory, "journal.json.tmp");
        var backup = Path.Combine(directory, "journal.json.bak");
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(journal));
        if (File.Exists(file)) File.Replace(temp, file, backup);
        else File.Move(temp, file);
    }
}
