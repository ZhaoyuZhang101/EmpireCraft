"""各地区(王国法理)的范围：照现代行政区拼出来，开局按它分地(见 WorldMapTitleAreas.cs、WorldMaps/title_areas.json)。

中国按县归到地级市、再按下面的表归地区；别国按省一级归，跨两块地区的省按经纬度切开。改归属改这里的表再重跑：

  python title_areas_source.py ROOT --units ne_10m_admin_1_states_provinces.geojson --china geoBoundaries-CHN-ADM2.geojson

来源(都是公有领域)：Natural Earth 1:10m admin-1；geoBoundaries gbOpen CHN ADM2(PDDL)。
"""
import argparse
import json
from collections import defaultdict
from pathlib import Path

from shapely.geometry import Point, box, shape
from shapely.ops import unary_union

# 中国：省 -> 地级市 "名 经度 纬度 地区"。县归同省最近的市治；整省一块的只写一行 "* 地区"
CHINA = {
    "陕西省": """西安 108.94 34.3 guanzhong;宝鸡 107.2 34.4 guanzhong;咸阳 108.5 34.7 guanzhong;渭南 109.8 34.9 guanzhong;铜川 109.0 35.05 guanzhong
        商洛 110.0 33.75 guanzhong;延安 109.5 36.4 guanzhong;榆林 109.6 38.0 hetao;汉中 107.0 33.1 hanzhong;安康 109.0 32.7 hanzhong""",
    "甘肃省": """兰州 103.8 36.1 longxi;白银 104.5 36.5 longxi;定西 104.6 35.3 longxi;天水 105.8 34.6 longxi;平凉 106.7 35.4 longxi;庆阳 107.6 35.9 longxi
        陇南 105.2 33.5 longxi;临夏 103.2 35.6 longxi;甘南 102.8 34.5 longxi;武威 102.8 38.0 hexi;金昌 102.1 38.4 hexi;张掖 100.4 38.9 hexi
        酒泉 98.3 39.9 guasha;敦煌 94.8 40.2 guasha;玉门 97.0 40.2 guasha""",
    "宁夏回族自治区": "银川 106.2 38.4 hetao;石嘴山 106.4 39.0 hetao;吴忠 106.6 37.5 hetao;中卫 105.3 37.4 hetao;固原 106.2 35.9 longxi",
    "内蒙古自治区": """呼和浩特 111.7 40.7 monan;乌兰察布 112.8 41.5 monan;锡林浩特 116.1 43.9 monan;赤峰 119.0 42.8 monan;通辽 121.7 43.8 monan;乌兰浩特 121.8 46.0 monan
        二连 112.5 43.5 monan;呼伦贝尔 120.5 49.5 manchuria;根河 121.5 51.0 manchuria;包头 109.9 41.0 hetao;鄂尔多斯 109.2 39.4 hetao;巴彦淖尔 107.4 41.1 hetao;乌海 106.8 39.6 hetao
        阿拉善左 105.0 39.2 hetao;阿拉善右 102.0 39.8 hexi;额济纳 100.5 41.8 guasha""",
    "四川省": """成都 104.0 30.7 bashu;德阳 104.4 31.1 bashu;绵阳 104.6 31.7 bashu;雅安 102.8 30.0 bashu;眉山 103.7 30.0 bashu;乐山 103.6 29.3 bashu;资阳 104.8 30.1 bashu
        自贡 104.8 29.3 bashu;内江 104.8 29.6 bashu;宜宾 104.7 28.6 bashu;泸州 105.6 28.6 bashu;阿坝 102.6 32.0 bashu;西昌 102.2 27.8 bashu;广元 105.9 32.3 ba;遂宁 105.5 30.7 ba
        南充 106.1 31.1 ba;广安 106.7 30.4 ba;达州 107.6 31.3 ba;巴中 106.9 32.0 ba;甘孜 100.2 31.3 tibet;康定 101.6 30.2 bashu;理塘 100.0 29.6 tibet""",
    "重庆市": "* ba",
    "贵州省": "* yelang",
    "云南省": """昆明 102.8 25.2 nanzhong;曲靖 103.9 25.6 nanzhong;玉溪 102.3 24.2 nanzhong;昭通 103.7 27.5 nanzhong;红河 103.0 23.4 nanzhong;文山 104.6 23.6 nanzhong
        楚雄 101.6 25.2 nanzhong;普洱 101.0 23.1 nanzhong;西双版纳 100.9 21.9 nanzhong;大理 100.1 25.6 nanzhao;保山 99.2 24.9 nanzhao;丽江 100.4 26.9 nanzhao
        德宏 98.3 24.5 nanzhao;怒江 98.9 26.5 nanzhao;迪庆 99.5 27.9 nanzhao;临沧 99.8 23.8 nanzhao""",
    "山西省": """太原 112.5 37.9 hedong;阳泉 113.5 37.9 hedong;长治 113.0 36.4 hedong;晋城 112.8 35.5 hedong;晋中 112.9 37.2 hedong;运城 110.9 35.1 hedong;临汾 111.4 36.1 hedong;吕梁 111.1 37.5 hedong
        大同 113.6 39.9 dai;朔州 112.6 39.5 dai;忻州 112.7 38.8 dai""",
    "河南省": """洛阳 112.2 34.4 henan;三门峡 110.9 34.4 henan;郑州 113.5 34.6 henan;焦作 113.1 35.1 henan;平顶山 113.0 33.8 henan;开封 114.5 34.6 daliang;许昌 113.8 34.1 daliang;漯河 113.9 33.6 daliang
        新乡 114.0 35.3 daliang;濮阳 115.2 35.8 daliang;鹤壁 114.3 35.7 daliang;安阳 114.3 36.1 hebei;商丘 115.6 34.4 suiyang;周口 114.8 33.7 suiyang;驻马店 114.0 32.95 suiyang
        南阳 112.5 33.0 wan;信阳 114.6 32.1 huainan""",
    "河北省": """石家庄 114.5 38.1 zhongshan;保定 115.2 38.8 zhongshan;邯郸 114.6 36.6 hebei;邢台 114.9 37.2 hebei;衡水 115.7 37.8 hebei;沧州 116.7 38.2 hebei;涿州 115.9 39.4 youyan
        廊坊 116.6 39.3 youyan;唐山 118.1 39.8 youyan;秦皇岛 119.2 40.0 youyan;承德 117.8 41.2 youyan;张家口 114.9 40.8 youyan""",
    "北京市": "* youyan", "天津市": "* youyan",
    "辽宁省": """沈阳 123.1 41.9 liaodong;大连 122.0 39.4 liaodong;鞍山 122.9 40.7 liaodong;抚顺 124.6 41.8 manchuria;本溪 124.2 41.2 liaodong;丹东 124.2 40.5 liaodong;营口 122.4 40.4 liaodong
        辽阳 123.2 41.3 liaodong;铁岭 124.1 42.5 liaodong;盘锦 122.0 41.2 liaodong;锦州 121.5 41.4 liaoxi;葫芦岛 120.1 40.6 liaoxi;朝阳 120.1 41.5 liaoxi;阜新 122.0 42.2 liaoxi""",
    "吉林省": "* manchuria", "黑龙江省": "* manchuria",
    "山东省": """济南 117.2 36.8 qilu;淄博 118.1 36.6 qilu;东营 118.6 37.6 qilu;滨州 117.9 37.5 qilu;德州 116.7 37.1 qilu;聊城 115.9 36.4 qilu;潍坊 119.0 36.5 qilu;青岛 120.2 36.4 qilu;烟台 120.8 37.3 qilu
        威海 122.0 37.1 qilu;日照 119.1 35.6 zoulu;临沂 118.3 35.3 zoulu;枣庄 117.4 34.9 zoulu;济宁 116.7 35.4 zoulu;泰安 116.9 36.0 zoulu;菏泽 115.6 35.2 suiyang""",
    "江苏省": """南京 118.8 32.0 jiangdong;镇江 119.5 32.0 jiangdong;常州 119.8 31.7 jiangdong;无锡 120.1 31.6 jiangdong;苏州 120.8 31.4 jiangdong;扬州 119.5 32.8 huainan;泰州 120.0 32.6 huainan;南通 120.9 32.2 huainan
        徐州 117.4 34.4 huaisi;连云港 119.0 34.6 huaisi;宿迁 118.4 33.8 huaisi;淮安 119.0 33.4 huaisi;盐城 120.1 33.5 huaisi""",
    "上海市": "* jiangdong", "浙江省": "* kuaiji",
    "安徽省": """合肥 117.3 31.9 huainan;六安 116.2 31.7 huainan;淮南 116.8 32.6 huainan;滁州 118.0 32.4 huainan;安庆 116.7 30.7 huainan;阜阳 115.8 32.9 huainan;亳州 116.2 33.5 huainan;蚌埠 117.4 33.0 huaisi
        宿州 117.3 33.8 huaisi;淮北 116.8 33.9 huaisi;马鞍山 118.4 31.6 jiangdong;芜湖 118.3 31.2 jiangdong;宣城 118.8 30.8 jiangdong;铜陵 117.9 30.9 jiangdong;池州 117.4 30.4 jiangdong;黄山 118.2 29.9 jiangdong""",
    "湖北省": """武汉 114.3 30.6 ezhou;黄冈 115.3 30.7 ezhou;黄石 115.0 29.9 ezhou;孝感 113.8 31.0 ezhou;咸宁 114.1 29.6 ezhou;随州 113.4 31.8 ezhou;天门 113.2 30.7 jingchu;荆州 112.4 30.0 jingchu;荆门 112.3 31.0 jingchu
        宜昌 111.0 30.7 jingchu;恩施 109.5 30.2 jingchu;神农架 110.6 31.6 jingchu;襄阳 111.9 31.9 wan;十堰 110.5 32.5 wan""",
    "湖南省": "* xiang", "江西省": "* jiangxi", "福建省": "* minyue", "广东省": "* lingnan", "海南省": "* qiongya",
    "广西壮族自治区": """桂林 110.4 25.2 guangxi;柳州 109.4 24.8 guangxi;来宾 109.3 23.8 guangxi;贺州 111.4 24.4 guangxi;梧州 111.1 23.5 guangxi;河池 107.9 24.6 guangxi;玉林 110.2 22.5 guangxi;贵港 110.0 23.3 guangxi
        南宁 108.4 23.0 yongzhou;崇左 107.2 22.5 yongzhou;百色 106.3 24.0 yongzhou;防城港 107.9 21.9 yongzhou;钦州 108.8 22.2 yongzhou;北海 109.3 21.6 yongzhou""",
    "青海省": "* qinghai", "西藏自治区": "* tibet",
    "新疆维吾尔自治区": """喀什 76.5 38.5 xiyu;和田 80.0 36.8 xiyu;阿克苏 81.0 41.2 xiyu;阿图什 76.5 40.0 xiyu;库尔勒 85.5 41.0 xiyu;若羌 88.2 38.8 xiyu;吐鲁番 89.2 42.8 xiyu;哈密 94.0 42.6 xiyu
        乌鲁木齐 87.6 43.7 dzungaria;昌吉 89.0 44.3 dzungaria;伊宁 81.8 43.6 dzungaria;博乐 81.8 44.9 dzungaria;塔城 84.0 46.2 dzungaria;阿勒泰 88.5 47.6 dzungaria;石河子 85.8 44.4 dzungaria;巴里坤 92.8 43.8 dzungaria""",
    "香港特别行政区": "* lingnan", "澳门特别行政区": "* lingnan",
}

# 别国：国 -> [(地区, 省名(逗号隔开，* 为其余全部，@地方 为 NE 的 region 字段), 可选的 (西, 南, 东, 北) 裁切)]，先写的先得
W, E, S, N = -180, 180, -90, 90
WORLD = {
    "TWN": [("taiwan", "*")], "HKG": [("lingnan", "*")], "MAC": [("lingnan", "*")],
    "VNM": [("champa", "Quảng Bình,Quảng Trị,Thừa Thiên - Huế,Đà Nẵng,Quàng Nam,Quảng Ngãi,Bình Định,Phú Yên,Khánh Hòa,Ninh Thuận,Bình Thuận,Kon Tum,Gia Lai,Đắk Lắk,Đắk Nông,Lâm Đồng"),
            ("khmer", "An Giang,Bà Rịa - Vũng Tàu,Bình Dương,Bình Phước,Bạc Liêu,Bến Tre,Can Tho,Cà Mau,Hau Giang,Hồ Chí Minh city,Kiên Giang,Long An,Sóc Trăng,Tiền Giang,Trà Vinh,Tây Ninh,Vĩnh Long,Ðong Tháp,Đông Nam Bộ"),
            ("jiaozhi", "*")],
    "KHM": [("khmer", "*")],
    "LAO": [("khmer", "Attapu,Champasak"), ("dvaravati", "*")],
    "THA": [("malaya", "@Southern"), ("dvaravati", "*")],
    "MYS": [("borneo", "Sabah,Sarawak,Labuan"), ("malaya", "*")], "SGP": [("malaya", "*")], "BRN": [("borneo", "*")],
    "MMR": [("burma", "*")],
    "PHL": [("luzon", "*")],
    "IDN": [("java", "Bali,Banten,Jakarta Raya,Jawa Barat,Jawa Tengah,Jawa Timur,Yogyakarta"),
            ("sumatra", "Aceh,Bangka-Belitung,Bengkulu,Jambi,Kepulauan Riau,Lampung,Riau,Sumatera Barat,Sumatera Selatan,Sumatera Utara"),
            ("borneo", "Kalimantan Barat,Kalimantan Selatan,Kalimantan Tengah,Kalimantan Timur"),
            ("celebes", "Gorontalo,Sulawesi Barat,Sulawesi Selatan,Sulawesi Tengah,Sulawesi Tenggara,Sulawesi Utara,Maluku,Maluku Utara,Nusa Tenggara Barat,Nusa Tenggara Timur")],
    "PRK": [("korea_n", "*")], "KOR": [("korea_s", "*")],
    "JPN": [("japan_tohoku", "@Tohoku,@Hokkaido"), ("japan_kyushu", "@Kyushu,Nagasaki"), ("ryukyu", "@Okinawa"), ("japan_kinai", "@Kinki,@Chugoku,@Shikoku"),
            ("japan_kanto", "@Kanto"), ("japan_kinai", "*", (W, S, 137.6, 36.9)), ("japan_kinai", "*", (W, 30, 131, 35)), ("japan_kanto", "*", (137.6, 33, E, N)), ("japan_kinai", "*")],
    "MNG": [("mobei", "*")],
    "RUS": [("manchuria", "Primor'ye,Khabarovsk,Amur,Yevrey", (W, S, 141.5, 56)),
            ("siberia", "Altay,Gorno-Altay,Khakass,Tuva,Kemerovo,Novosibirsk,Tomsk,Omsk,Irkutsk,Buryat,Chita,Krasnoyarsk", (W, S, E, 60)),
            ("siberia", "Tyumen',Khanty-Mansiy,Kurgan,Sverdlovsk,Chelyabinsk", (W, S, E, 62)),
            ("crimea", "Crimea,Sevastopol"), ("poland", "Kaliningrad"),
            ("caucasus", "Dagestan,Chechnya,Ingush,North Ossetia,Kabardin-Balkar,Karachay-Cherkess"),
            ("pontic", "Rostov,Krasnodar,Stavropol',Adygey,Voronezh"),
            ("volga", "Volgograd,Astrakhan',Kalmyk,Saratov,Samara,Ul'yanovsk,Tatarstan,Chuvash,Mariy-El,Mordovia,Udmurt,Bashkortostan,Orenburg,Perm',Kirov,Penza"),
            ("rus_s", "Kursk,Belgorod"),
            ("rus_n", "Novgorod,Pskov,Leningrad,City of St. Petersburg,Karelia,Vologda,Arkhangel'sk,Murmansk,Komi,Nenets", (W, S, 70, N)),
            ("rus_c", "Smolensk,Vladimir,Ivanovo,Yaroslavl',Kostroma,Moskva,Moskovskaya,Tver',Kaluga,Tula,Ryazan',Nizhegorod,Bryansk,Orel,Lipetsk,Tambov")],
    "KAZ": [("desht", "Aqmola,Astana,Qostanay,North Kazakhstan,Pavlodar,Aqtöbe,West Kazakhstan,Atyrau,Mangghystau"), ("desht", "Qaraghandy", (W, 48.5, E, N)), ("kazakh", "*")],
    "KGZ": [("ferghana", "Osh,Jalal-Abad,Batken"), ("kazakh", "*")],
    "UZB": [("ferghana", "Andijon,Namangan,Ferghana"), ("khwarazm", "Karakalpakstan,Khorezm"), ("bactria", "Surkhandarya"), ("sogdiana", "*")],
    "TJK": [("bactria", "Khatlon,Gorno-Badakhshan"), ("ferghana", "Leninabad", (69.4, S, E, N)), ("sogdiana", "*")],
    "TKM": [("khwarazm", "Tashauz,Balkan"), ("khorasan", "*")],
    "AFG": [("khorasan", "Hirat,Badghis"), ("bactria", "Badakhshan,Baghlan,Balkh,Faryab,Jawzjan,Kunduz,Samangan,Sari Pul,Takhar"),
            ("arachosia", "Farah,Ghazni,Ghor,Hilmand,Kandahar,Nimroz,Paktika,Uruzgan,Zabul"), ("gandhara", "*")],
    "PAK": [("gandhara", "K.P.,F.A.T.A.,F.C.T."), ("gandhara", "Punjab", (W, 33.1, E, N)), ("punjab", "Punjab", (72.6, 30.6, E, N)), ("sindh", "Punjab,Sind,Baluchistan"), ("punjab", "*")],
    "IND": [("punjab", "Punjab,Himachal Pradesh,Jammu and Kashmir,Ladakh,Chandigarh"), ("magadha", "Uttar Pradesh", (82.4, S, E, N)), ("hindustan", "Uttar Pradesh,Delhi,Haryana,Uttarakhand"),
            ("magadha", "Bihar,Jharkhand"), ("bengal", "West Bengal,Tripura"), ("nepal", "Sikkim"), ("kamarupa", "Assam,Meghalaya,Nagaland,Manipur,Mizoram,Arunachal Pradesh"),
            ("gujarat", "Gujarat,Dadra and Nagar Haveli and Daman and Diu"), ("rajputana", "Rajasthan"), ("malwa", "Madhya Pradesh"),
            ("kalinga", "Odisha,Chhattisgarh"), ("kalinga", "Andhra Pradesh", (W, 14.9, E, N)), ("deccan", "Maharashtra,Goa,Karnataka,Telangana"), ("tamil", "Tamil Nadu,Kerala,Puducherry,Andhra Pradesh")],
    "KAS": [("punjab", "*")],
    "NPL": [("nepal", "*")], "BTN": [("tibet", "*")], "BGD": [("bengal", "*")], "LKA": [("lanka", "*")],
    "IRN": [("mesopotamia", "Khuzestan"), ("khorasan", "Razavi Khorasan,North Khorasan,South Khorasan,Golestan"),
            ("persis", "Fars,Bushehr,Hormozgan,Kohgiluyeh and Buyer Ahmad,Chahar Mahall and Bakhtiari,Esfahan,Yazd,Kerman,Sistan and Baluchestan"), ("media", "*")],
    "IRQ": [("mesopotamia", "*")], "KWT": [("mesopotamia", "*")],
    "SYR": [("mesopotamia", "Hasaka (Al Haksa)"), ("syria", "*")],
    "JOR": [("arabia", "Aqaba,Ma`an,Tafilah"), ("palestine", "*")], "ISR": [("palestine", "*")], "PSX": [("palestine", "*")], "LBN": [("palestine", "*")],
    "SAU": [("arabia", "*")], "YEM": [("arabia", "*")], "OMN": [("arabia", "*")], "ARE": [("arabia", "*")], "QAT": [("arabia", "*")], "BHR": [("arabia", "*")],
    "CYP": [("cyprus", "*")], "CYN": [("cyprus", "*")],
    "ARM": [("armenia", "*")], "AZE": [("armenia", "*", (44.7, 38.8, 46.2, 39.8)), ("caucasus", "*")], "GEO": [("caucasus", "*")],
    "TUR": [("thrace", "Edirne,Kirklareli,Tekirdag,Istanbul"), ("syria", "Hatay,Gaziantep,Kilis,Sanliurfa,Adiyaman"), ("mesopotamia", "Mardin,Diyarbakir,Batman,Sirnak,Siirt"),
            ("armenia", "Erzurum,Kars,Ardahan,Iğdir,Agri,Van,Mus,Bitlis,Bingöl,Erzincan,Tunceli,Elazig,Hakkari,Artvin"),
            ("asia_minor", "Çanakkale,Balikesir,Bursa,Yalova,Kocaeli,Sakarya,Bilecik,Izmir,Manisa,Aydin,Mugla,Denizli,Usak,Kütahya,Afyonkarahisar,Burdur,Isparta,Antalya,Eskisehir,Düzce,Bolu"),
            ("cappadocia", "*")],
    "EGY": [("egypt", "*")], "SDN": [("nubia", "*")], "SDS": [("nubia", "*", (W, 8, E, N)), ("great_lakes", "*")],
    "LBY": [("cyrenaica", "Ajdabiya,Al Butnan,Al Jabal al Akhdar,Al Kufrah,Al Marj,Al Qubbah,Benghazi"), ("africa", "*")], "TUN": [("africa", "*")],
    "DZA": [("mauretania", "Tlemcen,Aïn Témouchent,Béchar,Tindouf,Naâma"), ("numidia", "*")], "MAR": [("mauretania", "*")], "SAH": [("mauretania", "*")],
    "MRT": [("sahel", "*")], "MLI": [("sahel", "*")], "SEN": [("sahel", "*")], "GMB": [("sahel", "*")], "GIN": [("sahel", "*")], "GNB": [("sahel", "*")], "BFA": [("sahel", "*")],
    "NER": [("kanem", "Diffa,Zinder,Agadez"), ("hausa", "Maradi,Tahoua"), ("sahel", "*")], "TCD": [("kanem", "*")],
    "NGA": [("kanem", "Borno,Yobe,Adamawa,Gombe"), ("yoruba", "Lagos,Ogun,Oyo,Osun,Ondo,Ekiti,Kwara"), ("benin", "Edo,Delta,Anambra,Enugu,Imo,Abia,Ebonyi,Akwa Ibom,Cross River,Rivers,Bayelsa,Benue,Kogi"), ("hausa", "*")],
    "BEN": [("yoruba", "*")], "TGO": [("yoruba", "*")],
    "ETH": [("aksum", "*")], "ERI": [("aksum", "*")], "DJI": [("aksum", "*")],
    "SOM": [("swahili", "*")], "SOL": [("aksum", "*")], "KEN": [("swahili", "*")], "TZA": [("great_lakes", "Kagera,Mwanza,Geita,Mara,Kigoma"), ("swahili", "*")],
    "UGA": [("great_lakes", "*")], "RWA": [("great_lakes", "*")], "BDI": [("great_lakes", "*")],
    "COG": [("kongo", "*")], "AGO": [("kongo", "Cabinda,Zaire,Uíge"), ("lunda", "Lunda Norte,Lunda Sul,Moxico"), ("ndongo", "*")],
    "COD": [("kongo", "*", (W, -8, 18.5, -1)), ("lunda", "*", (18.5, -12, 24, -5)), ("luba", "*", (24, -14, 31, -4)), ("great_lakes", "*", (27.5, -4, 32, 3))],
    "GRC": [("macedonia", "Kentriki Makedonia,Dytiki Makedonia,Ayion Oros"), ("macedonia", "Anatoliki Makedonia kai Thraki", (W, S, 24.8, N)), ("thrace", "Anatoliki Makedonia kai Thraki"), ("asia_minor", "Voreio Aigaio"), ("asia_minor", "Notio Aigaio", (26.6, S, E, N)), ("greece", "*")],
    "MKD": [("macedonia", "*")], "ALB": [("illyria", "*")], "MNE": [("illyria", "*")], "BIH": [("illyria", "*")], "KOS": [("moesia", "*")],
    "BGR": [("macedonia", "Blagoevgrad"), ("thrace", "Plovdiv,Haskovo,Kardzhali,Pazardzhik,Smolyan,Stara Zagora,Sliven,Yambol,Burgas"), ("moesia", "*")],
    "SRB": [("pannonia", "Južno-Backi,Severno-Backi,Zapadno-Backi,Sremski,Srednje-Banatski,Severno-Banatski"), ("moesia", "*")],
    "HRV": [("pannonia", "*", (16.2, 45.1, E, N)), ("illyria", "*")], "SVN": [("bavaria", "*")],
    "HUN": [("pannonia", "*")], "SVK": [("pannonia", "*")], "ROU": [("dacia", "*")], "MDA": [("dacia", "*")],
    "AUT": [("bavaria", "*")], "CZE": [("bohemia", "*")], "POL": [("poland", "*")], "LTU": [("poland", "*")], "LVA": [("livonia", "*")], "EST": [("livonia", "*")],
    "DEU": [("bavaria", "Bayern"), ("rhine", "Rheinland-Pfalz,Saarland,Baden-Württemberg"), ("rhine", "Nordrhein-Westfalen", (W, S, 8.0, N)), ("denmark", "Schleswig-Holstein", (W, 54.3, E, N)), ("germania", "*")],
    "NLD": [("rhine", "*", (2, 50, 8, 54))], "BEL": [("rhine", "*")], "LUX": [("rhine", "*")], "CHE": [("rhine", "*")], "LIE": [("rhine", "*")],
    "FRA": [("rhine", "Moselle,Bas-Rhin,Haute-Rhin,Vosges,Meurthe-et-Moselle,Meuse"), ("italy_c", "@Corse"),
            ("gaul_s", "@Occitanie,@Nouvelle-Aquitaine,@Auvergne-Rhône-Alpes,@Provence-Alpes-Côte-d'Azur"),
            ("gaul_n", "@Grand Est,@Bourgogne-Franche-Comté,@Île-de-France,@Centre-Val de Loire,@Hauts-de-France,@Pays de la Loire,@Normandie,@Bretagne")],
    "MCO": [("gaul_s", "*")],
    "ESP": [("hispania_n", "@Castilla y León,@Cataluña,@Galicia,@País Vasco,@Aragón,@Foral de Navarra,@Asturias,@Cantabria,@La Rioja"),
            ("mauretania", "@Ceuta,@Melilla"), ("hispania_s", "*", (-10, 35, 5, 45))], "AND": [("hispania_n", "*")],
    "PRT": [("hispania_n", "*", (-10, 39.95, 0, 45)), ("hispania_s", "*", (-10, 35, 0, 45))],
    "GBR": [("ireland", "@Northern Ireland"), ("britain_n", "@Highlands and Islands,@North Eastern,@South Western,@Eastern"), ("britain_s", "*", (-7, 49, 3, 56))], "IMN": [("britain_s", "*")],
    "IRL": [("ireland", "*")],
    "DNK": [("denmark", "*")], "NOR": [("norway", "*", (3, 57, 32, 72))], "SWE": [("denmark", "Skåne,Blekinge"), ("sweden", "*")], "FIN": [("sweden", "*")], "ALD": [("sweden", "*")], "ISL": [("norway", "*")],
    "ITA": [("italy_n", "@Lombardia,@Emilia-Romagna,@Piemonte,@Veneto,@Liguria,@Friuli-Venezia Giulia,@Trentino-Alto Adige,@Valle d'Aosta"),
            ("italy_c", "@Toscana,@Marche,@Lazio,@Umbria,@Abruzzo"), ("sicily", "@Sicily"), ("sardinia", "@Sardegna"), ("italy_s", "*")],
    "SMR": [("italy_c", "*")], "VAT": [("italy_c", "*")], "MLT": [("sicily", "*")],
    "UKR": [("pannonia", "Transcarpathia"), ("pontic", "Kharkiv,Dnipropetrovs'k,Donets'k,Luhans'k,Zaporizhzhya,Kherson,Mykolayiv,Odessa,Kirovohrad"), ("rus_s", "*")],
    "BLR": [("rus_n", "Vitebsk,Minsk,City of Minsk"), ("rus_c", "Mogilev"), ("rus_s", "*")],
}


def china(units, counties, areas):
    """县按中心落在哪个省、离同省哪个市治最近归地区。"""
    provinces = [(f["properties"]["name_zh"], shape(f["geometry"]).buffer(0)) for f in units if f["properties"]["adm0_a3"] == "CHN"]
    missing = {name for name, _ in provinces} - set(CHINA)
    if missing - {""}:
        print("没写归属的省级：", missing)
    seats = {}
    for name, text in CHINA.items():
        rows = [row.split() for line in text.splitlines() for row in line.split(";") if row.strip()]
        seats[name] = rows
    # 台湾另成一个地区(见 WORLD 的 TWN)，县界数据里的那一块不算
    taiwan = unary_union([shape(f["geometry"]).buffer(0.1) for f in units if f["properties"]["adm0_a3"] == "TWN"])
    for f in counties:
        geo = shape(f["geometry"]).buffer(0)
        at = geo.representative_point()
        if taiwan.contains(at):
            continue
        home = next((name for name, poly in provinces if poly.contains(at)), None) or min(provinces, key=lambda p: p[1].distance(at))[0]
        rows = seats.get(home)
        if not rows:
            continue
        if rows[0][0] == "*":
            areas[rows[0][1]].append(geo)
            continue
        best = min(rows, key=lambda r: (float(r[1]) - at.x) ** 2 * 0.7 + (float(r[2]) - at.y) ** 2)
        areas[best[3]].append(geo)


def world(units, areas):
    by = defaultdict(list)
    for f in units:
        if f["geometry"]:
            by[f["properties"]["adm0_a3"]].append(f)
    for country, rules in WORLD.items():
        if country not in by:
            print("没有这个国家的省界：", country)
            continue
        left = [[f["properties"], shape(f["geometry"]).buffer(0)] for f in by[country]]
        for rule in rules:
            region, names = rule[0], rule[1].split(",")
            clip = box(*rule[2]) if len(rule) > 2 else None
            hit = set()
            for item in left:
                name, part = item[0].get("name") or "", item[0].get("region") or ""
                if names != ["*"] and name not in names and "@" + part not in names:
                    continue
                hit.update({name, "@" + part})
                if item[1].is_empty:
                    continue
                take = item[1] if clip is None else item[1].intersection(clip)
                if take.is_empty:
                    continue
                areas[region].append(take)
                item[1] = item[1].difference(take)
            for name in names:
                if name != "*" and name not in hit:
                    print("没对上的省名：", country, name)


def rings(geometry, digits=2):
    result = []
    for poly in getattr(geometry, "geoms", [geometry]):
        if poly.geom_type != "Polygon" or poly.area < 0.02:
            continue
        rows = []
        for ring in [poly.exterior, *[r for r in poly.interiors if abs(shape({"type": "Polygon", "coordinates": [list(r.coords)]}).area) > 0.05]]:
            points = []
            for x, y in ring.coords:
                point = [round(x, digits), round(y, digits)]
                if not points or points[-1] != point:
                    points.append(point)
            if len(points) >= 4:
                rows.append(points)
        if rows:
            result.append(rows)
    return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("root", type=Path)
    parser.add_argument("--units", type=Path, required=True)
    parser.add_argument("--china", type=Path, required=True)
    args = parser.parse_args()
    units = json.loads(args.units.read_text(encoding="utf-8"))["features"]
    areas = defaultdict(list)
    china(units, json.loads(args.china.read_text(encoding="utf-8"))["features"], areas)
    world(units, areas)
    data = json.loads((args.root / "WorldMaps/cities.json").read_text(encoding="utf-8"))
    known = [region["id"] for region in data["regions"]]
    print("cities.json 里没有的地区：", sorted(set(areas) - set(known)))
    print("没有范围的地区：", [region for region in known if region not in areas])
    shapes = {}
    for region in known:
        if region not in areas:
            continue
        # 先并到一起、合上县界之间的细缝，再简化(一块地最细也有三分之一度，0.04 度的误差看不出来)
        geo = unary_union([g.buffer(0.02) for g in areas[region]]).buffer(-0.02).simplify(0.04).buffer(0)
        shapes[region] = geo
    for city in data["cities"]:
        geo = shapes.get(city["r"])
        if geo is None:
            continue
        gap = geo.distance(Point(city["x"], city["y"]))
        if gap > 0.15:
            inside = [r for r, g in shapes.items() if g.contains(Point(city["x"], city["y"]))]
            print(f"城在本地区范围外：{city['id']} 属 {city['r']}，差 {gap:.2f} 度，落在 {inside}")
    lines = [json.dumps({"region": region, "polygons": rings(geo)}, ensure_ascii=False, separators=(",", ":")) for region, geo in shapes.items()]
    text = '{"areas":[\n' + ",\n".join(lines) + "\n]}\n"
    (args.root / "WorldMaps/title_areas.json").write_text(text, encoding="utf-8", newline="\n")
    print(f"{len(lines)} 块，{len(text) // 1024} KB")


if __name__ == "__main__":
    main()
