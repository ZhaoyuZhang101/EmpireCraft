using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国旗、党徽用旗库里的旗(规则见 FlagShelf.Issue)
public static partial class KingdomFlagSystem
{
    // 哪一国照旗库的第几版看过了
    private static readonly Dictionary<long, int> Looked = new();
    private static readonly Dictionary<(long realm, string ideology), (string key, Sprite badge)> PartyBadges = new();

    // 政党会有的理念(旗库里给旗挑理念用)
    public static IEnumerable<string> PartyIdeologies => IdeologyNames.Keys.Select(ideology => ideology.ToString());

    // 执政理念：执政党的，没有执政党的共和国看建国理念；君主自己的信念不算
    private static string Ruling(Kingdom realm)
    {
        Empire empire = realm.IsEmpire() ? realm.GetEmpire() : null;
        if (empire == null) return "";
        if (PartySystem.GetGovernmentParty(empire) is { } party) return party.Ideology.ToString();
        return RepublicSystem.IsRepublic(empire) && empire.data?.constitutional_economy is { } state ? state.republic_ideology.ToString() : "";
    }

    private static void Issue(Kingdom realm, FlagState state, bool fresh)
    {
        long id = realm.data.id;
        int version = FlagShelf.Version;
        bool look = !Looked.TryGetValue(id, out int seen) || seen != version;
        if (Looked.Count > 4000) Looked.Clear();
        Looked[id] = version;
        FlagShelf.Issue(state, CultureService.GetRealmCulture(realm), Ruling(realm), fresh, look, id, design => Flown(design, id));
    }

    // 别的国正挂着这一面
    private static bool Flown(FlagDesign design, long except)
    {
        string key = FlagShelf.KeyOf(design);
        return World.world.kingdoms.list.Any(kingdom => kingdom?.data != null && kingdom.data.id != except && !kingdom.isRekt() &&
            kingdom.GetOrCreate().flag_state is { } state && state.Own is { } own && FlagShelf.KeyOf(own) == key);
    }

    // 党徽：这国正挂着这个理念的旗就用那一面，不然用旗库里挂了这个理念的；都没有答空，照用理念圆徽
    public static Sprite PartyBadge(Kingdom kingdom, PartyIdeology ideology)
    {
        Kingdom realm = FlagRealm(kingdom);
        if (realm?.data == null || realm.isRekt() || !EnsureKit()) return null;
        string name = ideology.ToString();
        FlagState state = realm.GetOrCreate().flag_state;
        FlagDesign design = state?.custom != null && FlagShelf.Find(state.custom) is { used: true } own && own.ideology == name ? state.custom
            : state?.issued != null && state.issued_ideology == name ? state.issued
            : FlagShelf.ForIdeology(CultureService.GetRealmCulture(realm), name, realm.data.id);
        if (design == null) return null;
        string glyphs = GlyphName(realm), key = design.Signature() + "|" + (design.Live() ? glyphs : "");
        if (PartyBadges.TryGetValue((realm.data.id, name), out (string key, Sprite badge) hit) && hit.key == key && hit.badge != null && hit.badge.texture != null)
            return hit.badge;
        if (PartyBadges.Count > 1000) PartyBadges.Clear();
        Sprite badge = Preview(new FlagSpec { Custom = FlagGlyphs.Fill(design, glyphs), Name = glyphs }, true);
        PartyBadges[(realm.data.id, name)] = (key, badge);
        return badge;
    }
}
