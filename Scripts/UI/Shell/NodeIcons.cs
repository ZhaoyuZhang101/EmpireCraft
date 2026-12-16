using EmpireCraft.Scripts.Data;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 制度、科技节点的图标，名字见 NodeIconNames
public static class NodeIcons
{
    public static Sprite Institution(string id, string branch) => ShellArt.Icon(NodeIconNames.Institution(id, branch));

    public static Sprite Tech(string id, string branch) =>
        ShellArt.Icon(NodeIconNames.Tech(id, branch)) is Sprite sprite && sprite != null ? sprite : Branch(branch);

    public static Sprite Branch(string branch) => ShellArt.Icon(NodeIconNames.Branch(branch));
    public static Color32 BranchColor(string branch) => ShellColors.Hex(NodeIconNames.Color(branch));
}
