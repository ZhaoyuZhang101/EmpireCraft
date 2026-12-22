using System;
using System.Collections.Generic;
using System.Linq;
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

// 禁军(帝国中央驻都城的军)腐败与不听调：
//   · 空饷：账面兵力照领军饷，能打的按实兵算——空饷比例每月向"中央腐败 × 0.6"靠拢(最多五成)，交战战力扣掉空饷；
//   · 忠诚(0~100)：每月向目标靠拢——基准 85；明君 +10，庸弱 -5，昏聩、荒淫 -15，暴虐 -20；
//     外戚或权臣专权 -15；欠饷按欠的比例最多 -40；京师缺粮(漕运断了，见 GrainRoute)按缺的几成最多 -40；
//     同一统领掌军超过 15 年(私兵化) -15；施行禁厢更戍的另加、不算私兵化、武人跋扈减半(见 SongStatecraft)；
//   · 不听调：忠诚不到 40 时，每月按 (40 − 忠诚)/40 的概率不奉诏出征(只守都城，不去攻城)；
//   · 宫廷政变：忠诚不到 25 时，每年按 (25 − 忠诚)/25 × 0.25 的概率哗变(与兵变共用二十年冷却)——
//     废黜皇帝，改立储君或别的成年宗室；宗室里没人可立时，禁军统领自立(照兵变的易姓流程)。
public static class PalaceArmySystem
{
    private const float PhantomShare = 0.6f, PhantomCap = 0.5f, PhantomDrift = 0.1f;
    private const float BaseLoyalty = 85f, LoyaltyDrift = 5f;
    private const float RefuseLine = 40f, CoupLine = 25f, CoupFactor = 0.25f;
    private const int PrivateArmyYears = 15;

    // 禁军：帝国中央驻都城的军；派去常驻边镇的不算(见 BorderPostSystem)
    public static bool IsPalace(Kingdom kingdom, CorpsData corps)
    {
        Empire empire = kingdom?.GetEmpire();
        return corps != null && !corps.militia && corps.order_id < 0 && corps.border_city_id < 0 && empire?.CoreKingdom == kingdom &&
               kingdom.capital != null && corps.home_city_id == kingdom.capital.id;
    }

    public static IEnumerable<CorpsData> Palace(Kingdom core) => CorpsSystem.Of(core).Where(corps => IsPalace(core, corps));

    // 实兵比例(交战战力用)
    public static float RealShare(CorpsData corps) => 1f - Mathf.Clamp(corps?.phantom ?? 0f, 0f, PhantomCap);

    // 本月不奉诏出征
    public static bool Refuses(CorpsData corps) => corps != null && corps.refusing;

    #region 每月

    public static void Monthly(Kingdom kingdom)
    {
        Empire empire = kingdom?.GetEmpire();
        if (empire?.CoreKingdom != kingdom) return;
        List<CorpsData> palace = Palace(kingdom).ToList();
        if (palace.Count == 0) return;
        double now = World.world.getCurWorldTime();
        float phantomTarget = Mathf.Min(PhantomCap, (float)CorruptionSystem.GetRate(empire) * PhantomShare +
                                                    MaladySystem.PhantomExtra(empire));
        float baseTarget = LoyaltyTarget(empire, kingdom);
        bool rotates = SongStatecraft.RotatesCommanders(empire);
        bool refusedAny = false;
        foreach (CorpsData corps in palace)
        {
            corps.phantom = Mathf.MoveTowards(corps.phantom, phantomTarget, PhantomDrift * Mathf.Max(0.01f, Mathf.Abs(phantomTarget - corps.phantom)) + 0.002f);
            // 统领按人认(统领实体记单位编号，挂名的记族谱身份，见 CorpsSystem.GeneralKey)
            long commander = CorpsSystem.GeneralKey(corps);
            if (commander != corps.commander_seen)
            {
                corps.commander_seen = commander;
                corps.commander_since = now;
            }
            // 武人一派独大，禁军跋扈(见 FactionBalanceSystem)；以文驭武压下一半(见 SongStatecraft)
            float target = baseTarget - FactionBalanceSystem.PalaceUnrest(empire) * SongStatecraft.PalaceUnrestFactor(empire);
            // 更戍法：将不专兵，不算私兵化
            if (!rotates && commander >= 0 && corps.commander_since >= 0d && Date.getYearsSince(corps.commander_since) >= PrivateArmyYears)
                target -= 15f;
            corps.loyalty = Mathf.Clamp(Mathf.MoveTowards(corps.loyalty, Mathf.Clamp(target, 0f, 100f), LoyaltyDrift), 0f, 100f);
            corps.refusing = corps.loyalty < RefuseLine && UnityEngine.Random.value < (RefuseLine - corps.loyalty) / RefuseLine;
            refusedAny |= corps.refusing;
        }
        var data = kingdom.GetOrCreate();
        if (refusedAny && !data.palace_refusal_logged && CorpsSystem.IsAtWar(kingdom))
        {
            data.palace_refusal_logged = true;
            FrontSystem.Log(kingdom, string.Format(LM.Get("palace_army_refuses"), kingdom.GetKingdomName()));
        }
        else if (!refusedAny) data.palace_refusal_logged = false;
    }

    private static float LoyaltyTarget(Empire empire, Kingdom core)
    {
        float target = BaseLoyalty;
        target += RulerQualitySystem.Of(empire) switch
        {
            RulerQualitySystem.Grade.Wise => 10f,
            RulerQualitySystem.Grade.Weak => -5f,
            RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute => -15f,
            RulerQualitySystem.Grade.Tyrant => -20f,
            _ => 0f
        };
        if (empire.data.is_been_controlled || empire.data.powerful_minister_is_consort_kin && CourtSystem.MinisterPerson(empire).Alive)
            target -= 15f;
        target -= Mathf.Clamp01(core.GetOrCreate().corps_pay_shortfall) * 40f;
        target -= GrainRoute.PalaceHunger(empire);
        // 禁厢更戍：禁军隶于枢密、三衙，更易听调(见 SongStatecraft)
        target += SongStatecraft.PalaceLoyalty(empire);
        return target;
    }

    #endregion

    #region 每年：宫廷政变

    public static void Yearly(Empire empire)
    {
        try
        {
            // 古代禁军废立与普通兵变共用政体边界，不能把现代元首、澳宋主席改立成宗室君主。
            if (!MilitaryCoupSystem.Applies(empire)) return;
            Kingdom core = empire?.CoreKingdom;
            ConstitutionalEconomyState state = empire?.data?.constitutional_economy;
            if (core?.data == null || state == null || !empire.HasEmperorPerson() || !RebellionSystem.CanAttempt(core)) return;
            List<CorpsData> palace = Palace(core).ToList();
            if (palace.Count == 0) return;
            double now = World.world.getCurWorldTime();
            if (state.last_coup_at >= 0d && now >= state.last_coup_at && Date.getYearsSince(state.last_coup_at) < 20) return;
            float loyalty = palace.Sum(corps => corps.loyalty * Mathf.Max(1f, corps.strength)) /
                            Mathf.Max(1f, palace.Sum(corps => Mathf.Max(1f, corps.strength)));
            if (loyalty >= CoupLine || UnityEngine.Random.value >= (CoupLine - loyalty) / CoupLine * CoupFactor) return;
            Coup(empire, state, core, palace);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][禁军] 宫廷政变失败: {exception.Message}");
        }
    }

    private static void Coup(Empire empire, ConstitutionalEconomyState state, Kingdom core, List<CorpsData> palace)
    {
        // 被废的今上按人记(没有实体的也废得了、也记生平，见 KingdomRulers)
        PersonView former = empire.EmperorPerson;
        CorpsData biggest = palace.OrderByDescending(corps => corps.strength).First();
        // 禁军统领按人认(统领实体，或挂名的人，见 CorpsSystem.Generals)
        PersonView commander = CorpsSystem.GeneralView(biggest);
        // 权臣按人认(纯净地图下多半没有实体，只取名字)
        PersonView minister = CourtSystem.MinisterPerson(empire);
        Actor successor = Successor(empire, former.Body);
        string leaderName = minister.Alive ? minister.Name : commander.Alive ? commander.Name : LM.Get("palace_army_mutineers");
        if (successor != null)
        {
            state.last_coup_at = World.world.getCurWorldTime();
            PrinceStruggleSystem.Note(core, successor, PrinceStruggleSystem.NotePalaceCoup);
            KingdomRulers.Vacate(core);
            OfficeObject office = KingdomRulers.Seat(core);
            if (office != null) office.SetActor(successor);
            else KingdomRulers.Appoint(core, successor);
            foreach (CorpsData corps in palace) corps.loyalty = Mathf.Max(corps.loyalty, 50f);
            string text = string.Format(LM.Get("palace_coup_history"), leaderName, former.Name, successor.getName(),
                empire.GetEmpireFullName());
            empire.RecordHistory(directContent: text, actorId: successor.id, kingdomId: core.id);
            former.Note(text, relatedActorId: successor.id);
            successor.RecordPersonalHistory(text, relatedActorId: former.Id);
            TranslateHelper.LogEventMessage(text, core);
            return;
        }
        // 宗室无人可立：禁军统领自立(照兵变易姓；没有实体的统领登基那一刻才落成，见 MilitaryCoupSystem.Seize)
        if (commander.Alive && commander.Adult)
            MilitaryCoupSystem.PalaceSeize(empire, state, commander, CorpsSystem.Home(biggest));
    }

    // 改立：储君，否则成年的皇族宗亲(名望最高)
    private static Actor Successor(Empire empire, Actor former)
    {
        Kingdom core = empire.CoreKingdom;
        // 改立即是即位：储君没有实体(立储不落成)的这时落成复核(见 EmpireCraftKingdomBehCheckHeir.HeirBody)
        Actor heir = core.HasHeir() ? EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.HeirBody(core) : null;
        if (heir?.data != null && heir != former && heir.isAlive() && !heir.isRekt()) return heir;
        bool Fit(Actor actor) => actor?.data != null && actor != former && actor.isAlive() && !actor.isRekt() && actor.isAdult() &&
                                 !actor.IsRulerPerson() && actor.kingdom?.GetEmpire() == empire;
        // 纯净地图下宗亲多是虚拟族人：地图上没有就从皇族世系里按长幼落成一位成年的
        // (以前只看地图上的，宗室在世也判"无人可立"，禁军统领就自立易姓)
        return empire.EmpireSpecificClan?.AllAliveMembers?.Where(Fit).OrderByDescending(actor => actor.renown).FirstOrDefault() ??
               KinRoster.RealizeAdultKin(empire.EmpireSpecificClan, kingdom => kingdom?.GetEmpire() == empire, Fit);
    }

    #endregion
}
