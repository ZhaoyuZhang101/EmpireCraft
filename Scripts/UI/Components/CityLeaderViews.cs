using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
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
//     名字、岁数、性别、种族照人物视图，纯数据人没有的几样(血量、等级、战绩)藏起来；"定位"跳到他所在的城；
//   · 选中城市底栏的城主块(同选中王国的君主块，见 SelectedPersonBar)、城市窗口与底栏的氏族行、氏族旗：纯数据城主照他族谱宗族对应的原版氏族。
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
        // 选中城市底栏的城主块：只挂 SelectedCity 自己的两个方法(非泛型类里的具体重写，同 KingdomRulerViews)
        Patch(harmony, typeof(SelectedCity), "hasUnit", Type.EmptyTypes, postfix: nameof(AfterCityHasUnit));
        Patch(harmony, typeof(SelectedCity), "getUnit", Type.EmptyTypes, postfix: nameof(AfterCityGetUnit));
        // 氏族：城市窗口的氏族那一行、城市窗口与选中城市底栏的氏族旗
        Patch(harmony, typeof(CityWindow), "showMetaRows", Type.EmptyTypes, prefix: nameof(BeforeCityMetaRows));
        Patch(harmony, typeof(CityMetaBanners), "Awake", Type.EmptyTypes, postfix: nameof(AfterCityBannersAwake));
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

    #region 选中城市底栏的城主块

    // 原版(ISelectedMetaWithUnit.checkUnitElement)每帧问 hasUnit()：原版城主空着就把人物块藏起来。纯净地图下城主多是纯数据人：
    //   · 城主眼下有实体(为办事落成的、读档转换时留在地图上的)：hasUnit / getUnit 答这个实体，原版整套照画，这里只补城主底；
    //   · 没有实体：hasUnit 照旧答没有，另拿原版人物块复制一份放在原处按人画(见 SelectedPersonBar)
    private static bool DataLeader(City city, out PersonView leader)
    {
        leader = default;
        if (city?.data == null || city.isRekt() || city.leader != null || !CityLeaders.DataMode(city)) return false;
        leader = city.LeaderPerson();
        return leader.Exists;
    }

    public static void AfterCityHasUnit(SelectedCity __instance, ref bool __result)
    {
        // 原版城主在(有小人的模式、古战的城、还没转换的旧档)：原版自己画
        if (__result)
        {
            SelectedPersonBar.Park(__instance);
            return;
        }
        try
        {
            City city = __instance.nano_object;
            if (!DataLeader(city, out PersonView leader))
            {
                SelectedPersonBar.Park(__instance);
                return;
            }
            Actor body = PersonRef.Alive(leader.Body) ? leader.Body : null;
            if (body != null)
            {
                SelectedPersonBar.Park(__instance);
                __result = true;
                // 原版画过他之后补城主底(同帧里原版第二回问 hasUnit 时补上)
                if (ReferenceEquals(__instance.last_unit, body)) LeaderFrame(__instance.unit_element?.getAvatar());
                return;
            }
            if (leader.Body == null) SelectedPersonBar.Show(__instance, leader, city.data.id, city.kingdom, false, city.getActorAsset());
            else SelectedPersonBar.Park(__instance);
        }
        catch (Exception exception)
        {
            Warn("选中城市底栏", exception);
            SelectedPersonBar.Park(__instance);
        }
    }

    public static void AfterCityGetUnit(SelectedCity __instance, ref Actor __result)
    {
        if (__result != null) return;
        try
        {
            if (DataLeader(__instance.nano_object, out PersonView leader) && PersonRef.Alive(leader.Body)) __result = leader.Body;
        }
        catch (Exception exception)
        {
            Warn("选中城市底栏取人", exception);
        }
    }

    #endregion

    #region 氏族：城市窗口的氏族行、氏族旗

    // 纯数据城主的原版氏族：有实体的看实体；没有实体的照他族谱宗族找对应的原版氏族(原版氏族与模组宗族一一对应，见 ClanSystem)。
    // 族人一个实体都没有时原版氏族早被回收，找不到为空；找不到的隔一阵才再找(底栏每回刷新都问)
    private static readonly Dictionary<long, (long clan, double retry)> _clanOfHouse = new();

    internal static Clan DataLeaderClan(City city)
    {
        if (!DataLeader(city, out PersonView leader)) return null;
        if (leader.Body != null) return leader.Body.hasClan() ? leader.Body.clan : null;
        SpecificClan house = leader.Identity?._specificClan;
        if (house == null || World.world?.clans == null) return null;
        double now = World.world.getCurWorldTime();
        if (_clanOfHouse.TryGetValue(house.id, out var known))
        {
            Clan cached = known.clan > 0 ? World.world.clans.get(known.clan) : null;
            if (cached?.data != null && !cached.isRekt() && cached.GetSpecificClan() == house) return cached;
            if (known.clan <= 0 && now < known.retry && now >= known.retry - 10d) return null;
        }
        foreach (Clan candidate in World.world.clans.list)
            if (candidate?.data != null && !candidate.isRekt() && candidate.GetSpecificClan() == house)
            {
                _clanOfHouse[house.id] = (candidate.data.id, 0d);
                return candidate;
            }
        if (_clanOfHouse.Count >= 1024) _clanOfHouse.Clear();
        _clanOfHouse[house.id] = (-1L, now + 10d);
        return null;
    }

    // 城市窗口的氏族那一行(原版照 city.leader 的氏族)：纯数据城主照 DataLeaderClan；其余几行与次序同原版。找不到氏族的照原版(不显示这一行)
    public static bool BeforeCityMetaRows(CityWindow __instance)
    {
        City city = __instance.meta_object;
        if (city?.data == null || city.isRekt() || city.kingdom == null || city.kingdom.isNeutral()) return true;
        Clan clan;
        try
        {
            clan = DataLeaderClan(city);
        }
        catch (Exception exception)
        {
            Warn("城市窗口氏族行", exception);
            return true;
        }
        if (clan == null) return true;
        try
        {
            StatsMetaRowsContainer rows = __instance.meta_rows_container;
            rows.tryToShowMetaClan("clan", -1L, null, clan);
            rows.tryToShowMetaKingdom("kingdom", -1L, null, city.kingdom);
            rows.tryToShowMetaAlliance("alliance", -1L, null, city.kingdom.getAlliance());
            rows.tryToShowMetaCulture("culture", -1L, null, city.culture);
            rows.tryToShowMetaLanguage("language", -1L, null, city.language);
            rows.tryToShowMetaReligion("religion", -1L, null, city.religion);
            rows.tryToShowMetaSubspecies("main_subspecies", -1L, null, city.getMainSubspecies());
            rows.tryToShowMetaArmy("army", -1L, null, city.army);
        }
        catch (Exception exception)
        {
            Warn("城市窗口氏族行", exception);
        }
        return false;
    }

    // 城市窗口、选中城市底栏的那排旗(原版 CityMetaBanners)：氏族旗原版只认 city.leader 的氏族，纯数据城主时照 DataLeaderClan
    public static void AfterCityBannersAwake(CityMetaBanners __instance)
    {
        try
        {
            MetaBannerElement entry = null;
            foreach (MetaBannerElement banner in __instance.banners)
                if (banner?.banner != null && banner.banner == __instance._banner_clan) entry = banner;
            if (entry == null) return;
            Func<bool> check = entry.check;
            MetaSelectedGetter nano = entry.nano;
            CityMetaBanners self = __instance;
            entry.check = () => check() || DataLeaderClan(self.city) != null;
            entry.nano = () => self.city.leader != null ? nano() : DataLeaderClan(self.city);
        }
        catch (Exception exception)
        {
            Warn("城市氏族旗", exception);
        }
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
