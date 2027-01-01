using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Terminal;

// 开盘模式的数值(配置见 Scripts/Regimes/Configs/OpenMode.json，用在 TerminalHost.Open)
public sealed class OpenModeConfig
{
    // 房间里至多几部手机、至多几人各领一国；领着国的离线几分钟(现实时间)把国交还
    public int room = 200, players = 64, idle_minutes = 5;
    // 几秒重看一遍天下、几秒重算一回够得着谁
    public float world_seconds = 3f, reach_seconds = 12f;
    // 地图几秒看一遍(大家共用，变了才发)
    public float map_seconds = 8f;
    // 军队几秒看一遍、至多发几支；派兵点在野地里，几格以内的城算数；结算时每边至多列几座城
    public float army_seconds = 4f;
    public int armies = 240, march_near = 10, desk_cities = 12;
    // 发给手机至多几国、战报至多留几条
    public int realms = 80, news = 60;
    // 真人答话等几秒；一国至多几个盟友
    public float ask_seconds = 60f;
    public int allies_max = 4;
    // 背盟：对方记恨多少
    public int break_grudge = 10;
    // 上不了议和台的仗，电脑管的国打满几个月才肯停
    public int peace_months = 12;
    // 没有玩家卷入的战事，两边都不少于几城才上战报
    public int news_cities = 3;
    // 直播横幅停几秒、榜上列几国
    public float banner_seconds = 6f;
    public int board_rows = 5;
}

public static class OpenModeRules
{
    private static OpenModeConfig _config;

    public static OpenModeConfig Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "OpenMode.json");
                _config = JsonConvert.DeserializeObject<OpenModeConfig>(File.ReadAllText(path)) ?? new OpenModeConfig();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][开盘] OpenMode.json 读取失败，照默认数值: {exception.Message}");
                _config = new OpenModeConfig();
            }
            return _config;
        }
    }

    // 排在第 place 位(从 0 数)的人眼下能不能挑国：空位够排在前面的人先挑，还没领满
    public static bool MayPick(int place, int free, int playing, int most) => place >= 0 && place < Math.Min(free, most - playing);

    // 国名底下的玩家名称落在哪：half 是整块字(连名字上下的小字行)高的一半、dip 是弯字垂下去多少、size 是玩家名称的行高。
    // 答名称正中离名字正中多远(往下)
    public static float TagDrop(float half, float dip, float size) => half + Math.Max(0f, dip) + size * 0.5f;
}
