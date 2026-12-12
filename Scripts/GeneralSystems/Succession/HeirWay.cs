namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 怎么承袭的(世系表上标出来)
public enum HeirWay
{
    // 立族或头一位
    Founder,
    // 子孙
    Direct,
    // 近支：父祖的子孙
    Near,
    // 支脉过继的嗣子
    Adopted,
    // 族中远支
    Distant,
    // 立功受封，爵位归他这一房
    Ennobled
}
