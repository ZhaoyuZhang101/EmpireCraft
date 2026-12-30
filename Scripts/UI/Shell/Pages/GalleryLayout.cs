using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 陈列厅里每件作品摆哪(市镇·名家页，底图 ui/shell/gallery，坐标是底图像素，界面上放大一倍)：
// 画挂窗子两边的墙，雕像立在地上，书摊在案上，建筑从三扇拱窗望出去。摆不下的不摆，右边那张卡里照样翻得到。只算数，不碰游戏对象
public static class GalleryLayout
{
    public const int Width = 330, Height = 217;

    // 给进来的次序就是先后(传世的在前)；index 是第几件
    public readonly struct Item
    {
        public readonly int Index, Kind, W, H;

        public Item(int index, int kind, int w, int h)
        {
            Index = index;
            Kind = kind;
            W = w;
            H = h;
        }
    }

    public readonly struct Spot
    {
        public readonly int Index, X, Y;

        public Spot(int index, int x, int y)
        {
            Index = index;
            X = x;
            Y = y;
        }
    }

    // 两面墙各一块(左、上、宽、高)；画与画之间的空
    private static readonly (int x, int y, int w, int h)[] Walls = { (6, 25, 94, 86), (232, 25, 94, 86) };
    private const int Hang = 4;
    // 雕像：居中 x、脚下 y、最宽多少。书：左边 x，案面在 DeskTop
    private static readonly (int x, int feet, int most)[] Stands = { (43, 202, 60), (297, 207, 60), (86, 186, 40) };
    private static readonly int[] Shelf = { 211, 237 };
    public const int DeskX = 199, DeskY = 152, DeskTop = 167;
    // 窗台；当中、左、右三扇窗(偏一点，好让人看见多半)
    private const int Sill = 111;
    private static readonly (int x, int lean)[] Windows = { (165, 0), (123, -10), (207, 10) };

    public static List<Spot> Buildings(IEnumerable<Item> items) => items.Where(item => item.Kind == 2).Take(Windows.Length)
        .Select((item, i) => new Spot(item.Index, Windows[i].x + Windows[i].lean - item.W / 2, Sill - item.H)).Reverse().ToList();

    public static List<Spot> Books(IEnumerable<Item> items) => items.Where(item => item.Kind >= 3).Take(Shelf.Length)
        .Select((item, i) => new Spot(item.Index, Shelf[i], DeskTop - item.H + 2)).ToList();

    // 宽的先占前面两处；靠里那处先画，免得压在前头的上面
    public static List<Spot> Statues(IEnumerable<Item> items)
    {
        var free = Stands.ToList();
        var made = new List<(Spot spot, int feet)>();
        foreach (Item item in items.Where(item => item.Kind == 1).Take(Stands.Length).OrderByDescending(item => item.W))
        {
            int at = free.FindIndex(stand => item.W <= stand.most);
            if (at < 0) continue;
            made.Add((new Spot(item.Index, free[at].x - item.W / 2, free[at].feet - item.H), free[at].feet));
            free.RemoveAt(at);
        }
        return made.OrderBy(entry => entry.feet).Select(entry => entry.spot).ToList();
    }

    // 画：一件件往两面墙上排，一行挂不下另起一行，两面墙都挂不下的不挂；每面墙整块居中
    public static List<Spot> Paintings(IEnumerable<Item> items)
    {
        var walls = Walls.Select(_ => new List<List<Item>>()).ToArray();
        foreach (Item item in items.Where(item => item.Kind == 0))
        {
            // 先挂到画少的那面
            foreach (int wall in Enumerable.Range(0, Walls.Length).OrderBy(i => walls[i].Sum(row => row.Count)))
                if (Fit(walls[wall], item, Walls[wall].w, Walls[wall].h)) break;
        }
        var made = new List<Spot>();
        for (int i = 0; i < walls.Length; i++)
        {
            int y = Walls[i].y + (Walls[i].h - Tall(walls[i])) / 2;
            foreach (List<Item> row in walls[i])
            {
                int high = row.Max(item => item.H), x = Walls[i].x + (Walls[i].w - Wide(row)) / 2;
                foreach (Item item in row)
                {
                    made.Add(new Spot(item.Index, x, y + (high - item.H) / 2));
                    x += item.W + Hang;
                }
                y += high + Hang;
            }
        }
        return made;
    }

    private static int Wide(List<Item> row) => row.Sum(item => item.W) + Hang * (row.Count - 1);
    private static int Tall(List<List<Item>> rows) => rows.Count == 0 ? 0 : rows.Sum(row => row.Max(item => item.H)) + Hang * (rows.Count - 1);

    private static bool Fit(List<List<Item>> rows, Item item, int w, int h)
    {
        foreach (List<Item> row in rows)
        {
            row.Add(item);
            if (Wide(row) <= w && Tall(rows) <= h) return true;
            row.RemoveAt(row.Count - 1);
        }
        rows.Add(new List<Item> { item });
        if (item.W <= w && Tall(rows) <= h) return true;
        rows.RemoveAt(rows.Count - 1);
        return false;
    }
}
