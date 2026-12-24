using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 自创的封号，只存名字("冠军")，爵级封的时候另选(用户 2026-12-25 "玩家也可以自创虚爵，也能够保存，全局的")：存在本机 mods_config/EmpireCraft/peerages.json，
// 不跟存档走，所有存档共用。封爵时从这里挑(见 DirectPeerage)
public static class PeerageShelf
{
    public const int Most = 200, NameLimit = 16;

    public sealed class Entry
    {
        public string name = "";
    }

    // 存在哪个目录，空 = 加载器的设置目录(测试另指)
    public static string Folder;

    private static readonly JsonShelf<Entry> Shelf = new("自创爵号", () => Path.Combine(Folder ?? Path.Combine(ModClass.ModsConfigFolder(), "EmpireCraft"), "peerages.json"), Clean);

    // 后存的在前
    public static IReadOnlyList<Entry> All => (IReadOnlyList<Entry>)Shelf.Load() ?? Array.Empty<Entry>();

    // 存不了的原因(语言键)，存好了(或本来就有)为 null
    public static string Keep(string name)
    {
        var entry = new Entry { name = name };
        if (!Clean(entry) || Shelf.Load() is not { } all) return "peerage_shelf_failed";
        if (all.Any(kept => kept.name == entry.name)) return null;
        return all.Count >= Most ? "peerage_shelf_full" : Shelf.Add(entry) ? null : "peerage_shelf_failed";
    }

    public static bool Drop(Entry entry) => Shelf.Drop(entry);

    public static void Forget() => Shelf.Forget();

    private static bool Clean(Entry entry)
    {
        string name = entry?.name?.Trim() ?? "";
        if (name.Length == 0) return false;
        entry.name = name.Length > NameLimit ? name.Substring(0, NameLimit) : name;
        return true;
    }

    // 伯、侯、公、王
    public static readonly PeeragesLevel[] Ranks = { PeeragesLevel.peerages_5, PeeragesLevel.peerages_4, PeeragesLevel.peerages_3, PeeragesLevel.peerages_2 };
}
