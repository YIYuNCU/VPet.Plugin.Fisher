using System.IO;
using System.Reflection;
using Mono.Cecil;

// Invoke the unmodified local host scanner in a standalone process. Never load the plugin.
var mod = new DirectoryInfo(args.Single());
var dll = Path.Combine(mod.FullName,"plugin","VPet.Plugin.Fisher.dll");
using var module = ModuleDefinition.ReadModule(dll);
if (module.Assembly.Name.Version.ToString() != "1.0.1.0" ||
    !File.Exists(Path.Combine(mod.FullName,"plugin","pack.schema.json")) ||
    !File.Exists(Path.Combine(mod.FullName,"plugin","pack.schema.v1_2.json")))
    throw new InvalidDataException("Expected Fisher 1.0.1 with API 1.2 schemas");
foreach (var resource in module.Resources) Console.WriteLine("Resource: " + resource.Name);
var host = Assembly.Load("VPet-Simulator.Windows");
var scanner = host.GetType("VPet_Simulator.Windows.WorkshopProbablyCheck", true);
var scan = scanner.GetMethod("Scan", BindingFlags.Static | BindingFlags.NonPublic);
var parameters = scan.GetParameters().Select(p => p.ParameterType == typeof(DirectoryInfo) ? (object)mod : null).ToArray();
var result = scan.Invoke(null,parameters);
var type = result.GetType();
Console.WriteLine(type.GetMethod("Report").Invoke(result,null));
foreach (var finding in (System.Collections.IEnumerable)type.GetField("Findings").GetValue(result))
{
    var fields = finding.GetType();
    Console.WriteLine($"{fields.GetField("Category").GetValue(finding)}: {fields.GetField("Api").GetValue(finding)}");
}
var files = (System.Collections.IList)type.GetField("Files").GetValue(result);
var expected = Directory.GetFiles(Path.Combine(mod.FullName, "plugin"), "*.dll", SearchOption.AllDirectories).Length;
Console.WriteLine($"Scanned {files.Count}/{expected} DLLs");
if (files.Count != expected || (bool)type.GetProperty("AllTrusted").GetValue(result)) return 2;
return (bool)type.GetProperty("Blocked").GetValue(result) ? 1 : 0;


