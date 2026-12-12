using System;
using System.IO;

// Test host supplies a sandbox under the test output, never the player's real save folder.
namespace VPet_Simulator.Windows.Interface;
internal static class ExtensionValue
{
    public static string GetMODStorage(string modName)
    {
        if (modName != "Fisher") throw new InvalidOperationException();
        return Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "ModData", modName)).FullName;
    }
}
