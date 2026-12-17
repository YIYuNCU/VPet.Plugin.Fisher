using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.Fisher;

internal sealed class JournalReadOnlyException(string message) : IOException(message);
internal sealed class JournalFullException() : InvalidOperationException(JournalMessages.Full);

internal static class ModStorage
{
    static readonly object writer = new();
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    const string FileName = "journal.json";
    const string RollingBackupName = "journal.json.bak";
    const string V1BackupName = "journal.v1.backup.json";

    static string Folder => ExtensionValue.GetMODStorage("Fisher");
    static string JournalPath(string folder) => Path.Combine(folder, FileName);
    static string AutoBackupPath(string folder) => Path.Combine(folder, RollingBackupName);
    static string V1BackupPath(string folder) => Path.Combine(folder, V1BackupName);
    static string TempPath(string folder) => Path.Combine(folder, FileName + ".tmp");

    static bool JsonError(Exception e) =>
        e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException;

    static string ReasonKey(Exception e) => e is JsonException or InvalidDataException
        ? JournalMessages.ParseFailed : JournalMessages.ValidationFailed;

    internal static bool ValidSpecies(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 129) return false;
        if (id.Length == 2) return id[0] is >= '0' and <= '2' && id[1] is >= '0' and <= '9';
        return id.IndexOf(':') is > 0 and <= 80 && !id.StartsWith("core.", StringComparison.Ordinal) &&
            Regex.IsMatch(id, @"\A[a-z][a-z0-9_-]{0,30}(\.[a-z][a-z0-9_-]{0,30})+:[a-z][a-z0-9_-]{0,47}\z");
    }

    static void Validate(Journal journal)
    {
        if (journal is not { Version: Journal.CurrentVersion, Revision: Journal.CurrentRevision } ||
            journal.SaveId == Guid.Empty || journal.Sequence < 0 || journal.UpdatedAt == default ||
            journal.Inventory == null || journal.Codex == null)
            throw new InvalidDataException();
        var ids = new HashSet<Guid>();
        foreach (var fish in journal.Inventory)
        {
            if (fish == null || fish.Id == Guid.Empty || !ValidSpecies(fish.SpeciesId) || fish.Grams <= 0 ||
                fish.CaughtAt == default || !Enum.IsDefined(fish.Origin) || !Enum.IsDefined(fish.Location) ||
                !ids.Add(fish.Id))
                throw new InvalidDataException();
        }
        var species = new HashSet<string>();
        var codex = new Dictionary<string, CodexEntry>();
        foreach (var entry in journal.Codex)
        {
            if (entry == null || !ValidSpecies(entry.SpeciesId) || !species.Add(entry.SpeciesId) ||
                entry.Count <= 0 || entry.MaxGrams <= 0 || entry.FirstCaughtAt == default ||
                entry.ShinyCount < 0 || entry.ShinyCount > entry.Count)
                throw new InvalidDataException();
            codex[entry.SpeciesId] = entry;
        }
        foreach (var group in journal.Inventory.GroupBy(f => f.SpeciesId))
        {
            if (!codex.TryGetValue(group.Key, out var entry) || entry.Count < group.Count() ||
                entry.MaxGrams < group.Max(f => f.Grams) || entry.ShinyCount < group.Count(f => f.Shiny))
                throw new InvalidDataException();
        }
    }

    static bool Same(Journal a, Journal b) =>
        a.Version == b.Version && a.Revision == b.Revision && a.SaveId == b.SaveId &&
        a.Sequence == b.Sequence && a.UpdatedAt == b.UpdatedAt &&
        a.Inventory.Count == b.Inventory.Count && a.Codex.Count == b.Codex.Count &&
        a.Inventory.Zip(b.Inventory).All(pair => pair.First == pair.Second) &&
        a.Codex.Zip(b.Codex).All(pair => pair.First == pair.Second);

    static (int Version, int? Revision) ReadHeader(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        if (!document.RootElement.TryGetProperty("Version", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var value))
            throw new InvalidDataException();
        int? revision = null;
        if (document.RootElement.TryGetProperty("Revision", out var declared) &&
            declared.ValueKind == JsonValueKind.Number && declared.TryGetInt32(out var number))
            revision = number;
        return (value, revision);
    }

    static Journal ParseV2(byte[] bytes)
    {
        var journal = JsonSerializer.Deserialize<Journal>(bytes, Json);
        if (journal == null) throw new InvalidDataException();
        Validate(journal);
        return journal;
    }

    static void WriteAtomic(string folder, Journal journal)
    {
        Validate(journal);
        var file = JournalPath(folder);
        var temp = TempPath(folder);
        var backup = AutoBackupPath(folder);
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(journal, Json));
            var staged = ParseV2(File.ReadAllBytes(temp));
            if (!Same(staged, journal)) throw new InvalidDataException();
            if (File.Exists(file)) File.Replace(temp, file, backup);
            else File.Move(temp, file);
            var written = ParseV2(File.ReadAllBytes(file));
            if (!Same(written, journal)) throw new InvalidDataException();
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    static JournalOpen Failed(string reason, string folder)
    {
        bool rolling = false, v1 = false;
        try { rolling = File.Exists(AutoBackupPath(folder)); v1 = File.Exists(V1BackupPath(folder)); } catch { }
        return JournalOpen.Failed(reason, rolling, v1);
    }

    internal static JournalOpen Open(ContentSnapshot snapshot = null)
    {
        lock (writer) return OpenUnlocked(snapshot);
    }

    static JournalOpen OpenUnlocked(ContentSnapshot snapshot)
    {
        string folder;
        try { folder = Folder; } catch { return JournalOpen.Failed(JournalMessages.ValidationFailed, false, false); }
        try
        {
            Directory.CreateDirectory(folder);
            var file = JournalPath(folder);
            bool rolling = File.Exists(AutoBackupPath(folder));
            bool v1 = File.Exists(V1BackupPath(folder));
            if (!File.Exists(file))
                return new(new Journal(), false, "", null, rolling, v1);

            var bytes = File.ReadAllBytes(file);
            (int version, int? revision) header;
            try { header = ReadHeader(bytes); }
            catch (Exception e) when (JsonError(e))
            {
                return JournalOpen.Failed(ReasonKey(e), rolling, v1);
            }
            if (header.version == 1)
                return MigrateUnlocked(folder, bytes, snapshot, rolling, v1);
            if (header.version == 2)
            {
                if (header.revision is > Journal.CurrentRevision)
                    return JournalOpen.Failed(JournalMessages.Future, rolling, v1);
                if (header.revision != Journal.CurrentRevision)
                    return JournalOpen.Failed(JournalMessages.ValidationFailed, rolling, v1);
                try
                {
                    var journal = ParseV2(bytes);
                    return new(journal, false, "", null, rolling, v1);
                }
                catch (Exception e) when (JsonError(e))
                {
                    return JournalOpen.Failed(ReasonKey(e), rolling, v1);
                }
            }
            if (header.version > Journal.CurrentVersion)
                return JournalOpen.Failed(JournalMessages.Future, rolling, v1);
            return JournalOpen.Failed(JournalMessages.ValidationFailed, rolling, v1);
        }
        catch (Exception e) when (JsonError(e))
        {
            return Failed(ReasonKey(e), folder);
        }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class JournalV1
    {
        public int Version { get; set; }
        public List<FishV1> Catches { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class FishV1
    {
        public Guid Id { get; set; }
        public string SpeciesId { get; set; }
        public int Grams { get; set; }
        public DateTimeOffset CaughtAt { get; set; }
        public bool Shiny { get; set; }
    }

    static bool SameV1(FishV1 a, FishV1 b) =>
        a.Id == b.Id && a.SpeciesId == b.SpeciesId && a.Grams == b.Grams &&
        a.CaughtAt == b.CaughtAt && a.Shiny == b.Shiny;

    static bool BuildV1(byte[] bytes, ContentSnapshot snapshot, out Journal journal,
        out MigrationReport report, out string reason)
    {
        journal = null;
        report = null;
        reason = null;
        JournalV1 legacy;
        try { legacy = JsonSerializer.Deserialize<JournalV1>(bytes, Json); }
        catch (Exception e) when (JsonError(e))
        {
            reason = e is JsonException or InvalidDataException ? JournalMessages.ParseFailed : JournalMessages.InvalidLegacy;
            return false;
        }
        if (legacy == null || legacy.Version != 1 || legacy.Catches == null)
        {
            reason = JournalMessages.InvalidLegacy;
            return false;
        }
        var seen = new Dictionary<Guid, FishV1>();
        var unique = new List<FishV1>();
        var duplicateIds = new HashSet<Guid>();
        int duplicates = 0;
        foreach (var fish in legacy.Catches)
        {
            if (fish == null || fish.Id == Guid.Empty || !ValidSpecies(fish.SpeciesId) ||
                fish.Grams <= 0 || fish.CaughtAt == default)
            {
                reason = JournalMessages.InvalidLegacy;
                return false;
            }
            if (seen.TryGetValue(fish.Id, out var same))
            {
                if (!SameV1(same, fish))
                {
                    reason = JournalMessages.Conflict;
                    return false;
                }
                duplicates++;
                duplicateIds.Add(fish.Id);
                continue;
            }
            seen[fish.Id] = fish;
            unique.Add(fish);
        }
        var codex = unique.GroupBy(f => f.SpeciesId)
            .Select(g => new CodexEntry(g.Key, g.Count(), g.Max(f => f.Grams),
                g.Min(f => f.CaughtAt), g.Count(f => f.Shiny)))
            .ToList();
        var entries = codex.ToDictionary(c => c.SpeciesId);
        var inventory = new List<FishInstance>();
        foreach (var fish in unique)
        {
            var entry = entries[fish.SpeciesId];
            var original = new FishInstance(fish.Id, fish.SpeciesId, fish.Grams, fish.CaughtAt, fish.Shiny,
                FishOrigin.Legacy, FishLocation.FishBag, false);
            bool first = fish.CaughtAt == entry.FirstCaughtAt;
            bool record = fish.Grams == entry.MaxGrams;
            int? rank = JournalRules.Rank(snapshot, fish.SpeciesId);
            inventory.Add(original with
            {
                Locked = JournalRules.DefaultLocked(rank, original, first, record)
            });
        }
        var created = new Journal
        {
            Version = Journal.CurrentVersion,
            Revision = Journal.CurrentRevision,
            SaveId = Guid.NewGuid(),
            Sequence = 1,
            UpdatedAt = DateTimeOffset.Now,
            Inventory = inventory,
            Codex = codex
        };
        try { Validate(created); }
        catch (InvalidDataException)
        {
            reason = JournalMessages.ValidationFailed;
            return false;
        }
        int external = inventory.Count(f => f.SpeciesId.Length > 2);
        int uninstalled = 0;
        if (snapshot != null)
        {
            var installed = snapshot.Fish.Select(f => f.SaveId).ToHashSet();
            uninstalled = inventory.Count(f => !installed.Contains(f.SpeciesId));
        }
        journal = created;
        report = new MigrationReport(legacy.Catches.Count, inventory.Count, duplicates, duplicateIds.Count,
            external, uninstalled, codex.Count, Math.Max(0, inventory.Count - Journal.Capacity));
        return true;
    }

    static JournalOpen MigrateUnlocked(string folder, byte[] originalBytes, ContentSnapshot snapshot,
        bool rolling, bool v1)
    {
        if (!BuildV1(originalBytes, snapshot, out var journal, out var report, out var reason))
            return JournalOpen.Failed(reason, rolling, v1);

        var backupPath = V1BackupPath(folder);
        try
        {
            if (File.Exists(backupPath))
            {
                if (!File.ReadAllBytes(backupPath).AsSpan().SequenceEqual(originalBytes))
                    return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1);
            }
            else
            {
                var temp = backupPath + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, originalBytes);
                    File.Move(temp, backupPath);
                }
                catch
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                    throw;
                }
            }
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(JournalMessages.BackupFailed, rolling, v1);
        }

        try { WriteAtomic(folder, journal); }
        catch (Exception e) when (JsonError(e))
        {
            // WriteAtomic validates the staged and final file. Restore the exact legacy bytes if the
            // replace itself happened before a later read failed.
            try
            {
                var file = JournalPath(folder);
                if (File.Exists(file) && !File.ReadAllBytes(file).AsSpan().SequenceEqual(originalBytes))
                    File.WriteAllBytes(file, originalBytes);
            }
            catch { }
            return JournalOpen.Failed(JournalMessages.MigrationFailed, rolling, v1);
        }
        bool hasRolling = File.Exists(AutoBackupPath(folder));
        bool hasV1 = File.Exists(V1BackupPath(folder));
        return new JournalOpen(journal, false, "", report, hasRolling, hasV1);
    }

    public static Journal Load(ContentSnapshot snapshot = null)
    {
        var opened = Open(snapshot);
        if (opened.ReadOnly) throw new JournalReadOnlyException(opened.Reason);
        return opened.Journal;
    }

    public static void Save(Journal journal)
    {
        lock (writer)
        {
            var folder = Folder;
            Directory.CreateDirectory(folder);
            WriteAtomic(folder, journal);
        }
    }

    public static Journal Append(FishInstance fish, ContentSnapshot snapshot = null, Guid? expectedSaveId = null)
    {
        lock (writer)
        {
            var directory = Folder;
            bool existed = File.Exists(JournalPath(directory));
            var opened = OpenUnlocked(snapshot);
            if (opened.ReadOnly) throw new JournalReadOnlyException(opened.Reason);
            var journal = opened.Journal;
            if (existed && expectedSaveId is Guid expected && journal.SaveId != expected)
                throw new InvalidDataException();
            var existing = journal.Inventory.Find(c => c.Id == fish.Id);
            if (existing != null) return journal;
            if (fish == null || fish.Id == Guid.Empty || !ValidSpecies(fish.SpeciesId) || fish.Grams <= 0 ||
                fish.CaughtAt == default || !Enum.IsDefined(fish.Origin) || !Enum.IsDefined(fish.Location))
                throw new InvalidDataException();
            if (fish.Location == FishLocation.FishBag && journal.Full) throw new JournalFullException();

            journal.Inventory.Add(fish);
            var index = journal.Codex.FindIndex(c => c.SpeciesId == fish.SpeciesId);
            if (index < 0)
            {
                journal.Codex.Add(new CodexEntry(fish.SpeciesId, 1, fish.Grams, fish.CaughtAt,
                    fish.Shiny ? 1 : 0));
            }
            else
            {
                var entry = journal.Codex[index];
                journal.Codex[index] = entry with
                {
                    Count = entry.Count + 1,
                    MaxGrams = Math.Max(entry.MaxGrams, fish.Grams),
                    FirstCaughtAt = fish.CaughtAt < entry.FirstCaughtAt ? fish.CaughtAt : entry.FirstCaughtAt,
                    ShinyCount = entry.ShinyCount + (fish.Shiny ? 1 : 0)
                };
            }
            journal.Sequence++;
            journal.UpdatedAt = DateTimeOffset.Now;
            WriteAtomic(Folder, journal);
            return journal;
        }
    }

    public static Journal SetLocked(Guid id, bool locked, ContentSnapshot snapshot = null, Guid? expectedSaveId = null)
    {
        lock (writer)
        {
            var directory = Folder;
            bool existed = File.Exists(JournalPath(directory));
            var opened = OpenUnlocked(snapshot);
            if (opened.ReadOnly) throw new JournalReadOnlyException(opened.Reason);
            var journal = opened.Journal;
            if (existed && expectedSaveId is Guid expected && journal.SaveId != expected)
                throw new InvalidDataException();
            var index = journal.Inventory.FindIndex(f => f.Id == id);
            if (index < 0) throw new KeyNotFoundException();
            if (journal.Inventory[index].Locked == locked) return journal;
            journal.Inventory[index] = journal.Inventory[index] with { Locked = locked };
            journal.Sequence++;
            journal.UpdatedAt = DateTimeOffset.Now;
            WriteAtomic(Folder, journal);
            return journal;
        }
    }

    public static JournalOpen Recover(string source, ContentSnapshot snapshot = null)
    {
        lock (writer)
        {
            string folder;
            try { folder = Folder; Directory.CreateDirectory(folder); }
            catch (Exception e) when (JsonError(e)) { return JournalOpen.Failed(JournalMessages.RecoveryFailed, false, false); }
            bool rolling = false, v1 = false;
            try
            {
                rolling = File.Exists(AutoBackupPath(folder));
                v1 = File.Exists(V1BackupPath(folder));
            }
            catch (Exception e) when (JsonError(e)) { return JournalOpen.Failed(JournalMessages.RecoveryFailed, false, false); }
            string sourcePath = source switch
            {
                "bak" => AutoBackupPath(folder),
                "v1" => V1BackupPath(folder),
                _ => null
            };
            if (sourcePath == null || !File.Exists(sourcePath))
                return JournalOpen.Failed(JournalMessages.NoBackup, rolling, v1);

            byte[] candidate;
            try
            {
                candidate = File.ReadAllBytes(sourcePath);
                (int version, int? revision) header = ReadHeader(candidate);
                if (header.version == 1)
                {
                    if (!BuildV1(candidate, snapshot, out _, out _, out var reason))
                        return JournalOpen.Failed(reason, rolling, v1);
                    if (File.Exists(V1BackupPath(folder)) &&
                        !File.ReadAllBytes(V1BackupPath(folder)).AsSpan().SequenceEqual(candidate))
                        return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1);
                }
                else if (header.version == 2)
                {
                    if (header.revision is > Journal.CurrentRevision)
                        return JournalOpen.Failed(JournalMessages.Future, rolling, v1);
                    if (header.revision != Journal.CurrentRevision)
                        return JournalOpen.Failed(JournalMessages.ValidationFailed, rolling, v1);
                    ParseV2(candidate);
                }
                else if (header.version > Journal.CurrentVersion)
                    return JournalOpen.Failed(JournalMessages.Future, rolling, v1);
                else
                    return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1);
            }
            catch (Exception e) when (JsonError(e))
            {
                return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1);
            }

            var file = JournalPath(folder);
            byte[] original = null;
            try { if (File.Exists(file)) original = File.ReadAllBytes(file); }
            catch (Exception e) when (JsonError(e))
            {
                return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1);
            }
            if (original != null)
            {
                try
                {
                    int suffix = 0;
                    string copy;
                    do
                    {
                        copy = Path.Combine(folder,
                            $"journal.readonly.{DateTime.Now:yyyyMMdd-HHmmss}-{suffix++}.json");
                    } while (File.Exists(copy));
                    File.Copy(file, copy);
                }
                catch (Exception e) when (JsonError(e))
                {
                    return JournalOpen.Failed(JournalMessages.CorruptCopyFailed, rolling, v1);
                }
            }
            var restoreTemp = Path.Combine(folder, "journal.restore.tmp");
            try
            {
                File.WriteAllBytes(restoreTemp, candidate);
                if (File.Exists(file)) File.Replace(restoreTemp, file, null);
                else File.Move(restoreTemp, file);
            }
            catch (Exception e) when (JsonError(e))
            {
                try { if (File.Exists(restoreTemp)) File.Delete(restoreTemp); } catch { }
                return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1);
            }

            var opened = OpenUnlocked(snapshot);
            if (opened.ReadOnly)
            {
                // Restore the pre-recovery file; the preserved copy remains for manual inspection.
                try
                {
                    if (original != null)
                    {
                        File.WriteAllBytes(restoreTemp, original);
                        File.Replace(restoreTemp, file, null);
                    }
                    else if (File.Exists(file)) File.Delete(file);
                }
                catch { }
                return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1);
            }
            return opened;
        }
    }
}
