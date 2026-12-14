using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 王国的基础税率：以前只有帝国能调，独立之国一律一成、帝国治下之国照帝国的，再按政体税级加减。现在各国可以自定，
// 同帝国一样一个百分点一档，1%～100%(KingdomExtraData.own_tax_rate)；没定过的照旧。
// 帝国中央的就是帝国的基础税率，仍走 Empire.AddTaxRate/SubTaxRate(加税损天命、减税增天命)。
// 界面(内政页)与手机终端都问这里，不必分帝国、王国
public static class KingdomTax
{
    public const float Default = 0.1f;

    // 本国是哪个帝国的中央；不是给 null
    public static Empire Realm(Kingdom kingdom)
    {
        Empire empire = Over(kingdom);
        return empire?.CoreKingdom == kingdom ? empire : null;
    }

    private static Empire Over(Kingdom kingdom)
    {
        Empire empire = kingdom != null && kingdom.IsInEmpire() ? kingdom.GetEmpire() : null;
        return empire?.data == null || empire.isRekt() || empire.IsArchived() ? null : empire;
    }

    // 自己定过税率(帝国中央不算)
    public static bool Custom(Kingdom kingdom) => kingdom?.data != null && Realm(kingdom) == null && kingdom.GetOrCreate().own_tax_rate > 0f;

    // 政体税级加减以前的税率
    public static float BaseRate(Kingdom kingdom)
    {
        if (kingdom?.data == null) return Default;
        Empire empire = Over(kingdom);
        if (empire?.CoreKingdom == kingdom) return empire.data.TaxRate;
        float own = kingdom.GetOrCreate().own_tax_rate;
        return own > 0f ? own : empire?.data.TaxRate ?? Default;
    }

    // 议会掌着征税权又不同意的不能动(治下之国随所在帝国，同 Regime.SetTaxLevel)
    public static bool Allowed(Kingdom kingdom) => kingdom?.data != null && ConstitutionalEconomySystem.CanChangeTax(kingdom.GetEmpire());

    public static bool CanStep(Kingdom kingdom, int steps)
    {
        if (!Allowed(kingdom)) return false;
        float rate = BaseRate(kingdom);
        return steps > 0 ? rate < 1f - 0.001f : rate > Empire.MinimumTaxRate + 0.001f;
    }

    // 加减几个百分点，到 1%、100% 为止
    public static float Stepped(float rate, int steps) =>
        Math.Max(Empire.MinimumTaxRate, Math.Min(1f, (float)Math.Round((rate + steps * Empire.TaxStep) * 100f) / 100f));

    public static void Step(Kingdom kingdom, int steps)
    {
        if (!CanStep(kingdom, steps)) return;
        Empire empire = Realm(kingdom);
        if (empire == null) kingdom.GetOrCreate().own_tax_rate = Stepped(BaseRate(kingdom), steps);
        else if (steps > 0) empire.AddTaxRate(steps * Empire.TaxStep);
        else empire.SubTaxRate(-steps * Empire.TaxStep);
    }

    // 不再自定：治下之国照帝国的，独立之国回到一成
    public static void Reset(Kingdom kingdom)
    {
        if (Custom(kingdom) && Allowed(kingdom)) kingdom.GetOrCreate().own_tax_rate = -1f;
    }

    // 加减税的悬停说明
    public static string Note(Kingdom kingdom) => LM.Get(!Allowed(kingdom) ? "fiscal_tax_locked"
        : Realm(kingdom) != null ? "fiscal_tax_step_note" : "fiscal_tax_kingdom_note");
}
