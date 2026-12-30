using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KeroTrade;

/// <summary>一件裝備：從遊戲或交易所複製的文字讀出來的內容。</summary>
public sealed class Item
{
    public string Text = "", Name = "", Base = "", Cls = "", Rarity = "", Slot = "";
    public string? Price;
    public int ReqLevel;
    public readonly Dictionary<string, double> Req = new() { ["str"] = 0, ["dex"] = 0, ["int"] = 0 };
    public readonly Dictionary<string, double> S = Core.Labels.ToDictionary(x => x.Key, _ => 0.0);
    public bool Unique => Rarity.Contains("傳奇") || Rarity.Contains("Unique");
    public bool Unknown => Slot == "";
    public string Title => string.Join(" ", new[] { Name, Base }.Where(x => x != "")) is { Length: > 0 } t ? t : Cls is { Length: > 0 } ? Cls : "未命名";
    public IEnumerable<string> Stats => Core.Labels.Where(l => S[l.Key] != 0).Select(l => $"{l.Value} {Core.N(S[l.Key])}{(Core.Percent.Contains(l.Key) ? "%" : "")}");
    public string Summary => Stats.Any() ? string.Join("、", Stats) : "沒有讀到有用的屬性";
}

public sealed record Judgement(string Slot, double Score, Dictionary<string, double> Diff, List<string> Alerts, Dictionary<string, double> Now, Dictionary<string, double> After);

public static class Core
{
    public static readonly KeyValuePair<string, string>[] Slots =
    [
        new("helmet", "頭盔"), new("chest", "胸甲"), new("gloves", "手套"), new("boots", "鞋子"), new("belt", "腰帶"), new("amulet", "項鍊"),
        new("ring1", "戒指 1"), new("ring2", "戒指 2"), new("w1", "武器組 1"), new("w2m", "武器組 2 主手"), new("w2o", "武器組 2 副手"),
    ];
    public static string SlotName(string k) => Slots.First(x => x.Key == k).Value;

    public static readonly KeyValuePair<string, string>[] Labels =
    [
        new("life", "生命"), new("mana", "魔力"), new("fire", "火抗"), new("cold", "冰抗"), new("light", "電抗"), new("chaos", "混沌抗"),
        new("def", "護甲閃避"), new("es", "能量護盾"), new("ms", "跑速"), new("as", "攻速"), new("spirit", "精魂"), new("acc", "命中"),
        new("str", "力量"), new("dex", "敏捷"), new("int", "智慧"), new("leech", "生命偷取"), new("melee", "近戰技能等級"),
        new("pdps", "物理 DPS"), new("edps", "元素 DPS"),
    ];
    public static string Label(string k) => Labels.First(x => x.Key == k).Value;
    public static readonly HashSet<string> Percent = ["fire", "cold", "light", "chaos", "ms", "as", "leech"];
    public static readonly string[] Elements = ["fire", "cold", "light"];
    static readonly string[] Attrs = ["str", "dex", "int"];

    static readonly Dictionary<string, double> Weight = new()
    {
        ["life"] = 1, ["def"] = .15, ["es"] = .05, ["ms"] = 5, ["as"] = 8, ["spirit"] = 4, ["acc"] = .15, ["mana"] = .2,
        ["str"] = .5, ["dex"] = .5, ["int"] = .5, ["leech"] = 8, ["melee"] = 60, ["pdps"] = 2, ["edps"] = 1.5,
    };

    public static string N(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);
    public static double Num(string? s) => double.TryParse(s?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : 0;

    // ---------- 讀取裝備文字 ----------

    static readonly Regex Header = new(@"^(?=(?:物品種類|物品类别|Item Class)\s*[:：])", RegexOptions.Multiline);
    public static bool LooksLikeItem(string? t) => t is not null && Regex.IsMatch(t, @"^\s*(物品種類|物品类别|Item Class)\s*[:：]");
    public static List<string> Split(string t) => Header.Split(t.Replace("\r", "").Trim()).Select(x => x.Trim()).Where(x => x != "").ToList();

    static readonly Dictionary<string, string> Currency = new()
    {
        ["exalted"] = "崇高石", ["chaos"] = "混沌石", ["divine"] = "神聖石", ["alch"] = "點金石", ["regal"] = "富豪石",
    };

    const RegexOptions IC = RegexOptions.IgnoreCase;
    static readonly (Regex Re, string Key)[] Simple =
    [
        (new(@"^\+?(-?\d+)\s*(?:to\s+)?(?:最大生命|maximum Life)$", IC), "life"),
        (new(@"^\+?(-?\d+)\s*(?:to\s+)?(?:最大魔力|maximum Mana)$", IC), "mana"),
        (new(@"^\+?(-?\d+)\s*(?:to\s+)?(?:精魂|Spirit)$", IC), "spirit"),
        (new(@"^\+?(-?\d+)\s*(?:to\s+)?(?:命中值?|Accuracy Rating)$", IC), "acc"),
        (new(@"^(?:增加)?\s*(\d+)%\s*(?:increased\s+)?(?:移動速度|Movement Speed)$", IC), "ms"),
        (new(@"^\+?(-?\d+)\s*(?:點)?\s*(?:to\s+)?(?:力量|Strength)$", IC), "str"),
        (new(@"^\+?(-?\d+)\s*(?:點)?\s*(?:to\s+)?(?:敏捷|Dexterity)$", IC), "dex"),
        (new(@"^\+?(-?\d+)\s*(?:點)?\s*(?:to\s+)?(?:智慧|Intelligence)$", IC), "int"),
        (new(@"^(?:增加)?\s*(\d+)%\s*(?:increased\s+)?(?:攻擊速度|Attack Speed)$", IC), "as"),
        (new(@"^以([\d.]+)%物理攻擊傷害偷取生命$"), "leech"),
        (new(@"^Leeches ([\d.]+)% of Physical Damage as Life$", IC), "leech"),
    ];

    public static Item Parse(string text)
    {
        var it = new Item { Text = text };
        var s = it.S;
        var lines = text.Replace("\r", "").Split('\n')
            .Select(l => l.Trim().Replace('：', ':'))
            .Select(l => Regex.Replace(l, @"(\d)\([-\d.–]+\)", "$1")) // 進階複製的範圍 27(26-30)
            .Select(l => Regex.Replace(l, @"\s*\((?:implicit|rune|enchant|crafted|desecrated|augmented|fractured|固定|符文|附魔|工藝)[^)]*\)", "", IC))
            .Where(l => l != "").ToList();

        bool req = false, range = false;
        double phys = 0, elem = 0, aps = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            Match m;
            if (l.StartsWith("---")) { req = false; continue; }
            if (l.StartsWith('{') || Regex.IsMatch(l, @"^(命定|Bonded)\s*:")) continue;
            if ((m = Regex.Match(l, @"^(?:物品種類|物品类别|Item Class)\s*:\s*(.+)")).Success) { it.Cls = m.Groups[1].Value; continue; }
            if ((m = Regex.Match(l, @"^(?:稀有度|Rarity)\s*:\s*(.+)")).Success)
            {
                it.Rarity = m.Groups[1].Value;
                var names = lines.Skip(i + 1).TakeWhile(x => !x.StartsWith("---")).Take(2).ToList();
                it.Name = names.ElementAtOrDefault(0) ?? "";
                it.Base = names.ElementAtOrDefault(1) ?? "";
                continue;
            }
            if ((m = Regex.Match(l, @"~(?:b/o|price)\s+([\d./]+)\s+(\S+)")).Success)
            {
                it.Price = m.Groups[1].Value + " " + Currency.GetValueOrDefault(m.Groups[2].Value, m.Groups[2].Value);
                continue;
            }
            if (Regex.IsMatch(l, @"^(需求|Requirements|Requires)\s*:?")) req = true;
            if (req)
            {
                if ((m = Regex.Match(l, @"(?:等級|Level)\s*:?\s*(\d+)")).Success) it.ReqLevel = int.Parse(m.Groups[1].Value);
                var rest = Regex.Replace(l, @"(?:等級|Level)\s*:?\s*\d+,?", "");
                foreach (var (names, key) in new[] { ("力量|Str(?:ength)?", "str"), ("敏捷|Dex(?:terity)?", "dex"), ("智慧|Int(?:elligence)?", "int") })
                {
                    var x = Regex.Match(rest, $@"(\d+)\s*(?:{names})");
                    if (!x.Success) x = Regex.Match(rest, $@"(?:{names})\s*:?\s*(\d+)");
                    if (x.Success) it.Req[key] = double.Parse(x.Groups[1].Value);
                }
                continue;
            }
            if ((m = Regex.Match(l, @"^(?:護甲值?|Armour|閃避值?|Evasion Rating)\s*:\s*([\d,]+)")).Success) { s["def"] += Num(m.Groups[1].Value.Replace(",", "")); continue; }
            if ((m = Regex.Match(l, @"^(?:能量護盾|Energy Shield)\s*:\s*(\d+)")).Success) { s["es"] += Num(m.Groups[1].Value); continue; }
            const string span = @"(\d+)\s*(?:到|至|-|–|to)\s*(\d+)";
            if ((m = Regex.Match(l, @"^(?:物理傷害|Physical Damage)\s*:\s*" + span)).Success) { phys = (Num(m.Groups[1].Value) + Num(m.Groups[2].Value)) / 2; continue; }
            if (Regex.IsMatch(l, @"^(?:元素傷害|火焰傷害|冰冷傷害|閃電傷害|Elemental Damage|Fire Damage|Cold Damage|Lightning Damage)\s*:"))
            {
                foreach (Match x in Regex.Matches(l, span)) elem += (Num(x.Groups[1].Value) + Num(x.Groups[2].Value)) / 2;
                continue;
            }
            if ((m = Regex.Match(l, @"^(?:每秒攻擊次數|Attacks per Second)\s*:\s*([\d.]+)")).Success) { aps = Num(m.Groups[1].Value); range = true; continue; }
            if ((m = Regex.Match(l, @"^([+-]?\d+)%\s*(?:to\s+)?(.*?)(?:抗性|Resistances?)$", IC)).Success)
            {
                var v = Num(m.Groups[1].Value);
                var w = m.Groups[2].Value;
                if (Regex.IsMatch(w, "最大|maximum", IC)) continue;
                var all = Regex.IsMatch(w, "元素|Elemental", IC);
                if (all || Regex.IsMatch(w, "火焰|Fire", IC)) s["fire"] += v;
                if (all || Regex.IsMatch(w, "冰冷|Cold", IC)) s["cold"] += v;
                if (all || Regex.IsMatch(w, "閃電|Lightning", IC)) s["light"] += v;
                if (Regex.IsMatch(w, "混沌|Chaos", IC)) s["chaos"] += v;
                continue;
            }
            if ((m = Regex.Match(l, @"^\+?(-?\d+)\s*(?:點)?\s*(?:to\s+)?(?:全部能力值|全部屬性|all Attributes)$", IC)).Success)
            {
                foreach (var a in Attrs) s[a] += Num(m.Groups[1].Value);
                continue;
            }
            var hit = false;
            foreach (var (re, key) in Simple)
                if ((m = re.Match(l)).Success) { s[key] += Num(m.Groups[1].Value); hit = true; break; }
            if (hit) continue;
            m = Regex.Match(l, @"近戰技能的?等級\s*\+(\d+)");
            if (!m.Success) m = Regex.Match(l, @"\+(\d+)\s*(?:全部)?近戰技能");
            if (!m.Success) m = Regex.Match(l, @"\+(\d+) to Level of all Melee Skills", IC);
            if (m.Success) s["melee"] += Num(m.Groups[1].Value);
        }
        if (range) { s["pdps"] = Math.Round(phys * aps, 1); s["edps"] = Math.Round(elem * aps, 1); s["as"] = 0; }

        var c = it.Cls != "" ? it.Cls : it.Base;
        bool Is(string p) => Regex.IsMatch(c, p);
        it.Slot = Is("戒指|Ring") ? "ring" : Is("項鍊|護身符|Amulet") ? "amulet" : Is("腰帶|Belt") ? "belt" : Is("手套|Glove") ? "gloves"
            : Is("鞋|靴|Boot") ? "boots" : Is("頭|盔|Helm") ? "helmet" : Is("胸|身體|Body") ? "chest" : Is("盾|法器|箭袋|Shield|Buckler|Focus|Quiver|Foci") ? "w2o"
            : Is("雙手|Two Hand") ? "w1" : range || Is("劍|斧|錘|爪|匕|矛|杖|弓|弩|Sword|Axe|Mace|Spear|Staff|Bow|Wand") ? "w2m" : "";
        return it;
    }

    // ---------- 角色數字 ----------

    static bool SecondSet(string slot) => slot is "w2m" or "w2o";

    public static Dictionary<string, double> Sum(IReadOnlyDictionary<string, Item> gear)
    {
        var t = Labels.ToDictionary(x => x.Key, _ => 0.0);
        foreach (var (k, g) in gear)
            if (!SecondSet(k))
                foreach (var x in g.S) t[x.Key] += x.Value;
        return t;
    }

    public static Dictionary<string, double> Total(IReadOnlyDictionary<string, Item> gear, Character me)
    {
        var t = Sum(gear);
        var o = new Dictionary<string, double>(t);
        foreach (var e in Elements) o[e] = Math.Round(me[e] + t[e] - me["act"], 1);
        o["chaos"] = me["chaos"] + t["chaos"];
        foreach (var e in new[] { "str", "dex", "int", "spirit" }) o[e] = me[e] + t[e];
        o["life"] = Math.Round(me["life"] + (t["life"] + 2 * t["str"]) * 1.04);
        return o;
    }

    /// <summary>用角色面板的數字反推「裝備以外」的部分。</summary>
    public static Character Calibrate(IReadOnlyDictionary<string, Item> gear, Character me, IReadOnlyDictionary<string, double> sheet)
    {
        var t = Sum(gear);
        var m = me.Clone();
        foreach (var (k, v) in sheet)
            m[k] = k switch
            {
                "lvl" or "act" => v,
                "life" => v - (t["life"] + 2 * t["str"]) * 1.04,
                _ => v - t[k] + (Elements.Contains(k) ? me["act"] : 0),
            };
        return m;
    }

    static double Score(Dictionary<string, double> o)
    {
        var n = Weight.Sum(w => o[w.Key] * w.Value) + Math.Min(o["chaos"], 75);
        foreach (var e in Elements) n += Math.Min(o[e], 75) * 3 + Math.Clamp(o[e] - 75, 0, 30) * .8;
        return n;
    }

    public static Judgement Judge(Item it, IReadOnlyDictionary<string, Item> gear, Character me)
    {
        var alerts = new List<string>();
        if (SecondSet(it.Slot))
        {
            gear.TryGetValue(it.Slot, out var cur);
            var df = it.S.ToDictionary(x => x.Key, x => Math.Round(x.Value - (cur?.S[x.Key] ?? 0), 1));
            if (cur is null) alerts.Add($"還不知道你身上的{SlotName(it.Slot)}是哪件，先登記才能比。");
            return new(it.Slot, Weight.Sum(w => df[w.Key] * w.Value), df, alerts, it.S.ToDictionary(x => x.Key, x => cur?.S[x.Key] ?? 0), it.S);
        }
        var now = Total(gear, me);
        string slot = it.Slot; double best = double.NegativeInfinity; Dictionary<string, double> o = now;
        foreach (var sl in it.Slot == "ring" ? new[] { "ring1", "ring2" } : new[] { it.Slot })
        {
            var x = Total(new Dictionary<string, Item>(gear) { [sl] = it }, me);
            var n = Score(x) - Score(now);
            if (n > best) (slot, best, o) = (sl, n, x);
        }
        var d = Labels.ToDictionary(x => x.Key, x => Math.Round(o[x.Key] - now[x.Key], 1));
        if (me.Calibrated) foreach (var a in Attrs)
        {
            var have = o[a] - it.S[a];
            if (it.Req[a] > have) alerts.Add($"{Label(a)}需要 {N(it.Req[a])}，換上時你只有 {N(have)}，差 {N(it.Req[a] - have)}。");
        }
        if (me.Calibrated) foreach (var (k, g) in gear)
            if (k != slot && !SecondSet(k))
                foreach (var a in Attrs)
                    if (g.Req[a] > o[a] - g.S[a]) alerts.Add($"換掉後{Label(a)}不夠穿{SlotName(k)}（要 {N(g.Req[a])}）。");
        if (me.Calibrated && it.ReqLevel > me["lvl"]) alerts.Add($"需要等級 {it.ReqLevel}，你現在 {N(me["lvl"])}。");
        if (d["spirit"] < 0) alerts.Add($"少 {N(-d["spirit"])} 精魂，常駐技能可能開不滿。");
        if (!gear.TryGetValue(slot, out var old)) alerts.Add($"還不知道你身上的{SlotName(slot)}是哪件，先登記才能比。");
        else if (old.Unique) alerts.Add("身上那件是傳奇，特殊效果沒算進分數，要自己衡量。");
        return new(slot, best, d, alerts, now, o);
    }

    // ---------- 交易所 ----------

    static readonly Dictionary<string, string> Category = new()
    {
        ["helmet"] = "armour.helmet", ["chest"] = "armour.chest", ["gloves"] = "armour.gloves", ["boots"] = "armour.boots", ["belt"] = "accessory.belt",
        ["amulet"] = "accessory.amulet", ["ring1"] = "accessory.ring", ["ring2"] = "accessory.ring", ["ring"] = "accessory.ring", ["w1"] = "weapon.twosword", ["w2o"] = "armour.shield",
    };
    static readonly Dictionary<string, string> StatId = new()
    {
        ["life"] = "explicit.stat_3299347043", ["ms"] = "explicit.stat_2250533757", ["spirit"] = "explicit.stat_3981240776",
        ["fire"] = "pseudo.pseudo_total_fire_resistance", ["cold"] = "pseudo.pseudo_total_cold_resistance", ["light"] = "pseudo.pseudo_total_lightning_resistance",
        ["ele"] = "pseudo.pseudo_total_elemental_resistance", ["as"] = "explicit.stat_681332047", ["melee"] = "explicit.stat_9187492",
        ["str"] = "explicit.stat_4080418644", ["dex"] = "explicit.stat_3261801346", ["int"] = "explicit.stat_328541901", ["mana"] = "explicit.stat_1050105434", ["acc"] = "explicit.stat_803737631",
    };
    public const string DefaultLeague = "Conquerors of Wraeclast";

    public static string SearchUrl(string slot, IReadOnlyDictionary<string, double> min, string league, double level = 0, double budget = 0, bool unique = false)
    {
        static JsonObject F(string k, JsonObject v) => new() { ["filters"] = new JsonObject { [k] = v } };
        var stats = new JsonArray(min.Where(x => x.Value > 0 && StatId.ContainsKey(x.Key))
            .Select(x => (JsonNode)new JsonObject { ["id"] = StatId[x.Key], ["value"] = new JsonObject { ["min"] = x.Value } }).ToArray());
        var type = new JsonObject();
        if (Category.TryGetValue(slot, out var cat)) type["category"] = new JsonObject { ["option"] = cat };
        if (unique) type["rarity"] = new JsonObject { ["option"] = "unique" };
        var filters = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = type } };
        if (level > 0) filters["req_filters"] = F("lvl", new() { ["max"] = level });
        if (budget > 0) filters["trade_filters"] = F("price", new() { ["max"] = budget });
        if (min.GetValueOrDefault("pdps") is > 0 and var p) filters["equipment_filters"] = F("pdps", new() { ["min"] = p });
        var q = new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = "securable" },
                ["stats"] = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = stats }),
                ["filters"] = filters,
            },
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
        return "https://www.pathofexile.com/trade2/search/poe2/" + Uri.EscapeDataString(league) + "?q=" + Uri.EscapeDataString(q.ToJsonString());
    }

    /// <summary>找和這件差不多的。傳奇用全部屬性去找，才會找到同一件。</summary>
    public static string SimilarUrl(Item i, string league, double loose = .8)
    {
        var m = new Dictionary<string, double>();
        void Add(string k, double v, double? f = null) { if (v > 0) m[k] = Math.Floor(v * (f ?? loose)); }
        Add("life", i.S["life"]); Add("ele", Elements.Sum(e => i.S[e])); Add("ms", i.S["ms"], loose < .8 ? .8 : 1); Add("spirit", i.S["spirit"]); Add("melee", i.S["melee"], 1); Add("pdps", i.S["pdps"]);
        if (i.Unique) foreach (var k in new[] { "str", "dex", "int", "mana", "acc" }) Add(k, i.S[k], loose - .2);
        return SearchUrl(i.Slot, m, league, unique: i.Unique);
    }

    /// <summary>不用查價就先猜值不值得賣：0 丟、1 可以查、2 值得查。</summary>
    public static (int Level, string Why) Worth(Item i)
    {
        var s = i.S;
        var good = new List<string>();
        void If(bool ok, string k) { if (ok) good.Add($"{Label(k)} {N(s[k])}{(Percent.Contains(k) ? "%" : "")}"); }
        If(s["life"] >= 90, "life"); If(s["ms"] >= 30, "ms"); If(s["spirit"] >= 30, "spirit"); If(s["melee"] >= 3, "melee"); If(s["pdps"] >= 200, "pdps"); If(s["as"] >= 12, "as");
        foreach (var e in Elements) If(s[e] >= 35, e);
        if (Elements.Sum(e => s[e]) is >= 70 and var all) good.Add($"三抗共 {N(all)}%");
        if (i.Unique) return (1, "傳奇裝備，要查才知道");
        return good.Count switch { 0 => (0, "沒有特別高的屬性"), 1 => (1, good[0] + " 不錯"), _ => (2, string.Join("、", good.Take(3)) + " 都不錯") };
    }

    /// <summary>照缺的抗性先填好搜尋條件。</summary>
    public static Dictionary<string, double> Preset(string slot, IReadOnlyDictionary<string, Item> gear, Character me)
    {
        if (slot == "w1") return new() { ["pdps"] = 170, ["melee"] = 3 };
        var v = new Dictionary<string, double> { ["life"] = 50 };
        if (slot == "boots") v["ms"] = 20;
        var o = Total(gear.Where(x => x.Key != slot).ToDictionary(), me);
        var gap = Elements.Select(e => (e, g: 75 - o[e])).Where(x => x.g > 0).OrderByDescending(x => x.g).ToList();
        if (gap.Count > 0) v[gap[0].e] = Math.Min(20, gap[0].g);
        if (gap.Count > 1) v["ele"] = 40;
        if (slot is "chest" or "amulet" && gear.TryGetValue(slot, out var cur) && cur.S["spirit"] > 0) v["spirit"] = cur.S["spirit"];
        return v;
    }

    /// <summary>從交易所結果頁複製的文字抓出要價，取最常見的通貨。</summary>
    public static (string Currency, List<double> Values)? Prices(string? t)
    {
        var a = Regex.Matches(t ?? "", @"~(?:b/o|price)\s+([\d.]+)\s+([a-z]+)").Take(12)
            .Select(m => (v: Num(m.Groups[1].Value), c: m.Groups[2].Value)).Where(x => x.v > 0 && x.c is "exalted" or "chaos" or "divine").ToList();
        if (a.Count == 0) return null;
        var cur = a.Take(6).GroupBy(x => x.c).OrderByDescending(g => g.Count()).First().Key;
        return (Currency[cur], a.Where(x => x.c == cur).Select(x => x.v).ToList());
    }

    /// <summary>略過明顯偏低的，建議掛剩下最便宜的價格。</summary>
    public static double? Suggest(string? seen)
    {
        var a = Regex.Matches(seen ?? "", @"[\d.]+").Select(m => Num(m.Value)).Where(x => x > 0).Order().ToList();
        return a.Count == 0 ? null : a.First(x => x > a[a.Count / 2] * .5);
    }
}
