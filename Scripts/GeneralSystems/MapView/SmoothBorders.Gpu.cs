using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 显卡上色(试验；用户 2026-11-28 问"脏块太耗时""ck3 怎么不卡"，选"照 CK3 改"，先第 0 期、再第 1 期)。
// 以前画布在 CPU 上给每格算好颜色写进整图(世界地图八兆)再传显卡，城一易主就重涂几千格、变的块一多就整张重传。
// 这里照 CK3 的做法：显卡里放
//   · 编号图：每格属于哪座城(平滑过的城轮廓，_tileCity)，被占、逐格推进、无人区补归属的格另记覆盖归属；
//   · 城表：城 → 归属编号(_cityShade)与兼属斜纹几道；斜纹表：每城至多 8 道斜纹的颜色；
//   · 颜色表：归属编号 → 内色、外框色(_palIn、_palOut)；归属信息表：所属帝国(金边，藩国的朝堂赤铜边)、交战表里的位置、悬停提亮；
//   · 交战表：本月真打起来的各方(FrontSystem.HasFront)两两交不交战(战线朱红)，
// 着色器(源码 Tools/MapShader/EmpireMapPalette.shader，打好的包 Assets/Shaders/empiremap.win64，随仓库和发布包走)每帧按编号查表上色，规则同 ColorZone、Lifted：四邻归属不同的画边框
// (水面不算)，边框上挨着交战一方的画朱红、挨着帝国外面的描金(藩国的朝堂描赤铜)，其余外框色；里面内色，兼属的按每两格换一道斜纹，悬停、选中的提亮。
// 第 1 期：整座城换了归属(没被占)只改城表一格，不再逐格重算、重涂(见 ScanCity)；开着时 CPU 不再涂颜色、画布整图不传，关掉时整张重画一遍。
// 还没有：换主翻牌(直接换)、文化宗教这类不按城的图层(照旧 CPU 画)。斜纹按这一格所属的城(CPU 按地块所属的城，城与城交界的几格可能不同)。
// F6 开关，本局有效；不是 Windows、着色器包读不出、显卡不支持、上色出错都退回原来的画法
public static partial class SmoothBorders
{
#if !EC_SERVER
    private static bool _gpuWanted, _gpuTried, _gpuShown, _gpuFull, _gpuOwnerAll;
    private static Shader _gpuShader;
    private static GameObject _gpuObject;
    private static SpriteRenderer _gpuRenderer;
    private static Material _gpuMaterial;
    private static Texture2D _gpuIdTex, _gpuCityTex, _gpuOwnerTex, _gpuInfoTex, _gpuWarTex, _gpuStripeTex;
    // 编号图分块上传的小贴图：一帧里每块各用一张(同画布分块上传，见 SmoothBorders.Upload)
    private static Texture2D[] _gpuStaging = Array.Empty<Texture2D>();
    private static Color32[] _gpuId = Array.Empty<Color32>(), _gpuCity = Array.Empty<Color32>(), _gpuOwner = Array.Empty<Color32>(),
        _gpuInfo = Array.Empty<Color32>(), _gpuWar = Array.Empty<Color32>(), _gpuStripe = Array.Empty<Color32>();
    private static readonly HashSet<int> GpuZones = new();
    private static bool[] _gpuChunkDirty = Array.Empty<bool>();
    private static readonly List<int> GpuChunks = new();
    private static bool _gpuCityDirty, _gpuOwnerDirty, _gpuInfoDirty, _gpuWarDirty, _gpuStripeDirty;
    private static int _gpuOwnerCursor, _gpuStripeCursor, _gpuW, _gpuH, _gpuCols;
    private static float _gpuDrawnAt = -100f;
    // 画布多久没经显卡画就撤掉显卡那一层(换到原版画法的图层)。以前按"两帧没画"判：倍速高时原版图层隔一两帧才更新一次，
    // 显卡上色一开就反复撤掉、重开，每次整张画布连同各表重建一两百毫秒(12-15 日志：开了 F6 画布每帧 3→35 毫秒)
    private const float GpuIdleSeconds = 1.5f;
    private static readonly Color32[] GpuStagingPixels = new Color32[UploadChunk * UploadChunk];
    // 城表、斜纹表：本帧算过的城不再算(斜纹要查兼属)
    private static int[] _gpuCityFrame = Array.Empty<int>();
    // 交战表：位置(1~255) ← 归属编号；名单版本、归属表大小、上回排的时间
    private static readonly Dictionary<int, int> GpuWarSlots = new();
    private static readonly List<int> GpuWarOwners = new();
    private static int _gpuWarVersion = -1, _gpuWarOwnerCount = -1;
    private static float _gpuWarAt = -100f;
    private static bool _gpuWarOverflowLogged;
    // 金边：帝国 → 编号(1 起)
    private static readonly Dictionary<Empire, int> GpuEmpires = new();
    // 悬停、选中变了没有(见 GpuLitStamp)
    private static long _gpuLitStamp;
    private const int GpuTableCols = 256, GpuCityRows = 256, GpuOwnerRows = (MaxOwners * 2 + GpuTableCols - 1) / GpuTableCols,
        GpuInfoRows = (MaxOwners + GpuTableCols - 1) / GpuTableCols;
    private const int GpuStripesPerCity = 8;
    private const ushort GpuWater = 65535, GpuNone = 65534;
    // 编号图每帧至多传几块(多的下一帧接着传)；颜色表、斜纹每帧轮着重取几个(换色、改兼属这类不经重画的变动)
    private const int GpuChunksPerFrame = 256, GpuOwnersPerFrame = 256, GpuStripeCitiesPerFrame = 32;
    // 交战表至多隔几秒重排(议和、宣战不等月底的名单)
    private const float GpuWarSeconds = 5f;

    internal static bool GpuActive => _gpuShown;

    // 每帧(FrameTick)：F6 开关；显卡那一层跟着原版色块层显示、隐藏、淡入淡出；画布一阵子没经显卡画(换到原版画法的图层)就撤掉
    private static void GpuFrame()
    {
        try
        {
            GpuHotkey();
        }
        catch (Exception exception)
        {
            // 没有键盘输入的平台等：不开，不影响原来的画法
            if (!_gpuTried) LogService.LogWarning($"[EmpireCraft][显卡上色] 开关出错：{exception.Message}");
            _gpuTried = true;
            _gpuWanted = false;
        }
        if (!_gpuShown) return;
        ZoneCalculator calc = World.world?.zone_calculator;
        SpriteRenderer source = calc?.sprRnd;
        if (_gpuObject == null || source == null || Time.unscaledTime - _gpuDrawnAt > GpuIdleSeconds)
        {
            GpuOff(calc);
            return;
        }
        _gpuRenderer.enabled = source.enabled;
        _gpuRenderer.color = source.color;
    }

    // F6：开关显卡上色(试验)。原来是 Ctrl+Shift+G，用户 2026-11-28 说按了没反应：卡的时候一帧好几秒，按下、松开都落在同一帧里，
    // 查 G 时 Ctrl、Shift 已经松了；字母键开着中文输入法还会被输入法吃掉。改成单个功能键(原版占了 F7~F11，Steam 截图是 F12)
    private static void GpuHotkey()
    {
        if (!Input.GetKeyDown(KeyCode.F6)) return;
        _gpuWanted = !_gpuWanted;
        string text = NeoModLoader.General.LM.Get(_gpuWanted
            ? GpuShader() != null ? "gpu_tint_on" : "gpu_tint_unavailable"
            : "gpu_tint_off");
        if (_gpuWanted && _gpuShader == null) _gpuWanted = false;
        LogService.LogInfo("[EmpireCraft][显卡上色] " + text);
        // 性能日志里也记一笔：按 F6 前后对照画布各步耗时
        EmpireCraft.Scripts.Diagnostics.PerformanceTraceFile.Record("[EmpireCraft][显卡上色] " + text);
        try { WorldTip.showNow(text, false, "top", 3f); }
        catch (Exception) { }
    }

    private static Shader GpuShader()
    {
        if (_gpuTried) return _gpuShader;
        _gpuTried = true;
        try
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer && Application.platform != RuntimePlatform.WindowsEditor)
            {
                LogService.LogInfo("[EmpireCraft][显卡上色] 这个平台还没有着色器包(只打了 Windows 的)");
                return null;
            }
            // 打好的包放在 Assets/Shaders(进仓库、进发布包)；本机打包工程 .mapshader 的输出留作后备
            string path = Path.Combine(ModClass._declare.FolderPath, "Assets", "Shaders", "empiremap.win64");
            if (!File.Exists(path)) path = Path.Combine(ModClass._declare.FolderPath, ".mapshader", "build", "empiremap.win64");
            if (!File.Exists(path))
            {
                LogService.LogWarning($"[EmpireCraft][显卡上色] 找不到着色器包 {path}");
                return null;
            }
            // 资源包接口按名字反射着调：手机版 NML 在手机上编译模组源码，资源包模块可能没打进游戏，
            // 编译期写死 AssetBundle 类型会让整个模组编不过(见记忆 mobile-nml-compat)；找不到就不开，照旧 CPU 画
            Type bundleType = Type.GetType("UnityEngine.AssetBundle, UnityEngine.AssetBundleModule");
            object bundle = bundleType?.GetMethod("LoadFromFile", new[] { typeof(string) })?.Invoke(null, new object[] { path });
            if (bundle == null)
            {
                LogService.LogWarning($"[EmpireCraft][显卡上色] 着色器包读不出来 {path}");
                return null;
            }
            var assets = bundleType.GetMethod("LoadAllAssets", new[] { typeof(Type) })?.Invoke(bundle, new object[] { typeof(Shader) }) as UnityEngine.Object[];
            Shader shader = assets?.OfType<Shader>().FirstOrDefault();
            if (shader == null || !shader.isSupported)
            {
                LogService.LogWarning($"[EmpireCraft][显卡上色] 包里的着色器{(shader == null ? "没有" : "这台显卡不支持")}");
                return null;
            }
            _gpuShader = shader;
            Material vanilla = World.world?.zone_calculator?.sprRnd?.sharedMaterial;
            LogService.LogInfo($"[EmpireCraft][显卡上色] 读到着色器 {shader.name}；原版色块用的是 {vanilla?.shader?.name ?? "?"}");
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][显卡上色] 读着色器包出错：{exception.Message}");
            _gpuShader = null;
        }
        return _gpuShader;
    }

    // 画布这一帧画完(见 DrawCanvas)：开着显卡上色时把变动写进各表，画布整图不传；返回 false 照旧传画布
    private static bool GpuDraw(ZoneCalculator calc)
    {
        // 国旗图层铺的是旗面，不是按表查的纯色：照 CPU 画
        // 照图例涂的图层(热力图、AI 势力)界线另有画法，着色器里没有，也照 CPU 画
        // 着色器里的界线颜色是沉墨那一种，别的风格也照 CPU 画
        bool want = _gpuWanted && MapTone.Index == 0 && !FlagFillShown && _canvasCityKeyed && !_canvasLegend && _canvasReady && _gpuShader != null && calc?.sprRnd?.sprite != null &&
                    calc.texture != null;
        if (!want)
        {
            GpuOff(calc);
            return false;
        }
        try
        {
            using var timing = FrameProfiler.Measure("显卡上色·同步");
            _gpuDrawnAt = Time.unscaledTime;
            if (!_gpuShown || _gpuObject == null || _gpuW != MapBox.width || _gpuH != MapBox.height) GpuStart(calc);
            else GpuSync();
            GpuUpload();
            calc._dirty = false;
            return true;
        }
        catch (Exception exception)
        {
            LogService.LogError($"[EmpireCraft][显卡上色] 出错，关掉改回原来的画法：{exception}");
            _gpuWanted = false;
            GpuOff(calc);
            return false;
        }
    }

    // 不画了(关了、换到不按城的图层、画布不接手)：撤掉显卡那一层；开着时 CPU 没涂颜色，画布整张重画一遍再传
    private static void GpuOff(ZoneCalculator calc)
    {
        if (!_gpuShown) return;
        _gpuShown = false;
        if (_gpuObject != null) _gpuObject.SetActive(false);
        GpuZones.Clear();
        _canvasReady = false;
        _uploadNow = true;
        if (calc != null) calc._dirty = true;
    }

    // 开起来：建贴图、建那一层，各表整张写一遍；画布那张整图清成透明传一次(之后不再传)
    private static void GpuStart(ZoneCalculator calc)
    {
        _gpuW = MapBox.width;
        _gpuH = MapBox.height;
        int tiles = _gpuW * _gpuH;
        if (_gpuIdTex == null || _gpuIdTex.width != _gpuW || _gpuIdTex.height != _gpuH)
        {
            if (_gpuIdTex != null) UnityEngine.Object.Destroy(_gpuIdTex);
            _gpuIdTex = GpuTexture(_gpuW, _gpuH);
            _gpuId = new Color32[tiles];
        }
        if (_gpuCityTex == null)
        {
            _gpuCityTex = GpuTexture(GpuTableCols, GpuCityRows);
            _gpuCity = new Color32[GpuTableCols * GpuCityRows];
            _gpuCityFrame = new int[GpuTableCols * GpuCityRows];
        }
        if (_gpuOwnerTex == null)
        {
            // 颜色表(还有斜纹表)同原版色块贴图一样按 sRGB 存(颜色空间不论线性还是伽马，取出来的颜色同原来一致)；
            // 存数的表(编号图、城表、归属信息、交战表)按原始字节，取出来不换算
            _gpuOwnerTex = GpuTexture(GpuTableCols, GpuOwnerRows, false);
            _gpuOwner = new Color32[GpuTableCols * GpuOwnerRows];
            _gpuInfoTex = GpuTexture(GpuTableCols, GpuInfoRows);
            _gpuInfo = new Color32[GpuTableCols * GpuInfoRows];
        }
        if (_gpuWarTex == null)
        {
            _gpuWarTex = GpuTexture(256, 256);
            _gpuWar = new Color32[256 * 256];
        }
        GpuEnsureStripes(CityTable.Count);
        _gpuCols = (_gpuW + UploadChunk - 1) / UploadChunk;
        _gpuChunkDirty = new bool[_gpuCols * ((_gpuH + UploadChunk - 1) / UploadChunk)];
        GpuChunks.Clear();
        SpriteRenderer source = calc.sprRnd;
        if (_gpuObject == null)
        {
            _gpuObject = new GameObject("EmpireCraftGpuMap");
            _gpuRenderer = _gpuObject.AddComponent<SpriteRenderer>();
            _gpuMaterial = new Material(_gpuShader);
            _gpuRenderer.sharedMaterial = _gpuMaterial;
        }
        _gpuObject.transform.SetParent(source.transform, false);
        _gpuObject.transform.localPosition = Vector3.zero;
        _gpuObject.transform.localRotation = Quaternion.identity;
        _gpuObject.transform.localScale = Vector3.one;
        Sprite reference = source.sprite;
        // 整张矩形网格：默认的贴合网格按贴图透明度描边裁掉透明处，编号图的透明度那一位是覆盖归属的高字节(大多陆地是 0)，
        // F6 关了再开时按旧编号图裁，陆地成片不画、露出地形，网格简化后还留三角楔块
        if (_gpuRenderer.sprite != null) UnityEngine.Object.Destroy(_gpuRenderer.sprite);
        _gpuRenderer.sprite = Sprite.Create(_gpuIdTex, new Rect(0f, 0f, _gpuW, _gpuH),
            new Vector2(reference.pivot.x / reference.rect.width, reference.pivot.y / reference.rect.height), reference.pixelsPerUnit,
            0, SpriteMeshType.FullRect);
        _gpuRenderer.sortingLayerID = source.sortingLayerID;
        _gpuRenderer.sortingOrder = source.sortingOrder;
        _gpuMaterial.SetTexture("_CityTex", _gpuCityTex);
        _gpuMaterial.SetTexture("_OwnerTex", _gpuOwnerTex);
        _gpuMaterial.SetTexture("_InfoTex", _gpuInfoTex);
        _gpuMaterial.SetTexture("_WarTex", _gpuWarTex);
        _gpuMaterial.SetVector("_MapSize", new Vector4(_gpuW, _gpuH, 0f, 0f));
        _gpuMaterial.SetVector("_CitySize", new Vector4(GpuTableCols, GpuCityRows, 0f, 0f));
        _gpuMaterial.SetVector("_OwnerSize", new Vector4(GpuTableCols, GpuOwnerRows, 0f, 0f));
        _gpuMaterial.SetVector("_InfoSize", new Vector4(GpuTableCols, GpuInfoRows, 0f, 0f));
        _gpuMaterial.SetTexture("_StripeTex", _gpuStripeTex);
        _gpuMaterial.SetVector("_StripeSize", new Vector4(GpuTableCols, _gpuStripeTex.height, GpuStripesPerCity, 0f));
        _gpuObject.SetActive(true);
        GpuEmpires.Clear();
        _gpuWarVersion = _gpuWarOwnerCount = -1;
        // 各表整张写
        for (int t = 0; t < tiles && t < _tileCity.Length; t++) _gpuId[t] = GpuIdOf(t);
        _gpuIdTex.SetPixels32(_gpuId);
        _gpuIdTex.Apply(false);
        Array.Clear(_gpuCity, 0, _gpuCity.Length);
        Array.Clear(_gpuCityFrame, 0, _gpuCityFrame.Length);
        GpuWarRebuild();
        for (int city = 1; city < CityTable.Count && city < _gpuCity.Length && city < _cityShade.Length; city++) GpuCityEntry(city);
        _gpuCityDirty = true;
        _gpuLitStamp = GpuLitStamp();
        ResetLit();
        GpuOwnersAll();
        GpuZones.Clear();
        _gpuFull = _gpuOwnerAll = false;
        GpuFlags();
        // 画布那张整图清成透明(画布自己的像素数组不动，关掉时整张重画)
        var clear = new Color32[calc.texture.width * calc.texture.height];
        calc.texture.SetPixels32(clear);
        calc.texture.Apply(false);
        _gpuShown = true;
        LogService.LogInfo($"[EmpireCraft][显卡上色] 开始：{_gpuW}×{_gpuH} 格，{CityTable.Count - 1} 座城，{OwnerTable.Count - 1} 方，交战 {GpuWarOwners.Count} 方");
    }

    private static Texture2D GpuTexture(int width, int height, bool raw = true) =>
        new(width, height, TextureFormat.RGBA32, false, raw)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };

    private static Color32 Pack(int low, int high) =>
        new((byte)(low & 255), (byte)((low >> 8) & 255), (byte)(high & 255), (byte)((high >> 8) & 255));

    private static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    // 着色器开关：战线(打仗、按控制方的图层)、金边(国家图层)、斜纹(纯净地图)、提亮幅度
    private static void GpuFlags()
    {
        _gpuMaterial.SetVector("_Flags", new Vector4(_canvasFront ? 1f : 0f, _canvasGold ? 1f : 0f, _canvasPure ? 1f : 0f, HighlightLift));
    }

    // 一格的编号：城编号 + 覆盖归属(同 OwnZone 的结果：归城的格照城的归属就记 0)
    private static Color32 GpuIdOf(int t)
    {
        int city = _tileCity[t];
        int owner = t < _owner.Length ? _owner[t] : 0;
        int cover;
        if (_water[t]) cover = GpuWater;
        else if (city != 0) cover = owner == 0 ? GpuNone : city < _cityShade.Length && owner == _cityShade[city] ? 0 : owner;
        else cover = owner;
        return Pack(city, cover);
    }

    // 画布这一帧重算过归属的块(见 CanvasProcess)：编号图、城表照着改
    private static void GpuMark(int zoneId)
    {
        if (_gpuShown) GpuZones.Add(zoneId);
    }

    // 整座城换了归属、样子(没被占，见 ScanCity)：只改城表这一格
    private static void GpuRetint(int city)
    {
        if (!_gpuShown || city <= 0 || city >= _gpuCity.Length || city >= _cityShade.Length) return;
        _gpuCityFrame[city] = 0;
        GpuCityEntry(city);
    }

    private static void GpuSync()
    {
        GpuFlags();
        if (_gpuFull)
        {
            _gpuFull = false;
            for (int zone = 0; zone < _zonesX * _zonesY; zone++) GpuZones.Add(zone);
            _gpuOwnerAll = true;
        }
        if (FrontSystem.FrontVersion != _gpuWarVersion || OwnerTable.Count != _gpuWarOwnerCount || Time.unscaledTime - _gpuWarAt >= GpuWarSeconds)
            GpuWarRebuild();
        long lit = GpuLitStamp();
        if (lit != _gpuLitStamp)
        {
            _gpuLitStamp = lit;
            ResetLit();
            _gpuOwnerAll = true;
        }
        if (_gpuOwnerAll)
        {
            _gpuOwnerAll = false;
            GpuOwnersAll();
        }
        GpuEnsureStripes(CityTable.Count);
        foreach (int zoneId in GpuZones)
        {
            int zx = zoneId % _zonesX, zy = zoneId / _zonesX;
            bool changed = false;
            int lastCity = -1, lastOwner = -1;
            for (int y = zy * ZoneSize; y < zy * ZoneSize + ZoneSize && y < _gpuH; y++)
            for (int x = zx * ZoneSize; x < zx * ZoneSize + ZoneSize && x < _gpuW; x++)
            {
                int t = y * _gpuW + x;
                int tileCity = _tileCity[t];
                if (tileCity != lastCity)
                {
                    lastCity = tileCity;
                    if (tileCity > 0 && tileCity < _gpuCity.Length && tileCity < _cityShade.Length) GpuCityEntry(tileCity);
                }
                // 新出现的一方当帧取色，不等轮到(否则透明好几帧)
                int owner = _owner[t];
                if (owner != lastOwner)
                {
                    lastOwner = owner;
                    if (owner > 0) GpuOwnerEntry(owner);
                }
                Color32 id = GpuIdOf(t);
                if (Same(_gpuId[t], id)) continue;
                _gpuId[t] = id;
                changed = true;
            }
            if (changed) GpuChunk(zx * ZoneSize, zy * ZoneSize);
        }
        GpuZones.Clear();
        // 轮着重取：各方的颜色(国家换色、建帝国这类不经重画的变动)、各城的斜纹(兼属变了)
        int count = OwnerTable.Count;
        for (int i = 0; i < GpuOwnersPerFrame && count > 1; i++)
        {
            if (++_gpuOwnerCursor >= count) _gpuOwnerCursor = 1;
            GpuOwnerEntry(_gpuOwnerCursor);
        }
        int cities = Math.Min(CityTable.Count, Math.Min(_gpuCity.Length, _cityShade.Length));
        for (int i = 0; i < GpuStripeCitiesPerFrame && cities > 1; i++)
        {
            if (++_gpuStripeCursor >= cities) _gpuStripeCursor = 1;
            _gpuCityFrame[_gpuStripeCursor] = 0;
            GpuCityEntry(_gpuStripeCursor);
        }
    }

    // 城表一格：归属编号、斜纹几道(斜纹表里这座城那几格同时写)；一帧一城只算一次
    private static void GpuCityEntry(int city)
    {
        int frame = Time.frameCount;
        if (_gpuCityFrame[city] == frame) return;
        _gpuCityFrame[city] = frame;
        int shade = _cityShade[city];
        if (shade > 0) GpuOwnerEntry(shade);
        int stripes = GpuStripes(city);
        Color32 entry = new((byte)(shade & 255), (byte)((shade >> 8) & 255), (byte)stripes, 0);
        if (Same(_gpuCity[city], entry)) return;
        _gpuCity[city] = entry;
        _gpuCityDirty = true;
    }

    // 斜纹表：同 ColorZone 取这座城的兼属颜色(DeJureShareSystem.StripeColors)，至多 GpuStripesPerCity 道
    private static int GpuStripes(int city)
    {
        if (!_canvasPure || city >= CityTable.Count) return 0;
        City c = CityTable[city];
        if (c == null || !c.isAlive()) return 0;
        Color32[] colors = DeJureShareSystem.StripeColors(c);
        int count = colors == null ? 0 : Math.Min(GpuStripesPerCity, colors.Length);
        GpuEnsureStripes(city + 1);
        for (int i = 0; i < count; i++)
        {
            Color32 color = colors[i];
            int at = city * GpuStripesPerCity + i;
            if (Same(_gpuStripe[at], color)) continue;
            _gpuStripe[at] = color;
            _gpuStripeDirty = true;
        }
        return count;
    }

    private static void GpuEnsureStripes(int cities)
    {
        int needed = Math.Max(256, cities) * GpuStripesPerCity;
        if (_gpuStripe.Length >= needed && _gpuStripeTex != null) return;
        int capacity = 256;
        while (capacity * GpuStripesPerCity < needed) capacity *= 2;
        int rows = capacity * GpuStripesPerCity / GpuTableCols;
        Array.Resize(ref _gpuStripe, capacity * GpuStripesPerCity);
        if (_gpuStripeTex != null) UnityEngine.Object.Destroy(_gpuStripeTex);
        _gpuStripeTex = GpuTexture(GpuTableCols, rows, false);
        _gpuStripeDirty = true;
        if (_gpuMaterial != null)
        {
            _gpuMaterial.SetTexture("_StripeTex", _gpuStripeTex);
            _gpuMaterial.SetVector("_StripeSize", new Vector4(GpuTableCols, rows, GpuStripesPerCity, 0f));
        }
    }

    private static void GpuOwnersAll()
    {
        for (int owner = 1; owner < OwnerTable.Count; owner++) GpuOwnerEntry(owner);
    }

    // 颜色表一方：第 2o 格内色、2o+1 外框色；归属信息表第 o 格：帝国编号(R、G)、交战表位置(B)、标记(A：128 提亮，64 藩国的朝堂)
    private const int GpuLit = 128, GpuVassal = 64;

    private static void GpuOwnerEntry(int owner)
    {
        if (owner <= 0 || owner * 2 + 1 >= _gpuOwner.Length || owner >= _gpuInfo.Length || owner >= OwnerTable.Count) return;
        Palette(owner);
        IMetaObject meta = OwnerTable[owner];
        int empire = GpuEmpireIndex(_palEmpire[owner]);
        int slot = GpuWarSlots.TryGetValue(owner, out int found) ? found : 0;
        bool lit = meta != null && Lit(meta);
        GpuPut(_gpuOwner, owner * 2, _palIn[owner], ref _gpuOwnerDirty);
        GpuPut(_gpuOwner, owner * 2 + 1, _palOut[owner], ref _gpuOwnerDirty);
        GpuPut(_gpuInfo, owner, new Color32((byte)(empire & 255), (byte)((empire >> 8) & 255), (byte)slot, (byte)((lit ? GpuLit : 0) | (_palCopper[owner] ? GpuVassal : 0))), ref _gpuInfoDirty);
    }

    private static void GpuPut(Color32[] table, int at, Color32 value, ref bool dirty)
    {
        if (Same(table[at], value)) return;
        table[at] = value;
        dirty = true;
    }

    private static int GpuEmpireIndex(Empire empire)
    {
        if (empire == null) return 0;
        if (GpuEmpires.TryGetValue(empire, out int index)) return index;
        index = GpuEmpires.Count + 1;
        if (index > 65533)
        {
            GpuEmpires.Clear();
            index = 1;
            _gpuOwnerAll = true;
        }
        GpuEmpires[empire] = index;
        return index;
    }

    // 交战表：本月真打起来的各方(国家或帝国核心在 FrontSystem 的名单里)排进 1~255，两两按 AtWarMeta 记交不交战(同 ColorZone 的 Hostile)
    private static void GpuWarRebuild()
    {
        _gpuWarVersion = FrontSystem.FrontVersion;
        _gpuWarOwnerCount = OwnerTable.Count;
        _gpuWarAt = Time.unscaledTime;
        var before = new Dictionary<int, int>(GpuWarSlots);
        GpuWarSlots.Clear();
        GpuWarOwners.Clear();
        int skipped = 0;
        for (int owner = 1; owner < OwnerTable.Count; owner++)
        {
            Kingdom kingdom = OwnerTable[owner] is Kingdom k ? k : (OwnerTable[owner] as Empire)?.CoreKingdom;
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            Kingdom realm = FrontSystem.Realm(kingdom);
            if (!FrontSystem.InFront(kingdom.id) && (realm?.data == null || !FrontSystem.InFront(realm.id))) continue;
            if (GpuWarOwners.Count >= 255)
            {
                skipped++;
                continue;
            }
            GpuWarOwners.Add(owner);
            GpuWarSlots[owner] = GpuWarOwners.Count;
        }
        if (skipped > 0 && !_gpuWarOverflowLogged)
        {
            _gpuWarOverflowLogged = true;
            LogService.LogWarning($"[EmpireCraft][显卡上色] 真打起来的超过 255 方，{skipped} 方不画战线");
        }
        Array.Clear(_gpuWar, 0, _gpuWar.Length);
        for (int i = 0; i < GpuWarOwners.Count; i++)
        for (int j = 0; j < GpuWarOwners.Count; j++)
        {
            if (i == j || !AtWarMeta(OwnerTable[GpuWarOwners[i]], OwnerTable[GpuWarOwners[j]])) continue;
            _gpuWar[(j + 1) * 256 + i + 1] = new Color32(255, 0, 0, 255);
        }
        _gpuWarDirty = true;
        foreach (KeyValuePair<int, int> pair in before)
            if (!GpuWarSlots.TryGetValue(pair.Key, out int now) || now != pair.Value) GpuOwnerEntry(pair.Key);
        foreach (KeyValuePair<int, int> pair in GpuWarSlots)
            if (!before.TryGetValue(pair.Key, out int was) || was != pair.Value) GpuOwnerEntry(pair.Key);
    }

    // 悬停、选中的那几方(同 Lit 的依据)：变了就把各方的提亮重取一遍
    private static long GpuLitStamp()
    {
        unchecked
        {
            long stamp = 17;
            long Hash(object value) => value == null ? 0 : global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value) + 1L;
            stamp = stamp * 31 + Hash(_hover);
            stamp = stamp * 31 + Hash(_hoverRealm);
            stamp = stamp * 31 + ActiveMetas.Count;
            long sum = 0;
            foreach (IMetaObject meta in ActiveMetas) sum += Hash(meta) * 1_000_003L;
            stamp = stamp * 31 + sum;
            ZoneCalculator calc = World.world?.zone_calculator;
            bool animation = calc != null && calc._cached_check_animation;
            stamp = stamp * 31 + (animation ? 1 : 0);
            stamp = stamp * 31 + (animation && !calc._selected_nano_object.isRekt() ? Hash(calc._selected_nano_object) : 0);
            return stamp;
        }
    }

    private static void GpuChunk(int x, int y)
    {
        int chunk = y / UploadChunk * _gpuCols + x / UploadChunk;
        if (chunk < 0 || chunk >= _gpuChunkDirty.Length || _gpuChunkDirty[chunk]) return;
        _gpuChunkDirty[chunk] = true;
        GpuChunks.Add(chunk);
    }

    // 传：城表、颜色表、交战表、斜纹表整张(都在几百 KB 以内)；编号图只传变了的 64×64 块，每帧至多 GpuChunksPerFrame 块
    private static void GpuUpload()
    {
        if (_gpuCityDirty)
        {
            _gpuCityTex.SetPixels32(_gpuCity);
            _gpuCityTex.Apply(false);
            _gpuCityDirty = false;
        }
        if (_gpuOwnerDirty)
        {
            _gpuOwnerTex.SetPixels32(_gpuOwner);
            _gpuOwnerTex.Apply(false);
            _gpuOwnerDirty = false;
        }
        if (_gpuInfoDirty)
        {
            _gpuInfoTex.SetPixels32(_gpuInfo);
            _gpuInfoTex.Apply(false);
            _gpuInfoDirty = false;
        }
        if (_gpuWarDirty)
        {
            _gpuWarTex.SetPixels32(_gpuWar);
            _gpuWarTex.Apply(false);
            _gpuWarDirty = false;
        }
        if (_gpuStripeDirty && _gpuStripeTex != null)
        {
            _gpuStripeTex.SetPixels32(_gpuStripe);
            _gpuStripeTex.Apply(false);
            _gpuStripeDirty = false;
        }
        if (GpuChunks.Count == 0) return;
        if (!CopySupported())
        {
            _gpuIdTex.SetPixels32(_gpuId);
            _gpuIdTex.Apply(false);
            foreach (int chunk in GpuChunks) _gpuChunkDirty[chunk] = false;
            GpuChunks.Clear();
            return;
        }
        int batch = Math.Min(GpuChunks.Count, GpuChunksPerFrame);
        if (_gpuStaging.Length < batch)
        {
            int old = _gpuStaging.Length;
            Array.Resize(ref _gpuStaging, Math.Min(GpuChunksPerFrame, Math.Max(batch, old * 2)));
            for (int i = old; i < _gpuStaging.Length; i++) _gpuStaging[i] = GpuTexture(UploadChunk, UploadChunk);
        }
        int done = 0;
        for (; done < batch; done++)
        {
            int chunk = GpuChunks[done];
            _gpuChunkDirty[chunk] = false;
            int x0 = chunk % _gpuCols * UploadChunk, y0 = chunk / _gpuCols * UploadChunk;
            int width = Math.Min(UploadChunk, _gpuW - x0), height = Math.Min(UploadChunk, _gpuH - y0);
            if (width <= 0 || height <= 0) continue;
            for (int row = 0; row < height; row++)
                Array.Copy(_gpuId, (y0 + row) * _gpuW + x0, GpuStagingPixels, row * UploadChunk, width);
            Texture2D staging = _gpuStaging[done];
            staging.SetPixels32(GpuStagingPixels);
            staging.Apply(false);
            Graphics.CopyTexture(staging, 0, 0, 0, 0, width, height, _gpuIdTex, 0, 0, x0, y0);
        }
        GpuChunks.RemoveRange(0, done);
    }
#else
    private static void GpuFrame() { }
    private static bool GpuDraw(ZoneCalculator calc) => false;
    private static void GpuOff(ZoneCalculator calc) { }
    private static void GpuMark(int zoneId) { }
    private static void GpuRetint(int city) { }
    internal static bool GpuActive => false;
    private static bool _gpuFull, _gpuOwnerAll;
#endif
}
