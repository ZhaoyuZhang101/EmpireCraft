# 制度科技树配置说明

## 目录结构

| 路径 | 作用 |
|---|---|
| `Settings.json` | 全局设置：文明等级、吸收规则、社会动荡、改革竞争、君主立宪 (`constitution`) |
| `<线 id>.json` | 一条科技线，文件名即线 id。文化在 `Locales/Cultures/Culture_<文化>/CultureRule.jsonc` 的 `setting.institution_line` 中认领 |
| `Common/*.json` | 公共制度模板，可被任意线复用 |

## 公共模板（一个政策给多个文明用）

在 `Common/*.json` 中定义模板：

```json
{ "templates": [ { "id": "land_sale_decree", "name_key": "...", "politics": {...}, "effects_on_complete": [...] } ] }
```

在任意线的 `nodes` 里实例化，只写本线特有的位置信息，其余字段继承模板（对象逐字段合并、数组整体替换）：

```json
{ "template": "land_sale_decree", "id": "roma_land_sale_decree", "branch": "finance", "advancement": 5, "requires": ["western_burgher_charters"] }
```

- 不写 `id` 时实例 id 为 `模板id@线id`。
- 同一模板的各个实例视为同一项制度：已掌握其中之一的文化不会再从别的线吸收另一个；
  本线树上已有同源实例时，也不会吸收外线实例（应按本线前置自行研究）。

## 同一条线里按文化区分

一条线由好几个文化共用（游牧线有草原、阿兹特克、林地部族，阿拉伯线有阿拉伯、埃及、波斯、印度），节点可以只给其中一部分：

```json
{ "id": "...", "cultures": ["Youmu"], "exclude_cultures": ["India"], "requires_traits": ["nomad"] }
```

- `cultures`：只有这些文化能推行、吸收；`exclude_cultures`：这些文化不能；`requires_traits`：文化要有其中一个政治特性（见 `Locales/Cultures/README.md` 的 `political_traits`）；`exclude_traits`：有其中任一政治特性的文化不能。
- 不合本文化的节点在树上显示为锁定，原因"本文化没有这一传统"。
- 只想换叫法不必过滤：节点名、说明的文本键加 `_<文化小写>` 后缀（如 `institution_arabic_tribal_shura_india`），这个文化看到的就是另一套名字；政体的国家类别、官名同理（各政体 `OfficialType.csv` 里的 `Arabic_caliphate_india`）。与线同名的文化（华夏、罗马、游牧、日本）用线本身的叫法。

## 制度特性 `features`（代码只认特性，不认节点 id）

节点通过 `features` 声明它提供的系统级效果，多个节点声明同一特性时取最大值：

```json
"features": { "vassal_authority": 100, "constitution_basis_fiscal": 1 }
```

| 特性 | 含义 |
|---|---|
| `constitution_basis_administration` / `_fiscal` / `_law` / `_commerce` | 立宪所需的制度基础 |
| `vassal_authority` | 宗主集权权威 (0~100) |
| `vassal_self_succession` | 附庸自行继承（请封/自立） |
| `grace_edict` | 推恩令 |
| `commandery_kingdom` | 郡国并行 |
| `sibling_enfeoffment` / `sibling_enfeoffment_abolished` | 新君兄弟裂土受封 / 取消 |
| `senate_election` | 元老院推举首领 |
| `direct_administration` | 封建制下设辖区/教区 |
| `provincial_administration` | 游牧政体打下的法理设行省(行省制度) |
| `sultanate` | 苏丹架空哈里发(阿拉伯政体) |
| `principate` | 元首制：古典共和的首领在家族里相传，核心打下的城设行省 |
| `caravan_trade` | 陆路商路：与异族邻国相安时每年得市易之利(多两成半，见 FrontierRelations；用户 2026-10-21 选"阿拉伯财政降一档"，以前五成) |
| `religious_tolerance` / `poll_tax` | 宗教政策：宽容(异教之城稳定少 3)、收人头税(稳定少 6，异教之城按国家税率纳人头税、走常规赋税，宗教叛乱机会减半)；都没有为不宽容(稳定少 10、会有宗教叛乱，见 ReligiousTension) |
| `theocratic_state` | 神权国家 |
| `caste_order` / `caste_abolished` | 种姓制度：带 `caste` 特性的文明规矩从严 / 立法废除，几十年淡尽(见 CasteSystem；数在根目录 `CasteRules.json`) |
| `local_reinforcement` / `field_army` | 平叛：别的成员国驻军也来增援 / 中央军集结成一股再出征(见 SuppressionSystem) |
| `border_posts` / `border_relief` | 立边镇、边军常驻屯田 / 叛乱坐大时边镇分兵入援(见 BorderPostSystem、SuppressionSystem) |
| `two_bureaus` / `censorate_remonstrance` / `circuit_intendants` / `garrison_rotation` / `sealed_examination` / `paper_money` / `maritime_trade_office` | 宋制七项：二府三司(权臣坐大慢)、台谏合一(吏治少长、党争多长、清议中线抬高)、分路监司(行政区称路、腐败每年降)、禁厢更戍(禁军忠诚、不算私兵化)、殿试糊名(世家恩荫打折、舞弊少)、交子会子(钞引之利、滥发更甚)、市舶司(港口关税加重)；数在根目录 `SongStatecraftRules.json`，见 SongStatecraft |
| `claim_reform:<诉求名>` | 派系诉求（如 `开科取士`、`转天朝制度`）推动的改革目标 |

政体配置的官职条件也可以用 `empire_feature:<特性>[|最低值]`。

## 君主立宪

- 全局规则见 `Settings.json` 的 `constitution`（门槛、派系态度 `faction_stances` 等）。
- 每条线可在自己的 json 中覆盖：

```json
"constitution": { "required_features": ["constitution_basis_administration", "constitution_basis_law"], "requires_composite_empire": true }
```

- 是否君主制由政体 `SystemConfig.json` 的 `is_monarchy` 决定；是否允许地主阶层由 `allows_landlord_class` 决定。

## 议会与总理大臣

制宪改革进入 `constitution.parliament_stage`（默认第 2 阶段）后召开议会，一直存续到君主立宪结束：

- **原内阁撤销**。只有政体 `SystemConfig.json` 中 `cabinet_is_electoral_college: true` 的内阁（如西方封建的选帝侯团）保留，继续负责选举皇帝。
- **议席**：共 `parliament_seats` 席，按各派系的中央占比用最大余额法分配。
- **议员**：各派系按"有官职者优先 → 政绩 → 声望"推举本派成年成员出任，皇帝本人不能当议员。每 `parliament_term_years` 年全面改选，期间出缺由原派系补选。
- **总理大臣**：单一派系过半时由该派领袖出任（多数政府）；否则拥宪派系合计过半，由其中议席最多的派系领袖出任（联合政府）；再否则由第一大派组建少数派政府。总理显示在原"权臣"的位置，议会存续期间不再产生权臣。
- **议会权力**：拥宪议席不过半时，税制不能变更。
- **责任政府**：到达 `responsible_government_stage`（默认第 3 阶段）后，只有执政一方能推动派系诉求。多数政府和少数派政府指总理所属派系，联合政府指整个拥宪执政联盟。执政一方议席过半时，诉求推进加速 `government_majority_acceleration`。
