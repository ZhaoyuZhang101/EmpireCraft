using System;
using System.Collections.Generic;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.UI;

// 神力栏的分类(用户 2026-12-14 "tab用这个")：模组只占一个标签页，页首一排分类开关，点哪类就摆出哪类的按钮。
// 默认一次只摆一类；模组设置里关掉「神力栏一次只看一类」后可以几类同开，至少留一类。
// 开着哪类记在原版选项里，重启照旧。分类内的组顺序、分隔线见 MainTab
internal static class PowerCategories
{
    private sealed class Category
    {
        public string Id;
        public PowerButton Switch;
        public readonly List<GameObject> Items = new();
        public bool On => PlayerConfig.dict.TryGetValue(Id, out PlayerOptionData option) && option.boolVal;
        public void Set(bool on)
        {
            if (PlayerConfig.dict.TryGetValue(Id, out PlayerOptionData option)) option.boolVal = on;
        }
    }

    private static readonly List<Category> _categories = new();
    // 分类开着也不摆的按钮(调试按钮平时藏着)
    private static readonly HashSet<GameObject> _hidden = new();
    private static PowersTab _tab;
    private static bool _single = true;

    // 一次只摆一类；启动时应用设置会先于建标签页调到这里
    public static bool Single
    {
        get => _single;
        set
        {
            _single = value;
            if (_tab == null) return;
            Normalize();
            PlayerConfig.saveData();
            Refresh();
        }
    }

    // 建一个分类开关：名字与说明用 <id>、<id>_description
    public static PowerButton Create(string id, Sprite icon)
    {
        bool first = _categories.Count == 0;
        AssetManager.powers.add(new GodPower { id = id, name = id, toggle_name = id });
        // 先于加载器登记选项：它登记的默认是关
        if (!PlayerConfig.dict.ContainsKey(id))
        {
            AssetManager.options_library.add(new OptionAsset { id = id, default_bool = first, type = OptionType.Bool });
            PlayerConfig.instance.data.add(new PlayerOptionData(id) { boolVal = first });
        }
        PowerButton button = PowerButtonCreator.CreateToggleButton(id, icon);
        if (button == null) return null;
        // 换掉加载器的通用开关动作
        AssetManager.powers.get(id).toggle_action = Toggle;
        _categories.Add(new Category { Id = id, Switch = button });
        return button;
    }

    public static void Add(string id, GameObject item) => Find(id)?.Items.Add(item);

    public static void Hide(GameObject item, bool hidden)
    {
        if (hidden ? _hidden.Add(item) : _hidden.Remove(item)) Refresh();
    }

    // 按钮都放好以后调一次
    public static void Attach(PowersTab tab)
    {
        _tab = tab;
        Normalize();
        Refresh();
    }

    public static PowerButton SwitchOf(string id) => Find(id)?.Switch;

    // ───────── 竖屏的神力面板(Shell/Tall/PowerDrawer)用 ─────────
    // 眼下摆着的头一类
    public static string Current => _categories.Find(category => category.On)?.Id;

    public static bool Hidden(GameObject item) => _hidden.Contains(item);

    // 换到这一类；已经摆着就不动
    public static void Select(string id)
    {
        if (Find(id) is { On: false }) Toggle(id);
    }

    private static Category Find(string id) => _categories.Find(category => category.Id == id);

    // 至少开一类；一次只摆一类时留最前面开着的那类
    private static void Normalize()
    {
        if (_categories.Count == 0) return;
        Category keep = _categories.Find(category => category.On) ?? _categories[0];
        foreach (Category category in _categories)
            category.Set(category == keep || (!_single && category.On));
    }

    private static void Toggle(string id)
    {
        Category clicked = Find(id);
        if (clicked == null) return;
        if (_single)
        {
            if (clicked.On) return;
            foreach (Category category in _categories) category.Set(category == clicked);
        }
        else
        {
            if (clicked.On && _categories.FindAll(category => category.On).Count <= 1) return;
            clicked.Set(!clicked.On);
        }
        PlayerConfig.saveData();
        Refresh();
    }

    private static void Refresh()
    {
        if (_tab == null) return;
        foreach (Category category in _categories)
        {
            bool on = category.On;
            foreach (GameObject item in category.Items)
            {
                if (item == null) continue;
                bool show = on && !_hidden.Contains(item);
                if (item.activeSelf != show) item.SetActive(show);
            }
            if (category.Switch == null) continue;
            category.Switch.checkToggleIcon();
            category.Switch.icon.color = on ? Color.white : new Color(0.7f, 0.7f, 0.7f, 1f);
        }
        Arrange();
    }

    // 摆出来的按钮变了：整页重排
    public static void Arrange()
    {
        if (_tab == null) return;
        // 标签页没打开时按钮都算没启用，排不了(刚启动时连容器都还没认)：改掉它记的个数，下次打开原版自己重排
        if (_tab.parentObj == null || !_tab.gameObject.activeInHierarchy)
        {
            _tab._children = -1;
            return;
        }
        // 左右键切按钮只在摆出来的里面走
        _tab._power_buttons.Clear();
        _tab._power_buttons.AddRange(_tab.GetComponentsInChildren<PowerButton>());
        _tab.sortButtons();
        _tab.findNeighbours();
        _tab.setNewWidth();
    }
}
