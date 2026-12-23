"""纯净地图上皇帝、教宗所在的标记(28×28，两层叠画)：

  · marker_field.png：圆形印面(骨白浮雕)，游戏里按帝国(教宗所在国)颜色染色(Image.color 相乘)，各枚冠共用；
  · marker.png：旧铜(金)环与正中的冕(明定陵衮冕，见 imperial_forge.obj_crown)，印面处透明，叠在染色印面之上——
    华夏一线，以及暂未单画冠的文化；
  · marker_roma.png：同一枚环，冠换成西方帝冠(金冠圈嵌宝石、冠圈上的尖饰、红绒冠顶、拱架、顶上宝球与十字)——
    罗马一线(西方各族)的皇帝；
  · marker_pope.png：同一枚环，冠换成教宗三重冕(骨白蜂巢形冠身、三道金冠、顶上宝球与十字、身后两条朱红垂带)——教宗；
  · marker_modern.png：只有环——现代国家的领导人，印面上游戏里叠本国圆徽；
  · marker_minister.png：冠换成直脚官帽——霸府时局里挟制天子的权臣；
  · marker_vassal.png：铁圈、乌纱帽——向中原称藩而自有朝堂的国王；
  · marker_gauge.png / marker_gauge_fill.png(38×38，同一像素大小)：权臣印外面那圈暗槽与金环，游戏里按权威几成转着填；
  · marker_edict.png：一卷诏书——权臣号召诸镇讨僭越时挂在应召那几镇上。
  · marker_youmu/arabic/india/japan/aztec/ojibwe.png：各文化谱系的冠(汗冠、缠头巾与新月、印度王冠、十六瓣菊纹、羽冠、鹰羽)；
  · 动画：marker_glint.png(铜环反光，24 帧×28)、marker_tip.png / marker_shadow.png(指城小尖、地上影子，56×56)、
    marker_swords.png(御驾亲征的交叉双剑，24 帧×56)、marker_dust.png(出行落尘，24 帧×56)。

游戏里按文化取冠(见 EmperorMarkerRenderer.Crowns)：以后加汗、哈里发等，在这里写一个冠函数、在 CROWNS 里加一行，
游戏里的表再加一行即可。所有图用同一套像素化流水线(imperial_forge.pixelize)，几何完全对齐。

用法: python Tools/IconForge/emperor_marker_forge.py [--preview] [文件名…]
      给了文件名(如 marker_roma.png)只写这几张，不给全写；预览总是画全部。
"""
import os
import sys

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import imperial_forge as imf       # noqa: E402
import emblem_forge as ef          # noqa: E402

OUT = os.path.join(imf.ROOT, "GameResources", "ui", "icons", "emperor")


def field():
    img = imf.canvas()
    imf.over(img, ef.shade(ef.disc(108), imf.BONE, bevel=30, gloss=0.2))
    return imf.pixelize(img)


def gold_crown(img):
    """金冕(简化，小尺寸认得出)：前低后高的金冕板、前沿垂六旒骨白珠、金冠身、横贯玉笄。"""
    shade, over, poly, rrect, ellipse = imf.shade, imf.over, imf.poly, imf.rrect, imf.ellipse
    over(img, shade(rrect([92, 96, 164, 200], 12), imf.BRASS, bevel=16, gloss=0.9, grain=0.1))      # 冠身
    over(img, shade(rrect([90, 176, 166, 190], 4), imf.RED, bevel=4))
    over(img, shade(rrect([58, 140, 198, 154], 6), imf.BONE, bevel=5, gloss=1.0))                  # 玉笄
    over(img, shade(poly([(58, 46), (198, 46), (234, 80), (22, 80)]), imf.GOLD, bevel=12, gloss=1.0))  # 冕板
    over(img, shade(poly([(22, 80), (234, 80), (234, 94), (22, 94)]), imf.RED, bevel=4))
    for k in range(6):                                                                            # 六旒
        x = 40 + k * 35
        over(img, shade(imf.lines([[(x, 94), (x, 150)]], 4), imf.GOLD, bevel=2, flat=True))
        for b in range(3):
            y = 106 + b * 17
            over(img, shade(ellipse([x - 7, y - 7, x + 7, y + 7]), imf.BONE, bevel=4, gloss=1.0))


# 帝冠、三重冕按 28 像素图的格子画(每个部件占整格)：十字、宝球、拱架都只有一两个像素宽，不对齐格子缩下去就糊成一团。
# 换算按 overlay 的贴法(冠图层缩到 0.7、贴在 C+2)与 pixelize(内缩 1 像素、缩到 25 像素)
INNER = imf.PIXEL - 3


def gx(c):
    """第 c 列像素(像素化内框里，0~25)左缘在冠图层上的横坐标。"""
    return imf.C + (c * imf.S / INNER - imf.C) / 0.7


def gy(r):
    """第 r 行像素上缘在冠图层上的纵坐标。"""
    return imf.C + (r * imf.S / INNER - (imf.C + 2)) / 0.7


def cells(c0, r0, c1, r1, pad=1.5):
    """占第 c0~c1 列、r0~r1 行(含)的格子框。"""
    return [gx(c0) + pad, gy(r0) + pad, gx(c1 + 1) - pad, gy(r1 + 1) - pad]


def orb_cross(img, top, orb_rows=2):
    """顶上的宝球与十字(帝冠、三重冕共用)：十字三行(竖杠一格、横杠三格)，下面三格宽的宝球。"""
    shade, over, rrect, ellipse = imf.shade, imf.over, imf.rrect, imf.ellipse
    over(img, shade(rrect(cells(12, top, 12, top + 2), 2), imf.GOLD, bevel=4, gloss=1.0))
    over(img, shade(rrect(cells(11, top + 1, 13, top + 1), 2), imf.GOLD, bevel=4, gloss=1.0))
    over(img, shade(ellipse(cells(11, top + 3, 13, top + 2 + orb_rows, pad=0.5)), imf.BRASS, bevel=8, gloss=1.0))
    return top + 3 + orb_rows


def western_crown(img):
    """西方帝冠(闭合皇冠；43 像素下比月桂冠好认——月桂冠缩到十来个像素只剩一圈，和外面的环分不开)：
    嵌宝石的金冠圈、红绒冠顶、从两侧拱到正中的金拱架与正中一道竖拱、顶上宝球与十字。"""
    shade, over, rrect, ellipse, sub = imf.shade, imf.over, imf.rrect, imf.ellipse, imf.sub
    np = imf.np
    arch_top = orb_cross(img, 5)                                                                       # 十字、宝球占第 5~9 行
    band = 16
    for c0, c1 in ((7, 11), (13, 17)):                                                                 # 红绒冠顶
        over(img, shade(rrect(cells(c0, arch_top + 2, c1, band - 1, pad=0), 2), imf.RED, bevel=6, gloss=0.6, grain=0.15))
    outer = ellipse([gx(5), gy(arch_top), gx(20), gy(2 * band - arch_top)])                            # 两侧拱架(一格宽)
    inner = ellipse([gx(6), gy(arch_top + 1), gx(19), gy(2 * band - arch_top - 1)])
    keep = (np.mgrid[0:imf.S, 0:imf.S][0] < gy(band)).astype(np.float32)
    arch = Image.fromarray((np.asarray(sub(outer, inner), np.float32) * keep).astype(np.uint8))
    over(img, shade(arch, imf.GOLD, bevel=8, gloss=1.0, grain=0.1))
    over(img, shade(rrect(cells(12, arch_top, 12, band - 1), 2), imf.GOLD, bevel=5, gloss=1.0))       # 正中竖拱
    over(img, shade(rrect(cells(5, band, 19, band + 2, pad=1), 6), imf.BRASS, bevel=12, gloss=0.9, grain=0.1))  # 冠圈
    over(img, shade(ellipse(cells(12, band + 1, 12, band + 1, pad=0)), imf.RED, bevel=6, gloss=1.0))  # 宝石
    for c in (8, 16):
        over(img, shade(ellipse(cells(c, band + 1, c, band + 1, pad=1)), imf.BONE, bevel=4, gloss=1.0))


def papal_tiara(img):
    """教宗三重冕：骨白蜂巢形冠身、上中下三道带尖饰的金冠(最下一道嵌红宝石)、顶上宝球与十字、身后垂下两条朱红垂带。"""
    shade, over, poly, rrect, ellipse = imf.shade, imf.over, imf.poly, imf.rrect, imf.ellipse
    for c in (8, 16):                                                                                  # 垂带
        over(img, shade(rrect(cells(c, 18, c, 20, pad=1), 3), imf.RED, bevel=5, grain=0.2))
    top = orb_cross(img, 4, orb_rows=1)                                                                # 第 4~7 行
    body = imf.union(ellipse(cells(10, top, 14, top + 3, pad=0)), rrect(cells(9, top + 2, 15, top + 4, pad=0), 6),
                     poly([(gx(9), gy(top + 4)), (gx(16), gy(top + 4)), (gx(17), gy(top + 8)), (gx(18), gy(top + 11)),
                           (gx(7), gy(top + 11)), (gx(8), gy(top + 8))]))
    over(img, shade(body, imf.BONE, bevel=26, gloss=0.8, grain=0.08))                                  # 冠身
    for row, c0, c1, points in ((top + 3, 9, 15, (10, 12, 14)), (top + 6, 8, 16, (9, 12, 15)),     # 三道金冠
                                (top + 9, 7, 17, (8, 10, 12, 14, 16))):
        over(img, shade(rrect(cells(c0, row, c1, row, pad=0.5), 3), imf.GOLD, bevel=5, gloss=1.0, grain=0.1))
        for c in points:
            over(img, shade(rrect(cells(c, row - 1, c, row - 1, pad=2.5), 2), imf.GOLD, bevel=3, gloss=1.0))
    over(img, shade(rrect(cells(7, top + 10, 17, top + 10, pad=0.5), 3), imf.GOLD, bevel=5, gloss=1.0))
    over(img, shade(ellipse(cells(12, top + 9, 12, top + 10, pad=1)), imf.RED, bevel=5, gloss=1.0))


# 各文化谱系的冠(用户 2026-12-20：游牧和不少文化都画的华夏冕)。照帝冠按格子画，几种颜色补在这里
FEATHER = ((96, 190, 120), (30, 110, 66), (6, 34, 18))        # 绿咬鹃尾羽
SKY = ((110, 170, 220), (40, 90, 150), (8, 20, 40))           # 青蓝
FELT = ((196, 64, 48), (128, 26, 20), (36, 6, 4))             # 红毡
FUR = ((116, 80, 54), (58, 36, 22), (14, 8, 4))               # 貂皮


def khan_cap(img):
    """汗冠：金锦圆顶(红毡在红色国家的印面上看不见)、红箍、宽宽一圈翻毛边(毛尖骨白)、顶上金珠垂一缕红缨。"""
    shade, over, rrect, ellipse = imf.shade, imf.over, imf.rrect, imf.ellipse
    over(img, shade(ellipse(cells(7, 8, 17, 20, pad=0)), imf.GILT, bevel=22, gloss=0.9, grain=0.15))   # 锦顶
    over(img, shade(rrect(cells(8, 13, 16, 13, pad=0.5), 3), FELT, bevel=4, gloss=0.8))               # 红箍
    over(img, shade(rrect(cells(5, 15, 19, 18, pad=0), 14), FUR, bevel=14, gloss=0.3, grain=0.35))     # 毛边
    for c in range(6, 19, 2):
        over(img, shade(rrect(cells(c, 15, c, 15, pad=2), 2), imf.BONE, bevel=2))
    over(img, shade(ellipse(cells(11, 5, 13, 7, pad=0.5)), imf.BRASS, bevel=8, gloss=1.0))            # 顶珠
    over(img, shade(rrect(cells(14, 7, 14, 10, pad=1.5), 3), imf.RED, bevel=3, grain=0.2))            # 红缨


def turban(img):
    """哈里发：骨白缠头巾(一道道斜褶)、前额一枚红宝石、顶上一弯金新月。"""
    shade, over, rrect, ellipse, sub, lines = imf.shade, imf.over, imf.rrect, imf.ellipse, imf.sub, imf.lines
    over(img, shade(ellipse(cells(9, 9, 15, 13, pad=0)), FELT, bevel=10, gloss=0.6))                    # 顶上红帽
    over(img, shade(ellipse(cells(5, 11, 19, 19, pad=0)), imf.BONE, bevel=24, gloss=0.7, grain=0.1))
    for k in range(3):                                                                                 # 斜褶
        y = gy(13 + k * 2)
        over(img, shade(lines([[(gx(6), y + 22), (gx(18), y - 10)]], 9), imf.SLATE, bevel=2, flat=True))
    over(img, shade(ellipse(cells(12, 15, 12, 16, pad=0.5)), imf.RED, bevel=5, gloss=1.0))
    moon = sub(ellipse(cells(9, 2, 15, 8, pad=0)), ellipse([gx(10) + 16, gy(2) - 8, gx(16) + 16, gy(8) - 8]))
    over(img, shade(moon, imf.GOLD, bevel=6, gloss=1.0))


def mukut(img):
    """印度王冠(穆库特)：层层收尖的金冠身、正中红宝石、两侧绿宝、顶上斜插一根孔雀翎。"""
    shade, over, poly, rrect, ellipse = imf.shade, imf.over, imf.poly, imf.rrect, imf.ellipse
    over(img, shade(rrect(cells(13, 3, 14, 9, pad=1), 3), FEATHER, bevel=3))                            # 翎杆
    over(img, shade(ellipse(cells(13, 2, 16, 5, pad=0)), FEATHER, bevel=6, gloss=0.8))                  # 翎眼
    over(img, shade(ellipse(cells(14, 3, 15, 4, pad=0.5)), SKY, bevel=4, gloss=1.0))
    body = poly([(gx(12.5), gy(6)), (gx(16), gy(11)), (gx(18), gy(19)), (gx(7), gy(19)), (gx(9), gy(11))])
    over(img, shade(body, imf.GOLD, bevel=20, gloss=1.0, grain=0.1))
    for row in (11, 15):
        over(img, shade(rrect(cells(8, row, 17, row, pad=0.5), 3), imf.BRASS, bevel=4, gloss=1.0))
    over(img, shade(ellipse(cells(12, 12, 13, 14, pad=0.5)), imf.RED, bevel=6, gloss=1.0))
    for c in (9, 16):
        over(img, shade(ellipse(cells(c, 16, c, 17, pad=1)), FEATHER, bevel=4, gloss=1.0))


def japan_kan(img):
    """日本天皇：十六瓣金菊(菊纹)。立缨冠缩到二十来个像素只剩一团黑影，菊纹一眼认得出"""
    shade, over, ellipse, lines = imf.shade, imf.over, imf.ellipse, imf.lines
    import math
    cx, cy = gx(12.5), gy(12.5)
    for k in range(16):                                                                                # 外圈花瓣
        a = k * math.pi / 8
        over(img, shade(lines([[(cx + math.cos(a) * 40, cy + math.sin(a) * 40), (cx + math.cos(a) * 92, cy + math.sin(a) * 92)]], 26),
                        imf.GOLD, bevel=6, gloss=1.0))
    for k in range(16):                                                                                # 瓣间暗缝
        a = (k + 0.5) * math.pi / 8
        over(img, shade(lines([[(cx + math.cos(a) * 50, cy + math.sin(a) * 50), (cx + math.cos(a) * 96, cy + math.sin(a) * 96)]], 5),
                        imf.AMBER, bevel=1, flat=True))
    over(img, shade(ellipse([cx - 40, cy - 40, cx + 40, cy + 40]), imf.BRASS, bevel=14, gloss=1.0))      # 花心


def feather_crown(img):
    """阿兹特克羽冠：一圈扇开的绿咬鹃尾羽(羽尖青蓝)、金额箍、箍上三枚红玉。"""
    shade, over, rrect, ellipse, lines = imf.shade, imf.over, imf.rrect, imf.ellipse, imf.lines
    import math
    cx, cy = gx(12.5), gy(17)
    for k in range(7):                                                                                 # 尾羽，从左到右扇开
        a = math.radians(155 - k * 21.7)
        tip = (cx + math.cos(a) * 150, cy - math.sin(a) * 150)
        mid = (cx + math.cos(a) * 95, cy - math.sin(a) * 95)
        over(img, shade(lines([[(cx, cy), mid]], 22), FEATHER, bevel=6, gloss=0.6))
        over(img, shade(lines([[mid, tip]], 20), SKY if k % 2 else FEATHER, bevel=6, gloss=0.8))
    over(img, shade(rrect(cells(6, 16, 18, 19, pad=0), 10), imf.GOLD, bevel=12, gloss=1.0, grain=0.1))  # 额箍
    for c in (8, 12, 16):
        over(img, shade(ellipse(cells(c, 17, c, 18, pad=1)), imf.RED, bevel=5, gloss=1.0))


def eagle_feathers(img):
    """奥吉布瓦：珠串头带(朱红、青蓝、骨白相间)，上插五根白底黑尖的鹰羽，中间那根最高。"""
    shade, over, rrect, ellipse, lines = imf.shade, imf.over, imf.rrect, imf.ellipse, imf.lines
    for c, top, lean in ((7, 9, -14), (10, 6, -6), (12.5, 3, 0), (15, 6, 6), (18, 9, 14)):           # 鹰羽
        x = gx(c) + 4
        over(img, shade(lines([[(x, gy(16)), (x + lean, gy(top + 3))]], 22), imf.BONE, bevel=6, gloss=0.8))
        over(img, shade(lines([[(x + lean * 0.85, gy(top + 3) + 6), (x + lean, gy(top))]], 22), imf.LACQ, bevel=4, gloss=0.6))
    over(img, shade(rrect(cells(5, 16, 19, 19, pad=0), 8), imf.BONE, bevel=8))                         # 头带
    for i, c in enumerate(range(6, 19, 2)):
        over(img, shade(rrect(cells(c, 17, c, 18, pad=0.5), 2), (imf.RED, SKY, imf.RED, FEATHER)[i % 4], bevel=3, gloss=0.8))


IRON_RING = ((158, 164, 170), (78, 84, 90), (16, 18, 20))      # 熟铁：外圈
GAUZE = ((128, 128, 138), (58, 58, 68), (14, 14, 20))             # 乌纱


def vassal_hat(img):
    """藩国国王的乌纱帽：圆顶后山、前低一阶的帽身、两侧椭圆短翅，帽正一块碧玉。不用金色。"""
    shade, over, rrect, ellipse = imf.shade, imf.over, imf.rrect, imf.ellipse
    for c0, c1 in ((4, 7), (17, 20)):                                                            # 短翅
        over(img, shade(ellipse(cells(c0, 13, c1, 15, pad=0)), GAUZE, bevel=6, gloss=1.0))
    over(img, shade(rrect(cells(9, 7, 15, 13, pad=0), 30), GAUZE, bevel=10, gloss=1.0))          # 后山
    over(img, shade(rrect(cells(8, 11, 16, 16, pad=0), 12), GAUZE, bevel=9, gloss=1.0))          # 帽身
    over(img, shade(rrect(cells(8, 17, 16, 17, pad=0), 3), imf.BONE, bevel=3, gloss=0.4))        # 帽口白边
    over(img, shade(rrect(cells(12, 13, 12, 14, pad=0), 4), imf.JADE, bevel=4, gloss=1.0))       # 帽正


def overlay(crown, metal=None):
    img = imf.canvas()
    imf.over(img, ef.shade(ef.ring(124, 104), metal or ef.GOLD, bevel=9))
    layer = imf.canvas()
    crown(layer)
    return imf.pixelize(imf.over(img, imf.inset(layer, 0.7, imf.C, imf.C + 2)))


# 冠：文件名 → 冠函数。marker.png 是最初那枚(华夏冕)，画法不动
CROWNS = {
    "marker.png": gold_crown,
    "marker_roma.png": western_crown,
    "marker_pope.png": papal_tiara,
    # 现代国家：只有环，印面上游戏里叠本国圆徽(见 EmperorMarkerRenderer)
    "marker_modern.png": lambda img: None,
    # 霸府时局里挟制天子的权臣
    "marker_minister.png": imf.obj_minister,
    # 称藩的国王(朝鲜、吴越一类，见 SubTianxia.StyledAsKing)：铁圈，不用旧铜
    "marker_vassal.png": vassal_hat,
    # 各文化谱系(见 EmperorMarkerRenderer.Crowns)
    "marker_youmu.png": khan_cap,
    "marker_arabic.png": turban,
    "marker_india.png": mukut,
    "marker_japan.png": japan_kan,
    "marker_aztec.png": feather_crown,
    "marker_ojibwe.png": eagle_feathers,
}


# 外圈不用旧铜的
RINGS = {"marker_vassal.png": IRON_RING}


def gauge(full):
    """权威环。full：金的一圈(游戏里按几成填)；否则是底下的暗槽，带里外两道黑边。"""
    n = 38
    img = Image.new("RGBA", (n, n))
    px = img.load()
    for y in range(n):
        for x in range(n):
            dx, dy = x + 0.5 - n / 2, y + 0.5 - n / 2
            r = (dx * dx + dy * dy) ** 0.5
            if 15.2 <= r < 18.0:
                if full:
                    # 受光照左上：外沿亮、里沿暗
                    lit = (-dx - dy) / (r * 1.414)
                    px[x, y] = (255, 236, 150, 255) if r >= 16.9 and lit > 0.2 else (206, 146, 44, 255) if r < 16.0 or lit < -0.6 else (248, 200, 78, 255)
                else:
                    px[x, y] = (64, 46, 36, 255)
            elif not full and 14.3 <= r < 19.0:
                px[x, y] = (16, 10, 8, 255)
    return img


def plate_frame():
    """原版样式国家铭牌(80×24，六角形)的金边，顺着底板的轮廓描：外一圈亮金、里一圈暗金。挟制天子的那一镇用。"""
    w, h = 80, 24
    # 底板上半各行左缘(第 1~11 行)，右缘、下半对称
    left = [25, 24, 23, 18, 17, 16, 15, 14, 13, 12, 11]
    rows = {y: (x, 78 - x) for k, x in enumerate(left) for y in (1 + k, 22 - k)}
    solid = {(x, y) for y, (a, b) in rows.items() for x in range(a, b + 1)}
    near = [(dx, dy) for dx in (-1, 0, 1) for dy in (-1, 0, 1) if dx or dy]
    img = Image.new("RGBA", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w):
            touches = any((x + dx, y + dy) in solid for dx, dy in near)
            if (x, y) not in solid and touches:
                px[x, y] = (255, 222, 116, 255) if y < h // 2 else (238, 184, 66, 255)
            elif (x, y) in solid and any((x + dx, y + dy) not in solid for dx, dy in near):
                px[x, y] = (190, 128, 36, 255)
    return img


def edict():
    img = imf.canvas()
    imf.obj_edict(img)
    return imf.pixelize(img)



# ───── 标记的动画(用户 2026-12-20 "动画灵动一点")：游戏里叠在标记上逐帧换(见 EmperorMarkerRenderer.Motion) ─────
# 都与 28 像素的标记同心：反光一帧 28 像素；小尖、影子、双剑、落尘画在 56 像素的框里(标记占正中 14~42)
FRAMES = 24          # 一圈 2 秒，每秒 12 帧
WIDE, AT = 56, 14    # 大框边长、标记在大框里的左上角


def _put(img, x, y, rgb, a=255):
    """像素图上叠一点(超出就不画)"""
    w, h = img.size
    if 0 <= x < w and 0 <= y < h:
        base = img.getpixel((x, y))
        k = a / 255.0
        out = tuple(round(rgb[i] * k + base[i] * (1 - k)) for i in range(3)) + (max(base[3], a),)
        img.putpixel((x, y), out)


def _strip(frames):
    w, h = frames[0].size
    sheet = Image.new("RGBA", (w * len(frames), h))
    for i, f in enumerate(frames):
        sheet.paste(f, (i * w, 0))
    return sheet


def glint():
    """铜环上一道反光：前四成多的时间沿环从左上扫到右下，其余时间歇着"""
    import math
    frames = []
    for f in range(FRAMES):
        img = Image.new("RGBA", (28, 28))
        p = f / FRAMES
        if p < 0.45:
            ang = -math.pi * 0.75 + p / 0.45 * math.pi * 1.6
            for k, (c, a) in enumerate((((255, 248, 214), 255), ((255, 248, 214), 230), ((255, 214, 96), 200),
                                        ((255, 214, 96), 140), ((255, 214, 96), 80))):
                b = ang - k * 0.13
                for r in (12.0, 13.0):
                    _put(img, round(13.5 + r * math.cos(b)), round(13.5 + r * math.sin(b)), c, a)
        frames.append(img)
    return _strip(frames)


def tip():
    """标记下面指着所在城的小尖(跟着标记浮)"""
    img = Image.new("RGBA", (WIDE, WIDE))
    for k, w in enumerate((3, 2, 1)):
        for dx in range(-w + 1, w):
            _put(img, AT + 14 + dx, AT + 28 + k, (60, 40, 24) if abs(dx) == w - 1 else (150, 104, 52))
    return img


def shadow():
    """地上的影子(不跟着浮)"""
    img = Image.new("RGBA", (WIDE, WIDE))
    for dx in range(-5, 6):
        _put(img, AT + 14 + dx, AT + 32, (40, 20, 16), 95 if abs(dx) < 5 else 50)
    return img


def swords():
    """御驾亲征：两把剑在印面后面交叉，剑尖伸出上方，剑柄露在下方，一道寒光沿剑身走"""
    import math
    outline, steel, edge, dark = (30, 26, 30), (196, 204, 216), (246, 248, 255), (128, 136, 152)
    guard, guard_dark, grip = (232, 180, 64), (150, 100, 30), (110, 56, 36)
    length = 44
    frames = []
    for f in range(FRAMES):
        t = f / FRAMES
        img = Image.new("RGBA", (WIDE, WIDE))
        for hx, hy, side, phase in ((AT - 3, AT + 31, 1, 0.0), (AT + 30, AT + 31, -1, 0.5)):
            ux, uy = side / math.sqrt(2), -1 / math.sqrt(2)
            nx, ny = -uy, ux
            shine = ((t * 2 + phase) % 1.0) * 1.6 * length
            cells = {}

            def put(s, w, c, z):
                key = (round(hx + ux * s + nx * w), round(hy + uy * s + ny * w))
                if key not in cells or cells[key][1] <= z:
                    cells[key] = (c, z)
            for s10 in range(0, length * 10, 4):
                s = s10 / 10
                if s < 1.5:                                                    # 剑首
                    put(s, 0, guard, 3); put(s, 0.7, guard_dark, 2)
                elif s < 6:                                                    # 剑柄
                    put(s, 0, grip, 3); put(s, 0.8, grip, 2)
                elif s < 7.6:                                                  # 护手
                    for w10 in range(-35, 40, 5):
                        put(s, w10 / 10, guard if w10 < 15 else guard_dark, 4)
                else:                                                          # 剑身，近尖处收窄
                    half = 1.0 if s < length - 3 else 0.4
                    lit = abs(s - shine) < 2.2
                    w = -half
                    while w <= half + 0.01:
                        c = edge if (w < 0 or lit) else steel
                        if w > 0.6 and not lit:
                            c = dark
                        put(s, w, c, 3)
                        w += 0.5
            for (x, y) in list(cells):
                for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    if (x + dx, y + dy) not in cells:
                        _put(img, x + dx, y + dy, outline, 200)
            for (x, y), (c, _) in cells.items():
                _put(img, x, y, c)
        frames.append(img)
    return _strip(frames)


def dust():
    """出行：标记身后左下落下的尘土，一阵阵往后飘、淡去"""
    frames = []
    for f in range(FRAMES):
        t = f / FRAMES
        img = Image.new("RGBA", (WIDE, WIDE))
        for i in range(3):
            q = (t * 2 + i / 3) % 1
            for dx in (0, 1):
                for dy in (0, 1):
                    _put(img, round(AT + 6 - q * 9) + dx, round(AT + 29 - q * 3) + dy, (236, 214, 180), int(230 * (1 - q)))
        frames.append(img)
    return _strip(frames)


def build():
    icons = {"marker_field.png": field()}
    for name, crown in CROWNS.items():
        icons[name] = overlay(crown, RINGS.get(name))
    icons["marker_gauge.png"] = gauge(False)
    icons["marker_gauge_fill.png"] = gauge(True)
    icons["marker_edict.png"] = edict()
    icons["marker_glint.png"] = glint()
    icons["marker_tip.png"] = tip()
    icons["marker_shadow.png"] = shadow()
    icons["marker_swords.png"] = swords()
    icons["marker_dust.png"] = dust()
    return icons


def tint(field_img, rgb):
    f = field_img.copy()
    px = f.load()
    r, g, b = rgb
    for y in range(f.height):
        for x in range(f.width):
            cr, cg, cb, ca = px[x, y]
            px[x, y] = (cr * r // 255, cg * g // 255, cb * b // 255, ca)
    return f


def preview(icons):
    """每种冠一行：四种国色放大 6 倍，右边是游戏里的大小(43 像素，最近邻)。"""
    k, real = 6, 43
    tints = [(200, 60, 50), (60, 110, 200), (230, 190, 60), (90, 160, 90), (235, 235, 235)]
    rows = list(CROWNS)
    cell = 28 * k + 8
    width = len(tints) * cell + len(tints) * (real + 6) + 12
    sheet = Image.new("RGBA", (width, len(rows) * cell), (74, 78, 68, 255))
    for j, name in enumerate(rows):
        for i, rgb in enumerate(tints):
            f = tint(icons["marker_field.png"], rgb)
            f.alpha_composite(icons[name])
            sheet.alpha_composite(f.resize((28 * k, 28 * k), Image.NEAREST), (i * cell + 4, j * cell + 4))
            sheet.alpha_composite(f.resize((real, real), Image.NEAREST),
                                  (len(tints) * cell + 8 + i * (real + 6), j * cell + (cell - real) // 2))
    sheet.save(os.path.join(HERE, "emperor_marker_preview.png"))


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    icons = build()
    only = [a for a in sys.argv[1:] if not a.startswith("--")]
    for name, im in icons.items():
        if not only or name in only:
            im.save(os.path.join(OUT, name))
    if not only or "plate_holder_frame.png" in only:
        plate_frame().save(os.path.join(imf.ROOT, "GameResources", "ui", "nameplates", "plate_holder_frame.png"))
    if "--preview" in sys.argv:
        preview(icons)
