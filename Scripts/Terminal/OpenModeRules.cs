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
    // 几秒重看一遍天下、几秒重算一回够得着谁；发给手机至多几国、战报至多留几条
    public float world_seconds = 3f, reach_seconds = 12f;
    // 挑国的地图几秒画一张新的(大家共用)
    public float map_seconds = 20f;
    public int realms = 80, news = 60;
    // 真人答话等几秒；一国至多几个盟友
    public float ask_seconds = 60f;
    public int allies_max = 4;
    // 停战约几年；电脑管的国好感不低于多少才肯立约、肯应约出兵(盟友不看)
    public int truce_years = 5, truce_floor = -40, call_floor = 20;
    // 令称臣：兵力要是对方的几倍
    public float submit_ratio = 3f;
    // 离间：每城花多少、几成机会、隔几个月再来、败露了好感降多少
    public int sow_cost = 20;
    public float sow_odds = 0.5f;
    public int sow_months = 12, sow_grudge = -10;
    // 上不了议和台的仗，电脑管的国打满几个月才肯停
    public int peace_months = 12;
    // 战功：下一城、灭一国各记多少
    public int merit_city = 10, merit_fell = 30;
    // 没有玩家卷入的战事，两边都不少于几城才上战报
    public int news_cities = 3;
    // 直播横幅停几秒、榜上列几国
    public float banner_seconds = 6f;
    public int board_rows = 5;
    // 国力名次在前几成算顺手、后几成算艰难
    public float easy_rank = 0.33f, hard_rank = 0.66f;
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

    public static int Merit(OpenModeConfig c, int taken, int felled) => taken * c.merit_city + felled * c.merit_fell;

    // 名次：比它大的有几个，加一；一样大的并列
    public static int RankOf(IEnumerable<double> all, double own)
    {
        int rank = 1;
        foreach (double value in all)
            if (value > own) rank++;
        return rank;
    }

    // easy 顺手、mid 平平、hard 艰难
    public static string Grade(OpenModeConfig c, int rank, int count)
    {
        if (count <= 1) return "easy";
        float at = (rank - 1f) / (count - 1f);
        return at <= c.easy_rank ? "easy" : at >= c.hard_rank ? "hard" : "mid";
    }

    // 国名底下的玩家名称落在哪：half 是整块字(连名字上下的小字行)高的一半、dip 是弯字垂下去多少、size 是玩家名称的行高。
    // 答名称正中离名字正中多远(往下)
    public static float TagDrop(float half, float dip, float size) => half + Math.Max(0f, dip) + size * 0.5f;
}
