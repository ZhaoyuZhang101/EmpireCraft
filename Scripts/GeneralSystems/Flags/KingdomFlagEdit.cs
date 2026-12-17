using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 亲手改国旗(旗帜与颜色窗口用)：整面换一式、换纹样、换旗面三色、换五德。
// 改的都是 FlagState 里那几项参数，旗仍由同一套规则画，所以地图、铭牌、城旗军旗、各窗口、手机终端跟着一起变。
public static partial class KingdomFlagSystem
{
    // 可挑的式样数、纹样数(每页 8 个)
    public const int StyleCount = 40, ChargeCount = 24;

    // 这国眼下那面生成旗的参数(副本，随便改着试画)；不挂生成旗的(原始政体、部落、穿越政权)给 null
    public static FlagSpec EditSpec(Kingdom kingdom) => SpecOf(kingdom)?.Copy();

    // 按一组参数试画一面旗/圆徽(已裁掉透明边)
    public static Sprite Preview(FlagSpec spec, bool badge) => spec == null || !EnsureKit() ? null : Cropped(Make(spec, badge), badge);

    // 第 i 个纹样候选的种子；第 0 个是照规则抽出来的那个
    public static long ChargeAt(FlagSpec spec, int index) =>
        index <= 0 || spec == null ? -1L : (spec.DesignSeed * 31L + index * 7919L) & 0x3FFFFFFFL;

    // 眼下的参数(「还原」用)
    public static (int shift, int virtue, long charge, int a, int b, int c, int d, Data.FlagDesign custom, bool plain)? EditState(Kingdom kingdom)
    {
        if (SpecOf(kingdom) == null) return null;
        Data.FlagState state = FlagRealm(kingdom)?.GetOrCreate().flag_state;
        return state == null ? null : (state.shift, state.virtue, state.charge, state.colorA, state.colorB, state.colorC, state.colorD, state.custom, state.plain);
    }

    // 国号改了(旗上的字跟着国号走)：各处一秒一算的缓存、地图铺旗的像素清掉，下回照新国号画
    public static void NameChanged()
    {
        Recent.Clear();
        ForgetPixels();
    }

    // 改旗：change 里改 FlagState 的参数。亲手改不算换了一面旗，沿革里不另起一条，记在眼下这一条上
    public static void Edit(Kingdom kingdom, Action<Data.FlagState> change)
    {
        if (change == null || SpecOf(kingdom) == null) return;
        Kingdom realm = FlagRealm(kingdom);
        Data.FlagState state = realm?.GetOrCreate().flag_state;
        if (state == null) return;
        int count = state.history?.Count ?? 0;
        Data.FlagEntry last = count > 0 ? state.history[count - 1] : null;
        change(state);
        state.shift = Mathf.Clamp(state.shift, 0, StyleCount - 1);
        state.virtue = ((state.virtue % 5) + 5) % 5;
        // 同文化错开用的签名照新旗重登；各处一秒一算的缓存、地图铺旗的像素清掉
        Signatures.Remove(realm.data.id);
        Recent.Clear();
        ForgetPixels();
        SpecOf(kingdom);
        if (last == null || state.history == null || state.history.Count == 0) return;
        Data.FlagEntry now = state.history[state.history.Count - 1];
        if (now == last) return;
        now.at = last.at;
        now.reason = last.reason;
        state.history.Remove(last);
    }
}
