using System;
using System.IO;
using System.Text.Json;

namespace VPet.Plugin.Fisher;

internal sealed class SettlementService
{
    public Journal Journal { get; private set; } = new();
    public bool Error { get; private set; }

    public SettlementService() => Reload();

    static bool StorageError(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;

    public bool Reload()
    {
        try { Journal = ModStorage.Load(); Error = false; return true; }
        catch (Exception e) when (StorageError(e)) { Error = true; return false; }
    }

    // The round ID is also the persisted catch ID. Only publish after atomic replacement succeeds.
    public FishInstance Commit(Guid round, FishDef target, Random rng)
    {
        var fish = new FishInstance(round, target.SaveId, rng.Next(target.Min,target.Max+1),
            DateTimeOffset.Now, rng.Next(200)==0);
        try
        {
            Journal = ModStorage.Append(fish);
            Error = false;
            return Journal.Catches.Find(c => c.Id == round);
        }
        catch (Exception e) when (StorageError(e)) { Error = true; return null; }
    }
}
