using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;

namespace EmpireCraft.Scripts.UI.Windows;

// 问对：召这个人上殿当面问话(见 AudienceTalk)
public partial class SpecificClanWindow
{
    private AudienceTalk _talk;

    private void DrawAudience(Pane page) => (_talk ??= new AudienceTalk(Refresh)).Draw(page, Audience.GuestOf(_identity));
}
