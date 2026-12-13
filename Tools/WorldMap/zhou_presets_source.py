"""西周(前 842 周厉王三十六年)与春秋(前 656 周惠王二十一年)：以 eras/warring_states.json 为底稿改写，
写成 eras/western_zhou.json、eras/spring_autumn.json。

西周：厉王专利弭谤，国人暴动前夜。王畿据宗周(镐京)、岐周、成周(洛邑)，诸侯都在帝国里，不得擅自开战；
      周室阶段 zhou=western，厉王 quality=tyrant(国人暴动、诸侯摄政见 ZhouSuccession.Regency，不写死)。
春秋：齐桓公伐楚、召陵之盟之年。周室东迁只守洛邑，zhou=spring，齐 hegemon，楚已称王(king)；
      晋有骊姬之乱(申生、重耳、夷吾、奚齐)，齐有五公子，王室有太子郑与王子带——争立、出奔、送归都由 ZhouSuccession 自己走。
两局华夏只到青铜(科技档 3)，冶铁没有：春秋入战国要等冶铁(见 ZhouEraSystem.GateTech)。

新城带真实的 from/to，都早于前 260，不进别的预设；旧称只添前 260 以前的，别的预设城名不变。
用法：python -I -X utf8 zhou_presets_source.py <模组目录>，之后跑 check_eras.py、check_scenario.py。
"""
import copy
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from preset_tools import T, death, famous, load_era, person, polity, relation, update_cities, write_era  # noqa: E402

NEW_CITIES = [
    {"id": "shangcai", "zh": "上蔡", "en": "Shangcai", "x": 114.26, "y": 33.25, "r": "suiyang", "k": 3, "from": -1040, "to": -447},
    {"id": "taoqiu", "zh": "陶丘", "en": "Taoqiu", "x": 115.55, "y": 35.07, "r": "suiyang", "k": 3, "from": -1040, "to": -487},
    {"id": "shangyang", "zh": "上阳", "en": "Shangyang", "x": 111.19, "y": 34.78, "r": "henan", "k": 3, "from": -770, "to": -655},
    {"id": "yiqu", "zh": "义渠", "en": "Yiqu", "x": 107.64, "y": 35.73, "r": "longxi", "k": 3, "from": -1000, "to": -272},
]

# 前 260 以前的旧称(到某年为止|简体|英文)，接在原有旧称前面
EARLY_ALT = {
    "xian": ["-771|镐京|Haojing", "-350|杜|Du"],
    "baoji": ["-771|岐周|Qizhou", "-383|雍|Yong"],
    "tianshui": ["-688|西垂|Xichui"],
    "hanzhong": ["-771|褒|Bao"],
    "taiyuan": ["-497|大卤|Dalu"],
    "linfen": ["-669|翼|Yi", "-403|绛|Jiang"],
    "changzhi": ["-594|潞|Lu"],
    "datong": ["-475|代|Dai"],
    "kaifeng": ["-750|杞|Qi", "-365|启封|Qifeng"],
    "xinzheng": ["-769|郐|Kuai"],
    "nanyang": ["-821|谢|Xie", "-688|申|Shen"],
    "ye": ["-660|朝歌|Zhaoge"],
    "handan": ["-500|邢|Xing"],
    "dingzhou": ["-414|鲜虞|Xianyu"],
    "jimo": ["-567|莱|Lai"],
    "xuzhou": ["-512|徐|Xu"],
    "shouchun": ["-529|州来|Zhoulai"],
    "yangzhou": ["-486|邗|Han"],
    "jiangling": ["-690|丹阳|Danyang"],
    "shangqiu": ["-286|商丘|Shangqiu"],
    "mosul": ["-879|阿淑尔|Assur", "-705|卡拉赫|Kalhu"],
    "ctesiphon": ["-300|巴比伦|Babylon"],
    "fars": ["-550|安善|Anshan"],
    "artaxata": ["-590|图什帕|Tushpa"],
    "pergamon": ["-547|萨迪斯|Sardis"],
    "ancyra": ["-690|戈尔迪翁|Gordion"],
    "meroe": ["-591|纳帕塔|Napata"],
    "alexandria": ["-332|赛易斯|Sais"],
    "pataliputra": ["-490|王舍城|Rajagriha"],
    "carthage": ["-815|乌提卡|Utica"],
}

# 底稿(战国)里两局都不要的国
DROP = {"zhou", "qin", "zhao", "wei", "han", "qi", "lu", "chu", "yan", "yelang", "buyeo", "donghu", "xiongnu",
        "seleucid", "pontus", "cappadocia", "galatia", "pergamon", "bithynia", "armenia", "iberia", "ptolemy", "nabataea",
        "maurya", "chola", "pandya", "chera", "anuradhapura", "rome", "syracuse", "carthage", "numidia", "mauretania",
        "macedon", "sparta", "illyria", "dacia", "bosporus", "scythia", "jinguk", "kush", "saba"}

INST_WEST = ["huaxia_patriarchal_clan", "zhou_enfeoffment", "zhou_forbid_private_wars", "huaxia_tributary_system", "huaxia_sacrifice"]
INST_SPRING = ["huaxia_patriarchal_clan", "zhou_enfeoffment", "zhou_vassal_self_succession", "zhou_forbid_private_wars",
               "huaxia_tributary_system", "huaxia_sacrifice"]


def lord(id_, zh, en, cap, cities, **extra):
    return polity(id_, zh, en, "Huaxia", cap, cities=cities, of="zhou", **extra)


def realm(id_, zh, en, culture, cap, **extra):
    return polity(id_, zh, en, culture, cap, **extra)


def J(giv, age, **extra):
    return person("姬|Ji", giv, age, **extra)


def nameless(fam, age):
    return {"fam": fam, "age": age}


# ───────────────────────── 四夷与远邦(两局都有) ─────────────────────────
def frontier(year):
    early = year < -770
    return [
        realm("quanrong", "犬戎" if early else "义渠", "Quanrong" if early else "Yiqu", "Youmu", "yiqu", cities=["yiqu"]),
        realm("chidi", "鬼方" if early else "赤狄", "Guifang" if early else "Red Di", "Youmu", "changzhi", cities=["changzhi", "taiyuan"]),
        realm("xianyu", "北狄" if early else "鲜虞", "Northern Di" if early else "Xianyu", "Youmu", "dingzhou", cities=["dingzhou", "zhending"]),
        realm("beirong", "北戎" if early else "代", "Northern Rong" if early else "Dai", "Youmu", "datong", cities=["datong"]),
        realm("shanrong", "山戎", "Mountain Rong", "Youmu", "chifeng", cities=["chifeng"]),
        realm("xianyun", "猃狁" if early else "林胡", "Xianyun" if early else "Linhu", "Youmu", "baotou", r=["hetao"], cities=["hohhot"]),
        realm("xunyu", "荤粥", "Xunyu", "Youmu", "ordu", r=["mobei"]),
        realm("sushen", "肃慎", "Sushen", "Manzhou", "fuyu", r=["manchuria"]),
        realm("lai", "莱", "Lai", "Huaxia", "jimo", cities=["jimo"]),
        realm("xu_yi", "徐", "Xu", "Huaxia", "xuzhou", cities=["xuzhou"]),
        realm("huaiyi", "淮夷" if early else "群舒", "Huai Yi" if early else "Shu", "Huaxia", "shouchun", cities=["shouchun", "yangzhou"]),
        realm("wu", "吴", "Wu", "Huaxia", "suzhou", cities=["suzhou", "nanjing"]),
        realm("yue", "越", "Yue", "Huaxia", "shaoxing", cities=["shaoxing"]),
        realm("yangyue", "扬越", "Yangyue", "Huaxia", "changsha", cities=["changsha"]),
        realm("ba", "巴", "Ba", "Huaxia", "chongqing", cities=["chongqing", "langzhong"]),
        realm("shu", "蜀", "Shu", "Huaxia", "chengdu", cities=["chengdu"]),
    ]


# ───────────────────────── 西周 前 842 ─────────────────────────
def western_zhou():
    east = [
        polity("zhou", "周", "Zhou", "Huaxia", "xian", cities=["xian", "baoji", "luoyang"], emp=True, zhou="western", dynasty="zhou",
               quality="tyrant", decline={"strain": 35, "levies": 45, "graft": 35},
               ruler=J("胡|Hu", 48, f="zw09"),
               kin=[J("静|Jing", 12, rel="son", heir=True, mo=1), person("姜|Jiang", "氏|Shi", 40, rel="wife")],
               famous=[famous("荣|Rong", "夷公|Yigong", 55, "minister", 1, "chief"),
                       famous("召|Shao", "虎|Hu", 45, "minister", 2, "core"),
                       famous("芮|Rui", "良夫|Liangfu", 60, "minister", 1, "core"),
                       famous("凡|Fan", "伯|Bo", 50, "minister", 0, "div"),
                       famous("虢|Guo", "长父|Zhangfu", 50, "general", 1, "general")]),
        lord("qin", "秦", "Qin", "tianshui", ["tianshui"], ruler=person("嬴|Ying", "仲|Zhong", 30)),
        lord("bao", "褒", "Bao", "hanzhong", ["hanzhong"]),
        lord("jin", "晋", "Jin", "linfen", ["linfen", "anyi"], ruler=J("宜臼|Yijiu", 50), kin=[J("司徒|Situ", 25, rel="son", heir=True)]),
        lord("wey", "卫", "Wey", "ye", ["ye"], ruler=nameless("姬|Ji", 55),
             kin=[J("余|Yu", 28, rel="son", heir=True), J("和|He", 22, rel="son")]),
        lord("xing", "邢", "Xing", "handan", ["handan"]),
        lord("yan", "燕", "Yan", "beijing", ["beijing", "zhuozhou"], ruler=nameless("姬|Ji", 45)),
        lord("qi", "齐", "Qi", "linzi", ["linzi", "jinan"], ruler=person("姜|Jiang", "寿|Shou", 40)),
        lord("lu", "鲁", "Lu", "qufu", ["qufu"], ruler=J("濞|Bi", 45)),
        lord("cao", "曹", "Cao", "taoqiu", ["taoqiu"], ruler=J("喜|Xi", 45)),
        lord("song", "宋", "Song", "shangqiu", ["shangqiu"], ruler=person("子|Zi", "举|Ju", 40)),
        lord("qii", "杞", "Qi", "kaifeng", ["kaifeng"]),
        lord("kuai", "郐", "Kuai", "xinzheng", ["xinzheng"]),
        lord("xu", "许", "Xu", "xuchang", ["xuchang"]),
        lord("chen", "陈", "Chen", "chen", ["chen"], ruler=person("妫|Gui", "宁|Ning", 35)),
        lord("cai", "蔡", "Cai", "shangcai", ["shangcai"], ruler=nameless("姬|Ji", 50)),
        lord("xie", "谢", "Xie", "nanyang", ["nanyang"]),
        lord("chu", "楚", "Chu", "jiangling", ["jiangling", "wuchang"], ruler=person("熊|Xiong", "勇|Yong", 35),
             kin=[person(None, "严|Yan", 30, rel="brother")]),
    ]
    west = [
        realm("assyria", "亚述", "Assyria", "Persepolis", "mosul", cities=["mosul", "nisibis"], emp=True,
              ruler=person("阿达西|Adaside", "沙尔马那塞尔|Shalmaneser", 50)),
        realm("babylon", "巴比伦", "Babylon", "Persepolis", "ctesiphon", cities=["ctesiphon"],
              ruler=person("", "马尔杜克扎基尔舒米|Marduk-zakir-shumi", 45)),
        realm("elam", "埃兰", "Elam", "Persepolis", "susa", cities=["susa"]),
        realm("urartu", "乌拉尔图", "Urartu", "Persepolis", "artaxata", r=["armenia"], ruler=person("", "萨杜里|Sarduri", 35)),
        realm("media", "米底", "Media", "Persepolis", "hamadan", r=["media"]),
        realm("bactria", "巴克特里亚", "Bactria", "Persepolis", "balkh", r=["bactria"]),
        realm("aram", "亚兰", "Aram-Damascus", "Kosher", "damascus", cities=["damascus"], ruler=person("", "哈薛|Hazael", 40)),
        realm("hatti", "新赫梯", "Neo-Hittite States", "Roma", "aleppo", cities=["aleppo", "tarsus"]),
        realm("tyre", "推罗", "Tyre", "Kosher", "tyre", cities=["tyre", "acre", "tripoli_lb", "cyprus", "carthage", "cadiz"],
              ruler=person("", "巴力以色|Baal-Eser", 40)),
        realm("judah", "犹大", "Judah", "Kosher", "jerusalem", cities=["jerusalem"]),
        realm("egypt", "埃及", "Egypt", "Egypt", "cairo", r=["egypt"], emp=True,
              ruler=person("布巴斯提斯|Bubastite", "奥索尔孔|Osorkon", 55)),
        realm("kush", "库施", "Kush", "Egypt", "meroe", r=["nubia"]),
        realm("saba", "萨巴", "Saba", "Arab", "sanaa", cities=["sanaa", "aden"]),
        realm("phrygia", "弗里吉亚", "Phrygia", "Roma", "ancyra", cities=["ancyra", "iconium", "caesarea"]),
        realm("ionia", "爱奥尼亚", "Ionia", "Roma", "ephesus", cities=["ephesus", "rhodes"]),
        realm("athens", "雅典", "Athens", "Roma", "athens", cities=["athens"]),
        realm("sparta", "斯巴达", "Sparta", "Roma", "sparta", cities=["sparta"]),
        realm("corinth", "科林斯", "Corinth", "Roma", "corinth", cities=["corinth"]),
        realm("latium", "拉丁姆", "Latium", "Roma", "rome", cities=["rome"]),
        realm("etruria", "伊特鲁里亚", "Etruria", "Roma", "ravenna", cities=["ravenna"]),
        realm("cimmeria", "辛梅里安", "Cimmerians", "Youmu", "gelonus", r=["pontic", "rus_s"]),
        realm("kuru", "俱卢", "Kuru", "India", "delhi", cities=["delhi", "mathura"]),
        realm("panchala", "般遮罗", "Panchala", "India", "kannauj", cities=["kannauj"]),
        realm("kosala", "憍萨罗", "Kosala", "India", "ayodhya", cities=["ayodhya"]),
        realm("kashi", "迦尸", "Kashi", "India", "varanasi", cities=["varanasi"]),
        realm("magadha", "摩揭陀", "Magadha", "India", "pataliputra", cities=["pataliputra"]),
        realm("gandhara", "犍陀罗", "Gandhara", "India", "peshawar", cities=["peshawar", "kabul"]),
        realm("madra", "摩陀罗", "Madra", "India", "sialkot", cities=["sialkot", "lahore"]),
    ]
    relations = [
        relation("zhou", "huaiyi", "war", goal="侵略"),
        relation("zhou", "xianyun", "feud", value=50),
        relation("zhou", "quanrong", "feud", value=40),
        relation("zhou", "chu", "feud"),
        relation("chu", "yangyue", "war", goal="夺城"),
        relation("yan", "shanrong", "feud"),
        relation("assyria", "aram", "war", goal="迫使附庸"),
        relation("assyria", "babylon", "alliance"),
        relation("assyria", "urartu", "feud"),
        relation("tyre", "judah", "friend"),
    ]
    wild = {"qinling": "zhou", "liupan": "quanrong", "luliang": "chidi", "taihang": "chidi", "yanshan": "shanrong", "yinshan": "xianyun",
            "dabie": "huaiyi", "daba": "ba", "min_shan": "shu", "qilian": "yuezhi", "gobi": "xunyu", "khangai": "xunyu",
            "hunshandake": "shanrong", "dzungarian_alatau": "saka", "zagros": "elam", "armenian_highlands": "urartu",
            "sinai": "egypt", "eastern_desert": "egypt", "libyan_desert": "egypt", "qattara": "egypt", "butana": "kush", "bayuda": "kush",
            "yemen_highlands": "saba", "apennines": "latium"}
    return dict(
        id="western_zhou", year=-842, order=-1, zh="西周", en="Western Zhou",
        dzh="前842年，周厉王三十六年。王室据宗周、成周，诸侯拱卫四方；厉王专山泽之利，使卫巫监谤，道路以目，国人之怒一触即发。"
            "东南淮夷屡叛，西北猃狁、犬戎窥伺。西方亚述王沙尔马那塞尔连年西征，推罗的商船远至海西。",
        den="842 BC, the 36th year of King Li of Zhou. The royal house holds both capitals and the lords guard the four quarters, but the king "
            "monopolises the wealth of hills and marshes and silences all complaint; the people of the capital are close to revolt. "
            "The Huai Yi rise in the southeast while the Xianyun and Quanrong watch from the northwest. In the west Shalmaneser of Assyria "
            "campaigns year after year, and the ships of Tyre reach the far end of the sea.",
        inst=INST_WEST, east=east, west=west, relations=relations, wild=wild,
        # 厉王按史实崩于前 828：在那之前刀兵老病不死(见 ScenarioPlotRules)，国人暴动、出奔、摄政照规则走
        events=[death("周厉王之死", ("周天子崩", "The king of Zhou dies"), 14, "zhou", "姬胡", ("崩", "died"))],
        ranks={"xian": 1, "luoyang": 1, "baoji": 2, "linzi": 2, "qufu": 2, "linfen": 2, "jiangling": 2, "mosul": 1, "chen": 3})


# ───────────────────────── 春秋 前 656 ─────────────────────────
def spring_autumn():
    east = [
        polity("zhou", "周", "Zhou", "Huaxia", "luoyang", cities=["luoyang"], emp=True, zhou="spring", dynasty="zhou",
               decline={"strain": 40},
               ruler=J("阆|Lang", 45, f="zw16"),
               # 太子郑写成嫡出：立储按嫡庶，写了生母的在前(带的生母惠后不另写，免得越过太子)
               kin=[J("郑|Zheng", 25, rel="son", heir=True, mo=1), person("妫|Gui", "氏|Shi", 40, rel="wife"), J("带|Dai", 18, rel="son")],
               famous=[famous("宰|Zai", "孔|Kong", 50, "minister", 1, "chief"), famous("召|Shao", "廖|Liao", 45, "minister", 0, "core")]),
        lord("qi", "齐", "Qi", "linzi", ["linzi", "jinan"], hegemon=True, quality="wise",
             ruler=person("姜|Jiang", "小白|Xiaobai", 60),
             kin=[person(None, "昭|Zhao", 25, rel="son", heir=True), person(None, "无亏|Wukui", 35, rel="son"),
                  person(None, "元|Yuan", 24, rel="son"), person(None, "潘|Pan", 22, rel="son"), person(None, "商人|Shangren", 20, rel="son")],
             famous=[famous("管|Guan", "仲|Zhong", 67, "minister", 2, "chief"),
                     famous("鲍|Bao", "叔牙|Shuya", 68, "minister", 2, "core"),
                     famous("隰|Xi", "朋|Peng", 60, "minister", 1, "core"),
                     famous("宁|Ning", "戚|Qi", 55, "minister", 1, "div"),
                     famous("宾|Bin", "须无|Xuwu", 55, "minister", 0, "div"),
                     famous("王子|Wangzi", "成父|Chengfu", 58, "general", 2, "general")]),
        lord("jin", "晋", "Jin", "linfen", ["linfen", "anyi"],
             ruler=J("诡诸|Guizhu", 62),
             kin=[J("申生|Shensheng", 38, rel="son", heir=True), J("重耳|Chong'er", 33, rel="son"), J("夷吾|Yiwu", 31, rel="son"),
                  person("骊|Li", "姬|Ji", 30, rel="consort"), J("奚齐|Xiqi", 9, rel="son", mo=3), J("卓子|Zhuozi", 3, rel="son")],
             famous=[famous("荀|Xun", "息|Xi", 55, "minister", 1, "chief"),
                     famous("士|Shi", "蒍|Wei", 60, "minister", 1, "core"),
                     famous("狐|Hu", "偃|Yan", 45, "minister", 2, "div"),
                     famous("赵|Zhao", "衰|Cui", 35, "minister", 1, "div"),
                     famous("里|Li", "克|Ke", 50, "general", 2, "general"),
                     famous("先|Xian", "轸|Zhen", 30, "general", 2, "general")]),
        lord("guo", "虢", "Guo", "shangyang", ["shangyang"], ruler=J("丑|Chou", 50)),
        lord("rui", "芮", "Rui", "xian", ["xian"]),
        lord("qin", "秦", "Qin", "baoji", ["baoji", "tianshui"], quality="wise",
             ruler=person("嬴|Ying", "任好|Renhao", 27),
             famous=[famous("百里|Baili", "奚|Xi", 70, "minister", 2, "chief"),
                     famous("蹇|Jian", "叔|Shu", 65, "minister", 2, "core"),
                     famous("公孙|Gongsun", "枝|Zhi", 35, "general", 1, "general")]),
        lord("chu", "楚", "Chu", "jiangling", ["jiangling", "nanyang", "wuchang"], king=True,
             ruler=person("熊|Xiong", "恽|Yun", 30), kin=[person(None, "商臣|Shangchen", 8, rel="son", heir=True)],
             famous=[famous("斗|Dou", "谷於菟|Gouwutu", 50, "minister", 2, "chief"),
                     famous("屈|Qu", "完|Wan", 45, "minister", 1, "core"),
                     famous("成|Cheng", "得臣|Dechen", 35, "general", 2, "general")]),
        lord("song", "宋", "Song", "shangqiu", ["shangqiu"], ruler=person("子|Zi", "御说|Yuyue", 55),
             kin=[person(None, "兹甫|Zifu", 30, rel="son", heir=True), person(None, "目夷|Muyi", 33, rel="son")]),
        lord("lu", "鲁", "Lu", "qufu", ["qufu"], ruler=J("申|Shen", 32),
             famous=[famous("季|Ji", "友|You", 50, "minister", 2, "chief"), famous("臧|Zang", "辰|Chen", 40, "minister", 1, "core")]),
        lord("wey", "卫", "Wey", "ye", ["ye"], ruler=J("毁|Hui", 40)),
        lord("xing", "邢", "Xing", "handan", ["handan"]),
        lord("zheng", "郑", "Zheng", "xinzheng", ["xinzheng", "kaifeng"], ruler=J("踕|Jie", 45),
             famous=[famous("叔|Shu", "詹|Zhan", 45, "minister", 1, "chief")]),
        lord("chen", "陈", "Chen", "chen", ["chen"], ruler=person("妫|Gui", "杵臼|Chujiu", 55)),
        lord("cai", "蔡", "Cai", "shangcai", ["shangcai"], ruler=J("肸|Xi", 40)),
        lord("xu", "许", "Xu", "xuchang", ["xuchang"], ruler=person("姜|Jiang", "新臣|Xinchen", 60)),
        lord("cao", "曹", "Cao", "taoqiu", ["taoqiu"], ruler=J("班|Ban", 40)),
        lord("yan", "燕", "Yan", "beijing", ["beijing", "zhuozhou"], ruler=nameless("姬|Ji", 30)),
        realm("shu_han", "褒", "Bao", "Huaxia", "hanzhong", cities=["hanzhong"]),
        realm("jinguk", "辰", "Jin", "Huaxia", "hanseong", r=["korea_s"]),
    ]
    west = [
        realm("assyria", "亚述", "Assyria", "Persepolis", "mosul", r=["syria"], cities=["mosul", "nisibis", "tarsus", "acre", "tripoli_lb"],
              emp=True, ruler=person("萨尔贡|Sargonid", "阿淑尔巴尼拔|Ashurbanipal", 29)),
        realm("babylon", "巴比伦", "Babylon", "Persepolis", "ctesiphon", cities=["ctesiphon"], of="assyria",
              ruler=person("萨尔贡|Sargonid", "沙马什舒姆乌金|Shamash-shum-ukin", 30)),
        realm("elam", "埃兰", "Elam", "Persepolis", "susa", cities=["susa"]),
        realm("urartu", "乌拉尔图", "Urartu", "Persepolis", "artaxata", r=["armenia"]),
        realm("media", "米底", "Media", "Persepolis", "hamadan", r=["media"], ruler=person("", "弗拉欧尔特斯|Phraortes", 35)),
        realm("persia", "波斯", "Persia", "Persepolis", "fars", r=["persis"]),
        realm("bactria", "巴克特里亚", "Bactria", "Persepolis", "balkh", r=["bactria"]),
        realm("sogdia", "粟特", "Sogdia", "Persepolis", "samarkand", r=["sogdiana"]),
        realm("tyre", "推罗", "Tyre", "Kosher", "tyre", cities=["tyre", "cyprus"]),
        realm("judah", "犹大", "Judah", "Kosher", "jerusalem", cities=["jerusalem"], ruler=person("大卫|Davidic", "玛拿西|Manasseh", 53)),
        realm("egypt", "埃及", "Egypt", "Egypt", "cairo", r=["egypt"], emp=True,
              ruler=person("赛易斯|Saite", "普萨美提克|Psamtik", 35)),
        realm("kush", "库施", "Kush", "Egypt", "meroe", r=["nubia"], ruler=person("", "坦沃塔玛尼|Tantamani", 40)),
        realm("saba", "萨巴", "Saba", "Arab", "sanaa", cities=["sanaa", "aden"]),
        realm("lydia", "吕底亚", "Lydia", "Roma", "pergamon", cities=["pergamon", "ephesus"],
              ruler=person("梅尔姆纳得|Mermnad", "巨吉斯|Gyges", 50)),
        realm("cimmeria", "辛梅里安", "Cimmerians", "Youmu", "ancyra", cities=["ancyra", "sinope", "caesarea"]),
        realm("athens", "雅典", "Athens", "Roma", "athens", cities=["athens"]),
        realm("sparta", "斯巴达", "Sparta", "Roma", "sparta", cities=["sparta"]),
        realm("corinth", "科林斯", "Corinth", "Roma", "corinth", cities=["corinth"],
              ruler=person("", "库普塞洛斯|Cypselus", 40)),
        realm("rome", "罗马王国", "Roman Kingdom", "Roma", "rome", cities=["rome"],
              ruler=person("霍斯提利乌斯|Hostilius", "图卢斯|Tullus", 50)),
        realm("etruria", "伊特鲁里亚", "Etruria", "Roma", "ravenna", cities=["ravenna", "verona"]),
        realm("tarentum", "他林敦", "Taras", "Roma", "tarentum", cities=["tarentum", "naples"]),
        realm("syracuse", "叙拉古", "Syracuse", "Roma", "syracuse", cities=["syracuse"]),
        realm("carthage", "迦太基", "Carthage", "Kosher", "carthage", r=["sardinia"], cities=["carthage", "tripoli", "palermo", "lilybaeum", "cadiz"]),
        realm("scythia", "斯基泰", "Scythia", "Youmu", "gelonus", r=["pontic", "rus_s"]),
        realm("magadha", "摩揭陀", "Magadha", "India", "pataliputra", cities=["pataliputra"]),
        realm("kashi", "迦尸", "Kashi", "India", "varanasi", cities=["varanasi"]),
        realm("kosala", "憍萨罗", "Kosala", "India", "ayodhya", cities=["ayodhya"]),
        realm("kuru", "俱卢", "Kuru", "India", "delhi", cities=["delhi"]),
        realm("panchala", "般遮罗", "Panchala", "India", "kannauj", cities=["kannauj"]),
        realm("surasena", "苏罗森那", "Surasena", "India", "mathura", cities=["mathura"]),
        realm("avanti", "阿槃提", "Avanti", "India", "ujjain", cities=["ujjain"]),
        realm("gandhara", "犍陀罗", "Gandhara", "India", "peshawar", cities=["peshawar", "kabul"]),
        realm("madra", "摩陀罗", "Madra", "India", "sialkot", cities=["sialkot", "lahore"]),
        realm("kalinga", "羯陵伽", "Kalinga", "India", "tosali", cities=["tosali"]),
        realm("pandya", "潘地亚", "Pandya", "India", "madurai", cities=["madurai"]),
    ]
    relations = [
        relation("qi", "chu", "truce"),
        relation("qi", "chu", "feud"),
        relation("jin", "guo", "feud", value=60),
        relation("qin", "jin", "friend"),
        relation("qi", "lu", "friend"),
        relation("qi", "song", "friend"),
        relation("chu", "zheng", "feud"),
        relation("qi", "shanrong", "feud"),
        relation("chidi", "wey", "feud", value=50),
        relation("chidi", "xing", "feud", value=50),
        relation("chidi", "jin", "feud"),
        relation("egypt", "assyria", "feud"),
        relation("assyria", "elam", "war", goal="侵略"),
        relation("lydia", "cimmeria", "war", goal="收复"),
        relation("lydia", "egypt", "friend"),
    ]
    events = [
        death("周惠王之死", ("周惠王崩，太子郑立", "King Hui of Zhou dies and the heir Zheng succeeds"), 4, "zhou", "姬阆", ("崩", "died")),
        death("宋桓公之死", ("宋桓公薨", "Duke Huan of Song dies"), 5, "song", "子御说", ("薨", "died")),
        death("荀息之死", ("晋大夫荀息死于公室之难", "Xun Xi of Jin dies in the succession strife"), 5, "jin", "荀息", ("死难", "died in the strife")),
        death("重耳之死", ("晋公子重耳卒", "Prince Chong'er of Jin dies"), 28, "jin", "姬重耳", ("卒", "died")),
        death("申生之死", ("晋太子申生遭谗，自尽于曲沃", "Shensheng, heir of Jin, is slandered and takes his own life"), 1, "jin", "姬申生",
              ("遭谗自尽", "took his own life after being slandered")),
        death("晋献公之死", ("晋献公薨，诸公子争立", "Duke Xian of Jin dies and his sons contend for the seat"), 5, "jin", "姬诡诸",
              ("薨", "died")),
        death("管仲之死", ("齐相管仲病逝", "Guan Zhong, chief minister of Qi, dies"), 11, "qi", "管仲", ("病逝", "died of illness")),
        death("齐桓公之死", ("齐桓公薨，五公子争立", "Duke Huan of Qi dies and his five sons contend for the seat"), 13, "qi", "姜小白",
              ("薨", "died")),
    ]
    wild = {"qinling": "qin", "liupan": "quanrong", "luliang": "chidi", "taihang": "chidi", "yanshan": "shanrong", "yinshan": "xianyun",
            "dabie": "chu", "daba": "ba", "min_shan": "shu", "qilian": "yuezhi", "gobi": "xunyu", "khangai": "xunyu",
            "hunshandake": "shanrong", "dzungarian_alatau": "saka", "zagros": "elam", "alborz": "media", "armenian_highlands": "urartu",
            "sinai": "egypt", "eastern_desert": "egypt", "libyan_desert": "egypt", "qattara": "egypt", "butana": "kush", "bayuda": "kush",
            "yemen_highlands": "saba", "apennines": "rome"}
    return dict(
        id="spring_autumn", year=-656, order=0, zh="春秋", en="Spring and Autumn",
        dzh="前656年，周惠王二十一年。王室东迁已百余年，只守洛邑一隅。齐桓公以管仲为相，九合诸侯，是年率八国之师伐楚，盟于召陵；"
            "楚成王已称王，北望中原。晋献公宠骊姬，太子申生危在旦夕，公子重耳、夷吾将出奔；秦穆公初立，西陲渐强。"
            "西方亚述王阿淑尔巴尼拔威震两河，埃及普萨美提克复国，吕底亚、米底方兴。",
        den="656 BC, the 21st year of King Hui of Zhou. The court has sat in Luoyi for over a century and rules little beyond it. Duke Huan of Qi, "
            "with Guan Zhong as minister, leads eight states against Chu and swears the covenant of Shaoling; King Cheng of Chu already styles "
            "himself king. In Jin the favourite Lady Li threatens the heir Shensheng, and the princes Chong'er and Yiwu will soon flee; "
            "Duke Mu has just come to the seat of Qin. In the west Ashurbanipal of Assyria is at his height, Psamtik has freed Egypt, "
            "and Lydia and Media are rising.",
        inst=INST_SPRING, east=east, west=west, relations=relations, wild=wild, events=events,
        ranks={"luoyang": 1, "linzi": 1, "jiangling": 1, "linfen": 2, "baoji": 2, "xian": 3, "qufu": 2, "shangqiu": 2, "xinzheng": 2,
               "mosul": 1, "ctesiphon": 1, "chen": 3})


def merged_alts(data):
    """新旧称 = 我给的早期旧称 + 原来晚于它们的旧称；反复跑结果不变。"""
    by_id = {city["id"]: city for city in data["cities"]}
    out = {}
    for cid, early in EARLY_ALT.items():
        last = max(int(entry.split("|")[0]) for entry in early)
        late = ["|".join(entry.split("|")[:3]) for entry in by_id[cid].get("alt", []) if int(entry.split("|")[0]) > last]
        out[cid] = early + late
    return out


def build(root, base_era, data, spec):
    year = spec["year"]
    active = {c["id"] for c in data["cities"] if c.get("from", -99999) <= year <= c.get("to", 99999)}
    era = copy.deepcopy(base_era)
    era.update(id=spec["id"], year=year, focus="east", order=spec["order"], zh=spec["zh"], en=spec["en"], dzh=spec["dzh"], den=spec["den"])
    for key in ("tw", "dtw"):
        era.pop(key, None)
    # 华夏只到青铜；近东、希腊、天竺已用铁；纸、教会法、特许市镇都还没有
    era["tech"] = {"*": 3, "Japan": 1, "Bantu": 2, "Swahili": 2, "Manzhou": 2, "Xizang": 2}
    iron = ["Persepolis", "Egypt", "Kosher", "Roma", "India"] + (["Youmu"] if year > -700 else [])
    era["techExtra"] = {culture: ["ironworking"] for culture in iron}
    era["techSkip"] = {"*": ["paper", "canon_law", "charter_towns"]}
    era["inst"] = dict(era["inst"], Huaxia=spec["inst"], Roma=["western_classical_city_republic"], Kosher=["western_classical_city_republic"])
    era["culture"] = {"hispania_s": "Kosher", "sicily": "Kosher", "syria": "Kosher"}
    era["walls"], era["passes"], era["silk"] = [], [], []
    keep = [copy.deepcopy(p) for p in base_era["polities"] if p["id"] not in DROP]
    for p in keep:
        for key in ("seats", "tw", "divisions", "kin", "famous", "ruler", "dynasty"):
            p.pop(key, None)
        if p["id"] == "joseon":
            p["cities"] = ["liaoyang"]
        if p["id"] == "dian":
            p["cities"] = ["dali", "guiyang"]
    polities = spec["east"] + frontier(year) + keep + spec["west"]
    ids = [p["id"] for p in polities]
    dup = {i for i in ids if ids.count(i) > 1}
    if dup:
        raise SystemExit("国 id 重复：%s" % sorted(dup))
    for p in polities:
        missing = [cid for cid in [p["cap"]] + p.get("cities", []) if cid not in active]
        if missing:
            raise SystemExit("%s %s：%d 年没有这些城 %s" % (spec["id"], p["id"], year, missing))
    era["polities"] = polities
    era["relations"] = spec["relations"]
    era["events"] = spec["events"]
    era["ranks"] = {cid: rank for cid, rank in spec["ranks"].items() if cid in active}
    era["wilderness"] = {unit: owner for unit, owner in spec["wild"].items() if owner in ids}
    era.pop("wilderness_regions", None)
    import check_eras  # noqa: E402
    import wilderness_administration_source as wild_admin  # noqa: E402
    wild_admin.YEARS[spec["id"]] = year
    era["wilderness_regions"] = wild_admin.defaults(check_eras.load(root)[0], era)
    write_era(root, era)
    print(spec["id"], year, len(polities), "国", len(era["events"]), "件事")


def main():
    root = sys.argv[1]
    data = update_cities(root, NEW_CITIES, {})
    data = update_cities(root, NEW_CITIES, merged_alts(data))
    base_era = load_era(root, "warring_states")
    for spec in (western_zhou(), spring_autumn()):
        build(root, base_era, data, spec)


if __name__ == "__main__":
    main()
