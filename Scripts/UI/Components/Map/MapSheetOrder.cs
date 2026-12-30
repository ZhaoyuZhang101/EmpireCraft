using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 同一排序号的贴图，游戏按各自位置的高低排前后(工程设置里的排序轴是 y：越靠上越先画、越在底下)。
// 切成一块块的整张图层要是照各块自己的位置排，上半张的块就垫到同序号的整张图底下去了：
// 各块共用一个锚点(写成贴图的轴心，可以落在贴图外面)，整张图层排在同一处
public static class MapSheetOrder
{
    // 从地图正中往下挪几格：同序号的整张图都在正中，挪得多的盖在上面
    public const float Sheet = 1f, Wild = 2f;

    // 锚点，单位是格
    public static Vector2 Anchor(int width, int height, float front) => new(width * 0.5f, height * 0.5f - front);

    // 左下角在 (x0, y0)、大小 w×h 的一块，轴心写成多少才落在锚点上
    public static Vector2 Pivot(Vector2 anchor, int x0, int y0, int w, int h) => new((anchor.x - x0) / w, (anchor.y - y0) / h);
}
