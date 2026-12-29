# 游牧基调对照

用户 2026-10-20 定的游牧整体基调：**税收低，可以劫掠，大汗死后会分裂，高扩张，低控制**。各条落在哪里：

| 基调 | 做法 | 代码 |
| --- | --- | --- |
| 税收低 | 真游牧(游牧政体、汗国分封，且文化带 nomad 特性或水土整国游牧化)收税打对折(包税制七五折)，税级只有无/低两档；阿兹特克、奥吉布瓦挂在游牧线却不游牧，照定居收税、能用到中档(用户 2026-10-21 选) | `KingdomExtension.IsTrueNomad`、`NomadTaxFactor`；`Regime.MaxTaxLevel`；游牧政体 `SystemConfig.json` 的 `option_tax_level` 配了三档 |
| 可以劫掠 | 草原压力(纪元、牲畜粮食、国库、互市岁币)到 40 结盟南下；只抢不占、抢够就退、可买和；长城关隘、屯田边城挡劫掠；单国劫掠诉求并入同一规矩 | `NomadRaidSystem`(四个分部文件)、`SteppeRules`、`TempFac_劫掠`、`CityPatch.FinishedCapture`(洗劫)、`WarPatch.end_war`(收场) |
| 大汗死后会分裂 | 积弊重或正统低时换汗，兀鲁思据地自立；雄主之后第一回换汗必乱 | `NomadCycleSystem.OnKhanSucceeded`、`UnificationSystem.TakeHeroTurmoil` |
| 高扩张 | 只有雄主能发动统一战争；雄主在位游牧扩张两年一次、可同时两场、不看过度扩张；劫掠得胜的盟主有机会成雄主(头一胜 25%，每多一胜 +15%，至多 70%；被打退只减一胜)，联盟转汗国 | `UnificationSystem`(游牧难一统)、`TempFac_游牧扩张`(HeroCooldownYears、HeroMaxWars)、`NomadRaidSystem.Hero` |
| 低控制 | 真游牧才有：直辖容量 ×0.6；满控路程游牧 ×1.1、汗国分封 ×1；新打下的城控制力不到 0.45 就转间接统治 | `AdministrativeControlSystem`(NomadCapacity、NomadReach、NomadHardLimit、NomadRegime) |

常态(没灾、没雄主)下的游牧(用户 2026-10-20 定的四项)：

| 常态 | 做法 | 代码 |
| --- | --- | --- |
| 平时不大扩张 | 游牧扩张诉求平时八年一次、只打两城以内不在帝国里弱一半的小国；平时主动开的一般战争同样只打两城以内的小国 | `TempFac_游牧扩张`、`SteppeOrderSystem.PeacetimeWarAllowed`(接 `WarTargetPatch`、`EmpireCraftPlotsAddition.IsValidModWarTarget`) |
| 部落争草场 | 相邻游牧政权(或同一汗国的兀鲁思)按牲畜粮食压力与强弱打小仗，只争一两座边城，两年强制议和，同一对十年不再打 | `SteppeOrderSystem.Feuds`、`EmpireWarType.草场之争`、`CityPatch`(拦城)、`WarPatch`(收场) |
| 依附强部 | 弱部投靠接壤最强汗国为兀鲁思；易汗、汗国衰落时按机会散去 | `SteppeOrderSystem.Attach` |
| 朝贡换赏赐 | 向强盛定居帝国称臣，回赐一到两倍(按正统，末世减半，正统不到 30 断)；赏赐减国库压力，断了成压力、可不再称臣 | `SteppeOrderSystem.Tribute`、`TributaryRelations.AfterTribute` |

劫掠怎么发动、怎么收(2026-12-22 群友"我开了冰封时代没有触发"后改)：

| 环节 | 规矩 | 代码 |
| --- | --- | --- |
| 寒冬催压力 | 寒冬纪元 30 + 15×进度；牧群头四分之一个纪元逐月冻毙到六成。富足的大部入冬五到八年也过 40 | `SteppeRules.Era`、`HerdKeep`、`AnimalHusbandrySystem.Settle` |
| 开战闸 | 只看名分(同盟、姻亲、朝贡、岁币、上下级)，不看国力与宣称；强弱由劫掠自己按全盟兵力比 | `WarGate.CanDeclare(raid: true)`、`FeudalVassalService.BarredFromWar` |
| 行军 | 惯了雪地的军队不因积雪减速；自家没丢地就不为小股来犯掉头 | `WarWeather.SlowsMarch(zone, kingdom)`、`NomadRaidSystem.OnlyRaiding` |
| 收兵 | 踏进敌境后打满一年；两年还没走到作罢；要抢的城数不多过对方有的 | `NomadRaidSystem.MonthTick`、`CitiesInReach` |

定居一方怎么备边：边镇(2026-12-22 群友"现在应该完善边军的设定了"，用户选"提前增兵、常驻屯田、久驻坐大"；数值在根目录 `BorderPostRules.json`)：

| 环节 | 规矩 | 代码 |
| --- | --- | --- |
| 草原警报 | 邻近草原的压力过 20 渐响，到 40(起兵门槛)响满：那一边边患加重、平时多征兵；中央往成员国最吃紧的边城增兵，至多两支；打着别国时先扣下这一两支再上前线，草原已经打进来或存亡之际不扣 | `NomadRaidSystem.Menace`、`FrontSystem.BorderThreat`、`Reinforce`、`BorderPostSystem.AlarmPool`、`HoldBack` |
| 常驻 | 边患重的边城各定一支军，一国至多四镇、占一半的军；打着仗只动闲军、只防草原。边患连着平了五年、城丢了、军少到留不下一支机动的才撤；并军、裁军先动别的军。草原吃紧时跟别国打仗也不抽走，存亡之际除外 | `BorderPostSystem.Monthly`、`Stays` |
| 立镇之制 | 制度树里有 `border_posts` 的文化才立镇(华夏"边镇屯戍")；近代国家不立 | `SuppressionSystem.Unlocked` |
| 平叛 | 内地叛乱不点边军的名；坐大了(都城告急而附近的兵不到叛军两倍；兵力到朝廷三成五；兵力过一成二且占城一成半、或中央军打了一年半没平)才从至多三镇各分四成人马入援，要有 `border_relief`；本镇仍在，仗打完并回 | `SuppressionSystem.CallPosts` |
| 屯田 | 五年垦成，军饷省一半、口粮自给六成；人不在镇上不算 | `PayFactor`、`RationFactor` |
| 坐大 | 统领跋扈逐年涨，明君在位涨不起来：先截屯田所出，40 起朝廷会调离(可能抗命起兵)，70 起不奉调，85 起自己会反，邻城有机会跟着走 | `BorderPostSystem.Review`、`ThroneSuspicion.Secede` |

中原衰弱时南下(2026-12-22 用户"为什么游牧没有南下的动力"，举唐末、西晋五胡；用户选"算进草原压力并多出雄主""割据不算兵力、衰到底可打中央""中原大乱时就地起兵""借兵割地"；数值在根目录 `SteppeSouthRules.json`)：

| 环节 | 规矩 | 代码 |
| --- | --- | --- |
| 中原有隙 | 接壤的定居帝国(传统正统；开国气象不另拦，挂着治世宽限却内战、正统跌穿的照样算)：正统 50 往下、积弊 50 往上、诸王内战(或叛军占到一成城)、割据离心的城占比，合成 0~1 的"隙"；取四邻最大的，满了草原压力加 45。隙到九成(唐末那样)单这一项就过起兵门槛 40；不到九成还得有点别的难处 | `NomadSouth.EmpireGap`、`Opening`、`SteppeSouthRules.Gap` |
| 诸国并立 | 2026-12-24 用户"为什么这种时候游牧不南下"：中原裂成十几朝，各朝新立、正统高积弊低，逐家算都没有隙。现在华夏天下没有共主(乱世)时，最强一家占天下城数五成以上不加，两成以下加满 0.35 的隙(压力约 16)，接壤的定居各家不论称没称帝都算；国库亏空的草原因此过门槛，单这一项起不了兵。分裂到五成起，雄主连各朝中央也打得(兵力照旧要比得过肯来救的)。不算进内迁起兵；西方、天竺本来诸国林立，不算 | `NomadSouth.Division`、`GapOf`、`SteppeSouthRules.Outer` |
| 以战养乱 | 汗国满 12 城、压力里国库一项到 10 分、正打着内战或正统不到 45：压力到 30 就肯南下，每年五成机会，手上打着平叛的仗(至多两场、没有外战、朝廷没到存亡关头)也不拦，盟主兵力按六成比。得手照常分战利品、掷雄主；打输了积弊 +5、法统 −8，应召各部反目的机会由三成升到六成 | `NomadRaidSystem.Diverts`、`Backfire`、`SteppeSouthRules.diversion_*` |
| 雄主 | 劫掠得手后掷雄主：盟主照旧，被劫的有隙再加，满隙加二成五；单国劫掠原来不掷，劫到隙有三成的才掷，打七折 | `NomadRaidSystem.AfterRaid`、`SteppeSouthRules.HeroChance` |
| 南下目标 | 雄主的游牧扩张打帝国成员：比的是肯来救、够得着的兵力(挨打的、中央、与它接壤的听调或交好的成员；割据、离心、叛军不算)，不再是整个帝国，要有它一半、并强过挨打的那国一倍半；挑目标时衰弱帝国的南邻按有隙从大到小排前头(以前照邻国列表的先后，雄主常先去打西边的草原邻国)；正统不到 30 或隙到七成，中央直辖的城也能打，打下就占。好感不差的邻国(原版没结仇就算"好")雄主要兵力两倍才打，平时不打。没雄主照旧打不了帝国 | `NomadSouth.SouthTarget`、`ReliefPower`、`TempFac_游牧扩张` |
| 提上议程 | 朝堂一回只推一条诉求、按议程分挑；游牧扩张原来紧迫度是 0，总排在赈济(20 起)、谋求统一(15~25)后面，雄主汗国候选、前提都过了也提不上。现在雄主在位才有：12 + 四邻最乱那家的有隙 × 20 | `NomadSouth.ExpansionUrgency`、`ClaimAgendaSystem.GetUrgency` |
| 雄主亲征 | 游牧扩张这条诉求只挂在同化派上，又要当权派来提；试跑里两成的雄主年份朝中没有同化派，有也常不当权。雄主在位、四邻有隙到 0.3、手上没在打游牧扩张、离上回亲征满 3 年，就自己挑游牧扩张的头一个南下目标集结宣战；两条路合计手上的游牧扩张之战不过两场。南下的集结走 `WarMuster.Gate.PowerChecked`(只看名分与法则)——以前走 `Gate.Full`，集结期间每月拿整个帝国比兵力，南下的集结一律被取消 | `NomadCampaign`、`TempFac_游牧扩张.Candidates`、`SteppeSouthRules.campaign_*` |
| 内迁起兵 | 正统不到 50 或诸王内战：帝国里住了 20 年以上(剧本开局老王朝治下的按国祚接着算)、没同化的游牧文化城(非都城)，每年掷一次(底数 6%，满隙 26%)。有内附之部(游牧的成员国，入帝国满 20 年)时由兵力最强的一家举兵，离开帝国与中央开战(试跑里内迁之城多是这些部的都城，只由散居的城起事，回回孤城一座、兵力个位数)；没有内附之部才由散居的城就地起兵立国，相连的同族内迁之城跟着走(连起兵的城至多六座)、接壤的同族成员国离帝国来投；首领下个月称汗(算雄主)。一帝国十五年至多一次 | `NomadRising.Consider`、`Rise` |
| 借兵 | 内战打了四个月以上、兵力不到对面七成的一方，向接壤、没在打仗的游牧借兵(每月 12%)，连同游牧要凑得到对面八成——对面是帝国中央的，肯来救的成员都算对面，许两座挨着游牧的边城，或岁币、或国库三成金帛，谁借谁付(成员国借兵不动帝国国库)，三样都给不了的借不成。仗打完：借兵一方没输就结账——城还在就割、帝国核心改岁币、否则付金；借兵一方自己越比游牧强越可能赖账(一成五起，至多七成；帝国中央算肯来救的成员，成员国只算自己)，赖了游牧记恨十年，当作劫掠的怨气 | `NomadHire.TryHire`、`Settle` |

四季转场与举国迁徙(2026-12-30 用户选"人动、地不动"，数值在根目录 `NomadCampRules.json`)：

| 环节 | 规矩 | 代码 |
| --- | --- | --- |
| 牙帐 | 真游牧的国或汗国核心一座。四月往北边水草好的地方走，十月回南边背风处，离都城至多国土半径的 1.2 倍；城心、国界不动 | `NomadCampSystem.Step`、`Choose` |
| 草场 | 细到地块，牙帐、牧群、各城四周越啃越薄，走后长回来，苦寒纪元长得慢；啃秃的地牲畜容量少六成 | `Graze`、`Regrow`、`AnimalHusbandrySystem.MeasureTerrain` |
| 范围 | 国土半径的七成(5~22 块)：圈里军队走得快两成，圈外越远安定扣得越多，至多 5；行政控制力从牙帐算起，都城退一步 | `FarLoss`、`MarchFactor`、`AdministrativeControlSystem.Compute` |
| 牙帐遭袭 | 敌军到四块以内每月有机会突袭，按两边人数定：圈里牲畜丢四成、国库丢三成五、威望减、四年里各城离心；逃到另一处营地，不亡国，三年内不再遭袭 | `Struck` |
| 举国迁徙 | 草原压力过 40、接壤最强的一家国力到 1.5 倍，熬三年后每年有机会走；至多十城的国，底下还有别部的汗国不走，四十年只走一回。去陆路到得了、离强邻更远、打得下的城或空草场；到了立都，再占或分几处营，旧地挨着强邻的归强邻，其余荒废。国名跟着人走 | `NomadCampSystem.Migration` |
| 画面 | 牙帐、车队、牛羊、废营在 `NomadCampMarkers`，走近才显的草色在 `NomadPastures`；图集由 `Tools/IconForge/nomad_camp_forge.py` 生成 | `UI/Components/Map` |

诊断日志：`[EmpireCraft][边镇]`(立镇、撤镇、调离、起兵)、`[EmpireCraft][游牧劫掠]`(每年各游牧政权的草原压力构成、结盟与目标、四邻各因什么劫不得、洗劫、买和、收场、雄主机会)、
`[EmpireCraft][游牧常态]`(争草场、依附与散去、称臣与赏赐断绝)、`[EmpireCraft][游牧南下]`(内迁起兵与掷空、借兵、结账赖账)、`[EmpireCraft][汗位更替]`、`[EmpireCraft][扩张上限]`、`[EmpireCraft][游牧转场]`(袭牙帐、举国迁徙)。
