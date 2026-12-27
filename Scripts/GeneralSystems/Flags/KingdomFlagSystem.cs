using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国旗(用户 2026-10-29："给我有写过的文明都弄一个符合现实世界的古典国旗，古典时代都用这个""现代就优先使用理念作为国旗"
// "酋长国或者原始国家就只用随机的原版图")：
//   · 原始政体(部落、酋长)照原版随机旗；
//   · 近代政体按政权信奉的理念挂理念旗(没有对应理念旗的照文明旗)；
//   · 其余各国挂本文明的古典旗；
//   · 穿越政权有自己的旗(见 TransmigrantSystem)，旗帜框里挂它的徽章。
// 旗是 3:2 正式国旗的像素图(Tools/IconForge/flag_formal.py，ui/flags/，最近邻显示保留像素感)，原版旗帜的底、纹两层都乘国家颜色，
// 这里换成整面旗、不再染色(见 KingdomFlagPatch)。
// 旗帜框里挂的是圆形徽章(用户 10-29 "这个国旗的大小太突兀了，建议都改成圆形徽章，图案不变""直接就切成圆形吗")：
// 不是把成品旗切圆，而是 Tools/IconForge/badge_forge.py 用同一面旗的画法重新排进圆里(旗面底色与纹样照旧，方边框换成联珠环)，
// 出图 ui/flags/badge_<旗名>；穿越政权的星拳旗(元老院旗)、启明星旗(国旗)也有徽章(badge_aosong_*)，按它旗帜框里挂的纹样取
// 11-29 起华夏、游牧(含满洲)、罗马、埃及、日本、西方(法兰克、日耳曼、维京、斯拉夫)、阿拉伯的国旗改为游戏里按国生成
// (用户："能帮我把这一套逻辑用在模组吗"，选"游戏里实时生成""按新旗重排一枚圆徽")：规则见 Scripts/GeneralSystems/Flags，
// 同文化各国各不相同；换王朝(古代整面重抽、华夏五德相生)、进入工业时代(华夏三辰旗、龙旗)、改近代政体、换执政理念，旗都跟着变。
// 别的文化照旧挂上面的静态旗。
public static partial class KingdomFlagSystem
{
    private const string Folder = "ui/flags/";
    private const string SenateIcon = "ui/banners/aosong_senate";
    private static readonly Dictionary<string, Sprite> Sprites = new();
    private static readonly Dictionary<string, Sprite> Generated = new();
    // 各国本王朝古代旗的签名(同文化错开用)：国编号 → (文明, 签名)
    private static readonly Dictionary<long, (string civ, string[] sig)> Signatures = new();

    public static Sprite FlagOf(Kingdom kingdom)
    {
        if (Flies(kingdom) && TransmigrantSystem.IsTransmigrant(kingdom))
            return LoadSprite(FliesSenateFlag(kingdom) ? "ui/banners/aosong_senate_flag" : "ui/banners/aosong_national_flag");
        if ((SpecOf(kingdom) ?? Fallen(kingdom)) is FlagSpec spec && Make(spec, false) is Sprite made) return made;
        return FlagName(kingdom) is string name ? Load(name) : null;
    }

    // 模组文化 → 国旗规则里的文明。除原始政体、部落外各国一律挂生成旗，不再落回原版随机旗(用户 2026-11-30
    // "原版的旗帜全部去除""除非是原始部落")：没有自己旗规则的文化借相近的一种，配置里新加的文化按制度线归，线也认不出的照西方纹章
    private static string CivOf(string culture) => culture switch
    {
        "Huaxia" or "China" or "Shanhai" or "Aosong" => "华夏",
        "Youmu" or "Manzhou" or "Xizang" => "游牧",
        "Roma" or "Emperor" or "Hellenic" => "罗马",
        "Egypt" => "埃及",
        "Japan" => "日本",
        "Western" or "Frankish" or "Germanic" or "Viking" or "Slavonic" or "Kosher" or "Corporate" or "ElfFancy" => "西方",
        "Arab" or "Persepolis" or "Swahili" => "伊斯兰",
        // 原生文明(Origins 线)：阿兹特克、印度、班图、祖鲁借埃及(日轮、鹰翼、红白黑金)，奥吉布瓦借游牧(天蓝、纹饰带)
        "Aztec" or "India" or "Bantu" or "Zulu" => "埃及",
        "Ojibwe" => "游牧",
        _ => LineCiv(culture),
    };

    private static string LineCiv(string culture) => InstitutionSystem.GetCultureLine(culture ?? "") switch
    {
        "Huaxia" or "Aosong" => "华夏",
        "Youmu" => "游牧",
        "Japan" => "日本",
        "Arabic" => "伊斯兰",
        "Origins" => "埃及",
        _ => "西方",
    };

    private static readonly Dictionary<PartyIdeology, string> IdeologyNames = new()
    {
        [PartyIdeology.Anarchism] = "自由意志", [PartyIdeology.SocialDemocracy] = "社会民主", [PartyIdeology.Libertarianism] = "自由意志",
        [PartyIdeology.SocialLiberalism] = "社会自由", [PartyIdeology.Capitalism] = "资本主义", [PartyIdeology.ConservativeLiberalism] = "保守自由",
        [PartyIdeology.Centrism] = "中间派", [PartyIdeology.Socialism] = "社会主义", [PartyIdeology.Communism] = "共产主义",
        [PartyIdeology.ReligiousDemocracy] = "宗教民主", [PartyIdeology.Authoritarianism] = "威权主义", [PartyIdeology.Conservatism] = "保守主义",
        [PartyIdeology.Fascism] = "军国主义",
    };

    // 挂谁的旗(用户 2026-12-01 选"有君主的挂自己的")：帝国里的郡县、行省、总督府这类朝廷派官的直辖行政区挂中央的；
    // 诸侯、封国、藩、附庸王国有自己的君主，挂自己的(以前帝国名下一律挂中央那一面，分封制下满图同一面旗)
    // 旗上写的国号：帝国取核心国号(GetEmpireName，不带东吴、后汉这类方位前缀和朝、国后缀)，王国取国名
    private static string GlyphName(Kingdom realm)
    {
        string name = realm.GetEmpire()?.GetEmpireName();
        if (string.IsNullOrWhiteSpace(name)) name = realm.GetKingdomName();
        return string.IsNullOrWhiteSpace(name) ? realm.data.name ?? "" : name;
    }

    private static Kingdom FlagRealm(Kingdom kingdom)
    {
        Kingdom core = kingdom?.GetEmpire()?.CoreKingdom;
        // 立了自己朝堂的国公照样挂所奉朝廷的旗(见 HegemonCourt.CourtOf)
        if (core == kingdom && HegemonCourt.ServedBy(kingdom) is Empire served) return served.CoreKingdom;
        if (core == null || core == kingdom) return kingdom;
        // 霸府时局里各镇名义上都奉天子(用户 2026-12-18 "名义上尊唐朝天子的话，铭牌上面依旧要挂唐的国旗")：封了王、改军为国的也挂朝廷的；
        // 等他脱离朝廷或自己称帝，才换自己的
        if (HegemonCourt.IsLord(kingdom)) return core;
        return kingdom.IsAdministrativeKingdomType() || kingdom.GetKingdomType() == KingdomType.Colonial_governorate ? core : kingdom;
    }

    // 这国的旗按哪一组参数生成；不生成(原始政体、部落、穿越政权、没有对应文明)的返回 null
    private static FlagSpec SpecOf(Kingdom kingdom, bool accession = false, SpecificClan previousHouse = null)
    {
        if (!Flies(kingdom) || TransmigrantSystem.IsTransmigrant(kingdom)) return null;
        Kingdom realm = FlagRealm(kingdom);
        if (realm?.data == null || TribalFissionService.IsTribal(kingdom) || RegimeManager.IsPrimitive(realm.GetRegime()?.type)) return null;
        string civ = CivOf(CultureService.GetRealmCulture(realm));
        // 游牧入主后朝廷用了汉制(兼用、从俗两条路线)：照华夏挂汉字旗；分治的照本族旧制，旗也照旧
        if (civ == "游牧" && Sinicized(realm)) civ = "华夏";
        if (civ == null || !EnsureKit()) return null;
        Data.FlagState state = realm.GetOrCreate().flag_state ??= new Data.FlagState();
        long realmSeed = realm.data.id;
        if (state.virtue < 0) state.virtue = (int)(realmSeed % 5);
        bool newDynasty = UpdateDynasty(realm, state, accession && realm == kingdom, previousHouse);
        FlagSpec spec = new()
        {
            Civ = civ, Realm = realmSeed, Dynasty = state.dynasty, Name = GlyphName(realm), Virtue = state.virtue, Shift = state.shift,
            Charge = state.charge, A = state.colorA, B = state.colorB, C = state.colorC, D = state.colorD,
        };
        // 自制的旗：亲手给这一国做的，或旗库里按文化、执政理念挂出来的(见 KingdomFlagShelf)；字跟着国号走的，国号换了补取字形
        Issue(realm, state, newDynasty);
        if (state.custom != null) spec.Custom = state.custom = FlagGlyphs.Fill(state.custom, spec.Name);
        else if (state.Own != null) spec.Custom = state.issued = FlagGlyphs.Fill(state.issued, spec.Name);
        if (ModernStability.IsModern(kingdom))
        {
            spec.Stage = FlagStage.Modern;
            spec.Ideology = IdeologyNames.TryGetValue(IdeologyFamilies.StateIdeology(realm), out string name) ? name : "中间派";
        }
        // 华夏立宪以后(有了宪法)改挂图案旗(三辰旗、龙旗)，之前一律汉字旗(用户 2026-12-08；以前工业时代起就换)
        else if (civ == "华夏" && ConstitutionSystem.HasConstitution(realm.GetEmpire())) spec.Stage = FlagStage.Transition;
        else spec.Stage = FlagStage.Ancient;
        if (spec.Stage == FlagStage.Ancient && (newDynasty || !Signatures.ContainsKey(realmSeed))) Separate(spec, state, newDynasty);
        spec.Canton = CantonOf(realm);
        Note(state, spec);
        if (LastSpecs.Count > 4000) LastSpecs.Clear();
        LastSpecs[kingdom.data.id] = spec;
        return spec;
    }

    // 傀儡国、属地(保护国、自治领、托管地、租借地、总督府)左上角挂宗主国的旗；宗主自己也是傀儡、属地的，只挂宗主本身那面
    [global::System.ThreadStatic] private static int cantonDepth;

    private static FlagSpec CantonOf(Kingdom realm)
    {
        Kingdom lord = PuppetStateSystem.Master(realm) ?? ColonySystem.MetropoleOf(realm);
        if (lord?.data == null || lord == realm || lord.isRekt() || cantonDepth > 0) return null;
        cantonDepth++;
        try
        {
            FlagSpec spec = SpecOf(lord);
            if (spec == null) return null;
            spec = spec.Copy();
            spec.Canton = null;
            return spec;
        }
        finally
        {
            cantonDepth--;
        }
    }

    // 游牧入主的复合帝国，朝廷走兼用或从俗、照华夏一系的制度
    private static bool Sinicized(Kingdom realm)
    {
        Empire empire = realm.GetEmpire();
        if (empire?.CoreKingdom != realm || !CompositeEmpireService.IsComposite(empire)) return false;
        if (CompositeEmpireService.GetRoute(empire) == CompositeEmpireService.RouteDual) return false;
        return InstitutionSystem.GetCultureLine(CompositeEmpireService.GetCourtCulture(empire) ?? "") is "Huaxia" or "Aosong";
    }

    private static bool UpdateDynasty(Kingdom realm, Data.FlagState state, bool accession, SpecificClan previousHouse)
    {
        // 挂旗时只补缺失的世系。空位、原版氏族回收或同宗分家都不应重抽国旗。
        if (!accession && state.house > 0) return false;
        SpecificClan house = realm.GetSpecificClan();
        if (house == null) return false;
        long lineage = LineageId(house);

        long previousLineage = -1L;
        if (accession)
        {
            SpecificClan prior = previousHouse ?? (state.house > 0 ? SpecificClanManager.Get(state.house) : null);
            previousLineage = prior == null ? state.house : LineageId(prior);
        }
        bool alreadyRecorded = state.house == lineage && state.dynasty == lineage;
        state.house = lineage;

        bool changed = !alreadyRecorded && previousLineage > 0 && previousLineage != lineage;
        bool hasFlag = state.dynasty > 0 || state.history is { Count: > 0 };
        if (hasFlag && !changed) return false;
        if (hasFlag) state.virtue = (state.virtue + 1) % 5;
        state.dynasty = lineage;
        return true;
    }

    public static long LineageId(SpecificClan house) => house.parent_clan_id < 0 ? house.id : house.GetRootClan().id;

    // ───────── 常走的路：铭牌、城旗军旗、列表小图标、法理铭牌 ─────────
    // 亡了的国照亡前最后一面旗(本局见过的)：国的存档数据随亡国清掉，读档以后就只能照原版
    private static readonly Dictionary<long, FlagSpec> LastSpecs = new();
    // 铭牌、城旗军旗时时重设：一国一秒内只算一回
    private static readonly Dictionary<long, (Sprite sprite, float at)> Recent = new();

    private static FlagSpec Fallen(Kingdom kingdom) =>
        kingdom?.data != null && kingdom.isRekt() && LastSpecs.TryGetValue(kingdom.data.id, out FlagSpec spec) ? spec : null;

    public static Sprite RecentBadge(Kingdom kingdom)
    {
        long id = kingdom?.data?.id ?? -1L;
        if (id < 0) return null;
        float now = Time.unscaledTime;
        if (Recent.TryGetValue(id, out (Sprite sprite, float at) hit) && now - hit.at < 1f && (hit.sprite == null || hit.sprite.texture != null))
            return hit.sprite;
        if (Recent.Count > 4000) Recent.Clear();
        Sprite badge = BadgeOf(kingdom);
        Recent[id] = (badge, now);
        return badge;
    }

    // 旗帜框(KingdomBanner、城旗、军旗、法理铭牌的底纹两层)改挂圆徽：底层换圆徽、不再乘国家颜色，纹样层隐去
    public static bool Dress(UnityEngine.UI.Image background, UnityEngine.UI.Image icon, Sprite badge, float alpha = 1f)
    {
        if (badge == null || background == null) return false;
        background.sprite = badge;
        background.color = new Color(1f, 1f, 1f, alpha);
        if (icon != null) icon.color = Color.clear;
        return true;
    }

    // 法理图层铭牌：挂持有这个法理之国的圆徽，没人持有挂占着首府的国；原始部落、无主之地照原版
    public static Sprite TitleBadge(KingdomTitle title) => TitleHolder(title) is Kingdom holder ? RecentBadge(holder) : null;

    // 法理挂谁的旗：持有这个法理之国，没人持有是占着首府的国
    public static Kingdom TitleHolder(KingdomTitle title)
    {
        Kingdom holder = title?.main_kingdom;
        if (holder?.data == null || holder.isRekt()) holder = TitleHolders.OwnerRealm(title);
        if (holder?.data == null || holder.isRekt()) holder = title?.title_capital?.kingdom;
        return holder?.data == null || holder.isRekt() ? null : holder;
    }

    // 列表行里的小圆徽(十来格高)：92 格的圆徽直接缩这么小，最近邻会掉格成锯齿，生成时另合一张一半大的(2×2 并一格)平滑显示
    public static Sprite BadgeIcon(Kingdom kingdom)
    {
        FlagSpec spec = SpecOf(kingdom) ?? Fallen(kingdom);
        if (spec != null && Make(spec, true) != null && Generated.TryGetValue("i|" + spec.Key, out Sprite icon) && icon != null)
            return icon;
        return BadgePicture(kingdom);
    }

    // 一家的家徽(带旗号出征的伯爵军用，见 CorpsIdentity.Crest.House)：按家族编号抽一枚西方纹章，同一家到哪国都是这一枚
    public static Sprite HouseIcon(long house)
    {
        if (house < 0L || !EnsureKit()) return null;
        FlagSpec spec = new() { Civ = "西方", Stage = FlagStage.Ancient, Realm = house, Dynasty = house, Charge = FlagAncient.HouseCharge(house) };
        return Make(spec, true) != null && Generated.TryGetValue("i|" + spec.Key, out Sprite icon) ? icon : null;
    }

    // 沿革里一面旗的小圆徽(亡国名录的列表行用)
    public static Sprite EntryIcon(Data.FlagEntry entry)
    {
        if (entry == null || !EnsureKit()) return null;
        FlagSpec spec = SpecFrom(entry);
        return Make(spec, true) != null && Generated.TryGetValue("i|" + spec.Key, out Sprite icon) && icon != null ? icon : null;
    }

    // 一半大的圆徽(见 FlagIcon.HalfBadge)，平滑显示
    private static Sprite HalfBadge(FlagImage img)
    {
        byte[] rgba = FlagIcon.HalfBadge(img.Rgba, img.Width, img.Height, out int size);
        if (rgba == null) return null;
        Texture2D tex = new(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        Color32[] px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int o = (y * size + x) * 4;   // 贴图自下而上
                px[(size - 1 - y) * size + x] = new Color32(rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]);
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    // ───────── 旗帜沿革 ─────────
    private const int FlagHistoryCap = 24;

    // 挂的旗变了(换王朝、进入过渡期或近代、换执政理念、改国号)就记一条；王朝换了但旗没变(近代)不记
    private static void Note(Data.FlagState state, FlagSpec spec)
    {
        state.history ??= new List<Data.FlagEntry>();
        Data.FlagEntry last = state.history.Count > 0 ? state.history[state.history.Count - 1] : null;
        if (last != null && Same(last, spec)) return;
        string reason = last == null ? "founded"
            : spec.Custom != null ? last.name != spec.Name && spec.Custom.Live() ? "rename" : state.custom == null && state.issued_ideology.Length > 0 ? "ideology" : "changed"
            : last.custom != null ? "restored"
            : last.stage != (int)spec.Stage ? (spec.Stage == FlagStage.Modern ? "modern" : spec.Stage == FlagStage.Transition ? "transition" : "restored")
            : spec.Stage == FlagStage.Modern && last.ideology != spec.Ideology ? "ideology"
            : last.dynasty != spec.Dynasty ? "dynasty"
            : last.name != spec.Name ? "rename" : "changed";
        double now = World.world?.getCurWorldTime() ?? 0d;
        // 立国时刻：开局就有的国记在立国那年
        if (last == null && state.history.Count == 0) now = Kingdoms(spec.Realm)?.data?.created_time ?? now;
        state.history.Add(new Data.FlagEntry
        {
            at = now, reason = reason, civ = spec.Civ, stage = (int)spec.Stage, realm = spec.Realm, dynasty = spec.Dynasty, name = spec.Name,
            ideology = spec.Ideology, virtue = spec.Virtue, shift = spec.Shift,
            charge = spec.Charge, colorA = spec.A, colorB = spec.B, colorC = spec.C, colorD = spec.D, custom = spec.Custom,
        });
        if (state.history.Count > FlagHistoryCap) state.history.RemoveAt(1);   // 头一面(立国)留着
    }

    // 同一面旗：近代看理念不看王朝，古代、过渡看王朝与五德
    private static bool Same(Data.FlagEntry e, FlagSpec s)
    {
        if (e.custom != null || s.Custom != null)
            return e.custom != null && s.Custom != null && (e.custom == s.Custom || e.custom.Signature() == s.Custom.Signature()) &&
                   (!s.Custom.Live() || e.name == s.Name);
        if (e.civ != s.Civ || e.stage != (int)s.Stage || e.shift != s.Shift) return false;
        if (e.charge != s.Charge || e.colorA != s.A || e.colorB != s.B || e.colorC != s.C || e.colorD != s.D) return false;
        if (s.Stage == FlagStage.Modern) return e.ideology == s.Ideology;
        return e.dynasty == s.Dynasty && e.virtue == s.Virtue && (s.Civ != "华夏" || e.name == s.Name);
    }

    private static Kingdom Kingdoms(long id) => World.world?.kingdoms?.get(id);

    private static FlagSpec SpecFrom(Data.FlagEntry e) => new()
    {
        Civ = e.civ, Stage = (FlagStage)e.stage, Realm = e.realm, Dynasty = e.dynasty, Name = e.name ?? "", Ideology = e.ideology ?? "中间派",
        Virtue = e.virtue, Shift = e.shift, Charge = e.charge, A = e.colorA, B = e.colorB, C = e.colorC, D = e.colorD, Custom = e.custom,
    };

    // 共用的即位入口在宗族更新后调用，沿革按实际改朝年份记。
    public static void ObserveAccession(Kingdom kingdom, SpecificClan previousHouse) => SpecOf(kingdom, true, previousHouse);

    // 这国(帝国按中央国)挂过的旗，早的在前
    public static List<Data.FlagEntry> History(Kingdom kingdom)
    {
        SpecOf(kingdom);
        Kingdom realm = FlagRealm(kingdom);
        return realm?.data == null ? new List<Data.FlagEntry>() : realm.GetOrCreate().flag_state?.history ?? new List<Data.FlagEntry>();
    }

    // 帝国灭亡记进名录时抄一份(见 FallenEmpireRecords)
    public static List<Data.FlagEntry> HistoryCopy(Kingdom core)
    {
        if (core?.data == null || core.isRekt()) return null;
        List<Data.FlagEntry> list = History(core);
        return list.Count == 0 ? null : new List<Data.FlagEntry>(list);
    }

    // 沿革里一面旗的整旗/圆徽图(界面用，已裁掉透明边)
    public static Sprite PictureOf(Data.FlagEntry entry, bool badge) =>
        entry == null || !EnsureKit() ? null : Cropped(Make(SpecFrom(entry), badge), badge);

    // 手机终端取旗(见 TerminalHost.Flags)：这国眼下那面生成旗的参数键，换旗就变；不生成的(原始政体、部落、穿越政权)给 null
    public static string FlagKey(Kingdom kingdom) => (SpecOf(kingdom) ?? Fallen(kingdom))?.Key;

    // 同一面旗的成品像素(120×120 画布，旗面两倍放大居中)；不生成的给 null
    public static FlagImage FlagImageOf(Kingdom kingdom) =>
        (SpecOf(kingdom) ?? Fallen(kingdom)) is FlagSpec spec ? FlagForge.Flag(spec) : null;

    // 沿革里一面旗的成品像素(手机终端世系格挂旗，见 TerminalHost.LineageFlags)
    public static FlagImage FlagImageOf(Data.FlagEntry entry) => entry == null || !EnsureKit() ? null : FlagForge.Flag(SpecFrom(entry));

    // 圆徽的成品像素(书册封面、天下图，见 BookPlateSource)；不生成旗的给 null
    public static FlagImage BadgeImageOf(Kingdom kingdom) =>
        (SpecOf(kingdom) ?? Fallen(kingdom)) is FlagSpec spec ? FlagForge.Badge(spec) : null;

    public static FlagImage BadgeImageOf(Data.FlagEntry entry) => entry == null || !EnsureKit() ? null : FlagForge.Badge(SpecFrom(entry));

    // 本国五德(0 木 1 火 2 土 3 金 4 水)：手机界面主色照这个走。郡县行省照中央
    public static int VirtueOf(Kingdom kingdom)
    {
        Kingdom realm = FlagRealm(kingdom);
        if (realm?.data == null) return 1;
        int virtue = realm.GetOrCreate().flag_state?.virtue ?? -1;
        return virtue >= 0 ? virtue : (int)(realm.data.id % 5);
    }

    // 一国当前的整旗/圆徽图(界面用，已裁掉透明边；生成旗与静态旗都行)
    public static Sprite FlagPicture(Kingdom kingdom)
    {
        Sprite flag = FlagOf(kingdom);
        // 穿越政权本来就是 3:2 的整面旗，没有正方形画布的留白。
        return TransmigrantSystem.IsTransmigrant(kingdom) ? flag : Cropped(flag, false);
    }
    // 没有生成旗的(原始政体、部落照原版随机旗)：界面上挂原版那面旗(见 VanillaBanner)，不空着
    public static Sprite BadgePicture(Kingdom kingdom) => Cropped(BadgeOf(kingdom), true) ?? VanillaBanner(kingdom);

    // ───────── 原版的旗(原始政体、部落) ─────────
    // 原版旗是底、纹两层各乘国家颜色(KingdomBanner.setupBanner)。模组的窗口只挂一张图，这里把两层按原版的颜色叠成一张(用户 2026-12-01
    // 截图帝国列表里两个部落联盟"没有出现任何国旗元素"：部落没有生成旗，小圆徽取不到就什么都没挂)
    private static readonly Dictionary<string, Sprite> VanillaBanners = new();

    public static Sprite VanillaBanner(Kingdom kingdom)
    {
#if EC_SERVER
        return null;
#else
        if (!Flies(kingdom)) return null;
        try
        {
            Sprite ground = kingdom.getElementBackground(), mark = kingdom.getElementIcon();
            ColorAsset colors = kingdom.getColor();
            if (ground?.texture == null || colors == null) return null;
            Color32 groundTint = colors.getColorMainSecond(), markTint = colors.getColorBanner();
            string key = ground.GetInstanceID() + "|" + (mark != null ? mark.GetInstanceID() : 0) + "|" +
                         groundTint.r + "," + groundTint.g + "," + groundTint.b + "|" + markTint.r + "," + markTint.g + "," + markTint.b;
            if (VanillaBanners.TryGetValue(key, out Sprite cached) && (cached == null || cached.texture != null)) return cached;
            if (VanillaBanners.Count > 400)
            {
                foreach (Sprite old in VanillaBanners.Values)
                    if (old != null) Object.Destroy(old.texture);
                VanillaBanners.Clear();
            }
            Sprite made = ComposeBanner(ground, groundTint, mark, markTint);
            VanillaBanners[key] = made;
            return made;
        }
        catch (global::System.Exception e)
        {
            Debug.LogWarning("[EmpireCraft] vanilla banner: " + e.Message);
            return null;
        }
#endif
    }

#if !EC_SERVER
    private static Sprite ComposeBanner(Sprite ground, Color32 groundTint, Sprite mark, Color32 markTint)
    {
        Color32[] bottom = ReadSprite(ground, out int w, out int h);
        if (bottom == null) return null;
        Color32[] result = new Color32[w * h];
        for (int i = 0; i < result.Length; i++) result[i] = Tinted(bottom[i], groundTint);
        int mw = 0, mh = 0;
        Color32[] top = mark != null ? ReadSprite(mark, out mw, out mh) : null;
        if (top != null)
        {
            // 纹样居中叠在底上
            int ox = (w - mw) / 2, oy = (h - mh) / 2;
            for (int y = 0; y < mh; y++)
            {
                int ty = y + oy;
                if (ty < 0 || ty >= h) continue;
                for (int x = 0; x < mw; x++)
                {
                    int tx = x + ox;
                    if (tx < 0 || tx >= w) continue;
                    Color32 over = Tinted(top[y * mw + x], markTint);
                    if (over.a == 0) continue;
                    Color32 under = result[ty * w + tx];
                    int a = over.a, na = 255 - a;
                    result[ty * w + tx] = new Color32((byte)((over.r * a + under.r * na) / 255), (byte)((over.g * a + under.g * na) / 255),
                        (byte)((over.b * a + under.b * na) / 255), (byte)Mathf.Max(under.a, a));
                }
            }
        }
        Texture2D tex = new(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels32(result);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
    }

    private static Color32 Tinted(Color32 c, Color32 tint) =>
        new((byte)(c.r * tint.r / 255), (byte)(c.g * tint.g / 255), (byte)(c.b * tint.b / 255), c.a);

    // 一张图在贴图里的那一块像素(原版的贴图多半不可读：先拷到渲染贴图上再读回)
    private static Color32[] ReadSprite(Sprite sprite, out int width, out int height)
    {
        Rect rect = sprite.textureRect;
        width = Mathf.RoundToInt(rect.width);
        height = Mathf.RoundToInt(rect.height);
        Texture2D source = sprite.texture;
        if (source == null || width <= 0 || height <= 0) return null;
        RenderTexture target = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture before = RenderTexture.active;
        Texture2D copy = null;
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(Mathf.RoundToInt(rect.x), Mathf.RoundToInt(rect.y), width, height), 0, 0);
            copy.Apply(false);
            return copy.GetPixels32();
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            if (copy != null) Object.Destroy(copy);
        }
    }
#endif

    // 一条沿革的说明：某年 · 因何 · 哪种旗
    public static string Describe(Data.FlagEntry e)
    {
        if (e.custom != null) return NeoModLoader.General.LM.Get("flag_reason_" + e.reason) + " · " + NeoModLoader.General.LM.Get("flag_kind_custom");
        string kind = (FlagStage)e.stage switch
        {
            FlagStage.Modern => NeoModLoader.General.LM.Get("flag_kind_modern") + " · " + IdeologyLabel(e.ideology),
            FlagStage.Transition => NeoModLoader.General.LM.Get("flag_kind_transition"),
            _ => NeoModLoader.General.LM.Get("flag_kind_ancient"),
        };
        if (e.civ == "华夏" && (FlagStage)e.stage != FlagStage.Modern && e.virtue >= 0 && e.virtue < 5)
            kind += " · " + NeoModLoader.General.LM.Get("flag_virtue_" + e.virtue);
        return NeoModLoader.General.LM.Get("flag_reason_" + e.reason) + " · " + kind;
    }

    // 旗规则里的理念名 → 界面上的理念名
    private static string IdeologyLabel(string name)
    {
        foreach (KeyValuePair<PartyIdeology, string> pair in IdeologyNames)
            if (pair.Value == name) return NeoModLoader.General.LM.Get("party_ideology_" + pair.Key);
        return name ?? "";
    }

    // ───────── 地图铺旗(国旗图层，见 SmoothBorders.Flags) ─────────
    // 一面旗铺到地图上用的：底色(领土整片涂它)与主纹(缩小摆在领土中间)，取法见 Flags/FlagMapMark。
    // 主纹自下而上(同地图格的行序)，alpha 为 0 的格露出底色
    public sealed class FlagPixels
    {
        public string Key;
        public Color32 Ground;
        public int Size;
        public Color32[] Mark;
    }

    private static readonly Dictionary<string, FlagPixels> PixelCache = new();

    // 这国眼下挂的旗；没有生成旗的(原始政体、部落、穿越政权)返回 null。Key 变了就是换了旗
    public static FlagPixels PixelsOf(Kingdom kingdom)
    {
        return (SpecOf(kingdom) ?? Fallen(kingdom)) is FlagSpec spec ? PixelsOf(spec) : null;
    }

    // 沿革里一面旗的(国史页按那时的旗色给各朝铺底)
    public static FlagPixels PixelsOf(Data.FlagEntry entry) => entry == null || !EnsureKit() ? null : PixelsOf(SpecFrom(entry));

    private static FlagPixels PixelsOf(FlagSpec spec)
    {
        string key = spec.Key;
        if (PixelCache.TryGetValue(key, out FlagPixels hit)) return hit;
        if (PixelCache.Count > 600) PixelCache.Clear();
        FlagPixels made = null;
        try
        {
            FlagCanvas sheet = FlagForge.Sheet(spec);
            if (sheet != null) made = MarkPixels(FlagMapMark.Make(sheet), key);
        }
        catch (global::System.Exception e)
        {
            Debug.LogWarning("[EmpireCraft] flag pixels " + key + ": " + e.Message);
        }
        PixelCache[key] = made;
        return made;
    }

    // 国旗图层关了：铺旗用的像素不留着(一面一百来 KB)
    public static void ForgetPixels() => PixelCache.Clear();

    private static FlagPixels MarkPixels(FlagMapMark.Result mark, string key)
    {
        int size = mark.Size;
        Color32[] data = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int c = mark.Argb[y * size + x];
                // 底稿自上而下，这里翻成自下而上
                if (c != 0) data[(size - 1 - y) * size + x] = new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255);
            }
        return new FlagPixels
        {
            Key = key, Size = size, Mark = data,
            Ground = new Color32((byte)(mark.Ground >> 16), (byte)(mark.Ground >> 8), (byte)mark.Ground, 255),
        };
    }

    private static readonly Dictionary<Sprite, Sprite> Crops = new();

    // 旗图都是 120×120 的画布：整旗占中间 120×86，圆徽占中间 92×92
    private static Sprite Cropped(Sprite full, bool badge)
    {
        if (full?.texture == null) return null;
        if (Crops.TryGetValue(full, out Sprite cut) && cut != null) return cut;
        Rect r = full.rect;
        Rect box = badge ? new Rect(r.x + r.width * 14f / 120f, r.y + r.height * 14f / 120f, r.width * 92f / 120f, r.height * 92f / 120f)
                         : new Rect(r.x, r.y + r.height * 17f / 120f, r.width, r.height * 86f / 120f);
        cut = Sprite.Create(full.texture, box, new Vector2(0.5f, 0.5f), full.pixelsPerUnit);
        Crops[full] = cut;
        return cut;
    }

    // 同文化两国的古代旗至少两处不同：新王朝定号时往后错开，与别国撞了换下一个(至多试八个)
    private static void Separate(FlagSpec spec, Data.FlagState state, bool choose)
    {
        if (choose)
        {
            List<string[]> taken = new();
            foreach (KeyValuePair<long, (string civ, string[] sig)> other in Signatures)
                if (other.Key != spec.Realm && other.Value.civ == spec.Civ && other.Value.sig != null) taken.Add(other.Value.sig);
            for (int shift = 0; shift < 8; shift++)
            {
                spec.Shift = shift;
                if (FlagAncient.Distinct(FlagForge.Signature(spec) ?? new[] { "", "", "", "" }, taken)) break;
            }
            state.shift = spec.Shift;
        }
        Signatures[spec.Realm] = (spec.Civ, FlagForge.Signature(spec));
    }

    private static bool kitTried;

    private static bool EnsureKit()
    {
        if (!kitTried)
        {
            kitTried = true;
            FlagKit.FilePath = global::System.IO.Path.Combine(ModClass._declare.FolderPath, "GameResources", "flagkit", "FlagKit.bin");
        }
        return FlagKit.Ready;
    }

    // 生成的旗、徽转成贴图(最近邻显示)，同一组参数只画一次
    private static Sprite Make(FlagSpec spec, bool badge)
    {
        string key = (badge ? "b|" : "f|") + spec.Key;
        if (Generated.TryGetValue(key, out Sprite cached)) return cached;
        if (Generated.Count > 1200)
        {
            foreach (Sprite old in Generated.Values)
                if (old != null) Object.Destroy(old.texture);
            Generated.Clear();
            Crops.Clear();
            Recent.Clear();
        }
        Sprite sprite = null;
        try
        {
            FlagImage img = badge ? FlagForge.Badge(spec) : FlagForge.Flag(spec);
            if (img != null) sprite = ToSprite(img);
            if (badge && img != null) Generated["i|" + spec.Key] = HalfBadge(img);
        }
        catch (global::System.Exception e)
        {
            Debug.LogWarning("[EmpireCraft] flag " + spec.Key + ": " + e.Message);
        }
        Generated[key] = sprite;
        return sprite;
    }

    private static Sprite ToSprite(FlagImage img)
    {
        Texture2D tex = new(img.Width, img.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        Color32[] px = new Color32[img.Width * img.Height];
        for (int y = 0; y < img.Height; y++)
            for (int x = 0; x < img.Width; x++)
            {
                int o = ((img.Height - 1 - y) * img.Width + x) * 4;   // 贴图自下而上
                px[y * img.Width + x] = new Color32(img.Rgba[o], img.Rgba[o + 1], img.Rgba[o + 2], img.Rgba[o + 3]);
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        float ppu = Load("culture_Huaxia")?.pixelsPerUnit ?? 100f;
        return Sprite.Create(tex, new Rect(0, 0, img.Width, img.Height), new Vector2(0.5f, 0.5f), ppu);
    }

    // 静态文化旗或理念旗。穿越政权的专用整旗由 FlagOf 单独加载。
    private static string FlagName(Kingdom kingdom)
    {
        if (!Flies(kingdom) || TransmigrantSystem.IsTransmigrant(kingdom)) return null;
        Kingdom realm = FlagRealm(kingdom);
        if (TribalFissionService.IsTribal(kingdom) || RegimeManager.IsPrimitive(realm.GetRegime()?.type)) return null;
        if (ModernStability.IsModern(kingdom))
        {
            PartyIdeology ideology = IdeologyFamilies.StateIdeology(realm);
            if (ideology < PartyIdeology.Confucianism && Load("ideology_" + ideology) != null) return "ideology_" + ideology;
        }
        string culture = CultureService.GetRealmCulture(realm);
        return string.IsNullOrEmpty(culture) || Load("culture_" + culture) == null ? null : "culture_" + culture;
    }

    private static bool Flies(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && !kingdom.isNeutral() &&
        !Compatibility.AncientWarfareCompatibility.Owns(kingdom);

    // 旗帜框里挂的徽章；没有徽章图的照整面旗
    public static Sprite BadgeOf(Kingdom kingdom)
    {
        if (Flies(kingdom) && TransmigrantSystem.IsTransmigrant(kingdom))
            return Load(FliesSenateFlag(kingdom) ? "badge_aosong_senate" : "badge_aosong_national");
        if ((SpecOf(kingdom) ?? Fallen(kingdom)) is FlagSpec spec && Make(spec, true) is Sprite made) return made;
        string name = FlagName(kingdom);
        return name == null ? null : Load("badge_" + name) ?? Load(name);
    }

    // 穿越政权旗帜框里挂的是星拳纹(元老院旗)还是启明星纹(国旗，见 TransmigrantSystem.ApplyFlag)
    private static bool FliesSenateFlag(Kingdom kingdom)
    {
        BannerAsset banner = AssetManager.kingdom_banners_library.get(kingdom.getActorAsset()?.banner_id);
        int index = kingdom.data.banner_icon_id;
        return banner?.icons != null && index >= 0 && index < banner.icons.Count && banner.icons[index] == SenateIcon;
    }

    private static Sprite Load(string name) => LoadSprite(Folder + name);

    private static Sprite LoadSprite(string path)
    {
        if (Sprites.TryGetValue(path, out Sprite cached)) return cached;
        Sprite sprite = null;
        try
        {
            sprite = SpriteTextureLoader.getSprite(path);
        }
        catch
        {
            // 没有这面旗：照原版
        }
        if (sprite?.texture != null) sprite.texture.filterMode = FilterMode.Point;
        Sprites[path] = sprite;
        return sprite;
    }
}
