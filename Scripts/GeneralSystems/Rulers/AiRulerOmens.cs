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
//   · 神谕：执政页上托梦、天书、异象写一句话降下，当下问一次，君主照性子与信神多少回话，可能真去办；
//   · 面谕(用户 2026-12-19"可以对话影响他的决策""不是史官，是天意")：召见君主本人就是上天在跟他说话，可以连着谈，
//     他每答一句表一回态，应允的事与奉行、半信的神谕一起记成天命，几年内每回议政都带着，应允的当下再议一回去办。
//   不从只能出于性情、利害、力所不及，不许拿道德礼法推托(嘱咐里写明，见 AiRuler.json heaven_system 与 Audience.json system_heaven)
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
    // 召见时上天当面说的
    public const string Talk = "talk";

    // 还要等多久才能再降(月)；0 是眼下就能
    public static int Wait(AiRulerSeat seat)
    {
        AiRulerOracle last = seat.oracles.LastOrDefault();
        if (last == null) return 0;
        if (last.answered_at < 0d && AiRuler.Thinking(seat)) return 1;
        double months = (World.world.getCurWorldTime() - last.at) / HelperFunc.WorldPace.MonthSeconds;
        return Math.Max(0, (int)Math.Ceiling(Set.oracle_gap_months - months));
    }

    // 降下：当下就问(问不了的排着)
    public static bool Send(AiRulerSeat seat, Kingdom realm, string form, string text)
    {
        text = AiRulerRules.Tidy(text, Set.oracle_chars);
        if (!seat.active || text.Length == 0 || !Forms.Contains(form) || Wait(seat) > 0) return false;
        seat.oracles.Add(new AiRulerOracle { form = form, text = text, at = World.world.getCurWorldTime(), era = AiRulerBrief.YearText(realm) });
        Trim(seat);
        AiRuler.Pend(seat, "oracle", LM.Get("ai_ruler_oracle_" + form));
        AiRuler.AskNow(seat);
        AiRulerBook.Touch();
        return true;
    }

    public static AiRulerOracle Open(AiRulerSeat seat) => seat.oracles.LastOrDefault(oracle => oracle.answered_at < 0d);

    // ───────── 天命 ─────────
    // 交给 AI 执政、眼下还管着的国：召见它的君主就是上天在说话，话会作数
    public static bool Listens(Kingdom realm) => realm?.data != null && AiRulerBook.Of(realm) is { active: true };

    // 还在行的天命：应允了、没办妥、没过期的，旧的在前
    public static List<AiRulerOracle> Charges(AiRulerSeat seat)
    {
        double now = World.world.getCurWorldTime();
        return seat.oracles.Where(oracle => oracle.state == AiRulerTrack.Going && oracle.charge.Length > 0 && (oracle.until < 0d || now < oracle.until)).ToList();
    }

    // 过了期的不算落空，只是不再提
    public static bool Lapsed(AiRulerOracle oracle) => oracle.state == AiRulerTrack.Going && oracle.until >= 0d && World.world.getCurWorldTime() >= oracle.until;

    public static IEnumerable<string> ChargeBrief(AiRulerSeat seat)
    {
        double now = World.world.getCurWorldTime();
        return Charges(seat).Skip(Math.Max(0, Charges(seat).Count - Set.charges_most)).Select(oracle => AiRulerBrief.Say("charge_in", oracle.no, oracle.era,
            LM.Get("ai_ruler_oracle_" + oracle.form), oracle.text, oracle.charge, Math.Max(1, (int)Math.Ceiling((oracle.until - now) / Year))));
    }

    // 应允了的记成天命：编号、期限
    private static void Stamp(AiRulerSeat seat, AiRulerOracle oracle, string charge)
    {
        oracle.charge = oracle.belief is "obey" or "half" ? AiRulerRules.Tidy(charge, Set.charge_chars) : "";
        if (oracle.charge.Length == 0) return;
        oracle.no = seat.oracles.Count == 0 ? 1 : seat.oracles.Max(one => one.no) + 1;
        oracle.state = AiRulerTrack.Going;
        oracle.until = World.world.getCurWorldTime() + Set.charge_years * Year;
    }

    // 记得下几回：在行的天命、还没回的神谕不挤掉，先删最旧的别的
    private static void Trim(AiRulerSeat seat)
    {
        while (seat.oracles.Count > Set.oracles_kept)
        {
            int old = seat.oracles.FindIndex(oracle => oracle.answered_at >= 0d && (oracle.state != AiRulerTrack.Going || Lapsed(oracle)));
            seat.oracles.RemoveAt(old < 0 ? 0 : old);
        }
    }

    // 召见时上天说的一句，他答了、表了态(见 Audience.Keep)：信神跟着动，应允的记成天命，当下再议一回去办(隔得太近的排着)
    public static AiRulerOracle Heard(Kingdom realm, string words, string answer, string heed, string charge)
    {
        if (AiRulerBook.Of(realm) is not { active: true } seat || heed.Length == 0) return null;
        double now = World.world.getCurWorldTime();
        var oracle = new AiRulerOracle
        {
            form = Talk, text = AiRulerRules.Tidy(words, Set.oracle_chars * 2), era = AiRulerBrief.YearText(realm), at = now, answered_at = now, belief = heed,
            answer = AiRulerRules.Tidy(answer, Set.answer_chars)
        };
        Stamp(seat, oracle, charge);
        seat.oracles.Add(oracle);
        Trim(seat);
        seat.faith = AiRulerBook.Rules.Faith(seat.faith, heed);
        if (heed == "reject") AiRulerLife.Note(seat, realm, "oracle_reject", oracle.text);
        if (oracle.charge.Length > 0)
        {
            if (seat.pending.Length == 0) AiRuler.Pend(seat, "charge", oracle.charge);
            bool soon = seat.last.TryGetValue("charge", out double last) && now - last < Set.talk_gap_months * HelperFunc.WorldPace.MonthSeconds;
            if (!soon && !AiRuler.Thinking(seat))
            {
                seat.last["charge"] = now;
                AiRuler.AskNow(seat);
            }
        }
        LogService.LogInfo($"[EmpireCraft][AI执政] {seat.name} 面谕：{heed} {oracle.charge}");
        AiRulerBook.Touch();
        return oracle;
    }

    // 议政回话里说这几条天命已办妥
    public static void Fulfil(AiRulerSeat seat, IEnumerable<int> kept)
    {
        double now = World.world.getCurWorldTime();
        foreach (int no in kept)
            if (seat.oracles.Find(oracle => oracle.no == no && oracle.state == AiRulerTrack.Going) is { } done)
                (done.state, done.closed) = (AiRulerTrack.Done, now);
    }

    public static IEnumerable<string> Brief(AiRulerSeat seat)
    {
        if (Open(seat) is not { } oracle) yield break;
        yield return AiRulerBrief.Say("oracle_in", LM.Get("ai_ruler_oracle_" + oracle.form), oracle.text);
        yield return AiRulerBrief.Say("mind_faith", seat.faith);
    }

    // 回话到了：记下信不信、怎么回、这一回办了什么；信神跟着动，奉行、半信而应允了的记成天命
    public static AiRulerOracle Answer(AiRulerSeat seat, Kingdom realm, string belief, string answer, string then, string charge = "")
    {
        if (Open(seat) is not { } oracle || belief.Length == 0) return null;
        (oracle.belief, oracle.answer, oracle.then, oracle.answered_at) = (belief, answer, then, World.world.getCurWorldTime());
        Stamp(seat, oracle, charge);
        seat.faith = AiRulerBook.Rules.Faith(seat.faith, belief);
        if (belief == "reject") AiRulerLife.Note(seat, realm, "oracle_reject", oracle.text);
        return oracle;
    }
}
#endif
