using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 从一国看别国是什么关系：外交窗口的关系图、地图上的邦交图层(见 Layer.RelationMap)共用一套判定与颜色
public enum RealmRelation { Self, Side, Ally, Subject, Overlord, Pact, War, None }

public static class RealmRelations
{
    // 同一系、同盟、附属、宗主、有约、交战、无往来
    public const string SelfHex = "#E8BC55", SideHex = "#A08A52", AllyHex = "#4FAE62", SubjectHex = "#3FA7B8", OverlordHex = "#8A6FB8",
        PactHex = "#4F7FC9", WarHex = "#C9504A", NoneHex = "#6B7068";

    public static string Hex(RealmRelation relation) => relation switch
    {
        RealmRelation.Self => SelfHex,
        RealmRelation.Side => SideHex,
        RealmRelation.Ally => AllyHex,
        RealmRelation.Subject => SubjectHex,
        RealmRelation.Overlord => OverlordHex,
        RealmRelation.Pact => PactHex,
        RealmRelation.War => WarHex,
        _ => NoneHex
    };

    public static string Key(RealmRelation relation) => relation switch
    {
        RealmRelation.Self => "relation_layer_self",
        RealmRelation.Side => "diplomacy_map_side",
        RealmRelation.Ally => "diplomacy_map_ally",
        RealmRelation.Subject => "diplomacy_map_subject",
        RealmRelation.Overlord => "diplomacy_map_overlord",
        RealmRelation.Pact => "diplomacy_map_pact",
        RealmRelation.War => "diplomacy_map_war",
        _ => "relation_layer_none"
    };

    // 铭牌上名字前标关系的那个字
    public static string MarkKey(RealmRelation relation) => "relation_mark_" + relation.ToString().ToLowerInvariant();

    // 从 focus 看各国(附属、宗主名单先取好，逐国问不再重算)
    public static Func<Kingdom, RealmRelation> From(Kingdom focus)
    {
        var dependents = new HashSet<Kingdom>(DiplomacyLedger.Dependents(focus));
        HashSet<Kingdom> overlords = DiplomacyLedger.Overlords(focus);
        Empire own = focus.GetEmpire();
        return kingdom =>
        {
            if (kingdom == focus) return RealmRelation.Self;
            if (focus.isEnemy(kingdom)) return RealmRelation.War;
            if (overlords.Contains(kingdom)) return RealmRelation.Overlord;
            // 帝国的成员算同一系，别的附属(附庸、殖民地、朝贡国)算附属
            if (dependents.Contains(kingdom)) return own != null && kingdom.GetEmpire() == own ? RealmRelation.Side : RealmRelation.Subject;
            if (DiplomacyLedger.SameBloc(focus, kingdom)) return RealmRelation.Side;
            if (DiplomacyLedger.Allied(focus, kingdom)) return RealmRelation.Ally;
            return DiplomacyLedger.Ties(focus, kingdom).Count > 0 ? RealmRelation.Pact : RealmRelation.None;
        };
    }

    // 一家之首：先认宗主、帝国之主，它入了同盟就认盟主(盟里国力最强的)
    public static Kingdom HeadOf(Kingdom kingdom)
    {
        Kingdom top = DiplomacyLedger.TopOf(kingdom) ?? kingdom;
        return top.hasAlliance() && AllianceChronicle.Leader(top.getAlliance()) is Kingdom leader ? leader : top;
    }
}
