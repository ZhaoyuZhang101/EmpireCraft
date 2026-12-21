# 游牧基调对照

用户 2026-10-20 定的游牧整体基调：**税收低，可以劫掠，大汗死后会分裂，高扩张，低控制**。各条落在哪里：

| 基调 | 做法 | 代码 |
| --- | --- | --- |
| 税收低 | 真游牧(游牧政体、汗国分封，且文化带 nomad 特性或水土整国游牧化)收税打对折(包税制七五折)，税级只有无/低两档；阿兹特克、奥吉布瓦挂在游牧线却不游牧，照定居收税、能用到中档(用户 2026-10-21 选) | `KingdomExtension.IsTrueNomad`、`NomadTaxFactor`；`Regime.MaxTaxLevel`；游牧政体 `SystemConfig.json` 的 `option_tax_level` 配了三档 |
| 可以劫掠 | 草原压力(纪元、牲畜粮食、国库、互市岁币)到 40 结盟南下；只抢不占、抢够就退、可买和；长城关隘、屯田边城挡劫掠；单国劫掠诉求并入同一规矩 | `NomadRaidSystem`(四个分部文件)、`SteppeRules`、`TempFac_劫掠`、`CityPatch.FinishedCapture`(洗劫)、`WarPatch.end_war`(收场) |
| 大汗死后会分裂 | 积弊重或正统低时换汗，兀鲁思据地自立；雄主之后第一回换汗必乱 | `NomadCycleSystem.OnKhanSucceeded`、`UnificationSystem.TakeHeroTurmoil` |
| 高扩张 | 只有雄主能发动统一战争；雄主在位游牧扩张两年一次、可同时两场、不看过度扩张；劫掠得胜的盟主有机会成雄主(头一胜 15%，每多一胜 +15%，至多 60%；被打退只减一胜)，联盟转汗国 | `UnificationSystem`(游牧难一统)、`TempFac_游牧扩张`(HeroCooldownYears、HeroMaxWars)、`NomadRaidSystem.Hero` |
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

诊断日志：`[EmpireCraft][边镇]`(立镇、撤镇、调离、起兵)、`[EmpireCraft][游牧劫掠]`(每年各游牧政权的草原压力构成、结盟与目标、四邻各因什么劫不得、洗劫、买和、收场、雄主机会)、
`[EmpireCraft][游牧常态]`(争草场、依附与散去、称臣与赏赐断绝)、`[EmpireCraft][汗位更替]`、`[EmpireCraft][扩张上限]`。
