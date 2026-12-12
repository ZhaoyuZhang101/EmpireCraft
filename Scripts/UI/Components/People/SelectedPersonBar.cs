using System;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 选中城、选中国底栏的人物块按人画(2026-12-03 第 7 期收尾，从 KingdomRulerViews 挪出来两边共用)：
// 原版(ISelectedMetaWithUnit.checkUnitElement)每帧问 hasUnit()：没有就把人物块藏起来，有就拿 getUnit() 画。
// 城主、君主是纯数据人(纯净地图)时原版答"没有"，人物块藏着；这里拿那个人物块(连分隔线)复制一份放在原处，按人画
// (头像、"某某城主/某某王"、性别种族、岁数名望钱；纯数据人没有的血量、差事、战绩藏起来)。
// 原版每帧都要把自己那块藏一回，直接借它来画就得每帧藏了又开，所以用复制的那一份，两块互不相干。
// 城主、君主眼下有实体的不走这里：hasUnit / getUnit 答那个实体，原版整套照画(见 CityLeaderViews、KingdomRulerViews)
internal static class SelectedPersonBar
{
    // 面板上给纯数据人用的那一份人物块(连分隔线)，与上回画的是什么(变了才重画)
    private sealed class Bar
    {
        public SelectedMetaUnitElement Element;
        public GameObject Separator;
        public bool Failed;
        public long Id = -1L, Identity = -1L, Owner = -1L;
        public int Age = -1, Renown = -1;
        public long Money = -1L;
        public string Name;
    }

    private static readonly ConditionalWeakTable<ISelectedMetaWithUnit, Bar> Bars = new();

    // 纯数据人没有的几样(伤害、护甲、战绩、等级、经验、战利品)
    private static readonly string[] BodyOnlyIcons = { "i_damage", "i_armor", "i_kills", "i_level", "i_experience", "i_loot" };

    private static bool _warned;

    private static void Warn(string where, Exception exception)
    {
        if (_warned) return;
        _warned = true;
        LogService.LogWarning($"[EmpireCraft] 底栏人物块按人画({where})出错，照原版藏起来(本局只记一次): {exception}");
    }

    // 不归这里画(原版画人，或没有这个人)：复制的那一份藏起来，记着的作废(下回再画时整块重画)
    internal static void Park(ISelectedMetaWithUnit selected)
    {
        if (selected == null || !Bars.TryGetValue(selected, out Bar bar)) return;
        bar.Id = -1L;
        if (bar.Element != null && bar.Element.gameObject.activeSelf) bar.Element.gameObject.SetActive(false);
        if (bar.Separator != null && bar.Separator.activeSelf) bar.Separator.SetActive(false);
    }

    // 头一回用时把原版的人物块(连分隔线)复制一份，紧挨着放在原处；纯数据人没有的血量、差事藏掉。
    // 复制不成的(面板上没有人物块)记下来不再试，这块面板就照原版不显示人物块
    private static Bar Twin(ISelectedMetaWithUnit selected)
    {
        Bar bar = Bars.GetOrCreateValue(selected);
        if (bar.Element != null || bar.Failed) return bar.Element != null ? bar : null;
        SelectedMetaUnitElement source = selected.unit_element;
        if (source == null)
        {
            bar.Failed = true;
            return null;
        }
        GameObject copy = UnityEngine.Object.Instantiate(source.gameObject, source.transform.parent);
        copy.name = source.gameObject.name + "_ec_data_person";
        copy.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
        copy.SetActive(false);
        bar.Element = copy.GetComponent<SelectedMetaUnitElement>();
        if (bar.Element == null)
        {
            UnityEngine.Object.Destroy(copy);
            bar.Failed = true;
            return null;
        }
        GameObject line = selected.unit_element_separator;
        if (line != null)
        {
            bar.Separator = UnityEngine.Object.Instantiate(line, line.transform.parent);
            bar.Separator.name = line.name + "_ec_data_person";
            bar.Separator.transform.SetSiblingIndex(line.transform.GetSiblingIndex() + 1);
            bar.Separator.SetActive(false);
        }
        SelectedMetaUnitElement element = bar.Element;
        if (element._bar_health != null) element._bar_health.gameObject.SetActive(false);
        if (element._task_icon_left != null) element._task_icon_left.gameObject.SetActive(false);
        if (element._task_icon_right != null) element._task_icon_right.gameObject.SetActive(false);
        if (element._task_title != null) element._task_title.gameObject.SetActive(false);
        // 点头像：原版那个按钮连着面板的 avatarTouchScream(选中城主、君主那个实体)，纯数据人没有实体可选，它什么也不做；
        // 给复制件上的这个按钮另加一条：开本人概览。头像自己就管点击的(UiUnitAvatarElement.showThisActor)已由 CityLeaderViews 接管，不重复加
        foreach (Button button in copy.GetComponentsInChildren<Button>(true))
        {
            bool touch = false, own = false;
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            {
                string method = button.onClick.GetPersistentMethodName(i);
                if (method == "avatarTouchScream") touch = true;
                else if (method == "showThisActor") own = true;
            }
            if (touch && !own) button.onClick.AddListener(() => OpenShown(bar));
        }
        return bar;
    }

    private static void OpenShown(Bar bar)
    {
        try
        {
            if (bar.Id >= 0) CityLeaderViews.Open(bar.Id, bar.Identity);
        }
        catch (Exception exception)
        {
            Warn("点头像", exception);
        }
    }

    // 按人画一个纯数据人。owner：这块面板选中的是哪座城、哪一国(编号；换了就整块重画)；kingdom：名字的国色、头像上的国旗；
    // king：挂君主底(否则挂城主底)；species：人物表没记种族时照它
    internal static void Show(ISelectedMetaWithUnit selected, PersonView person, long owner, Kingdom kingdom, bool king, ActorAsset species)
    {
        try
        {
            Draw(selected, person, owner, kingdom, king, species);
        }
        catch (Exception exception)
        {
            Warn(king ? "选中王国" : "选中城市", exception);
            Park(selected);
        }
    }

    private static void Draw(ISelectedMetaWithUnit selected, PersonView person, long owner, Kingdom kingdom, bool king, ActorAsset species)
    {
        Bar bar = Twin(selected);
        if (bar == null) return;
        SelectedMetaUnitElement element = bar.Element;
        if (!element.gameObject.activeSelf) element.gameObject.SetActive(true);
        if (bar.Separator != null && !bar.Separator.activeSelf) bar.Separator.SetActive(true);
        // 面板自己还没亮(人物块的 Awake 没跑，数值图标还没收齐)：等亮了再画
        if (!element.gameObject.activeInHierarchy) return;
        int age = Math.Max(0, person.Age), renown = person.Renown;
        long money = person.Money;
        string name = person.Name;
        if (bar.Id == person.Id && bar.Owner == owner && bar.Age == age && bar.Renown == renown && bar.Money == money && bar.Name == name) return;
        bool fresh = bar.Id != person.Id || bar.Owner != owner;
        bar.Id = person.Id;
        bar.Identity = person.Identity?.id ?? -1L;
        bar.Owner = owner;
        bar.Age = age;
        bar.Renown = renown;
        bar.Money = money;
        bar.Name = name;
        if (fresh)
        {
            element._actor = null;
            UiUnitAvatarElement avatar = element.getAvatar();
            if (king)
            {
                if (CityLeaderViews.ShowAvatar(avatar, person, kingdom, false)) CityLeaderViews.KingFrame(avatar);
            }
            else CityLeaderViews.ShowAvatar(avatar, person, kingdom, true);
            element._icon_sex.sprite = SpriteTextureLoader.getSprite(person.Male ? "ui/icons/IconMale" : "ui/icons/IconFemale");
            string recorded = person.Record?.species;
            ActorAsset asset = (string.IsNullOrEmpty(recorded) ? null : AssetManager.actor_library.get(recorded)) ?? species;
            if (asset != null) element._icon_species.sprite = asset.getSprite();
            foreach (string icon in BodyOnlyIcons)
                if (element._stats_icons.TryGetValue(icon, out StatsIcon stats) && stats != null) stats.gameObject.SetActive(false);
        }
        string key = selected.unit_title_locale_key;
        element._title.text = string.IsNullOrEmpty(key) ? name : LocalizedTextManager.getText(key).Replace("$unit$", name);
        Color? color = kingdom?.getColor()?.getColorText();
        if (color != null) element._title.color = color.Value;
        element.setIconValue("i_age", age);
        element.setIconValue("i_renown", renown);
        element.setIconValue("i_money", money);
    }
}
