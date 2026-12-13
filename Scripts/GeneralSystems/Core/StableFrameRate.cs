using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 稳定帧率(模组设置"稳定帧率"开关)：把帧率锁在每秒 30 帧、关掉垂直同步(两者一起开会互相打架)。
// 平时的帧都按 33 毫秒匀速出，比"能跑多快跑多快"忽高忽低看着稳；关掉时恢复打开前的设置。
// 游戏自己的设置、别的模组(Optime 每秒把上限写回它自己的值)会改回去，每帧末核对一次、改回来：
// 隔两秒才核对时两边抢着改，帧率在 30 与两百之间来回跳(用户 2026-12-13 "空地图都卡，特别是拖动地图的时候")。
// 拖动、缩放地图时每秒 30 帧看着一顿一顿：镜头在动就放到每秒 60 帧，停下半秒回到 30 帧；世界快慢不变(见 ElapsedScale)。
public static class StableFrameRate
{
    public const int Target = 30;
    // 游戏本体闲着时的帧率(见 SetIdle)
    public const int IdleTarget = 10;
    // 闲着但屏幕上开着核心的实时地图(见 Terminal.CoreLiveMap)：拖动、缩放要顺，放到每秒 60 帧；收起地图回到 10 帧
    public const int ViewTarget = 60;
    // 镜头在动时的帧率、停下多久回到平时那一档
    public const int MovingTarget = 60;
    private const float MovingHoldSeconds = 0.5f;
    private static bool _enabled, _saved, _idle, _viewing;
    private static int _savedFrameRate, _savedVSync, _idleFrameRate, _idleVSync;
    private static float _movingUntil = -1f, _cameraSize;
    private static Vector3 _cameraPosition;

    public static void Set(bool on)
    {
        if (on == _enabled) return;
        _enabled = on;
        if (on)
        {
            if (!_saved)
            {
                _savedFrameRate = Application.targetFrameRate;
                _savedVSync = QualitySettings.vSyncCount;
                _saved = true;
            }
            Apply();
        }
        else if (_saved)
        {
            Application.targetFrameRate = _savedFrameRate;
            QualitySettings.vSyncCount = _savedVSync;
            _saved = false;
        }
    }

    // 游戏本体闲着(这一局交给了服务器核心，本体只剩一块黑屏牌子，见 CoreHost)：帧率压到每秒 10 帧，处理器和显卡都省下来
    // (用户 2026-11-16 "这个本体运行着不会消耗我电脑性能吧"：当时本体空转着每秒四十多帧，占一个多核、一成显卡)。
    // 牌子一秒才换一回字，按钮、快捷键十帧也够用。放开时回到原样；"稳定帧率"开着的回到它那一档
    public static void SetIdle(bool on)
    {
        if (on == _idle) return;
        _idle = on;
        if (on)
        {
            _idleFrameRate = Application.targetFrameRate;
            _idleVSync = QualitySettings.vSyncCount;
            ApplyIdle();
        }
        else if (_enabled) Apply();
        else
        {
            Application.targetFrameRate = _idleFrameRate;
            QualitySettings.vSyncCount = _idleVSync;
        }
    }

    public static void SetViewing(bool on)
    {
        if (on == _viewing) return;
        _viewing = on;
        if (_idle) ApplyIdle();
    }

    // 每帧末走一次(ModClass.LateUpdate)：排在各模组的 Update、协程之后，这一帧里谁改了帧率都在出帧前改回来
    public static void Tick()
    {
        if (!_enabled && !_idle) return;
        if (_idle)
        {
            if (Application.targetFrameRate != IdleRate || QualitySettings.vSyncCount != 0) ApplyIdle();
            return;
        }
        TrackCamera();
        if (Application.targetFrameRate != Rate || QualitySettings.vSyncCount != 0) Apply();
    }

    private static bool Moving => Time.unscaledTime < _movingUntil;
    private static int Rate => Moving ? MovingTarget : Target;

    private static void TrackCamera()
    {
#if !EC_SERVER
        Camera camera = World.world?.camera;
        if (camera == null) return;
        Vector3 position = camera.transform.position;
        float size = camera.orthographicSize;
        // 按着拖动但手停了一下也算在动
        if (MoveCamera.camera_drag_run || (position - _cameraPosition).sqrMagnitude > 1e-6f || Mathf.Abs(size - _cameraSize) > 1e-3f)
            _movingUntil = Time.unscaledTime + MovingHoldSeconds;
        _cameraPosition = position;
        _cameraSize = size;
#endif
    }

    // 原版每帧推进一小步世界时间，帧多世界就快：镜头动着提了帧，每步按上一帧的时长折短，世界快慢与 30 帧时一样。
    // 机器跑不到 30 帧时不折(本来也没快)
    public static float ElapsedScale =>
        _enabled && !_idle && Moving ? Mathf.Clamp(Time.unscaledDeltaTime * Target, Target / (float)MovingTarget, 1f) : 1f;

    private static int IdleRate => _viewing ? ViewTarget : IdleTarget;

    private static void ApplyIdle()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = IdleRate;
    }

    private static void Apply()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = Rate;
    }
}
