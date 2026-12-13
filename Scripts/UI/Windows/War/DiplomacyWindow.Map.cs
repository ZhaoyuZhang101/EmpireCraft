using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 外交界面的天下简图：底图、插旗见 Shell/WarMap，这里只定每国什么颜色、指着写什么、点了做什么：
//   · 总览：三种上色——态度(红到绿)、关系(本国、同一系、同盟、附属、宗主、有约、交战)、势力(帝国或宗主连同附属一个颜色)；
//     筛选、搜索同图联动，筛掉的归成一片灰；点一国选为对方；
//   · 双边：本国金、本国一系淡金，对方国色、对方一系压暗；点别的国家换对方；
//   · 体系图：按身份上色(宗主、帝国成员、朝贡国、附庸、殖民地)，一系之外一片灰；点一国把它设为焦点。
// 指着图上哪一国，图下那一行换成它的名字、态度、关系
public partial class DiplomacyWindow
{
    // 总览图的上色：0 态度、1 关系、2 势力
    private int _mapMode;

    private enum Relation { Self, Side, Ally, Subject, Overlord, Pact, War, None }

    internal static readonly Color32 RelSide = new(160, 138, 82, 255), RelAlly = new(79, 174, 98, 255), RelSubject = new(63, 167, 184, 255),
        RelOverlord = new(138, 111, 184, 255), RelPact = new(79, 127, 201, 255), RelWar = new(201, 80, 74, 255),
        RelNone = new(107, 112, 104, 255), RelColony = new(201, 138, 74, 255), RelOther = new(90, 140, 150, 255);

    private static Color32 RelationColor(Relation relation) => relation switch
    {
        Relation.Self => RealmMiniMap.OwnGold,
        Relation.Side => RelSide,
        Relation.Ally => RelAlly,
        Relation.Subject => RelSubject,
        Relation.Overlord => RelOverlord,
        Relation.Pact => RelPact,
        Relation.War => RelWar,
        _ => RelNone
    };

    // 态度色阶：−80 以下红、0 灰、+80 以上绿
    private static Color32 OpinionColor(int opinion) => opinion >= 0
        ? RealmMiniMap.Mix(RelNone, RelAlly, Mathf.Clamp01(opinion / 80f))
        : RealmMiniMap.Mix(RelNone, RelWar, Mathf.Clamp01(-opinion / 80f));

    private static string Colored(string text, Color32 color) => text.ColorString("#" + ColorUtility.ToHtmlStringRGB(color));
    private static string LegendOf(string key, Color32 color) => Colored(LM.Get(key), color);

    // 指着一国时的说明：名字 · 态度 · 关系
    private string Tell(Kingdom kingdom, string note = null)
    {
        var parts = new List<string> { kingdom.GetKingdomFullName() };
        if (kingdom == _focus) parts.Add(DiplomacyLedger.Standing(kingdom));
        else
        {
            int opinion = DiplomacyLedger.Opinion(_focus, kingdom);
            parts.Add(Colored(Signed(opinion), OpinionColor(opinion)));
            DiplomacyLedger.Tie tie = DiplomacyLedger.Ties(_focus, kingdom).FirstOrDefault();
            if (tie != null) parts.Add(tie.text.ColorString(tie.hex));
        }
        if (!string.IsNullOrEmpty(note)) parts.Add(note);
        return string.Join("  ", parts);
    }

    // 一系的名字：帝国之主写帝国名，别的写国名
    private static string BlocName(Kingdom top)
    {
        Empire empire = top?.GetEmpire();
        return empire != null && !empire.isRekt() && empire.CoreKingdom == top ? empire.GetEmpireName() : top?.GetKingdomName() ?? "";
    }

    private void DrawOverviewMap(Pane card)
    {
        var realms = new HashSet<Kingdom>(DiplomacyLedger.Realms());
        var listed = new HashSet<Kingdom>(_rows) { _focus };
        var dependents = new HashSet<Kingdom>(DiplomacyLedger.Dependents(_focus));
        HashSet<Kingdom> overlords = DiplomacyLedger.Overlords(_focus);
        Empire own = _focus.GetEmpire();

        Relation RelationOf(Kingdom kingdom)
        {
            if (kingdom == _focus) return Relation.Self;
            if (_focus.isEnemy(kingdom)) return Relation.War;
            if (overlords.Contains(kingdom)) return Relation.Overlord;
            // 帝国的成员算同一系，别的附属(附庸、殖民地、朝贡国)算附属
            if (dependents.Contains(kingdom)) return own != null && kingdom.GetEmpire() == own ? Relation.Side : Relation.Subject;
            if (DiplomacyLedger.SameBloc(_focus, kingdom)) return Relation.Side;
            if (DiplomacyLedger.Allied(_focus, kingdom)) return Relation.Ally;
            return DiplomacyLedger.Ties(_focus, kingdom).Count > 0 ? Relation.Pact : Relation.None;
        }

        Color32? Tone(Kingdom kingdom)
        {
            if (!realms.Contains(kingdom) || !listed.Contains(kingdom)) return null;
            if (_mapMode == 2)
            {
                Kingdom top = DiplomacyLedger.TopOf(kingdom) ?? kingdom;
                Color32 bloc = top == DiplomacyLedger.TopOf(_focus) ? RealmMiniMap.OwnGold : ShellArt.Nation(top);
                return kingdom == top ? bloc : RealmMiniMap.Mix(bloc, RealmMiniMap.Ink, 0.18f);
            }
            if (kingdom == _focus) return RealmMiniMap.OwnGold;
            if (_mapMode == 0) return OpinionColor(DiplomacyLedger.Opinion(_focus, kingdom));
            Relation relation = RelationOf(kingdom);
            return relation == Relation.None ? (Color32?)null : RelationColor(relation);
        }

        string legend = _mapMode switch
        {
            0 => string.Join("   ", LegendOf("diplomacy_map_hostile", RelWar), LegendOf("diplomacy_map_cool", RelNone), LegendOf("diplomacy_map_friendly", RelAlly)),
            1 => string.Join("  ", LegendOf("diplomacy_map_side", RelSide), LegendOf("diplomacy_map_ally", RelAlly), LegendOf("diplomacy_map_subject", RelSubject),
                LegendOf("diplomacy_map_overlord", RelOverlord), LegendOf("diplomacy_map_pact", RelPact), LegendOf("diplomacy_map_war", RelWar)),
            _ => LM.Get("dip_bloc_legend")
        };
        HashSet<Kingdom> near = DiplomacyLedger.NeighboursOf(_focus);
        WarMap.Draw(card, 0f, 0f, card.W, card.H, "diplomacy:overview:" + _focusId, new WarMap.Look
        {
            Focus = realms.Where(kingdom => kingdom == _focus || near.Contains(kingdom) || DiplomacyLedger.SameBloc(_focus, kingdom)).ToList(),
            Legend = legend, Tone = Tone, Group = _mapMode == 2 ? DiplomacyLedger.TopOf : null,
            Ring = kingdom => kingdom == _focus || kingdom == _other || _mapMode == 2 && DiplomacyLedger.SameBloc(_focus, kingdom),
            Flags = new[] { _focus, _other }.Where(Alive).ToList(), MoreFlags = 12,
            Tell = (kingdom, _) => Tell(kingdom, _mapMode == 2 ? BlocName(DiplomacyLedger.TopOf(kingdom)) : null),
            Pick = Choose
        });
    }

    private void DrawPairMap(Pane card)
    {
        Color32 theirs = ShellArt.Nation(_other), theirSide = RealmMiniMap.Mix(theirs, RealmMiniMap.QuietColor, 0.5f);
        int ours = 0, others = 0;
        foreach (Kingdom kingdom in DiplomacyLedger.Realms())
        {
            if (kingdom == _focus || DiplomacyLedger.SameBloc(_focus, kingdom)) ours++;
            else if (kingdom == _other || DiplomacyLedger.SameBloc(_other, kingdom)) others++;
        }
        WarMap.Draw(card, 0f, 0f, card.W, card.H, "diplomacy:pair:" + _focusId + ":" + _other.id, new WarMap.Look
        {
            Focus = new[] { _focus, _other },
            // 两国同在一系：对方算在本国这一边，对面只有它自己
            Legend = string.Format(LM.Get("diplomacy_map_sides_count"), ours, Mathf.Max(1, others)),
            Tone = kingdom => kingdom == _focus ? RealmMiniMap.OwnGold : kingdom == _other ? theirs : DiplomacyLedger.SameBloc(_focus, kingdom) ? RelSide
                : DiplomacyLedger.SameBloc(_other, kingdom) ? theirSide : (Color32?)null,
            Ring = kingdom => kingdom == _focus || kingdom == _other, Flags = new[] { _focus, _other }, MoreFlags = 4,
            Tell = (kingdom, _) => Tell(kingdom), Pick = Choose
        });
    }

    private static Color32 RoleColor(string key) => key switch
    {
        "self" => RealmMiniMap.OwnGold,
        "member" => RelSide,
        "tributary" => RelSubject,
        "vassal" => RelOverlord,
        "colony" => RelColony,
        _ => RelOther
    };

    private void DrawSystemMap(Pane card, Kingdom root, List<(Kingdom kingdom, int depth, string role, string key)> tree)
    {
        var roles = new Dictionary<Kingdom, (string key, string role)>();
        foreach ((Kingdom kingdom, int _, string role, string key) in tree) roles[kingdom] = (key, role);
        WarMap.Draw(card, 0f, 0f, card.W, card.H, "diplomacy:system:" + root.id, new WarMap.Look
        {
            Focus = roles.Keys.ToList(),
            Legend = string.Join("   ", new[] { "self", "member", "tributary", "vassal", "colony", "union", "subject" }.Where(key => roles.Values.Any(role => role.key == key))
                .Select(key => LegendOf(key == "self" ? "diplomacy_map_overlord" : "diplomacy_role_" + key, RoleColor(key)))),
            Tone = kingdom => roles.TryGetValue(kingdom, out (string key, string role) entry) ? RoleColor(entry.key) : (Color32?)null,
            Ring = kingdom => kingdom == _focus, Flags = new[] { root, _focus }, MoreFlags = 10,
            Tell = (kingdom, _) => Tell(kingdom, roles.TryGetValue(kingdom, out (string key, string role) entry) ? entry.role : null), Pick = Focus
        });
    }
}
