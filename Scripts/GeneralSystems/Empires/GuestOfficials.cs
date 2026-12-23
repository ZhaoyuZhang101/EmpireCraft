using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 子天下的人入中原做官(用户 2026-12-24 "子天下的人可以在中央做官")：所奉的律令王朝中枢出缺时，偶尔从称藩的子天下之国里挑一位
// 有科名或做过官、眼下闲居的人；换官窗口里也列得出这些人。上任就迁居京城，从此是朝里的人，文化、籍贯不变。
// 每次出缺多大机会、朝中至多几人见 GenealogyRules.json 的 vassal_court
public static class GuestOfficials
{
    private static GenealogyRules.VassalCourts Rules => GenealogyRules.Config.vassal_court;

    // 收外藩之人的官位：律令王朝中枢的朝官，后宫、君位、地方官不算；不是的返回 null
    private static Empire CourtOf(OfficeObject office)
    {
        if (office == null || office.is_local || office.IsHarem() || office.meta_object is not Kingdom core || core.isRekt()) return null;
        Empire empire = core.GetEmpire();
        return empire?.data != null && empire.CoreKingdom == core && core.GetRegime()?.type == RegimeType.LvLing &&
               !StateModernization.IsModernPower(core) && !VassalCourt.StyledAsKing(core) ? empire : null;
    }

    private static bool Serves(Kingdom home, Empire court) =>
        home?.data != null && SubTianxia.Is(home) && VassalCourt.LordOf(home) == court;

    // 可以挑人的各国(有朝堂的连同各道)；这个官位不收外藩之人的为空
    public static List<Kingdom> Sources(OfficeObject office)
    {
        Empire court = CourtOf(office);
        return court == null ? new List<Kingdom>() : VassalCourt.VassalsOf(court).Where(SubTianxia.Is)
            .SelectMany(home => home.IsEmpire() ? home.GetEmpire().kingdoms_list.ToList() : new List<Kingdom> { home })
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).Distinct().ToList();
    }

    // 这回出缺要不要到外藩挑
    public static bool Opens(OfficeObject office)
    {
        Empire court = CourtOf(office);
        return court != null && UnityEngine.Random.value < Rules.guest_chance && Serving(court) < Rules.guest_most;
    }

    private static int Serving(Empire court) => CourtSystem.CentralOffices(court)
        .Count(id => OfficeManager.Offices.TryGetValue(id, out OfficeObject office) && office?.GetHolder().Identity is { } person &&
                     SubTianxia.MainOf(person.culture).Length > 0);

    // 就任前(见 OfficeObject.SetActor、SetPerson)：外藩来的迁居京城，两边记一笔
    public static void Welcome(OfficeObject office, PersonView person)
    {
        Empire court = CourtOf(office);
        if (court == null || !person.Alive || person.IsKing || person.IsCityLeader) return;
        Kingdom home = SubTianxia.Core(person.Kingdom), core = court.CoreKingdom;
        if (home == null || home == core || !Serves(home, court) || core.capital?.data == null) return;
        string from = home.GetKingdomName(), post = office.GetName();
        person.MoveTo(core.capital);
        person.Note(string.Format(LM.Get("bio_guest_official"), from, court.GetEmpireName()));
        EventRecorder.Record(court, string.Format(LM.Get("guest_official_history"), from, person.Name, court.GetEmpireName(), post), logKingdom: core);
    }
}
