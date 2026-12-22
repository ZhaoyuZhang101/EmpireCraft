# 世界地图剧本编写指南(给人和 AI 写剧本用)

写于 2026-10-30(2026-11-10 补近代：政体、傀儡、流亡政府)，对应代码：`Scripts/GeneralSystems/WorldMap/WorldMapData.cs`(字段)、`WorldMapScenario.cs`(开局怎么摆)、
`ScenarioEventSystem.cs`(剧情事件)。字段名、取值以本文为准；本文没写的字段不要自己发明，游戏会忽略或读错。
写完先跑校验：`python -I -X utf8 Tools/WorldMap/check_scenario.py <模组目录> <剧本文件>`，没有"错"再进游戏。

## 一、放在哪、两种做法

1. **自定剧本(推荐，AI 写的放这里)**：NML 的 mods_config 目录下 `EmpireCraft/scenarios/<剧本名>/scenario.json`
   (确切位置以世界地图窗口「自定剧本」卡的"打开文件夹"为准)。
   世界地图窗口「自定剧本」卡里有"打开文件夹""刷新"；最省事的底稿是先在窗口里把相近的预设剧本"存为自定剧本"，再改这份文件。
   整个文件夹拷给别人就能用。剧本里的问题(都城、地区不在城表上，国家编号重复，关系里写了不存在的国家)在窗口里会列出来，开局时那几条跳过。
2. **内置时代**：`WorldMaps/eras/<id>.json`，由 `Tools/WorldMap/*_source.py` 生成或补写(名人 `famous_source.py`、后妃 `consorts_source.py`、
   事件 `events_source.py`、外交 `relations_source.py`……)，改完跑 `check_eras.py`。要动仓库，适合定稿后再并进来。

**JSON 必须严格合法**：不能有注释、不能有末尾多余的逗号、字符串用双引号。读不出来的剧本整个不显示(只在日志里记一行)。

## 二、文字的写法

- 国名、时代名分三个字段：`zh` 简体、`en` 英文、`tw` 繁体(`tw` 可省，省了繁体界面用简体)。
- 人名、年号、行政区名、事件文字、国号写成一个字符串 `"简体|英文|繁体"`，繁体可省：`"李|Li"`、`"自成|Zicheng"`。
  后面可再接西语、韩语 `"简体|英文|繁体|西语|韩语"`，不写的西语界面用英文、韩语界面用繁体(显示时转读音)。
- 有 `zh`/`en`/`tw` 三个字段的(城、地区、国家、帝国法理 `cores`、王国法理 `titles`、剧本本身)另可写 `es` 西语、`ko` 韩语，
  剧本说明另可写 `des`、`dko`，规矩同上。剧本编辑器放城时按文化起的名会自动写上，改名后这两项清掉。
- 内置剧本(`WorldMaps`)的西语、韩语由 `Tools/WorldMap/scenario_langs.py` 补：译文记在同目录的 `scenario_es.json`、`scenario_ko.json`，
  改了中文、英文或重跑生成脚本以后跑 `status` 看缺多少，缺的照文件开头的步骤补一轮，再 `apply`、`check`。
- 华夏、日本、朝鲜人物姓名分开写：`fam` 姓、`giv` 名。西方、西亚、天竺人物 `fam` 写空串 `""`，全名写在 `giv`：`"giv": "黎塞留|Cardinal Richelieu"`。
- 名不传的后妃写"氏"：`"fam": "周|Zhou", "giv": "氏|Shi"` 显示为"周氏"。
- `fam` 不写(没有这个键)= 按本国文化随机起姓；`fam` 写 `""` = 没有姓。两者不同。

## 三、引用规则(最容易出错的地方)

- **城**：只能用 `WorldMaps/cities.json` 里的城 `id`(自带城表的剧本用自己的 `cities`)。城有 `from`/`to` 年份，开局年不在范围里的城不存在。
  城在当年的名字按 `alt` 取(`"937|幽州|Youzhou|幽州"` 表示 937 年以前叫幽州)。**关隘(居庸关、雁门关……)不是城**，事件里不能当城用(山海关 1629 年起另有同名的城 `shanhaiguan`)。
  地图选最小一档时只放等级 `k` ≤ 2 的城；内置剧本通过 `ranks` 默认配置保留各行政区的治所。
  自定剧本若要保留小城，也应配置 `ranks`；首都尤其应保证等级 ≤ 2，否则最小地图可能换都或丢掉整个国家。
  内置剧本由 `administrative_defaults_source.py` 检查首都和行政治所；其他小城(k=3)可能不生成，事件条件别只靠它们。
- **地区(王国法理)**：`cities.json` 的 `regions[].id`(如 `guanzhong`、`hebei`、`youyan`、`liaodong`、`manchuria`、`monan`)。
- **国**：剧本自己起的 `polities[].id`，全剧本唯一，只用小写英文、数字、下划线。
- **文化键**：`Huaxia`(华夏)、`China`(现代中国，开局即现代政体)、`Youmu`(游牧)、`Japan`、`Roma`、`Frankish`、`Germanic`、`Viking`、`Slavonic`、`Arab`、`Persepolis`、`India`、`Egypt`、`Kosher`、`Manzhou`(女真)、`Xizang`(青藏)、`Swahili`(斯瓦希里)、`Bantu`(班图)、`Zulu`(祖鲁)、`Aztec`、`Ojibwe`。
- 查城：`python -X utf8 -c "import json;[print(c['id'],c['zh'],c['r'],c.get('k'),c.get('from'),c.get('to')) for c in json.load(open('WorldMaps/cities.json',encoding='utf-8'))['cities']]"`

## 四、文件顶层

| 键 | 含义 |
|---|---|
| `year` | 开局年，公元前写负数 |
| `focus` | `"east"` 或 `"west"`(窗口里排在东方还是西方) |
| `order` | 窗口里的排序 |
| `zh`/`en`/`tw`(`es`/`ko`)，`dzh`/`den`/`dtw`(`des`/`dko`) | 剧本名、剧本说明 |
| `author` | 作者(自定剧本) |
| `tech` | 文化 → 科技档(`Technology/TechTree.json` 的 tier)，`"*"` 为其余文化。明末华夏是 6。开局之后各文化按 `year` 往后的年代封顶研究(世界法则「科技依年代」，见 `TechTree.json` 的 `eras[].year`)，这里写得比年代高的以开局的档次为准 |
| `techExtra`/`techSkip` | 文化 → 额外点上/跳过的科技 id 列表 |
| `inst` | 文化 → 开局直接施行的制度节点 id 列表(连同前置)，抄相近时代的 |
| `culture` | 地区 id → 本时代文化(覆盖地区默认文化) |
| `ranks` | 城 id → 本时代的城市等级(0~3，0 最大) |
| `species` | 城 id → 原版物种(`human`、`orc`、`elf`、`dwarf` 或模组物种的编号)：这座城的头一批百姓与背景人口。不写的随所在国家的 `species`，国家也没写的照文化定。可不写 |
| `polities` | 国家列表，见第五节 |
| `relations` | 开局外交，见第七节 |
| `events` | 剧情事件，见第八节 |
| `blocs` | 近代：开局就有的阵营，`[{"members": [国 id…], "arms": 2}]`。成员按次序写，头一个在图上的当盟主；都要写 `emp` 与 `modern`；`arms` 军备 0~3。可不写 |
| `cold_war` | 近代：理念相左的两个阵营开局的紧张(0~95)，不写就没有开局的冷战 |
| `league` | 近代：万国公会的开局成员(国 id)，第一个是发起国，头五个占常任席(有否决权)。可不写 |
| `walls`/`passes` | 长城折线与关隘(抄 `walls_source.py` 的格式，不确定就整段从相近时代拷) |
| `wilderness` | 无人区地理单元 → 政权 id(可不写) |
| `wilderness_regions` | 地理单元 → 当地地区 id；须有对应的 `wilderness` 国家声明及同政权治所，可不写 |
| `cores` | 内置城表不用写(帝国法理在 `cities.json`)；自带城表的剧本才写。可写 `alt` 按剧本年份换名，写法同城的旧称(`"到某年为止\|简体\|英文"`)，如东北那块 `["1114\|遼\|Liao", "1634\|金\|Jin"]`，以后叫满洲。首府 `cap` 可以落在兼收的地区(`share`)里，几家共一座古都：那个地区写在 `share` 末尾，`r` 打头写起家的本地(国号看它的首府)。开局没有帝国占着时，谁凭这块法理称帝，据有首府后就迁过去 |
| `titles` | 剧本自带的王国法理，不照城表的地区分：每块写 `id`、`t`(法理名，如 陕)、`zh`/`en`/`tw`(省份名)、`cap`(首府)、`cities`(本属的城)、`share`(兼属的城)。写进去的城改归这一块，没写的补空城跟同一原地区里最近的那座；`id` 能当地区用(帝国法理的 `r`、事件的 `region`、无人区挂靠)。1937 剧本照玩家的帝盒法理地图写了一套省级法理。可不写 |
| `size` | 地图大小定死，`[东西区块, 南北区块]`(一区块 64 格)，如 `[32, 15]` 是 2048×960 格；写了开局不再选大中小。可不写 |
| `independent` | 点名独立的城 id 列表：所在地区被哪国认领也不归它。可不写 |
| `partition` | 全图分给剧本国(钢三式)：空地补出来的城不另成小国，一座一座并进认领那块地区的国(几国都认领取城最近的)，没人认领的归最近剧本城的主人。1800 年以后的剧本总是这样，更早的写 `true` 才这样。可不写 |
| `own_cities` | `true` 时 `cities` 可以是空列表，不回落到内置城表(空白剧本)。可不写 |

`wilderness_regions` 例如 `{"luliang":"hedong"}`：让吕梁山明确采用河东法理；小地图缺少对应治所时沿用原挂接。
不要把跨多个地区的秦岭、祁连山等整条指定给一个地区。编辑器的 `r:地区` 地块笔刷仍优先于这些默认指定；`n` 中立笔刷只作用于命中的无人区地块。
内置当地法理默认由 `Tools/WorldMap/wilderness_administration_source.py` 维护；机制与存档说明见 [无人区完善记录](wilderness-refinement-2026-11-02.md)。
地方设置用于开局；自动无人区在城市改隶、换法理后继续跟随原来源城市，手工笔刷保持固定。见 [无人区行政跟随](wilderness-administrative-following-2026-11-02.md)。
具体城市的开局辖地按可达陆路的地形距离分配；明确历史范围仍可保存跨障碍的行政归属，不等于强迫城市实体跨山、跨海领地。见 [城市顺地形扩张](city-terrain-expansion-2026-11-02.md)。

## 五、国家 `polities[]`

| 键 | 含义 |
|---|---|
| `id`、`zh`、`en`、`tw` | 编号与国名 |
| `c` | 文化键 |
| `species` | 原版物种(`human`、`orc`、`elf`、`dwarf` 或模组物种的编号)：君主、宗室、名人与本国没单设物种的城都用它。只管长相与原版天性，起名、政体、制度仍照 `c`，可以不配套(兽人配华夏)。不写照文化定；物种没装(模组卸了)也照文化定。可不写 |
| `cap` | 都城(城 id) |
| `r` | 认领的地区列表：这些地区里没被别国点名的城，归"认领了它、都城最近"的国 |
| `cities` | 点名要的城(优先于认领) |
| `of` | 宗主帝国的国 id：开局即为其成员。宗主是律令制(华夏)帝国、又没写 `king` 的，开局是世袭藩镇(唐末的魏博、成德、卢龙)：称「某某军」，不另立王国法理，所在地区法理照旧是一块 |
| `emp` | `true` 开局即称帝(本模组的帝国) |
| `grand` | `true` 国号前加"大"(明、元) |
| `core` | 帝国法理核心 id(`cities.json` 的 `cores`，如明是 `wu`) |
| `dynasty` | 前史里的朝代 id(`WorldMaps/history.json`，如 `ming`、`aisin_gioro`)，开局前的君主进史书；不知道就不写 |
| `knights` | `true` 骑士团国：国名就是团名，君主就是大团长，由团中推举、不传子孙；都城要奉天主教会。`orders` 写驻在本国、没有领地的骑士团，`["简\|英\|繁"…]` |
| `faith` | 都城所奉之教(`religions.json` 的宗教 id，如 `catholic`)，国教随都城；不写就照宗教表当年的地方信仰 |
| `era_name`、`era_year` | 年号 `"崇祯|Chongzhen"` 与开局是第几年 |
| `old_capital` | 旧都(作留都、陪京) |
| `divisions` | 行政区：`[{"name": "陕西|Shaanxi", "cities": ["xian", ...]}]`，核心直辖以外的各省(可省，省了按法理自动设)。名字末尾的"道""路""省"会去掉，类别照政体的政区后缀显示(道、军、都护府……) |
| `seats` | 都城直辖区或没有行政区国家的治所坐标 `[[经度, 纬度], ...]`；`divisions[]` 内也可写本行政区的 `seats` |
| `boundary` | 都城直辖区的 GeoJSON MultiPolygon 坐标数组；`divisions[]` 内可写本行政区的 `boundary`，外圈后的环表示孔洞 |
| `decline` | 开局国祚与王朝积弊、六弊(只对 `emp` 的国生效，见下节「国祚与积弊」)。可不写 |
| `conquest`、`conquest_city` | 入主华夏时的国号与"据有即算入关"的城：后金写 `"清|Qing"`、`"beijing"` |
| `hero` | `true` 开局的君主是雄主：不是本朝第一位也给开国雄主特质(战力 ×1.3、开国气象、境内十五年不起叛乱，见 RulerTraitSystem) |
| `banner` | `true` 立八旗多元制(要和 `emp` 一起写)：朝廷走多元帝国兼用路线，国号"朝"，军制八旗、绿营，有旗人阶级和满城 |
| `court` | 开局就用这个文化的朝廷(要和 `emp` 一起写)，游牧入主的王朝用：金写 `"Huaxia"`，国号大金朝，走多元帝国兼用路线，不分治、不北归 |
| `shogun` | 幕府将军家(江户德川)；`holy` 神圣罗马之名；`zhou`(`western` 西周、`spring` 春秋、`warring` 战国)只写在周室上；`king` 诸侯开局已称王，`hegemon` 春秋开局的霸主；`quality` 开局君主的资质(`wise`/`weak`/`fatuous`/`dissolute`/`tyrant`) |
| `modern` | 近代政治(见下节「近代政治」)：政体、执政理念、执政党、一党专政、别的政党 |
| `autonomy` | `true` 现代国家底下的地方实力派(民国的晋绥、桂系)：要和 `of` 一起写，宗主是现代政体；留兵、留财政、首领由军中最能者接替，国号照剧本，随中央出征，行政改划不拆它的地盘 |
| `exile` | 开局即流亡(大韩民国临时政府)：写东道国的国 id。不占城，`cap` 随便写一座城(不用)，`r` 写待收复的地区；人住在东道国都城外，盟国打回这些城就交还、政府还都(见第十节) |
| `colony_of` | 本身是殖民地、属地(英属印度、日属朝鲜)：写宗主国的国 id，进世界后设为它的属地；自有首府，只开东亚半幅、宗主国不在图上时照样自成一国(国号照 `zh`)。`company` 为 `true` 时是特许公司 |
| `dependency` | 属地类型(和 `colony_of` 一起写)：`governorate` 直辖殖民地(默认，派总督、改宗主文化) / `company` 特许公司 / `protectorate` 保护国(本地君主照旧，外交归宗主) / `dominion` 自治领(自治、不解送，满三十年和平独立) / `mandate` 委任统治地(托管，满二十五年期满独立) / `lease` 租借地(租期满交还出租国) |
| `place` | 属地的地名 `"简体\|英文\|繁体"`：国号"某属某地"的后半，某是宗主国国名的头一个字(英国→英属、荷兰→荷属)；自治领叫"某地自治领"。不写的从 `zh` 的"某属"后面取 |
| `lessor`、`lease_years` | 租借地的出租国(本剧本的国 id)与开局时租期还剩几年(不写 99)：日属关东州写 `"lessor": "roc", "lease_years": 60` |
| `title` | 元首的实际职位，写法同国号(要和 `emp` 一起写)：委员长、总书记、元首、国王、沙阿……不写时共和国按理念叫总统、主席，君主国叫皇帝。政体改了(共和改君主或反过来)就不再用。如蒋写 委员长、斯大林写 总书记、希特勒写 元首 |
| `ruler` | 君主(人物，见第六节)；不写随机起 |
| `kin` | 宗室与后妃列表 |
| `famous` | 名将名臣列表 |
| `colonies` | 殖民地 `[{"name": "...", "company": true, "cities": [...]}]` |

### 近代政治 `modern`

以前政体只能按文化整体定(同为法兰克文化的英国立宪、法国共和写不出来)，近代剧本按国家写：

```json
"modern": {"regime": "republic", "ideology": "Centrism", "party": "中国国民党|Kuomintang|中國國民黨", "one_party": true,
           "parties": [{"ideology": "SocialDemocracy", "name": "工党|Labour Party", "leader": "克莱门特·艾德礼"}]}
```

| 键 | 含义 |
|---|---|
| `regime` | `republic` 共和(现代政体；要和 `emp` 一起写才组建政府，开局即已制宪、不走三年过渡) / `constitutional` 君主立宪(要和 `emp` 一起写，设议会) / `monarchy` 君主国(本文化废了君也照旧是君主国) |
| `ideology` | 执政理念：`Anarchism` `SocialDemocracy` `Libertarianism` `SocialLiberalism` `Capitalism` `ConservativeLiberalism` `Centrism` `Socialism` `Communism` `ReligiousDemocracy` `Authoritarianism` `Conservatism` `Fascism` |
| `party` | 执政党名号 `"简体\|英文\|繁体"`；共和国的党魁是元首本人，立宪国的是首相 |
| `one_party` | `true` 一党专政(训政、联共、纳粹) |
| `sovereign` | `true` 主权国家：都城在别国的天下里也不算地方武装，不随那边"统一""易帜"并进去(1950 的朝鲜半岛两国、东欧诸国) |
| `parties` | 开局就有的别的政党：`ideology`、`name`，`leader` 写剧本人物的"简体姓+名"(可省) |

名将名臣 `post` 写 `pm` 的是首相、总理：开局第一届议会由他组阁。写了 `modern` 的国家国号照剧本锁定，不被军阀时期的"临时政府""某系军阀"、天下之名改掉。

### 国祚与积弊 `decline`

开局称帝(`emp`)的国家进世界后照它定王朝的老少与积弊，明末、东汉末这类开局用它把老王朝写成老王朝。不称帝的国家写了不生效。
剧本编辑器里选中国家后，国家卡下面的「国祚与积弊」卡就是这八项：框里写了的存进 `decline`，空着的显示灰字默认值，「清回默认」把整项删掉。

```json
"decline": {"age": 270, "strain": 65, "graft": 60, "annexation": 70, "bloat": 65, "military": 65, "factionalism": 70, "levies": 60}
```

| 键 | 取值 | 含义；不写时 |
|---|---|---|
| `age` | 0~1000 的整数(年) | 国祚：开局时本朝已立几年。不满 10 年算新开国，有开国气象(正统损失减半、攻城加快)；满 25 年后开国雄主那份气象也没有。不写：挂了 `dynasty` 的照前史里本朝第一位君主即位到开局年算，没挂的为 0(新开国)。前史里一个朝代跨了几个王室的(拜占庭、神圣罗马、东汉接西汉)写现王室立了几年 |
| `strain` | 0~100 | 王朝积弊：随国祚只增不减。60 起入危机(军饷克扣、不能和平改制)，满 100 年年民变。不写：照国祚给同岁数最少该有的(新开国为 0)。写了比同岁数底线还低的，开局照写的算，以后不往回补 |
| `graft` | 0~100 | 吏治败坏 |
| `annexation` | 0~100 | 土地兼并 |
| `bloat` | 0~100 | 冗官冗费 |
| `military` | 0~100 | 武备废弛(压兵源，开局兵力之前就定) |
| `factionalism` | 0~100 | 党争 |
| `levies` | 0~100 | 苛捐杂税 |

六弊(后六项)不写的补到王朝积弊的一半；写了低于积弊一半的，开局是写的数，第一年年底浮上来到一半。超出范围的开局夹到范围里。
校验脚本对不是数字的值报"错"(整个剧本读不进来)，对超范围、没有 `emp`、六弊低于积弊一半的报"注意"。

## 六、人物

**君主 `ruler`**：`{"fam": "朱|Zhu", "giv": "由检|Youjian", "age": 34}`；女主加 `"sex": "f"`；`"f"` 是前史族谱里父亲的编号(不知道不写)。

**宗室与后妃 `kin[]`**(按顺序编号，从 0 起；序号指的就是这个下标)：

| 键 | 含义 |
|---|---|
| `fam`、`giv`、`age`、`sex` | 宗室不写 `fam` 就随君主姓 |
| `rel` | `son` `daughter` `grandson` `granddaughter` `brother` `sister` `nephew` `cousin`(远支宗室，同族但不连父子)；后妃 `wife`(正妻：皇后、王后、福晋)、`consort`(妃嫔) |
| `of` | 子孙：父亲在 kin 里的序号；后妃：丈夫在 kin 里的序号。**不写(或 -1)= 君主** |
| `heir` | `true` 立为储君 |
| `mo` | 生母在 kin 里的序号(必须是 wife/consort) |
| `in` | 后妃：与 kin 里这一位同一娘家(布木布泰随哲哲) |
| `house` | 后妃：娘家是本剧本某国的君主家(国 id)，如德川和子 `"house": "tokugawa"` |

正妻开局就与丈夫成婚(君主的正妻就是皇后，外戚按她的娘家算)；妃嫔记为妾室、坐进后宫妃位(35 岁以上不坐)。
一个人只能有一位正妻；没有在世皇后的君主，可以把宠妃写成 `wife`(玄宗与杨贵妃)。

**名将名臣 `famous[]`**：

| 键 | 含义 |
|---|---|
| `fam`、`giv`、`age`、`sex` | 同上 |
| `kind` | `general` 名将 / `minister` 名臣 |
| `rank` | 0 良才、1 名、2 国柱 |
| `post` | `chief` 首席朝官、`core` 中枢要职、`div` 部寺、`general` 统一支军、`pm` 首相(有议会的立宪国、共和国)、`none` 不任官(日后才起事、投敌的人)，或**城 id**(坐镇该城，当城主) |
| `in` | 与本国 kin 里这一位后妃同一家(杨国忠 `"in"` 指杨贵妃)，外戚就连得上 |

**剧本人物的保护**：写进 `ruler`、`kin`、`famous` 的人一直留在地图上，不并入背景人口；还没发生的事件里点了名的人(`person`)刀兵老病都不死，直到那件事发生，或过了它的 `after` 八年还没发生。`post` 写 `none` 又等着 `rebel`、`cede` 的人，起事前朝廷不派官、不让统兵。想让人物按史实身故，写一条 `dies`。

起兵割据要找的人(李自成、吴三桂)必须写进 `famous`(或 `ruler`、`kin`)，事件按姓名找人；`kin` 里要被事件点名的写明 `fam`，不写 `fam` 时名字键只有名。

## 七、开局外交 `relations[]`

`{"a": "later_jin", "b": "ming", "kind": "war", "goal": "夺城"}`。`kind`：

- `war` a 向 b 宣战，`goal`：`夺城` `收复` `争法理` `劫掠` `侵略` `争夺资源` `吞并` `迫使附庸` `保护国`(打下都城即立为保护国) `租借`(打下对方一座港口城即租借九十九年)
- `truce` 停战、`alliance` 结盟、`marriage` 和亲、`pact` 通好(两边都是帝国)
- `protect` a 保护 b、`tribute` a 向帝国 b 称臣纳贡、`vassal` **a 立 b 为附庸**、`union` b 并入 a 的市场
- `puppet` **a 立 b 为傀儡**(伪满、蒙疆)：b 不自行宣战，随 a 参战；a 亡了 b 就自立
- `friend` 旧谊 / `feud` 宿怨，`value` 分量(默认 30)

## 八、剧情事件 `events[]`

```json
{"name": "日志里用的名字", "text": "史书和屏幕上的一句|English", "after": 15, "repeat": false,
 "when": [ ...条件，全部满足... ], "then": [ ...结果，按顺序做... ]}
```

- 开局后每年查一次；开局满 `after` 年、条件全部满足就触发；`repeat` 不写或 `false` 只触发一次。
- 条件里的国已亡、城已没，算不满足；结果做不了的跳过(日志 `[剧情事件] …没做成(原因)`)，其余照做。
- `text` 只写游戏里对得上的城名、国名(城名按当年的叫法)；人名可能对不上(那人先死了)，尽量不写进 `text`，起兵的人名游戏会自己写进史书。

**条件 `when`**：

| kind | 需要的键 | 含义 |
|---|---|---|
| `holds_city` | `a`、`city` | a 据有此城(a 是帝国时，成员国的也算) |
| `holds_region` | `a`、`region` | a 据有该地区法理过半的城 |
| `gone` | `a` | a 已亡 |
| `alive` | `a` | a 尚在 |
| `empire` | `a` | a 已称帝 |
| `at_war` | `a`、`b` | 两国交战中 |
| `strain_above` | `a`、`value` | a 的王朝积弊高于 value(0~100) |
| `before` | `value` | 开局未满 value 年。只写文字、没有结果的史事用它卡住年份，免得条件晚了十几年才凑齐 |
| `dead` | `person` | 点名的人都已不在世(可写几个，用顿号隔开)。起兵的领头人死后余部才归附，就写它 |

**结果 `then`**：

| kind | 需要的键 | 含义 |
|---|---|---|
| `relation` | `a`、`b`、`relation`、`goal`(仅 war)、`value`(仅 friend/feud) | 两国关系，种类同第七节 |
| `proclaim` | `a`、`name`(可省) | a 称帝；`name` 写了就改用这个国号(照写，不自动加"大") |
| `rename` | `a`、`name` | 改国号 |
| `move_capital` | `a`、`city` | 迁都(城得在 a 手里)。整件事做完时原来的京师还在本帝国手里算**定都**(清迁都北京、元都大都)，京师改记新都；京师已经丢了算**行在**(甲申先迁南京再献北京)，京师照旧，收复了会还于旧都 |
| `culture` | `a`、`culture` | 改文化(帝国连同成员) |
| `adopt_huaxia` | `a`、`name` | 入主中原、采纳华夏制度，国号照 `name` 定(写"清"成"大清") |
| `rebel` | `a`、`city`、`cities`、`name`、`person`、`b`、`roving`、`hero` | **起兵割据**，见下 |
| `cede` | `a`、`b`、`city`、`cities`、`region`、`all`、`person` | **献城改投**：这些城归 b，`person` 里的人连同所统之军投奔 b；城、人可只写一样。`region` 是那片地区里 a 手里的城，`all: true` 是 a 手里的全部城；a 连同它的帝国成员、殖民地、傀儡(1945 日本连同朝鲜总督府、满洲国交还) |
| `dies` | `a`、`person`、`name`(死因，可省) | **人物身故**：按写的顺序走，君主身故走正常继位 |
| `heir` | `a`、`person`、`city`(可省) | **立储**：立为储君并接到都城，优先于继承法。写了 `city` 的是候补：人到那座城候着，排在继承名单最后，前面的人死了、被俘就轮到他。写在君主的 `dies` 之前就是立某人为君 |
| `grant_title` | `a`、`person`、`name` | **封官授爵**：a 封这个人，`name` 写爵位全称(如"平西王")。不占法理，人留在原任 |
| `submit` | `a`、`b`(`c` 可选) | **奉表归附**：a 连同手下的成员一起归附 b 的帝国(b 要是帝国核心)，和 b 打着的仗先罢；称了帝的去帝号。c 写入侵者，史书记“迫于 c 兵势”。用于起义军归附朝廷共抗外敌(大顺余部、大西军归明抗清)；领头人还在世就不像话，条件里加 `dead`。写了 c 的要 a **走投无路**才成：正和 c 交战、c 兵力两倍以上，且 c 已占同族之城一半或 a 丢了一半的城，没到这步每年再试 |
| `rally` | `a`、`b` | **号召归附**：a 是入侵者，b 是受投奔的朝廷(要是帝国)。此后每年，a 占的同族之城越多，同族的独立势力越容易归附 b；挨着 a、正和 a 打仗的更容易，称了帝的去帝号来投；只收反过 b、从 b 分出去的，起兵的领头人还在世的不来，也要走投无路(同 `submit`) |
| `banner_city` | `a`、`city`、`cities` | 八旗多元制：在这些城建满城 |
| `banner_enclosure` | `a`、`city`、`cities` | 八旗多元制：跑马圈地，一次圈三成，至多圈到六成 |
| `banner_law` | `a` | 八旗多元制：颁行逃人法 |
| `puppet` | `a`、`b`、`city`、`name`(`cities`、`region`、`person`、`culture` 可选) | **扶植傀儡政权**：a(占领者一方，连同它的傀儡、殖民地)手里的这些城交给新立的 b，立为 a 的傀儡；`person` 头一位还活着的成年人领头(可以是别国的人，投敌的汪精卫，部将一同改投)，找不到由治所城主领头；a 的京城不给；别的傀儡手里的城也能拿来(汪伪接收维新政府的南京) |
| `ideology` | `a`、`name`(`party`、`one_party` 可选) | **改执政理念**：`name` 写理念名(同 `modern.ideology`)，`party` 新执政党名号；`one_party` 一党专政，不写而原来是一党的重开党禁(战后日本) |
| `exile` | `a`、`b`(`c`、`region` 可选) | **政府流亡**：a 的政府流亡到 b，c 是占领者；a 眼下的城连同 `region` 的城记作待收复。写在献城(`cede`)之前，随员先出城(捷克流亡伦敦) |

**起兵割据 `rebel`**：

- `person`：领头的人与部将，顿号隔开：`"李自成、刘宗敏"`。第一位还活着、还在 a 国的人领头，其余为部将；名字是剧本里 `famous`/`kin`/`ruler` 的"简体姓+名"。
  都找不到时由治所(`city`)的城主领头。
- `city`：治所(新国都城)；`cities`：另带的城。只带走还在 a(或 a 所在帝国)手里的城，帝国京城不带。
- `name`：国号 `"顺|Shun"`；`b`：新国的编号(自己起，如 `"shun"`)，**后面的事件用这个编号**(称帝、迁都、外交)。
- 结果：新国与 a 所在的帝国开战；驻在这些城的军和领头、部将统的军改投新国，再按军制编满；战争名取领头与第一位部将的姓(安史之乱)。
- `roving`：`true` 是流寇(闯军、西军)：打仗时以战养战，照起义军养兵——不看国库、欠饷不溃散，战力打七折；归附朝廷(`submit`)以后不算。
  不写的照常靠赋税养兵(安禄山的范阳兵、葡萄牙复国这类有地盘的割据)。新立的国头几年收不上什么税，流寇不写这一项，起兵几个月就养不起兵。
- `hero`：`true` 领头的人起兵就带开国雄主特质，称帝以后生效(战力 ×1.3、开国气象，见 RulerTraitSystem)。

**同一件事的结果按写的顺序做，城一易手城里的人全归新国**：要南京另立，先 `move_capital` 迁都、`heir` 立储、`dies` 皇帝，最后才 `cede` 京城(见 `Tools/WorldMap/ming_qing_source.py` 的甲申之变)。
一件事的结果一条都没做成时(点名的人早死了、城早丢了)，文字不上屏幕。

**现在做不到的**(别写，写了会被跳过)："某人在世""某国还没称帝"这类否定条件、按月触发、改宗教。

## 九、例：明末(李自成、吴三桂、大清)

以 1628 年(临高同期)或自己写的 1640 年代开局为例。先在 `famous` 里放人：

```json
"famous": [
  {"fam": "李|Li", "giv": "自成|Zicheng", "age": 22, "kind": "general", "rank": 1, "post": "xian"},
  {"fam": "刘|Liu", "giv": "宗敏|Zongmin", "age": 20, "kind": "general", "rank": 0, "post": "xian"},
  {"fam": "吴|Wu", "giv": "三桂|Sangui", "age": 16, "kind": "general", "rank": 1, "post": "general"}
]
```

(李自成、刘宗敏都是明朝人，写进 `ming` 的 `famous`；1628 年李自成还只是驿卒，`rank` 给 0~1 即可。)

事件(1628 开局：`after` 8 = 1636，15 = 1643，16 = 1644)：

```json
"events": [
  {"name": "后金改国号大清", "text": "后金改国号|Later Jin takes a new dynastic name", "after": 8,
   "when": [{"kind": "holds_city", "a": "later_jin", "city": "shenyang"}],
   "then": [{"kind": "proclaim", "a": "later_jin", "name": "清|Qing"}]},
  {"name": "李自成据西安", "text": "关中兵起|Revolt breaks out in Guanzhong", "after": 15,
   "when": [{"kind": "holds_city", "a": "ming", "city": "xian"}, {"kind": "strain_above", "a": "ming", "value": 60}],
   "then": [{"kind": "rebel", "a": "ming", "b": "shun", "city": "xian", "cities": ["hanzhong", "taiyuan"],
             "name": "顺|Shun", "person": "李自成、刘宗敏"}]},
  {"name": "李自成称帝", "text": "顺主于西安称帝|The lord of Shun proclaims himself emperor at Xi'an", "after": 16,
   "when": [{"kind": "holds_city", "a": "shun", "city": "xian"}],
   "then": [{"kind": "proclaim", "a": "shun", "name": "大顺|Great Shun"}]},
  {"name": "顺军入北京", "text": "北京易手|Beijing changes hands", "after": 16,
   "when": [{"kind": "holds_city", "a": "shun", "city": "beijing"}],
   "then": [{"kind": "move_capital", "a": "shun", "city": "beijing"},
            {"kind": "relation", "a": "later_jin", "b": "shun", "relation": "war", "goal": "夺城"}]}
]
```

- "后金改国号"用 `proclaim`(皇太极 1636 年称帝改国号)；入关后叫"大清"、采纳华夏制度，靠国家上已有的 `"conquest": "清|Qing", "conquest_city": "beijing"`
  (后金一旦据有北京就自动入主)，或另写一条 `{"kind": "adopt_huaxia", "a": "later_jin", "name": "清|Qing"}`。
- 吴三桂"引清兵入关"：用"起兵 + 称臣"：北京丢了之后吴三桂据山海关(`shanhaiguan`，1629 年起在城表上)起兵，
  再写 `{"kind": "relation", "a": "qing", "b": "guanning", "relation": "vassal"}`(清立关宁为附庸)与对顺宣战。
  内置预设「明清鼎革」(`WorldMaps/eras/ming_qing.json`)就是这样写的，可以直接"存为自定剧本"再改。
- 国号 `"大顺"` 照写就显示"大顺"；内置国家要"大"字前缀用 `"grand": true`，事件称帝没有这个开关。

## 十、近代(1937 日军侵华)

内置预设「冷战」(`WorldMaps/eras/cold_war.json`，1950 年，由 `Tools/WorldMap/cold_war_source.py` 生成)是阵营、冷战、公会、分治国家的写法样板。
内置预设「日军侵华」(`WorldMaps/eras/sino_japanese.json`，由 `Tools/WorldMap/sino_japanese_source.py` 生成)是近代写法的样板，可以"存为自定剧本"再改。几条机制写剧本时要心里有数：

- **近代化按国家各自走**：文化里的制度只代表思潮传到了。新立的国家照出身定政体(从共和国分出来、共和派起事所立的是现代政体，从君主国割据的照旧君主)；独立君主国按本国条件掷共和革命(共和派人口、民心离散、邻国共和)；同文化先立宪的只是示范，不再带着别国立宪。所以近代剧本里的共和国、立宪国都要写 `modern`。
- **流亡政府**：近代国家(现代政体、立宪，或科技进了电气时代)打仗丢了最后一座城，有与占领者交战的国家、盟国或交情很好的国家可投，元首就带着政府流亡过去；盟国从占领者手里打回它的旧城就交还，政府还都；流亡满三十年无望复国、或无处可投就解散。开局流亡写 `exile`，事件里写 `exile`。
- **属地**：殖民地的延伸，见第五节 `dependency`。国号一律"某属某地"(某取宗主国国名头一个字)，宗主改了国号随之改。直辖殖民地以本族移民为主、成了规模的，近代以后离心满了和平改为自治领；保护国、托管地、租借地不自行宣战。战争目标与议和台另有"保护国""租借"、"立为保护国""租借某城""移交殖民地(委任统治)"，近代殖民列强对异族之国求臣服时改求保护国，隔海打不下的大国改租借港口。
- **傀儡跟主国理念**：傀儡政权的元首与要员奉行主国执政党的理念，主国执政理念变了傀儡跟着变。
- **近代占领**：近代国家打下他国本土(城里有民族意识、与占领者不同族)先军管，打仗时按城价 × 民族情绪 × 两国大小之比记进占领方的疲敝；军管满一年，按帝国法理分片交给这一片的傀儡政府(没有就从当地人里扶一个，"某某自治政府")。议和台割他国本土另有"割地立傀儡"，失地一方另记"民族意识"：吞并按全数，立傀儡少六成。

## 十一、自查清单(给 AI 的硬规则)

1. 只用本文列出的键；`kind`、`rel`、`relation`、`goal`、文化键只取本文列出的值。
2. 城 id 都在城表里、开局年在城的 `from`~`to` 里；地区 id 都在 `regions` 里；国 id 唯一。
3. kin 的 `of`/`mo`/`in` 是 kin 列表的下标(从 0 起)，指向的人必须存在；`mo`、`in` 指向的必须是 wife/consort；`house` 是本剧本有 `ruler` 的国。
4. 事件里用到的国：剧本国 id，或前面某条 `rebel` 的 `b`。
5. `person` 里的名字在剧本人物里找得到(简体姓+名连写，西方人写全名)。
6. `decline` 只写在 `emp` 的国上，八项都是数字：`age` 为整数年，其余 0~100；不确定就不写，开局照国祚给默认。
7. 跑 `check_scenario.py` 没有"错"。
