using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 历朝：一朝一张卡，两列——起止、亲疏、在那一朝的中枢、后妃、世爵、抄没，和那一朝里做过的事(见 GentrySystem.Bonds)
public partial class SpecificClanWindow
{
    private const int DynastyDeeds = 8;

    private void DrawDynasties(Pane page)
    {
        List<GentryBond> bonds = (_sc.bonds ?? new List<GentryBond>()).OrderByDescending(bond => bond.Active).ThenByDescending(bond => bond.until).ToList();
        RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[] { (string.Format(LM.Get("clan_dynasties_chip"), bonds.Count), true, null) });
        if (bonds.Count == 0)
        {
            page.Card(0f, Top, page.W, BodyH).Empty("calendar", LM.Get(GentrySystem.IsLanded(_sc) ? "clan_dynasties_waiting" : "clan_dynasties_none"));
            return;
        }
        ILookup<GentryBond, PersonalHistoryRecord> found = Deeds().ToLookup(record => GentrySystem.BondAt(_sc, record.timestamp, record.empire_id));
        Dictionary<GentryBond, List<PersonalHistoryRecord>> deeds = bonds.Distinct().ToDictionary(bond => bond, bond => found[bond].ToList());
        float Tall(GentryBond bond)
        {
            int count = deeds[bond].Count, rows = Mathf.Max(1, Mathf.Min(DynastyDeeds, count) + (count > DynastyDeeds ? 1 : 0));
            return 18f + 36f + 38f + rows * PeopleKit.TimeStep;
        }
        // 两列各往下摆，哪列短就往哪列放
        var spots = new List<(GentryBond bond, int column, float y)>();
        var ends = new float[2];
        foreach (GentryBond bond in bonds)
        {
            int column = ends[0] <= ends[1] ? 0 : 1;
            spots.Add((bond, column, ends[column]));
            ends[column] += Tall(bond) + Gap;
        }
        Pane body = page.Scroll(0f, Top, page.W, BodyH, Mathf.Max(ends[0], ends[1]), "clan_dynasties");
        float width = (body.W - Gap) / 2f;
        foreach ((GentryBond bond, int column, float y) in spots) DrawDynasty(body, column * (width + Gap), y, width, Tall(bond), bond, deeds[bond]);
    }

    private void DrawDynasty(Pane body, float x, float y, float width, float height, GentryBond bond, List<PersonalHistoryRecord> deeds)
    {
        CompanyRealm realm = bond.Active ? GentrySystem.RealmOf(bond) : null;
        float regard = realm != null && GentrySystem.BondWith(_sc, realm) == bond ? GentrySystem.Regard(_sc, realm) : GentrySystem.Regard(bond);
        // 做过独立王国的一朝，出仕的也有城守
        bool local = bond.kingdom_id >= 0;
        (string stance, Color32 tone) = StanceText(GentryBondRules.Stance(regard));
        Sprite flag = realm?.Core != null ? KingdomFlagSystem.FlagPicture(realm.Core) : null;
        Pane card = body.Card(x, y, width, height, bond.name, flag != null ? flag : ShellArt.Icon("crown"), bond.Active
            ? string.Format(LM.Get("clan_dynasty_now"), Year(bond.since)) : string.Format(LM.Get("clan_dynasty_span"), Year(bond.since), Year(bond.until)), bond.Active);
        float at = 0f;
        void Fact(string icon, string text, Color32 color, string tip)
        {
            float room = card.W - at - 31f;
            if (room < 30f) return;
            float wide = card.IconText(icon, text, at, 0f, color, 15f, room);
            card.Hit(at, 0f, wide, 28f, null, tip);
            at += wide + 12f;
        }
        // 亲疏后面跟分量最重的那一桩
        BondMark chief = GentrySystem.LiveMarks(bond).Select(entry => entry.mark).FirstOrDefault();
        Fact("seal", stance + (chief == null ? "" : "·" + LM.Get("gentry_bond_" + chief.key)), tone, $"{stance} {Signed(regard)}");
        bool plain = bond.court.Count == 0 && bond.consorts <= 0 && string.IsNullOrEmpty(bond.peerage) && bond.seizures <= 0;
        if (bond.court.Count > 0)
            Fact("hu", bond.court.Count.ToString(), ShellColors.Cyan, string.Format(LM.Get(local ? "clan_dynasty_posts" : "clan_dynasty_court"), bond.court.Count));
        if (bond.consorts > 0) Fact("phoenix", bond.consorts.ToString(), ShellColors.Gold, string.Format(LM.Get("clan_dynasty_consorts"), bond.consorts));
        if (bond.seizures > 0) Fact("chain", bond.seizures.ToString(), ShellColors.Red, string.Format(LM.Get("clan_dynasty_seizures"), bond.seizures));
        if (!string.IsNullOrEmpty(bond.peerage)) Fact("imperial_seal", bond.peerage, ShellColors.Purple, LM.Get("clan_pedigree_peerage"));
        if (plain) Fact("hu", LM.Get(local ? "clan_dynasty_plain_posts" : "clan_dynasty_plain"), ShellColors.Muted, null);

        if (deeds.Count == 0)
        {
            card.Text(LM.Get("clan_dynasty_quiet"), 0f, 34f, card.W, 30f, ShellColors.Muted, 14f);
            return;
        }
        int shown = Mathf.Min(DynastyDeeds, deeds.Count);
        for (int i = 0; i < shown; i++) DeedRow(card, 36f + i * PeopleKit.TimeStep, card.W, deeds[i]);
        if (deeds.Count > shown)
            card.Text(string.Format(LM.Get("clan_chronicle_more"), deeds.Count - shown), 0f, 36f + shown * PeopleKit.TimeStep, card.W, 26f, ShellColors.Muted, 13f);
    }
}
