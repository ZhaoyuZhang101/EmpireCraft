using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 派系起兵的称呼(用户 2026-10-22 见几个响应的行省同叫"世族"分不清，问"有没有更符合历史的称呼"，
// 选"统兵者官爵""按首领与家数")：
//   · 叛军：统兵者官爵——本国官职的称呼(见 OfficeObject.GetName)：宗室封王称王号(燕王)、节度使称镇(淮西节度使)、
//     行省称官衔(山东巡抚)、州郡称官(某州刺史)；起兵那一刻取，停战改回原名；没有官职的称"地名+军"；
//   · 战争：一家起兵，宗室王称"某王之乱"，余称首领姓名(王敦之乱、侯景之乱式)；两家合称，王取封号首字(燕赵)、余取两人之姓(安史)；
//     三家以上按数称(七国、八王、三藩式)，字按多数人的官称：王、镇、省、州，余称国。
// 地方起事也照这个分法(用户 2026-12-21 "打仗起义的国家名称要不就用官职要不就用起义军")：有官身的以官爵相称——
// 成员国君长照本国官爵，州县长官据城自立照本城官称(某州刺史)，藩王争位称王号(燕王)；没有官身的称"某城起义军"
// (饥民军、农民军、教军、复某军各有来由的照旧)。名号从起兵管到打完仗，脱离帝国、读档都不换(见 KingdomExtension.SetKingdomName)
public static class FactionRebelNaming
{
    private enum Kind { Prince, Garrison, Province, Prefecture, Realm }

    private static readonly string[] Digits = { "", "一", "二", "三", "四", "五", "六", "七", "八", "九" };

    // 叛军的称呼(起兵前调：要按本国原来的名号与官职算)。官称直接拼在地名后面，只合中文；别的语言称"某地军"
    public static string RebelName(Kingdom kingdom)
    {
        string title = Chinese() ? Title(kingdom) : null;
        if (!string.IsNullOrWhiteSpace(title)) return title;
        string front = kingdom.GetKingdomName();
        if (string.IsNullOrWhiteSpace(front)) front = kingdom.capital?.GetCityName() ?? kingdom.data?.name ?? "";
        return string.Format(LM.Get("faction_rebel_army_name"), front);
    }

    // 州县长官据城自立的称呼：本城官称(某州刺史)。立国前调，立国时城主要让位。带头的不是本城长官、没有官称、官称拼不了的语言给空
    public static string CityOfficialName(City city, PersonView leader)
    {
        if (!Chinese() || city?.data == null || !leader.Exists) return null;
        PersonView holder = city.LeaderPerson();
        if (!holder.Exists || holder.Id != leader.Id) return null;
        string title = city.GetOffice()?.GetName(city);
        return string.IsNullOrWhiteSpace(title) ? null : title;
    }

    // 藩王争位的称呼：王号(燕王)；别的语言称"某地军"
    public static string PrinceName(string fief) =>
        Chinese() ? fief + LM.Get("King") : string.Format(LM.Get("faction_rebel_army_name"), fief);

    // 没有官身的：某城起义军
    public static string CommonerName(string place) => string.Format(LM.Get("institution_social_rebel_kingdom_name"), place);

    // 叛军打完仗独立了、还没有王国法理的不称国，以首领为号("李自成部"，用户 2026-12-24 "叛军独立后不称国直接用名字比如叫李自成部")，
    // 首领换了跟着换；得了王国法理、称帝、归了帝国、另定国号才改。独立以前照旧称"某城起义军""复某军"或官爵
    // (同日 "但是再次之前都是xx起义军什么的")。不适用返回空
    public static string BandName(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return "";
        var data = kingdom.GetOrCreate();
        if (!data.rebel_band || !BandFits(kingdom) || kingdom.IsLocalRebelling()) return "";
        PersonView leader = kingdom.RulerPerson();
        if (leader.Alive && !string.IsNullOrWhiteSpace(leader.Name)) data.rebel_band_name = string.Format(LM.Get("rebel_band_name"), leader.Name);
        return data.rebel_band_name ?? "";
    }

    private static bool BandFits(Kingdom kingdom) =>
        !kingdom.IsEmpire() && !kingdom.IsInEmpire() && !kingdom.HasMainTitle() && !kingdom.IsFactionRebelling() &&
        !kingdom.HasCustomCountryNaming() && !kingdom.IsAdministrativeKingdomType() && !CityStateService.IsCityState(kingdom) &&
        kingdom.GetRegime()?.type != RegimeType.Modern;

    // 定期改名时调(见 EmpireCraftKingdomBehCheckKingdomType)：打完仗又已有了自己的名分的，不再以首领为号，日后丢了法理也不改回去
    public static string SettleBand(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        if (data.rebel_band && !kingdom.IsLocalRebelling() && (kingdom.HasMainTitle() || kingdom.IsInEmpire() || kingdom.IsEmpire()))
        {
            data.rebel_band = false;
            data.rebel_band_name = "";
        }
        return BandName(kingdom);
    }

    // 读档：以前的"某城叛乱""某城民变""某城乱军""燕王政体"换成现在的称呼；别的名号原样给回
    public static string Renew(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        string prince = LM.Get("King") + LM.Get("regime");
        if (Chinese() && name.Length > prince.Length && name.EndsWith(prince, StringComparison.Ordinal))
            return PrinceName(name.Substring(0, name.Length - prince.Length));
        foreach (string format in new[] { "{0}\u200A\u200A" + LM.Get("rebelling"), LM.Get("harsh_uprising_kingdom_name"), LM.Get("rite_revolt_kingdom_name") })
            if (Place(name, format) is { Length: > 0 } place) return CommonerName(place);
        return name;
    }

    // 照 format("{0}民变")拼出来的名字里的地名；对不上给空
    private static string Place(string name, string format)
    {
        int slot = format?.IndexOf("{0}", StringComparison.Ordinal) ?? -1;
        if (slot < 0) return null;
        string head = format.Substring(0, slot), tail = format.Substring(slot + 3);
        return head.Length + tail.Length > 0 && name.Length > head.Length + tail.Length &&
               name.StartsWith(head, StringComparison.Ordinal) && name.EndsWith(tail, StringComparison.Ordinal)
            ? name.Substring(head.Length, name.Length - head.Length - tail.Length).Trim() : null;
    }

    // 这场派系起兵的战争名
    public static string WarName(IReadOnlyList<Kingdom> rebels)
    {
        List<Kingdom> list = rebels?.Where(kingdom => kingdom?.data != null).Distinct().ToList() ?? new List<Kingdom>();
        if (list.Count == 0) return null;
        if (list.Count == 1)
        {
            Kingdom only = list[0];
            string title = Title(only);
            string who = KindOf(only, title) == Kind.Prince ? title : only.RulerPerson().Name;
            if (string.IsNullOrWhiteSpace(who)) who = !string.IsNullOrWhiteSpace(title) ? title : only.GetKingdomName();
            return string.Format(LM.Get("faction_rebellion_war_name"), who);
        }
        if (list.Count == 2)
        {
            string a = Short(list[0]), b = Short(list[1]);
            if (!string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && a != b)
                return string.Format(LM.Get("faction_war_pair"), a, b);
        }
        Kind kind = list.Select(kingdom => KindOf(kingdom, Title(kingdom))).GroupBy(k => k).OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key).First().Key;
        return string.Format(LM.Get("faction_war_many"), Number(list.Count), LM.Get("faction_war_unit_" + kind.ToString().ToLowerInvariant()));
    }

    // 本国官职的称呼(地名 + 官称)
    private static string Title(Kingdom kingdom)
    {
        try
        {
            return kingdom?.data == null ? null : kingdom.GetOffice()?.GetName(kingdom);
        }
        catch
        {
            return null;
        }
    }

    // 两家合称时的一字：王取封号首字，余取首领之姓
    private static string Short(Kingdom kingdom)
    {
        string title = Title(kingdom);
        if (KindOf(kingdom, title) == Kind.Prince && title.Length > 1) return title.Substring(0, 1);
        PersonView king = kingdom.RulerPerson();
        string surname = king.Exists ? SurnameInheritanceSystem.SurnameOf(king.Identity) : null;
        string name = king.Exists ? king.Name : null;
        if (string.IsNullOrWhiteSpace(surname) && !string.IsNullOrEmpty(name)) surname = name.Substring(0, 1);
        return surname;
    }

    // 按政区类别分(以前按官称字样猜，繁体、别朝官名都对不上，多半落成"国")；宗室封王看官称是不是"某王"
    private static Kind KindOf(Kingdom kingdom, string title)
    {
        if (!string.IsNullOrWhiteSpace(title) && title.EndsWith("王")) return Kind.Prince;
        switch (kingdom?.GetOrCreate().kingdomType)
        {
            case KingdomType.LvLing_jiedushi:
            case KingdomType.LvLing_duhufu:
                return Kind.Garrison;
            case KingdomType.Arabic_province:
            case KingdomType.Modern_province:
            case KingdomType.Modern_state:
                return Kind.Province;
            case KingdomType.LvLing_province:
                // 行省制下的州郡称省，县道制下称州(官称里带省、抚、督的是行省)
                return title != null && (title.Contains("省") || title.Contains("巡") || title.Contains("督") || title.Contains("布政"))
                    ? Kind.Province : Kind.Prefecture;
            case KingdomType.LvLing_jimizhou:
            case KingdomType.Modern_autonomous_prefecture:
                return Kind.Prefecture;
            default:
                return Kind.Realm;
        }
    }

    private static bool Chinese()
    {
        string language = PlayerConfig.dict != null && PlayerConfig.dict.TryGetValue("language", out PlayerOptionData option)
            ? option.stringVal : "";
        return language is "cz" or "ch" or "ko";
    }

    // 家数：中文界面用汉字(七国、八王；两家称"两"不称"二")，其余用阿拉伯数字
    private static string Number(int count)
    {
        if (!Chinese()) return count.ToString();
        if (count == 2) return "两";
        if (count < 10) return Digits[count];
        if (count < 20) return "十" + Digits[count % 10];
        if (count < 100) return Digits[count / 10] + "十" + Digits[count % 10];
        return count.ToString();
    }
}
