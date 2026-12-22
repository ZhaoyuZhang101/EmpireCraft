namespace EmpireCraft.Scripts.GeneralSystems;

// 原版对象就地改名(家族、语言、密谋、宗教、亚种、战争、同盟、器物)，同原版窗口的改名：记成手改的名字、旧名进曾用名。
// shown：窗口上眼下写的名字(和打的一样不算改名)，不给就比存的名字
public static class MetaRename
{
    public static bool Apply<TData>(CoreSystemObject<TData> target, string typed, string shown = null) where TData : BaseSystemData
    {
        string name = typed?.Trim() ?? "";
        if (target?.data == null || target.isRekt() || name.Length == 0 || name == (shown ?? target.data.name)?.Trim()) return false;
        target.data.custom_name = true;
        target.setName(name);
        return true;
    }

    // 世界名(同原版世界窗口)
    public static bool ApplyWorld(string typed)
    {
        string name = typed?.Trim() ?? "";
        MapStats stats = global::World.world?.map_stats;
        if (stats == null || name.Length == 0 || name == stats.name) return false;
        stats.name = name;
        return true;
    }
}
