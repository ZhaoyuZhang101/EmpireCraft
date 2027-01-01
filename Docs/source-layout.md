# 源码目录说明

新文件按功能放进对应子目录，不要再直接放在 `GeneralSystems`、`UI/Windows`、`UI/Components` 的根下。
分部文件(`X.cs`、`X.Y.cs`)放在一起。

命名空间没有跟着目录改：`GeneralSystems` 下新分的子目录里，文件仍是 `EmpireCraft.Scripts.GeneralSystems`，窗口、组件同理。
原先就有自己命名空间的照旧(`WorldMap`、`EmpireLaw`、`Decisions`、`Flags` 里原有的文件)。

## Scripts

| 目录 | 内容 |
|---|---|
| `GeneralSystems` | 玩法系统，见下表 |
| `GamePatches` | 挂在原版方法上的补丁 |
| `UI` | `Windows` 窗口、`Components` 组件、`Shell` 统一外壳(全屏界面用 `FullScreen`、`MapView`；手机竖屏的尺寸、国牌、神力面板在 `Shell/Tall`，外壳的竖屏骨架在 `RealmShell.Tall.cs`)；教程与首次指引在 `Guide`(章题、配图、去处写在根目录 `Guide.json`，文字在语言文件的 `guide_*`，窗口是 `Windows/System/GuideWindow`) |
| `Terminal` | 手机终端、服务器核心接手、局域网与中转 |
| `Layer` | 帝国、法理头衔等实体与各地图图层 |
| `AI` | 人物、城、国、帝国的行为与谋划 |
| `Regimes` | 政体、官职、派系与诉求；`Configs` 是政体配置 |
| `GameClassExtensions` | 给原版对象附加的数据 |
| `GameLibrary` | 向原版注册的内容 |
| `Data` | 存档数据结构与配置 |
| `GodPowers` | 神力按钮 |
| `HelperFunc` | 通用工具、每帧预算 |
| `Diagnostics` / `Compatibility` / `Enums` | 诊断、与别的模组兼容、枚举 |

## GeneralSystems

| 目录 | 内容 |
|---|---|
| `Core` | 调度、帧率、存档备份、声音、纯净地图开关 |
| `History` | 史书、编年、列传、国史条目；屏幕播报的档位与选国(`WorldFeed`，页面在 `UI/Shell/Pages/FeedPage`)；藏书归类与成书，AI 修史立传(规则在根目录 `Scribe.json`)；战史(纪事本末)的史料与成书在 `WarAnnals`，战役档案在 `Warfare/WarCampaigns`、`CampaignRules`(规则在根目录 `BattleRules.json` 的 campaign_*)，页面在 `UI/Shell/Pages/CampaignView`；史册导出 EPUB：`BookStyle` 各文化书籍样式、`BookTexture` 封皮质感、`BookPlates` 图页、`BookTrees` 世系图、`BookLetters` 把图上的字画成图 |
| `Naming` | 国号、王朝、地名的起名与修复，议国号的凭据与改奉主法理(`RealmNamingSystem.Council`)；谥号、庙号、谥议、追尊、改谥(规则在根目录 `PosthumousRules.json`)；前朝之君与宗室的下场(`FallenDynastySystem`，受禅/篡弑/征服分路，规则在根目录 `FallenDynastyRules.json`)；窗口里原地改名(人物 `PersonRename`、国与帝国 `RealmRename`、宗族 `ClanRename`、原版各类对象 `MetaRename`) |
| `People` | 人物表、身故、征召、寿数、名将名臣、人生事件(规则在根目录 `LifeEvents.json`) |
| `Clans` | 宗族、世家、族谱、姓氏 |
| `Rulers` | 君主、权威、玉玺、巡幸、内帑、积弊、罪己诏与策免(`PenanceSystem`)、兼领称号(规则在根目录 `CoTitleRules.json`)、AI 执政(规则在根目录 `AiRuler.json`；名册两边都编，发问与执行只编进游戏)、召见问对(`Audience*`，规则在根目录 `Audience.json`；规则与旧录两边都编，其余只编进游戏；页面在 `UI/Shell/Pages/Audience*`) |
| `Succession` | 继承、后宫、宗室、联姻、摄政空位；西方王国的王位之争(`ThroneWar*`，规则在根目录 `ThroneWarRules.json`，页面在 `UI/Shell/Pages/ThronePage`)；婚姻无效与私生子在 `WedlockSystem`(规则在根目录 `WedlockRules.json`)；西方幼主的摄政在 `RegencySystem`(规则在根目录 `RegencyRules.json`)；继位次序、个人继承权、王室婚事的只读推算在 `HeirLine`(页面在 `ThronePage.Order`、`ThronePage.Ties` 和人物窗口的 `SpecificClanWindow.Claims`) |
| `Court` | 朝堂、清议、朋党、官阶、科举、腐败；宦官掌禁军定策、先下手(`EunuchCoup`) |
| `EmpireLaw` | 律法、量刑、罪案 |
| `Factions` | 派系与诉求 |
| `Classes` | 阶级势力、时代潮、平日的闹法与联合、安抚(数在根目录 `ClassRules.json`) |
| `Decisions` | 决议与大政 |
| `Empires` | 立国称帝、天下、法理、统一、分治、南渡、多京、霸府时局(`HegemonCourt.*`，规则在根目录 `HegemonRules.json`)、王朝出身与义帝(`DynastyOrigin`、`RighteousEmperor`；异族王朝解体在 `Rebellion` 的 `ForeignCollapse`)、区域霸业(`UnificationSystem.Hegemony`，规则在根目录 `RegionHegemonyRules.json`)、统一战争的胜仗消积弊长正统与撑不住时强行开战(`UnifyMerit`、`UnificationSystem.Diversion`，规则在根目录 `UnifyMeritRules.json`)；末年诸事的共用部分(`LateDynasty*`，规则在根目录 `LateDynastyRules.json`；大疫、河工在 `Livelihood`，宗禄在 `Succession`，钱法、矿监税使、私盐在 `Finance`，戍卒哗变在 `Warfare`，谶语、遗民复国、海寇在 `Rebellion`，罪己诏在 `Rulers`，宦官定策在 `Court`；殉国与不仕新朝在本目录 `LoyalistSystem`) |
| `Vassals` | 附庸、分封、羁縻、朝贡，高寒高原之国的称臣受封(规则在根目录 `PlateauRules.json`) |
| `Administration` | 行政区划、控制力、飞地、异族之地；省与省之间孤悬的城怎么并、城易主后与本土隔断的城归谁(规则在根目录 `ProvinceRules.json`) |
| `Diplomacy` | 邦交、同盟、质子、世界格局；`Modern` 近代的邦交、条约、危机、公会表决、谍报 |
| `Dependencies` | 殖民地、傀儡国、流亡政府 |
| `WarGoals` | 开战理由、目标、战局、议和、战后、存亡关头的死战与请降(规则在根目录 `SurrenderRules.json`) |
| `Warfare` | 军团、战线、都督区与附编、边镇(规则在根目录 `BorderPostRules.json`)、胜算拆账(`BattleAccount`、`FrontSystem.Account`，只给界面看)、接战正面、兵种地形、追击、守援分开与城墙器械(`FrontSystem.Garrison`，规则在根目录 `BattleRules.json`、`SiegeRules.json`)、平叛分级调兵(`Suppression*`，规则在根目录 `SuppressionRules.json`)、就近出兵与远征会合(`Expedition*`，规则在根目录 `ExpeditionRules.json`)、掂量胜算、名将用计、名将调往要紧处(`FrontSystem.Prudence`、`FrontSystem.Stratagem`、`CorpsSystem.Deploy`、`RulerTemper`，连同 `People` 的 `TemperInheritance` 性格遗传，规则在根目录 `GeneralshipRules.json`)、兵种配伍、伤兵溃卒、兵将相习、战功履历、俘虏处置(`FrontSystem.Pairing`、`CorpsSystem.Wounded`、`.Bond`、`.Feats`、`.Prisoners`，规则在根目录 `TroopRules.json`)、邻国边境空虚时更敢开战(`WarOpening`，规则在根目录 `OpeningRules.json`)、军粮的征发与随军粮(`LogisticsSystem`，规则在根目录 `RationRules.json`)、大军主将与战后论功问责(`HostCommand`、`WarHonors*`，规则在根目录 `WarHonorsRules.json`)、后勤、海军、空袭、屠戮；地方募兵与督抚坐大(`ProvincialLevy`，八旗勇营也继承它)、官军扰民(`TroopConduct`)，规则在根目录 `LateDynastyRules.json` |
| `Rebellion` | 叛乱、自立、革命、复辟、军阀；流寇(`RovingBands`)与招抚复叛(`Pacification`)；海寇据点、海禁与招抚(`PirateSystem`) |
| `Polities` | 各文明特有体制：`Western`(贵族赎金与比武在 `ChivalrySystem`、圣物与朝圣在 `RelicSystem`、市镇行会在 `GuildSystem`(规则在根目录同名的 `ChivalryRules.json`、`RelicRules.json`、`GuildRules.json`)，王室司法与法典在 `JusticeSystem`、罗马的公民权与凯旋竞技在 `CivicSystem`、希腊城邦的盟会赛会内争殖民在 `PolisSystem`(规则在根目录 `JusticeRules.json`、`CivicRules.json`、`PolisRules.json`)，罗马的公地与奴隶起义在 `AgrarianSystem`、东罗马的军区与圣像之争在 `ThemeSystem`、私掠与争商路在 `PrivateerSystem`(规则在根目录 `AgrarianRules.json`、`ThemeRules.json`、`PrivateerRules.json`)，王权与议会的决战、共和与宫廷在 `EstatesSystem.Showdown`(规则并在 `EstatesRules.json`)，自家人起兵的底子 `InnerWar`，东西教会、罗马正统、向东拓殖在 `WesternSpheres`、`WesternSphereRules`(根目录 `WesternSphereRules.json`)，联姻得国与雄主的规则在根目录 `WesternRules.json`，六种文化的传位与称帝在 `WesternThrones`、`WesternThroneRules`(根目录 `WesternThroneRules.json`)，雄主征战见 `WesternRealm.Conqueror`，文艺复兴与赞助在 `RenaissanceSystem`、`RenaissanceRules`(根目录 `RenaissanceRules.json`；[市镇·名家页](renaissance-gallery.md)在 `UI/Shell/Pages/TownsPage.Art`，摆位 `GalleryLayout`，素材由 `Tools/IconForge/gallery_forge.py` 导出)) `Huaxia` `India`(种姓：整个文明一本种姓册，邦国王族、新种姓、城里的怨气，规则在根目录 `CasteRules.json`；东南亚在 `WorldMaps/cities.json` 标 `caste_outer`，不受分裂规则管；剧本里早已入主的外族王朝在诸国写 `caste`、`caste_since`) `Nomads` `Banners` `Japan` `Arab` `Aosong` `Tribal`；西方王国的等级会议与贵族联盟在 `Western`(`Estates*`，规则在根目录 `EstatesRules.json`，页面在 `UI/Shell/Pages/EstatesPage`)；市镇特许、商盟钱庄、佣兵团也在 `Western`(`Merchants` 总管，`TownCharterSystem` `TradeLeagueSystem` `MercenarySystem`，规则 `MerchantRules.json`，页面 `UI/Shell/Pages/TownsPage*`)；维京出海在 `VikingSystem`、`VikingRules`(根目录 `VikingRules.json`，图标见 `UI/Components/Map/LongshipMarkers`)；修道院与大学在 `AbbeySystem`、`AbbeyRules`(根目录 `AbbeyRules.json`，画法见 `GamePatches/PureMapPatch.Abbey`)；列强均势在 `PowerBalance`、`PowerBalanceRules`(根目录 `PowerBalanceRules.json`)；城堡在 `CastleSystem`、`CastleRules`(根目录 `CastleRules.json`)，画法见 `GamePatches/PureMapPatch.Castle`、`UI/Components/Map` 的 `CityMarkers` 与 `CastleStripes`，图标由 `Tools/IconForge/castle_marker_forge.py` 生成；游牧与中原的博弈、胡汉交融在 `Nomads` 的 `SteppeContest*`(规则在根目录 `SteppeContestRules.json`)；游牧转场与举国迁徙在 `Nomads` 的 `NomadCampSystem`(规则在根目录 `NomadCampRules.json`)，画法见 `UI/Components/Map` 的 `NomadCampMarkers`、`NomadPastures`；蛮族迁徙与同盟军在 `Western` 的 `WandererSystem`、`WandererRules`(根目录 `WandererRules.json`)，走路搬家与地图上的车队共用 `NomadCampSystem.Migration`、`NomadCampMarkers`，落脚后归化与维京共用 `SettledFolk`；农奴在 `SerfdomSystem`、`SerfdomRules`(根目录 `SerfdomRules.json`) |
| `Finance` | 国库、预算、税、国债、钱包；矿监税使(`MiningCommissioners`)、私盐与盐枭(`SaltSmuggling`) |
| `Trade` | 商品、市场、商路、船队、经济圈 |
| `Companies` | 公司与财团 |
| `Livelihood` | 农牧、粮仓、矿产、厂区、灾年 |
| `Population` | 人口、阶层、就业、移民；按产粮定人口上限(`LandGrainSystem`，规则在根目录 `LandGrainRules.json`) |
| `Cities` | 城市、村镇、城主、建筑台账、安定 |
| `Terrain` | 高原、荒地、无人区、通达、地形阻力 |
| `MapView` | 平滑国界、图层、配色、图层城墙；路网远近浓淡等显示数值(规则在根目录 `MapViewRules.json`)；地图风格(`MapStyle`、`MapTone`，规则在根目录 `MapStyleRules.json`)与底图、起伏的画法(`MapReliefBaker`) |
| `WorldMap` | 世界地图、剧本 |
| `Flags` | 国旗国徽 |
| `Culture` | 文化 |
| `Religion` | 宗教；`Papacy` 教廷；一国之内新旧两派的内战与宽容在 `ConfessionSystem`、`ConfessionRules`(根目录 `ConfessionRules.json`)；异端与宗教裁判在 `HeresySystem`、`HeresyRules`(根目录 `HeresyRules.json`) |
| `Ideology` | 理念、舆论、传播；理念四轴坐标(`IdeologyAxes*`、`IdeologyPoints.cs`，规则在根目录 `IdeologyRules.json`)；全国民心的统计与走势(`IdeologySurvey.cs` 纯数、`IdeologyClimate.cs` 取数)，页面在 `UI/Shell/Pages/IdeologyBoard*` |
| `Institutions` | 制度树；宋制七项的效果(`SongStatecraft`，规则在根目录 `SongStatecraftRules.json`) |
| `Technology` | 科技；推进节奏、时代停留与历史关口(`TechPaceRules`、`TechPaceSystem`，数在 `Technology/TechTree.json` 的 `pace`) |
| `Modern` | 宪政、共和、近代化、劳工、国策(数值在根目录 `ModernRules.json`)；近代三种帝国(公民投票、诸邦推举、王朝二元)在 `ModernEmpires`、`ModernEmpireRules`(根目录 `ModernEmpireRules.json`)；`Parties` 政党与议会 |

## GamePatches 不分目录

`ModClass.OnLoad` 按类型在程序集里的先后逐个安装补丁，而这个先后跟着源文件的编译顺序走。
分了子目录，同一个原版方法上几个补丁的先后就可能变，所以这里保持平铺。`AI`、`Regimes` 同样靠反射登记，也不要随手挪。

## UI

- `Windows`：`Empire` `Kingdom` `Factions` `People` `Cities` `Economy` `Culture` `War` `Scenario` `System`
- `Components`：`Kit` 通用控件 · `Panels` 功能卡 · `Graphs` 树与图表 · `People` 人物显示 · `Map` 地图叠层 · `MapLabels` 地图文字

## 不能随便挪的文件

- `Regimes/Configs/**`、`Data/PerformanceData.json`、`GeneralSystems/EmpireLaw/*.json`：游戏和编辑器按路径读取。
- `RegimeEditor` 会读一部分 `.cs` 里的枚举和默认值。路径变了也能按文件名在 `Scripts` 里找到，但改文件名会断。
- `.server/EmpireCraft.Server.csproj` 点名编入了几个界面文件。
- `Assets/Portraits/faces.png`、`faces.json`：游戏里真实人物头像的图集与配装表，`RealFaces` 按路径读。由 `Tools/PixelFolk/normal/game_pack.py` 从网页终端(`Terminal/index.html`)生成，网页立绘改了要重跑；网页的配装规则改了，`FaceComposer.cs` 要跟着改。
- `Assets/Shaders/empiremap.win64`：显卡上色的着色器包，`SmoothBorders.Gpu` 按路径读。源码和打包办法在 `Tools/MapShader`。
- `Locales/<语言>.json`：加载器按文件名认语言，`Locales` 下(含子目录)的每个 `.json` 都会被当成一种语言读进去，别的 json 不要放这里。机翻西语、韩语的同步记录因此放在 `Tools/LocaleSync`(名字词库两栏的译文记录是同目录的 `csv_es.json`、`csv_ko.json`)。
- `Scripts/HelperFunc/KoreanReading.Data.cs`：汉字→韩文读音表和按词读的词表，`Tools/LocaleSync/build_hangul_readings.py` 按路径生成，不要手改(改那边的 `FIXES`、`WORDS` 后跑 `--refresh`)；`csv_columns.py` 也按路径读它。

## 这次搬动的对照

旧路径到新路径见 `Tools/SourceLayout/moves.json`。别的分支合进来后如果又冒出旧路径，重跑：

```
python Tools/SourceLayout/reorganize.py
```
