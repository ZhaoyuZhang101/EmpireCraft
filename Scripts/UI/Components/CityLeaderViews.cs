using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Windows;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 城主按人显示(2026-12-02 朝堂人物纯数据化第 7 期第 4 步，见 CityLeaders)：纯净地图下城主多是没有实体的纯数据人，原版 City.leader 留空，
// 原版界面一律当"没有城主"——城市窗口的城主那一行写"???"，城主头像块、城市列表里的头像都藏起来。这里照原版的样子补上：
//   · 城主那一行：名字、岁数(同原版人物那一行)，悬停是人物提示框，点开本人概览；
//   · 城主头像块、城市列表的头像：原版那张人物卡、那个头像框照画，头像按人物表记的长相(PersonAvatar)，挂城主底；
//     名字、岁数、性别、种族照人物视图，纯数据人没有的几样(血量、等级、战绩)藏起来；"定位"跳到他所在的城。
// 点人的规矩同模组别处(见 UIHelper.CreateAvatarView)：有实体开原版人物窗口，没有实体开宗族窗的本人概览。
// 有实体的城主(有小人的模式、古战的城、还没转换的旧档)照原版画
public class CityLeaderViews : GamePatch
{
    public ModDeclare declare { get; set; }

    // 原版头像框、人物卡、城主头像块里画着的纯数据人；框、卡被原版拿去画别人时作废(见 BeforeAvatarShow、BeforeCardShow)
    private sealed class Shown
    {
        public long Id = -1L, Identity = -1L;
        public City City;
        // 人物卡上为纯数据人藏起来的部件，原版再画人时放回
        public List<GameObject> Hidden;
    }

    private static readonly ConditionalWeakTable<UiUnitAvatarElement, Shown> Avatars = new();
    private static readonly ConditionalWeakTable<PrefabUnitElement, Shown> Cards = new();
    private static readonly ConditionalWeakTable<CityLeaderElement, Shown> Blocks = new();
    private static bool _warned;

    public void Initialize()
    {
        var harmony = new Harmony(nameof(CityLeaderViews));
        Patch(harmony, typeof(CityListElement), "show", new[] { typeof(City) }, postfix: nameof(AfterCityListShow));
        Patch(harmony, typeof(CityLeaderElement), "showContent", Type.EmptyTypes, prefix: nameof(BeforeLeaderContent));
        Patch(harmony, typeof(CityLeaderElement), "clear", Type.EmptyTypes, postfix: nameof(AfterLeaderClear));
        Patch(harmony, typeof(CityLeaderElement), "checkRefreshWindow", Type.EmptyTypes, postfix: nameof(AfterLeaderRefreshCheck));
        Patch(harmony, typeof(UiUnitAvatarElement), "show", new[] { typeof(Actor) }, prefix: nameof(BeforeAvatarShow));
        Patch(harmony, typeof(UiUnitAvatarElement), "showThisActor", Type.EmptyTypes, prefix: nameof(BeforeAvatarClick));
        Patch(harmony, typeof(UiUnitAvatarElement), "tooltipActionActor", Type.EmptyTypes, prefix: nameof(BeforeAvatarTooltip));
        Patch(harmony, typeof(UiUnitAvatarElement), "getName", Type.EmptyTypes, prefix: nameof(BeforeAvatarName));
        Patch(harmony, typeof(PrefabUnitElement), "show", new[] { typeof(Actor) }, prefix: nameof(BeforeCardShow));
        Patch(harmony, typeof(PrefabUnitElement), "clickInspect", Type.EmptyTypes, prefix: nameof(BeforeCardInspect));
        Patch(harmony, typeof(PrefabUnitElement), "clickLocate", Type.EmptyTypes, prefix: nameof(BeforeCardLocate));
        Patch(harmony, typeof(PrefabUnitElement), "tooltipAction", Type.EmptyTypes, prefix: nameof(BeforeCardTooltip));
    }

    private static void Patch(Harmony harmony, Type type, string name, Type[] parameters, string prefix = null, string postfix = null)
    {
        try
        {
            MethodInfo target = AccessTools.Method(type, name, parameters);
            if (target == null)
            {
                LogService.LogWarning($"[EmpireCraft] 城主按人显示：找不到 {type.Name}.{name}，这一处照原版");
                return;
            }
            harmony.Patch(target, prefix: prefix == null ? null : new HarmonyMethod(typeof(CityLeaderViews), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(CityLeaderViews), postfix));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 城主按人显示：{type.Name}.{name} 没挂上，这一处照原版: {exception.Message}");
        }
    }

    private static void Warn(string where, Exception exception)
    {
        if (_warned) return;
        _warned = true;
        LogService.LogWarning($"[EmpireCraft] 城主按人显示({where})出错，照原版藏起来(本局只记一次): {exception}");
    }

    #region 城市窗口：城主那一行

    // 城市窗口里城主那一行(见 CityWindowPatch.showStatsRows)：有实体的照原版那一行(点开人物窗口)；纯数据的照原版人物那一行的样子
    // 写名字和岁数，悬停人物提示框，点开本人概览；没有城主照原版写"???"
    public static void LeaderRow(CityWindow window, City city)
    {
        PersonView leader = city.LeaderPerson();
        if (leader.Body != null || !leader.Exists)
        {
            window.tryToShowActor("village_statistics_leader", pObject: leader.Body, pIconPath: "iconLeaders");
            return;
        }
        string color = city.kingdom?.getColor()?.color_text;
        KeyValueField row = window.showStatRow("village_statistics_leader",
            leader.Name + Toolbox.coloredGreyPart(Math.Max(0, leader.Age), color, pUnit: true), color, pColorText: true,
            pIconPath: "iconLeaders");
        if (row == null) return;
        long id = leader.Id, identity = leader.Identity?.id ?? -1L;
        // 原版每次 setMetaForTooltip、行隐藏时都清掉这两样，复用的行不会串
        row.on_hover_value = () => Tip(row, id, identity);
        row.on_click_value = () => Open(id, identity);
    }

    #endregion

    #region 城市窗口：城主头像块

    // 原版只在"有原版城主"时显示：纯数据城主(与为办事刚落成、不设原版城主的人)照原版那张人物卡画
    public static bool BeforeLeaderContent(CityLeaderElement __instance, ref IEnumerator __result)
    {
        City city = __instance.city;
        if (city?.data == null || city.isRekt() || city.leader != null) return true;
        PersonView leader = city.LeaderPerson();
        if (!leader.Exists) return true;
        try
        {
            __instance._title_element.SetActive(true);
            __instance._ruler_element.gameObject.SetActive(true);
            if (leader.Body != null)
            {
                __instance.track_objects.Add(leader.Body);
                __instance._ruler_element.show(leader.Body);
                LeaderFrame(__instance._ruler_element.avatarElement);
            }
            else ShowCard(__instance._ruler_element, leader, city);
            Shown shown = Blocks.GetOrCreateValue(__instance);
            shown.Id = leader.Id;
            shown.City = city;
        }
        catch (Exception exception)
        {
            Warn("城主头像块", exception);
            __instance._title_element.SetActive(false);
            __instance._ruler_element.gameObject.SetActive(false);
            Blocks.Remove(__instance);
        }
        __result = Nothing();
        return false;
    }

    private static IEnumerator Nothing()
    {
        yield break;
    }

    public static void AfterLeaderClear(CityLeaderElement __instance) => Blocks.Remove(__instance);

    // 原版见"头像块开着、城里没有原版城主"就重画窗口：纯数据城主本来就不设原版城主，同一个人还在任就不重画；
    // 城没了、换了城主、实体死了照旧重画
    public static void AfterLeaderRefreshCheck(CityLeaderElement __instance, ref bool __result)
    {
        if (!__result || !Blocks.TryGetValue(__instance, out Shown shown)) return;
        City city = __instance.city;
        if (city?.data == null || city.isRekt() || city.leader != null) return;
        foreach (NanoObject tracked in __instance.track_objects)
            if (tracked.isRekt()) return;
        __result = city.LeaderPerson().Id != shown.Id;
    }

    // 纯数据人画在原版人物卡上：名字(国色)、头像、岁数、性别、种族；没有的血量、等级、战绩藏起来。
    // realm：画的是这国的君主(王国窗口的君主头像块，见 KingdomRulerViews)——挂君主底、国色照这国；为空是城主
    internal static void ShowCard(PrefabUnitElement card, PersonView person, City city, Kingdom realm = null)
    {
        Shown shown = Cards.GetOrCreateValue(card);
        Restore(shown);
        shown.Id = person.Id;
        shown.Identity = person.Identity?.id ?? -1L;
        shown.City = city;
        card._actor = null;
        Kingdom kingdom = realm ?? city?.kingdom;
        string color = kingdom?.getColor()?.color_text;
        card.unitName.text = Toolbox.coloredString(person.Name, color);
        ShowAvatar(card.avatarElement, person, kingdom, realm == null);
        if (realm != null) KingFrame(card.avatarElement);
        card.text_age.setValue(Math.Max(0, person.Age));
        ActorAsset asset = SpeciesOf(person, city) ?? realm?.getActorAsset();
        bool sex = asset == null || asset.inspect_sex;
        card.icon_sex.gameObject.SetActive(sex);
        if (sex) card.icon_sex.sprite = SpriteTextureLoader.getSprite(person.Male ? "ui/icons/IconMale" : "ui/icons/IconFemale");
        if (asset != null) card._icon_species.sprite = asset.getSpriteIcon();
        card.toggleFavorited(false);
        Hide(shown, card.health_bar?.gameObject);
        Hide(shown, card.text_level?.gameObject);
        Hide(shown, card.text_kills?.gameObject);
    }

    private static ActorAsset SpeciesOf(PersonView person, City city)
    {
        string species = person.Record?.species;
        ActorAsset asset = string.IsNullOrEmpty(species) ? null : AssetManager.actor_library.get(species);
        return asset ?? city?.getActorAsset();
    }

    private static void Hide(Shown shown, GameObject part)
    {
        if (part == null || !part.activeSelf) return;
        part.SetActive(false);
        (shown.Hidden ??= new List<GameObject>()).Add(part);
    }

    private static void Restore(Shown shown)
    {
        if (shown?.Hidden == null) return;
        foreach (GameObject part in shown.Hidden)
            if (part != null) part.SetActive(true);
        shown.Hidden.Clear();
    }

    // 原版拿这张卡画人：先把藏起来的部件放回
    public static void BeforeCardShow(PrefabUnitElement __instance)
    {
        if (!Cards.TryGetValue(__instance, out Shown shown)) return;
        Restore(shown);
        Cards.Remove(__instance);
    }

    public static bool BeforeCardInspect(PrefabUnitElement __instance)
    {
        if (__instance._actor != null || !Cards.TryGetValue(__instance, out Shown shown)) return true;
        if (!InputHelpers.mouseSupported && !Tooltip.isShowingFor(__instance)) Tip(__instance, shown.Id, shown.Identity);
        else Open(shown.Id, shown.Identity);
        return false;
    }

    // 定位：纯数据人在地图上没有身形，跳到他所在的城
    public static bool BeforeCardLocate(PrefabUnitElement __instance)
    {
        if (__instance._actor != null || !Cards.TryGetValue(__instance, out Shown shown)) return true;
        City city = PersonView.Of(shown.Id, shown.Identity).City ?? shown.City;
        WorldTile tile = city?.data != null && !city.isRekt() ? city.getTile() : null;
        if (tile != null) WorldLog.locationJump(tile.posV3);
        return false;
    }

    public static bool BeforeCardTooltip(PrefabUnitElement __instance)
    {
        if (__instance._actor != null || !Cards.TryGetValue(__instance, out Shown shown)) return true;
        Tip(__instance, shown.Id, shown.Identity);
        return false;
    }

    #endregion

    #region 城市列表的头像

    public static void AfterCityListShow(CityListElement __instance, City pCity)
    {
        try
        {
            if (pCity?.data == null || pCity.isRekt() || pCity.leader != null || __instance.avatarLoader == null) return;
            PersonView leader = pCity.LeaderPerson();
            if (leader.Exists) ShowAvatar(__instance.avatarLoader, leader, pCity.kingdom, true);
        }
        catch (Exception exception)
        {
            Warn("城市列表头像", exception);
        }
    }

    #endregion

    #region 原版头像框

    // 在原版头像框里画一个人：有实体的照原版；纯数据的按人物表记的长相画(同 UIHelper.CreateAvatarView)，国旗照所在之国，
    // 宗族旗、脚下地块不画。leader：挂城主底(原版只给原版城主实体挂)。人物表没记长相、画不出来的照原版藏起来，返回假
    public static bool ShowAvatar(UiUnitAvatarElement element, PersonView person, Kingdom kingdom, bool leader)
    {
        if (element == null || !person.Exists) return false;
        if (person.Body != null)
        {
            element.show(person.Body);
            if (leader) LeaderFrame(element);
            return true;
        }
        Person record = person.Record;
        if (string.IsNullOrEmpty(record?.species))
        {
            element.gameObject.SetActive(false);
            return false;
        }
        Avatars.Remove(element);
        element.gameObject.SetActive(true);
        element._actor = null;
        // 头像框里记着的上一个实体放掉(免得同一个框画过别人后还挂着那人)
        element.avatarLoader._actor = null;
        if (!PersonAvatar.Load(element.avatarLoader, record))
        {
            element.gameObject.SetActive(false);
            return false;
        }
        if (leader) LeaderFrame(element);
        else element.unit_type_bg.gameObject.SetActive(false);
        if (element.show_banner_kingdom)
        {
            bool flag = kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
            element.kingdomBanner.gameObject.SetActive(flag);
            if (flag) element.kingdomBanner.load(kingdom);
        }
        if (element.show_banner_clan) element.clanBanner.gameObject.SetActive(false);
        element._tile_graphics_1.gameObject.SetActive(false);
        element._tile_graphics_2.gameObject.SetActive(false);
        Shown shown = Avatars.GetOrCreateValue(element);
        shown.Id = person.Id;
        shown.Identity = person.Identity?.id ?? -1L;
        return true;
    }

    private static void LeaderFrame(UiUnitAvatarElement element)
    {
        if (element?.unit_type_bg == null || element._type_leader == null) return;
        element.unit_type_bg.sprite = element._type_leader;
        element.unit_type_bg.gameObject.SetActive(true);
    }

    // 君主底(原版只给原版 king 实体挂；君主改纯数据后的君主由 KingdomRulerViews 挂)
    internal static void KingFrame(UiUnitAvatarElement element)
    {
        if (element?.unit_type_bg == null || element._type_king == null) return;
        element.unit_type_bg.sprite = element._type_king;
        element.unit_type_bg.gameObject.SetActive(true);
    }

    // 原版拿这个框画别的实体：作废记着的纯数据人
    public static void BeforeAvatarShow(UiUnitAvatarElement __instance) => Avatars.Remove(__instance);

    public static bool BeforeAvatarClick(UiUnitAvatarElement __instance)
    {
        if (__instance._actor != null || !Avatars.TryGetValue(__instance, out Shown shown)) return true;
        if (!InputHelpers.mouseSupported && !Tooltip.isShowingFor(__instance)) Tip(__instance, shown.Id, shown.Identity);
        else Open(shown.Id, shown.Identity);
        return false;
    }

    public static bool BeforeAvatarTooltip(UiUnitAvatarElement __instance)
    {
        if (__instance._actor != null || !Avatars.TryGetValue(__instance, out Shown shown)) return true;
        Tip(__instance, shown.Id, shown.Identity);
        return false;
    }

    public static bool BeforeAvatarName(UiUnitAvatarElement __instance, ref string __result)
    {
        if (__instance._actor != null || !Avatars.TryGetValue(__instance, out Shown shown)) return true;
        __result = PersonView.Of(shown.Id, shown.Identity).Name;
        return false;
    }

    #endregion

    #region 点人、提示框

    // 悬停：模组的人物提示框(没有实体的人按人物编号、族谱身份认，见 EmpireCraftTooltipLibrary.showEmpireCraftActor)
    internal static void Tip(object owner, long id, long identity) =>
        Tooltip.show(owner, "empirecraft_actor", new TooltipData { tip_name = id.ToString(), tip_description = identity.ToString() });

    // 点开：地图上有实体的开原版人物窗口；没有实体、找得到族谱身份的开宗族窗口的本人概览；只有人物表记录的给一句提示
    internal static void Open(long id, long identity)
    {
        PersonView person = PersonView.Of(id, identity);
        if (person.Body != null)
        {
            ActionLibrary.openUnitWindow(person.Body);
            return;
        }
        if (person.Identity != null)
        {
            SpecificClanWindow.ShowFor(person.Identity, SpecificClanWindow.Page.Profile);
            return;
        }
        if (person.Exists) ActionLibrary.showWhisperTip("person_avatar_no_detail");
    }

    #endregion
}
