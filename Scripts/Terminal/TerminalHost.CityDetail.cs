using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 手机舆图拉近看城(用户 2026-12-11 "为什么放大后也不加载细节呢")：山川那一份一格一个颜色，拉得再近也只是大方块。
// 游戏里纯净地图拉近有城市精细层(一格 4×4，PureMapPatch.BuildDetail)：手机拉近时要镜头里最近几座城的精细图，
// 主线程排队一座座画(一座几十毫秒)，画成 PNG 存着，网络线程只从存着的里取。
// 平面图指纹(DetailKey)变了重画；手机按新地址重取，旧图可以让手机长存。只给这个席位图上看得见的城(见 BuildMap 的 DetailCities)
public static partial class TerminalHost
{
    private const int DetailWarmMs = 25, MaxDetailPngs = 400;
    private const float DetailRecheckSeconds = 20f;

    private sealed class DetailEntry
    {
        public string Json;
        public float At;
    }

    // 城编号 → 备好的(图的位置、大小、地址)；地址 → PNG
    private static readonly ConcurrentDictionary<long, DetailEntry> DetailReady = new();
    private static readonly ConcurrentDictionary<string, byte[]> DetailPngs = new();
    private static readonly ConcurrentQueue<long> DetailWant = new();
    private static readonly ConcurrentDictionary<long, byte> DetailQueued = new();

    // 网络线程：POST /api/citydetail {id}
    private static TerminalServer.Reply CityDetailReply(Seat seat, string body)
    {
        if (!long.TryParse(Field(body, "id"), out long id)) return TerminalServer.Reply.Error(400, "bad_request");
        HashSet<long> seen = seat.DetailCities;
        if (seen == null || !seen.Contains(id)) return TerminalServer.Reply.Json("{\"ready\":true,\"none\":true}");
        bool have = DetailReady.TryGetValue(id, out DetailEntry entry);
        // 没有的、放了一阵的排队(主线程对一遍指纹，没变就不重画)
        if ((!have || Time.realtimeSinceStartup - entry.At > DetailRecheckSeconds) && DetailQueued.TryAdd(id, 0)) DetailWant.Enqueue(id);
        return have ? TerminalServer.Reply.Json(entry.Json) : TerminalServer.Reply.Json("{\"ready\":false}");
    }

    // 网络线程：GET /citydetail/<城编号>-<指纹>.png
    private static TerminalServer.Reply? CityDetailPng(string method, string path)
    {
        if (method != "GET" || !path.StartsWith("/citydetail/", StringComparison.Ordinal) || !path.EndsWith(".png", StringComparison.Ordinal)) return null;
        string tag = path.Substring(12, path.Length - 16);
        return DetailPngs.TryGetValue(tag, out byte[] png)
            ? new TerminalServer.Reply { Status = 200, Type = "image/png", Body = png, MaxAge = 86400 }
            : TerminalServer.Reply.Error(404, "no_detail");
    }

    // 主线程(见 RunTerrain)：每回至多花 DetailWarmMs 画排着的城，至少画一座
    private static void RunCityDetail()
    {
        if (DetailWant.IsEmpty || !PureMapMode.Enabled) return;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < DetailWarmMs && DetailWant.TryDequeue(out long id))
        {
            DetailQueued.TryRemove(id, out _);
            try
            {
                BuildCityDetail(id);
            }
            catch (Exception)
            {
                // 这座城一时画不成：手机下回再要
            }
        }
    }

    private static void BuildCityDetail(long id)
    {
        City city = World.world?.cities?.get(id);
        float now = Time.realtimeSinceStartup;
        if (city?.data == null || city.isRekt() || !PureMapPatch.DetailEligible(city))
        {
            DetailReady[id] = new DetailEntry { Json = "{\"ready\":true,\"none\":true}", At = now };
            return;
        }
        // 色调同游戏里的新版地图(见 MapTone)：国色先压过，精细图出来时再过一遍城市的色调
        Color32 tint = MapTone.NationInk(PureMapPatch.DetailTint(city, raw: true));
        int key = PureMapPatch.DetailKey(city, tint);
        string tag = id + "-" + ((uint)key).ToString("x8");
        if (DetailReady.TryGetValue(id, out DetailEntry old) && DetailPngs.ContainsKey(tag) && old.Json.Contains(tag))
        {
            old.At = now;
            return;
        }
        PureMapPatch.DetailImage image = PureMapPatch.BuildDetail(city, tint);
        if (image?.Pixels == null) return;
        int scale = PureMapPatch.DetailScale, pw = image.W * scale, ph = image.H * scale;
        if (image.Pixels.Length < pw * ph) return;
        // 游戏画布的行往北增，PNG 从上往下：翻过来
        var raw = new byte[ph * (pw * 4 + 1)];
        for (int y = 0; y < ph; y++)
        {
            int row = y * (pw * 4 + 1), src = (ph - 1 - y) * pw;
            for (int x = 0; x < pw; x++)
            {
                Color32 c = image.Pixels[src + x];
                int at = row + 1 + x * 4;
                raw[at] = c.r;
                raw[at + 1] = c.g;
                raw[at + 2] = c.b;
                raw[at + 3] = c.a;
            }
        }
        using var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
        var head = new byte[13];
        BigEndian(head, 0, pw);
        BigEndian(head, 4, ph);
        head[8] = 8;
        head[9] = 6;
        PngChunk(png, "IHDR", head);
        PngChunk(png, "IDAT", Zlib(raw));
        PngChunk(png, "IEND", Array.Empty<byte>());
        if (DetailPngs.Count >= MaxDetailPngs) DetailPngs.Clear();
        DetailPngs[tag] = png.ToArray();
        // 位置按手机的山川坐标(格，北在上)：左上角 x、y，宽高(格)
        int top = MapBox.height - (image.Y0 + image.H);
        DetailReady[id] = new DetailEntry
        {
            Json = "{\"ready\":true,\"x\":" + image.X0 + ",\"y\":" + top + ",\"w\":" + image.W + ",\"h\":" + image.H + ",\"src\":\"/citydetail/" + tag + ".png\"}",
            At = now
        };
    }

    private static void ResetCityDetail()
    {
        DetailReady.Clear();
        DetailPngs.Clear();
        while (DetailWant.TryDequeue(out _))
        {
        }
        DetailQueued.Clear();
    }
}
