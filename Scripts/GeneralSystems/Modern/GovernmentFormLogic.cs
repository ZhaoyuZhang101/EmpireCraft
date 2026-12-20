namespace EmpireCraft.Scripts.GeneralSystems;

// 政制的纯判定(只依赖 System，便于单测；取数见 GovernmentForm)。
// 四根轴：元首(谁当国家元首、怎么来)、结构(单一/联邦/邦联，只给有宪法的国家)、掌权(实际谁说了算)、过渡(临时、革命政府)。
// 主名取最要紧的一项：过渡 > 军管 > 君主国按元首 > 共和国按掌权(独裁、一党、寡头、直接民主) > 邦联 > 按元首拼「某某共和国」。
public enum GovHead
{
    None, AbsoluteMonarch, SemiConstitutional, ConstitutionalMonarch, FeudalMonarch, ElectiveMonarch, Tribal, Principate,
    Presidential, Parliamentary, SemiPresidential, Congress, Assembly, MilitaryCouncil, Senate, Governor, Shogun
}

public enum GovStructure { None, Unitary, Federal, Confederal }

public enum GovPower { None, Monarch, Nobility, Democracy, OneParty, Dictatorship, MilitaryGovernment, MilitaryJunta, Oligarchy }

public enum GovTransition { None, Revolutionary, Provisional }

// 判定要的事实(GovernmentForm.Facts 从游戏里取)
public struct GovFacts
{
    public bool Monarchy, Republic, Tribal, Principate, Colonial, Company, Transmigrant, ClassicalRepublic, Senate;
    public bool Feudal, Shogunate, Elective, Constitutional, Responsible;
    public bool Provisional, Transitioning;
    public int Origin;              // 1 革命 2 和平 0 不知道
    public int JuntaMembers;        // 军管将领数，0 = 不是军管
    public bool OneParty, PersonalRule, Democratic, NoParties;
    public float Autocracy, DictatorLine;
    public bool PropertySuffrage;   // 没有普选(财产选举权或没有选举权)
    public int Cities, DirectDemocracyCities;
    public bool HasConstitution;
    public GovHead Executive;       // 共和国的权力中心折成元首一轴(总统/议会/半总统/代表大会/公民议政)
    public GovStructure Structure;  // 有宪法时的央地关系
}

public struct GovResult
{
    public GovHead Head;
    public GovStructure Structure;
    public GovPower Power;
    public GovTransition Transition;
    // 主名键：gov_form_<Key>；拼出来的共和国是 republic_<元首>(结构另作前缀)
    public string Key;
}

public static class GovernmentFormLogic
{
    public static GovResult Decide(GovFacts f)
    {
        var r = new GovResult { Structure = f.HasConstitution ? f.Structure : GovStructure.None };
        if (f.Provisional || f.Transitioning)
            r.Transition = f.Origin == 1 ? GovTransition.Revolutionary : GovTransition.Provisional;
        // —— 元首 ——
        if (f.JuntaMembers > 0) r.Head = GovHead.MilitaryCouncil;
        else if (f.Colonial) r.Head = GovHead.Governor;
        else if (f.Company || f.Transmigrant) r.Head = GovHead.Senate;
        else if (f.Monarchy && !f.Republic)
        {
            if (f.Shogunate) r.Head = GovHead.Shogun;
            else if (f.Principate) r.Head = GovHead.Principate;
            else if (f.Constitutional) r.Head = f.Responsible ? GovHead.ConstitutionalMonarch : GovHead.SemiConstitutional;
            else if (f.Elective) r.Head = GovHead.ElectiveMonarch;
            else if (f.Tribal) r.Head = GovHead.Tribal;
            else if (f.Feudal) r.Head = GovHead.FeudalMonarch;
            else r.Head = GovHead.AbsoluteMonarch;
        }
        else if (f.ClassicalRepublic)
            r.Head = f.Senate || f.Cities > f.DirectDemocracyCities ? GovHead.Senate : GovHead.Assembly;
        else r.Head = f.Executive == GovHead.None ? GovHead.Presidential : f.Executive;
        // —— 掌权 ——
        if (f.JuntaMembers > 0) r.Power = f.JuntaMembers == 1 ? GovPower.MilitaryGovernment : GovPower.MilitaryJunta;
        else if (r.Head == GovHead.Shogun) r.Power = GovPower.MilitaryGovernment;
        else if (r.Head is GovHead.Senate or GovHead.Governor) r.Power = GovPower.Oligarchy;
        else if (f.Monarchy && !f.Republic)
            r.Power = r.Head == GovHead.ConstitutionalMonarch ? GovPower.Democracy
                : r.Head is GovHead.FeudalMonarch or GovHead.ElectiveMonarch or GovHead.Tribal ? GovPower.Nobility
                : GovPower.Monarch;
        else if (r.Head == GovHead.Assembly) r.Power = GovPower.Democracy;
        else if (f.PersonalRule && f.Autocracy >= f.DictatorLine || f.NoParties) r.Power = GovPower.Dictatorship;
        else if (f.OneParty) r.Power = GovPower.OneParty;
        else if (f.PropertySuffrage || !f.Democratic) r.Power = GovPower.Oligarchy;
        else r.Power = GovPower.Democracy;
        r.Key = MainKey(r);
        return r;
    }

    private static string MainKey(GovResult r)
    {
        if (r.Transition == GovTransition.Revolutionary) return "revolutionary";
        if (r.Transition == GovTransition.Provisional) return "provisional";
        if (r.Head == GovHead.Shogun) return "shogunate";
        switch (r.Power)
        {
            case GovPower.MilitaryGovernment: return "military_government";
            case GovPower.MilitaryJunta: return "military_junta";
        }
        switch (r.Head)
        {
            case GovHead.Governor: return "colonial";
            case GovHead.AbsoluteMonarch: return "absolute_monarchy";
            case GovHead.SemiConstitutional: return "semi_constitutional";
            case GovHead.ConstitutionalMonarch: return "constitutional_monarchy";
            case GovHead.FeudalMonarch: return "feudal_monarchy";
            case GovHead.ElectiveMonarch: return "elective_monarchy";
            case GovHead.Tribal: return "tribal";
            case GovHead.Principate: return "principate";
            case GovHead.Assembly: return "direct_democracy";
        }
        switch (r.Power)
        {
            case GovPower.Dictatorship: return "dictatorship";
            case GovPower.OneParty: return "one_party";
            case GovPower.Oligarchy: return "oligarchy";
        }
        if (r.Structure == GovStructure.Confederal) return "confederation";
        return r.Head switch
        {
            GovHead.Parliamentary => "republic_parliamentary",
            GovHead.SemiPresidential => "republic_semi_presidential",
            GovHead.Congress => "republic_congress",
            _ => "republic_presidential"
        };
    }

    // 国名末尾的君主称号(剧本把称号写进了国名，如「某某王国」)：长的在前，免得「联合王国」先认成「王国」
    public static readonly string[] MonarchTitles =
    {
        "联合王国", "大公国", "苏丹国", "酋长国", "王国", "帝国", "汗国", "公国",
        "聯合王國", "大公國", "蘇丹國", "酋長國", "王國", "帝國", "汗國", "公國"
    };

    public static string MonarchTitle(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        string trimmed = name.Trim();
        foreach (string title in MonarchTitles)
            if (trimmed.Length - title.Length >= 2 && trimmed.EndsWith(title, global::System.StringComparison.Ordinal)) return title;
        return null;
    }

    // 剥掉称号以后的国名；不带称号的原样
    public static string StripMonarchTitle(string name)
    {
        string title = MonarchTitle(name);
        return title == null ? name : name.Trim().Substring(0, name.Trim().Length - title.Length).Trim();
    }

    // 自定国名的后缀：另设了后缀的照旧；国名带君主称号、国家已是共和国的接执政理念的国号后缀(称号由国体字样合并剥掉)；其余不加
    public static string RepublicTail(string name, string customSuffix, bool republic, string ideologySuffix) =>
        !string.IsNullOrWhiteSpace(customSuffix) ? customSuffix
        : republic && !string.IsNullOrWhiteSpace(ideologySuffix) && MonarchTitle(name) != null ? ideologySuffix
        : customSuffix;

    // 拼出来的共和国要不要冠「联邦」
    public static bool FederalPrefix(GovResult r) =>
        r.Structure == GovStructure.Federal && r.Key != null && r.Key.StartsWith("republic_");
}
