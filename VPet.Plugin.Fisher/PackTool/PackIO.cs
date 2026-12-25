using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VPet.Plugin.Fisher.PackTool;

internal static class PackIO
{
    private const long MaxExtractBytes = 160L * 1024 * 1024;
    private const int MaxEntries = 4000;

    public static (Dictionary<string, object> Doc, Dictionary<string, Asset> Assets) ReadFolder(string packJsonPath)
    {
        string full = Path.GetFullPath(packJsonPath);
        string dir = Path.GetDirectoryName(full);
        byte[] jsonBytes = File.ReadAllBytes(full);
        if (jsonBytes.Length > 1024 * 1024) throw new InvalidDataException("pack.json 超过 1 MiB 限制。");
        var doc = ParseDoc(jsonBytes);
        var assets = new Dictionary<string, Asset>(StringComparer.Ordinal);
        string assetsDir = Path.Combine(dir, "assets");
        if (Directory.Exists(assetsDir))
        {
            long total = 0;
            foreach (string file in Directory.GetFiles(assetsDir, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(dir.Length + 1).Replace('\\', '/');
                byte[] bytes = File.ReadAllBytes(file);
                total += bytes.Length;
                if (total > MaxExtractBytes) throw new InvalidDataException("assets 图片合计过大，无法导入。");
                assets[rel] = new Asset(rel, bytes);
            }
        }
        return (doc, assets);
    }

    public static (Dictionary<string, object> Doc, Dictionary<string, Asset> Assets) ReadZip(string zipPath)
    {
        using (var fs = File.OpenRead(zipPath))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Read, false))
            return ReadZipArchive(archive);
    }

    private static Dictionary<string, object> ParseDoc(byte[] bytes)
    {
        string text;
        using (var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
            text = reader.ReadToEnd();
        if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
        object parsed;
        try { parsed = J.Parse(text); }
        catch (Exception ex) { throw new InvalidDataException("pack.json 不是有效的 JSON：" + ex.Message); }
        var doc = parsed as Dictionary<string, object>;
        if (doc == null) throw new InvalidDataException("pack.json 的根节点必须是对象。");
        return doc;
    }

    private static (Dictionary<string, object> Doc, Dictionary<string, Asset> Assets) ReadZipArchive(ZipArchive archive)
    {
        if (archive.Entries.Count > MaxEntries) throw new InvalidDataException("ZIP 内文件数量过多。");
        var entries = new List<(string Name, ZipArchiveEntry Entry)>();
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrEmpty(name) || name.EndsWith("/", StringComparison.Ordinal)) continue;
            entries.Add((name, entry));
        }
        var candidates = entries.Where(e => e.Name == "pack.json" || e.Name.EndsWith("/pack.json", StringComparison.Ordinal)).ToList();
        if (candidates.Count == 0) throw new InvalidDataException("数据包 ZIP 中未找到 pack.json。");
        if (candidates.Count > 1) throw new InvalidDataException("数据包 ZIP 中只能包含一个 pack.json。");
        string candidateName = candidates[0].Name;
        string prefix = candidateName.Substring(0, candidateName.Length - "pack.json".Length);

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        foreach (var (name, entry) in entries)
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string rel = name.Substring(prefix.Length);
            if (rel.Length == 0) continue;
            string[] segments = rel.Split('/');
            if (segments.Any(s => s.Length == 0 || s == "." || s == "..")) throw new InvalidDataException("数据包 ZIP 包含非法路径：" + name);
            if (rel != "pack.json" && !rel.StartsWith("assets/", StringComparison.Ordinal))
            {
                // 忽略说明文件等无关内容
                continue;
            }
            if (entry.Length > MaxExtractBytes) throw new InvalidDataException("数据包 ZIP 内单个文件过大：" + rel);
            total += entry.Length;
            if (total > MaxExtractBytes) throw new InvalidDataException("数据包 ZIP 解压后体积过大。");
            using (var input = entry.Open())
            using (var ms = new MemoryStream())
            {
                byte[] buffer = new byte[81920];
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ms.Write(buffer, 0, n);
                    if (ms.Length > MaxExtractBytes) throw new InvalidDataException("数据包 ZIP 解压后体积过大。");
                }
                files[rel] = ms.ToArray();
            }
        }
        if (!files.TryGetValue("pack.json", out var jsonBytes)) throw new InvalidDataException("数据包 ZIP 中未找到 pack.json。");
        if (jsonBytes.Length > 1024 * 1024) throw new InvalidDataException("pack.json 超过 1 MiB 限制。");
        var doc = ParseDoc(jsonBytes);
        var assets = new Dictionary<string, Asset>(StringComparer.Ordinal);
        foreach (var pair in files)
            if (pair.Key.StartsWith("assets/", StringComparison.Ordinal))
                assets[pair.Key] = new Asset(pair.Key, pair.Value);
        return (doc, assets);
    }

    public static List<(string Path, byte[] Bytes)> BuildFiles(Dictionary<string, object> doc, Dictionary<string, Asset> assets)
    {
        string id = J.GetStr(doc, "id");
        if (string.IsNullOrEmpty(id)) id = "pack";
        var files = new List<(string, byte[])>
        {
            (id + "/pack.json", new UTF8Encoding(false).GetBytes(J.Stringify(doc, true) + "\n"))
        };
        var referenced = new HashSet<string>(PackData.CollectImageRefs(doc).Select(r => r.Path), StringComparer.Ordinal);
        foreach (string path in referenced.OrderBy(p => p, StringComparer.Ordinal))
        {
            if (assets == null || !assets.TryGetValue(path, out var asset) || asset.Bytes == null) continue;
            files.Add((id + "/" + path, asset.Bytes));
        }
        return files;
    }

    public static void WriteZip(string zipPath, Dictionary<string, object> doc, Dictionary<string, Asset> assets)
    {
        var files = BuildFiles(doc, assets);
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using (var fs = File.Create(zipPath))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, false))
        {
            foreach (var (path, bytes) in files)
            {
                var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
                using (var stream = entry.Open()) stream.Write(bytes, 0, bytes.Length);
            }
        }
    }

    private static readonly Regex PackIdPattern = new Regex(@"^[a-z][a-z0-9_-]{0,30}(\.[a-z][a-z0-9_-]{0,30})+$", RegexOptions.CultureInvariant);

    public static bool InstallToPacks(string packsRoot, Dictionary<string, object> doc, Dictionary<string, Asset> assets, Func<string, bool> confirmOverwrite)
    {
        string id = J.GetStr(doc, "id").Trim();
        if (!PackIdPattern.IsMatch(id) || id.StartsWith("core.", StringComparison.Ordinal))
            throw new InvalidDataException("包 ID 无效，无法安装。请使用小写 包名 格式（例如 my.pack）。");
        string root = Path.GetFullPath(packsRoot);
        Directory.CreateDirectory(root);
        string target = Path.Combine(root, id);
        if (Directory.Exists(target) && !(confirmOverwrite?.Invoke(id) ?? false)) return false;
        string parent = Path.GetDirectoryName(root.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(parent)) throw new InvalidDataException("无法确定目标目录。");
        string staging = Path.Combine(parent, ".fisher-pack-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            var files = BuildFiles(doc, assets);
            foreach (var (path, bytes) in files)
            {
                string rel = path.Substring(id.Length + 1).Replace('/', Path.DirectorySeparatorChar);
                string dest = Path.Combine(staging, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.WriteAllBytes(dest, bytes);
            }
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(staging, target);
            return true;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                try { Directory.Delete(staging, true); } catch { }
            }
        }
    }
}
