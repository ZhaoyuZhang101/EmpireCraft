using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 宗族窗口改名，两种改法由人挑：只改宗族的称呼(族人姓氏不动)；或族人一起改姓(在世的本宗族人，嫁入的、妾不动；史书里的旧名不动)。
// 改过的记在宗族上：称呼记 custom_name(显示名、郡望照它)；改过姓的记 custom_surname，读档修正不再按始祖、故人的姓改回(见 SurnameInheritanceSystem.RepairClanNames)
public static class ClanRename
{
    private static readonly char[] Gaps = { ' ', '\u200A', '\u2009', '\u3000' };

    // 眼下抬头上的称呼(有郡望的世家写郡望)
    public static string Shown(SpecificClan clan) => clan == null ? "" : GentrySystem.IsLanded(clan) ? GentrySystem.JunWang(clan) : clan.GetDisplayName();

    // 只改称呼
    public static bool Title(SpecificClan clan, string typed)
    {
        string name = typed?.Trim() ?? "";
        if (clan == null || name.Length == 0 || name == Shown(clan)) return false;
        clan.custom_name = name;
        return true;
    }

    // 打的称呼里的姓：中日韩文去掉打头的郡望城名、末尾的"宗族""氏""家"这类字；拼音文字取头一个不是"Clan""House"的词("of"往后是郡望)。
    // 拆不出(太长、带空格)回空串
    public static string SurnameIn(SpecificClan clan, string typed)
    {
        string text = typed?.Trim() ?? "";
        if (clan == null || text.Length == 0) return "";
        string clanWord = LM.Get("specific_clan"), vanillaWord = LM.Get("Clan");
        if (text[0] >= 0x2E80)
        {
            string seat = GentrySystem.Seat(clan)?.GetCityName();
            if (!string.IsNullOrEmpty(seat) && text.Length > seat.Length && text.StartsWith(seat, StringComparison.Ordinal)) text = text.Substring(seat.Length);
            // "王氏家族"这类叠着写的一层层去
            string[] tails = new[] { clanWord, "氏族", "家族", vanillaWord, "氏", "家" }.Where(tail => !string.IsNullOrEmpty(tail)).Distinct().OrderByDescending(tail => tail.Length).ToArray();
            for (bool cut = true; cut;)
            {
                cut = false;
                text = text.Trim(Gaps);
                foreach (string tail in tails)
                {
                    if (text.Length <= tail.Length || !text.EndsWith(tail, StringComparison.Ordinal)) continue;
                    text = text.Substring(0, text.Length - tail.Length);
                    cut = true;
                    break;
                }
            }
            return text.Length is >= 1 and <= 4 && text.IndexOfAny(Gaps) < 0 ? text : "";
        }
        // "Smith of York"取 of 前头的；"House of Tudor"前头只有虚词，取 of 后头的
        string[] filler = { clanWord, vanillaWord, "clan", "house", "family", "the" };
        bool Word(string word) => !filler.Any(skip => string.Equals(word, skip, StringComparison.OrdinalIgnoreCase));
        string[] words = text.Split(Gaps, StringSplitOptions.RemoveEmptyEntries);
        int of = Array.FindIndex(words, word => string.Equals(word, "of", StringComparison.OrdinalIgnoreCase));
        return (of < 0 ? words : words.Take(of)).Where(Word).FirstOrDefault()
               ?? (of < 0 ? null : words.Skip(of + 1).Where(Word).FirstOrDefault()) ?? "";
    }

    // 打的称呼拆得出、又和本族眼下的姓不同的新姓(问要不要族人一起改姓时用)；没有回空串
    public static string NewSurname(SpecificClan clan, string typed)
    {
        string surname = SurnameIn(clan, typed);
        // 天皇家没有姓(见 JapanCourt)
        if (clan == null || surname.Length == 0 || JapanCourt.IsHouse(clan)) return "";
        string oldShi = (clan.shi ?? "").TrimEnd('氏');
        return surname == (clan.name ?? "") && (oldShi.Length == 0 || surname == oldShi) ? "" : surname;
    }

    // 跟着本族改姓的人：在世的本宗族人(嫁入的、妾不算)，姓是本族的姓(或氏)的
    public static List<PersonalClanIdentity> Bearers(SpecificClan clan)
    {
        if (clan == null) return new List<PersonalClanIdentity>();
        string old = clan.name ?? "", oldShi = (clan.shi ?? "").TrimEnd('氏');
        return clan.LivingPeople.Where(person => person != null && person.is_main && !person.is_concubine).Where(person =>
        {
            string now = SurnameInheritanceSystem.SurnameOf(person) ?? "";
            return now.Length == 0 || now == old || oldShi.Length > 0 && now == oldShi;
        }).ToList();
    }

    // 族人一起改姓：宗族的姓(有氏的连氏)换成打的里拆出的姓，Bearers 跟着改；称呼照姓重拼，拼出来对不上打的就记打的。
    // 返回改了几个人(没有新姓答 -1)
    public static int Surname(SpecificClan clan, string typed)
    {
        string surname = NewSurname(clan, typed);
        if (surname.Length == 0) return -1;
        List<PersonalClanIdentity> bearers = Bearers(clan);
        // 族谱记下本姓(见 LineageBook；手改的只记不自动复)
        LineageBook.NoteSurnameChange(clan, surname, LineageBook.Manual);
        foreach (PersonalClanIdentity person in bearers)
        {
            PersonView view = PersonView.Of(person);
            view.SetSurname(surname);
            person.surname = surname;
            if (view.Record != null) view.Record.name = person.name;
            PersonRename.SyncReigns(view.Id, person.name);
        }
        clan.name = surname;
        if (!string.IsNullOrEmpty(clan.shi)) clan.shi = clan.shi.EndsWith("氏", StringComparison.Ordinal) ? surname + "氏" : surname;
        clan.custom_surname = true;
        clan.custom_name = "";
        string shown = Shown(clan), name = typed.Trim();
        if (shown != name && !shown.Contains(surname)) clan.custom_name = name;
        SpecificClanManager.SyncAllVanillaClanNames();
        return bearers.Count;
    }
}
