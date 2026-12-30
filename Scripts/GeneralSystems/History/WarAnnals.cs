using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战史(纪事本末体，GitHub #8)：拿战役档案当史料，写一场仗的始末或单写一役。人数、倍数都先算好，不让史官自己估
public static class WarAnnals
{
    public static string KeyOf(CampaignWar war) => "C" + war.war;
    public static string KeyOf(CampaignWar war, Campaign battle) => battle == null ? KeyOf(war) + "/all" : KeyOf(war) + "/" + battle.no;

    private static string Say(string key, params object[] parts) => string.Format(LM.Get(key), parts);
    private static string N(int men) => men.ToString("#,0", CultureInfo.InvariantCulture);

    public static string Month(double at) => Say("campaign_date", Date.getYear(at), Date.getMonth(at));
    // 同一座城打过几回的，写明第几次
    public static string TitleOf(CampaignWar war, Campaign battle)
    {
        int nth = war.battles.Count(other => other.city == battle.city && other.no <= battle.no);
        return nth > 1 ? Say("campaign_name_again", battle.city_name, nth) : Say("campaign_name", battle.city_name);
    }

    public static string BookTitle(CampaignWar war) => Say("campaign_book", war.name);
    public static string ChapterTitle(CampaignWar war, Campaign battle) => battle == null ? Say("campaign_whole", war.name) : TitleOf(war, battle);

    // 在打、破城、以少胜多、守住、得胜、罢兵
    public static string Outcome(Campaign battle) => LM.Get(battle.end < 0d ? "campaign_end_open" : WarCampaigns.Upset(battle) ? "campaign_end_upset"
        : battle.taken ? "campaign_end_taken" : battle.verdict < 0 ? "campaign_end_held" : battle.verdict > 0 ? "campaign_end_won" : "campaign_end_quit");

    // 齐军攻下安邑、魏军守住蒲坂……
    public static string OutcomeLine(Campaign battle) => battle.end < 0d ? Say("campaign_line_open", battle.city_name)
        : battle.taken ? Say("campaign_line_taken", battle.attacker_name, battle.city_name) : battle.verdict < 0 ? Say("campaign_line_held", battle.defender_name, battle.city_name)
        : battle.verdict > 0 ? Say("campaign_line_won", battle.attacker_name, battle.city_name) : Say("campaign_line_quit", battle.city_name);

    // 几比几，大的在哪边放哪边：6 : 1
    public static string Ratio(int attack, int defend)
    {
        if (attack <= 0 || defend <= 0) return "—";
        string Times(double value) => value.ToString(value >= 10d ? "0" : "0.#", CultureInfo.InvariantCulture);
        return attack >= defend ? Times(attack / (double)defend) + " : 1" : "1 : " + Times(defend / (double)attack);
    }

    // ───────── 史料 ─────────
    public static ScribeSource Of(CampaignWar war, Campaign battle)
    {
        var source = new ScribeSource { Kind = battle == null ? "war" : "campaign", Key = KeyOf(war, battle), Title = battle == null ? war.name : war.name + " " + TitleOf(war, battle) };
        source.Basics.Add(Say("campaign_fact_sides", war.name, war.attacker_name, war.defender_name, Month(war.start)));
        source.Basics.Add(war.end < 0d ? LM.Get("campaign_fact_going")
            : Say(war.winner > 0 ? "campaign_fact_won" : war.winner < 0 ? "campaign_fact_won" : "campaign_fact_peace", Month(war.end), war.winner > 0 ? war.attacker_name : war.defender_name));
        if (battle == null) Whole(source, war);
        else Single(source, war, battle);
        return source;
    }

    private static void Whole(ScribeSource source, CampaignWar war)
    {
        source.Basics.Add(Say("campaign_fact_total", war.battles.Count, war.attacker_name, N(Lost(war, true)), war.defender_name, N(Lost(war, false))));
        var told = new List<(double at, string text)>();
        foreach (WarChronicleEntry entry in WarCampaigns.LogOf(war)) told.Add((entry.time, $"[{Month(entry.time)}] {entry.text}"));
        foreach (Campaign battle in war.battles)
        {
            told.Add((battle.start, Opening(war, battle)));
            told.Add((battle.last, Closing(war, battle)));
        }
        source.Facts.AddRange(told.OrderBy(item => item.at).Select(item => item.text));
    }

    private static string Opening(CampaignWar war, Campaign battle) => $"[{Month(battle.start)}] " + Say("campaign_fact_open", TitleOf(war, battle), battle.attacker_name, battle.defender_name,
        N(battle.first_attack), N(battle.first_defend), Ratio(battle.first_attack, battle.first_defend));

    private static string Closing(CampaignWar war, Campaign battle) => $"[{Month(battle.last)}] " + Say("campaign_fact_close", TitleOf(war, battle), battle.months, OutcomeLine(battle),
        battle.attacker_name, N(battle.peak_attack), N(battle.lost_attack), battle.defender_name, N(battle.peak_defend), N(battle.lost_defend));

    private static void Single(ScribeSource source, CampaignWar war, Campaign battle)
    {
        source.Facts.Add(Opening(war, battle));
        for (int column = 0; column < (battle.at?.Count ?? 0); column++)
        {
            string when = $"[{Month(battle.at[column])}] ";
            foreach (CampaignCorps corps in battle.corps.Where(corps => Arrival(corps) == column))
                source.Facts.Add(when + Say(string.IsNullOrEmpty(corps.general) ? "campaign_fact_corps" : "campaign_fact_corps_led", RealmName(battle, corps), corps.name, N(corps.men[column]), corps.general,
                    LM.Get(corps.attacking ? "campaign_attacking" : "campaign_defending")));
            if (column > 0)
            {
                int attack = CampaignRules.Men(battle, true, column), defend = CampaignRules.Men(battle, false, column);
                source.Facts.Add(when + Say("campaign_fact_month", battle.attacker_name, N(attack), battle.defender_name, N(defend), Ratio(attack, defend)));
            }
        }
        source.Facts.Add(Closing(war, battle));
        // 前后各一役当旁证
        int at = war.battles.IndexOf(battle);
        if (at > 0) source.Context.Add(Closing(war, war.battles[at - 1]));
        if (at >= 0 && at + 1 < war.battles.Count) source.Context.Add(Opening(war, war.battles[at + 1]));
    }

    // 哪一格到的
    public static int Arrival(CampaignCorps corps) => corps.men.FindIndex(men => men > 0);

    public static string RealmName(Campaign battle, CampaignCorps corps)
    {
        if (corps.kingdom == battle.attacker) return battle.attacker_name;
        if (corps.kingdom == battle.defender) return battle.defender_name;
        Kingdom kingdom = World.world.kingdoms.get(corps.kingdom);
        return kingdom?.data == null ? corps.attacking ? battle.attacker_name : battle.defender_name : kingdom.GetKingdomName();
    }

    // 全战一边折了多少：各役攻守换边的归到全战的那一边
    public static int Lost(CampaignWar war, bool attackers) => war.battles.Sum(battle => battle.forward == attackers ? battle.lost_attack : battle.lost_defend);

    // ───────── 成书 ─────────
    // 写好的各篇：始末在前，各役按先后
    public static Book Publish(CampaignWar war)
    {
        var volumes = new List<BookExtension.BookVolume>();
        foreach (Campaign battle in new Campaign[] { null }.Concat(war.battles.OrderBy(battle => battle.no)))
            if (ScribeArchive.Get(KeyOf(war, battle)) is { } draft)
                volumes.Add(new BookExtension.BookVolume { key = draft.key, title = ChapterTitle(war, battle), text = draft.text });
        Kingdom realm = World.world.kingdoms.get(war.attacker);
        if (realm?.data == null || realm.isRekt()) realm = World.world.kingdoms.get(war.defender);
        if (realm?.data == null || realm.isRekt()) realm = null;
        return LibrarySystem.Publish(LibrarySystem.Annals, KeyOf(war), BookTitle(war), volumes, true, realm, realm == null ? "" : CultureService.GetRealmCulture(realm));
    }
}
