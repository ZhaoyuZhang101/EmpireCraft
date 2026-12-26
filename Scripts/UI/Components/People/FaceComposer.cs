using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.UI.Components;

// 真实人物头像的配装与拼图：照网页终端的 lookParts、ptCelPreset、ptCompose(见 Terminal/index.html 的 PORTRAIT-RENDER 一段)移过来，
// 只做头肩这一块，所以腰带、裙裤、鞋这些落在画面外的规矩都没搬。同一个人(同一串外貌依据、同一个种子)在手机和游戏里是同一张脸。
// 图与表由 Tools/PixelFolk/normal/game_pack.py 从网页那份生成(Assets/Portraits)；网页的配装规则改了，这里要跟着改，
// tests/RealFaces 逐张与网页比对。
// 不碰 Unity 的类型：像素都是从上往下的 RGBA 字节，测试里能单独编。只在主线程用
public sealed class FaceComposer
{
    // 一张拼好的头像：正方，RGBA，从上往下
    public sealed class Face
    {
        public int Side;
        public byte[] Pixels;
    }

    private sealed class Part
    {
        public string Slot, Role, HairMode, RequiresHat, Fabric, Overlay, Attached;
        public string[] FitsRobes, Required, CoversAttached;
        public int[] ArmsClip;
        public bool UnderOuter, OverShoes, HatIncompatible, Cel;
    }

    private sealed class Style
    {
        public string Sprite, Back, Sex;
        public bool Child;
    }

    private sealed class Garment
    {
        public string Slot, Sex;
        public bool Child;
    }

    // 图集里的一块：X/Y 在图集上，At 在整张画布上
    private struct Block
    {
        public int X, Y, W, H, AtX, AtY;
    }

    // 从图集抄出来的一层，可以改
    private sealed class Layer
    {
        public int X, Y, W, H;
        public byte[] Pixels;
    }

    // 一个人穿戴成什么样
    private sealed class Look
    {
        public string Child, Body, Hair, HairColor, Fabric = "original", Age = "adult", Beard = "none", Mark = "none";
        public List<string> Items = new();
        public int FaceIndex;
        public double[] Tone;
    }

    private readonly byte[] _atlas;
    private readonly int _atlasWidth, _scale, _width, _height, _childHeight;
    private readonly JObject _tables;
    private readonly Dictionary<string, Part> _parts = new();
    private readonly Dictionary<string, Block> _sprites = new();
    private readonly Dictionary<string, Style> _styles = new();
    private readonly Dictionary<string, Garment> _wardrobe = new(), _faces = new();
    private readonly Dictionary<string, int> _faceIndex = new();
    private readonly List<string> _order;
    private readonly int[] _crop, _childCrop;
    private readonly int _hairBottom, _liangbatou;

    public FaceComposer(JObject tables, byte[] atlas, int atlasWidth)
    {
        _tables = tables;
        _atlas = atlas;
        _atlasWidth = atlasWidth;
        _scale = (int)tables["scale"];
        _width = (int)tables["canvas"][0];
        _crop = Ints(tables["faceCrop"]);
        _childCrop = Ints(tables["childFaceCrop"]);
        _height = (_crop[3] + _scale - 1) / _scale;
        _childHeight = (_childCrop[3] + _scale - 1) / _scale;
        _order = tables["order"].Select(slot => (string)slot).ToList();
        _hairBottom = (int)tables["anchors"]["hair_bottom"];
        _liangbatou = (int)tables["anchors"]["liangbatou_start"];
        foreach (JProperty row in ((JObject)tables["sprites"]).Properties())
        {
            int[] n = Ints(row.Value);
            _sprites[row.Name] = new Block { X = n[0], Y = n[1], W = n[2], H = n[3], AtX = n[4], AtY = n[5] };
        }
        foreach (JProperty row in ((JObject)tables["meta"]).Properties())
        {
            JToken m = row.Value;
            _parts[row.Name] = new Part
            {
                Slot = (string)m["slot"], Role = (string)m["palette_role"], HairMode = (string)m["hair_mode"], RequiresHat = (string)m["requires_hat"],
                Fabric = (string)m["fabric"], Overlay = (string)m["overlay"], Attached = (string)m["attached_layer"], FitsRobes = Names(m["fits_robes"]),
                Required = Names(m["required_layers"]), CoversAttached = Names(m["covers_attachments"]),
                ArmsClip = m["body_arms_clip"] == null ? null : Ints(m["body_arms_clip"]), UnderOuter = (bool?)m["under_outer"] == true,
                OverShoes = (bool?)m["over_shoes"] == true, HatIncompatible = (bool?)m["hat_incompatible"] == true, Cel = (bool?)m["cel"] == true
            };
        }
        foreach (JProperty row in ((JObject)tables["hairStyles"]).Properties())
            _styles[row.Name] = new Style
            {
                Sprite = (string)row.Value["sprite"], Back = (string)row.Value["back"], Sex = (string)row.Value["sex"],
                Child = (string)row.Value["fit"] == "child"
            };
        Garments((JObject)tables["wardrobe"], _wardrobe);
        Garments((JObject)tables["faceStyles"], _faces);
        foreach (JProperty row in ((JObject)tables["faceStyles"]).Properties()) _faceIndex[row.Name] = (int)row.Value["index"];
    }

    private static void Garments(JObject rows, Dictionary<string, Garment> into)
    {
        foreach (JProperty row in rows.Properties())
            into[row.Name] = new Garment { Slot = (string)row.Value["slot"], Sex = (string)row.Value["sex"], Child = (string)row.Value["fit"] == "child" };
    }

    private static int[] Ints(JToken list) => list.Select(value => (int)value).ToArray();
    private static string[] Names(JToken list) => list?.Select(value => (string)value).ToArray();

    // look：外貌依据(见 TerminalHost.LookText)；id：定脸的种子(见 TerminalHost.Pid)
    public Face Draw(string look, string id)
    {
        look ??= "";
        string[] a = look.Split('|');
        uint seed = Hash(string.IsNullOrEmpty(id) ? look : id);
        string costume = Costume(a, seed);
        if (costume != null && _sprites.TryGetValue("@" + costume, out _)) return DrawCostume(costume, FaceIndex(a, id));
        Look worn = Dress(a, look, id, seed);
        // 没有本文化衣裳的(日本、别的文化)只画头，不硬套别人的衣服(同网页的 headOnly)
        string civ = Civ(At(a, 3), At(a, 9));
        if (worn.Child == null && At(a, 4) != "1" && Period(Tier(a), false) < 6 && Worn(a, IsChild(a)).All(pair => pair.Key == "face") &&
            (civ == "other" || civ == "jp" || At(a, 0) == "f" && civ == "nomad" && At(a, 8) != "1"))
            worn.Items.Clear();
        return Compose(worn);
    }

    // 同样的穿戴、同样的脸拼出来是同一张图
    public string KeyOf(string look, string id)
    {
        string[] a = (look ?? "").Split('|');
        string costume = Costume(a, Hash(string.IsNullOrEmpty(id) ? look : id));
        return costume != null && _sprites.ContainsKey("@" + costume) ? "@" + costume + "/" + FaceIndex(a, id) : look + "#" + id;
    }

    #region 配装

    private static string At(string[] a, int index) => index < a.Length ? a[index] : "";

    // 网页的 hashStr(FNV-1a，按 UTF-16 码元)
    private static uint Hash(string text)
    {
        uint hash = 2166136261u;
        foreach (char letter in text ?? "") hash = unchecked((hash ^ letter) * 16777619u);
        return hash;
    }

    private static int Tier(string[] a) => int.TryParse(At(a, 5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tier) ? tier : 5;

    // 科技时代档 → 衣冠的时期(0 上古、1 青铜、2 铁器、3 中古、4 火药、5 近代、6 现代)；现代政体至少算近代
    private static int Period(int tier, bool modern)
    {
        int period = tier <= 2 ? 0 : tier <= 6 ? tier - 2 : tier <= 8 ? 5 : 6;
        return modern ? Math.Max(5, period) : period;
    }

    private static bool Huaxia(string culture) => culture is "china" or "huaxia" or "shanhai";

    private static string Civ(string line, string culture)
    {
        if (Huaxia(culture.ToLowerInvariant())) return "hx";
        return line switch
        {
            "Huaxia" or "Origins" or "" => "other",
            "Youmu" => "nomad",
            "Arabic" => "arab",
            "Japan" => "jp",
            _ => "west"
        };
    }

    private static bool IsChild(string[] a)
    {
        string flag = At(a, 10);
        if (flag is "0" or "1") return flag == "1";
        return At(a, 0) is "m" or "f" && int.TryParse(At(a, 1), out int age) && age < 16;
    }

    private string SlotOf(string key) => key != null && _parts.TryGetValue(key, out Part part) ? part.Slot : null;

    // 买来换上的(手机衣橱)：这一样 = 哪一件；对不上性别、年岁的不算
    private List<KeyValuePair<string, string>> Worn(string[] a, bool child)
    {
        var list = new List<KeyValuePair<string, string>>();
        string sex = At(a, 0) == "f" ? "f" : "m";
        foreach (string entry in At(a, 6).Split(','))
        {
            string[] pair = entry.Split('=');
            if (pair.Length < 2 || pair[1].Length == 0) continue;
            string slot = pair[0], name = pair[1];
            bool fits;
            if (_wardrobe.TryGetValue(name, out Garment garment))
                fits = garment.Child == child && garment.Slot == slot && (garment.Sex == "any" || garment.Sex == sex);
            else if (slot == "face") fits = _faces.TryGetValue(name, out Garment face) && face.Sex == sex && face.Child == child;
            else if (slot == "hair")
                fits = _styles.TryGetValue(name, out Style style) && style.Child == child && (string.IsNullOrEmpty(style.Sex) || style.Sex == sex);
            else fits = child ? slot == "pin" && name == "none" : name == "none" || slot is "dye" or "fabric";
            if (fits) list.Add(new KeyValuePair<string, string>(slot, name));
        }
        return list;
    }

    private int FaceIndex(string[] a, string id)
    {
        bool child = IsChild(a);
        foreach (KeyValuePair<string, string> pair in Worn(a, child))
            if (pair.Key == "face") return _faceIndex[pair.Value];
        string sex = At(a, 0) == "f" ? "f" : "m";
        string seed = string.IsNullOrEmpty(id) ? string.Join("|", sex, At(a, 7), At(a, 9), At(a, 2)) : id;
        int count = child ? 2 : ((JArray)_tables["celFaces"][sex == "f" ? "female" : "male"]).Count;
        return (int)(Hash("face/" + seed) % (uint)count);
    }

    // 有整套画好的衣冠的用那一套(同网页的 ptCelPreset)
    private string Costume(string[] a, uint hash)
    {
        if (a.Length < 10 || IsChild(a) || Worn(a, false).Any(pair => pair.Key != "face")) return null;
        bool female = a[0] == "f", modern = a[4] == "1";
        string role = a[2], culture = a[9].ToLowerInvariant();
        int period = Period(Tier(a), modern);
        bool hx = Huaxia(culture), royal = role is "king" or "emperor", civil = role is "minister" or "governor", court = royal || civil || role == "heir";
        if (role == "pope") return "pope-m";
        if (period >= 6 || modern)
        {
            if (female) return role == "heir" ? "modern-evening" : court || role == "general" ? "modern-female" : hash % 2 == 0 ? "modern-floral" : "modern-pleated";
            return role == "general" ? "modern-uniform" : court ? "modern-suit" : "modern-casual";
        }
        if (a[8] == "1" && period >= 3 && (hx || culture == "manzhou")) return female ? "qing-f" : court ? "qing-m" : null;
        if (hx)
        {
            if (period <= 2) return null;
            if (period == 3) return female ? "tang-f" : civil || role == "heir" ? "tang-m" : null;
            if (female) return "ming-f";
            if (royal) return "ming-emperor";
            if (role == "general") return "ming-army";
            if (civil || role == "heir") return "ming-m";
            return (hash % 3) switch { 0 => "ming-casual", 1 => "ming-dao", _ => "ming-dachang" };
        }
        if (culture is "roma" or "emperor") return period <= 2 ? female ? "rome-f" : "rome-m" : null;
        if (female) return null;
        return culture switch
        {
            "youmu" or "mongol" => period >= 3 ? "mongol-m" : null,
            "arab" or "abbasid" => period >= 3 ? "abbasid-m" : null,
            "viking" => period is 3 or 4 ? "viking-m" : null,
            "asante" or "ashanti" or "akan" => period >= 4 ? "asante-m" : null,
            _ => null
        };
    }

    // 换上一件：同一样的先脱下(连同配在它上头的)；空或 none 是这一样空着
    private void Put(List<string> items, string slot, string key)
    {
        var drop = new HashSet<string>();
        foreach (string item in items)
            if (SlotOf(item) == slot)
            {
                drop.Add(item);
                foreach (string pair in Pairs(item)) drop.Add(pair);
            }
        items.RemoveAll(drop.Contains);
        if (key != null && key != "none" && _parts.ContainsKey(key)) items.Add(key);
    }

    private string[] Pairs(string key) => Names(_tables["pairs"][key]) ?? Array.Empty<string>();

    private static bool Holds(JToken list, string value) => list == null || list.Any(item => (string)item == value);

    private static readonly string[] CourtHair = { "court-updo", "court-cool-lowbun", "court-sweet-halfdown", "court-side-braid" },
        ModernHair = { "court-collar-bob", "court-side-braid", "court-sweet-halfdown" },
        ScholarHair = { "scholar-lowtie", "scholar-warm-topknot", "scholar-high-ponytail" }, ModernCrop = { "scholar-wave-crop", "scholar-sharp-sidesweep" };

    private static readonly string[] ElderBeards = { "goatee", "full", "moustache", "none" }, GeneralBeards = { "stubble", "full", "moustache", "none" },
        Beards = { "none", "none", "stubble", "moustache", "goatee" };

    // 同网页的 lookParts
    private Look Dress(string[] a, string look, string id, uint h)
    {
        string sex = At(a, 0) == "f" ? "f" : "m", role = At(a, 2);
        role = role == "pope" ? "king" : role.Length == 0 ? "commoner" : role;
        int years = int.TryParse(At(a, 1), out int age) && age != 0 ? age : 30;
        bool modern = At(a, 4) == "1";
        string civ = Civ(At(a, 3), At(a, 9));
        int period = Period(Tier(a), modern);
        if (IsChild(a)) return DressChild(a, sex, civ == "hx" && period < 6 && !modern, id);
        bool qing = At(a, 8) == "1" && !modern && period is >= 3 and <= 5 && civ is "hx" or "nomad";

        JToken rule = _tables["looks"].FirstOrDefault(row =>
            (row["sex"] == null || (string)row["sex"] == sex) && Holds(row["role"], role) && Holds(row["civ"], civ) &&
            (row["period"] == null || period >= (int)row["period"][0] && period <= (int)row["period"][1]) &&
            ((bool?)row["modern"] != true || modern) && (row["qing"] == null || (bool)row["qing"] == qing));
        string[] outfits = rule == null ? new[] { sex == "f" ? "rome-f" : "mix-viking-m" }
            : rule["outfit"] is JArray many ? Names(many) : new[] { (string)rule["outfit"] };
        JToken outfit = _tables["outfits"][outfits[h % (uint)outfits.Length]];
        var worn = new Look
        {
            Body = sex == "f" ? "female" : "male", Items = Names(outfit["items"]).ToList(),
            Fabric = (string)rule?["fabric"] ?? (string)outfit["fabric"] ?? "original", FaceIndex = FaceIndex(a, id)
        };
        foreach (string slot in Names(rule?["drop"]) ?? Array.Empty<string>()) Put(worn.Items, slot, null);
        foreach (string key in Names(rule?["add"]) ?? Array.Empty<string>()) Put(worn.Items, SlotOf(key), key);
        worn.Age = years >= (int)_tables["ages"]["elder"] ? "elder" : years >= (int)_tables["ages"]["middle"] ? "middle" : "adult";
        worn.Hair = (string)rule?["hair"] ?? (string)(period >= 5 && !qing ? _tables["hair"]["modern"][sex] : _tables["hair"][sex][civ]) ?? "short";
        if (worn.Hair != "braid")
        {
            bool cut = modern || period >= 6;
            string[] choices = sex == "f" ? cut ? ModernHair : CourtHair : cut ? ModernCrop : ScholarHair;
            worn.Hair = choices[(h >> 8) % (uint)choices.Length];
        }
        if (sex == "m" && years >= 25)
        {
            string[] beards = worn.Age == "elder" ? ElderBeards : role == "general" ? GeneralBeards : Beards;
            worn.Beard = beards[(h >> 11) % (uint)beards.Length];
        }
        uint mark = (h >> 14) % 14u;
        worn.Mark = mark == 0 ? "mole" : mark == 1 && civ == "west" ? "freckles" : "none";
        string[] natural = Names(_tables["natural"][(string)_tables["civCulture"][civ] ?? "generic"] ?? _tables["natural"]["generic"]);
        worn.HairColor = (string)_tables["ageColors"][worn.Age] ?? natural[(h >> 17) % (uint)natural.Length];
        worn.Tone = Tone(At(a, 7));

        List<KeyValuePair<string, string>> wear = Worn(a, false);
        bool Wears(string slot) => wear.Any(pair => pair.Key == slot);
        if (wear.Any(pair => pair.Key == "robe" && !worn.Items.Contains(pair.Value)) && !Wears("outer")) Put(worn.Items, "outer", null);
        foreach (KeyValuePair<string, string> pair in wear)
        {
            if (pair.Key == "hair") worn.Hair = pair.Value;
            else if (pair.Key == "dye")
            {
                if (_tables["hairPalettes"][pair.Value] != null || Hex(pair.Value) != null) worn.HairColor = pair.Value;
            }
            else if (pair.Key == "fabric")
            {
                if (_tables["fabricPalettes"][pair.Value] != null) worn.Fabric = pair.Value;
            }
            else if (pair.Key != "face") Put(worn.Items, pair.Key, pair.Value);
        }
        bool choseHair = Wears("hair"), choseHat = Wears("hat");
        // 自己挑了发式、没挑帽子的，不再自动戴帽
        if (choseHair && !choseHat) Put(worn.Items, "hat", null);
        if (civ == "hx" && !modern && !qing && (period <= 2 || period == 3 && sex == "m" && role is not ("minister" or "governor" or "heir")) &&
            wear.All(pair => pair.Key is "face" or "hair" or "dye" || pair.Key == "hat" && pair.Value == "none"))
        {
            worn.Items = new List<string> { "cel-han-" + sex };
            if (sex == "m" && !choseHair && !choseHat) worn.Items.Add("cel-han-hat");
        }
        foreach (string item in worn.Items.ToList())
            foreach (string pair in Pairs(item))
                if (!worn.Items.Contains(pair)) worn.Items.Add(pair);
        return worn;
    }

    private Look DressChild(string[] a, string sex, bool clothes, string id)
    {
        JToken row = _tables["childLooks"][sex];
        var worn = new Look { Child = sex, FaceIndex = FaceIndex(a, id), Hair = (string)row[clothes ? "hair" : "dailyHair"] };
        if (clothes) worn.Items.Add((string)row["robe"]);
        foreach (KeyValuePair<string, string> pair in Worn(a, true))
        {
            if (pair.Key == "face") continue;
            if (pair.Key == "hair")
            {
                worn.Hair = pair.Value;
                continue;
            }
            Put(worn.Items, pair.Key, pair.Value);
            if (pair.Key == "robe") clothes = true;
        }
        worn.Body = (string)row[clothes ? "body" : "neutralBody"];
        return worn;
    }

    private static readonly double[][] ToneRamp =
    {
        new double[] { 66, 42, 32 }, new double[] { 104, 68, 48 }, new double[] { 158, 112, 82 }, new double[] { 200, 158, 128 }, new double[] { 218, 183, 170 }
    };

    private static double Luminance(double[] c) => .3 * c[0] + .59 * c[1] + .11 * c[2];

    // 游戏表型的颜色落到自然肤色带，再掺入原有色相
    private static double[] Tone(string hex)
    {
        double[] game = Hex("#" + hex);
        if (game == null) return null;
        double f = Math.Max(0, Math.Min(1, (Luminance(game) - 45) / 200)) * 4;
        int i = Math.Min(3, (int)Math.Floor(f));
        double[] ramp = Enumerable.Range(0, 3).Select(c => ToneRamp[i][c] + (ToneRamp[i + 1][c] - ToneRamp[i][c]) * (f - i)).ToArray();
        double lit = Luminance(ramp), own = Luminance(game);
        if (own == 0) own = 1;
        return ramp.Select((value, c) => Math.Floor(value * .65 + game[c] * lit / own * .35 + .5)).ToArray();
    }

    private static double[] Hex(string text)
    {
        if (text == null || text.Length != 7 || text[0] != '#' ||
            !int.TryParse(text.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value)) return null;
        return new double[] { value >> 16, (value >> 8) & 255, value & 255 };
    }

    #endregion

    #region 拼图

    private Face DrawCostume(string costume, int index)
    {
        Layer head = Copy("@" + costume);
        // 换一副眉眼：盖在原来的脸上
        if (index > 0) Over(head.Pixels, head.W, head.H, Copy("@" + costume + "/" + index));
        return new Face { Side = head.W, Pixels = head.Pixels };
    }

    private Layer Copy(string key)
    {
        if (key == null || !_sprites.TryGetValue(key, out Block block)) return null;
        var layer = new Layer { X = block.AtX, Y = block.AtY, W = block.W, H = block.H, Pixels = new byte[block.W * block.H * 4] };
        for (int y = 0; y < block.H; y++)
            Buffer.BlockCopy(_atlas, ((block.Y + y) * _atlasWidth + block.X) * 4, layer.Pixels, y * block.W * 4, block.W * 4);
        return layer;
    }

    // 盖上一层(不透明度合成)，出了画布的不画
    private static void Over(byte[] canvas, int width, int height, Layer layer)
    {
        if (layer == null) return;
        for (int y = Math.Max(0, -layer.Y); y < layer.H && y + layer.Y < height; y++)
            for (int x = Math.Max(0, -layer.X); x < layer.W && x + layer.X < width; x++)
            {
                int from = (y * layer.W + x) * 4, to = ((y + layer.Y) * width + x + layer.X) * 4;
                int alpha = layer.Pixels[from + 3];
                if (alpha == 0) continue;
                if (alpha == 255 || canvas[to + 3] == 0)
                {
                    Buffer.BlockCopy(layer.Pixels, from, canvas, to, 4);
                    continue;
                }
                float top = alpha / 255f, under = canvas[to + 3] / 255f * (1f - top), sum = top + under;
                for (int c = 0; c < 3; c++) canvas[to + c] = (byte)((layer.Pixels[from + c] * top + canvas[to + c] * under) / sum + .5f);
                canvas[to + 3] = (byte)(sum * 255f + .5f);
            }
    }

    private static int Find(Layer layer, int x, int y)
    {
        x -= layer.X;
        y -= layer.Y;
        return x < 0 || y < 0 || x >= layer.W || y >= layer.H ? -1 : (y * layer.W + x) * 4;
    }

    private Face Compose(Look look)
    {
        if (look.Child != null) return ComposeChild(look);
        bool female = look.Body == "female", han = look.Items.Contains(female ? "cel-han-f" : "cel-han-m");
        List<string> keys = Fitted(look.Items);
        var covered = new HashSet<string>(keys.SelectMany(key => _parts[key].CoversAttached ?? Array.Empty<string>()));
        foreach (string key in keys.ToList())
            if (_parts[key].Attached != null && !covered.Contains(_parts[key].Attached)) keys.Add(_parts[key].Attached);
        if (look.Age != "adult") keys.Add("age-" + look.Body + "-" + look.Age);
        if (look.Beard != "none") keys.Add("beard-common-" + look.Beard);
        if (look.Mark != "none") keys.Add("mark-common-" + look.Mark);
        if (_styles.TryGetValue(look.Hair, out Style style) && style.Sprite != null)
        {
            keys.Add(style.Sprite);
            if (style.Back != null) keys.Add(style.Back);
        }
        else
        {
            keys.Add("hair-common-" + look.Hair);
            if (look.Hair == "long") keys.Add("back-common-long-hair");
        }
        keys.RemoveAll(key => !_parts.ContainsKey(key));
        keys.RemoveAll(key => _parts[key].RequiresHat != null && !keys.Contains(_parts[key].RequiresHat));
        string hat = keys.FirstOrDefault(key => _parts[key].Slot == "hat"), mode = hat == null ? null : _parts[hat].HairMode;
        // 冠下梳髻；全包的帽子只留短发，后披的收起来
        if (mode is "topknot" or "liangbatou")
        {
            keys.RemoveAll(key => _parts[key].Role == "hair");
            keys.Add(female ? "hair-court-updo" : "hair-scholar-warm-topknot");
        }
        else if (mode == "covered")
        {
            keys.RemoveAll(key => _parts[key].Slot == "back" && _parts[key].Role == "hair");
            for (int i = 0; i < keys.Count; i++)
                if (_parts[keys[i]].Slot == "hair") keys[i] = "hair-common-short";
        }

        // 底身：换上这张脸，再染肤色
        double s = 1.0 / _scale;
        var body = new byte[_width * _height * 4];
        Over(body, _width, _height, Copy(han ? "cel-han-" + (female ? "f" : "m") : (string)_tables["bodies"][look.Body]));
        if (han) keys.RemoveAll(key => key is "cel-han-m" or "cel-han-f");
        Array.Clear(body, 0, Math.Min(body.Length, (int)Math.Floor(252 * s + .5) * _width * 4));
        Over(body, _width, _height, Copy((string)_tables["celFaces"][look.Body][look.FaceIndex]));
        string robe = keys.FirstOrDefault(key => _parts[key].Slot == "robe");
        if (robe != null) Over(body, _width, _height, Copy(_parts[robe].Overlay));
        int[] arms = null;
        foreach (string key in keys)
            if (_parts[key].ArmsClip != null && (arms == null || _parts[key].ArmsClip[1] > arms[1])) arms = _parts[key].ArmsClip;
        if (arms != null)
        {
            Cut(body, 0, arms[0], arms[2], arms[1]);
            Cut(body, arms[3], arms[0], _width * _scale - 1, arms[1]);
        }
        if (look.Tone != null && !han) Skin(body, look.Tone);

        double shoes = _order.IndexOf("shoes") + .5, outer = _order.IndexOf("outer") - .5;
        var canvas = new byte[_width * _height * 4];
        foreach (string key in keys.Prepend(null).OrderBy(key => key == null ? _order.IndexOf("body")
                     : _parts[key].UnderOuter ? outer : _parts[key].OverShoes ? shoes : _order.IndexOf(_parts[key].Slot)))
        {
            Layer layer = key == null ? new Layer { W = _width, H = _height, Pixels = body } : Copy(key);
            if (layer == null) continue;
            if (key != null)
            {
                Part part = _parts[key];
                if (part.Role != null) Tint(layer, Ramp(look.HairColor), part.Cel ? "cel" : part.Role);
                if (part.Fabric != null && look.Fabric != "original") Dye(layer, Copy(part.Fabric), _tables["fabricPalettes"][look.Fabric]);
                if (part.Role == "hair" && mode is "covered" or "liangbatou") Trim(layer, mode, part.Cel, body);
            }
            Over(canvas, _width, _height, layer);
        }
        return Crop(canvas, _height, _crop, hat);
    }

    // 穿不到一块的去掉，缺的配套件补上(裙裤在画面外，不管)
    private List<string> Fitted(List<string> items)
    {
        string robe = items.FirstOrDefault(key => SlotOf(key) == "robe"), hat = items.FirstOrDefault(key => SlotOf(key) == "hat");
        string mode = hat == null ? null : _parts[hat].HairMode;
        var fitted = new List<string>();
        foreach (string key in items)
        {
            if (!_parts.TryGetValue(key, out Part part) || part.Slot == "legs") continue;
            if (part.FitsRobes != null && !part.FitsRobes.Contains(robe)) continue;
            if (part.HatIncompatible && mode != null && mode != "crown") continue;
            fitted.Add(key);
        }
        if (robe != null)
            foreach (string key in _parts[robe].Required ?? Array.Empty<string>())
                if (!fitted.Contains(key) && SlotOf(key) != "legs") fitted.Add(key);
        return fitted;
    }

    private Face ComposeChild(Look look)
    {
        JToken row = _tables["childLooks"][look.Child];
        var canvas = new byte[_width * _childHeight * 4];
        void Put(string key) => Over(canvas, _width, _childHeight, Copy(key));
        Put(_styles[look.Hair].Sprite);
        Put((string)_tables["bodies"][look.Body]);
        if (look.FaceIndex > 0) Put((string)row["facePatch"]);
        foreach (string key in look.Items.OrderBy(key => _order.IndexOf(SlotOf(key))))
            Put(key == (string)row["pin"] && look.Hair == (string)row["dailyHair"] ? (string)row["sidePin"] : key);
        return Crop(canvas, _childHeight, _childCrop, null);
    }

    private void Cut(byte[] canvas, int x0, int y0, int x1, int y1)
    {
        int left = x0 / _scale, top = y0 / _scale, right = Math.Min(_width, (x1 + _scale) / _scale), bottom = Math.Min(_height, (y1 + _scale) / _scale);
        for (int y = top; y < bottom; y++) Array.Clear(canvas, (y * _width + left) * 4, (right - left) * 4);
    }

    // 肤色：只动暖色的皮肤格子(贴身衣、头发不动)
    private void Skin(byte[] d, double[] tone)
    {
        double[] factor = tone.Select((value, c) => value / Math.Max(1, (int)_tables["skinRef"][c])).ToArray();
        for (int i = 0; i < d.Length; i += 4)
        {
            if (d[i + 3] == 0) continue;
            int r = d[i], g = d[i + 1], b = d[i + 2];
            if (r <= 70 || r - b <= 25 || r < g || g < b * .85) continue;
            for (int c = 0; c < 3; c++) d[i + c] = Clamp(d[i + c] * factor[c]);
        }
    }

    private static byte Clamp(double value) => value <= 0 ? (byte)0 : value >= 255 ? (byte)255 : (byte)Math.Round(value);

    // 发色的色阶：调色板里的，或手机上自选的颜色
    private double[][] Ramp(string color)
    {
        double[] own = Hex(color);
        if (own == null) return Names(_tables["hairPalettes"][color] ?? _tables["hairPalettes"]["ink"]).Select(Hex).ToArray();
        double[][] rows = { new[] { .18, 15, 12, 24 }, new[] { .42, 25, 23, 35 }, new[] { .7, 45, 42, 58 }, new[] { .55, 110, 105, 120 } };
        return rows.Select(row => own.Select((value, c) => Math.Min(255, value * row[0] + row[c + 1])).ToArray()).ToArray();
    }

    // 按明暗把发、须染成这个色阶
    private static void Tint(Layer layer, double[][] ramp, string role)
    {
        byte[] d = layer.Pixels;
        for (int i = 0; i < d.Length; i += 4)
        {
            if (d[i + 3] == 0) continue;
            int v = d[i];
            double t = role == "cel" ? (v * .25 + d[i + 1] * .6 + d[i + 2] * .15 - 15) / 89 : role == "brows" ? v / 255.0 * .55 : (v - 20) / 220.0;
            t = Math.Max(0, Math.Min(1, t)) * (ramp.Length - 1);
            int low = (int)Math.Floor(t), high = Math.Min(low + 1, ramp.Length - 1);
            for (int c = 0; c < 3; c++)
            {
                double value = ramp[low][c] * (1 - (t - low)) + ramp[high][c] * (t - low);
                if (role == "hair" && v < 34) value = ramp[0][c];
                else if (role == "hair" && v > 235) value = value * .65 + 84;
                d[i + c] = Clamp(value);
            }
        }
    }

    private static void Dye(Layer layer, Layer mask, JToken factor)
    {
        if (mask == null) return;
        byte[] d = layer.Pixels;
        for (int y = 0; y < layer.H; y++)
            for (int x = 0; x < layer.W; x++)
            {
                int i = (y * layer.W + x) * 4, m = Find(mask, x + layer.X, y + layer.Y);
                if (d[i + 3] == 0 || m < 0 || mask.Pixels[m + 3] == 0) continue;
                double v = Math.Floor(d[i] * .24 + d[i + 1] * .52 + d[i + 2] * .24 + .5);
                for (int c = 0; c < 3; c++) d[i + c] = Clamp(v * (double)factor[c]);
            }
    }

    // 全包的帽子：帽檐下贴着头的刘海与鬓角留着，别的收进帽里；两把头只去掉头顶
    private void Trim(Layer layer, string mode, bool cel, byte[] body)
    {
        double s = 1.0 / _scale;
        for (int y = 0; y < layer.H; y++)
            for (int x = 0; x < layer.W; x++)
            {
                int gx = x + layer.X, gy = y + layer.Y;
                bool hide = mode == "covered"
                    ? gy > _hairBottom * s || gx >= _width || gy >= _height || body[(gy * _width + gx) * 4 + 3] == 0
                    : gy < (cel ? 68 : _liangbatou) * s;
                if (hide) layer.Pixels[(y * layer.W + x) * 4 + 3] = 0;
            }
    }

    // 裁出头肩，补成正方：帽子宽过框的往两边放宽，头像贴着底边
    private Face Crop(byte[] canvas, int height, int[] crop, string hat)
    {
        int left = crop[0], right = crop[2];
        if (hat != null && _sprites.TryGetValue(hat, out Block wide) && (wide.AtX * _scale < left || (wide.AtX + wide.W) * _scale > right))
        {
            left = Math.Min(left, wide.AtX * _scale - 8);
            right = Math.Max(right, (wide.AtX + wide.W) * _scale + 8);
        }
        int x0 = left / _scale, y0 = crop[1] / _scale, w = (right + _scale - 1) / _scale - x0, h = (crop[3] + _scale - 1) / _scale - y0;
        int side = Math.Max(w, h), dx = (side - w) / 2, dy = side - h;
        var face = new Face { Side = side, Pixels = new byte[side * side * 4] };
        for (int y = 0; y < h && y + y0 < height; y++)
            Buffer.BlockCopy(canvas, ((y + y0) * _width + x0) * 4, face.Pixels, ((y + dy) * side + dx) * 4, Math.Min(w, _width - x0) * 4);
        return face;
    }

    #endregion
}
