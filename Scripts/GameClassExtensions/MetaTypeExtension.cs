namespace EmpireCraft.Scripts.GameClassExtensions;

public static class MetaTypeExtension
{
    public const MetaType Empire = (MetaType)100;
    public const MetaType KingdomTitle = (MetaType)101;
    // 理念图层(独立于原版宗教)
    public const MetaType Ideology = (MetaType)102;
    // 民族情绪图层(见 Layer/NationMap.cs)
    public const MetaType Nation = (MetaType)103;
    // 矿产图层(见 Layer/MineralMap.cs)
    public const MetaType Mineral = (MetaType)104;
    // 财富图层(见 Layer/WealthMap.cs)
    public const MetaType Wealth = (MetaType)105;
    // 城市图层：只显示模拟的城市(见 Layer/CityViewMap.cs)
    public const MetaType CityView = (MetaType)106;
    // 教化图层、政令图层(见 Layer/RadianceMap.cs)
    public const MetaType Edification = (MetaType)107;
    public const MetaType Governance = (MetaType)108;
    // 天下图层(见 Layer/TianxiaMap.cs)
    public const MetaType Tianxia = (MetaType)109;
    // 商品市场图层(见 Layer/MarketMap.cs)
    public const MetaType Market = (MetaType)110;
    // 封地图层：西方伯爵领、周制采邑(见 Layer/FiefMap.cs)
    public const MetaType Fief = (MetaType)111;
    // 世家图层(见 Layer/GentryMap.cs)
    public const MetaType Gentry = (MetaType)112;
    // AI 势力图层(见 Layer/AiRealmMap.cs)
    public const MetaType AiRealm = (MetaType)113;
    // 阶级图层(见 Layer/ClassMap.cs)
    public const MetaType Class = (MetaType)114;
    
    public static string ToMetaString(this MetaType type)
    {
        switch (type)
        {
            case (MetaType)100:
                return "Empire";
            case (MetaType)101:
                return "KingdomTitle";
            case (MetaType)102:
                return "Ideology";
            case (MetaType)103:
                return "Nation";
            case (MetaType)104:
                return "Mineral";
            case (MetaType)105:
                return "Wealth";
            case (MetaType)106:
                return "CityView";
            case (MetaType)107:
                return "Edification";
            case (MetaType)108:
                return "Governance";
            case (MetaType)109:
                return "Tianxia";
            case (MetaType)110:
                return "Market";
            case (MetaType)111:
                return "Fief";
            case (MetaType)112:
                return "Gentry";
            case (MetaType)113:
                return "AiRealm";
            case (MetaType)114:
                return "Class";
            default:
                return type.ToString();
        }
    }
}