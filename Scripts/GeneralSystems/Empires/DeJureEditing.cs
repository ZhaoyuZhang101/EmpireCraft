using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 法理台划的是哪一层：城归王国法理、王国法理归帝国法理、帝国法理归天下
public enum DeJureLayer
{
    Title, Core, Tianxia
}

// 法理台(见 DeJureDeskScreen)的改动一侧：三层用同一套动作——并入、新建、移出、撤销整块、兼属、首府、改名、定色、亲疏。
// 下级叫"块"(城、王国法理、帝国法理)，上级叫"片"(王国法理、帝国法理、天下的主核心)。真正的改法都走各系统原有的入口。
// 每个动作记一步：动手前后各记一份归属，只留变了的，撤销、重做时把变了的那些改回去，这期间世界自己变的不碰
public static class DeJureEditing
{
    private const int MaxSteps = 50;

    private static readonly List<Step> Undone = new(), Done = new();

    public static bool CanUndo => Done.Count > 0;
    public static bool CanRedo => Undone.Count > 0;

    public static void ResetWorldState()
    {
        Done.Clear();
        Undone.Clear();
    }

    #region 谁归谁

    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static bool Alive(KingdomTitle title) => title?.data != null && !title.isRekt();

    // 一座城(没有城的地看无人区挂的王国法理)在这一层是哪一块
    public static object Unit(DeJureLayer layer, City city, KingdomTitle wild = null)
    {
        if (layer == DeJureLayer.Title) return Alive(city) ? city : null;
        KingdomTitle title = Alive(city) ? city.GetTitle() : wild;
        if (!Alive(title)) return null;
        return layer == DeJureLayer.Core ? title : EmpireCoreManager.LawfulCoreOf(title);
    }

    // 这一块归哪一片；没有归属为 null
    public static object Group(DeJureLayer layer, object unit) => layer switch
    {
        DeJureLayer.Title => unit is City city && city.GetTitle() is KingdomTitle title && Alive(title) ? title : null,
        DeJureLayer.Core => EmpireCoreManager.LawfulCoreOf(unit as KingdomTitle),
        _ => TianxiaSystem.Lead(unit as EmpireCore)
    };

    public static bool Exists(DeJureLayer layer, object group) => group switch
    {
        KingdomTitle title => layer == DeJureLayer.Title && Alive(title) && ModClass.KINGDOM_TITLE_MANAGER.get(title.id) == title,
        EmpireCore core => layer != DeJureLayer.Title && EmpireCoreManager.Get(core.id) == core &&
                           (layer == DeJureLayer.Core || TianxiaSystem.Lead(core) == core),
        _ => false
    };

    public static List<object> Groups(DeJureLayer layer) => layer switch
    {
        DeJureLayer.Title => ModClass.KINGDOM_TITLE_MANAGER.Where(Alive).Cast<object>().ToList(),
        DeJureLayer.Core => EmpireCoreManager.EmpireCores.Values
            .Where(core => core != null && core.warlord_parent_core_id < 0 && core.false_core_against_empire_id < 0).Cast<object>().ToList(),
        _ => TianxiaSystem.Leads().Cast<object>().ToList()
    };

    // 这一片本来的各块
    public static List<object> Units(DeJureLayer layer, object group) => layer switch
    {
        DeJureLayer.Title => (group as KingdomTitle)?.getCities().Where(Alive).Cast<object>().ToList(),
        DeJureLayer.Core => EmpireCoreManager.GetTitles(group as EmpireCore).Where(Alive).Cast<object>().ToList(),
        _ => TianxiaSystem.Members(group as EmpireCore).Cast<object>().ToList()
    } ?? new List<object>();

    // 兼属进来的各块
    public static List<object> Shared(DeJureLayer layer, object group) => layer switch
    {
        DeJureLayer.Title => DeJureShareSystem.SharedCities(group as KingdomTitle).Cast<object>().ToList(),
        DeJureLayer.Core => DeJureShareSystem.SharedTitles(group as EmpireCore).Cast<object>().ToList(),
        _ => DeJureShareSystem.SharedMembers(group as EmpireCore).Cast<object>().ToList()
    };

    public static string UnitName(object unit) => unit switch
    {
        City city => city.GetCityName(),
        KingdomTitle title => title.data?.name,
        EmpireCore core => EmpireCoreManager.GetDisplayName(core),
        _ => null
    } ?? "";

    public static string GroupName(DeJureLayer layer, object group) =>
        layer == DeJureLayer.Tianxia ? TianxiaSystem.Name(group as EmpireCore) : UnitName(group);

    public static City Seat(DeJureLayer layer, object group)
    {
        City seat = group switch
        {
            KingdomTitle title => title.title_capital,
            EmpireCore core => core.GetCoreCapital(),
            _ => null
        };
        return Alive(seat) ? seat : null;
    }

    #endregion

    #region 动作

    // 把这几块划给 group；返回划成了几块
    public static int Assign(DeJureLayer layer, object group, IEnumerable<object> units)
    {
        List<object> moving = units.Where(unit => unit != null && Group(layer, unit) != group).Distinct().ToList();
        if (!Exists(layer, group) || moving.Count == 0) return 0;
        int moved = 0;
        Record(() =>
        {
            foreach (object unit in moving)
                switch (layer)
                {
                    case DeJureLayer.Title when unit is City city && Alive(city) && !AncientWarfareCompatibility.OwnsObject(city):
                        KingdomTitle old = city.GetTitle();
                        ((KingdomTitle)group).addCity(city);
                        DropEmpty(old);
                        moved++;
                        break;
                    case DeJureLayer.Core when unit is KingdomTitle title && Alive(title):
                        if (EmpireCoreManager.AddTitleToCore((EmpireCore)group, title)) moved++;
                        break;
                    case DeJureLayer.Tianxia when unit is EmpireCore core:
                        // 只动这一个帝国法理：先退出它原来的天下，免得把整个天下一起并过来
                        TianxiaSystem.Leave(core);
                        if (TianxiaSystem.Join(core, (EmpireCore)group)) moved++;
                        break;
                }
        });
        return moved;
    }

    // 以这一块新立一片；返回立成的，没立成为 null
    public static object Create(DeJureLayer layer, object unit)
    {
        object made = null;
        Record(() =>
        {
            switch (layer)
            {
                case DeJureLayer.Title when unit is City city && Alive(city):
                    KingdomTitle old = city.GetTitle();
                    made = ModClass.KINGDOM_TITLE_MANAGER.newKingdomTitle(city);
                    if (made != null) DropEmpty(old);
                    break;
                case DeJureLayer.Core when unit is KingdomTitle title && Alive(title) && Alive(title.title_capital):
                    EmpireCore core = EmpireCoreManager.LawfulCoreOf(title);
                    // 它独自撑着一个帝国法理，再立还是它
                    if (core != null && EmpireCoreManager.GetTitles(core).Count <= 1) break;
                    if (core != null) EmpireCoreManager.RemoveTitleFromCore(core, title);
                    title.title_capital.SetEmpireCore(null);
                    EmpireCore created = EmpireCoreManager.CreateCoreFromTitle(title);
                    if (created != null && created.CoreCapital <= 0) created.SetCoreCapital(title.title_capital);
                    made = created;
                    break;
                case DeJureLayer.Tianxia when unit is EmpireCore member:
                    if (TianxiaSystem.Leave(member)) made = member;
                    break;
            }
        });
        return made;
    }

    // 把这一块从它那一片里移出来
    public static bool Remove(DeJureLayer layer, object unit)
    {
        object group = Group(layer, unit);
        if (group == null) return false;
        bool done = false;
        Record(() => done = layer switch
        {
            DeJureLayer.Title => TakeOut((KingdomTitle)group, (City)unit),
            DeJureLayer.Core => EmpireCoreManager.RemoveTitleFromCore((EmpireCore)group, (KingdomTitle)unit),
            _ => TianxiaSystem.Leave((EmpireCore)unit)
        });
        return done;
    }

    private static bool TakeOut(KingdomTitle title, City city)
    {
        title.removeCity(city, byPlayer: true);
        return true;
    }

    // 撤销整块王国法理、帝国法理(天下没有可撤的，各帝国法理退出就散了)
    public static bool Destroy(DeJureLayer layer, object group)
    {
        if (layer == DeJureLayer.Tianxia || !Exists(layer, group)) return false;
        bool done = false;
        Record(() =>
        {
            if (group is EmpireCore core)
            {
                done = EmpireCoreManager.DestroyEmpireCore(core, force: true);
                return;
            }
            var title = (KingdomTitle)group;
            foreach (City city in title.getCities().ToList()) title.removeCity(city, byPlayer: true);
            DropEmpty(title);
            done = true;
        });
        return done;
    }

    // 兼属：没挂就挂上，挂着就撤；本来就归它的不算。返回 null 为没办成，真为挂上、假为撤下
    public static bool? ToggleShare(DeJureLayer layer, object group, object unit)
    {
        if (!Exists(layer, group) || unit == null || Group(layer, unit) == group) return null;
        bool had = Shared(layer, group).Contains(unit), done = false;
        Record(() => done = layer switch
        {
            DeJureLayer.Title => had ? DeJureShareSystem.UnshareTitle((City)unit, (KingdomTitle)group)
                : DeJureShareSystem.ShareTitle((City)unit, (KingdomTitle)group, manual: true),
            DeJureLayer.Core => had ? DeJureShareSystem.UnshareCore((KingdomTitle)unit, (EmpireCore)group)
                : DeJureShareSystem.ShareCore((KingdomTitle)unit, (EmpireCore)group, manual: true),
            _ => had ? DeJureShareSystem.UnshareTianxia((EmpireCore)unit, (EmpireCore)group)
                : DeJureShareSystem.ShareTianxia((EmpireCore)unit, (EmpireCore)group, manual: true)
        });
        return done ? !had : null;
    }

    // 这座城改作它所在那片的首府；落在选中的帝国法理兼收的地区里，改作选中的那个的(几家可以共一座)。返回定了首府的那一片，没办成为 null
    public static object SetSeat(DeJureLayer layer, City city, object selected = null)
    {
        object unit = Unit(layer, city), group = layer == DeJureLayer.Tianxia ? null : Group(layer, unit);
        if (layer == DeJureLayer.Core && unit != null && Exists(layer, selected) && Shared(layer, selected).Contains(unit)) group = selected;
        if (group == null || Seat(layer, group) == city) return null;
        Record(() =>
        {
            if (group is KingdomTitle title) title.title_capital = city;
            else ((EmpireCore)group).SetCoreCapital(city);
        });
        return group;
    }

    public static void Rename(DeJureLayer layer, object group, string name)
    {
        name = name?.Trim();
        if (!Exists(layer, group) || string.IsNullOrEmpty(name) && layer != DeJureLayer.Tianxia || name == GroupName(layer, group)) return;
        Record(() =>
        {
            if (group is KingdomTitle title) SetName(title, name);
            else if (layer == DeJureLayer.Core)
            {
                var core = (EmpireCore)group;
                core.name = name;
                CultureNames.Set(core, core.default_culture, name);
            }
            else TianxiaSystem.Rename((EmpireCore)group, name);
        });
    }

    // 给一种文化配法理名(见 CultureNames)；空着就是不配，配的是眼下这种文化就等于改名
    public static bool SetCultureName(DeJureLayer layer, object group, string culture, string name)
    {
        if (layer == DeJureLayer.Tianxia || !Exists(layer, group)) return false;
        bool done = false;
        Record(() => done = CultureNames.Set(group, culture, name));
        return done;
    }

    public static void RenameProvince(KingdomTitle title, string name)
    {
        name = name?.Trim();
        if (!Alive(title) || string.IsNullOrEmpty(name) || name == title.data.province_name) return;
        Record(() => SetProvince(title, name));
    }

    // 州名：空着交还自动
    public static void RenamePrefecture(KingdomTitle title, string name)
    {
        if (!Alive(title) || (name?.Trim() ?? "") == title.data.prefecture_name) return;
        Record(() => PrefectureNaming.Set(title, name));
    }

    // 名字同时记进法理文化的历代地名，以后文化换走又换回来还叫它
    private static void SetName(KingdomTitle title, string name)
    {
        title.data.name = name;
        title.data.place_name = false;
        CultureService.RecordTitleCulturalName(title, CultureService.GetEffectiveTitleCulture(title), name);
    }

    private static void SetProvince(KingdomTitle title, string name)
    {
        title.data.province_name = name;
        CultureService.RecordProvinceCulturalName(title, CultureService.GetEffectiveTitleCulture(title), name);
        title.RefreshAdministrativeDivisionNames();
    }

    // 定色：index 是调色板里第几色，负数交还自动着色
    public static void SetColor(object group, int index) => Record(() =>
    {
        if (group is KingdomTitle title) title.data.map_color = index;
        else if (group is EmpireCore core) core.map_color = index;
    });

    public static void PinAffinity(KingdomTitle a, KingdomTitle b, float? value) => Record(() => TitleAffinitySystem.Pin(a, b, value));

    public static void SetCentre(KingdomTitle title, bool on) => Record(() => TitleImportanceSystem.SetCentre(title, on));

    // 亲疏：内藩、外藩、远藩(见 SubTianxia.Standing)；同名的几片一起改
    public static bool SetSubTier(EmpireCore core, int tier)
    {
        if (string.IsNullOrEmpty(core?.sub_tianxia_name) || core.sub_tianxia_tier == tier) return false;
        Record(() =>
        {
            foreach (EmpireCore member in SubTianxia.Fellows(core).Append(core)) member.sub_tianxia_tier = tier;
        });
        return true;
    }

    // 子天下(见 SubTianxia)：给这片帝国法理定子天下名，空就是取消；天下之首不能设
    public static bool SetSubTianxia(EmpireCore core, string name)
    {
        name = (name ?? "").Trim();
        if (core == null || name == (core.sub_tianxia_name ?? "") || name.Length > 0 && TianxiaSystem.Lead(core) == core) return false;
        Record(() =>
        {
            // 并进已有的子天下：亲疏跟它一样
            if (name.Length > 0 && TianxiaSystem.Members(TianxiaSystem.Lead(core)).FirstOrDefault(member => member != core && member.sub_tianxia_name == name) is EmpireCore kin)
                core.sub_tianxia_tier = kin.sub_tianxia_tier;
            core.sub_tianxia_name = name;
            SubTianxia.Restyle(core);
        });
        return true;
    }

    // 亲手划走了最后一座城的法理当场撤销(冻结法理时也是)，不留没有城的空法理
    private static void DropEmpty(KingdomTitle title)
    {
        if (Alive(title) && title.city_list_hash.Count == 0 && ModClass.KINGDOM_TITLE_MANAGER.get(title.id) == title)
            ModClass.KINGDOM_TITLE_MANAGER.dissolveTitle(title);
    }

    #endregion

    #region 撤销与重做

    private sealed class TitleState
    {
        // 动手前那份数据的浅拷贝：法理被撤销后照它复原
        public KingdomTitleData Data;
        public string Name, Province, Prefecture;
        public long Seat;
        public int Color;
        public float? Importance;
        public Dictionary<long, float> Pins;
        public Dictionary<string, string> Names;
        public List<long> Realms = new();

        public string Key => $"{Name}|{Province}|{Prefecture}|{Seat}|{Color}|{Importance}|{(Pins == null ? "" : string.Join(",", Pins.OrderBy(pair => pair.Key)))}|{KeyOf(Names)}";
    }

    private sealed class CityState
    {
        public long Title, Core;
        public List<DeJureShare> Shares;

        public string Key => $"{Title}|{Core}|{KeyOf(Shares)}";
    }

    private sealed class CoreState
    {
        public EmpireCore Core;
        public string Name, TianxiaName, MandateName, SubName;
        public int SubTier;
        public long Seat, Empire, Lead, Mandate, Former;
        public int Color, Phase;
        public Dictionary<string, string> Names;
        public bool Locked, Unseated;
        public double MandateAt, MandateLost;
        public List<MandateRecord> History;
        public List<(double time, long titleId)> Titles;
        public List<DeJureShare> SharedTitles, SharedTianxia;

        public string Key => $"{Name}|{KeyOf(Names)}|{SubName}|{SubTier}|{Seat}|{Unseated}|{Empire}|{Color}|{KeyOf(SharedTitles)}|{KeyOf(SharedTianxia)}|{string.Join(",", Titles.Select(item => item.titleId))}|{TianxiaKey}";
        // 天下归属与天命：只有这一步动过它们才改回去
        public string TianxiaKey => $"{TianxiaName}|{Lead}|{Locked}|{Mandate}|{MandateAt}|{MandateLost}|{Former}|{Phase}|{History?.Count ?? 0}";
    }

    private sealed class Snapshot
    {
        public readonly Dictionary<long, TitleState> Titles = new();
        public readonly Dictionary<long, CityState> Cities = new();
        public readonly Dictionary<long, CoreState> Cores = new();
        // 帝国绑着哪个帝国法理、朝贡国归哪个天下
        public readonly Dictionary<long, long> Empires = new(), Tributaries = new();
    }

    private sealed class Step
    {
        public Snapshot Before, After;
    }

    private static string KeyOf(List<DeJureShare> shares) => shares == null ? "" : string.Join(",", shares.Where(share => share != null).Select(share => $"{share.id}{share.manual}"));

    private static string KeyOf(Dictionary<string, string> names) => names == null ? "" : string.Join(",", names.OrderBy(pair => pair.Key, StringComparer.Ordinal));

    private static Dictionary<string, string> Copy(Dictionary<string, string> names) => names == null ? null : new Dictionary<string, string>(names);

    private static List<DeJureShare> Copy(List<DeJureShare> shares) =>
        shares?.Where(share => share != null).Select(share => new DeJureShare { id = share.id, since = share.since, manual = share.manual }).ToList();

    private static readonly MethodInfo CloneMethod = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

    private static Snapshot Capture()
    {
        var shot = new Snapshot();
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (!Alive(title)) continue;
            shot.Titles[title.id] = new TitleState
            {
                Data = (KingdomTitleData)CloneMethod.Invoke(title.data, null), Name = title.data.name, Province = title.data.province_name,
                Prefecture = title.data.prefecture_name, Names = Copy(title.data.title_name_history),
                Seat = title.title_capital?.data?.id ?? -1L, Color = title.data.map_color, Importance = title.data.importance_pin,
                Pins = title.data.affinity_pins == null ? null : new Dictionary<long, float>(title.data.affinity_pins)
            };
        }
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            var extra = kingdom.GetOrCreate();
            if (extra.MainTitle > 0 && shot.Titles.TryGetValue(extra.MainTitle, out TitleState title)) title.Realms.Add(kingdom.id);
            if (extra.tianxia_tributary_lead >= 0) shot.Tributaries[kingdom.id] = extra.tianxia_tributary_lead;
        }
        foreach (City city in World.world.cities.list)
        {
            if (!Alive(city)) continue;
            shot.Cities[city.data.id] = new CityState
                { Title = city.GetTitleID(), Core = city.GetEmpireCoreID(), Shares = Copy(city.GetOrCreate().shared_titles) };
        }
        foreach (EmpireCore core in EmpireCoreManager.EmpireCores.Values)
        {
            if (core == null) continue;
            shot.Cores[core.id] = new CoreState
            {
                Core = core, Names = Copy(core.name_history), Name = core.name, TianxiaName = core.tianxia_name, Seat = core.CoreCapital, Unseated = core.capital_unseated, Empire = core.empire_id, Lead = core.tianxia_lead_id,
                Locked = core.tianxia_locked, Color = core.map_color, Mandate = core.mandate_kingdom_id, MandateAt = core.mandate_at,
                MandateName = core.mandate_holder_name, MandateLost = core.mandate_lost_at, Former = core.mandate_former_kingdom_id, Phase = core.tianxia_phase,
                History = core.mandate_history, Titles = core.titlesRecord?.ToList() ?? new List<(double time, long titleId)>(),
                SharedTitles = Copy(core.shared_titles), SharedTianxia = Copy(core.shared_tianxia), SubName = core.sub_tianxia_name ?? "", SubTier = core.sub_tianxia_tier
            };
        }
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && !empire.IsArchived()) shot.Empires[empire.data.id] = empire.data.empire_core_id;
        return shot;
    }

    // 两份里一样的都去掉，只留变了的
    private static void KeepChanged<T>(Dictionary<long, T> before, Dictionary<long, T> after, Func<T, string> key)
    {
        foreach (long id in before.Keys.Where(after.ContainsKey).ToList())
        {
            if (key(before[id]) != key(after[id])) continue;
            before.Remove(id);
            after.Remove(id);
        }
    }

    private static void Record(Action act)
    {
        var step = new Step { Before = Capture() };
        try
        {
            act();
        }
        finally
        {
            step.After = Capture();
            KeepChanged(step.Before.Titles, step.After.Titles, state => state.Key);
            KeepChanged(step.Before.Cities, step.After.Cities, state => state.Key);
            KeepChanged(step.Before.Cores, step.After.Cores, state => state.Key);
            KeepChanged(step.Before.Empires, step.After.Empires, id => id.ToString());
            KeepChanged(step.Before.Tributaries, step.After.Tributaries, id => id.ToString());
            Snapshot a = step.Before, b = step.After;
            if (a.Titles.Count + b.Titles.Count + a.Cities.Count + b.Cities.Count + a.Cores.Count + b.Cores.Count > 0)
            {
                Done.Add(step);
                if (Done.Count > MaxSteps) Done.RemoveAt(0);
                Undone.Clear();
                Refresh();
            }
        }
    }

    public static bool Undo() => Move(Done, Undone, back: true);

    public static bool Redo() => Move(Undone, Done, back: false);

    private static bool Move(List<Step> from, List<Step> to, bool back)
    {
        if (from.Count == 0) return false;
        Step step = from[from.Count - 1];
        from.RemoveAt(from.Count - 1);
        Apply(back ? step.After : step.Before, back ? step.Before : step.After);
        to.Add(step);
        // 固定过的亲疏、重要度是直接还回数据里的，算好存着的跟着作废，不然撤销了排位还照撤销前的
        TitleAffinitySystem.Touch();
        TitleAffinitySystem.Fresh();
        Refresh();
        return true;
    }

    private static void Apply(Snapshot now, Snapshot target)
    {
        KingdomTitleManager titles = ModClass.KINGDOM_TITLE_MANAGER;
        KingdomTitle Title(long id) => id < 0 ? null : titles.get(id) is KingdomTitle title && Alive(title) ? title : null;

        // 先把撤掉的法理立回来(不带城，城在下面按城归还)
        var revived = new List<KingdomTitle>();
        foreach ((long id, TitleState state) in target.Titles.Select(pair => (pair.Key, pair.Value)))
        {
            if (Title(id) != null || now.Titles.ContainsKey(id)) continue;
            var data = (KingdomTitleData)CloneMethod.Invoke(state.Data, null);
            data.cities = new List<long>();
            data.main_kingdom = -1L;
            revived.Add(titles.loadObject(data));
        }
        foreach (var pair in target.Cities)
        {
            City city = World.world.cities.get(pair.Key);
            if (!Alive(city)) continue;
            KingdomTitle current = city.GetTitle(), wanted = Title(pair.Value.Title);
            if (current != wanted)
            {
                if (current != null)
                {
                    current.city_list_hash.Remove(city);
                    current.recalculate();
                }
                if (wanted != null)
                {
                    city.SetTitle(wanted);
                    wanted.city_list_hash.Add(city);
                    wanted.recalculate();
                }
                else city.RemoveTitle();
            }
            var extra = city.GetOrCreate();
            extra.shared_titles = Copy(pair.Value.Shares);
            extra.empire_core_id = pair.Value.Core;
        }
        foreach (var pair in target.Titles)
        {
            KingdomTitle title = Title(pair.Key);
            if (title == null) continue;
            TitleState state = pair.Value;
            if (title.data.name != state.Name) SetName(title, state.Name);
            if (title.data.province_name != state.Province) SetProvince(title, state.Province);
            if (title.data.prefecture_name != state.Prefecture) PrefectureNaming.Set(title, state.Prefecture);
            title.data.title_name_history = Copy(state.Names) ?? new Dictionary<string, string>();
            title.data.map_color = state.Color;
            title.data.importance_pin = state.Importance;
            title.data.affinity_pins = state.Pins == null ? null : new Dictionary<long, float>(state.Pins);
            City seat = World.world.cities.get(state.Seat);
            if (Alive(seat) && title.city_list_hash.Contains(seat)) title.title_capital = seat;
        }
        foreach (var pair in now.Cores)
            if (!target.Cores.ContainsKey(pair.Key)) EmpireCoreManager.EmpireCores.Remove(pair.Key);
        foreach (var pair in target.Cores)
        {
            now.Cores.TryGetValue(pair.Key, out CoreState was);
            Restore(pair.Value, was);
        }
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && target.Empires.TryGetValue(empire.data.id, out long core)) empire.data.empire_core_id = core;
        foreach (long id in target.Tributaries.Keys.Union(now.Tributaries.Keys))
            if (World.world.kingdoms.get(id) is Kingdom kingdom && !kingdom.isRekt())
                kingdom.GetOrCreate().tianxia_tributary_lead = target.Tributaries.TryGetValue(id, out long lead) ? lead : -1L;

        // 立回来的：国家的主法理、主人名下的头衔一并接回
        foreach (KingdomTitle title in revived)
        {
            if (title.city_list_hash.Count == 0) continue;
            PersonView owner = title.OwnerPerson();
            if (owner.Alive) TitleHolders.Grant(owner, title);
            foreach (long id in target.Titles[title.id].Realms)
                if (World.world.kingdoms.get(id) is Kingdom kingdom && !kingdom.isRekt() && !kingdom.HasMainTitle()) kingdom.SetMainTitle(title);
        }
        // 这一步新立的、以及立回来却没有城可归的，撤掉
        foreach (long id in now.Titles.Keys)
            if (!target.Titles.ContainsKey(id)) DropEmpty(Title(id));
        foreach (KingdomTitle title in revived) DropEmpty(title);
    }

    private static void Restore(CoreState state, CoreState was)
    {
        EmpireCore core = state.Core;
        EmpireCoreManager.EmpireCores[core.id] = core;
        core.name = state.Name;
        core.name_history = Copy(state.Names);
        core.CoreCapital = state.Seat;
        core.capital_unseated = state.Unseated;
        core.empire_id = state.Empire;
        core.map_color = state.Color;
        core.titlesRecord = state.Titles.ToList();
        core.shared_titles = Copy(state.SharedTitles);
        core.shared_tianxia = Copy(state.SharedTianxia);
        core.sub_tianxia_tier = state.SubTier;
        if ((core.sub_tianxia_name ?? "") != state.SubName)
        {
            core.sub_tianxia_name = state.SubName;
            SubTianxia.Restyle(core);
        }
        if (was != null && was.TianxiaKey == state.TianxiaKey) return;
        core.tianxia_name = state.TianxiaName;
        core.tianxia_lead_id = state.Lead;
        core.tianxia_locked = state.Locked;
        core.mandate_kingdom_id = state.Mandate;
        core.mandate_at = state.MandateAt;
        core.mandate_holder_name = state.MandateName;
        core.mandate_lost_at = state.MandateLost;
        core.mandate_former_kingdom_id = state.Former;
        core.mandate_history = state.History;
        core.tianxia_phase = state.Phase;
    }

    private static void Refresh()
    {
        // 兼属反查表、亲疏、着色、地图一起作废(兼属那条自己会知会亲疏)
        DeJureShareSystem.RefreshShareLimits();
        DeJureMap.Recolor();
        World.world.zone_calculator?.dirtyAndClear();
        World.world.zone_calculator?.setDrawnZonesDirty();
    }

    #endregion
}
