"""公司、商号的图标(用户 2026-11-29 "公司也要做到图文并茂啊")。

画法同 imperial_forge 的谋划/神力图标：256 画布写实绘制 → 像素化 28×28、1px 纯黑描边、右下投影，可带角标。
行业图标直接用 imperial_forge 已出的 ui/icons/factories/<门类>.png，这里只补：
  · 企业形态：商号(招牌)、公司(厂房)、有限公司(股票)、集团(楼群)；
  · 性质小标：官办/国企(官印)、私营(钱币)、财阀(楼群)、外资(钱币外流)、皇商(招牌加冕)、特许公司(汽船加印)；
  · 公司窗口各页：产业格局、势力、城市、名录、财富榜、股市；
  · 动作：捐纳助饷、抄没家产；东家、靠山、商税、借给国库、军需订单；
  · 神力栏「公司」按钮(点地图上的城或厂区打开公司窗口)、特许公司的门类图标。

输出 GameResources/ui/icons/company/<名>.png、ui/icons/godpowers/companies.png、ui/icons/factories/charter.png。
用法: python Tools/IconForge/company_forge.py [--preview]   (只写本脚本的图，不动别的图标)
"""
import os
import sys

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import imperial_forge as F  # noqa: E402

shade, over, poly, ellipse, rrect, sub, lines, union = (
    F.shade, F.over, F.poly, F.ellipse, F.rrect, F.sub, F.lines, F.union)
BRASS, GOLD, STEEL, IRON, PARCH, WOOD, RED, LACQ, BONE = (
    F.BRASS, F.GOLD, F.STEEL, F.IRON, F.PARCH, F.WOOD, F.RED, F.LACQ, F.BONE)
GILT, AMBER, OCHRE = F.GILT, F.AMBER, F.OCHRE


def obj_shop_sign(img):
    """商号：横木上挂一块黑漆金边的竖招牌，牌面三道金字划，下坠一束红穗。"""
    over(img, shade(rrect([30, 26, 226, 44], 6), WOOD, bevel=5, grain=0.4))
    for x in (96, 160):
        over(img, shade(rrect([x - 4, 40, x + 4, 64], 2), BRASS, bevel=2))
    over(img, shade(rrect([78, 60, 178, 206], 6), GILT, bevel=8, gloss=0.9))
    over(img, shade(rrect([88, 70, 168, 196], 4), LACQ, bevel=6, grain=0.2))
    for y in (88, 122, 156):
        over(img, shade(rrect([112, y, 144, y + 18], 3), GILT, bevel=3, gloss=1.0))
    over(img, shade(lines([[(128, 206), (128, 226)]], 6), RED, bevel=2, flat=True))
    over(img, shade(poly([(116, 222), (140, 222), (148, 246), (108, 246)]), RED, bevel=4, gloss=0.5))


def obj_share_cert(img):
    """有限公司：一张旧纸股票，旧铜花边，中间横线几道，右下一方朱印。"""
    over(img, shade(rrect([28, 44, 228, 212], 6), PARCH, bevel=8, grain=0.5))
    over(img, shade(sub(rrect([38, 54, 218, 202], 4), rrect([48, 64, 208, 192], 3)), BRASS, bevel=3, gloss=0.8))
    over(img, shade(rrect([70, 78, 186, 96], 3), LACQ, bevel=2))
    over(img, shade(lines([[(70, 122), (186, 122)], [(70, 146), (160, 146)], [(70, 170), (140, 170)]], 6), STEEL,
                    bevel=1, flat=True))
    over(img, shade(rrect([154, 150, 198, 194], 4), RED, bevel=5, gloss=0.5))
    over(img, shade(sub(rrect([162, 158, 190, 186], 3), rrect([170, 166, 182, 178], 2)), BONE, bevel=1, flat=True))


def obj_skyline(img):
    """集团：高低三座楼(枪灰、骨白、黑铁)，窗格旧铜，楼顶一根旗杆。"""
    for x0, top, pal in ((30, 104, STEEL), (92, 40, BONE), (164, 82, IRON)):
        over(img, shade(rrect([x0, top, x0 + 64, 222], 3), pal, bevel=8, grain=0.3))
        for wy in range(top + 18, 206, 26):
            for wx in (x0 + 12, x0 + 36):
                over(img, shade(rrect([wx, wy, wx + 16, wy + 14], 2), BRASS, bevel=2, gloss=0.8))
    over(img, shade(rrect([122, 14, 128, 44], 2), IRON, bevel=2))
    over(img, shade(poly([(128, 14), (160, 22), (128, 30)]), RED, bevel=3))


def obj_stock_chart(img):
    """股市：深底板上一排高低柱(枪灰到旧铜)，一道血红折线向右上挑起，箭头指天。"""
    over(img, shade(rrect([24, 40, 232, 224], 8), LACQ, bevel=8, grain=0.2))
    for k, h in enumerate((44, 70, 58, 100, 128)):
        x0 = 44 + k * 36
        over(img, shade(rrect([x0, 206 - h, x0 + 22, 206], 2), BRASS if k >= 3 else STEEL, bevel=4, gloss=0.7))
    over(img, shade(lines([[(46, 160), (90, 132), (126, 146), (168, 96), (204, 64)]], 10), RED, bevel=3, gloss=0.8))
    over(img, shade(poly([(214, 50), (214, 86), (182, 58)]), RED, bevel=4, gloss=0.8))


def obj_money_bag(img):
    """财富：系红绳的赭布钱袋，袋口露出金币，脚边两枚方孔钱。"""
    bag = union(ellipse([44, 92, 212, 236]), poly([(96, 100), (160, 100), (176, 60), (80, 60)]))
    over(img, shade(bag, OCHRE, bevel=14, grain=0.5))
    over(img, shade(rrect([88, 88, 168, 102], 6), RED, bevel=4, gloss=0.6))
    over(img, shade(ellipse([92, 34, 164, 70]), GILT, bevel=6, gloss=1.0))
    over(img, shade(sub(ellipse([116, 150, 160, 194]), rrect([132, 166, 144, 178], 1)), GILT, bevel=5, gloss=0.9))


def obj_owner(img):
    """东家：圆顶小帽(瓜皮帽)、骨白面、旧铜算盘横在胸前。"""
    over(img, shade(union(ellipse([60, 132, 196, 268]), rrect([60, 196, 196, 240], 10)), LACQ, bevel=10, grain=0.3))
    over(img, shade(ellipse([86, 54, 170, 144]), BONE, bevel=10, gloss=0.4))
    over(img, shade(sub(ellipse([82, 34, 174, 110]), rrect([70, 82, 186, 120], 0)), LACQ, bevel=8, gloss=0.6))
    over(img, shade(ellipse([120, 26, 136, 42]), RED, bevel=3))
    over(img, shade(rrect([44, 176, 212, 214], 4), WOOD, bevel=5, grain=0.4))
    for x in range(58, 204, 20):
        over(img, shade(lines([[(x, 180), (x, 210)]], 3), BRASS, bevel=1, flat=True))
        over(img, shade(ellipse([x - 7, 184, x + 7, 198]), GILT, bevel=2, gloss=0.9))


# 名 → (器物, 角标)
ICONS = {
    # 企业形态
    "form_shop": (obj_shop_sign, None),
    "form_firm": (F.obj_factory, None),
    "form_corp": (obj_share_cert, None),
    "form_group": (obj_skyline, None),
    # 性质
    "tag_state": (F.obj_seal, None),
    "tag_private": (F.obj_coins, None),
    "tag_group": (obj_skyline, "star"),
    "tag_foreign": (F.obj_cash_coins, "arrow"),
    "tag_licensed": (obj_shop_sign, "crown"),
    "tag_charter": (F.obj_steamship, "seal"),
    # 公司窗口各页
    "page_landscape": (F.obj_factory, "up"),
    "page_influence": (F.obj_scales, None),
    "page_cities": (F.obj_city, None),
    "page_registry": (F.obj_list, None),
    "page_rich": (obj_money_bag, None),
    "page_stocks": (obj_stock_chart, None),
    # 东家与钱
    "owner": (obj_owner, None),
    "patron": (obj_owner, "seal"),
    "tax": (F.obj_cash_coins, "up"),
    "lent": (obj_share_cert, "arrow"),
    "war_orders": (F.obj_powder_barrel, "war"),
    # 动作
    "act_donate": (obj_money_bag, "up"),
    "act_confiscate": (obj_money_bag, "cross"),
}


def build():
    out = {}
    for name, (obj, badge) in ICONS.items():
        out[f"GameResources/ui/icons/company/{name}.png"] = F.make_plot(obj, badge)
    out["GameResources/ui/icons/godpowers/companies.png"] = F.make_plot(obj_shop_sign, "arrow")
    out["GameResources/ui/icons/factories/charter.png"] = F.make_plot(F.obj_steamship, None)
    return out


if __name__ == "__main__":
    icons = build()
    for path, im in icons.items():
        full = os.path.join(ROOT, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        im.save(full)
    if "--preview" in sys.argv:
        ims = list(icons.items())
        cols, k = 9, 4
        W = F.PIXEL * k + 8
        sheet = Image.new("RGBA", (cols * W, ((len(ims) + cols - 1) // cols) * W), (74, 78, 68, 255))
        for i, (_, im) in enumerate(ims):
            sheet.alpha_composite(im.resize((F.PIXEL * k, F.PIXEL * k), Image.NEAREST), ((i % cols) * W + 4, (i // cols) * W + 4))
        sheet.save(os.path.join(HERE, "company_preview.png"))
    print("wrote", len(icons))
