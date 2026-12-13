using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 换行的整段文字(说明、条目正文)：量高与直接摆；坐标同 Pane(参考稿像素)
public static class ShellText
{
    public static float HeightOf(string text, float width, float size = 15f) =>
        string.IsNullOrEmpty(text) ? 0f : Mathf.Ceil(PixelLabel.HeightOf(text, size * Pane.K, width * Pane.K) / Pane.K) + 2f;

    // 返回占的高
    public static float Paragraph(this Pane pane, float x, float y, float width, string text, Color32? color = null, float size = 15f)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float height = HeightOf(text, width, size);
        pane.Text(text, x, y, width, height, color, size, TextAnchor.UpperLeft, true);
        return height;
    }
}
