using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 刑狱：左上量刑天平(若论罪，罪责与情面两边的砝码)、左下在押与前科；右边神力——添罪名、当场开审、保释、自定砝码。
// 规矩与算法都在 EmpireLawSystem，这里只画。没有实体、族谱在世的人一样有(砝码从族谱、扩展数据取)
public partial class SpecificClanWindow
{
    private const string ListSeparator = " · ";

    private void DrawJustice(Pane page)
    {
        PersonalClanIdentity person = _identity;
        List<LawConvictionRecord> convictions = EmpireLawSystem.GetConvictions(person).Where(record => record != null).ToList();
        LawImprisonment prison = person.is_alive && EmpireLawSystem.IsImprisoned(person) ? person.law_imprisonment : null;
        PersonView view = JudgedView(person);
        Kingdom kingdom = view.Exists ? Usable(view.Kingdom) : null;
        bool judged = EmpireLawSystem.Enabled && kingdom != null && EmpireLawSystem.RealmKingdom(kingdom) != null;
        bool ruler = judged && EmpireLawSystem.RealmRulerPerson(kingdom) is { Exists: true } lord && lord.Id > 0 && lord.Id == view.Id;
        SentencingScaleInfo info = judged && !ruler ? EmpireLawSystem.GetScale(view, kingdom) : null;

        var facts = new List<(string, string, Color32, string)>();
        if (prison != null) facts.Add(("chain", string.Format(LM.Get("law_person_imprisoned"), LawPanel.YearsLeft(prison)), ShellColors.Orange, LM.Get("law_person_imprisoned_tag")));
        facts.Add(("list", convictions.Count.ToString(), convictions.Count > 0 ? ShellColors.Orange : ShellColors.Muted, LM.Get("clan_profile_convictions")));
        RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[] { (Caption(person), true, null) }, facts.ToArray());

        const float left = 560f, scaleHeight = 372f;
        DrawScale(page.Card(0f, Top, left, scaleHeight, LM.Get("law_scale_card"), "sentencing",
            info == null ? null : string.Format(LM.Get("law_scale_if_tried"), EmpireLawSystem.ShiftText(info.Shift))), view, info, ruler);
        DrawConvictions(page.Card(0f, Top + scaleHeight + Gap, left, BodyH - scaleHeight - Gap, LM.Get("law_person_card"), "chain", convictions.Count.ToString()),
            convictions, prison);
        Pane divine = page.Card(left + Gap, Top, page.W - left - Gap, BodyH, LM.Get("clanw_divine"), "edict");
        if (info == null) divine.Empty("sentencing", LM.Get(ruler ? "law_scale_ruler_exempt" : "clanw_justice_none"));
        else DrawDivine(divine, view);
    }

    // 论罪的是谁：地图上的按实体，族谱在世的按族谱；故人不论
    private static PersonView JudgedView(PersonalClanIdentity person)
    {
        Actor actor = person._actor;
        if (actor?.data != null && !actor.isRekt() && actor.isAlive()) return PersonView.Of(actor);
        return KinRoster.Virtual(person) ? PersonView.Of(person) : default;
    }

    private static void DrawScale(Pane card, PersonView view, SentencingScaleInfo info, bool ruler)
    {
        if (info == null)
        {
            card.Empty("sentencing", LM.Get(ruler ? "law_scale_ruler_note" : "clanw_justice_none"));
            return;
        }
        Color32 mercyColor = info.MercyIgnored ? ShellColors.Muted : ShellColors.Green;
        string verdict = EmpireLawSystem.ShiftText(info.Shift);
        card.Text($"{LM.Get("law_scale_guilt")} ×{info.GuiltWeight:0.00}", 0f, 0f, 170f, 28f, ShellColors.Red, 17f);
        card.Text(verdict, 170f, 0f, card.W - 340f, 28f, info.Shift > 0 ? ShellColors.Red : info.Shift < 0 ? ShellColors.Green : ShellColors.Text, 20f,
            TextAnchor.MiddleCenter);
        card.Text($"{LM.Get("law_scale_mercy")} ×{info.MercyWeight:0.00}", card.W - 170f, 0f, 170f, 28f, mercyColor, 17f, TextAnchor.MiddleRight);
        float guilt = Mathf.Max(0.01f, info.GuiltWeight), mercy = info.MercyIgnored ? 0.01f : Mathf.Max(0.01f, info.MercyWeight);
        card.Bar(0f, 34f, card.W, 12f, (guilt / (guilt + mercy), ShellColors.For), (mercy / (guilt + mercy), ShellColors.Against));
        var rules = new List<string>();
        if (info.Tyrant) rules.Add(LM.Get("law_scale_rule_tyrant"));
        if (info.Royal) rules.Add(LM.Get(info.Heir ? "law_scale_rule_heir" : "law_scale_rule_royal"));
        rules.Add(LM.Get("law_scale_rule_general"));
        card.Hit(0f, 0f, card.W, 48f, null, verdict, string.Join("\n", rules));

        float foot = card.H - 30f, half = (card.W - 12f) / 2f;
        int rows = Mathf.Max(info.Guilt.Count, info.Mercy.Count);
        if (rows == 0) card.Text(LM.Get("law_scale_no_weights"), 0f, 56f, card.W, foot - 62f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else
        {
            const float step = 26f;
            Pane list = card.Scroll(0f, 54f, card.W + 6f, foot - 58f, rows * step, "clan_crimes");
            void Side(List<LawFactor> factors, float x, bool heavy)
            {
                for (int i = 0; i < factors.Count; i++)
                {
                    LawFactor factor = factors[i];
                    Color32 color = !heavy && info.MercyIgnored ? ShellColors.Muted : factor.Value > 1f == heavy ? ShellColors.Red : ShellColors.Green;
                    list.Text(factor.Label, x, i * step, half - 130f, 24f, ShellColors.Text, 14f);
                    list.Bar(x + half - 126f, i * step + 8f, 70f, 8f, (Mathf.Clamp01(Mathf.Abs(factor.Value - 1f) / 1.2f), color));
                    list.Text($"×{factor.Value:0.00}", x + half - 52f, i * step, 46f, 24f, color, 14f, TextAnchor.MiddleRight);
                }
            }
            Side(info.Guilt, 0f, true);
            Side(info.Mercy, half + 12f, false);
        }
        // 名望是影响力砝码的来源：没有实体的人没有身份年入，写 0
        var parts = new List<(string key, int value)>();
        int income = view.Body != null ? RenownSystem.Income(view.Body, parts) : 0;
        string sources = parts.Count == 0 ? LM.Get("renown_income_none") : string.Join(ListSeparator, parts.Select(part => $"{LM.Get(part.key)} {part.value}"));
        string line = string.Format(LM.Get("renown_income_line"), view.Renown, income, sources);
        card.Text(line, 0f, foot + 4f, card.W, 26f, ShellColors.Muted, 14f);
    }

    private void DrawConvictions(Pane card, List<LawConvictionRecord> convictions, LawImprisonment prison)
    {
        if (convictions.Count == 0 && prison == null)
        {
            card.Empty("chain", LM.Get("clanw_no_crime"));
            return;
        }
        float at = 0f;
        if (prison != null)
        {
            var parts = new List<string> { string.Format(LM.Get("law_person_imprisoned"), LawPanel.YearsLeft(prison)) };
            if (prison.law_type >= 0) parts.Add(EmpireLawSystem.GetLawName((LawType)prison.law_type));
            if (Usable(World.world?.kingdoms?.get(prison.kingdom_id)) is { } held) parts.Add(held.GetKingdomName());
            if (prison.grave) parts.Add(LM.Get("law_prisoner_grave"));
            card.Line(0f, 0f, card.W, "lock", string.Join(ListSeparator, parts), null, ShellColors.Orange);
            at = 32f;
        }
        const float step = 34f;
        Pane list = card.Scroll(0f, at, card.W + 6f, card.H - at, convictions.Count * step, "clan_convictions");
        for (int i = 0; i < convictions.Count; i++)
        {
            LawConvictionRecord record = convictions[i];
            bool grave = record.Crime is LawType kind && EmpireLawSystem.IsGraveCrime(kind);
            string crime = record.Crime is LawType type ? EmpireLawSystem.GetLawName(type) : Dash;
            string sentence = EmpireLawSystem.GetPunishmentsText(record.punishments);
            string realm = Usable(World.world?.kingdoms?.get(record.kingdom_id))?.GetKingdomName() ?? record.kingdom_name;
            string year = HistoryDateFormatter.GetYear(record.timestamp, record.date);
            Pane row = list.Cell(0f, i * step, list.W, step - 4f);
            row.Text(year, 8f, 0f, 86f, row.H, ShellColors.Muted, 14f);
            row.Text(realm, 98f, 0f, 100f, row.H, ShellColors.Text, 14f);
            row.Text(crime, 202f, 0f, 130f, row.H, grave ? ShellColors.Red : ShellColors.Gold, 15f);
            row.Text(sentence, 336f, 0f, list.W - 344f, row.H, ShellColors.Orange, 14f);
            row.Hit(0f, 0f, list.W, row.H, null, crime, year + " " + HistoryDateFormatter.GetMonthDay(record.timestamp, record.date) + "\n" +
                string.Format(LM.Get("empire_law_outcome_detail"), EmpireLawSystem.GetOutcomeName(record.outcome), sentence));
        }
    }

    // 神力：点完当场重画
    private void DrawDivine(Pane card, PersonView person)
    {
        List<CrimeRecord> pending = EmpireLawSystem.PendingCrimes(person);
        List<LawType> crimes = EmpireLawSystem.AddableCrimes(person);
        LawBail bail = person.Identity?.law_bail;
        const int columns = 3;
        const float step = 34f;
        float content = 44f + 30f + Mathf.Ceil(crimes.Count / (float)columns) * step + 12f + 30f + 3f * 38f + 12f + 30f + 2f * step;
        Pane body = card.Scroll(0f, 0f, card.W + 6f, card.H, content, "clan_divine");
        float width = body.W, cell = (width - 6f * (columns - 1)) / columns, at = 0f;
        void Head(string icon, string text, string right, string tip)
        {
            body.IconText(icon, text, 0f, at, ShellColors.Gold);
            if (!string.IsNullOrEmpty(right)) body.Text(right, width * 0.45f, at, width * 0.55f, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            if (tip != null) body.Hit(0f, at, width, 28f, null, text, tip);
            at += 32f;
        }

        string list = string.Join(ListSeparator, pending.Select(record => EmpireLawSystem.GetLawName((LawType)record.law_type) + (record.amount > 0 ? $"({record.amount})" : "")));
        body.Button(string.Format(LM.Get("law_divine_trial"), pending.Count), 0f, at, width, 34f, () =>
        {
            EmpireLawSystem.GodTrial(person);
            Refresh();
        }, enabled: pending.Count > 0, title: LM.Get("law_divine_title"), body: LM.Get("law_divine_hint") + (list.Length > 0 ? "\n" + string.Format(LM.Get("law_divine_pending_list"), list) : ""));
        at += 44f;

        Head("sentencing", LM.Get("law_divine_add_crime"), string.Format(LM.Get("law_divine_pending"), pending.Count), LM.Get("law_divine_crime_pick"));
        for (int i = 0; i < crimes.Count; i++)
        {
            LawType type = crimes[i];
            CrimeRecord marked = pending.FirstOrDefault(record => record.law_type == (int)type);
            Choice(body, i % columns * (cell + 6f), at + i / columns * step, cell, EmpireLawSystem.GetLawName(type) + (marked is { amount: > 0 } ? $" {marked.amount}" : ""),
                marked != null, EmpireLawSystem.IsGraveCrime(type) ? ShellColors.Red : ShellColors.Text, () => EmpireLawSystem.GodAddCrime(person, type));
        }
        at += Mathf.Ceil(crimes.Count / (float)columns) * step + 12f;

        string state = bail == null ? LM.Get("law_divine_bail_none") : bail.revoked ? LM.Get("law_divine_bail_revoked") : "";
        Head("keys", LM.Get("law_divine_bail"), state, LM.Get("law_divine_hint"));
        float half = (width - 6f) / 2f;
        int index = 0;
        foreach (string condition in EmpireLawSystem.BailConditions)
        {
            bool on = bail?.conditions?.Contains(condition) == true;
            string reason = on ? null : EmpireLawSystem.CannotBail(person, condition), name = LawPanel.BailText(person, bail, condition);
            Choice(body, index % 2 * (half + 6f), at + index / 2 * 38f, half, name, on, ShellColors.Text, reason != null ? null : () => EmpireLawSystem.GodBail(person, condition),
                reason == null ? null : LM.Get(reason));
            index++;
        }
        body.Button(LM.Get("law_bail_revoke"), 0f, at + 76f, width, 30f, () =>
        {
            EmpireLawSystem.GodRevokeBail(person);
            Refresh();
        }, quiet: true, enabled: bail != null, size: 15f);
        at += 3f * 38f + 12f;

        Head("token", LM.Get("clanw_custom_weights"), null, LM.Get("law_divine_custom"));
        Weights(EmpireLawSystem.CustomGuiltKeys, true);
        at += step;
        Weights(EmpireLawSystem.CustomMercyKeys, false);

        void Weights(string[] keys, bool guilt)
        {
            float wide = (width - 6f * (keys.Length - 1)) / Mathf.Max(1, keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                float current = EmpireLawSystem.CustomWeight(person, key);
                bool on = Mathf.Abs(current - 1f) > 0.001f;
                Choice(body, i * (wide + 6f), at, wide, LM.Get("law_custom_" + key) + (on ? $" ×{current:0.##}" : ""), on,
                    guilt ? ShellColors.Red : ShellColors.Green, () => EmpireLawSystem.GodCustomWeight(person, key, guilt, NextWeight(current)));
            }
        }
    }

    // 点一下换一档(×1.25 → ×1.5 → ×2 → 去掉：再传一次现在这一档就是去掉)
    private static float NextWeight(float current)
    {
        float[] tiers = EmpireLawSystem.CustomFactors;
        int index = global::System.Array.FindIndex(tiers, tier => Mathf.Abs(tier - current) < 0.001f);
        return index < 0 ? tiers[0] : index + 1 < tiers.Length ? tiers[index + 1] : current;
    }

    private void Choice(Pane pane, float x, float y, float width, string text, bool on, Color32 color, global::System.Action act, string tip = null)
    {
        Pane chip = pane.Sub(x, y, width, 30f, "Choice").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
        chip.Text(text, 4f, 0f, width - 8f, 30f, act == null ? ShellColors.Locked : on ? ShellColors.TabOn : color, 14f, TextAnchor.MiddleCenter);
        chip.Hit(0f, 0f, width, 30f, act == null ? null : () =>
        {
            act();
            Refresh();
        }, text, tip);
    }
}
