using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.GamePatches;

public class KingdomWindowPatch: GamePatch
{
    public ModDeclare declare { get; set; }
    public static Kingdom _kingdom  { get; set; }
    public void Initialize()
    {
        new Harmony(nameof(OnEnable)).Patch(
            AccessTools.Method(typeof(KingdomWindow), nameof(KingdomWindow.OnEnable)),
            prefix: new HarmonyMethod(GetType(), nameof(OnEnable))
        );   
        new Harmony(nameof(showStatsRows)).Patch(
            AccessTools.Method(typeof(KingdomWindow), nameof(KingdomWindow.showStatsRows)),
            prefix: new HarmonyMethod(GetType(), nameof(showStatsRows))
        );     
        // 原版王国窗口改名只写 data.name，每月 SetKingdomName 又按法理把它改回自动名：改的名记成自定国名，
        // 同政体窗口的国名输入框(见 RegimeWindow.ChangeKingdomName)
        var rename = AccessTools.Method(typeof(KingdomWindow), "onNameChange");
        if (rename != null)
            new Harmony(nameof(BeforeKingdomRename)).Patch(rename,
                prefix: new HarmonyMethod(GetType(), nameof(BeforeKingdomRename)));
        else LogService.LogWarning("[EmpireCraft] 没找到原版王国窗口的改名方法，原版窗口改的国名仍会被自动国名覆盖");
    }

    // 这个方法可能是各窗口共用的基类方法：只管王国窗口；参数按位置取，不依赖原版的参数名
    public static void BeforeKingdomRename(object __instance, object[] __args)
    {
        if (__instance is not KingdomWindow || __args == null || __args.Length == 0 || __args[0] is not string input) return;
        Kingdom kingdom = SelectedMetas.selected_kingdom;
        if (kingdom?.data == null || kingdom.isRekt() ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return;
        string name = input.Trim();
        // 打开窗口时往输入框里填现名也可能走到这里：和现名一样的不算改名，免得把自动国名定死
        if (name.Length == 0 || name == kingdom.data.name || name == kingdom.GetKingdomName() ||
            name == kingdom.GetKingdomFullName()) return;
        kingdom.SetCustomCountryName(name);
        kingdom.SetCustomCountrySuffix("");
    }

    public static void OnEnable(KingdomWindow __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(SelectedMetas.selected_kingdom)) return;
        if (__instance.meta_type != MetaType.Kingdom) return;
        _kingdom = SelectedMetas.selected_kingdom;
        Transform space = __instance.tabs.transform.Find("space (1)");
        if (space != null)
        {
            Object.Destroy(space.gameObject);
        }
        if (__instance.tabs._tabs.All(p => p.name != "regime"))
        {
            SimpleWindowTab simpleWindowTab = Object.Instantiate(SimpleWindowTab.Prefab);
            simpleWindowTab.Setup("regime", __instance.scroll_window, action:(_) => ShowRegime(), sprite:SpriteTextureLoader.getSprite("TabConstitution"));
        }
        if (__instance.tabs._tabs.All(p => p.name != "technology"))
        {
            SimpleWindowTab techTab = Object.Instantiate(SimpleWindowTab.Prefab);
            techTab.Setup("technology", __instance.scroll_window, action:(_) => TechWindow.Open(_kingdom),
                sprite:SpriteTextureLoader.getSprite("ui/icons/iconKnowledge"));
        }
        // 制度：独立王国、部落按简化朝堂推制度；帝国核心、成员国打开所在帝国；附庸只能看
        if (__instance.tabs._tabs.All(p => p.name != "kingdom_institutions"))
        {
            SimpleWindowTab institutionTab = Object.Instantiate(SimpleWindowTab.Prefab);
            institutionTab.Setup("kingdom_institutions", __instance.scroll_window,
                action:(_) => InstitutionWindow.Open(_kingdom), sprite:SpriteTextureLoader.getSprite("TabInstitutions"));
        }
        if (__instance.tabs._tabs.All(p => p.name != "kingdom_military"))
        {
            SimpleWindowTab militaryTab = Object.Instantiate(SimpleWindowTab.Prefab);
            militaryTab.Setup("kingdom_military", __instance.scroll_window,
                action:(_) => KingdomOverviewWindow.Open(_kingdom, KingdomOverviewWindow.Military), sprite:SpriteTextureLoader.getSprite("TabMilitary"));
        }
        // 律法：独立王国开本国律法窗口，帝国治下的转到帝国窗口的律法页(见 KingdomOverviewWindow)
        if (__instance.tabs._tabs.All(p => p.name != "empire_law"))
        {
            SimpleWindowTab lawTab = Object.Instantiate(SimpleWindowTab.Prefab);
            lawTab.Setup("empire_law", __instance.scroll_window,
                action:(_) => KingdomOverviewWindow.Open(_kingdom, KingdomOverviewWindow.Law), sprite:SpriteTextureLoader.getSprite("ui/icons/iconWorldLaws"));
        }
        // 国务：决议、开源节流、内帑(见 KingdomOverviewWindow；帝国中央转到帝国窗口的天平页)
        if (__instance.tabs._tabs.All(p => p.name != "kingdom_affairs"))
        {
            SimpleWindowTab affairsTab = Object.Instantiate(SimpleWindowTab.Prefab);
            affairsTab.Setup("kingdom_affairs", __instance.scroll_window,
                action:(_) => KingdomOverviewWindow.Open(_kingdom, KingdomOverviewWindow.Scales), sprite:SpriteTextureLoader.getSprite("ui/icons/iconMoney"));
        }
    }
    public static bool showStatsRows(KingdomWindow __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(SelectedMetas.selected_kingdom)) return true;
        Kingdom metaObject = __instance.meta_object;
        __instance.tryShowPastNames();
        if (metaObject.HasMainTitle())
        {
            __instance.showStatRow("main_title", (object) metaObject.GetMainTitle().name, "#43FF43", pIconPath: "iconKings");
        }
        __instance.showStatRow("founded", (object) metaObject.getFoundedDate(), MetaType.None, -1L, "iconAge", (string) null, (TooltipDataGetter) null);
        __instance.tryShowPastRulers();
        // 君主按人认(君主改纯数据的国里原版 Kingdom.king 留空，见 KingdomRulers)：有实体的照原版那一行，纯数据的写名字岁数、点开本人概览
        EmpireCraft.Scripts.GeneralSystems.PersonView rulerPerson = EmpireCraft.Scripts.GeneralSystems.KingdomRulers.RulerPerson(metaObject);
#if !EC_SERVER
        KingdomRulerViews.RulerRow(__instance, metaObject);
#else
        __instance.tryToShowActor("king", pObject: rulerPerson.Body, pIconPath: "iconKings");
#endif
        Actor heirActor = SuccessionTool.findNextHeir(metaObject, rulerPerson.Body);
        if (heirActor != null) __instance.tryToShowActor("heir", pObject: heirActor, pIconPath: "iconChildren");
        // 储君没有实体(立储不落成，即位才落成)：照族谱的名字列一行
        else if (metaObject.GetHeirPerson() is { Virtual: true } virtualHeir)
            __instance.showStatRow("heir", virtualHeir.Name, "#CC66FF", pIconPath: "iconChildren");
        if (rulerPerson.Exists)
        {
            // 性格是实体身上的(纯数据君主没有)；在位年数两种君主都记(纯数据的由 KingdomRulers 记 timestamp_king_rule)
            if (rulerPerson.Body?.s_personality != null)
                __instance.showStatRow("creature_statistics_personality", (object) rulerPerson.Body.s_personality.getTranslatedName(), MetaType.None, -1L, "actor_traits/iconStupid", (string) null, (TooltipDataGetter) null);
            __instance.showStatRow("kingdom_statistics_king_ruled", (object) Date.getYearsSince(metaObject.data.timestamp_king_rule), MetaType.None, -1L, "iconClock", (string) null, (TooltipDataGetter) null);
            if (metaObject.GetKingdomType() == KingdomType.Feudalism_papal_state)
            {
                __instance.showStatRow("religion_point", (object) metaObject.GetRegime().religion_point, "#43FF43", pIconPath: "iconMoney");
            }
        }

        // 分裂进程里的处境：离心、割据、割据观望、举兵争位(见 SchismSystem；割据的不向中央缴税，下面的央地分成随之为 0)
        if (EmpireCraft.Scripts.GeneralSystems.SchismSystem.StatusText(metaObject) is string schismStatus)
            __instance.showStatRow("schism_member_status", schismStatus, "#FF5555", pIconPath: "iconKings");
        if (EmpireCraft.Scripts.GeneralSystems.HegemonCourt.StatusText(metaObject) is string hegemonStatus)
            __instance.showStatRow("hegemon_status", hegemonStatus, "#E9A85B", pIconPath: "iconKings");
        (string casteText, string casteHex) = EmpireCraft.Scripts.GeneralSystems.CasteSystem.RealmText(metaObject);
        if (casteText != null) __instance.showStatRow("caste_label", casteText, casteHex, pIconPath: "iconKings");
        __instance.showStatRow("ruler_money", EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(metaObject.GetTreasuryBalance()), "#43FF43", pIconPath: "iconMoney");
        // 本国(帝国成员算所在帝国)的商号、公司：几家、头号；点数值进公司窗口(见 CompanyWindow)
        if (EmpireCraft.Scripts.GeneralSystems.CompanySystem.RealmLine(EmpireCraft.Scripts.GeneralSystems.CompanyRealm.Of(metaObject)) is string companyLine)
        {
            Kingdom companyKingdom = metaObject;
            KeyValueField companyRow = __instance.showStatRow("kingdom_companies", companyLine + "  ›", "#E8BC55", pIconPath: "iconMoney");
#if !EC_SERVER
            if (companyRow != null) companyRow.on_click_value = () => CompanyWindow.OpenRealm(companyKingdom);
#endif
        }
        if (EmpireCraft.Scripts.GeneralSystems.TreasurySystem.Enabled(metaObject))
        {
            var fiscal = EmpireCraft.Scripts.GeneralSystems.TreasurySystem.Report(metaObject);
            __instance.showStatRow("fiscal_safety_reserve", EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(
                EmpireCraft.Scripts.GeneralSystems.TreasurySystem.SafetyReserve(metaObject)), "#E6A166", pIconPath: "iconMoney");
            __instance.showStatRow("fiscal_cash_balance", EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(
                fiscal.cash_balance), fiscal.cash_balance >= 0 ? "#66D98A" : "#E66B66", pIconPath: "iconMoney");
            __instance.showStatRow("fiscal_available", EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(
                EmpireCraft.Scripts.GeneralSystems.StateSettlementSystem.DiscretionaryBalance(metaObject)), "#43FF43", pIconPath: "iconMoney");
            // 战国离开帝国的周诸侯：标"某诸侯国"
            if (EmpireCraft.Scripts.GeneralSystems.ZhouEraSystem.IsDetachedVassal(metaObject))
                __instance.showStatRow("zhou_vassal", string.Format(NeoModLoader.General.LM.Get("zhou_vassal_tag"),
                        EmpireCraft.Scripts.GeneralSystems.ZhouEraSystem.SphereOf(metaObject).GetEmpireName()), "#D9B36A",
                    pIconPath: "iconKings");
            // 西方帝国成员国：教皇党或皇帝党(见 PapacySystem)
            int papalParty = EmpireCraft.Scripts.GeneralSystems.PapacySystem.Party(metaObject);
            if (papalParty != EmpireCraft.Scripts.GeneralSystems.PapacySystem.PartyNone)
                __instance.showStatRow("papacy_party", NeoModLoader.General.LM.Get(papalParty == EmpireCraft.Scripts.GeneralSystems.PapacySystem.PartyPope
                    ? "papacy_party_pope" : "papacy_party_emperor"), "#D9B36A", pIconPath: "iconKings");
            Kingdom feudalLord = EmpireCraft.Scripts.GeneralSystems.FeudalVassalService.GetOverlord(metaObject);
            if (feudalLord != null)
                __instance.showStatRow("feudal_overlord", string.Format(NeoModLoader.General.LM.Get("feudal_overlord_format"),
                    feudalLord.GetKingdomName(), metaObject.GetOrCreate().feudal_vassal_level), "#D9B36A", pIconPath: "iconKings");
            else if (metaObject.HasTakenAlliance())
                __instance.showStatRow("tribute_overlord",
                    metaObject.GetTakenAllianceEmpire()?.GetEmpireFullName() ?? "-", "#D9B36A", pIconPath: "iconKings");
            int directVassals = global::System.Linq.Enumerable.Count(
                EmpireCraft.Scripts.GeneralSystems.FeudalVassalService.GetDirectVassals(metaObject));
            if (directVassals > 0)
                __instance.showStatRow("feudal_vassals", directVassals.ToString(), "#D9B36A", pIconPath: "iconKings");
            // 帝国中央之国：名下的朝贡国(以前只列附庸，小国称臣为朝贡国后宗主这边看不出来，玩家："也没有进附庸和属国")
            var tributeEmpire = metaObject.GetEmpire();
            if (tributeEmpire != null && tributeEmpire.CoreKingdom == metaObject && !tributeEmpire.isRekt())
            {
                int tributaries = global::System.Linq.Enumerable.Count(World.world.kingdoms, kingdom =>
                    kingdom?.data != null && !kingdom.isRekt() && kingdom.GetTakenAllianceEmpire() == tributeEmpire);
                if (tributaries > 0)
                    __instance.showStatRow("tributary_kingdoms", tributaries.ToString(), "#D9B36A", pIconPath: "iconKings");
            }
            var reparations = EmpireCraft.Scripts.GeneralSystems.WarReparationsSystem.Owed(metaObject);
            if (reparations.monthly > 0L)
                __instance.showStatRow("war_reparations", string.Format(NeoModLoader.General.LM.Get("war_reparations_format"),
                    EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(reparations.monthly), reparations.monthsLeft),
                    "#E66B66", pIconPath: "iconMoney");
            long stateDebt = EmpireCraft.Scripts.GeneralSystems.StateDebtSystem.Outstanding(metaObject);
            if (stateDebt > 0L)
                __instance.showStatRow("state_debt", string.Format(NeoModLoader.General.LM.Get("state_debt_format"),
                        EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(stateDebt),
                        EmpireCraft.Scripts.GeneralSystems.StateDebtSystem.AverageRate(metaObject)),
                    EmpireCraft.Scripts.GeneralSystems.StateDebtSystem.DefaultedRecently(metaObject) ? "#E66B66" : "#E6A166",
                    pIconPath: "iconMoney");
            double budgetRatio = EmpireCraft.Scripts.GeneralSystems.FiscalBudgetPlanner.NormalRatio(metaObject);
            if (budgetRatio < 0.999d)
                __instance.showStatRow("fiscal_budget_ratio", string.Format(NeoModLoader.General.LM.Get("fiscal_budget_ratio_format"), budgetRatio),
                    "#E6A166", pIconPath: "iconMoney");
            __instance.showStatRow("fiscal_flows", EmpireCraft.Scripts.GeneralSystems.TreasurySystem.FlowText(fiscal), "#B8C6CC", pIconPath: "iconMoney");
            __instance.showStatRow("fiscal_transfers", EmpireCraft.Scripts.GeneralSystems.TreasurySystem.TransferText(fiscal), "#B8C6CC", pIconPath: "iconMoney");
            __instance.showStatRow("fiscal_spending", EmpireCraft.Scripts.GeneralSystems.TreasurySystem.SpendingText(fiscal), "#E8BC55", pIconPath: "iconMoney");
            __instance.showStatRow("fiscal_operating_balance", EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(fiscal.operating_balance),
                fiscal.operating_balance >= 0 ? "#66D98A" : "#E66B66", pIconPath: "iconMoney");
            foreach (var item in EmpireCraft.Scripts.GeneralSystems.TreasurySystem.Details(fiscal))
                __instance.showStatRow(item.key, item.value, "#B8C6CC", pIconPath: "iconMoney");
        }
        if (EmpireCraft.Scripts.GeneralSystems.TreasurySystem.Enabled(metaObject))
        {
            __instance.showStatRow("tax", metaObject.GetTaxRate().ToString("0%"), "#43FF43", pIconPath: "kingdom_traits/kingdom_trait_tax_rate_local_low");
            __instance.showStatRow("fiscal_tax_shares", EmpireCraft.Scripts.GeneralSystems.TreasurySystem.TaxSharingText(metaObject),
                "#B8C6CC", pIconPath: "kingdom_traits/kingdom_trait_tax_rate_tribute_high");
        }
        else
            __instance.showStatRow("tribute", (object) metaObject.GetTaxRate().ToString("0%"), "#43FF43", pIconPath: "kingdom_traits/kingdom_trait_tax_rate_tribute_high");
        if (EmpireCraft.Scripts.GeneralSystems.CityPopulationSystem.AbstractPopulationEnabled && !metaObject.wild)
            __instance.showStatRow("state_settlement", EmpireCraft.Scripts.GeneralSystems.StateSettlementSystem.Status(metaObject),
                "#E8BC55", pIconPath: "iconCity");
        __instance.showStatRow("national_power", (object) metaObject.GetNationalPower().ToString("0.##"), "#FFD34E", pIconPath: "iconKings");
        // 水土(按所属政权)：生活方式、直辖城与旱地城、离草或不服水土的境况，到档的写折损(见 ShuiTuSystem)
        if (EmpireCraft.Scripts.GeneralSystems.ShuiTuSystem.DescribeKingdom(metaObject, out string soil, out string soilState,
                out string soilEffect, out string soilColor))
        {
            __instance.showStatRow("shuitu", soil, "#B8C6CC", pIconPath: "iconKings");
            __instance.showStatRow("shuitu_state", soilState, soilColor, pIconPath: "iconKings");
            if (soilEffect != null) __instance.showStatRow("shuitu_effect", soilEffect, soilColor, pIconPath: "iconKings");
        }
        if (EmpireCraft.Scripts.GeneralSystems.TreasurySystem.Enabled(metaObject) &&
            EmpireCraft.Scripts.GeneralSystems.ExclaveMaintenanceSystem.Status(metaObject) is string exclaveStatus)
            __instance.showStatRow("exclave_maintenance", exclaveStatus, "#E6D36A", pIconPath: "iconMoney");
        __instance.tryToShowMetaSpecies("founder_species", metaObject.getFounderSpecies().id);
        return false;
    }
    private static void ShowRegime()
    {
        ScrollWindow.showWindow(nameof(RegimeWindow));
    }
}
