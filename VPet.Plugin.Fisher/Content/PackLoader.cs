using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace VPet.Plugin.Fisher;

internal record Pack(string Folder, JsonElement Data, ImmutableDictionary<string, byte[]> Images,
    int ApiMajor = 1, int ApiMinor = 0, bool Supported = true, string Status = "Ok")
{
    public string Id => Data.GetProperty("id").GetString();
    public string ApiVersion => $"{ApiMajor}.{ApiMinor}";
    public IEnumerable<JsonElement> Items(string key) => Data.TryGetProperty(key, out var list) ? list.EnumerateArray() : [];
}

internal record PackIssue(string Folder, string Path, string Reason, string Detail = "", bool Warning = false);
internal record PackScan(List<Pack> Packs, List<PackIssue> Issues);

internal static class PackLoader
{
    const int JsonLimit = 1 << 20, ImageLimit = 128 << 20;
    public const int CurrentApiMajor = 1, CurrentApiMinor = 2;
    static JsonElement Schema;
    internal static readonly string[] Kinds = ["fish", "rods", "baits", "animations", "sites", "orders"];
    static JsonElement ReadSchema(int major, int minor)
    {
        string directory=Path.GetDirectoryName(typeof(PackLoader).Assembly.Location);
        string file = major == 1 && minor == 0 ? "pack.schema.json" : $"pack.schema.v{major}_{minor}.json";
        string expected = (major, minor) switch
        {
            (1, 0) => "4E5548769C64DE81D2AA1BE63965CD5F598A231641553C24B3B81630A3A5E79D",
            (1, 1) => "451B764D94946220170A50D1DFE269CA8FCAE453844B84415C1BF739DC5F68C4",
            (1, 2) => "EE182C3BEBA7EEA886566DD116CF60785E506A8E2B2B222671D986BF05E13618",
            _ => null
        };
        if (expected == null) throw new InvalidDataException();
        var schema=Encoding.UTF8.GetString(Read(directory,file,JsonLimit)).Replace("\r\n","\n");
        if (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(schema))) != expected)
            throw new InvalidDataException();
        return JsonSerializer.Deserialize<JsonElement>(schema);
    }
    static (int Major, int Minor) ReadVersion(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) throw new FieldError("$", "请检查 JSON 格式。", "object");
        bool hasVersion = data.TryGetProperty("apiVersion", out var versionElement);
        bool hasLegacy = data.TryGetProperty("api", out var apiElement);
        if (hasVersion)
        {
            if (hasLegacy) throw new FieldError("$.api", "不能同时填写 api 和 apiVersion。", "仅保留 apiVersion: b.c");
            if (versionElement.ValueKind != JsonValueKind.String ||
                !Regex.IsMatch(versionElement.GetString() ?? "", @"^[0-9]+\.[0-9]+$"))
                throw new FieldError("$.apiVersion", "API 版本格式无效。", "b.c");
            var parts = versionElement.GetString()!.Split('.');
            if (!int.TryParse(parts[0], out int major) || !int.TryParse(parts[1], out int minor) || major < 0 || minor < 0)
                throw new FieldError("$.apiVersion", "API 版本格式无效。", "b.c");
            return (major, minor);
        }
        if (hasLegacy)
        {
            if (apiElement.ValueKind != JsonValueKind.Number || !apiElement.TryGetInt32(out int api) || api != 1)
                throw new FieldError("$.api", "旧格式仅支持 api: 1。", "apiVersion: b.c");
            return (1, 0);
        }
        throw new FieldError("$.apiVersion", "缺少 API 版本。", "apiVersion: b.c");
    }

    public static PackScan Scan(string root)
    {
        var result = new PackScan([], []);
        if (!Directory.Exists(root)) return result;
        try { _ = ReadSchema(1, 0); _ = ReadSchema(1, 1); _ = ReadSchema(1, 2); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            result.Issues.Add(new("plugin", "pack.schema.json", "规格文件无效，请重新安装完整插件。"));
            return result;
        }
        string[] paths;
        try
        {
            CheckPath(root);
            paths = Directory.GetDirectories(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            result.Issues.Add(new("Packs", "$", "请检查目录权限和链接。"));
            return result;
        }
        var sources = new Dictionary<string,List<string>>();
        foreach (string path in paths.Order(StringComparer.Ordinal))
        {
            string folder = Path.GetFileName(path);
            string field = "$";
            try
            {
                CheckPath(path);
                var bytes = Read(path, "pack.json", JsonLimit);
                var data = JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan(bytes.AsSpan().StartsWith(new byte[]{239,187,191}) ? 3 : 0));
                if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var declared) && declared.ValueKind == JsonValueKind.String)
                {
                    if (!sources.TryGetValue(declared.GetString(), out var folders)) sources[declared.GetString()] = folders = [];
                    folders.Add(folder);
                }
                var (apiMajor, apiMinor) = ReadVersion(data);
                string status = apiMajor < CurrentApiMajor ? "Outdated"
                    : apiMajor > CurrentApiMajor || (apiMajor == CurrentApiMajor && apiMinor > CurrentApiMinor) ? "NeedsUpdate"
                    : "Ok";
                if (status != "Ok")
                {
                    field = "$.id";
                    if (!data.TryGetProperty("id", out var declaredId) || declaredId.ValueKind != JsonValueKind.String)
                        throw new InvalidDataException("缺少包 ID。");
                    string unsupportedId = declaredId.GetString();
                    if (unsupportedId.StartsWith("core.", StringComparison.Ordinal) || unsupportedId != folder)
                        throw new InvalidDataException("请使用与目录同名的非保留包 ID。");
                    string reason = status == "Outdated" ? "扩展包 API 版本过时，已禁止打开。" : "扩展包 API 版本高于当前插件，请更新 Fisher。";
                    result.Issues.Add(new(folder, "$.apiVersion", reason, $"{apiMajor}.{apiMinor} / 支持 {CurrentApiMajor}.{CurrentApiMinor}"));
                    result.Packs.Add(new Pack(folder, data, ImmutableDictionary<string, byte[]>.Empty, apiMajor, apiMinor, false, status));
                    continue;
                }
                Schema = ReadSchema(apiMajor, apiMinor);
                var images = ImmutableDictionary.CreateBuilder<string,byte[]>();
                int left = ImageLimit;
                void Image(string file, string jsonPath)
                {
                    if (images.ContainsKey(file)) return;
                    field = jsonPath;
                    var png = Read(path, file, left);
                    ValidatePng(png);
                    left -= png.Length;
                    images.Add(file, png);
                }
                Validate(data, Schema, "$", Image);
                field = "$.id";
                string id = data.GetProperty("id").GetString();
                if (id.StartsWith("core.", StringComparison.Ordinal) || id != folder)
                    throw new InvalidDataException("请使用与目录同名的非保留包 ID。");
                var pack = new Pack(folder, data, images.ToImmutable(), apiMajor, apiMinor, true, status);
                var ids = new HashSet<string>();
                foreach (var kind in Kinds)
                {
                    int index = 0;
                    foreach (var item in pack.Items(kind))
                    {
                        string key = $"$.{kind}[{index++}]";
                        field = key + ".id";
                        if (!ids.Add(item.GetProperty("id").GetString())) throw new InvalidDataException("同包对象 ID 重复，请重命名。");
                        field = key + ".grams";
                        if (item.TryGetProperty("grams", out var g) && g[0].GetDecimal() > g[1].GetDecimal())
                            throw new InvalidDataException("最小克重不能大于最大克重。");
                    }
                }
                result.Packs.Add(pack);
            }
            catch (FieldError e) { result.Issues.Add(new(folder, e.Field, e.Message, e.Detail)); }
            catch (JsonException e) { result.Issues.Add(new(folder, e.Path ?? "$", "请检查 JSON 格式。", $"{e.LineNumber+1}:{e.BytePositionInLine}")); }
            catch (InvalidDataException e) { result.Issues.Add(new(folder, field, e.Message)); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                result.Issues.Add(new(folder, field, "请检查文件是否存在、可读且图片完整。", e.GetType().Name));
            }
        }
        foreach (var (id, folders) in sources.Where(pair => pair.Value.Count > 1))
        {
            result.Packs.RemoveAll(p => p.Id == id);
            result.Issues.Add(new(string.Join(", ", folders), "$.id", "包 ID 冲突，请仅保留一份。", id));
        }
        return result;
    }

    static void CheckPath(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("请检查目录权限和链接。");
    }

    static byte[] Read(string root, string relative, int limit)
    {
        // Only schema-validated lowercase assets/...png paths and the fixed manifest reach here.
        string file = root;
        foreach (var part in relative.Split('/'))
        {
            file = Path.Combine(file, part);
            CheckPath(file);
        }
        using var stream = File.OpenRead(file);
        if (stream.Length > limit) throw new InvalidDataException("请缩小文件：JSON 最多 1 MiB，图片合计最多 128 MiB。");
        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    static void ValidatePng(byte[] bytes)
    {
        static uint Read32(byte[] b, int offset) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(offset));
        if (bytes.Length < 45 || !bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) ||
            Read32(bytes,8) != 13 || !bytes.AsSpan(12,4).SequenceEqual("IHDR"u8) ||
            Read32(bytes,16) is 0 or >2048 || Read32(bytes,20) is 0 or >2048 ||
            !bytes.AsSpan(bytes.Length-12).SequenceEqual(new byte[]{0,0,0,0,73,69,78,68,174,66,96,130}))
            throw new InvalidDataException("请提供完整的 PNG，尺寸不超过 2048×2048。");
        using var stream = new MemoryStream(bytes, false);
        var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        int stride = (frame.PixelWidth * frame.Format.BitsPerPixel + 7) / 8;
        frame.CopyPixels(new byte[stride * frame.PixelHeight], stride, 0);
    }

    sealed class FieldError(string field, string reason, string detail = "") : Exception(reason)
    {
        public readonly string Field = field, Detail = detail;
    }

    // The pinned API 1 schema uses only local definitions and two forms of anyOf (root and rate).
    static void Validate(JsonElement value, JsonElement rule, string path, Action<string,string> image)
    {
        string definition = null;
        if (rule.TryGetProperty("$ref", out var reference))
        {
            definition = reference.GetString().Split('/')[^1];
            rule = Schema.GetProperty("$defs").GetProperty(definition);
        }
        if (definition == "rate")
        {
            if (value.ValueKind == JsonValueKind.Number && value.GetDouble() == 0 && !value.GetRawText().Split('e','E')[0].Any(c=>c is >= '1' and <= '9')) return;
            rule = rule.GetProperty("anyOf")[1];
        }
        void Require(bool ok, string expected)
        {
            if (!ok) throw new FieldError(path, "字段无效，请按约束修改。", expected);
        }
        void Bounds(decimal n, string low, string high)
        {
            if (rule.TryGetProperty(low, out var min)) Require(n >= min.GetDecimal(), $"{low}: {min}");
            if (rule.TryGetProperty(high, out var max)) Require(n <= max.GetDecimal(), $"{high}: {max}");
        }
        if (rule.TryGetProperty("const", out var exact))
        {
            Require(value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var n) && n == exact.GetDecimal(), exact.ToString());
            return;
        }
        if (rule.TryGetProperty("enum", out var choices))
        {
            Require(value.ValueKind == JsonValueKind.String && choices.EnumerateArray().Any(v => v.ValueEquals(value.GetString())), choices.ToString());
            return;
        }
        string type = rule.TryGetProperty("type", out var declared) ? declared.GetString() : "string";
        if (type == "boolean") Require(value.ValueKind is JsonValueKind.True or JsonValueKind.False, "boolean");
        else Require(value.ValueKind.ToString().ToLowerInvariant() == (type == "integer" ? "number" : type), type);
        switch (type)
        {
            case "object":
                var keys = new HashSet<string>();
                foreach (var pair in value.EnumerateObject())
                {
                    string child = path + "." + pair.Name;
                    if (!keys.Add(pair.Name)) throw new FieldError(child, "键重复，请仅保留一个。");
                    if (rule.TryGetProperty("propertyNames", out var names)) Validate(JsonSerializer.SerializeToElement(pair.Name), names, child, image);
                    if (rule.TryGetProperty("properties", out var props) && props.TryGetProperty(pair.Name, out var property))
                        Validate(pair.Value, property, child, image);
                    else if (rule.TryGetProperty("additionalProperties", out var extra) && extra.ValueKind == JsonValueKind.Object)
                        Validate(pair.Value, extra, child, image);
                    else throw new FieldError(child, "未知字段，请移除。");
                }
                Bounds(keys.Count, "minProperties", "maxProperties");
                if (rule.TryGetProperty("required", out var required))
                    foreach (var key in required.EnumerateArray())
                        if (!keys.Contains(key.GetString())) throw new FieldError(path + "." + key.GetString(), "缺少必填字段，请补齐。");
                if (path == "$") Require(Kinds.Any(keys.Contains), string.Join(" | ", Kinds));
                break;
            case "array":
                Bounds(value.GetArrayLength(), "minItems", "maxItems");
                int i = 0;
                foreach (var item in value.EnumerateArray()) Validate(item, rule.GetProperty("items"), $"{path}[{i++}]", image);
                if (rule.TryGetProperty("uniqueItems", out _)) Require(value.EnumerateArray().Select(x=>x.GetString()).Distinct().Count() == i, "uniqueItems");
                break;
            case "string":
                string s = value.GetString();
                Bounds(s.EnumerateRunes().Count(), "minLength", "maxLength");
                Require(!s.Any(char.IsControl), "control characters");
                if (rule.TryGetProperty("pattern", out var pattern)) Require(Regex.IsMatch(s, pattern.GetString(), RegexOptions.CultureInvariant), pattern.GetString());
                if (definition == "png") image(s, path);
                break;
            case "boolean":
                Require(value.ValueKind is JsonValueKind.True or JsonValueKind.False, "boolean");
                break;
            default:
                Require(value.TryGetDecimal(out var number) && double.IsFinite(value.GetDouble()), type);
                if (type == "integer") Require(decimal.Truncate(number) == number, type);
                Bounds(number, "minimum", "maximum");
                break;
        }
    }
}
