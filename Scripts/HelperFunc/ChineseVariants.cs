using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.HelperFunc;

// 简繁对照(OpenCC 的 Assets/Fonts/OpenCC/STCharacters.txt，一行"简\t繁 繁")：字形包只收了一种写法时互查。
// 铭牌字体(BundledTerritoryFonts)、书册封面与印章(BookCover)共用
public static class ChineseVariants
{
    private static Dictionary<char, char[]> _traditional;
    private static Dictionary<char, char> _simplified;

    // 繁体字对应的简体字(同一张表反查)；不是繁体字返回 '\0'
    public static char Simplified(char character)
    {
        if (_simplified == null)
        {
            if (_traditional == null) LoadTraditional();
            _simplified = new Dictionary<char, char>();
            foreach (KeyValuePair<char, char[]> pair in _traditional)
                foreach (char traditional in pair.Value)
                    if (traditional != pair.Key && !_simplified.ContainsKey(traditional)) _simplified[traditional] = pair.Key;
        }
        return _simplified.TryGetValue(character, out char simple) ? simple : '\0';
    }

    public static IEnumerable<char> Traditionals(char character)
    {
        if (_traditional == null) LoadTraditional();
        return _traditional.TryGetValue(character, out char[] values) ? values : Array.Empty<char>();
    }

    private static void LoadTraditional()
    {
        _traditional = new Dictionary<char, char[]>();
        string path = Path.Combine(ModClass._declare.FolderPath, "Assets", "Fonts", "OpenCC", "STCharacters.txt");
        try
        {
            if (!File.Exists(path))
            {
                LogService.LogWarning($"[EmpireCraft] 简繁对照表不存在: {path}");
                return;
            }
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.Length < 3 || line[0] == '#') continue;
                string[] parts = line.Split('\t');
                if (parts.Length < 2 || parts[0].Length != 1) continue;
                char[] values = parts[1].Split(' ').Where(value => value.Length == 1).Select(value => value[0]).ToArray();
                if (values.Length > 0) _traditional[parts[0][0]] = values;
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 读取简繁对照表失败: {exception.Message}");
        }
    }
}
