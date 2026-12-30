using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KeroTrade;

/// <summary>裝備以外的角色數字（天賦、任務給的部分）。</summary>
public sealed class Character
{
    public static readonly string[] Keys = ["lvl", "fire", "cold", "light", "chaos", "life", "str", "dex", "int", "spirit", "act"];
    readonly Dictionary<string, double> v = Keys.ToDictionary(k => k, k => k == "lvl" ? 1.0 : k == "act" ? 30 : 0);
    public bool NoQuestHint;
    /// <summary>還沒填過角色面板時，抗性和屬性都不準。</summary>
    public bool Calibrated => v["lvl"] > 1 || v["life"] > 0;
    public double this[string k] { get => v[k]; set => v[k] = value; }
    public Character Clone() { var c = new Character { NoQuestHint = NoQuestHint }; foreach (var k in Keys) c[k] = v[k]; return c; }
}

public sealed class Sale
{
    public required Item Item;
    public string Seen = "", Ask = "", Currency = "崇高石";
    public bool Listed, Sold;
}

/// <summary>存在 %APPDATA%\KeroTrade\data.json，格式和 1.0 相同，舊資料直接沿用。</summary>
public sealed class Store
{
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeroTrade", "data.json");
    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly string path;
    public readonly Dictionary<string, Item> Gear = [], Candidates = [];
    public readonly Dictionary<string, Sale> Sales = [];
    public Character Me = new();
    public JsonObject Window = [];
    public string League = Core.DefaultLeague;

    public Store(string path)
    {
        this.path = path;
        if (!File.Exists(path)) return;
        try
        {
            var o = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Window = o["win"]?.DeepClone() as JsonObject ?? [];
            League = Str(o["league"]) is { Length: > 0 } l ? l : League;
            foreach (var (k, n) in o["docs"] as JsonObject ?? []) if (n is JsonObject d) Put(k, d);
            foreach (var k in Candidates.GroupBy(c => c.Value.Text).SelectMany(g => g.Skip(1)).Select(c => c.Key).ToList()) Candidates.Remove(k);
            foreach (var k in Sales.Where(s => !s.Value.Sold).GroupBy(s => s.Value.Item.Text).SelectMany(g => g.OrderByDescending(s => s.Value.Ask != "").Skip(1)).Select(s => s.Key).ToList()) Sales.Remove(k);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            File.Copy(path, path + ".bad", true); // 壞掉的留一份，不直接覆蓋
        }
    }

    static string Str(JsonNode? n) => n is JsonValue v ? v.ToString() : "";
    static bool Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    bool Put(string key, JsonObject d)
    {
        var p = key.Split('/');
        if (p.Length != 2 || !Regex.IsMatch(p[1], @"^[\w-]{1,40}$")) return false;
        if (p[0] == "meta")
        {
            foreach (var k in Character.Keys) if (d[k] is JsonValue v && v.TryGetValue<double>(out var n) && double.IsFinite(n)) Me[k] = n;
            Me.NoQuestHint |= Flag(d["noq"]);
            return true;
        }
        var text = Str(d["text"]);
        if (text == "") return false;
        var it = Core.Parse(text);
        switch (p[0])
        {
            case "gear" when Core.Slots.Any(s => s.Key == p[1]): Gear[p[1]] = it; return true;
            case "cands" when !it.Unknown: Candidates[p[1]] = it; return true;
            case "sales": Sales[p[1]] = new Sale { Item = it, Seen = Str(d["seen"]), Ask = Str(d["ask"]), Currency = Str(d["cur"]) is { Length: > 0 } c ? c : "崇高石", Listed = Flag(d["listed"]), Sold = Flag(d["sold"]) }; return true;
            default: return false;
        }
    }

    JsonObject MeJson() { var o = new JsonObject(); foreach (var k in Character.Keys) o[k] = Me[k]; if (Me.NoQuestHint) o["noq"] = true; return o; }
    static JsonObject T(Item i) => new() { ["text"] = i.Text };
    static JsonObject T(Sale s) => new() { ["text"] = s.Item.Text, ["seen"] = s.Seen, ["ask"] = s.Ask, ["cur"] = s.Currency, ["listed"] = s.Listed, ["sold"] = s.Sold };

    public void Save()
    {
        var docs = new JsonObject { ["meta/me"] = MeJson() };
        foreach (var (k, i) in Gear) docs["gear/" + k] = T(i);
        foreach (var (k, i) in Candidates) docs["cands/" + k] = T(i);
        foreach (var (k, s) in Sales) docs["sales/" + k] = T(s);
        var root = new JsonObject { ["docs"] = docs, ["win"] = Window.DeepClone(), ["league"] = League };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", root.ToJsonString(Json));
        File.Move(path + ".tmp", path, true);
    }

    public string Export()
    {
        JsonObject Map<V>(Dictionary<string, V> d, Func<V, JsonObject> f) { var o = new JsonObject(); foreach (var (k, v) in d) o[k] = f(v); return o; }
        return new JsonObject { ["v"] = 1, ["me"] = MeJson(), ["gear"] = Map(Gear, T), ["cands"] = Map(Candidates, T), ["sales"] = Map(Sales, T) }.ToJsonString(Json);
    }

    public static bool IsBackup(string? t) => t is not null && Regex.IsMatch(t, @"^\s*\{\s*""v""\s*:\s*1\s*,") && t.Contains("\"gear\"");

    /// <summary>記下現在的樣子，給「復原」用。</summary>
    public Action Snapshot()
    {
        var (g, c, m) = (Gear.ToList(), Candidates.ToList(), Me.Clone());
        var s = Sales.Select(x => (x.Key, V: new Sale { Item = x.Value.Item, Seen = x.Value.Seen, Ask = x.Value.Ask, Currency = x.Value.Currency, Listed = x.Value.Listed, Sold = x.Value.Sold })).ToList();
        return () =>
        {
            Gear.Clear(); Candidates.Clear(); Sales.Clear(); Me = m;
            foreach (var (k, v) in g) Gear[k] = v;
            foreach (var (k, v) in c) Candidates[k] = v;
            foreach (var (k, v) in s) Sales[k] = v;
        };
    }

    /// <summary>讀網頁版或另一台電腦的備份，回傳還原幾件；不是備份就回傳 -1。</summary>
    public int Import(string? text)
    {
        JsonObject o;
        try { if (JsonNode.Parse(text ?? "") is not JsonObject x || x["gear"] is not JsonObject) return -1; o = x; }
        catch (JsonException) { return -1; }
        var n = 0;
        foreach (var c in new[] { "gear", "cands", "sales" })
            foreach (var (k, d) in o[c] as JsonObject ?? []) if (d is JsonObject j && Put(c + "/" + k, j)) n++;
        if (o["me"] is JsonObject me) Put("meta/me", me);
        Save();
        return n;
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];
}
