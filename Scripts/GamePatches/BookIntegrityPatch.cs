#if !EC_SERVER
using System;
using System.Collections.Generic;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GamePatches;

// 写了一半的书(2026-12-20 好几位反馈存档读不进来，新存的也一样)：原版写书先把书登记进书库(newObject)，再起书名、填书种。
// 起书名时"随便一个宗族"之类的代入先看管理器里有没有(数的是实有的)，再从缓存名单里随机挑(名单每帧固定时候才重建)。
// 纯净地图里地图上的宗族极少，请来的读书人刚新建了宗族，实有的数上了、名单还是旧的，挑出来是空的就抛空引用
// (日志"士人著述失败"，原版 NameGeneratorReplacers.replaceAnyClan)。调用处接住了异常，登记了的空书却留在书库里，
// 跟着存进存档；原版读档取书种资产时键为空就崩，读档停在"读书"这一步，后面的文化、宗族、国家、城市都读不进来。
// 这里：动笔前把起书名要随机挑的几份名单刷新一遍；作者没有国家、语言、文化不动笔(原版写书和起书名直接取这几样)；
// 写书中途还是出了错，撤掉这一回登记的书再照抛。已经存进存档的空书读档时剔掉，见 ForeignSaveRepairPatch.RepairBooks
public class BookIntegrityPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        var harmony = new Harmony(nameof(BookIntegrityPatch));
        harmony.Patch(AccessTools.Method(typeof(BookManager), nameof(BookManager.newBook), new[] { typeof(Actor) }),
            prefix: new HarmonyMethod(typeof(BookIntegrityPatch), nameof(BeforeNewBook)),
            finalizer: new HarmonyMethod(typeof(BookIntegrityPatch), nameof(AfterNewBook)));
        harmony.Patch(AccessTools.Method(typeof(Book), nameof(Book.newBook)),
            finalizer: new HarmonyMethod(typeof(BookIntegrityPatch), nameof(AfterFillBook)));
    }

    public static bool BeforeNewBook(Actor pActor, ref Book __result)
    {
        if (pActor?.kingdom == null || pActor.language == null || pActor.culture == null)
        {
            __result = null;
            return false;
        }
        RefreshPickLists();
        return true;
    }

    // 书名里"随便一个城、国、宗族、文化、家族、亚种"从这几份名单里挑：名单旧了(刚有新建或撤掉的)先照实有的重建
    private static void RefreshPickLists()
    {
        MapBox world = World.world;
        if (world == null) return;
        world.clans?.checkLists();
        world.cities?.checkLists();
        world.kingdoms?.checkLists();
        world.cultures?.checkLists();
        world.families?.checkLists();
        world.subspecies?.checkLists();
    }

    // 书种还没填上就出了错(取作者特质、语言文化宗教的书中特质时)：撤掉书库里没有书种的书
    public static Exception AfterNewBook(Exception __exception)
    {
        if (__exception != null) Purge(null, __exception);
        return __exception;
    }

    // 起书名、填作者时出了错：撤掉这一本
    public static Exception AfterFillBook(Book __instance, Exception __exception)
    {
        if (__exception != null) Purge(__instance, __exception);
        return __exception;
    }

    private static void Purge(Book book, Exception exception)
    {
        try
        {
            BookManager books = World.world?.books;
            if (books == null) return;
            var doomed = new List<Book>();
            if (book != null) doomed.Add(book);
            else
                foreach (Book item in books)
                    if (item?.data != null && string.IsNullOrEmpty(item.data.book_type)) doomed.Add(item);
            foreach (Book item in doomed)
            {
                books.removeObject(item);
                // 原版删书记作焚书，这几本不是烧掉的
                World.world.game_stats.data.booksBurnt--;
                World.world.map_stats.booksBurnt--;
            }
            if (doomed.Count > 0)
                LogService.LogWarning($"[EmpireCraft][藏书] 写书出错，撤掉写了一半的书 {doomed.Count} 本: {exception}");
        }
        catch (Exception error)
        {
            LogService.LogWarning($"[EmpireCraft][藏书] 撤掉写了一半的书失败: {error.Message}");
        }
    }
}
#endif
