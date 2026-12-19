using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems;

// 做没做过天下共主(用户 2026-12-20：安史之燕亡后宗室受封安乐公——"凭什么封安乐公""就是个割据叛乱的""都没有成为天下共主过")。
// 存亡继绝(封前朝之后为公、奉其宗祀)只给受过天命的朝代；割据称帝、叛乱自立的亡了不封。认法：
//   · 这一国眼下受着天命：亡国、被篡的那一刻它还是共主；
//   · 历代共主里记着这一姓(受命时那一姓，坐着天命篡位、承统的后来各姓也记上，见 TianxiaSystem.NoteHouse)；
//   · 旧存档的记录没记各姓：同一国、受命时那一姓同名的算。
// 只认纯数据，TianxiaSystem.WasSovereign 从各天下取出来再问这里
public static class MandateLedger
{
    // holders：各天下眼下受天命的国；records：各天下历代共主(受命的国、受命时那一姓的名字、记下的各姓始祖宗族)；
    // kingdoms：这一朝的国(核心国，连同记下的旧核心)；house：这一姓的始祖宗族；names：这一姓的名字(本支、始祖)
    public static bool Held(IEnumerable<long> holders, IEnumerable<(long kingdom, string dynasty, ICollection<long> houses)> records,
        ICollection<long> kingdoms, long house, ICollection<string> names)
    {
        if (kingdoms != null && kingdoms.Count > 0 && holders != null)
            foreach (long holder in holders)
                if (holder > 0 && kingdoms.Contains(holder)) return true;
        if (records == null) return false;
        foreach ((long kingdom, string dynasty, ICollection<long> houses) in records)
        {
            if (houses != null && houses.Count > 0)
            {
                if (house > 0 && houses.Contains(house)) return true;
                continue;
            }
            if (kingdoms != null && kingdoms.Contains(kingdom) && !string.IsNullOrEmpty(dynasty) && names != null && names.Contains(dynasty))
                return true;
        }
        return false;
    }
}
