using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 东宫属官与太子监国(用户 2026-12-23 "接着做东宫属官和太子监国")。华夏一系的帝国册立了太子才有(名分见 RoyalStyle；秘密立储、周制没有)：
//   · 属官三位：太子太傅、太子詹事、太子左庶子，由中枢在任的朝臣兼领，不另占官位。每年补缺，太子的名望随属官渐长；
//   · 监国：太子成年后，皇帝出巡亲征在外的当月起监国，回銮归政；皇帝年迈、怠政的每年有机会命他监国。
//     监国时奏议由太子批(见 CourtSystem.DeciderPerson)，朝政积弊看太子的资质(见 MaladySystem.Governance)；
//   · 猜忌：太子名望盖过皇帝、属官齐备、皇帝多疑的，更容易收回大政，隔几年才会再命他监国，属官也可能坐罪罢官；
//   · 太子即位：东宫旧人叙功，所在派系得势；太子被废：属官坐废，所在派系失宠。
// 席位亲自领着的皇帝、朝议交给 AI 的皇帝自己理政，不设监国。数值在 GenealogyRules.json 的 east_palace
public static class EasternPalace
{
    public const string Tutor = "tutor", Intendant = "intendant", Companion = "companion";
    public const string Old = "old", Idle = "idle", Away = "away";
    public static readonly string[] Posts = { Tutor, Intendant, Companion };

    private static GenealogyRules.EastPalace Rules => GenealogyRules.Config.east_palace;

    #region 查询

    public static string PostName(string post) => LM.Get("east_palace_" + post);

    // 当今太子；没有正式册立的为空
    public static PersonView Crown(Empire empire)
    {
        if (!Applies(empire)) return default;
        PersonView heir = empire.CoreKingdom.GetHeirPerson();
        return heir.Alive && heir.Identity != null && RoyalStyle.HeirOf(heir.Identity).Length > 0 ? heir : default;
    }

    // 正在监国的太子；没有为空。朝议、积弊都问这里，没有监国的头一句就返回
    public static PersonView Regent(Empire empire)
    {
        EasternPalaceData data = empire?.data?.east_palace;
        if (data == null || string.IsNullOrEmpty(data.regency) || !MayDelegate(empire)) return default;
        PersonView crown = Crown(empire);
        return crown.Alive && crown.Identity.id == data.heir && Grown(crown) ? crown : default;
    }

    // 在世的属官
    public static List<(string post, PersonView person)> Staff(Empire empire)
    {
        var result = new List<(string post, PersonView person)>();
        EasternPalaceData data = empire?.data?.east_palace;
        if (data?.staff == null || data.heir <= 0) return result;
        foreach (string post in Posts)
            if (data.staff.TryGetValue(post, out long id) && FactionPeople.Of(id) is { Exists: true, Alive: true } person && FactionPeople.Living(person))
                result.Add((post, person));
        return result;
    }

    // 这人兼着东宫哪个职(没有为空)
    public static string PostOf(PersonView person)
    {
        if (!person.Alive || person.Id <= 0) return "";
        foreach ((string post, PersonView holder) in Staff(FactionPeople.EmpireOf(person)))
            if (holder.Id == person.Id) return PostName(post);
        return "";
    }

    // 属官里有没有这一派的人(监国的太子批奏议时偏着他们)
    public static bool Sides(Empire empire, FixedFaction faction) =>
        faction != null && Staff(empire).Any(item => FactionPeople.FactionOf(item.person, empire) == faction);

    private static bool Applies(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.CoreKingdom?.data == null || empire.CoreKingdom.isRekt() ||
            RepublicSystem.IsRepublic(empire) || ZhouSuccession.Applies(empire.CoreKingdom) ||
            // 藩国没有太子，不设东宫(见 VassalCourt)
            VassalCourt.StyledAsKing(empire.CoreKingdom)) return false;
        string culture = CultureDoctrines.CultureOf(empire);
        return !string.IsNullOrEmpty(culture) && CultureDoctrines.IsHuaxia(culture);
    }

    private static bool Grown(PersonView crown) => crown.Age >= Rules.regent_from;

    // 皇帝手里有权可交：不是幼主、没被挟制，也不是由席位或 AI 亲自理政
    private static bool MayDelegate(Empire empire) =>
        empire.EmperorPerson is { Exists: true, Alive: true } emperor && !RulerQualitySystem.IsMinor(emperor) && !empire.data.is_been_controlled &&
        !MilitaryRegency.Active(empire) && !TerminalHost.HoldsAffair(empire) && !AiRulerBook.Reserves(empire.CoreKingdom, "court");

    private static bool Touring(Empire empire) =>
        empire.data.tour_kind is EmperorTourSystem.Tour or EmperorTourSystem.Visit or EmperorTourSystem.Campaign or EmperorTourSystem.Forage;

    #endregion

    #region 每月：换了人、出行回銮

    // 朝会每月推进时调(见 CourtSystem)
    public static void Refresh(Empire empire)
    {
        try
        {
            PersonView emperor = empire?.data == null ? default : empire.EmperorPerson;
            // 帝位虚悬：等新君
            if (!emperor.Alive) return;
            EasternPalaceData data = empire.data.east_palace;
            PersonView crown = Crown(empire);
            if (data != null && data.heir > 0 && (!crown.Alive || crown.Identity.id != data.heir))
            {
                if (!Settle(empire, data, emperor)) return;
            }
            if (!crown.Alive) return;
            data = empire.data.east_palace ??= new EasternPalaceData();
            data.heir = crown.Identity.id;
            Watch(empire, data, emperor, crown);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][东宫] 每月结算失败: {exception.Message}");
        }
    }

    // 东宫换了主人：即位、被废、身故。还是他、只是一时认不出的留着(返回 false)
    private static bool Settle(Empire empire, EasternPalaceData data, PersonView emperor)
    {
        Kingdom core = empire.CoreKingdom;
        PersonalClanIdentity former = SpecificClanManager.getPerson(data.heir);
        if (emperor.Identity != null && emperor.Identity.id == data.heir) Accede(empire, emperor);
        else if (former?.is_alive == true)
        {
            PersonView named = core.HasDesignatedHeir() ? core.DesignatedHeirPerson() : default;
            if (named.Alive && named.Identity?.id == data.heir) return false;
            if (named.Alive) Disgrace(empire, PersonView.Of(former), emperor);
        }
        empire.data.east_palace = null;
        return true;
    }

    // 出行在外、回銮；怠政的皇帝重新振作
    private static void Watch(Empire empire, EasternPalaceData data, PersonView emperor, PersonView crown)
    {
        bool touring = Touring(empire);
        if (data.regency.Length == 0)
        {
            if (touring && Grown(crown) && MayDelegate(empire)) Begin(empire, data, Away, emperor, crown);
        }
        else if (data.regency == Away && !touring || data.regency == Idle && !RulerQualitySystem.Neglects(emperor))
        {
            data.regency = "";
            Record(empire, crown, "east_palace_return_history", emperor.Name, crown.Name);
        }
    }

    #endregion

    #region 每年：补属官、命监国、猜忌

    public static void Yearly(Empire empire)
    {
        try
        {
            Refresh(empire);
            EasternPalaceData data = empire?.data?.east_palace;
            PersonView crown = data == null ? default : Crown(empire);
            if (!crown.Alive || crown.Identity.id != data.heir) return;
            PersonView emperor = empire.EmperorPerson;
            if (crown.Age >= Rules.staff_from) Fill(empire, data, emperor, crown);
            int staff = Staff(empire).Count;
            crown.AddRenown(staff * Rules.staff_renown + (Regent(empire).Alive ? Rules.regent_renown : 0));
            Rule(empire, data, emperor, crown, staff);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][东宫] 年度结算失败: {exception.Message}");
        }
    }

    // 中枢在任的朝臣(后宫女官不在其列)，兼差从这里挑；驻藩大臣也用(见 SubTianxia.Station)
    internal static List<PersonView> CourtPool(Empire empire) =>
        (empire?.data?.centerOffice?.CoreOffices ?? new List<long>())
            .Concat(empire?.data?.centerOffice?.Divisions ?? new List<long>()).Distinct()
            .Select(id => OfficeManager.Offices.TryGetValue(id, out OfficeObject office) ? CourtSystem.HolderOf(office) : default)
            .Where(person => person.Alive && person.Adult && person.Id > 0 && !person.IsKing).ToList();

    private static void Fill(Empire empire, EasternPalaceData data, PersonView emperor, PersonView crown)
    {
        List<(string post, PersonView person)> held = Staff(empire);
        if (held.Count == Posts.Length) return;
        foreach (string post in data.staff.Keys.Where(post => held.All(item => item.post != post)).ToList()) data.staff.Remove(post);
        var taken = new HashSet<long>(held.Select(item => item.person.Id)) { emperor.Id, crown.Id };
        List<PersonView> pool = CourtPool(empire);
        var named = new List<string>();
        foreach (string post in Posts)
        {
            if (data.staff.ContainsKey(post)) continue;
            IEnumerable<PersonView> free = pool.Where(person => !taken.Contains(person.Id));
            // 太傅取名望，詹事取政绩，左庶子取与太子年纪相近的
            PersonView pick = (post switch
            {
                Tutor => free.OrderByDescending(person => person.Renown),
                Intendant => free.OrderByDescending(FactionPeople.Performance),
                _ => free.OrderBy(person => Math.Abs(person.Age - crown.Age))
            }).FirstOrDefault();
            if (!pick.Exists) break;
            taken.Add(pick.Id);
            data.staff[post] = pick.Id;
            named.Add(string.Format(LM.Get("east_palace_staff_item"), PostName(post), pick.Name));
            FactionPeople.Bio(pick, string.Format(LM.Get("bio_east_palace_named"), PostName(post), crown.Name), crown);
        }
        if (named.Count > 0) Record(empire, crown, "east_palace_staff_history", crown.Name, string.Join(LM.Get("list_separator"), named));
    }

    private static void Rule(Empire empire, EasternPalaceData data, PersonView emperor, PersonView crown, int staff)
    {
        double now = World.world.getCurWorldTime();
        if (data.regency.Length == 0)
        {
            int since = data.revoked_at < 0d || data.revoked_at > now ? int.MaxValue : Date.getYearsSince(data.revoked_at);
            string why = Rules.Entrusts(crown.Age, emperor.Age, RulerQualitySystem.Neglects(emperor), since, UnityEngine.Random.value);
            if (why.Length > 0 && MayDelegate(empire)) Begin(empire, data, why, emperor, crown);
            return;
        }
        // 出行在外的回銮就归政，不论猜忌；刚命监国的头一年也不收
        if (data.regency == Away || data.regency_since <= now && Date.getYearsSince(data.regency_since) < 1) return;
        float chance = Rules.RevokeChance(crown.Renown > emperor.Renown, staff, emperor.HasTrait("paranoid"),
            RulerQualitySystem.Of(emperor) == RulerQualitySystem.Grade.Wise);
        if (UnityEngine.Random.value >= chance) return;
        data.regency = "";
        data.revoked_at = now;
        Record(empire, crown, "east_palace_revoke_history", emperor.Name, crown.Name);
        FactionPeople.Bio(crown, string.Format(LM.Get("bio_east_palace_revoked"), emperor.Name), emperor);
        List<(string post, PersonView person)> people = Staff(empire);
        if (people.Count == 0 || UnityEngine.Random.value >= Rules.revoke_blame) return;
        (string post, PersonView person) blamed = people[UnityEngine.Random.Range(0, people.Count)];
        data.staff.Remove(blamed.post);
        Oust(empire, blamed.person, emperor, crown.Name);
    }

    private static void Begin(Empire empire, EasternPalaceData data, string why, PersonView emperor, PersonView crown)
    {
        data.regency = why;
        data.regency_since = World.world.getCurWorldTime();
        Record(empire, crown, "east_palace_regent_history_" + why, emperor.Name, crown.Name);
        // 短短出行一趟的不记进生平
        if (why != Away) FactionPeople.Bio(crown, string.Format(LM.Get("bio_east_palace_regent"), emperor.Name), emperor);
    }

    #endregion

    #region 即位、被废

    private static void Accede(Empire empire, PersonView emperor)
    {
        List<(string post, PersonView person)> people = Staff(empire);
        if (people.Count == 0) return;
        foreach ((string post, PersonView person) in people)
        {
            person.AddRenown(Rules.accede_renown);
            if (person.GetIdentity() is { } identity) identity.TotalPerformance += Rules.accede_performance;
            FactionPeople.Bio(person, string.Format(LM.Get("bio_east_palace_accede"), emperor.Name), emperor);
        }
        foreach (FixedFaction faction in Factions(empire, people))
        {
            empire.CoreKingdom.TryIncreaseFactionRatio(faction, Rules.accede_faction);
            CourtFactionState state = CourtSystem.FactionState(empire, faction);
            state.favor = Math.Min(100f, state.favor + Rules.accede_favor);
        }
        Record(empire, emperor, "east_palace_accede_history", emperor.Name, string.Join(LM.Get("list_separator"), people.Select(item => item.person.Name)));
    }

    private static void Disgrace(Empire empire, PersonView former, PersonView emperor)
    {
        List<(string post, PersonView person)> people = Staff(empire);
        if (people.Count == 0) return;
        foreach (FixedFaction faction in Factions(empire, people))
        {
            CourtFactionState state = CourtSystem.FactionState(empire, faction);
            state.favor = Math.Max(0f, state.favor - Rules.disgrace_favor);
            state.grievance = Math.Min(100f, state.grievance + Rules.disgrace_grievance);
        }
        foreach ((string post, PersonView person) in people)
            if (UnityEngine.Random.value < Rules.disgrace_oust) Oust(empire, person, emperor, former.Name);
    }

    private static List<FixedFaction> Factions(Empire empire, List<(string post, PersonView person)> people) =>
        people.Select(item => FactionPeople.FactionOf(item.person, empire)).Where(faction => faction != null).Distinct().ToList();

    private static void Oust(Empire empire, PersonView person, PersonView emperor, string crown)
    {
        FactionPeople.Dismiss(person);
        Record(empire, person, "east_palace_oust_history", person.Name, crown);
        FactionPeople.Bio(person, string.Format(LM.Get("bio_east_palace_oust"), crown), emperor);
    }

    #endregion

    // 落成、并回换了人物编号的跟到新编号(见 PersonExtras)
    public static void Rekeyed(EmpireData data, long before, long now)
    {
        if (data?.east_palace?.staff == null) return;
        foreach (string post in Posts)
            if (data.east_palace.staff.TryGetValue(post, out long id) && id == before) data.east_palace.staff[post] = now;
    }

    // 只进史书与日志，不上屏幕
    private static void Record(Empire empire, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        empire.RecordHistory(directContent: text, actorId: person.Body?.id ?? -1L, kingdomId: empire.CoreKingdom.id);
        TranslateHelper.LogEventOnly(text, empire.CoreKingdom);
    }
}
