using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 谥号背后的朝政(评判与用字见 PosthumousRules、PosthumousNameGenerator)：
//   · 谥议(Debate)：先帝身后，朝臣按一生功过拟谥，今上定夺——子孙为父祖讳，得位不正的贬抑前君，权臣当国则由权臣说了算。
//     改了口气的(恶谥改平谥之类)记下原拟与由头，写进史书，失一点人心；
//   · 追尊(HonorAncestors)：开国之君追尊没做过皇帝的父、祖；旁支入继的也追尊生父，但有违礼法，要正统够高，还折损正统；
//   · 改谥(Revise)：皇帝的决议。谥号与一生功过不符的先帝，后世可以平反改美谥，也可以追夺庙号。每位君主至多改一次，每位先帝至多被改一次。
public static class PosthumousCourt
{
    private static readonly HashSet<string> SeizedNotes = new()
    {
        PrinceStruggleSystem.NoteDeposed, PrinceStruggleSystem.NoteCoup, PrinceStruggleSystem.NoteStrife, PrinceStruggleSystem.NotePalaceCoup,
        PrinceStruggleSystem.NoteUsurp, PrinceStruggleSystem.NoteMilitaryCoup, PrinceStruggleSystem.NoteEnthroned
    };

    // 这样上台的，君位是从上一位手里夺来的
    public static bool Seized(string note) => !string.IsNullOrEmpty(note) && SeizedNotes.Contains(note);

    private static PosthumousRules Rules => PosthumousRules.Config;

    #region 谥议

    public static PosthumousNameGenerator.Result Debate(Empire empire, EmpireCraftHistory reign, Actor conferrer)
    {
        PosthumousNameGenerator.Result draft = PosthumousNameGenerator.Decide(empire, reign);
        (int lean, string kind, string who) = Lean(empire, reign, conferrer);
        if (lean == 0) return draft;
        PosthumousNameGenerator.Result settled = PosthumousNameGenerator.Decide(empire, reign, lean);
        // 口气没变的照朝臣所拟
        if (settled.tone == draft.tone) return draft;
        settled.draft = draft.shi;
        settled.lean = kind;
        empire.RecordHistory(directContent: string.Format(LM.Get("posthumous_debate_" + kind), reign.emperor, LM.Get(draft.shi), who, LM.Get(settled.shi)),
            actorId: conferrer.data.id);
        if (Rules.overrule_mandate > 0) empire.AddMandate(-Rules.overrule_mandate);
        return settled;
    }

    private static (int lean, string kind, string who) Lean(Empire empire, EmpireCraftHistory reign, Actor conferrer)
    {
        // 权臣当国：先帝也是受制于人的，乐得送个好名声；亲政过的，借谥号压一压皇室
        if (empire.data.is_been_controlled)
        {
            PersonView minister = empire.GetPowerfulMinisterPerson();
            if (minister.Exists) return (reign.was_controlled ? Rules.lean_minister_puppet : Rules.lean_minister, "minister", minister.Name);
        }
        string name = conferrer.getName();
        EmpireCraftHistory current = empire.data.currentHistory;
        List<EmpireCraftHistory> history = empire.data.history;
        bool predecessor = history.LastOrDefault(item => item != null && !item.is_republic) == reign;
        if (predecessor && current != null && Seized(current.succession_note)) return (Rules.lean_hostile, "hostile", name);
        PersonalClanIdentity dead = Empire.ReignPerson(reign), heir = conferrer.GetPersonalIdentity();
        if (dead == null || heir == null || heir.father <= 0) return (0, "", "");
        if (heir.father == dead.id || SpecificClanManager.getPerson(heir.father)?.father == dead.id)
            return (Rules.lean_filial, "filial", name);
        return (0, "", "");
    }

    #endregion

    #region 追尊父祖

    public static void HonorAncestors(Empire empire)
    {
        try
        {
            EmpireCraftHistory reign = empire?.data?.currentHistory;
            if (reign == null || reign.is_republic || !empire.AllowsPosthumousNames()) return;
            PersonView emperor = empire.EmperorPerson;
            PersonalClanIdentity self = emperor.Identity;
            if (!emperor.Alive || self == null || empire.data.ancestors_honored_by == self.id) return;
            PersonalClanIdentity father = self.father > 0 ? SpecificClanManager.getPerson(self.father) : null;
            if (father == null || Reigned(father))
            {
                empire.data.ancestors_honored_by = self.id;
                HonorFounderLine(empire, self);
                return;
            }
            // 生父健在：等他身后再说
            if (father.is_alive) return;
            bool founder = empire.IsFoundingEmperorHistory(reign);
            // 旁支入继，朝议不许：正统够高才压得住
            if (!founder && empire.Mandate < Rules.collateral_mandate) return;
            empire.data.ancestors_honored_by = self.id;
            var used = new HashSet<string>();
            string title = Honor(empire, father, used);
            if (title == null) return;
            PersonalClanIdentity grandfather = founder && father.father > 0 ? SpecificClanManager.getPerson(father.father) : null;
            string elder = grandfather is { is_alive: false } && !Reigned(grandfather) ? Honor(empire, grandfather, used) : null;
            string text = elder != null
                ? string.Format(LM.Get("posthumous_honor_two"), emperor.Name, father.name, title, grandfather.name, elder)
                : string.Format(LM.Get(founder ? "posthumous_honor_father" : "posthumous_honor_collateral"), emperor.Name, father.name, title);
            empire.AddMandate(founder ? Rules.founder_honor_mandate : -Rules.collateral_cost);
            // LogEventMessage 连史书一起记
            TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][谥号] 追尊父祖失败: {exception.Message}");
        }
    }

    // 开国之君在位时没来得及追尊父、祖的(剧本里早已过世的开国之君)，由后来的君主补上
    private static void HonorFounderLine(Empire empire, PersonalClanIdentity self)
    {
        EmpireCraftHistory first = PosthumousNameGenerator.CurrentDynasty(empire).FirstOrDefault();
        PersonalClanIdentity founder = first == null ? null : Empire.ReignPerson(first);
        if (founder == null || founder.id == self.id) return;
        var used = new HashSet<string>();
        PersonalClanIdentity ancestor = founder;
        for (int i = 0; i < 2; i++)
        {
            ancestor = ancestor.father > 0 ? SpecificClanManager.getPerson(ancestor.father) : null;
            if (ancestor == null || ancestor.is_alive || !string.IsNullOrWhiteSpace(ancestor.posthumous_name) || Reigned(ancestor)) return;
            string title = Honor(empire, ancestor, used);
            if (title == null) return;
            TranslateHelper.LogEventMessage(string.Format(LM.Get(i == 0 ? "posthumous_honor_late_father" : "posthumous_honor_late_grandfather"), self.name, founder.name, ancestor.name, title), empire.CoreKingdom);
        }
    }

    private static string Honor(Empire empire, PersonalClanIdentity ancestor, HashSet<string> used)
    {
        List<string> keys = Rules.honored_shi.Select(PosthumousNameGenerator.ShiKey).Where(key => key != null && !used.Contains(key)).ToList();
        if (keys.Count == 0) return null;
        // 按人取字，同一个人每次算都一样
        string key = keys[(int)((ulong)ancestor.id % (ulong)keys.Count)];
        used.Add(key);
        string title = empire.GetEmpireName() + LM.Get(key) + LM.Get(VassalCourt.IsCourt(empire) ? "default_peerages_2" : "emperor_suffix_long");
        ancestor.posthumous_name = title;
        ancestor.RecordPersonalHistory(string.Format(LM.Get("posthumous_honor_personal"), title));
        return title;
    }

    // 生前做过皇帝(哪一朝都算)：自有庙号谥号，不另追尊
    private static bool Reigned(PersonalClanIdentity person)
    {
        bool Same(EmpireCraftHistory reign) => reign != null && !reign.is_republic &&
            (reign.identity_id > 0 ? reign.identity_id == person.id : person.actor_id > 0 && reign.id == person.actor_id);
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && (Same(empire.data.currentHistory) || empire.data.history?.Any(Same) == true)) return true;
        return ModClass.ALL_HISTORY_DATA.Values.Any(reigns => reigns?.Any(Same) == true);
    }

    #endregion

    #region 改谥

    // 本朝谥号与一生功过最不相称的一位先帝，没有返回空。fair 为应得的口气
    private static EmpireCraftHistory Misjudged(Empire empire, out int fair, out int given)
    {
        fair = given = 0;
        EmpireCraftHistory found = null;
        int widest = 0;
        foreach (EmpireCraftHistory reign in PosthumousNameGenerator.CurrentDynasty(empire))
        {
            // 剧本前史、没有在位统计的旧页，无从重议；改过一次的不再改
            if (string.IsNullOrEmpty(reign.shihao_name) || reign.start_cities < 0 || !string.IsNullOrEmpty(reign.shi_former) ||
                reign.shihao_name == PosthumousNameGenerator.ScriptedTitle) continue;
            ReignFacts facts = PosthumousNameGenerator.Facts(empire, reign);
            if (facts.Founder || facts.Last) continue;
            int due = Rules.Judge(facts).Tone, has = PosthumousRules.ToneOf(LM.Get(reign.shihao_name));
            // 早夭、失位得的哀谥名副其实；只管好坏颠倒的
            if (due == -2 || due == has) continue;
            // 平谥与美谥差得不多，不值得翻案
            if (due >= 0 && has >= 0) continue;
            if (due == -1 && has < 0) continue;
            int gap = Math.Abs(due - has);
            if (gap <= widest) continue;
            (widest, found, fair, given) = (gap, reign, due, has);
        }
        return found;
    }

    public static bool CanRevise(Kingdom kingdom)
    {
        Empire empire = kingdom?.GetEmpire();
        if (empire?.data == null || empire.CoreKingdom != kingdom || !empire.AllowsPosthumousNames()) return false;
        PersonView emperor = empire.EmperorPerson;
        if (!emperor.Alive || !emperor.Adult || empire.data.is_been_controlled || empire.Mandate < Rules.revise_mandate) return false;
        if (emperor.Identity == null || empire.data.posthumous_revised_by == emperor.Identity.id) return false;
        return Misjudged(empire, out _, out _) != null;
    }

    public static bool Revise(Empire empire, Actor emperor)
    {
        if (empire?.data == null || emperor?.data == null) return false;
        EmpireCraftHistory reign = Misjudged(empire, out int fair, out int given);
        if (reign == null) return false;
        bool restore = fair > given;
        string formerShi = LM.Get(reign.shihao_name);
        string formerTemple = string.IsNullOrEmpty(reign.miaohao_name) ? "" : LM.Get(reign.miaohao_name) + LM.Get(reign.miaohao_suffix);
        PosthumousNameGenerator.Result names = PosthumousNameGenerator.Decide(empire, reign);
        if (restore && !names.HasTemple && formerTemple.Length > 0)
        {
            names.miao = reign.miaohao_name;
            names.miao_suffix = reign.miaohao_suffix;
        }
        if (!restore) names.miao = names.miao_suffix = "";
        PosthumousNameGenerator.Assign(empire, reign, names);
        reign.shi_former = formerTemple.Length > 0 ? formerTemple + " · " + formerShi : formerShi;
        // 同一人几度在位的几页跟着改
        foreach (EmpireCraftHistory part in empire.data.history)
        {
            if (part == null || part == reign || reign.identity_id <= 0 || part.identity_id != reign.identity_id) continue;
            PosthumousNameGenerator.Assign(empire, part, names);
            part.shihao_long = reign.shihao_long;
            part.shi_former = reign.shi_former;
        }
        empire.data.posthumous_revised_by = emperor.GetPersonalIdentity()?.id ?? -1L;
        empire.AddMandate(restore ? Rules.restore_mandate : Rules.strip_mandate);
        string shi = LM.Get(reign.shihao_name);
        string temple = string.IsNullOrEmpty(reign.miaohao_name) ? "" : LM.Get(reign.miaohao_name) + LM.Get(reign.miaohao_suffix);
        string text = restore
            ? string.Format(LM.Get(temple.Length > 0 && temple != formerTemple ? "posthumous_revise_restore_temple" : "posthumous_revise_restore"),
                emperor.getName(), reign.emperor, formerShi, shi, temple)
            : string.Format(LM.Get(formerTemple.Length > 0 ? "posthumous_revise_strip_temple" : "posthumous_revise_strip"),
                emperor.getName(), reign.emperor, formerShi, shi, formerTemple);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
        return true;
    }

    #endregion
}
