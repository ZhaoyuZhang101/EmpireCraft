using System;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 俘君与赎金(两边都行封建制)：分出胜负的仗，输的一方主战之君有几率被俘，胜方索赎金。
//   · 人不搬家，只记在本国身上；被俘期间王权大跌(RoyalPower)、附庸离心(VassalLoyalty)；
//   · 每年拿国库的四成去赎，付清放归；满 MaxYears 年还付不清，立约放弃对胜方的宣称换人；
//   · 中途身故、换了君主，或胜方亡了，就此了结。
public static class RoyalCaptivity
{
    private const float Chance = 0.3f, YearlyShare = 0.4f;
    private const int MaxYears = 8, NoTreasuryYears = 2;
    private const double IncomeYears = 1.5d;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Feudal(Kingdom kingdom) => Alive(kingdom) && kingdom.GetRegime()?.type == RegimeType.Feudalism;

    private static long RulerKey(Kingdom kingdom)
    {
        PersonView ruler = kingdom.RulerPerson();
        return ruler.Alive && ruler.Identity != null ? ruler.Identity.id : -1L;
    }

    public static Kingdom Holder(Kingdom kingdom)
    {
        if (kingdom?.data == null) return null;
        long id = kingdom.GetOrCreate().captive_holder;
        Kingdom holder = id < 0L ? null : World.world?.kingdoms?.get(id);
        return Alive(holder) ? holder : null;
    }

    public static bool IsCaptive(Kingdom kingdom) => Holder(kingdom) != null && kingdom.GetOrCreate().captive_ruler == RulerKey(kingdom);

    // WarPatch.end_war
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || winner != WarWinner.Attackers && winner != WarWinner.Defenders || war.GetOrCreate().scripted_war) return;
        Kingdom victor = winner == WarWinner.Attackers ? war.getMainAttacker() : war.getMainDefender();
        Kingdom loser = winner == WarWinner.Attackers ? war.getMainDefender() : war.getMainAttacker();
        if (!Feudal(victor) || !Feudal(loser) || victor == loser || loser.cities.Count == 0 || IsCaptive(loser) ||
            RulerPersonText.SameRuler(victor, loser)) return;
        if (UnityEngine.Random.value < Chance) Seize(loser, victor);
    }

    // 国君落到对方手里(战败被俘、阵前被擒)：记下赎金。成了没有
    public static bool Seize(Kingdom loser, Kingdom victor)
    {
        if (!Feudal(victor) || !Feudal(loser) || victor == loser || IsCaptive(loser)) return false;
        PersonView ruler = loser.RulerPerson();
        long key = RulerKey(loser);
        if (key < 0L || !ruler.Adult) return false;
        var data = loser.GetOrCreate();
        data.captive_holder = victor.id;
        data.captive_ruler = key;
        data.captive_since = World.world.getCurWorldTime();
        data.ransom_due = Math.Max(1L, Math.Max((long)(StateDebtSystem.AnnualStableIncome(loser) * IncomeYears), loser.GetTreasuryBalance() / 3L));
        data.ransom_paid = 0L;
        TranslateHelper.LogEventMessage(string.Format(LM.Get("captive_taken_history"), loser.GetKingdomName(), ruler.Name,
            victor.GetKingdomName(), MoneyDisplay.Format(data.ransom_due)), loser);
        ruler.Note(string.Format(LM.Get("personal_history_captive"), victor.GetKingdomName()));
        LogService.LogInfo($"[EmpireCraft][俘君] {loser.GetKingdomName()} {ruler.Name} 为 {victor.GetKingdomName()} 所俘，赎金 {data.ransom_due}");
        return true;
    }

    public static void Yearly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom)) continue;
            var data = kingdom.GetOrCreate();
            if (data.captive_holder < 0L) continue;
            Kingdom holder = Holder(kingdom);
            if (holder == null || data.captive_ruler != RulerKey(kingdom))
            {
                Clear(data);
                continue;
            }
            long pay = Math.Min(data.ransom_due - data.ransom_paid, (long)(Math.Max(0L, kingdom.GetTreasuryBalance()) * YearlyShare));
            if (pay > 0L)
            {
                int amount = (int)Math.Min(int.MaxValue, pay);
                kingdom.SubMoney(amount, TreasuryCategory.Diplomacy);
                holder.AddMoney(amount, TreasuryCategory.Diplomacy);
                data.ransom_paid += amount;
            }
            int years = Date.getYearsSince(data.captive_since);
            bool paid = data.ransom_paid >= data.ransom_due || !TreasurySystem.Enabled(kingdom) && years >= NoTreasuryYears;
            if (!paid && years < MaxYears) continue;
            PersonView ruler = kingdom.RulerPerson();
            if (!paid) ClaimRenunciation.Impose(kingdom, holder);
            TranslateHelper.LogEventMessage(string.Format(LM.Get(paid ? "captive_ransomed_history" : "captive_renounced_history"),
                kingdom.GetKingdomName(), ruler.Name, holder.GetKingdomName(),
                paid ? MoneyDisplay.Format(data.ransom_paid) : ClaimRenunciation.Years.ToString()), kingdom);
            ruler.Note(string.Format(LM.Get("personal_history_captive_released"), holder.GetKingdomName()));
            LogService.LogInfo($"[EmpireCraft][俘君] {kingdom.GetKingdomName()} {ruler.Name} 自 {holder.GetKingdomName()} 放归" +
                               $"({(paid ? "付清" : "弃权")}，已付 {data.ransom_paid}/{data.ransom_due})");
            Clear(data);
        }
    }

    private static void Clear(KingdomExtension.KingdomExtraData data)
    {
        data.captive_holder = -1L;
        data.captive_ruler = -1L;
        data.captive_since = -1d;
        data.ransom_due = data.ransom_paid = 0L;
    }

    // 界面用：在谁手里、赎金付了多少
    public static string Text(Kingdom kingdom) => !IsCaptive(kingdom) ? null : string.Format(LM.Get("captive_status"),
        Holder(kingdom).GetKingdomName(), MoneyDisplay.Format(kingdom.GetOrCreate().ransom_paid),
        MoneyDisplay.Format(kingdom.GetOrCreate().ransom_due));
}
