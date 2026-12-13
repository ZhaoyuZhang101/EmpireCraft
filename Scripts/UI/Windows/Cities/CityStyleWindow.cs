namespace EmpireCraft.Scripts.UI.Windows;

// 城貌(2026-12-13 起并进城市窗口的营建页)：神力点一座城、地图上点城区(没开纯净地图时)都从这里进去
public static class CityStyleWindow
{
    public static void Open(City city) => CityOverviewWindow.Open(city, CityOverviewWindow.Build, 1);
}
