using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 地方募兵、督抚坐大(用户 2026-12-22 "先做前三条"，坐大选"天命跌破三成"，与八旗的团练成勇营共用这一套)：
//   民变久平不下，朝廷准一省自募一军(自筹饷械，不再支援中央)，几年一处、至多几处；
//   天命跌破线，办过的督抚拥兵自重：得以自行外交，成了藩镇(可以拥兵自立)。
// 两家各定什么时候办、挑哪一省、募多少人、史书怎么写：
//   · 八旗之国(BannerSystem.Levy)：民变未平、八旗战力不足五十，属地文化人最多的行省办团练成勇营，数在 BannerRules；
//   · 律令制帝国(Court，本文件)：最早的一场民变过了几年没平，离乱事最近的一省募勇，数在 LateDynastyRules.json 的 levy 一节。
// 办过的、坐大了的记在成员国的 banner_yongying、banner_autonomous，上回办的时候记在核心的 banner_militia_at
// (两家共用，字段名沿用只有八旗那时的，旧档照读)。只在主线程
public abstract class ProvincialLevy
{
    public static readonly ProvincialLevy Court = new CourtLevy();

    protected static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static float YearsSince(double at) => at < 0d ? -1f : (float)Date.getYearsSince(at);

    protected abstract string Tag { get; }
    protected abstract bool Applies(Empire empire);
    protected abstract int AutonomyMandate { get; }
    protected abstract bool Due(Empire empire, Kingdom core, float yearsSinceLast, int raised);
    // 还没办过的成员里能办的、挑哪一处
    protected abstract bool Eligible(Empire empire, Kingdom member);
    protected abstract Kingdom Pick(Empire empire, List<Kingdom> candidates);
    protected abstract float People(Kingdom province);
    // 史书："{0}帝国 {1}行省 {2}为首的"、"{0}行省 {1}帝国"
    protected abstract string RaisedKey { get; }
    protected abstract string AutonomyKey { get; }
    protected virtual string Formation => "yongying";

    public void Update(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null || World.world == null || !Applies(empire)) return;
        var extra = core.GetOrCreate();
        List<Kingdom> raised = (empire.kingdoms_list ?? new List<Kingdom>())
            .Where(member => Alive(member) && member.GetOrCreate().banner_yongying).ToList();
        if (empire.Mandate < AutonomyMandate)
            foreach (Kingdom member in raised.Where(member => !member.GetOrCreate().banner_autonomous))
                Autonomy(empire, core, member);
        if (!Due(empire, core, YearsSince(extra.banner_militia_at), raised.Count)) return;
        List<Kingdom> candidates = empire.kingdoms_list
            .Where(member => Alive(member) && member != core && member.capital != null && !member.GetOrCreate().banner_yongying &&
                             Eligible(empire, member))
            .ToList();
        Kingdom province = candidates.Count == 0 ? null : Pick(empire, candidates);
        if (province == null) return;
        extra.banner_militia_at = World.world.getCurWorldTime();
        province.GetOrCreate().banner_yongying = true;
        // 自筹饷械，不再支援中央
        province.GetRegime()?.SetAllowSupportCenterArmy(false);
        CorpsData corps = CorpsSystem.RaiseStanding(province, province.capital, People(province), Formation);
        PersonView head = province.RulerPerson();
        string leader = head.Exists ? head.Name : province.GetKingdomName();
        Announce(empire, core, string.Format(LM.Get(RaisedKey), empire.GetEmpireName(), province.GetKingdomName(), leader));
        LogService.LogInfo($"{Tag} {province.GetKingdomName()} 募兵成军，兵 {(int)(corps?.strength ?? 0f)}");
    }

    // 督抚拥兵自重：得以自行外交，成了藩镇
    private void Autonomy(Empire empire, Kingdom core, Kingdom member)
    {
        Regime regime = member.GetRegime();
        if (regime == null) return;
        member.GetOrCreate().banner_autonomous = true;
        regime.SetAllowDiplomacy(true);
        TreasurySystem.EnsureCollectsTax(regime);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(member);
        Announce(empire, core, string.Format(LM.Get(AutonomyKey), member.GetKingdomName(), empire.GetEmpireName()));
    }

    private static void Announce(Empire empire, Kingdom core, string text)
    {
        empire.RecordHistory(directContent: text, kingdomId: core.id);
        TranslateHelper.LogEventMessage(text, core);
    }

    // 律令制帝国：最早的一场民变过了几年没平，离乱事最近的一省(治所离民变军最近)募勇；
    // 直隶、羁縻、已是军府的、正在作乱的不挑。八旗之国归 BannerSystem，近代国家不办
    private sealed class CourtLevy : ProvincialLevy
    {
        private static LateDynastyRules.LevyRules Rules => LateDynastyRules.Config.levy;

        protected override string Tag => "[EmpireCraft][募兵]";
        protected override int AutonomyMandate => Rules.autonomy_mandate;
        protected override string RaisedKey => "levy_raised_history";
        protected override string AutonomyKey => "levy_autonomy_history";

        protected override bool Applies(Empire empire) =>
            Rules.enabled && !BannerSystem.Practices(empire) && empire.CoreKingdom.GetRegime()?.type == RegimeType.LvLing &&
            !ModernStability.IsModern(empire.CoreKingdom);

        protected override bool Due(Empire empire, Kingdom core, float yearsSinceLast, int raised)
        {
            (int count, _, int years) = DynasticCycleSystem.PopularRebellions(empire);
            return Rules.Due(count, years, yearsSinceLast, raised);
        }

        protected override bool Eligible(Empire empire, Kingdom member) =>
            member.GetOrCreate().jimi_mode == 0 && member.GetKingdomType() != KingdomType.LvLing_zhili &&
            !member.IsLocalRebelling() && !member.IsFactionRebelling() &&
            !EmpireCraftKingdomBehCheckKingdomType.IsHereditaryGarrison(member, member.GetRegime());

        protected override Kingdom Pick(Empire empire, List<Kingdom> candidates)
        {
            var rebels = new List<Vector2>();
            foreach (War war in World.world.wars.ToList())
            {
                if (war?.data == null || war.hasEnded()) continue;
                Kingdom rebel = war.getMainAttacker(), lord = war.getMainDefender();
                if (!Alive(rebel) || !rebel.IsLocalRebelling() || !Alive(lord) || lord.GetEmpire() != empire) continue;
                foreach (City city in rebel.cities)
                    if (city?.data != null && !city.isRekt()) rebels.Add(city.city_center);
            }
            if (rebels.Count == 0) return null;
            return candidates.OrderBy(member => rebels.Min(at => (at - member.capital.city_center).sqrMagnitude)).FirstOrDefault();
        }

        protected override float People(Kingdom province) => Rules.People(CityPopulationSystem.GetBackgroundTotal(province.capital));
    }
}
