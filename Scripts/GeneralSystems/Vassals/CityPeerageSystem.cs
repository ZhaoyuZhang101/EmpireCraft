using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 食邑之爵(用户 2026-12-12 定推恩令"封侯食邑，城归郡县")：封国诸子不再立国，城由朝廷设郡县治理，他们只得一个以城为号的爵位
// 和这座城的一份税，没有兵、没有外交。封国削到只剩一城时也改设郡县，嗣子留王号食邑。
//   · 爵位记在城上(CityExtraData.peerage)，一人一城；只传子孙(见 FiefLine)，承袭不降等；
//   · 消掉的几条路：绝嗣；犯重罪夺爵；朝廷府库空虚时借故夺爵抄家；城不在本朝手里了；持爵人做了君主。
public static class CityPeerageSystem
{
    // 持爵人 → 食邑之城
    private static readonly Dictionary<long, long> Seats = new();
    private static bool _indexed;

    public static void ResetWorldState()
    {
        Seats.Clear();
        _indexed = false;
        DirectPeerage.ResetWorldState();
    }

    public static CityPeerage Of(City city) => city?.data == null || city.isRekt() ? null : city.GetOrCreate().peerage;

    // "临淄侯"
    public static string Name(CityPeerage peerage, City city) => peerage == null ? "" : peerage.style is { Length: > 0 } style ? style : ActorExtension.JoinRealmRank(peerage.place,
        TranslateHelper.PeerageName(GentrySystem.LineOf(city) + "_" + peerage.level));

    public static bool Holds(PersonalClanIdentity person) => SeatOf(person) != null;

    // 这个人所食之爵；没有返回空
    public static string PeerageOf(PersonalClanIdentity person) => SeatOf(person) is { } city ? Name(Of(city), city) : "";

    public static City SeatOf(PersonalClanIdentity person)
    {
        if (person == null) return null;
        if (!_indexed) Index();
        City city = Seats.TryGetValue(person.id, out long id) ? World.world?.cities?.get(id) : null;
        return Of(city)?.holder == person.id ? city : null;
    }

    public static List<City> SeatsIn(Empire empire) => World.world.cities.list
        .Where(city => Of(city) is { } peerage && peerage.empire_id == empire.data.id).ToList();

    private static void Index()
    {
        Seats.Clear();
        if (World.world?.cities?.list == null) return;
        foreach (City city in World.world.cities.list)
            if (Of(city) is { } peerage) Seats[peerage.holder] = city.data.id;
        _indexed = true;
    }

    // 封爵。返回封号。grantor：生平里写"受谁册封"，不给写帝国国号(受禅封旧君时国号还没改，写新君，见 FallenDynastySystem)
    public static string Grant(Empire empire, City city, PersonView holder, PeeragesLevel level, string place, string grantor = null,
        string style = "", long titleId = -1L)
    {
        // 食邑的人不治民：原是城主的空出来，免得设郡时又挑他做郡守
        CityLeaders.CityOf(holder)?.removeLeader();
        // 这座城原来封着别人：旧爵作废
        if (Of(city) != null) End(city, "regranted");
        var peerage = new CityPeerage
        {
            level = level, place = place, style = style ?? "", title_id = titleId, empire_id = empire.data.id, granted_at = World.world.getCurWorldTime()
        };
        city.GetOrCreate().peerage = peerage;
        SetHolder(city, holder.Identity);
        string name = Name(peerage, city);
        holder.Note(string.Format(LM.Get("personal_history_peerage_granted"), grantor ?? empire.GetEmpireFullName(), name),
            "personal_history_peerage_granted", major: true);
        return name;
    }

    // 食邑照旧，只换封号、爵级(封号与地各管各的，见 DirectPeerage)
    internal static void Restyle(City city, PeeragesLevel level, string place, string style, long titleId)
    {
        if (Of(city) is not { } peerage) return;
        (peerage.level, peerage.place, peerage.style, peerage.title_id) = (level, place, style ?? "", titleId);
    }

    // 改封别处：原来的食邑交回，不算除爵
    internal static void Vacate(City city)
    {
        if (Of(city) is not { } peerage) return;
        Seats.Remove(peerage.holder);
        city.GetOrCreate().peerage = null;
    }

    private static void SetHolder(City city, PersonalClanIdentity person)
    {
        CityPeerage peerage = Of(city);
        Seats.Remove(peerage.holder);
        peerage.holder = person.id;
        peerage.holder_name = person.name;
        Seats[person.id] = city.data.id;
        GentrySystem.SetLevel(person, peerage.level, current => current < peerage.level);
    }

    // 这座城实收的税里持爵人食的那一份(见 TreasurySystem.CollectResidentTax)；返回拿走多少
    public static int Feed(City city, int tax)
    {
        CityPeerage peerage = city.GetOrCreate().peerage;
        if (peerage == null || city.kingdom?.GetEmpire()?.data?.id != peerage.empire_id) return 0;
        PersonView holder = PersonView.Of(SpecificClanManager.getPerson(peerage.holder));
        if (!holder.Alive) return 0;
        int share = GraceEdictRules.Feed(tax, peerage.level == PeeragesLevel.peerages_2, ref peerage.carry);
        if (share <= 0) return 0;
        city.SubMoney(share, TreasuryCategory.Administration);
        holder.AddMoney(share);
        return share;
    }

    // 每年一轮(见 RoyalHouseSystem)：承袭、除爵，再看各朝要不要借故夺爵
    public static void Yearly()
    {
        try
        {
            Index();
            DirectPeerage.Yearly();
            foreach (City city in World.world.cities.list.ToList())
                if (Of(city) != null) Tend(city);
            foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList()) Purge(empire);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][食邑] 年结失败: {exception.Message}\n{exception.StackTrace}");
        }
    }

    private static void Tend(City city)
    {
        CityPeerage peerage = Of(city);
        Empire empire = city.kingdom?.GetEmpire();
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.data.id != peerage.empire_id)
        {
            End(city, "lost");
            return;
        }
        // 设郡时正逢战事没设成、还在朝廷直辖里的，补设
        if (city.kingdom == empire.CoreKingdom && city.GetTitle() != empire.CoreKingdom.GetMainTitle())
            empire.SettleAdministration(new List<City> { city }, city.GetTitle());
        PersonalClanIdentity holder = SpecificClanManager.getPerson(peerage.holder);
        if (holder is { is_alive: true })
        {
            // 做了一国之君的并入；出任郡守等行政长官的照旧食邑
            if (KingdomRulers.RealmOf(PersonView.Of(holder)) is { } realm && !realm.IsAdministrativeKingdomType()) End(city, "crowned");
            return;
        }
        PersonalClanIdentity heir = holder?._specificClan == null ? null
            // 与世爵是同一个爵的，跟着宗子走
            : GentrySystem.DecreedSuccessor(holder) is { } led && !Holds(led) && !KingdomRulers.IsRuler(PersonView.Of(led)) ? led : new FiefLine(empire, holder).FindHeir(holder, out _);
        if (heir == null)
        {
            // 子孙眼下不在本国也算有后，爵位先空着
            if (LivingKinLine.Extinct(holder, 0)) End(city, "extinct");
            return;
        }
        string last = peerage.holder_name;
        SetHolder(city, heir);
        peerage.generation++;
        PersonView.Of(heir).Note(string.Format(LM.Get("personal_history_peerage_inherited"), Name(peerage, city), last),
            "personal_history_peerage_inherited", relatedIdentityId: holder.id, major: true);
    }

    // 除爵：城本来就归郡县，只是食邑没了
    private static void End(City city, string reason)
    {
        CityPeerage peerage = Of(city);
        string text = string.Format(LM.Get("city_peerage_end_" + reason), peerage.holder_name, Name(peerage, city));
        city.GetOrCreate().peerage = null;
        Seats.Remove(peerage.holder);
        PersonalClanIdentity holder = SpecificClanManager.getPerson(peerage.holder);
        if (holder is { is_alive: true } && reason != "crowned")
        {
            GentrySystem.SetLevel(holder, PeeragesLevel.peerages_6, current => current == peerage.level);
            PersonView.Of(holder).Note(text, "personal_history_peerage_lost", major: true);
        }
        Empire empire = ModClass.EMPIRE_MANAGER?.get(peerage.empire_id);
        if (empire?.data != null && !empire.isRekt()) empire.RecordHistory(directContent: text);
        LogService.LogInfo("[EmpireCraft][食邑] " + text);
    }

    // 府库空虚：借故夺几家侯爵，家财一半入官；王号不动。宗室寒心，正统略损
    private static void Purge(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() || core == null || core.isRekt() || !empire.HasEmperorPerson() ||
            core.GetTreasuryBalance() >= TreasurySystem.SafetyReserve(core)) return;
        List<City> seats = SeatsIn(empire).Where(city => Of(city).level == PeeragesLevel.peerages_4).ToList();
        if (seats.Count == 0 || UnityEngine.Random.value >= GraceEdictRules.PurgeChance) return;
        foreach (City city in seats.OrderByDescending(city => Of(city).generation).ThenBy(city => city.data.id)
                     .Take(GraceEdictRules.PurgeCount(seats.Count)))
        {
            PersonView holder = PersonView.Of(SpecificClanManager.getPerson(Of(city).holder));
            int fine = holder.Alive ? (int)Math.Min(int.MaxValue, holder.Money / 2) : 0;
            if (fine > 0)
            {
                holder.AddMoney(-fine);
                core.AddMoney(fine, TreasuryCategory.RecoveredFunds);
            }
            End(city, "purge");
        }
        empire.AddMandate(-1);
    }

    // 论罪削爵的，食邑一并夺去(见 EmpireLawSystem.FinishCase)
    public static void OnSentenced(LawEnforcementContext context)
    {
        if (!context.AppliedPunishments.Contains(PunishmentLevel.剥夺爵位)) return;
        DirectPeerage.Strip(context.Identity);
        if (SeatOf(context.Identity) is { } city) End(city, "crime");
    }
}
