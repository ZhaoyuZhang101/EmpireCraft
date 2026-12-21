using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 整窗都用外壳画的独立窗口(公司、市场、宗族、名册……)：左栏目录 + 右边一页，点一下整页重画。
// 子类写 OnOpen(读选中对象)、DrawRail(Shell.DrawRail)、DrawPage(Shell.OpenPage 给的 998×722)。
// 返回时停在原来那页：子类的实例字段自动记下、还原(同 WideScrollWindow)，滚动位置由 Pane.Scroll 的 keep 记
public abstract class ShellWindow<T> : AbstractWideWindow<T>, IBackRestorable, IShellRedraw where T : ShellWindow<T>
{
    private static List<FieldInfo> _stateFields;
    private Dictionary<FieldInfo, object> _restore;

    protected RealmShell Shell { get; private set; }

    private static List<FieldInfo> StateFields()
    {
        if (_stateFields != null) return _stateFields;
        var fields = new List<FieldInfo>();
        for (Type type = typeof(T); type != null && !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ShellWindow<>)); type = type.BaseType)
            fields.AddRange(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(field => !field.IsInitOnly && !typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType)));
        return _stateFields = fields;
    }

    public object CaptureBackState() => StateFields().ToDictionary(field => field, field => field.GetValue(this));
    public void PrepareBackRestore(object state) => _restore = state as Dictionary<FieldInfo, object>;

    protected override void Init()
    {
        UIHelper.FixWideWindowScrollArea(BackgroundTransform);
        Shell = new RealmShell(BackgroundTransform);
        OnInit();
    }

    protected virtual void OnInit() { }

    public override void OnNormalEnable()
    {
        base.OnNormalEnable();
        Dictionary<FieldInfo, object> restore = _restore;
        _restore = null;
        if (restore == null) OnOpen();
        else foreach (KeyValuePair<FieldInfo, object> pair in restore) pair.Key.SetValue(this, pair.Value);
        Refresh();
    }

    public override void OnNormalDisable()
    {
        base.OnNormalDisable();
        Shell?.Clear();
    }

    // 打开窗口时、画之前
    protected virtual void OnOpen() { }
    protected abstract void DrawRail();
    protected abstract void DrawPage(Pane page);

    public void RedrawShell() => Refresh();

    public void Refresh()
    {
        if (Shell == null) return;
        // 一页画坏了不连累另一半，错记进日志
        try { DrawRail(); }
        catch (Exception exception) { LogService.LogError($"[EmpireCraft][{typeof(T).Name}] 左栏没画成: {exception}"); }
        try { DrawPage(Shell.OpenPage()); }
        catch (Exception exception) { LogService.LogError($"[EmpireCraft][{typeof(T).Name}] 页面没画成: {exception}"); }
    }
}
