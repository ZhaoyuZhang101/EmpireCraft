using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GameLibrary;
public static class EmpireCraftTooltipLibrary
{
    // 覆盖原版同名提示(如 kingdom)：先移除旧的再加，避免 AssetLibrary 报 duplicate asset 错误
    private static void AddOrReplace(TooltipLibrary tl, TooltipAsset asset)
    {
        if (tl.dict.TryGetValue(asset.id, out TooltipAsset existing))
        {
            tl.dict.Remove(asset.id);
            tl.list.Remove(existing);
        }
        tl.add(asset);
    }

    public static void init()
    {
        TooltipLibrary tl = AssetManager.tooltips;
        AddOrReplace(tl, new TooltipAsset
        {
            id = "empire",
            prefab_id = "tooltips/tooltip_kingdom",
            callback = showEmpireToolTip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "kingdomTitle",
            prefab_id = "tooltips/tooltip_city",
            callback = showKingdomTitleToolTip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "empireCore",
            prefab_id = "tooltips/tooltip_kingdom",
            callback = showEmpireCoreToolTip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "actor_officer",
            prefab_id = "tooltips/tooltip_actor",
            callback = showOfficer
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "actor_emperor",
            prefab_id = "tooltips/tooltip_actor",
            callback = showEmperor
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "all_titles",
            callback = showTitleList
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "kingdom",
            prefab_id = "tooltips/tooltip_kingdom",
            callback = showKingdom
        });
        AddOrReplace(tl, new TooltipAsset
        {
	        id = "actor_king",
	        prefab_id = "tooltips/tooltip_actor",
	        callback = showKing
        });
        AddOrReplace(tl, new TooltipAsset
        {
	        id = "actor",
	        prefab_id = "tooltips/tooltip_actor",
	        callback = showActorNormal
        });
        AddOrReplace(tl, new TooltipAsset
        {
	        id = "actor_leader",
	        prefab_id = "tooltips/tooltip_actor",
	        callback = showLeader
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "empirecraft_actor",
            prefab_id = "tooltips/tooltip_normal",
            callback = showEmpireCraftActor
        });
        // 文化图层悬停城市时用：展示该城市自己的文化影响力前三，用真正的鼠标悬停
        // Tooltip 呈现（跟"empire"图层的 ShowEmpireCursorTooltip 走同一套
        // Tooltip.show/hideTooltip API），而不是伪造一块透明铭牌顶在城市上方。
        AddOrReplace(tl, new TooltipAsset
        {
            id = "empirecraft_culture_share",
            prefab_id = "tooltips/tooltip_normal",
            callback = showCultureShareTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "empirecraft_ideology_share",
            prefab_id = "tooltips/tooltip_normal",
            callback = showIdeologyShareTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.FiefMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.FiefMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.MineralMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.MineralMap.ShowTooltip
        });
        // 宗教图层悬停城市；原版宗教提示框换成模组的(见 Layer/ReligionMap)
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.ReligionMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.ReligionMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = "religion",
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.ReligionMap.ShowReligionTooltip
        });
        // 原版战争提示框换成模组的：类型、目标与主城池进度、战局、伤亡、战线(见 WarDisplay)
        AddOrReplace(tl, new TooltipAsset
        {
            id = "war",
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Windows.WarDisplay.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.TianxiaMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.TianxiaMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.NationMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.NationMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.WealthMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.WealthMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.MarketMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.MarketMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.EdificationMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.EdificationMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.GentryMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.GentryMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.AiRealmMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.AiRealmMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.ClassMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.ClassMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.RelationMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.RelationMap.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = EmpireCraft.Scripts.Layer.GovernanceMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = EmpireCraft.Scripts.Layer.GovernanceMap.ShowTooltip
        });
        // 纯净地图皇帝标记、教宗标记的悬停详情(见 EmperorMarkerRenderer)
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.EmperorMarkerRenderer.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.EmperorMarkerRenderer.ShowTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.EmperorMarkerRenderer.PopeTooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.EmperorMarkerRenderer.ShowPopeTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.EmperorMarkerRenderer.HegemonTooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.EmperorMarkerRenderer.ShowHegemonTooltip
        });
        // 地图兵牌与交战标记的悬停详情(见 CorpsMapRenderer)
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.CorpsMapRenderer.CounterTooltip,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.CorpsMapRenderer.ShowCounterTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.CorpsMapRenderer.BattleTooltip,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.CorpsMapRenderer.ShowBattleTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.CorpsMapRenderer.FleetTooltip,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.CorpsMapRenderer.ShowFleetTooltip
        });
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.CorpsMapRenderer.NavalTooltip,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.CorpsMapRenderer.ShowNavalTooltip
        });
        // 地图国名、铭牌上 AI 执政徽记的提示(见 AiRulerBadge)
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.AiRulerBadge.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.AiRulerBadge.ShowTooltip
        });
#if !EC_SERVER
        // 地图上的牙帐(见 NomadCampMarkers)
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.NomadCampMarkers.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.NomadCampMarkers.ShowTooltip
        });
        // 地图上的长船(见 LongshipMarkers)
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.LongshipMarkers.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.LongshipMarkers.ShowTooltip
        });
        // 地图上的城堡(见 CityMarkers)
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.CityMarkers.KeepTooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.CityMarkers.ShowKeepTooltip
        });
        // 地图上 AI 执政之国的方略、军令、落点牌子(见 AiRulerMap)
        AddOrReplace(tl, new TooltipAsset
        {
            id = UI.Components.AiRulerMap.TooltipType,
            prefab_id = "tooltips/tooltip_normal",
            callback = UI.Components.AiRulerMap.ShowTooltip
        });
#endif
        // 窗口里"理念"一行的提示(见 IdeologyRowPatch)
        AddOrReplace(tl, new TooltipAsset
        {
            id = GamePatches.IdeologyRowPatch.TooltipId,
            prefab_id = "tooltips/tooltip_normal",
            callback = GamePatches.IdeologyRowPatch.ShowIdeologyTooltip
        });
    }

    // 原版人物提示框：特质图标垫内凹小格(同人物概览的特质格，见 TraitTooltipRow.InsetVanillaIcons)
    private static void ShowActor(string pTitle, Tooltip pTooltip, TooltipData pData)
    {
        AssetManager.tooltips.showActor(pTitle, pTooltip, pData);
#if !EC_SERVER
        EmpireCraft.Scripts.UI.Components.TraitTooltipRow.InsetVanillaIcons(pTooltip);
#endif
    }
    private static void showActorNormal(Tooltip pTooltip, string pType, TooltipData pData)
    {
	    ShowActor("", pTooltip, pData);
        AddActorIdeology(pTooltip, pData?.actor);
    }

    private static void showLeader(Tooltip pTooltip, string pType, TooltipData pData)
    {
	    string subTitle = "";
	    if (pData?.actor?.hasCity() == true)
	    {  
		    City city = pData.actor.city;
		    // 官职对象可能还没建好(或已失效)：没有就用原版的"城主"
		    subTitle = city.GetOffice()?.GetName(city) ?? "";
	    }
	    ShowActor(string.IsNullOrEmpty(subTitle)?"village_statistics_leader":subTitle, pTooltip, pData);
        AddActorIdeology(pTooltip, pData?.actor);
    }

    private static void showKing(Tooltip pTooltip, string pType, TooltipData pData)
    {
	    string subTitle = "";
	    if (pData?.actor?.hasKingdom() == true)
	    {
		    Kingdom kingdom = pData.actor.kingdom;
		    // 官职对象可能还没建好(或已失效)：没有就用原版的"国王"
		    subTitle = kingdom.GetOffice()?.GetName(kingdom) ?? "";
	    }
	    ShowActor(string.IsNullOrEmpty(subTitle)?"village_statistics_king":subTitle, pTooltip, pData);
        AddActorIdeology(pTooltip, pData?.actor);
    }
	public static void showKingdom(Tooltip pTooltip, string pType, TooltipData pData)
	{
		Kingdom kingdom = pData?.kingdom;
		if (pTooltip == null || kingdom == null || kingdom.isRekt()) return;
		pTooltip.setSpeciesIcon(kingdom.getSpeciesIcon());
		string color_text = kingdom.getColor().color_text;
		KingdomType type = kingdom.GetKingdomType();
		pTooltip.setTitle(kingdom.GetKingdomFullName(), kingdom.GetKingdomTypeDisplayKey(), kingdom.getColor().color_text);
		pTooltip.transform.FindRecursive("Stats").gameObject.SetActive(value: true);
		AssetManager.tooltips.setIconValue(pTooltip, "i_age", kingdom.getAge());
		AssetManager.tooltips.setIconValue(pTooltip, "i_population", kingdom.getPopulationPeople());
		AssetManager.tooltips.setIconValue(pTooltip, "i_army", kingdom.countTotalWarriors());
		pTooltip.setDescription(kingdom.getMotto());
		string pValue = "-";
		// 君主按人读(没有实体的君主也显示，见 KingdomRulers)
		PersonView ruler = kingdom.RulerPerson();
		if (ruler.Exists)
		{
			pValue = ruler.Name;
		}
		PersonView shogun = MilitaryRegency.LeadingShogun(kingdom);
		if (shogun.Alive) pTooltip.addLineText("bakufu_shogun_title", shogun.Name, color_text);
		pTooltip.addLineText("village_statistics_king", pValue, color_text);
		Kingdom feudalLord = FeudalVassalService.GetOverlord(kingdom);
		if (feudalLord != null)
		{
			var fealty = kingdom.GetOrCreate();
			pTooltip.addLineText("feudal_vassal_status",
				$"{feudalLord.GetKingdomName()} ({fealty.feudal_vassal_level}, {fealty.feudal_vassal_progress}/{FeudalVassalService.ProgressPerLevel})",
				"#FF5555");
			(string mood, string moodHex) = VassalLoyalty.MoodText(kingdom);
			if (mood != null) pTooltip.addLineText("vassal_mood", mood, moodHex);
		}
		(string royal, string royalHex) = RoyalPower.Text(kingdom);
		if (royal != null) pTooltip.addLineText("royal_power", royal, royalHex);
		if (EstatesSystem.Text(kingdom) is string estates) pTooltip.addLineText("estates_label", estates, "#E8BC55");
		if (JusticeSystem.Text(kingdom) is string justice) pTooltip.addLineText("justice_label", justice, "#E8BC55");
		if (CivicSystem.Text(kingdom) is string civic) pTooltip.addLineText("civic_label", civic, CivicSystem.Fighting(kingdom) ? "#FF6666" : "#E8BC55");
		if (AgrarianSystem.Text(kingdom) is string agrarian) pTooltip.addLineText("agrarian_label", agrarian, "#D9934A");
		if (ThemeSystem.Text(kingdom) is string theme) pTooltip.addLineText("theme_label", theme, "#B08AD9");
		if (PrivateerSystem.Text(kingdom) is string privateer) pTooltip.addLineText("privateer_label", privateer, "#6FB7C9");
		if (PolisSystem.Text(kingdom) is string polis) pTooltip.addLineText("polis_label", polis, "#7FB2E5");
		if (ConfessionSystem.Text(kingdom) is string confession) pTooltip.addLineText("confession_label", confession, ConfessionSystem.Fighting(kingdom) ? "#FF6666" : "#D9934A");
		if (RegencySystem.Text(kingdom) is string regency) pTooltip.addLineText("regency_label", regency, RegencySystem.Overdue(kingdom) ? "#FF6666" : "#D9934A");
		if (RoyalCaptivity.Text(kingdom) is string captive) pTooltip.addLineText("captive_label", captive, "#FF6666");
		if (ChivalrySystem.Text(kingdom) is string nobles) pTooltip.addLineText("ransom_label", nobles, "#D9934A");
		if (RelicSystem.TripText(kingdom) is string trip) pTooltip.addLineText("pilgrim_label", trip, "#E8BC55");
		// 殖民关系：殖民地写宗主国(总督府/特许公司、离心)，宗主国写各殖民地
		Kingdom metropole = ColonySystem.MetropoleOf(kingdom);
		if (metropole != null)
		{
			var colonyState = ColonySystem.Of(kingdom);
			pTooltip.addLineText("kov_colony_metropole",
				$"{metropole.GetKingdomName()} · {LM.Get("kov_colony_kind_" + (colonyState?.kind ?? 0))} · {LM.Get("kov_colony_autonomy")} {colonyState?.autonomy ?? 0f:0}",
				metropole.getColor()?.color_text);
		}
		List<Kingdom> colonyList = ColonySystem.ColoniesOf(kingdom).ToList();
		if (colonyList.Count > 0)
			pTooltip.addLineText("kov_colonies",
				string.Join(LM.Get("list_separator"), colonyList.Take(3).Select(colony => colony.GetKingdomName())) +
				(colonyList.Count > 3 ? string.Format(LM.Get("kov_colony_more"), colonyList.Count) : ""), "#7FD8EA");
		// 分裂进程里的处境：离心、割据、割据观望、举兵争位(见 SchismSystem)
		if (SchismSystem.StatusText(kingdom) is string schismStatus)
			pTooltip.addLineText("schism_member_status", schismStatus,
				SchismSystem.IsBreakaway(kingdom) ? "#FF5555" : "#E9A85B");
		// 霸府时局里的处境：挟制天子、受制于人、拥兵自守(见 HegemonCourt)
		if (HegemonCourt.StatusText(kingdom) is string hegemonStatus)
			pTooltip.addLineText("hegemon_status", hegemonStatus, HegemonCourt.IsHolder(kingdom) ? "#FF5555" : "#E9A85B");
		// 近代国家成员的自主度：地方实力派、割据(见 ModernAutonomySystem)
		if (ModernAutonomySystem.StatusText(kingdom) is string autonomyStatus)
			pTooltip.addLineText("modern_autonomy_status", autonomyStatus,
				ModernAutonomySystem.IsDefiant(kingdom) ? "#FF5555" : "#E9A85B");
		pTooltip.addLineText("ruler_money", EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(kingdom.GetTreasuryBalance()));
        if (CityPopulationSystem.AbstractPopulationEnabled && ExclaveMaintenanceSystem.Status(kingdom) is string exclaveStatus)
            pTooltip.addLineText("exclave_maintenance", exclaveStatus);
		if (CityPopulationSystem.AbstractPopulationEnabled && !kingdom.wild &&
		    !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom))
			pTooltip.addLineText("state_settlement", StateSettlementSystem.Status(kingdom), "#F3C34A");
		pTooltip.addLineBreak();
		pTooltip.addLineText("villages", kingdom.cities.Count.ToText() + "/" + kingdom.getMaxCities().ToText());
        int deJureExemptCities = kingdom.CountDeJureCapacityExemptCities();
        if (deJureExemptCities > 0)
        {
            pTooltip.addLineText("de_jure_city_capacity_exempt", deJureExemptCities.ToText(), color_text);
        }
		pTooltip.addLineIntText("adults", kingdom.countAdults());
		pTooltip.addLineIntText("children", kingdom.countChildren());
		pTooltip.addLineIntText("families", kingdom.countFamilies());
		pTooltip.addLineIntText("happy", kingdom.countHappyUnits());
		pTooltip.addLineBreak();
		pTooltip.addLineIntText("food", kingdom.countTotalFood());
		pTooltip.addLineBreak();
		string pValue2 = "-";
		if (kingdom.hasCapital())
		{
			pValue2 = kingdom.capital.name;
		}
		pTooltip.addLineText("kingdom_statistics_capital", pValue2, color_text);
		// 原版氏族只挂在实体上：没有实体的君主照本国记着的王族(royal_clan_id，即位时记)显示
		Clan rulerClan = ruler.Body != null ? (ruler.Body.hasClan() ? ruler.Body.clan : null)
			: ruler.Exists ? KingdomRulers.RoyalClanOf(kingdom) : null;
		if (rulerClan?.data != null && !rulerClan.isRekt())
		{
			pTooltip.addLineText("clan", rulerClan.data.name, rulerClan.getColor().color_text);
		}
		if (kingdom.hasCulture())
		{
			pTooltip.addLineText("culture", kingdom.culture.data.name, kingdom.culture.getColor().color_text);
		}
		if (kingdom.hasLanguage())
		{
			pTooltip.addLineText("language", kingdom.language.data.name, kingdom.language.getColor().color_text);
		}
		if (kingdom.capital != null)
		{
			PartyIdeology ideology = IdeologyPopulationSystem.GetDominant(kingdom.capital);
			pTooltip.addLineText("ideology_population_title", PartySystem.GetIdeologyName(ideology), "#7FD8EA");
		}
		// 独立王国的苛政(帝国成员看帝国提示框)
		float kingdomBurden = HarshRuleSystem.GetBurden(kingdom);
		if (kingdomBurden >= 1f)
		{
			string burdenColor = kingdomBurden >= 60f ? "#FF6666" : kingdomBurden >= 30f ? "#E9A85B" : "#B8C6CC";
			pTooltip.addLineText("label_harsh_rule", $"{kingdomBurden:0}", burdenColor);
			AddTooltipSources(pTooltip, HarshRuleSystem.Breakdown(kingdom).Take(3), burdenColor);
		}
		// 没归入帝国的国家自己的积弊(见 RealmStrain)
		if (RealmStrain.Applies(kingdom))
			pTooltip.addLineText("label_realm_strain", $"{RealmStrain.Of(kingdom):0}/100", RealmStrain.InCrisis(kingdom) ? "#FF6666" : "#B8C6CC");
		// 地方政治：本省执政党与各党支持率
		AddStabilityTooltip(pTooltip, kingdom);
		Empire provinceEmpire = kingdom.GetEmpire();
		if (ProvincialPoliticsSystem.IsProvince(provinceEmpire, kingdom) && PartySystem.IsActive(provinceEmpire))
		{
			FixedFaction localParty = ProvincialPoliticsSystem.GetGoverningParty(provinceEmpire, kingdom);
			if (localParty != null)
				pTooltip.addLineText("local_governing_party", localParty.Name +
					(ProvincialPoliticsSystem.IsOppositionHeld(provinceEmpire, kingdom) ? LM.Get("local_opposition_mark") : ""),
					ProvincialPoliticsSystem.IsOppositionHeld(provinceEmpire, kingdom) ? "#E9A85B" : "#65D66E");
			string leaning = string.Join("  ", ProvincialPoliticsSystem.GetShares(provinceEmpire, kingdom).Take(3)
				.Select(item => $"{item.party.Name} {item.share * 100f:0}%"));
			if (!string.IsNullOrEmpty(leaning)) pTooltip.addLineText("local_party_leaning", leaning, "#C9A7E8");
		}
		Alliance alliance = kingdom.getAlliance();
		if (alliance != null)
		{
			int yearsSince = Date.getYearsSince(kingdom.data.timestamp_alliance);
			pTooltip.addLineText("alliance", alliance.data.name, alliance.getColor().color_text);
			pTooltip.addLineIntText("kingdom_time_in_alliance", yearsSince, alliance.getColor().color_text);
		}
		pTooltip.addLineBreak();
		pTooltip.addLineIntText("births", kingdom.getTotalBirths());
		pTooltip.addLineIntText("deaths", kingdom.getTotalDeaths());
		pTooltip.addLineIntText("kills", kingdom.getTotalKills());
		pTooltip.addLineBreak();
		ActorAsset actorAsset = kingdom.getActorAsset();
		if (actorAsset != null)
		{
			pTooltip.addLineText("species", actorAsset.getTranslatedName());
		}
		KingdomBanner[] array = pTooltip.transform.FindAllRecursive<KingdomBanner>();
		for (int i = 0; i < array.Length; i++)
		{
			TryLoadKingdomBanner(array[i], kingdom);
		}
		TooltipKingdomTraitsRow componentInChildren = pTooltip.GetComponentInChildren<TooltipKingdomTraitsRow>(includeInactive: true);
		if (componentInChildren != null)
		{
			componentInChildren.init(pTooltip, pData);
		}
		AssetManager.tooltips.showTabBannerTip(pTooltip, pData);
	}
    public static void showTitleList(Tooltip pTooltip, string pType, TooltipData pData)
    {
        Actor actor = pData.actor;
        pTooltip.name.text = pData.tip_name.Localize();
        if (actor == null || !actor.isAlive())
        {
            return;
        }
        List<KingdomTitle> titles = actor.GetOwnedTitle().Select(id=>ModClass.KINGDOM_TITLE_MANAGER.get(id)).ToList();
        foreach (var title in titles)
        {
            if (title == null) continue;
            string text = title.data.name;
            float num = Date.getYearsSince(title.data.timestamp_been_controlled);
            pTooltip.addLineText(text, $"{num}", null, pPercent: false, pLocalize: false);
        }
    }
    public static void showEmpireToolTip(Tooltip pTooltip, string pType, TooltipData pData)
    {
        pTooltip.clear();
        Kingdom tKingdom = pData.kingdom;
        if (tKingdom == null) return;
        pTooltip.setSpeciesIcon(tKingdom.getSpeciesIcon());
        Transform stats = pTooltip.transform.FindRecursive("Stats");
        if (stats != null) stats.gameObject.SetActive(false);
        KingdomBanner[] array = pTooltip.transform.FindAllRecursive<KingdomBanner>();
        for (int i = 0; i < array.Length; i++)
        {
            TryLoadKingdomBanner(array[i], tKingdom);
        }
        long explicitEmpireId;
        Empire pEmpire = long.TryParse(pData.tip_description, out explicitEmpireId)
            ? ModClass.EMPIRE_MANAGER.get(explicitEmpireId)
            : null;
        pEmpire ??= ModClass.EMPIRE_MANAGER.get(tKingdom.GetEmpireID());
        if (pEmpire == null) return;
        if (pEmpire.isRekt() || pEmpire.IsArchived()) return;
        pTooltip.setDescription(tKingdom.getMotto(), null);
        string tColorHex = tKingdom.getColor().color_text;
        bool court = JapanCourt.IsCourt(pEmpire);
        pTooltip.setTitle(pEmpire.GetEmpireFullName(), court ? "tenno_court" : VassalCourt.IsCourt(pEmpire) ? "vassal_court_realm" : "EmpireText", tColorHex);
        string pValue = "-";
        PersonView emperor = pEmpire.EmperorPerson;
        if (emperor.Alive)
        {
            pValue = emperor.Name;
        }
        bool republic = RepublicSystem.IsRepublic(pEmpire);
        // 将军、关白握实权，排在天皇前面
        PersonView regent = !republic && MilitaryRegency.UnderTenno(pEmpire) ? pEmpire.GetPowerfulMinisterPerson() : default;
        if (regent.Alive)
            pTooltip.addLineText(MilitaryRegency.TitleKey(pEmpire), regent.Name, "#FE9900", false, true, 21);
        if (republic)
            pTooltip.addLineText(RepublicSystem.GetHeadOfStateTitle(pEmpire), pValue, "#FE9900", false, false, 21);
        else
            pTooltip.addLineText(DynastyNaming.Term(pEmpire, "emperor"), pValue, "#FE9900", false, true, 21);
        if (JapanCourt.HouseText(pEmpire) is string house)
            pTooltip.addLineText(DynastyNaming.Term(pEmpire, "empire_clan"), house, "#FFD34E", false, true, 21);
        else if (!republic && pEmpire.EmpireClan != null)
        {
            if (pEmpire.EmpireClan.isAlive())
            {
                pTooltip.addLineText(DynastyNaming.Term(pEmpire, "empire_clan"), pEmpire.EmpireClan.data.name, pEmpire.EmpireClan.getColor().color_text, false, true, 21);
            }
        }
        // 帝国首府显示首都城市(还于旧都等迁都后这里要能看出变化)；帝国名就是核心王国名，再显示王国全名没有信息量
        pTooltip.addLineText(DynastyNaming.Term(pEmpire, "empire_capital"), pEmpire.CoreKingdom.capital?.GetCityName() ?? pEmpire.CoreKingdom.GetKingdomFullName(), "#CC6CE7", false, true, 21);
        Regime regime = pEmpire.CoreKingdom.GetRegime();
        if (republic)
        {
            pTooltip.addLineText(RepublicSystem.GetCalendarMode(pEmpire) == RepublicSystem.CommonEraCalendar
                ? "republic_common_era_label" : "republic_era_label",
                RepublicSystem.GetCalendarText(pEmpire), "#FE9900", false, true, 21);
        }
        else if ((regime?.HasEraName() == true || pEmpire.data.year_name_on_by_player) && pEmpire.HasYearName() ||
                 VassalCourt.YearText(pEmpire.CoreKingdom).Length > 0)
        {
            pTooltip.addLineText("year_name", pEmpire.GetYearNameWithTime(), "#FE9900", false, true, 21);
        }

        pTooltip.addLineBreak();
        EmpireCore core = EmpireCoreManager.Get(pEmpire);
        // 现代政体没有"称帝"：帝国核心称法统，称帝法理称建政之地
        bool modern = regime?.type == RegimeType.Modern;
        // 分治期另立政府的子核心(warlord_parent_core_id)只是技术记录，显示它所属的正规核心
        EmpireCore lawfulCore = core?.warlord_parent_core_id > 0
            ? EmpireCoreManager.Get(core.warlord_parent_core_id) ?? core
            : core;
        AddTooltipLine(pTooltip, modern ? "modern_tooltip_core" : court ? "tenno_tooltip_core" : "empire_tooltip_core",
            EmpireCoreManager.GetStatusDisplayName(lawfulCore), "#74D7FF", true);
        AddTooltipLine(pTooltip, "empire_core_legitimate_empire",
            EmpireCoreManager.GetLegitimateEmpire(core)?.GetEmpireFullName(), "#FF6666");
        AddTooltipLine(pTooltip, modern ? "modern_tooltip_founding_title" : court ? "tenno_tooltip_founding_title" : "empire_tooltip_ascension_title",
            GetAscensionTitleName(pEmpire, core), "#FFD34E", true);
        AddTooltipLine(pTooltip, "label_treasury", EmpireCraft.Scripts.HelperFunc.MoneyDisplay.Format(pEmpire.CoreKingdom?.GetTreasuryBalance() ?? 0L),
            pEmpire.CurrentMoney < 0 ? "#FF6666" : "#76E6C2", true);
        AddTooltipLine(pTooltip, pEmpire.LegitimacyLabelKey, pEmpire.Legitimacy.ToString(), "#FFCF55", true);
        // 苛政与街头抗争
        float burden = HarshRuleSystem.GetBurden(pEmpire);
        if (burden >= 1f)
        {
            string burdenColor = burden >= 60f ? "#FF6666" : burden >= 30f ? "#E9A85B" : "#B8C6CC";
            AddTooltipLine(pTooltip, "label_harsh_rule", $"{burden:0}", burdenColor);
            AddTooltipSources(pTooltip, HarshRuleSystem.Breakdown(pEmpire).Take(3), burdenColor);
        }
        int streetStage = HarshRuleSystem.GetStreetStage(pEmpire);
        double corruption = CorruptionSystem.GetRate(pEmpire);
        AddTooltipLine(pTooltip, "label_realm_corruption", $"{corruption:P0}",
            corruption >= 0.5d ? "#FF6666" : "#B8C6CC");
        if (ModernLegitimacy.Applies(pEmpire) && streetStage > 0)
            AddTooltipLine(pTooltip, "label_street_unrest", HarshRuleSystem.GetStageName(streetStage),
                streetStage >= 3 ? "#FF6666" : "#E9A85B");
        if (ModernLegitimacy.Applies(pEmpire))
        {
            pTooltip.addLineText("label_legitimacy_sources", "", "#B8C6CC");
            AddTooltipSources(pTooltip, ModernLegitimacy.Breakdown(pEmpire), "#B8C6CC", signed: true);
            if (RegimeAgeingSystem.Applies(pEmpire))
                AddTooltipLine(pTooltip, "label_regime_ageing", $"{RegimeAgeingSystem.Get(pEmpire):0}/100",
                    RegimeAgeingSystem.Decrepit(pEmpire) ? "#FF6666" : "#B8C6CC");
        }
        else if (MonarchyLegitimacy.Applies(pEmpire))
        {
            pTooltip.addLineText("label_mandate_sources", "", "#B8C6CC");
            AddTooltipSources(pTooltip, MonarchyLegitimacy.Breakdown(pEmpire), "#B8C6CC", signed: true);
            AddTooltipLine(pTooltip, "label_dynasty_age", RealmAge.Years(pEmpire).ToString(), "#B8C6CC");
            AddTooltipLine(pTooltip, "label_dynastic_strain", $"{DynasticCycleSystem.GetPressure(pEmpire):0.0}/100",
                DynasticCycleSystem.InCrisis(pEmpire) ? "#FF6666" : "#B8C6CC");
        }

        FixedFaction dominantFaction = regime?.GetDominateFaction();
        AddTooltipLine(pTooltip, "label_dominant_faction", dominantFaction?.Name, "#E78BFF", true);
        TemporaryFaction runningClaim = GetRunningClaim(pEmpire, regime);
        AddTooltipLine(pTooltip, "empire_tooltip_running_claim",
            FormatRunningClaim(runningClaim, regime), "#7EE6A8", true);

        pTooltip.addLineBreak();
        AddTooltipLine(pTooltip, "current_selected_province", tKingdom.GetKingdomName(),
            tKingdom.getColor().color_text, true);
        AddTooltipLine(pTooltip, "empire_tooltip_province_ruler", tKingdom.RulerPerson().Name, "#FE9900", true);
        AddTooltipLine(pTooltip, "empire_tooltip_province_type",
            LM.Get(tKingdom.GetKingdomTypeDisplayKey()), "#8FE7FF", true);
        AddTooltipLine(pTooltip, "empire_tooltip_province_titles",
            GetOwnedTitleNames(tKingdom.RulerPerson()), "#FFD34E", true);
    }

    private static bool TryLoadKingdomBanner(KingdomBanner banner, Kingdom kingdom)
    {
        if (banner == null || kingdom?.data == null) return false;
        try
        {
            banner.load(kingdom);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            kingdom.generateBanner();
            try
            {
                banner.load(kingdom);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                kingdom.data.banner_background_id = 0;
                kingdom.data.banner_icon_id = 0;
                banner.gameObject.SetActive(false);
                return false;
            }
        }
    }

    private static TemporaryFaction GetRunningClaim(Empire empire, Regime regime)
    {
        TemporaryFaction running = empire?.RunningTemporaryFaction;
        if (running?.IsStarted() == true) return running;
        return regime?.GetPlayerFactions()?.Where(faction => faction?.TemporaryFactions != null)
            .SelectMany(faction => faction.TemporaryFactions)
            .FirstOrDefault(claim => claim?.IsStarted() == true);
    }

    private static string FormatRunningClaim(TemporaryFaction claim, Regime regime)
    {
        if (claim == null) return "";
        string claimName = TranslateHelper.GetTemporaryFactionClaimText(claim.type, claim.Empire);
        FixedFaction sponsor = regime?.GetPlayerFactions()?.FirstOrDefault(faction => faction?.GetID() == claim.factionID);
        string sponsorName = sponsor?.Name ?? LM.Get("label_none");
        int progress = claim.progressMax > 0
            ? Mathf.Clamp(Mathf.RoundToInt(claim.progress / claim.progressMax * 100f), 0, 100)
            : 0;
        string progressText = claim.ShowAsPlot ? LM.Get("tf_starting") : progress + "%";
        return string.Format(LM.Get("empire_tooltip_claim_format"), claimName, sponsorName, progressText);
    }

    private static string GetAscensionTitleName(Empire empire, EmpireCore core)
    {
        // 皇帝名下的主头衔按人取(没有实体的皇帝见 TitleHolders)
        KingdomTitle title = empire?.CoreKingdom?.GetMainTitle() ?? empire?.EmperorBody?.GetMainTitle() ??
                             (empire?.CoreKingdom == null || empire.EmperorBody != null ? null : TitleHolders.MainTitle(empire.EmperorPerson));
        if (title == null || title.isRekt())
        {
            title = empire?.CoreKingdom?.capital?.GetTitle();
        }
        if ((title == null || title.isRekt()) && core != null)
        {
            title = EmpireCoreManager.GetColorTitle(core);
        }
        return title?.data?.name;
    }
    public static void showKingdomTitleToolTip(Tooltip pTooltip, string pType, TooltipData pData)
    {
        pTooltip.clear();
        City city = pData.city;
        KingdomTitle title = city?.GetTitle();
        if (title == null || title.isRekt()) return;
        pTooltip.setDescription(LM.Get("kingdom_title_description"), null);
        bool westernTitle = WesternTerms.Western(title);
        string tColorHex = title.getColor().color_text;
        pTooltip.setTitle(title.data.name, westernTitle ? WesternTerms.Key("west_duchy_label", true) : "KingdomTitleWindowTitle", tColorHex);
        int tAge = title.getAge();
        AssetManager.tooltips.setIconValue(pTooltip, "i_age", tAge);
        AssetManager.tooltips.setIconValue(pTooltip, "i_population", title.countPopulation());

        string provinceName = string.IsNullOrWhiteSpace(title.data.province_name)
            ? title.title_capital?.GetCityName()
            : title.data.province_name;
        AddTooltipLine(pTooltip, "province_name", provinceName, "#FFD34E", true);
        string culture = CultureService.GetEffectiveTitleCulture(title);
        string cultureName = CultureService.IsValidCulture(culture)
            ? culture.GetCultureTranslate()
            : LM.Get("label_none");
        AddTooltipLine(pTooltip, "kingdom_title_effective_culture", cultureName, "#74D7FF", true);
        bool globallyLocked = CultureService.IsFixedDeJureCultureEnabled();
        string cultureStatus = globallyLocked
            ? LM.Get("kingdom_title_culture_locked_globally")
            : title.data.culture_locked
                ? LM.Get("kingdom_title_culture_locked")
                : LM.Get("kingdom_title_culture_unlocked");
        AddTooltipLine(pTooltip, "kingdom_title_culture_status", cultureStatus,
            globallyLocked || title.data.culture_locked ? "#FFD34E" : "#AEB6C2", true);
        AddTooltipLine(pTooltip, "kingdom_title_capital", title.title_capital?.GetCityName(), "#CC6CE7", true);
        TitleAffinitySystem.Fresh();
        // 同系里排第几(用户 2026-12-14 转群友看不懂亲疏、重要度的分数)，下面一行一块写各块的名次
        List<KingdomTitle> rank = TitleImportanceSystem.Rank(title);
        AddTooltipLine(pTooltip, "title_importance", (TitleImportanceSystem.IsCentre(title) ? LM.Get("title_centre") + " · " : "") +
            TitleImportanceSystem.PlaceText(rank.Count, rank.IndexOf(title) + 1), "#FFD34E", true);
        foreach (KingdomTitle kin in rank.Where(item => item != title).Take(4))
            pTooltip.addLineText(string.Format(LM.Get("title_affinity_kin_line"), kin.data.name),
                string.Format(LM.Get("title_rank_nth"), rank.IndexOf(kin) + 1), "#E9A85B", false, false, 40);

        List<KingdomTitleHolderRelation> holders = KingdomTitleRelationResolver.ResolveCurrentHolders(title);
        AddTooltipLine(pTooltip, "kingdom_title_administrator",
            FormatAdministrationRulers(KingdomTitleRelationResolver.FindCurrentAdministrations(title)),
            "#76E6C2", true);
        AddTooltipLine(pTooltip, "kingdom_title_landed_holder",
            FormatTitleHolders(holders, false), "#FE9900", true);
        AddTooltipLine(pTooltip, "kingdom_title_unlanded_holder",
            FormatTitleHolders(holders, true), "#8FE7FF", true);

        if (title.isBeenControlled())
        {
            Kingdom controller = title.control_kingdom;
            AddTooltipLine(pTooltip, "kingdom_title_controller",
                controller?.GetKingdomFullName(), "#CC6CE7", true);
            AddTooltipLine(pTooltip, "title_been_controlled_year",
                $"{title.GetTitleBeenControlledYear()}{LM.Get("Year")}", tColorHex, true);
        }
    }

    private static string FormatAdministrationRulers(IEnumerable<Kingdom> administrations)
    {
        return JoinTooltipValues(administrations?
            .Where(kingdom => kingdom != null && !kingdom.isRekt())
            .Select(kingdom => kingdom.RulerPerson().Name));
    }

    private static string FormatTitleHolders(IEnumerable<KingdomTitleHolderRelation> holders, bool unlanded)
    {
        return JoinTooltipValues(holders?
            .Where(relation => relation != null && relation.Unlanded == unlanded &&
                               relation.Holder != null && !relation.Holder.isRekt())
            .Select(relation =>
            {
                string holderName = relation.Holder.getName();
                string empireName = relation.Empire?.GetEmpireName();
                return string.IsNullOrWhiteSpace(empireName) ? holderName : $"{empireName} · {holderName}";
            }));
    }

    private static string JoinTooltipValues(IEnumerable<string> values)
    {
        List<string> names = values?.Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct().ToList() ?? new List<string>();
        const int visibleCount = 4;
        string result = string.Join(" / ", names.Take(visibleCount));
        return names.Count > visibleCount ? result + $" ... (+{names.Count - visibleCount})" : result;
    }

    public static void showEmpireCoreToolTip(Tooltip pTooltip, string pType, TooltipData pData)
    {
        pTooltip.clear();
        City city = pData.city;
        EmpireCore core = city?.GetEmpireCore();
        if (core == null) return;

        City repCity = EmpireCoreManager.GetHomeCity(core) ?? city;
        Kingdom repKingdom = repCity?.kingdom;
        string colorText = repKingdom?.getColor().color_text ?? "#FFFFFF";
        bool westernCore = WesternTerms.Western(core);
        pTooltip.setDescription(WesternTerms.Get("empire_core_description", westernCore), null);
        pTooltip.setTitle(EmpireCoreManager.GetStatusDisplayName(core), WesternTerms.Key("EmpireCoreWindowTitle", westernCore), colorText);
        AssetManager.tooltips.setIconValue(pTooltip, "i_age", Date.getYearsSince(core.create_timestamp));
        AssetManager.tooltips.setIconValue(pTooltip, "i_population", EmpireCoreManager.GetCities(core).Sum(c => c?.CountLivingPopulation() ?? 0));
        AssetManager.tooltips.setIconValue(pTooltip, "i_army", EmpireCoreManager.GetCities(core).Sum(c => c?.CountLivingWarriors() ?? 0));

        string createTime = $"{Date.getDate(core.create_timestamp)}";
        pTooltip.addLineText("empire_core_created_time", createTime, colorText, false, true, 21);
        string foundingEmpire = EmpireCoreManager.GetFoundingEmpireName(core);
        if (!string.IsNullOrWhiteSpace(foundingEmpire))
        {
            pTooltip.addLineText("empire_core_founding_empire", foundingEmpire, colorText, false, true, 21);
        }
        pTooltip.addLineText("empire_core_titles_count", EmpireCoreManager.GetTitles(core).Count.ToString(), colorText, false, true, 21);
        pTooltip.addLineText("empire_core_cities_count", EmpireCoreManager.GetCities(core).Count.ToString(), colorText, false, true, 21);
        Empire legitimate = EmpireCoreManager.GetLegitimateEmpire(core);
        if (legitimate != null)
            pTooltip.addLineText("empire_core_legitimate_empire", legitimate.GetEmpireFullName(), "#FF6666", false, true, 21);

        List<string> empires = EmpireCoreManager.GetCurrentEmpireNames(core);
        if (empires.Count > 0)
        {
            pTooltip.addLineText("empire_core_current_empires", string.Join(" / ", empires), colorText, false, true, 21);
        }
        // 封地(西方伯爵领、周制采邑，见 WesternTitles)：领主、旧领主宣称
        if (WesternTitles.KindOf(city) is var fiefKind && fiefKind != WesternTitles.FiefKind.None)
        {
            string fiefPrefix = fiefKind == WesternTitles.FiefKind.Caiyi ? "fief_tip_caiyi" : "fief_tip_county";
            Kingdom fiefLord = WesternTitles.LordOf(city);
            if (fiefLord != null)
                pTooltip.addLineText(fiefPrefix + "_lord", fiefLord.GetKingdomName(), "#F2EEE2", false, true, 21);
            float claimLeft = WesternTitles.ClaimYearsLeft(city);
            if (claimLeft >= 0f && fiefLord != null)
                pTooltip.addLineText(fiefPrefix + "_claim", string.Format(LM.Get("fief_tip_claim_value"), fiefLord.GetKingdomName(), (int)Math.Ceiling(claimLeft)),
                    "#E9A85B", false, true, 21);
        }
        // 食邑：封在这座城的侯、王(见 CityPeerageSystem)
        if (CityPeerageSystem.Of(city) is { } peerage)
            pTooltip.addLineText("city_peerage_tip", $"{CityPeerageSystem.Name(peerage, city)} {peerage.holder_name}", "#FFBF33", false, true, 21);
        // 兼属：这座城兼属的王国法理、另算进的帝国法理与天下(见 DeJureShareSystem)
        List<KingdomTitle> sharedTitles = DeJureShareSystem.SharedTitles(city);
        if (sharedTitles.Count > 0)
            pTooltip.addLineText(WesternTerms.Key("dejure_share_titles", WesternTerms.Western(city)), string.Join(" / ", sharedTitles.Select(title => title.data.name)),
                "#E9A85B", false, true, 21);
        List<EmpireCore> sharedCores = DeJureShareSystem.CoresOf(city).Where(other => other != core).ToList();
        if (sharedCores.Count > 0)
            pTooltip.addLineText(WesternTerms.Key("dejure_share_cores", WesternTerms.Western(city)),
                string.Join(" / ", sharedCores.Select(EmpireCoreManager.GetStatusDisplayName)), "#E9A85B", false, true, 21);
        List<EmpireCore> leads = DeJureShareSystem.LeadsOf(city);
        if (leads.Count > 1)
            pTooltip.addLineText("dejure_share_tianxia", string.Join(" / ", leads.Skip(1).Select(TianxiaSystem.Name)),
                "#E9A85B", false, true, 21);
    }
    private static void showOfficer(Tooltip pTooltip, string pType, TooltipData pData)
    {
        ShowActor("actor_officer", pTooltip, pData);
        AddActorIdeology(pTooltip, pData?.actor);
    }

    private static void showEmperor(Tooltip pTooltip, string pType, TooltipData pData)
    {
        ShowActor("actor_emperor", pTooltip, pData);
        AddActorIdeology(pTooltip, pData?.actor);
    }

    private static void AddActorIdeology(Tooltip tooltip, Actor actor)
    {
        if (tooltip == null || actor == null || actor.isRekt()) return;
        tooltip.addLineText("ideology_population_title",
            PartySystem.GetIdeologyName(IdeologyPopulationSystem.Get(actor)), "#7FD8EA");
        tooltip.addLineText("ideology_social_class_title",
            LM.Get($"class_{actor.GetOrCreate().socialClass}"), "#E0C783");
    }

    // 文化图层悬停某城市时显示：该城市自己的文化影响力前三（不要求它是所属文化的
    // “代表城市”），跟原来铭牌库里 showCultureShareDetailForCity 展示的信息完全
    // 一样，只是从伪造的透明铭牌换成了真正的 Tooltip.show 悬停提示框。
    private static void showCultureShareTooltip(Tooltip pTooltip, string pType, TooltipData pData)
    {
        City city = pData.city;
        if (city == null || city.isRekt()) return;

        Dictionary<string, float> shares = CultureService.GetCityCultureShares(city);
        string dominantCulture = CultureService.GetMainCulture(city);
        List<KeyValuePair<string, float>> topShares = shares
            .Where(pair => CultureService.IsValidCulture(pair.Key) && pair.Value > 0.05f)
            .OrderByDescending(pair => pair.Value)
            .Take(3)
            .ToList();

        pTooltip.clear();
        pTooltip.setTitle(city.GetCityFullName(), "empirecraft_culture_share_tooltip", "#FFFFFF");
        if (topShares.Count == 0) return;

        if (CultureService.IsValidCulture(dominantCulture))
            pTooltip.addLineText("city_official_culture", dominantCulture.GetCultureTranslate(), "#FFD91A");

        Dictionary<PartyIdeology, int> ideologies = IdeologyPopulationSystem.GetCityCounts(city);
        if (ideologies.Count > 0)
        {
            KeyValuePair<PartyIdeology, int> dominant = ideologies.OrderByDescending(pair => pair.Value).First();
            pTooltip.addLineText("ideology_population_title",
                $"{PartySystem.GetIdeologyName(dominant.Key)} {100f * dominant.Value / ideologies.Values.Sum():0.#}%",
                "#7FD8EA");
        }

        foreach (KeyValuePair<string, float> pair in topShares)
        {
            bool isDominant = string.Equals(pair.Key, dominantCulture, StringComparison.Ordinal);
            string lineColor = isDominant ? "#FFD91A" : null;
            pTooltip.addLineText(pair.Key.GetCultureTranslate(), $"{pair.Value:0.#}%", lineColor,
                pPercent: false, pLocalize: false);
        }

        string occupationCulture = CultureService.GetOccupationCultureTarget(city);
        if (CultureService.IsValidCulture(occupationCulture))
        {
            string status = string.Format(LM.Get("city_occupation_culture_pressure_value"),
                occupationCulture.GetCultureTranslate(), CultureService.GetCultureShare(city, occupationCulture));
            pTooltip.addLineText("city_occupation_culture_pressure", status, "#FFB84D");
        }

        if (CultureService.FindCultureRestorationCandidate(city, city.kingdom, out string restorationCulture))
            pTooltip.addLineText("city_culture_restoration_available",
                restorationCulture.GetCultureTranslate(), "#65E572");

        if (CultureService.IsCityMainCultureLocked(city))
        {
            string deJureCulture = CultureService.GetEffectiveTitleCulture(city.GetTitle());
            string status = CultureService.IsValidCulture(deJureCulture)
                ? deJureCulture.GetCultureTranslate()
                : LM.Get("label_none");
            pTooltip.addLineText("city_culture_shift_locked", status, "#9FB7D9");
        }

        string candidate = CultureService.UpdateCityCultureShiftCandidate(city);
        if (CultureService.IsValidCulture(candidate))
        {
            int stableYears = CultureService.GetCityCultureShiftStableYears(city);
            int requiredYears = CultureShareRules.CityCultureShiftStableYears;
            string progress = string.Format(LM.Get("city_culture_shift_candidate_progress"),
                candidate.GetCultureTranslate(), Math.Min(stableYears, requiredYears), requiredYears);
            string color = stableYears >= requiredYears ? "#65E572" : "#FFD34E";
            pTooltip.addLineText("city_culture_shift_candidate", progress, color);
        }

        string assimilationTarget = CultureService.GetCulturalAssimilationTarget(city);
        string assimilationPhase = CultureService.GetCulturalAssimilationPhase(city);
        if (CultureService.IsValidCulture(assimilationTarget) && !string.IsNullOrWhiteSpace(assimilationPhase))
        {
            string progress = string.Format(LM.Get("cultural_assimilation_campaign_progress"),
                assimilationTarget.GetCultureTranslate(),
                CultureService.GetCultureShare(city, assimilationTarget),
                LM.Get(assimilationPhase));
            string color = assimilationPhase == "cultural_assimilation_phase_consolidation"
                ? "#65E572"
                : "#FFB84D";
            pTooltip.addLineText("cultural_assimilation_campaign", progress, color);
        }
    }

    // 理念图层悬停提示，随图层三档切换：
    //   0 理念区块 → 这片理念区的总览：规模、信众，以及是被哪些名著/执政党推动还是自然发展起来的
    //   1 城市边界 → 这座城的理念占比
    //   2 执政理念 → 这个国家的执政党与民间支持度
    private static void showIdeologyShareTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        City city = data?.city;
        if (city == null || city.isRekt()) return;
        tooltip.clear();
        switch (EmpireCraftMetaTypeLibrary.ideology?.getZoneOptionState() ?? 1)
        {
            case 0: ShowIdeologyRegionTooltip(tooltip, city); break;
            case 2: ShowRulingIdeologyTooltip(tooltip, city); break;
            default: ShowCityIdeologyShares(tooltip, city); break;
        }
    }

    private static string IdeologyHex(PartyIdeology ideology)
    {
        ColorAsset color = EmpireCraftNamePlateLibrary.GetIdeologyColorAsset(ideology);
        return color == null ? "#7FD8EA" : "#" + ColorUtility.ToHtmlStringRGB(color.getColorBanner());
    }

    private static void ShowCityIdeologyShares(Tooltip tooltip, City city)
    {
        Dictionary<PartyIdeology, int> counts = IdeologyPopulationSystem.GetCityCounts(city);
        int total = counts.Values.Sum();
        tooltip.setTitle(city.GetCityFullName(), "ideology_population_title", "#FFFFFF");
        foreach (KeyValuePair<PartyIdeology, int> pair in counts.OrderByDescending(pair => pair.Value).Take(6))
            tooltip.addLineText(PartySystem.GetIdeologyName(pair.Key),
                total == 0 ? "0%" : $"{100f * pair.Value / total:0.#}% ({pair.Value})",
                IdeologyHex(pair.Key), pPercent: false, pLocalize: false);
        List<LandmarkBookSystem.CityIdeologyBook> books = LandmarkBookSystem.GetCityIdeologyBooks(city);
        if (books.Count > 0)
            tooltip.addBottomDescription(string.Format(LM.Get("ideology_window_city_books"),
                string.Join(LM.Get("list_separator"), books.Select(book => book.Ideology).Distinct().Select(PartySystem.GetIdeologyName))));
    }

    private sealed class IdeologyRegionSummary
    {
        public PartyIdeology Ideology;
        public HashSet<City> Cities = new();
        public int Believers;
        public int Population;
        public List<(City city, LandmarkBookSystem.CityIdeologyBook book)> Books = new();
        public List<Kingdom> RulingKingdoms = new();
        public float BuiltAt;
    }

    private static IdeologyRegionSummary _regionCache;

    // 从悬停城市出发，沿相邻城市连出同一主理念的整片区域(跟区块图层的画法一致)；
    // 提示每帧都会重建，结果缓存 1 秒
    private static IdeologyRegionSummary GetIdeologyRegion(City start)
    {
        PartyIdeology ideology = LayerCityCache.Ideology(start);
        if (_regionCache != null && _regionCache.Ideology == ideology && _regionCache.Cities.Contains(start) &&
            Time.unscaledTime - _regionCache.BuiltAt < 1f) return _regionCache;
        var summary = new IdeologyRegionSummary { Ideology = ideology, BuiltAt = Time.unscaledTime };
        var queue = new Queue<City>();
        queue.Enqueue(start);
        summary.Cities.Add(start);
        while (queue.Count > 0)
        {
            City city = queue.Dequeue();
            foreach (City neighbour in city.neighbours_cities ?? Enumerable.Empty<City>())
            {
                // 城里有人按人口认(纯净地图下多数城没有实体，见 CityLeaderChecks.Peopled)
                if (neighbour == null || neighbour.isRekt() || !CityLeaderChecks.Peopled(neighbour) ||
                    summary.Cities.Contains(neighbour) || LayerCityCache.Ideology(neighbour) != ideology) continue;
                summary.Cities.Add(neighbour);
                queue.Enqueue(neighbour);
            }
        }
        var kingdoms = new HashSet<Kingdom>();
        foreach (City city in summary.Cities)
        {
            Dictionary<PartyIdeology, int> counts = IdeologyPopulationSystem.GetCityCounts(city);
            summary.Population += counts.Values.Sum();
            summary.Believers += counts.TryGetValue(ideology, out int believers) ? believers : 0;
            foreach (LandmarkBookSystem.CityIdeologyBook book in LandmarkBookSystem.GetCityIdeologyBooks(city))
                if (book.Ideology == ideology) summary.Books.Add((city, book));
            if (city.kingdom != null && !city.kingdom.isRekt() && kingdoms.Add(city.kingdom) &&
                EmpireCraftNamePlateLibrary.TryGetRulingIdeology(city.kingdom, out PartyIdeology ruling) &&
                ruling == ideology)
                summary.RulingKingdoms.Add(city.kingdom);
        }
        _regionCache = summary;
        return summary;
    }

    private static void ShowIdeologyRegionTooltip(Tooltip tooltip, City city)
    {
        IdeologyRegionSummary region = GetIdeologyRegion(city);
        string hex = IdeologyHex(region.Ideology);
        tooltip.setTitle(PartySystem.GetIdeologyName(region.Ideology), "ideology_tooltip_region", hex);
        tooltip.addLineIntText("ideology_tooltip_region_cities", region.Cities.Count);
        tooltip.addLineText("ideology_tooltip_region_believers",
            $"{region.Believers}/{region.Population} " +
            $"({(region.Population == 0 ? 0f : 100f * region.Believers / region.Population):0.#}%)", hex);

        // 推动力量：名著(附发酵程度与社会条件) → 执政党 → 都没有则是自然发展
        foreach (var (bookCity, book) in region.Books.OrderByDescending(pair => pair.book.Strength).Take(3))
        {
            string state = book.SocietyReady
                ? book.Maturity >= 0.999f ? LM.Get("ideology_tooltip_book_flourishing")
                  : string.Format(LM.Get("ideology_tooltip_book_maturing"), $"{book.Maturity * 100f:0}%")
                : LM.Get("ideology_tooltip_book_unripe");
            tooltip.addLineText("ideology_tooltip_driver_book",
                $"《{book.Book.name}》· {bookCity.name} · {state}", book.SocietyReady ? "#FFD34E" : "#9FB7D9");
        }
        if (region.Books.Count > 3)
            tooltip.addLineText("ideology_tooltip_driver_book",
                string.Format(LM.Get("ideology_tooltip_more_books"), region.Books.Count - 3), "#9FB7D9");
        if (region.RulingKingdoms.Count > 0)
            tooltip.addLineText("ideology_tooltip_driver_state",
                string.Join(LM.Get("list_separator"), region.RulingKingdoms.Take(3).Select(kingdom => kingdom.name)) +
                (region.RulingKingdoms.Count > 3 ? "…" : ""), "#65E572");
        if (region.Books.Count == 0 && region.RulingKingdoms.Count == 0)
            tooltip.addBottomDescription(LM.Get("ideology_tooltip_natural"));
    }

    private static void ShowRulingIdeologyTooltip(Tooltip tooltip, City city)
    {
        Kingdom kingdom = city.kingdom;
        if (kingdom == null || kingdom.isRekt())
        {
            ShowCityIdeologyShares(tooltip, city);
            return;
        }
        tooltip.setTitle(kingdom.name, "ideology_tooltip_ruling", "#FFFFFF");
        if (!EmpireCraftNamePlateLibrary.TryGetRulingIdeology(kingdom, out PartyIdeology ruling))
        {
            tooltip.addBottomDescription(LM.Get("ideology_tooltip_no_party_politics"));
            return;
        }
        FixedFaction party = PartySystem.GetGovernmentParty(kingdom.GetEmpire());
        tooltip.addLineText("republic_ruling_party",
            $"{party?.Name} ({PartySystem.GetIdeologyName(ruling)})", IdeologyHex(ruling));
        tooltip.addLineText("ideology_tooltip_ruling_support",
            $"{IdeologyPopulationSystem.GetKingdomShare(kingdom, ruling) * 100f:0.#}%", IdeologyHex(ruling));
    }

    private static void showEmpireCraftActor(Tooltip pTooltip, string pType, TooltipData pData)
    {
        Actor actor = pData.actor;
        long actorId = actor?.id ?? -1L;
        if (actorId <= 0) long.TryParse(pData.tip_name, out actorId);
        long identityId = -1L;
        long.TryParse(pData.tip_description, out identityId);
        PersonalClanIdentity identity = SpecificClanManager.getPerson(identityId) ??
            FindIdentityByActorId(actorId) ?? actor?.GetPersonalIdentity();
        if (actor == null && identity == null) return;

        pTooltip.clear();
        string actorName = actor?.getName() ?? identity?.name ?? LM.Get("empirecraft_actor_unknown");
        string color = actor?.kingdom?.getColor().color_text ?? identity?._specificClan?.color ?? "#FFFFFF";
        pTooltip.setTitle(actorName, "empirecraft_actor_tooltip", color);
        pTooltip.setDescription(LM.Get(actor != null ? "empirecraft_actor_live_description" :
            "empirecraft_actor_history_description"), null);

        AddTooltipLine(pTooltip, "empirecraft_actor_full_name", actorName, color);
        AddTooltipLine(pTooltip, "empirecraft_actor_age", GetActorAge(actor, identity), "#FFD34E", true);
        AddTooltipLine(pTooltip, "empirecraft_actor_gender", GetActorGender(actor, identity), "#FF9CB9", true);
        PersonView view = actor != null ? PersonView.Of(actor) : PersonView.Of(identity);
        if (view.Alive) AddTooltipLine(pTooltip, "empirecraft_actor_renown", view.Renown.ToString(), "#FFD34E", true);
        AddTooltipLine(pTooltip, "empirecraft_actor_realm", GetRealmName(actor, identity), "#8FE7FF");
        AddTooltipLine(pTooltip, "empirecraft_actor_titles", GetOwnedTitleNames(actor, identity), "#FFD34E", true);
        AddTooltipLine(pTooltip, "empirecraft_actor_office", GetFullOfficeName(actor, identity), "#76E6C2");
        AddTooltipLine(pTooltip, "empirecraft_actor_peerage", GetPeerageName(actor, identity), "#FFB45C");
        AddTooltipLine(pTooltip, "empirecraft_actor_posthumous", identity?.posthumous_name, "#E6C27A");
        AddTooltipLine(pTooltip, "empirecraft_actor_faction", actor?.GetFaction()?.Name ?? identity?.factionName, "#E78BFF");
        if (actor != null) AddActorIdeology(pTooltip, actor);

        pTooltip.addLineBreak();
        // 宗族与氏族合为一行"姓氏"：华夏合一前"姬姓·鲁氏"，合一后"鲁氏(出自姬姓)"(见 SpecificClan.SurnameLine)
        SpecificClan ownClan = actor?.GetSpecificClan() ?? identity?._specificClan;
        AddTooltipLine(pTooltip, "empirecraft_actor_surname", ownClan != null ? ownClan.SurnameLine()
            : actor?.hasClan() == true ? actor.clan.data.name : identity?.clanName, "#5CFFAF");
        AddTooltipLine(pTooltip, "empirecraft_actor_family",
            actor?.hasFamily() == true ? actor.family.data.name : identity?.familyName, "#8CE1FF");
        AddTooltipLine(pTooltip, "empirecraft_actor_parents", GetParentNames(identity), "#F1F1F1");
        AddTooltipLine(pTooltip, "empirecraft_actor_spouse", GetSpouseName(identity), "#FF9CB9");
#if !EC_SERVER
        // 底下一行特质格(没有实体的照人物表记的特质，见 TraitTooltipRow)
        EmpireCraft.Scripts.UI.Components.TraitTooltipRow.Show(pTooltip, view.Exists ? view.Traits() : null);
#endif
    }

    private static PersonalClanIdentity FindIdentityByActorId(long actorId)
    {
        if (actorId <= 0) return null;
        if (SpecificClanManager._actorToPersonLookup.TryGetValue(actorId, out PersonalClanIdentity identity))
            return identity;
        return SpecificClanManager._globalPersonLookup.Values.FirstOrDefault(person => person?.actor_id == actorId);
    }

    private static string GetActorAge(Actor actor, PersonalClanIdentity identity)
    {
        int age = actor != null ? actor.getAge() : identity?.age ?? -1;
        return age >= 0 ? age.ToString() : "";
    }

    private static string GetActorGender(Actor actor, PersonalClanIdentity identity)
    {
        ActorSex sex = actor != null ? actor.data.sex : identity?.sex ?? ActorSex.None;
        return sex switch
        {
            ActorSex.Male => LM.Get("empirecraft_actor_gender_male"),
            ActorSex.Female => LM.Get("empirecraft_actor_gender_female"),
            _ => LM.Get("empirecraft_actor_gender_unknown")
        };
    }

    // 原版提示框用两个独立文本列，右列不按左列宽度换行。明细必须逐项使用同一行的名称和数值。
    private static void AddStabilityTooltip(Tooltip tooltip, Kingdom kingdom)
    {
        if (kingdom.hasCapital() && TreasurySystem.Enabled(kingdom.capital))
        {
            float stability = CityStabilitySystem.Effective(kingdom.capital);
            AddTooltipLine(tooltip, "city_stability", $"{stability:0}/100", stability < 40f ? "#FF6666" : "#65D66E");
            AddTooltipLine(tooltip, "city_garrison", CityStabilitySystem.GarrisonText(kingdom.capital), "#B8C6CC");
        }
        int grace = RebellionSystem.GraceYearsRemaining(kingdom);
        if (grace > 0) AddTooltipLine(tooltip, "rebellion_grace_remaining", grace.ToString(), "#65D66E");
        var cause = kingdom.GetOrCreate().last_rebellion_cause;
        if (cause == null) return;
        AddTooltipLine(tooltip, "rebellion_last_reason", LM.Get(cause.reason_key), "#E9A85B");
        if (cause.legitimacy >= 0) AddTooltipLine(tooltip, "rebellion_original_legitimacy", cause.legitimacy.ToString(), "#B8C6CC");
        if (cause.loyalty.HasValue) AddTooltipLine(tooltip, "rebellion_original_loyalty", cause.loyalty.Value.ToString(), "#B8C6CC");
        if (cause.stability.HasValue) AddTooltipLine(tooltip, "rebellion_original_stability", $"{cause.stability:0}", "#B8C6CC");
        foreach (string line in RebellionSystem.DetailLines(cause.detail))
            tooltip.addLineText(line, "", "#B8C6CC", pLocalize: false);
    }

    private static void AddTooltipSources(Tooltip tooltip, IEnumerable<(string key, int value)> sources,
        string color, bool signed = false)
    {
        foreach (var item in sources)
            AddTooltipLine(tooltip, item.key, (signed && item.value > 0 ? "+" : "") + item.value, color);
    }

    private static void AddTooltipLine(Tooltip tooltip, string key, string value, string color, bool showNone = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (!showNone) return;
            value = LM.Get("label_none");
        }
        tooltip.addLineText(key, value, color, false, true, 21);
    }

    private static string GetRealmName(Actor actor, PersonalClanIdentity identity)
    {
        Empire empire = actor?.GetEmpire();
        if (empire != null && !empire.isRekt()) return empire.GetEmpireFullName();
        return actor?.kingdom?.GetKingdomName() ?? identity?.kingdomName;
    }

    // 君主名下的头衔按人取(没有实体的君主也有头衔，见 TitleHolders)
    private static string GetOwnedTitleNames(PersonView person)
    {
        if (person.Body != null) return GetOwnedTitleNames(person.Body, person.Identity);
        if (!person.Alive) return "";
        List<string> names = (TitleHolders.Titles(person) ?? new List<long>())
            .Select(titleId => ModClass.KINGDOM_TITLE_MANAGER.get(titleId)?.data?.name)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToList();
        if (names.Count == 0) return GetOwnedTitleNames(null, person.Identity);
        const int visibleCount = 6;
        string result = string.Join(" / ", names.Take(visibleCount));
        return names.Count > visibleCount ? result + $" ... (+{names.Count - visibleCount})" : result;
    }

    private static string GetOwnedTitleNames(Actor actor, PersonalClanIdentity identity)
    {
        List<string> names = actor == null
            ? identity?.ownedTitleNames?.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToList()
            : (actor.GetOwnedTitle() ?? new List<long>())
                .Select(titleId => ModClass.KINGDOM_TITLE_MANAGER.get(titleId)?.data?.name)
                .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToList();
        if (names == null || names.Count == 0) return "";
        const int visibleCount = 6;
        string result = string.Join(" / ", names.Take(visibleCount));
        return names.Count > visibleCount ? result + $" ... (+{names.Count - visibleCount})" : result;
    }

    private static string GetFullOfficeName(Actor actor, PersonalClanIdentity identity)
    {
        OfficeObject office = actor?.GetOffice();
        if (office != null)
        {
            string fullName = office.GetName(office.meta_object);
            if (!string.IsNullOrWhiteSpace(fullName)) return fullName;
            return office.GetOfficeName(office.meta_object);
        }
        return !string.IsNullOrWhiteSpace(identity?.fullOfficeName) ? identity.fullOfficeName : identity?.officeName;
    }

    private static string GetPeerageName(Actor actor, PersonalClanIdentity identity)
    {
        if (actor != null)
        {
            string peerage = actor.GetPeerageDisplayName();
            if (!string.IsNullOrWhiteSpace(peerage)) return peerage;
        }
        // 没有实体的藩国君主
        else if (VassalCourt.RulerPeerage(PersonView.Of(identity)) is { } vassal) return vassal;
        string house = EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.NameOf(identity);
        if (house.Length > 0) return house;
        // 没有爵位的：公主写封号，太子、世子、皇子等写名分(见 RoyalStyle)
        string princess = EmpireCraft.Scripts.GeneralSystems.RoyalStyle.PrincessTitle(identity);
        if (princess.Length > 0) return princess;
        string style = EmpireCraft.Scripts.GeneralSystems.RoyalStyle.Of(identity);
        if (style.Length > 0) return style;
        if (string.IsNullOrWhiteSpace(identity?.PeeragesLevel)) return "";
        return TranslateHelper.PeerageName(identity.PeeragesLevel);
    }

    private static string GetParentNames(PersonalClanIdentity identity)
    {
        if (identity == null) return "";
        string father = SpecificClanManager.getPerson(identity.father)?.name;
        string mother = SpecificClanManager.getPerson(identity.mother)?.name;
        if (string.IsNullOrWhiteSpace(father) && string.IsNullOrWhiteSpace(mother)) return "";
        return $"{LM.Get("empirecraft_actor_father")}: {father ?? LM.Get("label_none")} / " +
               $"{LM.Get("empirecraft_actor_mother")}: {mother ?? LM.Get("label_none")}";
    }

    private static string GetSpouseName(PersonalClanIdentity identity)
    {
        if (identity?.hasLover() != true) return "";
        return SpecificClanManager.getPerson(identity.lover.identity)?.name;
    }
}
