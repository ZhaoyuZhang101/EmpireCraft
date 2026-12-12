using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 君主按人显示(2026-12-02 朝堂人物纯数据化第 7 期第 5 步，见 KingdomRulers)：君主改纯数据的国里原版 Kingdom.king 留空，
// 原版界面一律当"没有君主"——王国窗口、城市窗口的君主那一行写"???"，王国窗口的君主头像块、王国列表的头像、选中王国底栏的人物块都藏起来。
// 这里照城主那一套(CityLeaderViews)补上，部件也用它的(原版头像框、人物卡、人物提示框、点人的规矩)：
//   · 君主那一行：名字、岁数，悬停是人物提示框，点开本人概览；
//   · 王国窗口的君主头像块、王国列表的头像：原版那张人物卡、那个头像框照画，挂君主底；
//   · 王国窗口的氏族那一行：原版照 king 的氏族，纯数据君主时照本国王族；
//   · 选中王国底栏的人物块：头像、"某某王"、性别种族、岁数名望钱；纯数据人没有的血量、差事、战绩藏起来。
// 只管"君主是纯数据的国"(KingdomRulers.DataMode、原版 king 为空)：有小人的模式、古战的国一律照原版画，这里什么都不动
public class KingdomRulerViews : GamePatch
{
    public ModDeclare declare { get; set; }

    private static bool _warned;

    public void Initialize()
    {
        var harmony = new Harmony(nameof(KingdomRulerViews));
        Patch(harmony, typeof(KingdomListElement), "show", new[] { typeof(Kingdom) }, postfix: nameof(AfterKingdomListShow));
        Patch(harmony, typeof(KingdomKingElement), "showContent", Type.EmptyTypes, prefix: nameof(BeforeKingContent));
        Patch(harmony, typeof(KingdomKingElement), "clear", Type.EmptyTypes, postfix: nameof(AfterKingClear));
        Patch(harmony, typeof(KingdomKingElement), "checkRefreshWindow", Type.EmptyTypes, postfix: nameof(AfterKingRefreshCheck));
        Patch(harmony, typeof(KingdomWindow), "showMetaRows", Type.EmptyTypes, prefix: nameof(BeforeKingdomMetaRows));
        // 选中王国底栏的人物块：只挂 SelectedKingdom 自己的两个方法(非泛型类里的具体重写)。
        // 画人的那套在接口 ISelectedMetaWithUnit 的默认方法、泛型基类里，城、氏族、家族、军队、多选单位都共用那一份方法体，不去碰
        Patch(harmony, typeof(SelectedKingdom), "hasUnit", Type.EmptyTypes, postfix: nameof(AfterHasUnit));
        Patch(harmony, typeof(SelectedKingdom), "getUnit", Type.EmptyTypes, postfix: nameof(AfterGetUnit));
    }

    private static void Patch(Harmony harmony, Type type, string name, Type[] parameters, string prefix = null, string postfix = null)
    {
        try
        {
            MethodInfo target = AccessTools.Method(type, name, parameters);
            if (target == null)
            {
                LogService.LogWarning($"[EmpireCraft] 君主按人显示：找不到 {type.Name}.{name}，这一处照原版");
                return;
            }
            harmony.Patch(target, prefix: prefix == null ? null : new HarmonyMethod(typeof(KingdomRulerViews), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(KingdomRulerViews), postfix));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 君主按人显示：{type.Name}.{name} 没挂上，这一处照原版: {exception.Message}");
        }
    }

    private static void Warn(string where, Exception exception)
    {
        if (_warned) return;
        _warned = true;
        LogService.LogWarning($"[EmpireCraft] 君主按人显示({where})出错，照原版藏起来(本局只记一次): {exception}");
    }

    // 这国的君主归这里画：君主是纯数据的国(纯净地图、非古战)、原版 king 留空、国官职上有人。
    // 那个人多半没有实体；为办事刚落成的、读档转换时留在地图上的有实体(Body 不为空)，但原版仍当他不是君主
    private static bool DataRuler(Kingdom kingdom, out PersonView ruler)
    {
        ruler = default;
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.king != null || !KingdomRulers.DataMode(kingdom)) return false;
        ruler = kingdom.RulerPerson();
        return ruler.Exists;
    }

    #region 王国窗口、城市窗口：君主那一行

    // 君主那一行(见 KingdomWindowPatch.showStatsRows、CityWindowPatch.showStatsRows)：有实体的照原版那一行(点开人物窗口)；
    // 纯数据的照原版人物那一行的样子写名字和岁数，悬停人物提示框，点开本人概览；没有君主照原版写"???"
    public static void RulerRow(StatsWindow window, Kingdom kingdom)
    {
        if (!DataRuler(kingdom, out PersonView ruler) || ruler.Body != null)
        {
            window.tryToShowActor("king", pObject: kingdom?.king ?? ruler.Body, pIconPath: "iconKings");
            return;
        }
        string color = kingdom.getColor()?.color_text;
        KeyValueField row = window.showStatRow("king",
            ruler.Name + Toolbox.coloredGreyPart(Math.Max(0, ruler.Age), color, pUnit: true), color, pColorText: true,
            pIconPath: "iconKings");
        if (row == null) return;
        long id = ruler.Id, identity = ruler.Identity?.id ?? -1L;
        // 原版每次 setMetaForTooltip、行隐藏时都清掉这两样，复用的行不会串
        row.on_hover_value = () => CityLeaderViews.Tip(row, id, identity);
        row.on_click_value = () => CityLeaderViews.Open(id, identity);
    }

    #endregion

    #region 王国窗口：君主头像块、氏族那一行

    // 头像块里画着的君主(编号)；同一个人还在位就不重画窗口
    private static readonly ConditionalWeakTable<KingdomKingElement, Marked> Blocks = new();

    private sealed class Marked
    {
        public long Id = -1L;
    }

    // 原版只在"有原版 king"时显示：纯数据君主(与为办事刚落成、不设原版 king 的人)照原版那张人物卡画
    public static bool BeforeKingContent(KingdomKingElement __instance, ref IEnumerator __result)
    {
        Kingdom kingdom = __instance.kingdom;
        if (!DataRuler(kingdom, out PersonView ruler)) return true;
        try
        {
            __instance._title_element.SetActive(true);
            __instance._king_element.gameObject.SetActive(true);
            if (ruler.Body != null)
            {
                __instance.track_objects.Add(ruler.Body);
                __instance._king_element.show(ruler.Body);
                CityLeaderViews.KingFrame(__instance._king_element.avatarElement);
            }
            else CityLeaderViews.ShowCard(__instance._king_element, ruler, kingdom.capital, kingdom);
            Blocks.GetOrCreateValue(__instance).Id = ruler.Id;
        }
        catch (Exception exception)
        {
            Warn("君主头像块", exception);
            __instance._title_element.SetActive(false);
            __instance._king_element.gameObject.SetActive(false);
            Blocks.Remove(__instance);
        }
        __result = Nothing();
        return false;
    }

    private static IEnumerator Nothing()
    {
        yield break;
    }

    public static void AfterKingClear(KingdomKingElement __instance) => Blocks.Remove(__instance);

    // 原版见"头像块开着、国里没有原版 king"就重画窗口：纯数据君主本来就不设原版 king，同一个人还在位就不重画；
    // 国没了、换了君主、实体死了照旧重画
    public static void AfterKingRefreshCheck(KingdomKingElement __instance, ref bool __result)
    {
        if (!__result || !Blocks.TryGetValue(__instance, out Marked shown)) return;
        Kingdom kingdom = __instance.kingdom;
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.king != null) return;
        foreach (NanoObject tracked in __instance.track_objects)
            if (tracked.isRekt()) return;
        __result = kingdom.RulerPerson().Id != shown.Id;
    }

    // 氏族那一行原版照 king 的氏族：纯数据君主没有实体，照本国王族(Kingdom.data.royal_clan_id，带实体即位时记下的)；
    // 其余几行与次序同原版。王族查不到的照原版(不显示这一行)
    public static bool BeforeKingdomMetaRows(KingdomWindow __instance)
    {
        Kingdom kingdom = __instance.meta_object;
        if (!DataRuler(kingdom, out PersonView ruler) || ruler.Body != null) return true;
        // 记着的王族被回收了的照本国宗族找回(见 KingdomRulers.RoyalClanOf)
        Clan clan = KingdomRulers.RoyalClanOf(kingdom);
        if (clan == null || clan.isRekt()) return true;
        try
        {
            StatsMetaRowsContainer rows = __instance.meta_rows_container;
            rows.tryToShowMetaAlliance("alliance", -1L, null, kingdom.getAlliance());
            rows.tryToShowMetaCity("kingdom_statistics_capital", -1L, null, kingdom.capital, "iconKingdom");
            rows.tryToShowMetaClan("clan", -1L, null, clan);
            rows.tryToShowMetaCulture("culture", -1L, null, kingdom.culture);
            rows.tryToShowMetaLanguage("language", -1L, null, kingdom.language);
            rows.tryToShowMetaReligion("religion", -1L, null, kingdom.religion);
            rows.tryToShowMetaSubspecies("main_subspecies", -1L, null, kingdom.getMainSubspecies());
        }
        catch (Exception exception)
        {
            Warn("王国窗口氏族行", exception);
        }
        return false;
    }

    #endregion

    #region 王国列表的头像

    public static void AfterKingdomListShow(KingdomListElement __instance, Kingdom pKingdom)
    {
        try
        {
            if (__instance.avatarLoader == null || !DataRuler(pKingdom, out PersonView ruler)) return;
            if (CityLeaderViews.ShowAvatar(__instance.avatarLoader, ruler, pKingdom, false))
                CityLeaderViews.KingFrame(__instance.avatarLoader);
        }
        catch (Exception exception)
        {
            Warn("王国列表头像", exception);
        }
    }

    #endregion

    #region 选中王国底栏的人物块

    // 原版(ISelectedMetaWithUnit.checkUnitElement)每帧问 hasUnit()：没有 king 就把人物块藏起来，有就拿 getUnit() 画。
    // 君主是纯数据的国里 king 留空，分两种接：
    //   · 君主眼下有实体(为办事落成的、读档转换时留在地图上的)：hasUnit / getUnit 答这个实体，原版整套照画
    //     (头像、名字、血量、差事、各项数值、点头像选中他)，这里只补君主底(原版只给原版 king 挂)；
    //   · 没有实体：hasUnit 照旧答没有，原版把它自己的人物块藏着；另拿那个人物块复制一份放在原处按人画(见 SelectedPersonBar，同选中城市的城主)。
    // 只挂 SelectedKingdom 自己的 hasUnit / getUnit(每帧都问，顺带当每帧的入口)

    // 君主眼下的实体(原版 king 为空、君主是纯数据的国里)；没有为空。hasUnit 与 getUnit 都照它答，两边对得上
    private static Actor DataRulerBody(Kingdom kingdom)
    {
        if (!DataRuler(kingdom, out PersonView ruler)) return null;
        return PersonRef.Alive(ruler.Body) ? ruler.Body : null;
    }

    public static void AfterHasUnit(SelectedKingdom __instance, ref bool __result)
    {
        // 原版 king 在(有小人的模式、古战的国、还没转换的旧档)：原版自己画
        if (__result)
        {
            Park(__instance);
            return;
        }
        try
        {
            Kingdom kingdom = __instance.nano_object;
            if (!DataRuler(kingdom, out PersonView ruler))
            {
                Park(__instance);
                return;
            }
            Actor body = PersonRef.Alive(ruler.Body) ? ruler.Body : null;
            if (body != null)
            {
                Park(__instance);
                __result = true;
                // 原版画过他之后补君主底(这一帧刚画的，同帧里原版第二回问 hasUnit 时补上)
                if (ReferenceEquals(__instance.last_unit, body)) CityLeaderViews.KingFrame(__instance.unit_element?.getAvatar());
                return;
            }
            if (ruler.Body == null) ShowPerson(__instance, kingdom, ruler);
            else Park(__instance);
        }
        catch (Exception exception)
        {
            Warn("选中王国底栏", exception);
            Park(__instance);
        }
    }

    public static void AfterGetUnit(SelectedKingdom __instance, ref Actor __result)
    {
        if (__result != null) return;
        try
        {
            __result = DataRulerBody(__instance.nano_object);
        }
        catch (Exception exception)
        {
            Warn("选中王国底栏取人", exception);
        }
    }

    // 不归这里画(原版画人，或没有君主)：复制的那一份藏起来(见 SelectedPersonBar)
    private static void Park(SelectedKingdom selected) => SelectedPersonBar.Park(selected);

    // 纯数据君主按人画在复制的人物块上(见 SelectedPersonBar)
    private static void ShowPerson(SelectedKingdom selected, Kingdom kingdom, PersonView ruler) =>
        SelectedPersonBar.Show(selected, ruler, kingdom.data.id, kingdom, true, kingdom.getActorAsset());

    #endregion
}
