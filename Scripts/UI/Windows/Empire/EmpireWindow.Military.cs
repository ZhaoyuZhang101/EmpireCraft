using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 军事页(画在 Shell/Pages/MilitaryPage，同王国窗口共用)：这里只管从地图点兵牌、交战标记进来时的定位
    public partial class EmpireWindow
    {
        private const string Military = "empire_military";

        // 点地图兵牌/交战标记打开军事页时要突出的军与城；窗口关上时清掉
        private static HashSet<long> _militaryFocusCorps;
        private static long _militaryFocusCity = -1L;

        // 直接打开某帝国的军事页(地图兵牌、交战标记点击时用)
        public static void OpenMilitary(Empire empire, IEnumerable<long> focusCorps, long focusCity)
        {
            if (empire?.CoreKingdom == null || empire.isRekt()) return;
            _militaryFocusCorps = focusCorps == null ? null : new HashSet<long>(focusCorps);
            _militaryFocusCity = focusCity;
            Open(empire, Military);
        }

        private static void ClearMilitaryFocus()
        {
            _militaryFocusCorps = null;
            _militaryFocusCity = -1L;
        }
    }
}
