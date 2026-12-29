using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 名将派到要紧处(用户 2026-12-24)：打着仗的国每月看一眼——最要紧的那一处(两边兵力大、都城加重)统领平平，
// 而名将闲着(没领军，或领的军没上阵)，就把名将换过去，两人对调。一国一月至多一回，一支军换过隔一阵才再换。
// 边镇、禁军、骑士团佣兵、奉手令的军、手工任命了统领的、手机上有人扮演的不动。挂名统领才换(统领实体要本人带兵，见 CorpsSystem.Generals)
public static partial class CorpsSystem
{
    private static readonly Dictionary<long, double> DeployedAt = new();

    private static bool Swappable(Kingdom kingdom, CorpsData corps) =>
        NeedsNamed(corps) && corps.order_id < 0 && corps.pocket_months <= 0 && !corps.embarked && !BorderPostSystem.Posted(corps) &&
        !PalaceArmySystem.IsPalace(kingdom, corps) && !CorpsDirectOrders.Has(corps) &&
        (corps.chosen_general <= 0 || corps.chosen_general != corps.general_identity_id) &&
        !EmpireCraft.Scripts.Terminal.TerminalHost.Played(GeneralView(corps).Id);

    // 手工任命的统领：记下来，不被调走、顶掉；换了人就不算了
    public static bool ChooseGeneral(Kingdom kingdom, CorpsData corps, PersonView general)
    {
        if (!AssignGeneral(kingdom, corps, general)) return false;
        corps.chosen_general = corps.general_identity_id;
        return true;
    }

    // 一支军所在的那一仗有多要紧
    private static float Gravity(CorpsData corps, Dictionary<long, float> men)
    {
        if (corps.sector_city_id < 0 || corps.task is not ("attack" or "defend") || !men.TryGetValue(corps.sector_city_id, out float total)) return 0f;
        City city = World.world.cities.get(corps.sector_city_id);
        return city?.data == null || city.isRekt() ? 0f : total * (city.isCapitalCity() ? GeneralshipRules.Config.deploy_capital : 1f);
    }

    // 每月每国(见 FrontSystem.AssignMonth 之前的征召月结)
    private static void DeployTalents(Kingdom kingdom, double now)
    {
        GeneralshipRules rules = GeneralshipRules.Config;
        List<CorpsData> list = kingdom?.data == null ? null : kingdom.GetOrCreate().corps;
        if (!rules.use_deploy || !NamedGenerals || list == null || list.Count == 0 || !FrontSystem.AtWar(kingdom)) return;
        try
        {
            Empire empire = kingdom.GetEmpire();
            List<TalentRecord> talents = FamousTalentSystem.Alive().Where(record => record.kind == TalentKind.General &&
                (record.kingdom_id == kingdom.id || empire != null && record.empire_id == empire.id)).ToList();
            if (talents.Count == 0) return;
            // 打着的各处两边有多少兵
            var men = new Dictionary<long, float>();
            foreach (CorpsData corps in list)
                if (corps.sector_city_id >= 0 && corps.task is "attack" or "defend" && !men.ContainsKey(corps.sector_city_id))
                    men[corps.sector_city_id] = FrontSystem.Battles.TryGetValue(corps.sector_city_id, out var battle) ? battle.attack + battle.defend : 0f;
            float least = list.Sum(corps => corps.strength) * rules.deploy_scale;
            CorpsData urgent = null;
            float gravest = 0f;
            foreach (CorpsData corps in list)
            {
                if (!Swappable(kingdom, corps) || DeployedAt.TryGetValue(corps.id, out double at) && now >= at && Date.getMonthsSince(at) < rules.deploy_rest) continue;
                float gravity = Gravity(corps, men);
                if (gravity < least || gravity <= 0f) continue;
                // 同一处里先换兵最多的一支
                gravity += corps.strength * 0.01f;
                if (gravity <= gravest) continue;
                gravest = gravity;
                urgent = corps;
            }
            if (urgent == null) return;
            PersonView old = GeneralView(urgent);
            int need = (old.Alive ? old.Stat("warfare") : 0) + rules.deploy_gain;
            // 换将要重新磨合：算上兵将相习还是新的强才换(见 CorpsSystem.Bond)
            float bond = Bond(urgent), standing = old.Alive ? BattleRules.Config.General(old.Stat("warfare")) * TroopRules.Config.Bond(bond) : 0f;
            long heir = kingdom.GetHeirPerson().Identity?.id ?? -1L;
            HostageCache.Clear();
            PersonView best = default;
            CorpsData from = null;
            foreach (TalentRecord record in talents)
            {
                if (Barred(record)) continue;
                PersonView person = FamousTalentSystem.ViewOf(record);
                if (!person.Alive || person.Identity == null || person.Identity.id == urgent.border_dismissed ||
                    EmpireCraft.Scripts.Terminal.TerminalHost.Played(person.Id)) continue;
                int warfare = person.Stat("warfare");
                if (warfare < need || best.Alive && warfare <= best.Stat("warfare") ||
                    BattleRules.Config.General(warfare) * TroopRules.Config.Bond(TroopRules.Config.Start(bond, warfare)) <= standing) continue;
                CorpsData held = NamedCorps(person.Identity.id);
                if (held != null)
                {
                    // 正领着的军是本国的、没上要紧的阵
                    if (held == urgent || held.kingdom_id != kingdom.id || !Swappable(kingdom, held) || Gravity(held, men) * 2f > gravest) continue;
                }
                else if (!Eligible(kingdom, person, empireWide: true, heir) || Banned(kingdom, person)) continue;
                best = person;
                from = held;
            }
            if (!best.Alive) return;
            if (from != null) ReleaseNamed(from);
            ReleaseNamed(urgent);
            if (!AssignNamed(kingdom, urgent, best))
            {
                // 没换成：各回原位
                if (from != null) AssignNamed(kingdom, from, best, note: false);
                if (old.Alive) AssignNamed(kingdom, urgent, old, note: false);
                return;
            }
            // 旧统领去接名将留下的军；名将本来没领军的，旧统领卸任
            if (from != null && old.Alive) AssignNamed(kingdom, from, old, note: false);
            if (DeployedAt.Count > 2048) DeployedAt.Clear();
            DeployedAt[urgent.id] = now;
            if (from != null) DeployedAt[from.id] = now;
            Deployed++;
            FrontSystem.Log(kingdom, string.Format(LM.Get("corps_log_talent_sent"), best.Name, Name(urgent),
                World.world.cities.get(urgent.sector_city_id)?.GetCityName() ?? ""));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][军团] {kingdom.GetKingdomName()} 调名将出错: {exception}");
        }
    }

    internal static int Deployed;
}
