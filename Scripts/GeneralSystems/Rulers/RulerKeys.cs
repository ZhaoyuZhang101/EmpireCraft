using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 存档里"记着是哪位君主"用的号(在位记录、出巡的是哪位皇帝、宠臣是哪位皇帝的、远征受冕的是哪位……，
// 2026-12-02 朝堂人物纯数据化第 7 期第 5 步)。
// 以前一律记单位编号；君主改纯数据的国(KingdomRulers.DataMode)里君主要办事才落成，落成换单位编号，照旧记就会把
// "还是这位"当成"换了人"(误记一次换君、出巡当场作废、先帝的宠臣被清洗)。所以那样的国改记族谱身份的编号，其余照旧记单位编号。
// 只拿来比"是不是同一位"，别拿它去查人
public static class RulerKeys
{
    public static long Of(Kingdom realm, PersonView ruler)
    {
        if (!ruler.Exists) return -1L;
        return KingdomRulers.DataMode(realm) && ruler.Identity != null ? ruler.Identity.id : ruler.Id;
    }

    // 帝国当今皇帝的号(没有皇帝为 -1)
    public static long Of(Empire empire) => empire?.CoreKingdom == null ? -1L : Of(empire.CoreKingdom, empire.EmperorPerson);

    // 记下的号是不是这位君主。两种号都认：刚改成按族谱身份记的那一刻(读档转换)，存档里记的还是他的单位编号
    public static bool Is(Kingdom realm, PersonView ruler, long recorded) =>
        recorded > 0 && ruler.Exists && (recorded == Of(realm, ruler) || recorded == ruler.Id);

    // 记下的号是不是帝国当今的皇帝
    public static bool IsEmperor(Empire empire, long recorded) =>
        empire?.CoreKingdom != null && Is(empire.CoreKingdom, empire.EmperorPerson, recorded);

    // 落成换了单位编号(PersonExtras.Inherit → KingdomRulers.OnRekeyed)：各系统存档里仍按单位编号记"是哪位君主"的状态一并跟到新编号，
    // 不然每落成一回都被当成换了人——猜忌减半、绝罚作废、要重新加冕、恩科再开一回、罪魁对不上……
    // 只列记"人"的字段(记国、记宗族的不能碰：编号各排各的，数值会相撞)；已改成两种号都认的(上面 Of/Is 的那几处)不在此列；
    // 另有族谱身份并列记着、读的时候自己补认的(对立教宗、罗马人的国王、开国之君)也不用管。
    // 新加按单位编号记君主的状态：要么用上面的 Of/Is，要么把字段加到这里
    public static void Rekeyed(long before, long now)
    {
        if (before <= 0 || now <= 0 || before == now) return;
        void Follow(ref long recorded)
        {
            if (recorded == before) recorded = now;
        }
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            {
                EmpireData data = empire?.data;
                if (data == null) continue;
                // 羁縻各部的酋长(负数 = 记过叛的那位)
                if (data.jimi_chiefs != null)
                    foreach (long region in new List<long>(data.jimi_chiefs.Keys))
                    {
                        long chief = data.jimi_chiefs[region];
                        if (chief == before) data.jimi_chiefs[region] = now;
                        else if (chief == -before) data.jimi_chiefs[region] = -now;
                    }
                if (data.nomad_hero_id == before) data.nomad_hero_id = now;
                if (data.schism_ruler_id == before) data.schism_ruler_id = now;
                if (data.keju_grace_ruler_id == before) data.keju_grace_ruler_id = now;
                if (data.founder_actor_id == before) data.founder_actor_id = now;
                if (data.dynasty_founder_actor_id == before) data.dynasty_founder_actor_id = now;
                if (data.court_emperor_id == before) data.court_emperor_id = now;
                PapalRelationState papal = data.papal;
                if (papal != null)
                {
                    Follow(ref papal.crowned_emperor_id);
                    Follow(ref papal.excommunicated_ruler_id);
                    Follow(ref papal.universal_emperor_id);
                }
                ConstitutionalEconomyState state = data.constitutional_economy;
                if (state != null)
                {
                    Follow(ref state.ideology_line_head_id);
                    Follow(ref state.restoration_head_id);
                    Follow(ref state.tenure_head_id);
                    Follow(ref state.post_revolution_leader_id);
                }
            }
        if (World.world?.kingdoms != null)
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                if (kingdom?.data == null || kingdom.wild) continue;
                KingdomExtension.KingdomExtraData extra = kingdom.GetOrCreate();
                if (extra == null) continue;
                Follow(ref extra.main_crime_actor_id);
                // 战时统帅、粮草官(见 WarCommandSystem)：并回人口后又为别的事落成换了编号，照旧在职，不当出缺另拜
                Follow(ref extra.war_commander_id);
                Follow(ref extra.war_quartermaster_id);
                if (extra.steppe != null)
                {
                    Follow(ref extra.steppe.prestige_ruler_id);
                    Follow(ref extra.steppe.attached_khan_id);
                }
            }
        if (World.world?.wars?.list != null)
            foreach (War war in World.world.wars.list)
            {
                if (war?.data == null) continue;
                WarExtension.WarExtraData extra = war.GetOrCreate();
                if (extra == null) continue;
                Follow(ref extra.rebel_leader_id);
                Follow(ref extra.legitimacy_challenger_emperor_id);
                Follow(ref extra.legitimacy_defender_emperor_id);
                Follow(ref extra.republic_revolution_leader_id);
                Follow(ref extra.goal_claimant_id);
                if (extra.defiance_noted != null)
                {
                    int index = extra.defiance_noted.IndexOf(before);
                    if (index >= 0) extra.defiance_noted[index] = now;
                }
            }
        // 名将名臣记着"是哪位君主的猜忌"
        foreach (TalentRecord record in FamousTalentSystem.Alive())
            if (record != null && record.suspicion_ruler_id == before) record.suspicion_ruler_id = now;
        if (ModClass.KINGDOM_TITLE_MANAGER != null)
            foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
                if (title?.data != null && title.data.founder_actor_id == before) title.data.founder_actor_id = now;
    }
}
