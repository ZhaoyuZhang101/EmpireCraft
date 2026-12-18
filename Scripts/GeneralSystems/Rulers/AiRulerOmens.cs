#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 天意与神谕(用户 2026-12-19"神力一动，君主就有回应""能和他说上话")：
//   · 天意：灾异、祥瑞类神力落在交给 AI 的国里，这一月攒够了就问君主怎么应对(罪己、祭天、蠲免，或硬说祥瑞)，同一国几年一回；
//   · 神谕：执政页上托梦、天书、异象写一句话降下，当下问一次，君主照性子与信神多少回话，可能真去办。
// 神力只在原版回调外面包一层：先照原样办，再记一笔，回调的返回值不动
public static class AiRulerOmens
{
    private const double Year = 60d;
    private static AiRulerLively Set => AiRulerBook.Rules.lively;
    private static bool _hooked;
    // 这一帧记过的国(笔刷一下点许多格，只算一回)
    private static int _frame = -1;
    private static readonly HashSet<long> HitThisFrame = new();

    // 神力库备好了再包(见 AiRuler.Tick)
    public static void Hook()
    {
        if (_hooked || AssetManager.powers?.list == null || AssetManager.powers.list.Count == 0) return;
        _hooked = true;
        int wrapped = 0;
        foreach (GodPower power in AssetManager.powers.list)
        {
            if (power == null || !Set.omen_bad.Contains(power.id) && !Set.omen_good.Contains(power.id)) continue;
            string id = power.id;
            if (power.click_action is { } byId)
            {
                power.click_action = (tile, which) =>
                {
                    bool result = byId(tile, which);
                    Hit(tile, id);
                    return result;
                };
                wrapped++;
            }
            if (power.click_power_action is { } byPower)
            {
                power.click_power_action = (tile, which) =>
                {
                    bool result = byPower(tile, which);
                    Hit(tile, id);
                    return result;
                };
                wrapped++;
            }
            if (power.click_power_brush_action is { } byBrush)
            {
                power.click_power_brush_action = (tile, which) =>
                {
                    bool result = byBrush(tile, which);
                    Hit(tile, id);
                    return result;
                };
                wrapped++;
            }
        }
        LogService.LogInfo($"[EmpireCraft][AI执政] 天意：包了 {wrapped} 处神力回调");
    }

    // 神力落地：记在那块地所属的国上
    private static void Hit(WorldTile tile, string id)
    {
        try
        {
            if (!AiRulerLife.On || AiRulerBook.Seats.Count == 0) return;
            Kingdom realm = tile?.zone?.city?.kingdom;
            if (realm?.data == null || AiRulerBook.Of(realm) is not { active: true, omens: true } seat) return;
            if (UnityEngine.Time.frameCount != _frame)
            {
                _frame = UnityEngine.Time.frameCount;
                HitThisFrame.Clear();
            }
            if (!HitThisFrame.Add(realm.id * 31 + id.GetHashCode())) return;
            bool good = Set.omen_good.Contains(id);
            if (good) seat.omen_good++;
            else seat.omen_bad++;
            string name = Set.omens.TryGetValue(id, out string said) ? said : id;
            List<string> names = seat.omen_names.Split(new[] { '、' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (!names.Contains(name) && names.Count < 3) seat.omen_names = string.Join("、", names.Append(name));
        }
        catch (Exception error)
        {
            LogService.LogError("[EmpireCraft][AI执政] 天意记账出错: " + error.Message);
        }
    }

    // 每月：攒够了就问；不论问没问，这一月的账清掉
    public static void Month(AiRulerSeat seat)
    {
        double now = World.world.getCurWorldTime();
        bool due = seat.omen_at < 0d || now - seat.omen_at >= Set.omen_gap_years * Year;
        if (seat.omens && due && seat.pending.Length == 0)
        {
            if (seat.omen_bad >= Set.omen_least)
            {
                seat.omen_at = now;
                AiRuler.Pend(seat, "omen", seat.omen_names);
            }
            else if (seat.omen_good >= Set.omen_good_least)
            {
                seat.omen_at = now;
                AiRuler.Pend(seat, "omen_good", seat.omen_names);
            }
        }
        (seat.omen_bad, seat.omen_good, seat.omen_names) = (0, 0, "");
    }

    // ───────── 神谕 ─────────
    public static readonly string[] Forms = { "dream", "tablet", "sign" };

    // 还要等多久才能再降(月)；0 是眼下就能
    public static int Wait(AiRulerSeat seat)
    {
        AiRulerOracle last = seat.oracles.LastOrDefault();
        if (last == null) return 0;
        if (last.answered_at < 0d && AiRuler.Thinking(seat)) return 1;
        double months = (World.world.getCurWorldTime() - last.at) / Date.getMonthTime();
        return Math.Max(0, (int)Math.Ceiling(Set.oracle_gap_months - months));
    }

    // 降下：当下就问(问不了的排着)
    public static bool Send(AiRulerSeat seat, Kingdom realm, string form, string text)
    {
        text = AiRulerRules.Tidy(text, Set.oracle_chars);
        if (!seat.active || text.Length == 0 || !Forms.Contains(form) || Wait(seat) > 0) return false;
        seat.oracles.Add(new AiRulerOracle { form = form, text = text, at = World.world.getCurWorldTime(), era = AiRulerBrief.YearText(realm) });
        if (seat.oracles.Count > Set.oracles_kept) seat.oracles.RemoveRange(0, seat.oracles.Count - Set.oracles_kept);
        AiRuler.Pend(seat, "oracle", LM.Get("ai_ruler_oracle_" + form));
        AiRuler.AskNow(seat);
        AiRulerBook.Touch();
        return true;
    }

    public static AiRulerOracle Open(AiRulerSeat seat) => seat.oracles.LastOrDefault(oracle => oracle.answered_at < 0d);

    public static IEnumerable<string> Brief(AiRulerSeat seat)
    {
        if (Open(seat) is not { } oracle) yield break;
        yield return AiRulerBrief.Say("oracle_in", LM.Get("ai_ruler_oracle_" + oracle.form), oracle.text);
        yield return AiRulerBrief.Say("mind_faith", seat.faith);
    }

    // 回话到了：记下信不信、怎么回、这一回办了什么；信神跟着动
    public static AiRulerOracle Answer(AiRulerSeat seat, Kingdom realm, string belief, string answer, string then)
    {
        if (Open(seat) is not { } oracle || belief.Length == 0) return null;
        (oracle.belief, oracle.answer, oracle.then, oracle.answered_at) = (belief, answer, then, World.world.getCurWorldTime());
        seat.faith = AiRulerBook.Rules.Faith(seat.faith, belief);
        if (belief == "reject") AiRulerLife.Note(seat, realm, "oracle_reject", oracle.text);
        return oracle;
    }
}
#endif
