using System;
using System.IO;

// Test host supplies a sandbox under the test output, never the player's real save folder.
namespace VPet_Simulator.Windows.Interface;
internal static class ExtensionValue
{
    public static readonly DirectoryInfo Root=Directory.CreateTempSubdirectory("fisher-save-");
    public static DirectoryInfo Current { get; set; } = Root;
    public static string GetMODStorage(string modName)
    {
        if (modName != "Fisher") throw new InvalidOperationException();
        return Current.CreateSubdirectory(modName).FullName;
    }
}
