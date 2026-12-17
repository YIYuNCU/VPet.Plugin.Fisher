using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VPet.Plugin.Fisher;

internal sealed class SettlementService
{
    readonly Func<ContentSnapshot> content;
    public Journal Journal { get; private set; } = new();
    public bool Error { get; private set; }
    public bool ReadOnly { get; private set; }
    public string Issue { get; private set; } = "";
    public MigrationReport Migration { get; private set; }
    public bool HasRollingBackup { get; private set; }
    public bool HasV1Backup { get; private set; }
    public bool LastRecord { get; private set; }
    public bool RecoveryAvailable => HasRollingBackup || HasV1Backup;
    public bool Full => Journal.Full;

    public SettlementService(Func<ContentSnapshot> content = null)
    {
        this.content = content;
        Reload();
    }

    static bool StorageError(Exception e) =>
        e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;

    void Apply(JournalOpen opened)
    {
        HasRollingBackup = opened.HasRollingBackup;
        HasV1Backup = opened.HasV1Backup;
        if (opened.ReadOnly)
        {
            ReadOnly = true;
            Error = true;
            Issue = opened.Reason;
            Migration = null;
            return;
        }
        Journal = opened.Journal;
        Migration = opened.Report;
        ReadOnly = false;
        Error = false;
        Issue = "";
    }

    public bool Reload()
    {
        try { Apply(ModStorage.Open(content?.Invoke())); return !ReadOnly; }
        catch (Exception e) when (StorageError(e))
        {
            ReadOnly = true;
            Error = true;
            Issue = JournalMessages.ValidationFailed;
            return false;
        }
    }

    // The round ID is also the persisted catch ID. Only publish after atomic replacement succeeds.
    public FishInstance Commit(Guid round, FishDef target, Random rng, FishOrigin origin)
    {
        LastRecord = false;
        if (ReadOnly) { Error = true; return null; }
        var prior = Journal.Entry(target.SaveId);
        int grams = rng.Next(target.Min, target.Max + 1);
        bool shiny = rng.Next(200) == 0;
        bool first = prior == null;
        bool record = first || grams > prior.MaxGrams;
        var caughtAt = DateTimeOffset.Now;
        var fish = new FishInstance(round, target.SaveId, grams, caughtAt, shiny,
            origin, FishLocation.FishBag,
            JournalRules.DefaultLocked(target.Rank, new(round, target.SaveId, grams, caughtAt, shiny), first, record));
        try
        {
            Journal = ModStorage.Append(fish, content?.Invoke(), Journal.SaveId);
            Error = false;
            LastRecord = record;
            return Journal.Inventory.Find(c => c.Id == round);
        }
        catch (JournalReadOnlyException e)
        {
            ReadOnly = true;
            Error = true;
            Issue = e.Message;
            return null;
        }
        catch (JournalFullException)
        {
            Error = false;
            return null;
        }
        catch (Exception e) when (StorageError(e))
        {
            Error = true;
            return null;
        }
    }

    public bool SetLocked(Guid id, bool locked)
    {
        if (ReadOnly) return false;
        try
        {
            Journal = ModStorage.SetLocked(id, locked, content?.Invoke(), Journal.SaveId);
            Error = false;
            return true;
        }
        catch (JournalReadOnlyException e)
        {
            ReadOnly = true;
            Error = true;
            Issue = e.Message;
            return false;
        }
        catch (KeyNotFoundException)
        {
            return false;
        }
        catch (Exception e) when (StorageError(e))
        {
            Error = true;
            return false;
        }
    }

    public bool Recover(string source)
    {
        var opened = ModStorage.Recover(source, content?.Invoke());
        Apply(opened);
        return !ReadOnly;
    }
}
