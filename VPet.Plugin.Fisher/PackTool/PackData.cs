using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace VPet.Plugin.Fisher.PackTool;

internal sealed class Issue
{
    public string Path { get; set; } = "";
    public string Message { get; set; } = "";
    public string Detail { get; set; } = "";
    public bool Warning { get; set; }
}

internal static class J
{
    public static object Parse(string json)
    {
        using (var doc = System.Text.Json.JsonDocument.Parse(json))
            return ConvertElement(doc.RootElement);
    }

    private static object ConvertElement(System.Text.Json.JsonElement el)
    {
        switch (el.ValueKind)
        {
            case System.Text.Json.JsonValueKind.Object:
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var p in el.EnumerateObject()) dict[p.Name] = ConvertElement(p.Value);
                return dict;
            case System.Text.Json.JsonValueKind.Array:
                var list = new List<object>();
                foreach (var item in el.EnumerateArray()) list.Add(ConvertElement(item));
                return list;
            case System.Text.Json.JsonValueKind.String: return el.GetString();
            case System.Text.Json.JsonValueKind.Number:
                if (el.TryGetInt64(out long l)) return l;
                if (el.TryGetDecimal(out decimal m)) return m;
                return el.GetDouble();
            case System.Text.Json.JsonValueKind.True: return true;
            case System.Text.Json.JsonValueKind.False: return false;
            default: return null;
        }
    }

    public static Dictionary<string, object> Obj(object value) =>
        value as Dictionary<string, object> ??
        (value as IDictionary<string, object> as Dictionary<string, object>);

    public static IList List(object value)
    {
        if (value is string) return null;
        return value as IList;
    }

    public static bool IsPlainObject(object value) => value is Dictionary<string, object>;

    public static double? Num(object value)
    {
        if (value == null || value is bool || value is string) return null;
        try
        {
            double d = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return double.IsNaN(d) || double.IsInfinity(d) ? (double?)null : d;
        }
        catch { return null; }
    }

    public static string Str(object value) => value as string;

    public static string GetStr(Dictionary<string, object> obj, string key) =>
        obj != null && obj.TryGetValue(key, out var v) ? v as string ?? "" : "";

    public static double? GetNum(Dictionary<string, object> obj, string key) =>
        obj != null && obj.TryGetValue(key, out var v) ? Num(v) : null;

    public static bool GetBool(Dictionary<string, object> obj, string key) =>
        obj != null && obj.TryGetValue(key, out var v) && v is bool b && b;

    public static object Get(Dictionary<string, object> obj, string key) =>
        obj != null && obj.TryGetValue(key, out var v) ? v : null;

    public static object DeepClone(object value)
    {
        if (value is Dictionary<string, object> dict)
        {
            var outDict = new Dictionary<string, object>();
            foreach (var pair in dict) outDict[pair.Key] = DeepClone(pair.Value);
            return outDict;
        }
        if (value is IList list && !(value is string))
        {
            var outList = new List<object>();
            foreach (var item in list) outList.Add(DeepClone(item));
            return outList;
        }
        return value;
    }

    public static Dictionary<string, object> CloneObj(Dictionary<string, object> dict) =>
        (Dictionary<string, object>)DeepClone(dict);

    private static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (char c in s)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    public static string FormatNumber(double d)
    {
        if (!double.IsNaN(d) && !double.IsInfinity(d) && d == Math.Truncate(d) && Math.Abs(d) < 1e15)
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("R", CultureInfo.InvariantCulture);
    }

    public static string Stringify(object value, bool pretty = true)
    {
        var sb = new StringBuilder();
        Write(sb, value, pretty, 0);
        return sb.ToString();
    }

    private static void Indent(StringBuilder sb, int level, bool pretty)
    {
        if (!pretty) return;
        sb.Append('\n');
        sb.Append(' ', level * 2);
    }

    private static void Write(StringBuilder sb, object value, bool pretty, int level)
    {
        if (value == null)
        {
            sb.Append("null");
            return;
        }
        if (value is string s)
        {
            sb.Append('"').Append(Escape(s)).Append('"');
            return;
        }
        if (value is bool b)
        {
            sb.Append(b ? "true" : "false");
            return;
        }
        if (value is int i) { sb.Append(i.ToString(CultureInfo.InvariantCulture)); return; }
        if (value is long l) { sb.Append(l.ToString(CultureInfo.InvariantCulture)); return; }
        if (value is float f) { sb.Append(FormatNumber(f)); return; }
        if (value is double d) { sb.Append(FormatNumber(d)); return; }
        if (value is decimal m) { sb.Append(m.ToString(CultureInfo.InvariantCulture)); return; }
        if (value is IDictionary<string, object> dict)
        {
            sb.Append('{');
            bool first = true;
            foreach (var pair in dict)
            {
                if (!first) sb.Append(',');
                first = false;
                Indent(sb, level + 1, pretty);
                sb.Append('"').Append(Escape(pair.Key)).Append("\":");
                if (pretty) sb.Append(' ');
                Write(sb, pair.Value, pretty, level + 1);
            }
            if (!first) Indent(sb, level, pretty);
            sb.Append('}');
            return;
        }
        if (value is IList list)
        {
            sb.Append('[');
            bool first = true;
            foreach (var item in list)
            {
                if (!first) sb.Append(',');
                first = false;
                Indent(sb, level + 1, pretty);
                Write(sb, item, pretty, level + 1);
            }
            if (!first) Indent(sb, level, pretty);
            sb.Append(']');
            return;
        }
        sb.Append('"').Append(Escape(Convert.ToString(value, CultureInfo.InvariantCulture))).Append('"');
    }
}

internal sealed class Asset
{
    public string Path;
    public byte[] Bytes;
    private BitmapImage image;
    private bool tried;

    public Asset(string path, byte[] bytes)
    {
        Path = path;
        Bytes = bytes;
    }

    public BitmapImage Image
    {
        get
        {
            if (tried) return image;
            tried = true;
            try
            {
                using (var ms = new MemoryStream(Bytes))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    image = bmp;
                }
            }
            catch { image = null; }
            return image;
        }
    }
}

internal static class Core
{
    public sealed class CoreBait { public string Id, Name; }
    public static readonly CoreBait[] Baits =
    {
        new CoreBait { Id = "core:bread", Name = "面包屑" },
        new CoreBait { Id = "core:worm", Name = "蚯蚓" },
        new CoreBait { Id = "core:nectar", Name = "花蜜团" },
        new CoreBait { Id = "core:corn", Name = "玉米" },
        new CoreBait { Id = "core:shrimp", Name = "小虾" }
    };
    public static readonly (string Id, string Name, double PullFactor)[] Sites =
    {
        ("lake", "萝莉湖畔", 1.0),
        ("creek", "枫叶溪谷", 1.12),
        ("coast", "晴空海岸", 1.25)
    };
    public static readonly string[] Ranks = { "common", "fine", "rare", "epic", "legendary", "king" };
    public static readonly string[] RankLabels = { "普通", "优良", "稀有", "史诗", "传说", "鱼王" };
    public static readonly string[] SitesShort = { "lake", "creek", "coast" };
    public static readonly string[] ActionKeys = { "ready", "charge", "cast", "wait", "nibble", "hook", "reel", "land", "miss", "end" };
    public static readonly string[] ActionLabels = { "准备", "蓄力", "抛竿", "等待", "试探", "提竿", "收线", "入篓", "失手", "结束" };

    public static int RankIndexFromMod(int index)
    {
        int m = index % 10;
        return m < 3 ? 0 : m < 5 ? 1 : m < 7 ? 2 : m == 7 ? 3 : m == 8 ? 4 : 5;
    }

    public static bool TryCoreFish(string id, out int index, out string site, out int rankIndex)
    {
        index = -1; site = ""; rankIndex = 0;
        if (id == null || !Regex.IsMatch(id, "^core:[0-9]{2}$")) return false;
        index = int.Parse(id.Substring(5), CultureInfo.InvariantCulture);
        if (index < 0 || index >= 30) return false;
        site = index < 10 ? "lake" : index < 20 ? "creek" : "coast";
        rankIndex = RankIndexFromMod(index);
        return true;
    }

    public static readonly HashSet<string> CoreBaitIds = new HashSet<string>(Baits.Select(b => b.Id));
    public static readonly HashSet<string> CoreFishIds = new HashSet<string>(
        Enumerable.Range(0, 30).Select(i => "core:" + i.ToString("00")));

    public static bool BuiltinSiteFactor(string id, out double factor)
    {
        foreach (var s in Sites) if (s.Id == id) { factor = s.PullFactor; return true; }
        factor = 0;
        return false;
    }

    public static string Owner(string reference)
    {
        if (string.IsNullOrEmpty(reference)) return "";
        int i = reference.IndexOf(':');
        return i > 0 ? reference.Substring(0, i) : "";
    }

    public static bool TryPng(byte[] bytes, out int width, out int height)
    {
        width = 0; height = 0;
        if (bytes == null || bytes.Length < 45) return false;
        byte[] sig = { 137, 80, 78, 71, 13, 10, 26, 10 };
        for (int i = 0; i < 8; i++) if (bytes[i] != sig[i]) return false;
        if (U32(bytes, 8) != 13) return false;
        if (bytes[12] != (byte)'I' || bytes[13] != (byte)'H' || bytes[14] != (byte)'D' || bytes[15] != (byte)'R') return false;
        uint w = U32(bytes, 16), h = U32(bytes, 20);
        if (w == 0 || h == 0 || w > 2048 || h > 2048) return false;
        width = (int)w; height = (int)h;
        int start = bytes.Length - 12;
        byte[] tail = { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 };
        for (int i = 0; i < 12; i++) if (bytes[start + i] != tail[i]) return false;
        return true;
    }

    private static uint U32(byte[] b, int offset) =>
        ((uint)b[offset] << 24) | ((uint)b[offset + 1] << 16) | ((uint)b[offset + 2] << 8) | b[offset + 3];

    public static string FormatBytes(long n)
    {
        if (n < 1024) return n + " B";
        if (n < 1024 * 1024) return (n / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        return (n / 1024.0 / 1024.0).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
    }

    public static string SanitizePart(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder();
        foreach (char c in text.ToLowerInvariant())
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-') sb.Append(c);
        return sb.ToString().Trim('-', '_');
    }
}

internal sealed class PackData
{
    public string ApiVersion = "1.2";
    public string Id = "";
    public string Version = "1.0.0";
    public Dictionary<string, string> Name = NewName();
    public List<Dictionary<string, object>> Fish = new List<Dictionary<string, object>>();
    public List<Dictionary<string, object>> Rods = new List<Dictionary<string, object>>();
    public List<Dictionary<string, object>> Baits = new List<Dictionary<string, object>>();
    public List<Dictionary<string, object>> Sites = new List<Dictionary<string, object>>();
    public List<Dictionary<string, object>> Orders = new List<Dictionary<string, object>>();
    public List<Dictionary<string, object>> Animations = new List<Dictionary<string, object>>();
    public Dictionary<string, Asset> Assets = new Dictionary<string, Asset>(StringComparer.Ordinal);

    public static Dictionary<string, string> NewName() => new Dictionary<string, string>
    {
        ["zh-Hans"] = "", ["zh-Hant"] = "", ["en"] = "", ["ja"] = ""
    };

    public IEnumerable<Dictionary<string, object>> Items(string kind)
    {
        switch (kind)
        {
            case "fish": return Fish;
            case "rods": return Rods;
            case "baits": return Baits;
            case "sites": return Sites;
            case "orders": return Orders;
            case "animations": return Animations;
            default: return Enumerable.Empty<Dictionary<string, object>>();
        }
    }

    public List<Dictionary<string, object>> ListFor(string kind)
    {
        switch (kind)
        {
            case "fish": return Fish;
            case "rods": return Rods;
            case "baits": return Baits;
            case "sites": return Sites;
            case "orders": return Orders;
            case "animations": return Animations;
            default: throw new ArgumentException(kind);
        }
    }

    public static string KindLabel(string kind)
    {
        switch (kind)
        {
            case "fish": return "鱼";
            case "rods": return "钓竿";
            case "baits": return "饵料";
            case "sites": return "场地";
            case "orders": return "委托";
            case "animations": return "角色动作";
            default: return kind;
        }
    }

    public string DisplayName(Dictionary<string, object> item)
    {
        if (item == null) return "未命名";
        if (item.TryGetValue("name", out var n) && n is Dictionary<string, object> nm)
        {
            foreach (var lang in new[] { "zh-Hans", "zh-Hant", "en", "ja" })
                if (nm.TryGetValue(lang, out var v) && v is string s && !string.IsNullOrWhiteSpace(s)) return s;
        }
        if (item.TryGetValue("requirement", out var r) && r is Dictionary<string, object> rq)
        {
            if (rq.TryGetValue("zh-Hans", out var v) && v is string s && !string.IsNullOrWhiteSpace(s)) return s;
        }
        string id = J.GetStr(item, "id");
        return string.IsNullOrEmpty(id) ? "未命名" : id;
    }

    public Dictionary<string, object> BuildDoc()
    {
        var doc = new Dictionary<string, object>
        {
            ["apiVersion"] = ApiVersion,
            ["id"] = (Id ?? "").Trim(),
            ["version"] = (Version ?? "").Trim()
        };
        var nameObj = new Dictionary<string, object>();
        foreach (var lang in new[] { "zh-Hans", "zh-Hant", "en", "ja" })
        {
            if (Name.TryGetValue(lang, out var v) && !string.IsNullOrWhiteSpace(v)) nameObj[lang] = v.Trim();
        }
        doc["name"] = nameObj;
        var order = new[] { ("animations", Animations), ("fish", Fish), ("rods", Rods), ("baits", Baits), ("sites", Sites), ("orders", Orders) };
        foreach (var (key, list) in order)
        {
            if (list.Count == 0) continue;
            var arr = new List<object>();
            foreach (var item in list) arr.Add(Clean(item));
            doc[key] = arr;
        }
        return doc;
    }

    private static object Clean(object value)
    {
        if (value is Dictionary<string, object> dict)
        {
            var outDict = new Dictionary<string, object>();
            foreach (var pair in dict)
            {
                if (pair.Value == null) continue;
                if (pair.Value is string s && s.Length == 0) continue;
                var cleaned = Clean(pair.Value);
                if (cleaned == null) continue;
                outDict[pair.Key] = cleaned;
            }
            return outDict;
        }
        if (value is IList list && !(value is string))
        {
            var outList = new List<object>();
            foreach (var item in list) outList.Add(Clean(item));
            return outList;
        }
        if (value is double d && (double.IsNaN(d) || double.IsInfinity(d))) return null;
        return value;
    }

    public static PackData FromDoc(Dictionary<string, object> doc, Dictionary<string, Asset> assets)
    {
        var pack = new PackData();
        pack.ApiVersion = J.GetStr(doc, "apiVersion");
        if (string.IsNullOrEmpty(pack.ApiVersion)) pack.ApiVersion = "1.2";
        pack.Id = J.GetStr(doc, "id");
        pack.Version = J.GetStr(doc, "version");
        if (doc.TryGetValue("name", out var n) && n is Dictionary<string, object> nm)
            foreach (var lang in new[] { "zh-Hans", "zh-Hant", "en", "ja" })
                if (nm.TryGetValue(lang, out var v) && v is string s) pack.Name[lang] = s;
        void LoadList(string key, List<Dictionary<string, object>> target)
        {
            if (!doc.TryGetValue(key, out var raw)) return;
            var list = J.List(raw);
            if (list == null) return;
            foreach (var item in list)
                if (item is Dictionary<string, object> obj) target.Add(J.CloneObj(obj));
        }
        LoadList("fish", pack.Fish);
        LoadList("rods", pack.Rods);
        LoadList("baits", pack.Baits);
        LoadList("sites", pack.Sites);
        LoadList("orders", pack.Orders);
        LoadList("animations", pack.Animations);
        pack.Assets = assets ?? new Dictionary<string, Asset>(StringComparer.Ordinal);
        return pack;
    }

    public ValidationResult Validate()
    {
        var doc = BuildDoc();
        var errors = SchemaValidator.ValidateDoc(doc, ApiVersion);
        var sem = SemanticValidator.Validate(doc, Assets);
        errors.AddRange(sem.Errors);
        return new ValidationResult { Doc = doc, Errors = errors, Warnings = sem.Warnings };
    }

    public static List<(string Path, string FieldPath)> CollectImageRefs(Dictionary<string, object> doc)
    {
        var refs = new List<(string, string)>();
        void Add(object pathObj, string fieldPath)
        {
            if (pathObj is string s && s.Length > 0) refs.Add((s, fieldPath));
        }
        void Arr(string key, Action<Dictionary<string, object>, int> visit)
        {
            if (!doc.TryGetValue(key, out var raw) || !(raw is IList list)) return;
            for (int i = 0; i < list.Count; i++)
                if (list[i] is Dictionary<string, object> obj) visit(obj, i);
        }
        Arr("fish", (f, i) => Add(J.Get(f, "image"), "$.fish[" + i + "].image"));
        Arr("rods", (r, i) => Add(J.Get(r, "icon"), "$.rods[" + i + "].icon"));
        Arr("baits", (b, i) => Add(J.Get(b, "icon"), "$.baits[" + i + "].icon"));
        Arr("sites", (s, i) => Add(J.Get(s, "image"), "$.sites[" + i + "].image"));
        Arr("animations", (a, i) =>
        {
            var actions = J.Get(a, "actions") as Dictionary<string, object>;
            if (actions == null) return;
            foreach (var pair in actions)
            {
                var clip = pair.Value as Dictionary<string, object>;
                if (clip == null) continue;
                var frames = J.List(J.Get(clip, "frames"));
                if (frames == null) continue;
                for (int j = 0; j < frames.Count; j++)
                {
                    var frame = frames[j] as Dictionary<string, object>;
                    if (frame != null) Add(J.Get(frame, "image"), "$.animations[" + i + "].actions." + pair.Key + ".frames[" + j + "].image");
                }
            }
        });
        return refs;
    }

    public static Dictionary<string, object> NewTemplate(string kind)
    {
        switch (kind)
        {
            case "fish":
                return new Dictionary<string, object>
                {
                    ["id"] = "new_fish",
                    ["name"] = new Dictionary<string, object>(),
                    ["sites"] = new List<object> { "lake" },
                    ["rank"] = "common",
                    ["weight"] = 1.0,
                    ["grams"] = new List<object> { 100.0, 1000.0 },
                    ["energy"] = 100.0,
                    ["reactionSeconds"] = 1.5,
                    ["bandFactor"] = 1.0,
                    ["pullSpeed"] = 8.0,
                    ["baseWaitSeconds"] = 10.0,
                    ["baitRates"] = new Dictionary<string, object> { ["core:worm"] = 1.0 }
                };
            case "rods":
                return new Dictionary<string, object>
                {
                    ["id"] = "new_rod",
                    ["name"] = new Dictionary<string, object>(),
                    ["yellowRight"] = 20.0
                };
            case "baits":
                return new Dictionary<string, object>
                {
                    ["id"] = "new_bait",
                    ["name"] = new Dictionary<string, object>(),
                    ["fishRates"] = new Dictionary<string, object>(),
                    ["defaultRate"] = 1.0
                };
            case "sites":
                return new Dictionary<string, object>
                {
                    ["id"] = "new_site",
                    ["name"] = new Dictionary<string, object>(),
                    ["leftYellow"] = 14.0,
                    ["pullFactor"] = 1.0
                };
            case "orders":
                return new Dictionary<string, object>
                {
                    ["id"] = "new_order",
                    ["requirement"] = new Dictionary<string, object>(),
                    ["kind"] = "species",
                    ["siteId"] = "lake",
                    ["count"] = 1.0,
                    ["rewardCoins"] = 30.0,
                    ["rewardXp"] = 15.0
                };
            case "animations":
                return new Dictionary<string, object>
                {
                    ["id"] = "new_animation",
                    ["petId"] = "vup",
                    ["actions"] = new Dictionary<string, object>
                    {
                        ["wait"] = new Dictionary<string, object>
                        {
                            ["frames"] = new List<object>
                            {
                                new Dictionary<string, object>
                                {
                                    ["ms"] = 500.0,
                                    ["feet"] = new List<object> { 0.25, 0.88 },
                                    ["tip"] = new List<object> { 0.92, 0.29 }
                                }
                            }
                        }
                    }
                };
            default: throw new ArgumentException(kind);
        }
    }

    public string UniqueId(string kind, string baseId)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in new[] { "fish", "rods", "baits", "sites", "orders", "animations" })
            foreach (var item in Items(k))
                if (item.TryGetValue("id", out var v) && v is string s) used.Add(s);
        string candidate = baseId;
        int n = 2;
        while (used.Contains(candidate)) candidate = baseId + "_" + (n++);
        return candidate;
    }
}

internal sealed class ValidationResult
{
    public Dictionary<string, object> Doc;
    public List<Issue> Errors = new List<Issue>();
    public List<Issue> Warnings = new List<Issue>();
    public bool Ok => Errors.Count == 0;
}

internal static class SchemaValidator
{
    private static readonly Dictionary<string, Dictionary<string, object>> Schemas = LoadSchemas();

    private static Dictionary<string, Dictionary<string, object>> LoadSchemas()
    {
        var map = new Dictionary<string, Dictionary<string, object>>();
        var asm = Assembly.GetExecutingAssembly();
        void Load(string version, string resource)
        {
            using (var stream = asm.GetManifestResourceStream(resource))
            {
                if (stream == null) throw new InvalidOperationException("缺少内置 schema：" + resource);
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    map[version] = J.Obj(J.Parse(reader.ReadToEnd()));
            }
        }
        Load("1.0", "schemas/pack.schema.json");
        Load("1.1", "schemas/pack.schema.v1_1.json");
        Load("1.2", "schemas/pack.schema.v1_2.json");
        return map;
    }

    private static Dictionary<string, object> SchemaFor(string apiVersion) =>
        Schemas.TryGetValue(apiVersion ?? "", out var s) ? s : Schemas["1.2"];

    public static List<Issue> ValidateDoc(Dictionary<string, object> doc, string apiVersion)
    {
        var schema = SchemaFor(apiVersion);
        var errors = new List<Issue>();
        Run(doc, schema, "$", null, schema, errors);
        if (!CoreKeys.Any(k => doc.ContainsKey(k)))
            errors.Add(new Issue { Path = "$", Message = "至少声明一种内容数组（fish / rods / baits / animations / sites / orders）。" });
        return errors;
    }

    private static readonly string[] CoreKeys = { "fish", "rods", "baits", "animations", "sites", "orders" };

    public static List<Issue> ValidateItem(string kind, Dictionary<string, object> item, string apiVersion)
    {
        var schema = SchemaFor(apiVersion);
        var defs = J.Obj(schema["$defs"]);
        if (defs == null || !defs.TryGetValue(kind, out var def))
            return new List<Issue> { new Issue { Path = "$", Message = "未知内容类型。", Detail = kind } };
        var errors = new List<Issue>();
        Run(item, J.Obj(def), "$." + kind + "[0]", kind, schema, errors);
        return errors;
    }

    private static void Fail(List<Issue> output, string path, string message, string detail = "")
    {
        output.Add(new Issue { Path = path, Message = message, Detail = detail ?? "" });
    }

    private static void Run(object value, Dictionary<string, object> rule, string path, string defName,
        Dictionary<string, object> schema, List<Issue> output)
    {
        if (rule == null) return;
        if (rule.TryGetValue("$ref", out var refObj) && refObj is string reference)
        {
            string name = reference.Split('/').Last();
            var defs = J.Obj(schema["$defs"]);
            if (name == "rate")
            {
                if (J.Num(value) is double dv && dv == 0) return;
                var rateDef = J.Obj(defs["rate"]);
                var anyOf = J.List(rateDef["anyOf"]);
                Run(value, J.Obj(anyOf[1]), path, "rate", schema, output);
                return;
            }
            Run(value, J.Obj(defs[name]), path, name, schema, output);
            return;
        }
        if (rule.TryGetValue("const", out var exact))
        {
            double? num = J.Num(value);
            double? expected = J.Num(exact);
            if (num == null || expected == null || num.Value != expected.Value)
                Fail(output, path, "字段值必须等于指定值。", Convert.ToString(exact, CultureInfo.InvariantCulture));
            return;
        }
        if (rule.TryGetValue("enum", out var enumRaw))
        {
            var choices = J.List(enumRaw);
            string s = value as string;
            bool ok = s != null && choices != null && choices.Cast<object>().Any(x => x as string == s);
            if (!ok)
                Fail(output, path, "字段值不在允许列表中。",
                    choices == null ? "" : string.Join(" | ", choices.Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture))));
            return;
        }
        string type = rule.TryGetValue("type", out var typeRaw) ? typeRaw as string : "string";
        type = type ?? "string";
        bool okType;
        switch (type)
        {
            case "object": okType = J.IsPlainObject(value); break;
            case "array": okType = value is IList && !(value is string); break;
            case "string": okType = value is string; break;
            case "boolean": okType = value is bool; break;
            case "integer":
                okType = J.Num(value) is double di && Math.Truncate(di) == di;
                break;
            default:
                okType = J.Num(value) != null;
                break;
        }
        if (!okType)
        {
            Fail(output, path, "字段类型无效，请按约束修改。", type);
            return;
        }
        if (type == "object")
        {
            var obj = (Dictionary<string, object>)value;
            if (rule.TryGetValue("minProperties", out var minP) && J.Num(minP) is double minProps && obj.Count < minProps)
                Fail(output, path, "字段数量不足。", "minProperties: " + J.FormatNumber(minProps));
            if (rule.TryGetValue("maxProperties", out var maxP) && J.Num(maxP) is double maxProps && obj.Count > maxProps)
                Fail(output, path, "字段数量过多。", "maxProperties: " + J.FormatNumber(maxProps));
            var properties = rule.TryGetValue("properties", out var propsRaw) ? J.Obj(propsRaw) : null;
            var propNames = rule.TryGetValue("propertyNames", out var namesRaw) ? J.Obj(namesRaw) : null;
            var additional = rule.TryGetValue("additionalProperties", out var addRaw) ? J.Obj(addRaw) : null;
            bool allowAdditional = rule.TryGetValue("additionalProperties", out var addBool) && addBool is bool ab && ab;
            foreach (var pair in obj)
            {
                string child = path + "." + pair.Key;
                if (propNames != null) Run(pair.Key, propNames, child, defName, schema, output);
                if (properties != null && properties.TryGetValue(pair.Key, out var propRule))
                    Run(pair.Value, J.Obj(propRule), child, pair.Key, schema, output);
                else if (additional != null)
                    Run(pair.Value, additional, child, pair.Key, schema, output);
                else if (!allowAdditional)
                    Fail(output, child, "未知字段，请移除。");
            }
            if (rule.TryGetValue("required", out var reqRaw) && J.List(reqRaw) is IList req)
            {
                foreach (var keyObj in req)
                {
                    string key = keyObj as string;
                    if (key != null && !obj.ContainsKey(key))
                        Fail(output, path + "." + key, "缺少必填字段，请补齐。");
                }
            }
            return;
        }
        if (type == "array")
        {
            var list = (IList)value;
            if (rule.TryGetValue("minItems", out var minRaw) && J.Num(minRaw) is double minItems && list.Count < minItems)
                Fail(output, path, "内容数量不足。", "minItems: " + J.FormatNumber(minItems));
            if (rule.TryGetValue("maxItems", out var maxRaw) && J.Num(maxRaw) is double maxItems && list.Count > maxItems)
                Fail(output, path, "内容数量过多。", "maxItems: " + J.FormatNumber(maxItems));
            var itemRule = rule.TryGetValue("items", out var itemsRaw) ? J.Obj(itemsRaw) : null;
            for (int i = 0; i < list.Count; i++)
                Run(list[i], itemRule, path + "[" + i + "]", defName, schema, output);
            if (rule.TryGetValue("uniqueItems", out var uniqueRaw) && uniqueRaw is bool unique && unique)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in list)
                {
                    string key = Convert.ToString(item, CultureInfo.InvariantCulture) ?? "";
                    if (!seen.Add(key)) { Fail(output, path, "数组内容不能重复。", "uniqueItems"); break; }
                }
            }
            return;
        }
        if (type == "string")
        {
            string s = (string)value;
            int runes = s.EnumerateRunesCount();
            if (rule.TryGetValue("minLength", out var minLenRaw) && J.Num(minLenRaw) is double minLen && runes < minLen)
                Fail(output, path, "文本长度不足。", "minLength: " + J.FormatNumber(minLen));
            if (rule.TryGetValue("maxLength", out var maxLenRaw) && J.Num(maxLenRaw) is double maxLen && runes > maxLen)
                Fail(output, path, "文本过长。", "maxLength: " + J.FormatNumber(maxLen));
            if (s.Any(char.IsControl))
                Fail(output, path, "不能包含控制字符。");
            if (rule.TryGetValue("pattern", out var patternRaw) && patternRaw is string pattern)
            {
                try
                {
                    if (!Regex.IsMatch(s, pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
                        Fail(output, path, "文本格式不符合要求。", pattern);
                }
                catch (ArgumentException)
                {
                    Fail(output, path, "文本格式校验失败。", pattern);
                }
            }
            return;
        }
        if (type == "boolean") return;
        double n = J.Num(value).Value;
        if (rule.TryGetValue("minimum", out var minValRaw) && J.Num(minValRaw) is double minVal && n < minVal)
            Fail(output, path, "数值低于允许下限。", "minimum: " + J.FormatNumber(minVal));
        if (rule.TryGetValue("maximum", out var maxValRaw) && J.Num(maxValRaw) is double maxVal && n > maxVal)
            Fail(output, path, "数值超过允许上限。", "maximum: " + J.FormatNumber(maxVal));
    }

    private static int EnumerateRunesCount(this string s)
    {
        int count = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
            count++;
        }
        return count;
    }
}

internal sealed class SemanticResult
{
    public List<Issue> Errors = new List<Issue>();
    public List<Issue> Warnings = new List<Issue>();
}

internal static class SemanticValidator
{
    public static SemanticResult Validate(Dictionary<string, object> doc, Dictionary<string, Asset> assets)
    {
        var result = new SemanticResult();
        void Err(string path, string msg, string detail = "") =>
            result.Errors.Add(new Issue { Path = path, Message = msg, Detail = detail ?? "" });
        void Warn(string path, string msg, string detail = "") =>
            result.Warnings.Add(new Issue { Path = path, Message = msg, Detail = detail ?? "", Warning = true });

        string packId = J.GetStr(doc, "id");
        List<Dictionary<string, object>> Arr(string key)
        {
            var outList = new List<Dictionary<string, object>>();
            if (!doc.TryGetValue(key, out var raw)) return outList;
            var list = J.List(raw);
            if (list == null) return outList;
            foreach (var item in list) outList.Add(item as Dictionary<string, object>);
            return outList;
        }
        var fishArr = Arr("fish");
        var baitArr = Arr("baits");
        var siteArr = Arr("sites");
        var orderArr = Arr("orders");
        var animArr = Arr("animations");

        if (packId.StartsWith("core.", StringComparison.Ordinal))
            Err("$.id", "core 为保留命名空间，请更换包 ID。", packId);

        // images
        long totalBytes = 0;
        foreach (var (path, fieldPath) in PackData.CollectImageRefs(doc))
        {
            Asset asset = null;
            assets?.TryGetValue(path, out asset);
            if (asset == null || asset.Bytes == null)
            {
                Err(fieldPath, "图片不存在，请选择 PNG 图片。", path);
                continue;
            }
            totalBytes += asset.Bytes.Length;
            if (!Core.TryPng(asset.Bytes, out _, out _))
                Err(fieldPath, "请提供完整的 PNG，尺寸不超过 2048×2048。", path);
        }
        if (totalBytes > 128L * 1024 * 1024)
            Err("$", "引用图片合计超过 128 MiB 上限。", Core.FormatBytes(totalBytes));

        // duplicate IDs
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kind in new[] { "animations", "fish", "rods", "baits", "sites", "orders" })
        {
            if (!doc.TryGetValue(kind, out var raw) || !(raw is IList list)) continue;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i] as Dictionary<string, object>;
                string id = item == null ? "" : J.GetStr(item, "id");
                if (string.IsNullOrEmpty(id)) continue;
                string p = "$." + kind + "[" + i + "].id";
                if (seen.ContainsKey(id)) Err(p, "同包对象 ID 重复，请重命名。", id);
                else seen[id] = p;
            }
        }

        var ownFish = new Dictionary<string, (int Index, string Rank, string Behavior, HashSet<string> Sites)>(StringComparer.Ordinal);
        for (int i = 0; i < fishArr.Count; i++)
        {
            var f = fishArr[i];
            if (f == null) continue;
            string id = J.GetStr(f, "id");
            if (string.IsNullOrEmpty(id)) continue;
            var sites = new HashSet<string>(StringComparer.Ordinal);
            if (f.TryGetValue("sites", out var sitesRaw) && sitesRaw is IList sl)
                foreach (var s in sl) if (s is string ss) sites.Add(ss);
            ownFish[packId + ":" + id] = (i, J.GetStr(f, "rank"), f.ContainsKey("behavior") ? J.GetStr(f, "behavior") : "legacy", sites);
        }
        var localSites = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        for (int i = 0; i < siteArr.Count; i++)
        {
            var s = siteArr[i];
            if (s == null) continue;
            string id = J.GetStr(s, "id");
            if (!string.IsNullOrEmpty(id)) localSites[packId + ":" + id] = s;
        }
        var knownBaits = new HashSet<string>(Core.CoreBaitIds, StringComparer.Ordinal);
        foreach (var b in baitArr) if (b != null && J.GetStr(b, "id") is string id && id.Length > 0) knownBaits.Add(packId + ":" + id);
        var knownFish = new HashSet<string>(Core.CoreFishIds, StringComparer.Ordinal);
        foreach (var f in fishArr) if (f != null && J.GetStr(f, "id") is string id && id.Length > 0) knownFish.Add(packId + ":" + id);

        bool SiteExists(string id) => Core.BuiltinSiteFactor(id, out _) || localSites.ContainsKey(id);
        double? SiteFactor(string id)
        {
            if (Core.BuiltinSiteFactor(id, out var f)) return f;
            if (localSites.TryGetValue(id, out var s)) return J.GetNum(s, "pullFactor");
            return null;
        }

        // sites
        for (int i = 0; i < siteArr.Count; i++)
        {
            var s = siteArr[i];
            if (s == null) continue;
            string p = "$.sites[" + i + "]";
            if (s.TryGetValue("boss", out var bossRaw) && bossRaw is Dictionary<string, object> boss)
            {
                string bossId = J.GetStr(boss, "fishId");
                if (string.IsNullOrEmpty(bossId)) continue;
                bool found = false;
                string rank = null, behavior = null;
                HashSet<string> sites = null;
                if (ownFish.TryGetValue(bossId, out var own))
                {
                    found = true; rank = own.Rank; behavior = own.Behavior; sites = own.Sites;
                }
                else if (Core.TryCoreFish(bossId, out int idx, out string site, out int rankIndex))
                {
                    found = true;
                    rank = Core.Ranks[rankIndex];
                    behavior = rankIndex == 5 ? "king" : "legacy";
                    sites = new HashSet<string>(StringComparer.Ordinal) { site };
                }
                string siteId = packId + ":" + J.GetStr(s, "id");
                if (found)
                {
                    if (rank != "king" || behavior != "king" || sites == null || !sites.Contains(siteId))
                        Err(p + ".boss.fishId", "鱼王必须引用本场地内已声明为 king 行为、rank 为 king 的鱼。", bossId);
                }
                else if (Core.Owner(bossId) == packId || Core.Owner(bossId) == "core")
                {
                    Err(p + ".boss.fishId", "鱼王必须引用本场地内已声明为 king 行为、rank 为 king 的鱼。", bossId);
                }
                else
                {
                    Warn(p + ".boss.fishId", "引用的鱼王来自其他数据包，本工具无法校验。", bossId);
                }
            }
        }

        // fish
        for (int i = 0; i < fishArr.Count; i++)
        {
            var f = fishArr[i];
            if (f == null) continue;
            string p = "$.fish[" + i + "]";
            var resolvedSites = new List<string>();
            if (f.TryGetValue("sites", out var sitesRaw) && sitesRaw is IList sitesList)
            {
                foreach (var refObj in sitesList)
                {
                    string reference = refObj as string;
                    if (string.IsNullOrEmpty(reference)) continue;
                    if (SiteExists(reference)) resolvedSites.Add(reference);
                    else if (reference.StartsWith(packId + ":", StringComparison.Ordinal) || Core.BuiltinSiteFactor(reference, out _))
                        Err(p + ".sites", "引用的场地不存在。", reference);
                    else
                        Warn(p + ".sites", "引用的场地来自其他数据包，本工具无法校验。", reference);
                }
            }
            if (f.TryGetValue("weightDifficulty", out var wdRaw) && wdRaw is Dictionary<string, object> wd)
            {
                var min = J.GetNum(wd, "min");
                var max = J.GetNum(wd, "max");
                if (min.HasValue && max.HasValue && min.Value > max.Value)
                    Err(p + ".weightDifficulty", "重量难度最小值不能大于最大值。");
            }
            if (J.GetStr(f, "rank") == "king" && J.GetStr(f, "behavior") != "king")
                Err(p + ".behavior", "鱼王必须使用 king 行为。");
            if (J.GetNum(f, "pullSpeed") is double pull)
            {
                double weightMax = 1.10;
                if (f.TryGetValue("weightDifficulty", out var wdRaw2) && wdRaw2 is Dictionary<string, object> wd2 && J.GetNum(wd2, "max") is double wmax)
                    weightMax = wmax;
                double amp = J.GetNum(f, "amplitude") ?? 0.25;
                foreach (var siteId in resolvedSites)
                {
                    var factor = SiteFactor(siteId);
                    if (!factor.HasValue) continue;
                    double upper = pull * weightMax * factor.Value * (1 + amp);
                    if (!(upper < 32))
                        Err(p + ".pullSpeed", "重量难度上界 " + upper.ToString("0.00", CultureInfo.InvariantCulture) + " 不得达到或超过 32。", siteId);
                }
            }
            if (J.GetStr(f, "rank") == "king" && J.GetStr(f, "id") is string fishId && fishId.Length > 0)
            {
                string fullId = packId + ":" + fishId;
                bool referenced = false;
                foreach (var s in siteArr)
                {
                    if (s == null || !s.TryGetValue("boss", out var bossRaw) || !(bossRaw is Dictionary<string, object> boss)) continue;
                    if (J.GetStr(boss, "fishId") != fullId) continue;
                    string sid = packId + ":" + J.GetStr(s, "id");
                    if (resolvedSites.Contains(sid)) { referenced = true; break; }
                }
                if (!referenced)
                    Err(p, "rank 为 king 的鱼必须被其所在场地的 boss.fishId 引用。", fullId);
            }
            if (f.TryGetValue("baitRates", out var ratesRaw) && ratesRaw is Dictionary<string, object> rates)
            {
                foreach (var key in rates.Keys)
                {
                    if (knownBaits.Contains(key)) continue;
                    string owner = Core.Owner(key);
                    if (owner == packId || owner == "core") Err(p + ".baitRates." + key, "引用错误，请核对对象 ID。", key);
                    else Warn(p + ".baitRates." + key, "引用的饵料未随包安装时会被忽略。", key);
                }
            }
        }

        // baits
        for (int i = 0; i < baitArr.Count; i++)
        {
            var b = baitArr[i];
            if (b == null || !b.TryGetValue("fishRates", out var ratesRaw) || !(ratesRaw is Dictionary<string, object> rates)) continue;
            foreach (var key in rates.Keys)
            {
                if (knownFish.Contains(key)) continue;
                string owner = Core.Owner(key);
                if (owner == packId || owner == "core") Err("$.baits[" + i + "].fishRates." + key, "引用错误，请核对对象 ID。", key);
                else Warn("$.baits[" + i + "].fishRates." + key, "引用的鱼种未随包安装时会被忽略。", key);
            }
        }

        List<(int RankIdx, string Rank)> FishAtSite(string siteId)
        {
            var pool = new List<(int, string)>();
            if (Core.BuiltinSiteFactor(siteId, out _))
            {
                for (int i = 0; i < 30; i++)
                {
                    string site = i < 10 ? "lake" : i < 20 ? "creek" : "coast";
                    if (site == siteId) { int r = Core.RankIndexFromMod(i); pool.Add((r, Core.Ranks[r])); }
                }
            }
            foreach (var f in fishArr)
            {
                if (f == null) continue;
                if (!f.TryGetValue("sites", out var sr) || !(sr is IList sl)) continue;
                bool has = false;
                foreach (var x in sl) if (x as string == siteId) { has = true; break; }
                if (!has) continue;
                string rank = J.GetStr(f, "rank");
                pool.Add((Array.IndexOf(Core.Ranks, rank), rank));
            }
            return pool;
        }

        // orders
        for (int i = 0; i < orderArr.Count; i++)
        {
            var o = orderArr[i];
            if (o == null) continue;
            string p = "$.orders[" + i + "]";
            string siteId = J.GetStr(o, "siteId");
            bool siteKnown = false, siteExternal = false;
            if (!string.IsNullOrEmpty(siteId))
            {
                if (SiteExists(siteId)) siteKnown = true;
                else if (siteId.StartsWith(packId + ":", StringComparison.Ordinal) || Core.BuiltinSiteFactor(siteId, out _))
                    Err(p + ".siteId", "引用的场地不存在。", siteId);
                else { siteExternal = true; Warn(p + ".siteId", "引用的场地来自其他数据包，本工具无法校验。", siteId); }
            }
            string kind = J.GetStr(o, "kind");
            if (kind == "species")
            {
                string speciesId = J.GetStr(o, "speciesId");
                if (string.IsNullOrEmpty(speciesId)) Err(p + ".speciesId", "species 委托需要填写 speciesId。");
                else if (speciesId.StartsWith("core:", StringComparison.Ordinal))
                {
                    if (!Core.TryCoreFish(speciesId, out _, out string fishSite, out int rankIndex) || rankIndex == 5 || (!siteExternal && siteId.Length > 0 && fishSite != siteId))
                        Err(p + ".speciesId", "引用错误，请核对对象 ID。", speciesId);
                }
                else if (speciesId.StartsWith(packId + ":", StringComparison.Ordinal))
                {
                    if (!ownFish.TryGetValue(speciesId, out var target) || target.Rank == "king" || (siteId.Length > 0 && !target.Sites.Contains(siteId)))
                        Err(p + ".speciesId", "引用错误，请核对对象 ID。", speciesId);
                }
                else Warn(p + ".speciesId", "引用的鱼种来自其他数据包，本工具无法校验。", speciesId);
            }
            else if (kind == "site")
            {
                if (siteKnown)
                {
                    var pool = FishAtSite(siteId);
                    if (!pool.Any(x => x.Rank != "king")) Err(p + ".siteId", "该场地没有可钓鱼种。", siteId);
                }
            }
            else if (kind == "quality")
            {
                var mr = J.GetNum(o, "minRank");
                if (!mr.HasValue || Math.Truncate(mr.Value) != mr.Value) Err(p + ".minRank", "quality 委托需要填写 minRank（1–4）。");
                else if (siteKnown)
                {
                    int minRank = (int)mr.Value;
                    var pool = FishAtSite(siteId).Where(x => x.Rank != "king" && x.RankIdx >= minRank && x.RankIdx < 5).ToList();
                    if (pool.Count == 0) Err(p + ".minRank", "该场地没有对应品质的鱼种。", siteId);
                }
            }
            string baitId = J.GetStr(o, "rewardBaitId");
            double uses = J.GetNum(o, "rewardBaitUses") ?? 0;
            if (!string.IsNullOrEmpty(baitId) && !knownBaits.Contains(baitId))
            {
                string owner = Core.Owner(baitId);
                if (owner == packId || owner == "core") Err(p + ".rewardBaitId", "引用错误，请核对对象 ID。", baitId);
                else Warn(p + ".rewardBaitId", "引用的奖励饵料未随包安装时会被忽略。", baitId);
            }
            if (uses > 0 && string.IsNullOrEmpty(baitId)) Err(p + ".rewardBaitId", "给予鱼饵次数时必须填写 rewardBaitId。");
            double xp = J.GetNum(o, "rewardXp") ?? 0;
            if (xp <= 0 && uses <= 0) Err(p + ".rewardXp", "奖励需要 rewardXp > 0 或 rewardBaitUses > 0。");
        }

        // animations
        for (int i = 0; i < animArr.Count; i++)
        {
            var a = animArr[i];
            if (a == null || !a.TryGetValue("actions", out var actRaw) || !(actRaw is Dictionary<string, object> actions)) continue;
            foreach (var pair in actions)
            {
                string graph = J.GetStr(pair.Value as Dictionary<string, object>, "desktopGraph");
                if (!string.IsNullOrEmpty(graph))
                    Warn("$.animations[" + i + "].actions." + pair.Key + ".desktopGraph",
                        "请确认宿主已为该角色登记此桌面动作，未登记时会跳过桌面表现。", graph);
            }
        }
        return result;
    }
}

internal static partial class PackDataExtensions
{
}
