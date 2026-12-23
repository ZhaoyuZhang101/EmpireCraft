using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems;

// 封皮用料
public enum BookGrain { Cloth, Leather, Hide, Wood, Fibre, Birch }

// 装订样子(封面上那一处辨识点)
public enum BookBinding { Stitched, Spine, Star, Strap, Cords, Stepped, Sewn, Modern }

// 各文化的书籍样式(用户 2026-12-24 "不同文化的书籍样式不一样吧"，看过几版样图后定)：
// 深色素面、一道细线、一枚国徽、一个书名；文化差别只靠装订、用料与颜色，不加花边、包角、底纹，不打光。
// 按谱系分(见 CultureDoctrines.SetOf)，没有的谱系用华夏的
public sealed class BookStyle
{
    public string Set;
    // 竖题线装(题签、书口、正文可竖排)；否则横题、左开
    public bool Upright;
    public BookGrain Grain;
    public BookBinding Binding;
    // 封皮、线与书名、题签纸、题签框
    public byte[] Base, Metal, Slip, SlipEdge;
    // 内页：纸、墨、点色、点色上的字、淡字、细线、题额纸、内封纸
    public string Paper = "#f5edd9", Ink = "#1d1a16", Accent = "#a5291f", OnAccent = "#fbf0dc", Muted = "#7a6a55", Rule = "#cbbb98", Card = "#f8f1de", TitlePaper = "#d9a441";
    // 舆图上本朝的地色与界线
    public byte[] Own = { 222, 150, 122 }, OwnEdge = { 150, 40, 30 };

    private static readonly byte[] Gold = { 191, 154, 85 };

    private static readonly Dictionary<string, BookStyle> Styles = new()
    {
        // 藏青布面线装，明黄题签
        ["huaxia"] = new BookStyle
        {
            Upright = true, Grain = BookGrain.Cloth, Binding = BookBinding.Stitched, Base = new byte[] { 27, 40, 68 }, Metal = new byte[] { 216, 203, 166 },
            Slip = new byte[] { 211, 169, 72 }, SlipEdge = new byte[] { 125, 31, 24 }
        },
        // 玄黑布面线装，素白题签
        ["japan"] = new BookStyle
        {
            Upright = true, Grain = BookGrain.Cloth, Binding = BookBinding.Stitched, Base = new byte[] { 33, 35, 40 }, Metal = Gold,
            Slip = new byte[] { 226, 215, 184 }, SlipEdge = new byte[] { 29, 26, 22 },
            Paper = "#f0e8d4", Accent = "#a83a28", Card = "#f7f1e2", TitlePaper = "#ece2ca"
        },
        // 暗红皮面，左侧书脊
        ["roma"] = new BookStyle
        {
            Grain = BookGrain.Leather, Binding = BookBinding.Spine, Base = new byte[] { 72, 19, 20 }, Metal = Gold,
            Paper = "#f3ead6", Accent = "#8c2620", Card = "#f8f2e3", TitlePaper = "#f3ead6"
        },
        // 墨绿皮面，国徽外一个八角星
        ["arabic"] = new BookStyle
        {
            Grain = BookGrain.Leather, Binding = BookBinding.Star, Base = new byte[] { 15, 52, 46 }, Metal = Gold,
            Paper = "#f4e9cf", Accent = "#1d5a4e", OnAccent = "#f7edd2", Card = "#f9f1dd", TitlePaper = "#f4e9cf", Own = new byte[] { 214, 178, 92 }, OwnEdge = new byte[] { 122, 86, 24 }
        },
        // 深褐粗皮，一条皮带加方扣
        ["youmu"] = new BookStyle
        {
            Grain = BookGrain.Hide, Binding = BookBinding.Strap, Base = new byte[] { 64, 42, 27 }, Metal = Gold,
            Paper = "#eadfc2", Accent = "#8a4524", Muted = "#75624a", Rule = "#c3ad82", Card = "#f2e9d0", TitlePaper = "#eadfc2", Own = new byte[] { 212, 148, 96 }, OwnEdge = new byte[] { 130, 62, 24 }
        },
        // 赭红木夹板，上下两道穿绳
        ["india"] = new BookStyle
        {
            Grain = BookGrain.Wood, Binding = BookBinding.Cords, Base = new byte[] { 86, 26, 18 }, Metal = Gold,
            Paper = "#efe1bb", Accent = "#8d2a1a", Rule = "#c9b27e", Card = "#f6ebcd", TitlePaper = "#efe1bb", Own = new byte[] { 218, 142, 92 }, OwnEdge = new byte[] { 140, 42, 22 }
        },
        // 青石色树皮纸，四角折阶的边线
        ["aztec"] = new BookStyle
        {
            Grain = BookGrain.Fibre, Binding = BookBinding.Stepped, Base = new byte[] { 24, 62, 72 }, Metal = Gold,
            Paper = "#efe3c6", Accent = "#1f5c66", OnAccent = "#f7edd2", Card = "#f6eed8", TitlePaper = "#efe3c6", Own = new byte[] { 214, 160, 104 }, OwnEdge = new byte[] { 128, 66, 26 }
        },
        // 桦皮面，两侧缝线；浅底深字
        ["ojibwe"] = new BookStyle
        {
            Grain = BookGrain.Birch, Binding = BookBinding.Sewn, Base = new byte[] { 188, 160, 118 }, Metal = new byte[] { 62, 38, 22 },
            Paper = "#f1e6cc", Accent = "#6a4322", Card = "#f8f0dc", TitlePaper = "#f1e6cc", Own = new byte[] { 206, 158, 108 }, OwnEdge = new byte[] { 110, 62, 26 }
        },
        // 近代布面精装：灰绿布，深色书脊，素白的字
        ["aosong"] = new BookStyle
        {
            Grain = BookGrain.Cloth, Binding = BookBinding.Modern, Base = new byte[] { 62, 68, 64 }, Metal = new byte[] { 226, 220, 204 },
            Paper = "#f5f1e6", Accent = "#8a2a24", Card = "#fbf8ef", TitlePaper = "#f5f1e6"
        }
    };

    public static IEnumerable<string> Sets => Styles.Keys;

    public static BookStyle Of(string set)
    {
        if (string.IsNullOrEmpty(set) || !Styles.TryGetValue(set, out BookStyle style)) (set, style) = ("huaxia", Styles["huaxia"]);
        style.Set = set;
        return style;
    }

    public static string Hex(byte[] color) => $"#{color[0]:x2}{color[1]:x2}{color[2]:x2}";
    public static byte[] Rgb(string hex) => new[] { global::System.Convert.ToByte(hex.Substring(1, 2), 16), global::System.Convert.ToByte(hex.Substring(3, 2), 16), global::System.Convert.ToByte(hex.Substring(5, 2), 16) };
}
