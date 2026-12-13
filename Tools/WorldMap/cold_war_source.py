"""冷战(1950 年春)：以 eras/sino_japanese.json(1937)的法理、制度、地区文化为底，列国整份重写，写成 eras/cold_war.json。

开局：
  · 两大阵营(era.blocs，见 WorldOrderSystem.SeedScenario)：英国为首的自由阵营，苏联为首的社会主义阵营，
    紧张 60(era.cold_war)；万国公会已立(era.league)。美洲不在图上，盟主由图上的英国担任；
  · 分治：中华人民共和国与台湾、海南的中华民国还在打；朝鲜南北各自建国；东西德；越南民主共和国抗法；
  · 独立浪潮：印度、巴基斯坦、缅甸、锡兰、印尼、菲律宾、以色列、叙利亚、约旦一线已独立，
    非洲、马来亚、印度支那还是殖民地——年份过了 1945 又有公会，去殖民浪潮开局一两年内就起(见 DecolonizationSystem)；
  · 不结盟：印度、印尼、埃及、南斯拉夫、瑞典、瑞士一线不写进 blocs。
事件：抗美援朝前后的朝鲜战争与停战、和平解放西藏、奠边府与日内瓦、华约、苏伊士、匈牙利、柏林墙一线，只在局面对得上时才出。

用法：python -I -X utf8 cold_war_source.py <模组目录>，之后跑 check_eras.py、check_scenario.py。
"""
import copy
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from preset_tools import T, active_ids, death, event, famous, load_era, person, polity, rel_step, relation, update_cities, write_era  # noqa: E402
from sino_japanese_source import INST, PARTY_IDEAS, M, alive, at_war, before, cede, claim_regions, holds, move, rename  # noqa: E402

ID, YEAR = "cold_war", 1950

# 1937 剧本写的是 1945、1953 年为止的旧称，1950 年照查；这里只补 1950 前后改名的
PRC_REGIONS = ["guanzhong", "longxi", "hexi", "guasha", "hanzhong", "bashu", "ba", "nanzhong", "nanzhao", "yelang", "hedong", "dai",
               "henan", "daliang", "suiyang", "hebei", "zhongshan", "youyan", "liaodong", "liaoxi", "qilu", "zoulu", "huaisi", "huainan",
               "jingchu", "wan", "ezhou", "xiang", "jiangdong", "kuaiji", "jiangxi", "minyue", "lingnan", "guangxi", "yongzhou",
               "hetao", "monan", "qinghai", "xiyu", "dzungaria"]
MANCHURIA = ["fuyu", "hetuala", "ninguta", "harbin", "qiqihar", "jilin", "heihe", "hailar"]


def leader(text, age, **extra):
    return person("", text, age, **extra)


def minister(text, age, rank, post):
    return famous("", text, age, "minister", rank, post)


def general(text, age, rank=1, post="general"):
    return famous("", text, age, "general", rank, post)


def republic(id_, zh, en, culture, cap, ideology, party, ruler, one=False, parties=None, title=("总统", "President"), **extra):
    return polity(id_, zh, en, culture, cap, title=T(*title), emp=True, modern=M("republic", ideology, party, one, parties), ruler=ruler, **extra)


def crown(id_, zh, en, culture, cap, ideology, party, ruler, parties=None, title=("国王", "King"), **extra):
    return polity(id_, zh, en, culture, cap, title=T(*title), emp=True, modern=M("constitutional", ideology, party, parties=parties), ruler=ruler, **extra)


COMMUNIST = "Communism"

EAST = [
    republic("prc", "中华人民共和国", "People's Republic of China", "China", "beijing", COMMUNIST, ("中国共产党", "Communist Party of China"),
             person("毛|Mao", "泽东|Zedong", 56), one=True, title=("主席", "Chairman"), r=PRC_REGIONS, cities=MANCHURIA,
             kin=[person("毛|Mao", "岸英|Anying", 27, rel="son")],
             famous=[famous("周|Zhou", "恩来|Enlai", 52, "minister", 2, "chief"), famous("刘|Liu", "少奇|Shaoqi", 51, "minister", 1, "core"),
                     famous("陈|Chen", "云|Yun", 44, "minister", 1, "core"), famous("邓|Deng", "小平|Xiaoping", 45, "minister", 1, "chongqing"),
                     famous("高|Gao", "岗|Gang", 44, "minister", 0, "shenyang"), famous("朱|Zhu", "德|De", 63, "general", 1, "general"),
                     famous("彭|Peng", "德怀|Dehuai", 51, "general", 2, "general"), famous("林|Lin", "彪|Biao", 42, "general", 2, "general"),
                     famous("刘|Liu", "伯承|Bocheng", 57, "general", 1, "general"), famous("陈|Chen", "毅|Yi", 48, "general", 1, "shanghai"),
                     famous("贺|He", "龙|Long", 53, "general", 0, "general"), famous("粟|Su", "裕|Yu", 42, "general", 2, "general")]),
    republic("roc", "中华民国", "Republic of China", "China", "keelung", "Centrism", ("中国国民党", "Kuomintang"),
             person("蒋|Chiang", "中正|Chung-cheng", 62), one=True, r=["taiwan", "qiongya"],
             kin=[person("宋|Soong", "美龄|Mei-ling", 52, rel="wife"), person("蒋|Chiang", "经国|Ching-kuo", 40, rel="son", heir=True),
                  person("蒋|Chiang", "纬国|Wei-kuo", 33, rel="son")],
             famous=[famous("陈|Chen", "诚|Cheng", 52, "minister", 1, "chief"), famous("孙|Sun", "立人|Liren", 49, "general", 1, "general"),
                     famous("薛|Xue", "岳|Yue", 53, "general", 1, "general")]),
    polity("tibet", "西藏噶厦政府", "Kashag Government of Tibet", "Xizang", "lhasa", r=["tibet"], ruler=leader("达扎仁波切|Taktra Rinpoche", 76)),
    republic("dprk", "朝鲜民主主义人民共和国", "Democratic People's Republic of Korea", "Huaxia", "pyongyang", COMMUNIST,
             ("朝鲜劳动党", "Workers' Party of Korea"), person("金|Kim", "日成|Il-sung", 37), one=True, title=("首相", "Premier"), r=["korea_n"],
             abbr=T("朝", "North Korean"), kin=[person("金|Kim", "正日|Jong-il", 8, rel="son", heir=True)],
             famous=[famous("朴|Pak", "宪永|Hon-yong", 49, "minister", 1, "core"), famous("崔|Choe", "庸健|Yong-gon", 49, "general", 1, "general")]),
    republic("rok", "大韩民国", "Republic of Korea", "Huaxia", "hanseong", "Conservatism", ("自由党", "Liberal Party"),
             person("李|Rhee", "承晚|Syngman", 75), r=["korea_s"], abbr=T("韩", "Korean"),
             famous=[famous("金|Kim", "性洙|Seong-su", 58, "minister", 1, "core"), famous("白|Paik", "善烨|Sun-yup", 29, "general", 1, "general")]),
    crown("japan", "日本国", "Japan", "Japan", "edo", "Conservatism", ("自由党", "Liberal Party"), leader("裕仁|Hirohito", 48), abbr=T("日", "Japanese"),
          r=["japan_kyushu", "japan_kinai", "japan_kanto", "japan_tohoku", "ryukyu"], title=("天皇", "Emperor"), era_name="昭和|Showa", era_year=25,
          old_capital="kyoto", parties=[("SocialDemocracy", "日本社会党", "Japan Socialist Party", ""),
                                        ("ConservativeLiberalism", "国民民主党", "National Democratic Party", "")],
          kin=[leader("良子|Nagako", 46, rel="wife"), leader("明仁|Akihito", 16, rel="son", heir=True, mo=0)],
          famous=[famous("吉田|Yoshida", "茂|Shigeru", 71, "minister", 2, "pm"), famous("鸠山|Hatoyama", "一郎|Ichiro", 67, "minister", 1, "core"),
                  famous("池田|Ikeda", "勇人|Hayato", 50, "minister", 1, "core")]),
    republic("ussr", "苏维埃社会主义共和国联盟", "Union of Soviet Socialist Republics", "Slavonic", "moscow", COMMUNIST,
             ("苏联共产党", "Communist Party of the Soviet Union"), leader("斯大林|Joseph Stalin", 71), one=True, title=("总书记", "General Secretary"),
             abbr=T("苏", "Soviet"), r=["rus_n", "rus_c", "rus_s", "pontic", "crimea", "volga", "siberia", "kazakh", "sogdiana", "ferghana",
                                       "khwarazm", "caucasus"],
             cities=["artaxata", "termez", "merv", "yaksa", "vladivostok", "khabarovsk", "vilnius"],
             famous=[minister("马林科夫|Georgy Malenkov", 48, 1, "chief"), minister("莫洛托夫|Vyacheslav Molotov", 60, 1, "core"),
                     minister("贝利亚|Lavrentiy Beria", 51, 0, "core"), minister("赫鲁晓夫|Nikita Khrushchev", 56, 2, "moscow"),
                     minister("库尔恰托夫|Igor Kurchatov", 47, 1, "div"), minister("科罗廖夫|Sergei Korolev", 43, 2, "none"),
                     general("朱可夫|Georgy Zhukov", 53, 2), general("华西列夫斯基|Aleksandr Vasilevsky", 54, 1),
                     general("科涅夫|Ivan Konev", 52, 1)]),
    republic("mpr", "蒙古人民共和国", "Mongolian People's Republic", "Youmu", "tuul", COMMUNIST,
             ("蒙古人民革命党", "Mongolian People's Revolutionary Party"), leader("乔巴山|Khorloogiin Choibalsan", 55), one=True,
             title=("元帅", "Marshal"), r=["mobei"], famous=[minister("泽登巴尔|Yumjaagiin Tsedenbal", 33, 1, "core")]),
    republic("drv", "越南民主共和国", "Democratic Republic of Vietnam", "India", "hue", COMMUNIST, ("越南劳动党", "Workers' Party of Vietnam"),
             person("胡|Ho", "志明|Chi Minh", 60), one=True, title=("主席", "President"), cities=["hue"], abbr=T("越", "Vietnamese"),
             famous=[famous("武|Vo", "元甲|Nguyen Giap", 38, "general", 2, "general"), famous("范|Pham", "文同|Van Dong", 44, "minister", 1, "chief")]),
]

SOUTH_ASIA = [
    crown("thailand", "泰王国", "Kingdom of Thailand", "India", "nakhon_pathom", "Conservatism", ("正义党", "Seri Manangkhasila"),
          leader("普密蓬·阿杜德|Bhumibol Adulyadej", 22), abbr=T("泰", "Thai"),
          cities=["nakhon_pathom", "lavo", "haripunjaya", "ayutthaya", "chiangmai", "patani", "tambralinga"],
          famous=[minister("銮披汶|Plaek Phibunsongkhram", 52, 1, "pm")]),
    republic("philippines", "菲律宾共和国", "Republic of the Philippines", "Frankish", "manila", "ConservativeLiberalism", ("自由党", "Liberal Party"),
             leader("埃尔皮迪奥·基里诺|Elpidio Quirino", 59), r=["luzon"], famous=[minister("拉蒙·麦格赛赛|Ramon Magsaysay", 42, 1, "core")]),
    republic("indonesia", "印度尼西亚共和国", "Republic of Indonesia", "India", "batavia", "SocialDemocracy", ("印尼民族党", "Indonesian National Party"),
             leader("苏加诺|Sukarno", 48), r=["java", "sumatra"], parties=[("Communism", "印尼共产党", "Communist Party of Indonesia", "")],
             famous=[minister("穆罕默德·哈达|Mohammad Hatta", 47, 1, "chief")]),
    republic("india", "印度共和国", "Republic of India", "India", "delhi", "SocialDemocracy", ("印度国民大会党", "Indian National Congress"),
             leader("贾瓦哈拉尔·尼赫鲁|Jawaharlal Nehru", 60), title=("总理", "Prime Minister"),
             r=["hindustan", "magadha", "gujarat", "malwa", "deccan", "kalinga", "tamil"], cities=["calcutta", "srinagar"],
             kin=[leader("英迪拉·甘地|Indira Gandhi", 32, rel="daughter", heir=True)],
             famous=[minister("瓦拉巴伊·帕特尔|Vallabhbhai Patel", 74, 1, "core"), minister("安贝德卡尔|B. R. Ambedkar", 58, 1, "div")]),
    republic("pakistan", "巴基斯坦自治领", "Dominion of Pakistan", "India", "debal", "Conservatism", ("穆斯林联盟", "Muslim League"),
             leader("利雅卡特·阿里汗|Liaquat Ali Khan", 54), title=("总理", "Prime Minister"), r=["sindh"],
             cities=["lahore", "sialkot", "peshawar", "dhaka", "vikrampur"], famous=[general("阿尤布·汗|Ayub Khan", 42, 1)]),
    republic("burma", "缅甸联邦", "Union of Burma", "India", "rangoon", "SocialDemocracy", ("反法西斯人民自由同盟", "AFPFL"),
             leader("吴努|U Nu", 42), title=("总理", "Prime Minister"), r=["burma"], famous=[general("奈温|Ne Win", 39, 1)]),
    republic("ceylon", "锡兰自治领", "Dominion of Ceylon", "India", "colombo", "Conservatism", ("统一国民党", "United National Party"),
             leader("森纳那亚克|D. S. Senanayake", 65), title=("总理", "Prime Minister"), r=["lanka"]),
    polity("afghanistan", "阿富汗王国", "Kingdom of Afghanistan", "Persepolis", "kabul", r=["arachosia"], cities=["herat", "balkh"],
           modern=M("monarchy"), ruler=leader("查希尔·沙|Mohammed Zahir Shah", 35)),
]

MIDEAST = [
    crown("iran", "伊朗帝国", "Imperial State of Iran", "Persepolis", "rayy", "Conservatism", ("民主党", "Democrat Party"),
          leader("穆罕默德·礼萨·巴列维|Mohammad Reza Pahlavi", 30), title=("沙阿", "Shah"), r=["persis", "media"], cities=["nishapur", "susa"],
          famous=[minister("穆罕默德·摩萨台|Mohammad Mosaddegh", 67, 1, "core")]),
    republic("turkey", "土耳其共和国", "Republic of Turkey", "Arab", "ancyra", "Conservatism", ("民主党", "Democrat Party"),
             leader("杰拉勒·拜亚尔|Celâl Bayar", 66), r=["asia_minor", "cappadocia"], cities=["byzantium", "adrianople", "erzurum", "edessa", "nisibis", "antioch"],
             parties=[("SocialDemocracy", "共和人民党", "Republican People's Party", "伊斯梅特·伊诺努")],
             famous=[minister("阿德南·曼德列斯|Adnan Menderes", 51, 1, "pm")]),
    polity("iraq", "伊拉克王国", "Kingdom of Iraq", "Arab", "ctesiphon", cities=["ctesiphon", "basra", "mosul", "kufa"], modern=M("monarchy"),
           ruler=leader("费萨尔二世|Faisal II", 14), famous=[minister("努里·赛义德|Nuri al-Said", 61, 1, "chief")]),
    republic("syria", "叙利亚共和国", "Syrian Republic", "Arab", "damascus", "Socialism", ("人民党", "People's Party"),
             leader("哈希姆·阿塔西|Hashim al-Atassi", 75), cities=["damascus", "aleppo"]),
    republic("lebanon", "黎巴嫩共和国", "Lebanese Republic", "Arab", "tripoli_lb", "Centrism", ("宪政集团", "Constitutional Bloc"),
             leader("贝沙拉·扈里|Bechara El Khoury", 59), cities=["tripoli_lb", "tyre"]),
    republic("israel", "以色列国", "State of Israel", "Kosher", "jerusalem", "SocialDemocracy", ("马帕伊", "Mapai"),
             leader("戴维·本-古里安|David Ben-Gurion", 63), title=("总理", "Prime Minister"), cities=["jerusalem", "acre"],
             famous=[minister("果尔达·梅厄|Golda Meir", 51, 1, "core"), general("摩西·达扬|Moshe Dayan", 34, 2)]),
    polity("saudi", "沙特阿拉伯王国", "Kingdom of Saudi Arabia", "Arab", "riyadh", cities=["riyadh", "mecca", "medina"], modern=M("monarchy"),
           ruler=leader("阿卜杜勒-阿齐兹·伊本·沙特|Ibn Saud", 74)),
    polity("yemen", "也门王国", "Kingdom of Yemen", "Arab", "sanaa", cities=["sanaa"], modern=M("monarchy"), ruler=leader("艾哈迈德|Imam Ahmad", 58)),
    polity("oman", "马斯喀特和阿曼苏丹国", "Sultanate of Muscat and Oman", "Arab", "muscat", cities=["muscat", "sohar"], modern=M("monarchy"),
           ruler=leader("赛义德·本·泰穆尔|Said bin Taimur", 39)),
    polity("egypt", "埃及王国", "Kingdom of Egypt", "Egypt", "cairo", r=["egypt"], modern=M("monarchy"), ruler=leader("法鲁克|Farouk", 30),
           famous=[general("穆罕默德·纳吉布|Mohamed Naguib", 48, 1), general("纳赛尔|Gamal Abdel Nasser", 32, 2)]),
    polity("ethiopia", "埃塞俄比亚帝国", "Ethiopian Empire", "Egypt", "addis_ababa", r=["aksum"], modern=M("monarchy"),
           ruler=leader("海尔·塞拉西|Haile Selassie", 57),
           kin=[leader("门嫩|Menen Asfaw", 58, rel="wife"), leader("阿斯法·沃森|Asfaw Wossen", 33, rel="son", heir=True, mo=0)]),
]


def colony(id_, zh, en, culture, cap, of, place, **extra):
    return polity(id_, zh, en, culture, cap, colony_of=of, place=T(*place), **extra)


COLONIES = [
    colony("malaya", "英属马来亚", "British Malaya", "India", "singapore", "uk", ("马来亚", "Malaya"), cities=["singapore", "malacca", "kedah"]),
    colony("hongkong", "英属香港", "British Hong Kong", "China", "hongkong", "uk", ("香港", "Hong Kong"), cities=["hongkong"]),
    colony("aden", "英属亚丁", "British Aden", "Arab", "aden", "uk", ("亚丁", "Aden"), cities=["aden"]),
    colony("cyprus", "英属塞浦路斯", "British Cyprus", "Roma", "cyprus", "uk", ("塞浦路斯", "Cyprus"), cities=["cyprus"]),
    colony("sudan", "英属苏丹", "Anglo-Egyptian Sudan", "Egypt", "khartoum", "uk", ("苏丹", "Sudan"), r=["nubia"]),
    colony("british_east_africa", "英属东非", "British East Africa", "Swahili", "mombasa", "uk", ("东非", "East Africa"),
           cities=["mombasa", "malindi", "kilwa", "zanzibar", "pate", "mubende", "buddo"]),
    colony("nigeria", "英属尼日利亚", "British Nigeria", "Bantu", "lagos", "uk", ("尼日利亚", "Nigeria"), r=["hausa", "kanem", "benin"],
           cities=["lagos", "ile_ife"]),
    colony("rhodesia", "英属南罗得西亚", "Southern Rhodesia", "Bantu", "mutapa", "uk", ("南罗得西亚", "Southern Rhodesia"), r=["zimbabwe"]),
    colony("south_africa", "南非联邦", "Union of South Africa", "Frankish", "johannesburg", "uk", ("南非", "South Africa"), r=["nguni"],
           dependency="dominion", ruler=leader("丹尼尔·马兰|D. F. Malan", 75)),
    colony("libya", "英属利比亚", "British-administered Libya", "Arab", "tripoli", "uk", ("利比亚", "Libya"), r=["cyrenaica"], cities=["tripoli"],
           dependency="mandate"),
    colony("indochina", "法属印度支那", "French Indochina", "India", "saigon", "france", ("印度支那", "Indochina"), r=["khmer"],
           cities=["hanoi", "champa", "vientiane"], ruler=leader("保大|Bao Dai", 36),
           famous=[general("德拉特|Jean de Lattre de Tassigny", 61, 1)]),
    colony("algeria", "法属阿尔及利亚", "French Algeria", "Arab", "algiers", "france", ("阿尔及利亚", "Algeria"), r=["numidia"], cities=["tlemcen"]),
    colony("tunisia", "法属突尼斯", "French Tunisia", "Arab", "carthage", "france", ("突尼斯", "Tunisia"), cities=["carthage", "kairouan"],
           dependency="protectorate"),
    colony("morocco", "法属摩洛哥", "French Morocco", "Arab", "fez", "france", ("摩洛哥", "Morocco"), cities=["fez", "marrakesh"],
           dependency="protectorate", ruler=leader("穆罕默德五世|Mohammed V", 40)),
    colony("french_west_africa", "法属西非", "French West Africa", "Swahili", "timbuktu", "france", ("西非", "West Africa"), r=["sahel"],
           cities=["allada"]),
    colony("french_equatorial_africa", "法属赤道非洲", "French Equatorial Africa", "Bantu", "loango", "france", ("赤道非洲", "Equatorial Africa"),
           cities=["loango"]),
    colony("belgian_congo", "比属刚果", "Belgian Congo", "Bantu", "leopoldville", "belgium", ("刚果", "Congo"), r=["luba", "lunda"],
           cities=["leopoldville", "gasabo"]),
    colony("angola", "葡属安哥拉", "Portuguese Angola", "Bantu", "luanda", "portugal", ("安哥拉", "Angola"), r=["ndongo"],
           cities=["mbanza_kongo", "soyo"]),
    colony("mozambique", "葡属莫桑比克", "Portuguese Mozambique", "Bantu", "sofala", "portugal", ("莫桑比克", "Mozambique"), cities=["sofala"]),
    colony("macau", "葡属澳门", "Portuguese Macau", "China", "macau", "portugal", ("澳门", "Macau"), cities=["macau"]),
    colony("goa", "葡属印度", "Portuguese India", "India", "goa", "portugal", ("印度", "India"), cities=["goa"]),
    colony("somalia", "意属索马里", "Trust Territory of Somaliland", "Egypt", "mogadishu", "italy", ("索马里", "Somalia"), cities=["mogadishu"],
           dependency="mandate"),
]

EUROPE = [
    crown("uk", "大不列颠联合王国", "United Kingdom", "Frankish", "london", "SocialDemocracy", ("工党", "Labour Party"), leader("乔治六世|George VI", 54),
          abbr=T("英", "British"), r=["britain_s", "britain_n"],
          parties=[("Conservatism", "保守党", "Conservative Party", "温斯顿·丘吉尔"), ("SocialLiberalism", "自由党", "Liberal Party", "")],
          kin=[leader("伊丽莎白·鲍斯-莱昂|Elizabeth Bowes-Lyon", 49, rel="wife"),
               leader("伊丽莎白|Princess Elizabeth", 24, rel="daughter", heir=True, mo=0)],
          famous=[minister("克莱门特·艾德礼|Clement Attlee", 67, 2, "pm"), minister("欧内斯特·贝文|Ernest Bevin", 69, 1, "core"),
                  minister("温斯顿·丘吉尔|Winston Churchill", 75, 2, "none"), general("伯纳德·蒙哥马利|Bernard Montgomery", 62, 1),
                  general("路易斯·蒙巴顿|Louis Mountbatten", 49, 1)]),
    republic("ireland", "爱尔兰共和国", "Republic of Ireland", "Frankish", "dublin", "Centrism", ("统一党", "Fine Gael"),
             leader("约翰·科斯特洛|John A. Costello", 58), title=("总理", "Taoiseach"), r=["ireland"]),
    republic("france", "法兰西共和国", "French Republic", "Frankish", "paris", "SocialDemocracy", ("工人国际法国支部", "SFIO"),
             leader("樊尚·奥里奥尔|Vincent Auriol", 65), abbr=T("法", "French"), r=["gaul_n", "gaul_s"], cities=["strasbourg"],
             parties=[("Communism", "法国共产党", "French Communist Party", "莫里斯·多列士"),
                      ("ReligiousDemocracy", "人民共和运动", "Popular Republican Movement", ""),
                      ("Conservatism", "法兰西人民联盟", "Rally of the French People", "夏尔·戴高乐")],
             famous=[minister("罗贝尔·舒曼|Robert Schuman", 63, 1, "core"), minister("乔治·皮杜尔|Georges Bidault", 50, 1, "pm"),
                     minister("让·莫内|Jean Monnet", 61, 1, "div"), general("夏尔·戴高乐|Charles de Gaulle", 59, 2, "none")]),
    crown("netherlands", "荷兰王国", "Kingdom of the Netherlands", "Germanic", "amsterdam", "SocialDemocracy", ("工党", "Labour Party"),
          leader("朱丽安娜|Juliana", 40, sex="f"), title=("女王", "Queen"), abbr=T("荷", "Dutch"), cities=["amsterdam"],
          kin=[leader("贝娅特丽克丝|Beatrix", 12, rel="daughter", heir=True)], famous=[minister("威廉·德雷斯|Willem Drees", 63, 1, "pm")]),
    crown("belgium", "比利时王国", "Kingdom of Belgium", "Frankish", "brussels", "ReligiousDemocracy", ("基督教社会党", "Christian Social Party"),
          leader("利奥波德三世|Leopold III", 48), abbr=T("比", "Belgian"), cities=["brussels"],
          kin=[leader("博杜安|Baudouin", 19, rel="son", heir=True)], famous=[minister("保罗-亨利·斯巴克|Paul-Henri Spaak", 51, 1, "pm")]),
    republic("west_germany", "德意志联邦共和国", "Federal Republic of Germany", "Germanic", "cologne", "ConservativeLiberalism",
             ("基督教民主联盟", "Christian Democratic Union"), leader("康拉德·阿登纳|Konrad Adenauer", 74), title=("总理", "Chancellor"),
             abbr=T("德", "German"), cities=["cologne", "trier", "mainz", "aachen", "regensburg", "augsburg", "munich", "hamburg", "paderborn", "lubeck"],
             parties=[("SocialDemocracy", "社会民主党", "Social Democratic Party", "库尔特·舒马赫")],
             famous=[minister("路德维希·艾哈德|Ludwig Erhard", 53, 2, "core"), general("汉斯·斯派达尔|Hans Speidel", 52, 0)]),
    republic("east_germany", "德意志民主共和国", "German Democratic Republic", "Germanic", "berlin", COMMUNIST,
             ("德国统一社会党", "Socialist Unity Party"), leader("瓦尔特·乌布利希|Walter Ulbricht", 56), one=True, title=("总书记", "General Secretary"),
             abbr=T("东德", "East German"), cities=["berlin", "magdeburg", "erfurt", "dresden"],
             famous=[minister("威廉·皮克|Wilhelm Pieck", 74, 1, "chief"), minister("奥托·格罗提渥|Otto Grotewohl", 55, 0, "core")]),
    republic("austria", "奥地利共和国", "Republic of Austria", "Germanic", "vindobona", "ConservativeLiberalism", ("奥地利人民党", "Austrian People's Party"),
             leader("利奥波德·菲格尔|Leopold Figl", 47), title=("总理", "Chancellor"), cities=["vindobona", "salzburg"]),
    republic("czechoslovakia", "捷克斯洛伐克共和国", "Czechoslovak Republic", "Slavonic", "prague", COMMUNIST,
             ("捷克斯洛伐克共产党", "Communist Party of Czechoslovakia"), leader("克莱门特·哥特瓦尔德|Klement Gottwald", 53), one=True,
             r=["bohemia"], cities=["pozsony"]),
    republic("poland", "波兰共和国", "Republic of Poland", "Slavonic", "warsaw", COMMUNIST, ("波兰统一工人党", "Polish United Workers' Party"),
             leader("博莱斯瓦夫·贝鲁特|Bolesław Bierut", 57), one=True,
             cities=["warsaw", "krakow", "gniezno", "poznan", "kalisz", "wroclaw", "danzig"],
             famous=[minister("瓦迪斯瓦夫·哥穆尔卡|Władysław Gomułka", 45, 1, "none"), general("罗科索夫斯基|Konstantin Rokossovsky", 53, 1)]),
    republic("hungary", "匈牙利人民共和国", "Hungarian People's Republic", "Germanic", "aquincum", COMMUNIST,
             ("匈牙利劳动人民党", "Hungarian Working People's Party"), leader("拉科西·马加什|Mátyás Rákosi", 58), one=True,
             title=("总书记", "General Secretary"), cities=["aquincum", "esztergom"],
             famous=[minister("纳吉·伊姆雷|Imre Nagy", 53, 1, "core"), minister("卡达尔·亚诺什|János Kádár", 37, 0, "div")]),
    republic("romania", "罗马尼亚人民共和国", "Romanian People's Republic", "Roma", "bucharest", COMMUNIST, ("罗马尼亚工人党", "Romanian Workers' Party"),
             leader("格奥尔基-德治|Gheorghe Gheorghiu-Dej", 48), one=True, title=("总书记", "General Secretary"), r=["dacia"], cities=["durostorum"]),
    republic("bulgaria", "保加利亚人民共和国", "People's Republic of Bulgaria", "Slavonic", "serdica", COMMUNIST,
             ("保加利亚共产党", "Bulgarian Communist Party"), leader("维尔科·契尔文科夫|Valko Chervenkov", 49), one=True,
             title=("总书记", "General Secretary"), cities=["serdica", "tarnovo", "philippopolis"]),
    republic("yugoslavia", "南斯拉夫联邦人民共和国", "Federal People's Republic of Yugoslavia", "Slavonic", "singidunum", "Socialism",
             ("南斯拉夫共产党", "Communist Party of Yugoslavia"), leader("铁托|Josip Broz Tito", 57), one=True, title=("元帅", "Marshal"),
             cities=["singidunum", "salona"], famous=[minister("爱德华·卡德尔|Edvard Kardelj", 40, 1, "core")]),
    republic("albania", "阿尔巴尼亚人民共和国", "People's Republic of Albania", "Roma", "dyrrhachium", COMMUNIST,
             ("阿尔巴尼亚劳动党", "Party of Labour of Albania"), leader("恩维尔·霍查|Enver Hoxha", 41), one=True, title=("第一书记", "First Secretary"),
             cities=["dyrrhachium"]),
    crown("greece", "希腊王国", "Kingdom of Greece", "Roma", "athens", "Centrism", ("自由党", "Liberal Party"), leader("保罗一世|Paul", 48),
          r=["greece", "macedonia"], cities=["rhodes"], kin=[leader("康斯坦丁|Constantine", 9, rel="son", heir=True)],
          famous=[general("亚历山德罗斯·帕帕戈斯|Alexandros Papagos", 66, 1)]),
    republic("italy", "意大利共和国", "Italian Republic", "Roma", "rome", "ConservativeLiberalism", ("天主教民主党", "Christian Democracy"),
             leader("路易吉·伊诺第|Luigi Einaudi", 75), abbr=T("意", "Italian"), r=["italy_n", "italy_c", "italy_s", "sicily", "sardinia"],
             parties=[("Communism", "意大利共产党", "Italian Communist Party", "帕尔米罗·陶里亚蒂"),
                      ("SocialDemocracy", "意大利社会党", "Italian Socialist Party", "")],
             famous=[minister("阿尔契德·加斯贝利|Alcide De Gasperi", 68, 2, "pm")]),
    republic("spain", "西班牙国", "Spanish State", "Frankish", "madrid", "Fascism", ("长枪党", "FET y de las JONS"),
             leader("弗朗西斯科·佛朗哥|Francisco Franco", 57), one=True, title=("大元帅", "Generalissimo"), abbr=T("西", "Spanish"),
             cities=["valencia", "barcelona", "tarragona", "cartagena", "burgos", "seville", "cordoba", "cadiz", "toledo", "merida",
                     "saragossa", "leon", "oviedo", "pamplona", "tingis"]),
    republic("portugal", "葡萄牙共和国", "Portuguese Republic", "Frankish", "lisbon", "Authoritarianism", ("国民联盟", "National Union"),
             leader("安东尼奥·萨拉查|António de Oliveira Salazar", 61), one=True, title=("总理", "Prime Minister"), abbr=T("葡", "Portuguese"),
             cities=["lisbon", "porto", "coimbra"]),
    crown("denmark", "丹麦王国", "Kingdom of Denmark", "Viking", "copenhagen", "SocialDemocracy", ("社会民主党", "Social Democrats"),
          leader("弗雷德里克九世|Frederik IX", 51), cities=["copenhagen", "roskilde", "ribe"]),
    crown("norway", "挪威王国", "Kingdom of Norway", "Viking", "oslo", "SocialDemocracy", ("工党", "Labour Party"), leader("哈康七世|Haakon VII", 77),
          r=["norway"], famous=[minister("埃纳尔·基哈德森|Einar Gerhardsen", 53, 1, "pm")]),
    crown("sweden", "瑞典王国", "Kingdom of Sweden", "Viking", "stockholm", "SocialDemocracy", ("社会民主工人党", "Social Democratic Party"),
          leader("古斯塔夫五世|Gustaf V", 91), cities=["stockholm", "uppsala", "sigtuna", "lund"],
          famous=[minister("塔格·埃兰德|Tage Erlander", 48, 1, "pm")]),
    republic("finland", "芬兰共和国", "Republic of Finland", "Viking", "turku", "ConservativeLiberalism", ("民族联合党", "National Coalition Party"),
             leader("尤霍·巴锡基维|Juho Kusti Paasikivi", 79), cities=["turku"]),
]

BLOCS = [
    # 盟主写在头一个；选只有半幅的地图时按次序由图上的下一国顶上
    {"members": ["uk", "france", "west_germany", "italy", "japan", "netherlands", "belgium", "denmark", "norway", "greece", "turkey", "rok",
                 "roc", "philippines"], "arms": 2},
    {"members": ["ussr", "prc", "poland", "east_germany", "czechoslovakia", "hungary", "romania", "bulgaria", "albania", "dprk", "mpr", "drv"],
     "arms": 2},
]
LEAGUE = ["uk", "ussr", "france", "roc", "india", "pakistan", "burma", "thailand", "philippines", "indonesia", "iran", "turkey", "syria", "lebanon",
          "israel", "netherlands", "belgium", "denmark", "norway", "sweden", "greece", "yugoslavia", "poland", "czechoslovakia"]

RELATIONS = [
    relation("prc", "roc", "war", goal="吞并"),
    relation("drv", "indochina", "war", goal="夺城", city="hanoi"),
    relation("prc", "drv", "friend", value=50),
    relation("ussr", "prc", "alliance"),
    relation("ussr", "dprk", "friend", value=60),
    relation("prc", "dprk", "friend", value=50),
    relation("dprk", "rok", "feud", value=80),
    relation("ussr", "mpr", "alliance"),
    relation("ussr", "poland", "alliance"),
    relation("uk", "france", "alliance"),
    relation("west_germany", "east_germany", "feud", value=40),
    relation("ussr", "yugoslavia", "feud", value=50),
    relation("india", "pakistan", "feud", value=60),
    relation("israel", "egypt", "feud", value=70),
    relation("israel", "syria", "feud", value=60),
    relation("prc", "india", "friend", value=20),
    relation("rok", "japan", "feud", value=30),
]


def truce(a, b):
    return rel_step(a, b, "truce")


EVENTS = [
    event("中苏友好同盟", T("中苏签订友好同盟互助条约", "China and the Soviet Union sign a treaty of alliance"), 0,
          [alive("prc"), alive("ussr")], [rel_step("ussr", "prc", "friend", value=40)]),
    event("朝鲜战争", T("朝鲜半岛战事爆发", "War breaks out on the Korean Peninsula"), 0,
          [alive("dprk"), alive("rok")], [rel_step("dprk", "rok", "war", goal="吞并")]),
    event("台海停火", T("两岸隔海对峙，战事停歇", "The fighting across the Taiwan Strait dies down into a stand-off"), 1,
          [alive("prc"), holds("roc", "keelung"), at_war("prc", "roc")], [truce("prc", "roc"), rel_step("prc", "roc", "feud", value=60)]),
    event("志愿军入朝", T("中国人民志愿军入朝作战", "The Chinese People's Volunteers enter Korea"), 1,
          [alive("prc"), alive("dprk"), at_war("dprk", "rok")], [rel_step("prc", "rok", "war", goal="夺城")]),
    event("西藏和平解放", T("西藏和平解放", "Tibet comes under the People's Republic"), 1,
          [alive("prc"), alive("tibet")], [cede("tibet", "prc", all_=True)]),
    death("乔治六世病逝", ("乔治六世病逝", "George VI dies"), 2, "uk", "乔治六世", ("病逝", "Died of illness")),
    death("乔巴山病逝", ("乔巴山病逝", "Choibalsan dies"), 2, "mpr", "乔巴山", ("病逝", "Died of illness")),
    event("法鲁克退位", T("埃及自由军官起事，国王退位", "The Free Officers depose King Farouk"), 2,
          [alive("egypt")], [{"kind": "dies", "a": "egypt", "person": "法鲁克", "name": T("退位流亡", "Abdicated and went into exile")}]),
    event("朝鲜停战", T("朝鲜半岛停战", "An armistice is signed in Korea"), 3,
          [alive("dprk"), alive("rok"), at_war("dprk", "rok")], [truce("dprk", "rok"), truce("prc", "rok")]),
    death("斯大林病逝", ("斯大林病逝", "Stalin dies"), 3, "ussr", "斯大林", ("病逝", "Died of illness")),
    event("日内瓦协议", T("奠边府大捷，法国撤出印度支那北部", "After Dien Bien Phu, France withdraws from northern Indochina"), 4,
          [alive("drv"), at_war("drv", "indochina")], [truce("drv", "indochina"), cede("indochina", "drv", city="hanoi"), move("drv", "hanoi")]),
    event("万隆会议", T("亚非国家在万隆聚会，倡导不结盟", "Asian and African states meet at Bandung"), 5,
          [alive("indonesia"), alive("india")], [rel_step("india", "indonesia", "friend", value=30), rel_step("india", "egypt", "friend", value=30)]),
    event("苏伊士运河危机", T("英法以出兵苏伊士运河", "Britain, France and Israel move on the Suez Canal"), 6,
          [alive("egypt"), alive("israel"), before(9)], [rel_step("israel", "egypt", "war", goal="夺城")]),
    event("匈牙利事件", T("匈牙利十月事件", "The Hungarian uprising of October"), 6,
          [alive("hungary"), alive("ussr"), before(9)], [rel_step("ussr", "hungary", "feud", value=30)]),
    event("中苏交恶", T("中苏论战公开，两党分道扬镳", "The Sino-Soviet split comes into the open"), 13,
          [alive("prc"), alive("ussr")], [rel_step("prc", "ussr", "feud", value=60)]),
]

# 无人区归属：照 1937 剧本，换成本局的国
RENAMED_OWNERS = {"jinsui": "prc", "jicha": "prc", "sichuan": "prc", "yunnan": "prc", "ningxia": "prc", "qinghai": "prc", "xinjiang": "prc",
                  "manchukuo": "prc", "mengjiang": "prc", "roc": "prc", "british_india": "india", "italian_east_africa": "ethiopia",
                  "palestine": "israel", "spain_nationalist": "spain", "spain_republic": "spain"}
OWNERS = {"kaema": "dprk", "taebaek": "rok", "changbai": "prc", "pripet": "ussr", "thar": "india", "kirthar": "pakistan",
          "pir_panjal": "india", "sundarbans": "india"}

LEADS = {"prc", "ussr", "india", "egypt", "turkey"}

TECH_EXTRA = {
    "China": ["radio", "motorization"],
    "Huaxia": ["radio", "motorization"],
    "Japan": ["motorization", "petrochemistry", "radio", "aviation", "naval_aviation", "naval_radar", "armored_warfare", "modern_armor"],
    "Frankish": ["radio", "aviation", "naval_aviation", "naval_radar", "armored_warfare", "modern_armor", "assault_rifles", "skyscrapers",
                 "computing", "nuclear_fission", "jet_engines"],
    "Germanic": ["radio", "aviation", "armored_warfare", "modern_armor", "assault_rifles", "jet_engines", "skyscrapers"],
    "Roma": ["radio", "aviation", "armored_warfare", "modern_armor"],
    "Slavonic": ["radio", "aviation", "armored_warfare", "modern_armor", "assault_rifles", "naval_radar", "computing", "nuclear_fission",
                 "jet_engines"],
    "Viking": ["radio", "aviation", "naval_radar"],
    "Kosher": ["radio", "aviation", "armored_warfare"],
    "Arab": ["electricity"], "Egypt": ["electricity"], "Persepolis": ["electricity"], "India": ["electricity", "nationalism", "mass_politics"],
}


def main():
    root = sys.argv[1]
    base = load_era(root, "sino_japanese")
    data = update_cities(root, [], {})
    active = active_ids(data, YEAR)
    era = copy.deepcopy(base)
    for key in ("tw", "dtw"):
        era.pop(key, None)
    polities = copy.deepcopy(EAST + SOUTH_ASIA + MIDEAST + COLONIES + EUROPE)
    ids = [p["id"] for p in polities]
    assert len(ids) == len(set(ids)), [i for i in ids if ids.count(i) > 1]
    # 除了各天下的主国，别的都写明是主权国家：不随中国、苏联"统一天下"被当成地方武装并进去
    for p in polities:
        if p.get("modern") and p["id"] not in LEADS:
            p["modern"]["sovereign"] = True
    for p in polities:
        missing = [cid for cid in p.get("cities", []) + [p["cap"]] if cid not in active]
        assert not missing, (p["id"], missing)
    claim_regions(polities, data)
    era.update({
        "id": ID, "year": YEAR, "base": "sino_japanese", "focus": "east", "order": 6, "frame": "eurasia",
        "zh": "冷战", "en": "The Cold War",
        "dzh": "1950年。两大阵营隔着铁幕对峙：英法为首的自由阵营与苏联为首的社会主义阵营各练其兵，核武器、喷气机都已问世，谁先上天还未可知。"
               "中国内战将终，国民政府退守台湾；朝鲜半岛南北分治，战事一触即发；德国一分为二；越南正在抗法。印度、巴基斯坦、印度尼西亚、以色列相继独立，"
               "亚非的殖民地还在等自己的那一天。",
        "den": "AD 1950. Two camps face each other across the Iron Curtain: the free bloc led by Britain and France, and the socialist bloc led by "
               "the Soviet Union. Atomic weapons and jets are already here; who will reach space first is anyone's guess. The Chinese Civil War is "
               "ending with the Nationalists on Taiwan, Korea is divided and about to burn, Germany is split in two and Vietnam is fighting France. "
               "India, Pakistan, Indonesia and Israel have won independence, and the colonies of Asia and Africa await their turn.",
        "tech": dict(base["tech"], Xizang=6, Arab=7, Egypt=7, Persepolis=7, India=7),
        "techExtra": TECH_EXTRA,
        "techSkip": {"*": ["mythril_forging"], "China": ["petrochemistry", "modern_warships"], "Huaxia": ["petrochemistry", "modern_warships"],
                     "Youmu": ["civil_examination"], "Xizang": ["civil_examination"]},
        # 朝鲜也已是共和国：华夏照现代中国的制度
        "inst": dict(copy.deepcopy(INST), Huaxia=INST["China"], Kosher=INST["Frankish"],
                     Egypt=INST["Egypt"] + ["arabic_" + idea for idea in PARTY_IDEAS]),
        "ranks": dict(base["ranks"], jakarta=1) if "jakarta" in active else dict(base["ranks"], cologne=1, debal=1, batavia=1, delhi=1),
        "relations": RELATIONS, "events": EVENTS, "blocs": BLOCS, "cold_war": 60, "league": LEAGUE,
    })
    era["wilderness"] = {unit: OWNERS.get(unit, RENAMED_OWNERS.get(owner, owner)) for unit, owner in base["wilderness"].items()}
    gone = {owner for owner in era["wilderness"].values() if owner not in ids}
    assert not gone, gone
    era["polities"] = polities
    import check_eras  # noqa: E402
    import wilderness_administration_source as wild_admin  # noqa: E402
    wild_admin.YEARS[ID] = YEAR
    era.pop("wilderness_regions", None)
    era["wilderness_regions"] = wild_admin.defaults(check_eras.load(root)[0], era)
    write_era(root, era)
    print(ID, YEAR, len(polities), "国", len(EVENTS), "件事")


if __name__ == "__main__":
    main()
