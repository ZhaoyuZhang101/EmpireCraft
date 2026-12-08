using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 侧边页签列装不下时自动折列(用户 2026-12-08"帝国的功能多了之后侧边的按钮会被挤到下面去""甚至到画面外"
// "国家的界面下也是""原版的"；问答选「自动折成两列」)：
// 原版的页签列是一个 23×225 的格子布局(每格 22×22、只有一列)，装得下十个；再多就一路往下排，
// 帝国窗口十七个、国家窗口原版七个加模组六个，都排出窗口底边甚至画面外。
//   · 先把这一列往下拉到窗口底边(宽窗口比原版窗口高)；
//   · 还装不下就折出第二列、第三列：贴着窗口的一列先排满，多出来的排到外侧一列，原有页签的位置不变；
//   · 页签少了(换了对象、页签被隐藏)自动收回一列。
// 凡是模组往里加页签的窗口都挂上(见 SimpleWindowTab.Setup)，只在页签个数或窗口高度变了的时候重排。
public sealed class TabColumns : MonoBehaviour
{
    // 列底离窗口底边留多少(同原版窄窗口)
    private const float BottomMargin = 7f;

    private RectTransform _rect;
    private GridLayoutGroup _grid;
    private Vector2 _position, _size;
    private GridLayoutGroup.Axis _axis;
    private GridLayoutGroup.Corner _corner;
    private GridLayoutGroup.Constraint _constraint;
    private int _constraintCount;
    private int _count = -1;
    private float _height = -1f;

    public static void Attach(Component tabs)
    {
        if (tabs != null && tabs.GetComponent<TabColumns>() == null) tabs.gameObject.AddComponent<TabColumns>();
    }

    private void Awake()
    {
        _rect = (RectTransform)transform;
        _grid = GetComponent<GridLayoutGroup>();
        _position = _rect.anchoredPosition;
        _size = _rect.sizeDelta;
        if (_grid == null) return;
        _axis = _grid.startAxis;
        _corner = _grid.startCorner;
        _constraint = _grid.constraint;
        _constraintCount = _grid.constraintCount;
    }

    private void LateUpdate()
    {
        if (_grid == null || _rect.parent is not RectTransform parent) return;
        int count = 0;
        for (int i = 0; i < _rect.childCount; i++)
            if (_rect.GetChild(i).gameObject.activeSelf) count++;
        float height = parent.rect.height;
        if (count == _count && Mathf.Approximately(height, _height)) return;
        _count = count;
        _height = height;
        Apply(count, height);
    }

    private void Apply(int count, float parentHeight)
    {
        // 只认原版那种摆法：挂在窗口上沿、左右某一边
        if (!Mathf.Approximately(_rect.anchorMin.y, 1f) || !Mathf.Approximately(_rect.anchorMax.y, 1f) ||
            !Mathf.Approximately(_rect.anchorMin.x, _rect.anchorMax.x)) return;
        Layout layout = Plan(count, parentHeight, _position, _size, _rect.pivot, _grid.cellSize, _grid.spacing,
            _rect.anchorMin.x > 0.5f);
        _rect.sizeDelta = layout.size;
        _rect.anchoredPosition = layout.position;
        if (layout.columns > 1)
        {
            // 竖着排、排满一列再排下一列；贴窗口的一列在先
            _grid.startAxis = GridLayoutGroup.Axis.Vertical;
            _grid.startCorner = layout.rightSide ? GridLayoutGroup.Corner.UpperLeft : GridLayoutGroup.Corner.UpperRight;
            _grid.constraint = GridLayoutGroup.Constraint.FixedRowCount;
            _grid.constraintCount = layout.rows;
        }
        else
        {
            _grid.startAxis = _axis;
            _grid.startCorner = _corner;
            _grid.constraint = _constraint;
            _grid.constraintCount = _constraintCount;
        }
        LayoutRebuilder.MarkLayoutForRebuild(_rect);
    }

    public struct Layout
    {
        public int rows, columns;
        public bool rightSide;
        public Vector2 size, position;
    }

    // 纯算：count 个页签、窗口高 parentHeight 时，这一列该多大、放哪、分几列。
    // position/size/pivot 是原版摆好的那一列(锚在窗口上沿)；rightSide = 这一列挂在窗口右边(外侧是右)
    public static Layout Plan(int count, float parentHeight, Vector2 position, Vector2 size, Vector2 pivot, Vector2 cell,
        Vector2 spacing, bool rightSide)
    {
        float stepY = Mathf.Max(1f, cell.y + spacing.y), stepX = Mathf.Max(1f, cell.x + spacing.x);
        // 列顶离窗口上沿多远(不动)
        float top = -(position.y + size.y * (1f - pivot.y));
        // 一列能用的高度：至少是原版那么高，窗口更高就用到窗口底边
        float room = Mathf.Max(size.y, parentHeight - top - BottomMargin);
        int rows = Mathf.Max(1, Mathf.FloorToInt((room + spacing.y + 0.01f) / stepY));
        int columns = Mathf.Max(1, Mathf.CeilToInt(count / (float)rows));
        float width = size.x + (columns - 1) * stepX;
        var result = new Layout { rows = rows, columns = columns, rightSide = rightSide, size = new Vector2(width, room) };
        // 贴着窗口的那条边不动，多出来的列往外侧长
        float x;
        if (rightSide)
        {
            float left = position.x - size.x * pivot.x;
            x = left + width * pivot.x;
        }
        else
        {
            float right = position.x + size.x * (1f - pivot.x);
            x = right - width * (1f - pivot.x);
        }
        result.position = new Vector2(x, -top - room * (1f - pivot.y));
        return result;
    }
}
