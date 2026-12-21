using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 竖屏版面的尺寸(用户 2026-12-21 "很多人是手机界面，能不能单独给手机做一套竖屏适配")。
// 看屏幕宽高比、不看是不是手机；设置「界面版式」可强制。一帧只量一次
public static class TallLayout
{
    public const float W = TallRules.Width;
    // 拖窗口边、转屏时尺寸连着变：停住这么久再重画
    private const float SettleSeconds = 0.2f;

    private static TallMode _mode;
    private static TallMeasure _now;
    private static int _frame = -1;
    private static float _changedAt = -1f;

    public static TallMode Mode
    {
        get => _mode;
        set
        {
            _mode = value;
            _frame = -1;
        }
    }

    // 版面每变一次加一；横屏时拖窗口大小不算
    public static int Version { get; private set; }

    public static bool On => Now.On;
    public static float H => Now.Height;
    public static float Top => Now.Top;
    public static float Bottom => Now.Bottom;
    public static float ColumnPx => Now.ColumnPx;

    // 尺寸停住了
    public static bool Settled
    {
        get
        {
            _ = Now;
            return Time.unscaledTime - _changedAt >= SettleSeconds;
        }
    }

    private static TallMeasure Now
    {
        get
        {
            if (_frame == Time.frameCount) return _now;
            _frame = Time.frameCount;
            Rect safe = Screen.safeArea;
            TallMeasure next = TallRules.Measure(_mode, Screen.width, Screen.height, safe.yMin, safe.yMax);
            if (next.Equals(_now)) return _now;
            _now = next;
            _changedAt = Time.unscaledTime;
            Version++;
            return _now;
        }
    }

    // 竖屏的 390 像素(195 个界面单位)放进这块画布要放大几倍
    public static float ScaleIn(Canvas canvas) => ColumnPx / (W * Pane.K) / Mathf.Max(0.01f, canvas.scaleFactor);
}

// 版面换了、窗口还开着：照新版面把眼下这一页重画一遍
public interface IShellRedraw
{
    void RedrawShell();
}
