"""统一外壳与官署/天平/律法/制度四页的素材：图标(28×28，出自 imperial_forge 的物件)、朝堂底图。
用法：python Tools/IconForge/shell_forge.py  → GameResources/ui/shell/*.png
朝堂底图分两层：hall_<主题>.png 是殿宇，hall_tint.png 是红毯与御屏(灰阶，游戏里按国旗底色染)。"""
import inspect, math, os, pathlib, sys
from PIL import Image, ImageDraw
HERE = pathlib.Path(__file__).resolve().parent
os.chdir(HERE); sys.path.insert(0, str(HERE))
import imperial_forge as jf, company_forge as cf, doctrine_forge as df, modern_icons
OUT = HERE.parent.parent / 'GameResources/ui/shell'
ICONS = ('seal cash_coins banners envoy palace sentencing gentry edict bamboo military hu tablet compass crown brush ingots people market heat_flag '
         'token diet wheat water_wheel farmland broken_chain open_book cocoons book road_connect ding salt_pile whiteflag peaks sailboat minister '
         'temple calendar shield lock swords chain axe houses wall rifle_shells factory imperial_seal sword title phoenix keys party_affairs city '
         'anchor tower flag edification governance furnace loom locomotive factories bulb flask wine staff sun envoy list list_rows calligraphy '
         # 政制页、外交·革命页、国库·市场页(2026-12-20)
         'scales stamp heavy_works res_oil coins flag_map '
         # 国库·币制、预算页(2026-12-20)
         'paper_sheet powder_barrel '
         # 宋制几项制度(2026-12-22)
         'paper_money censor sealed_exam two_bureaus').split()
WESTERN = ('west_crown', 'latin_cross', 'great_helm', 'kite_shield')


def hall(theme, w=370, h=341):
    """theme: huaxia 红柱绿檐金砖；stone 石柱石地(其余文化)"""
    hx = theme == 'huaxia'
    base = Image.new('RGBA', (w, h), (34, 31, 25, 255)); d = ImageDraw.Draw(base)
    tint = Image.new('RGBA', (w, h), (0, 0, 0, 0)); t = ImageDraw.Draw(tint)
    cx, wall = w // 2, 62
    back, seam = ((46, 30, 22, 255), (40, 26, 19, 255)) if hx else ((50, 50, 52, 255), (43, 43, 46, 255))
    d.rectangle([0, 0, w, wall], fill=back)
    if hx:
        for x in range(0, w, 8): d.line([(x, 0), (x, wall)], fill=seam)
        d.rectangle([0, 0, w, 5], fill=(30, 52, 46, 255))
        for x in range(4, w, 12): d.rectangle([x, 1, x + 5, 3], fill=(58, 92, 78, 255))
    else:
        for y in range(8, wall, 9):
            d.line([(0, y), (w, y)], fill=seam)
            for x in range(0 if (y // 9) % 2 else 11, w, 22): d.line([(x, y), (x, y + 9)], fill=seam)
        d.rectangle([0, 0, w, 5], fill=(84, 82, 78, 255))
    d.rectangle([0, 6, w, 8], fill=(150, 116, 56, 255))
    for y in range(wall, h, 14):
        odd = (y - wall) // 14 % 2
        for i, x in enumerate(range(-14 if odd else 0, w, 28)):
            c = ((44, 41, 33, 255), (41, 38, 31, 255)) if hx else ((48, 48, 49, 255), (43, 43, 45, 255))
            d.rectangle([x, y, x + 27, y + 13], fill=c[(i + y // 14) % 2], outline=(33, 30, 24, 255))
    pil = ((108, 36, 26), (142, 56, 38), (72, 22, 16)) if hx else ((134, 130, 120), (164, 160, 148), (92, 89, 82))
    for x in (14, 74, w - 88, w - 28):
        d.rectangle([x, 9, x + 13, wall + 6], fill=pil[0]); d.rectangle([x, 9, x + 2, wall + 6], fill=pil[1])
        d.rectangle([x + 11, 9, x + 13, wall + 6], fill=pil[2])
        d.rectangle([x - 2, wall + 3, x + 15, wall + 9], fill=(96, 92, 80, 255), outline=(24, 22, 18, 255))
        d.rectangle([x - 1, 9, x + 14, 13], fill=(168, 130, 62, 255))
    for i in range(3):
        a, y = 66 + i * 16, wall - 2 + i * 9
        d.rectangle([cx - a, y, cx + a, y + 9], fill=(118 - i * 12, 112 - i * 12, 96 - i * 11, 255))
        d.line([(cx - a, y), (cx + a, y)], fill=(160, 152, 130, 255)); d.line([(cx - a, y + 9), (cx + a, y + 9)], fill=(28, 26, 21, 255))
    gold = (184, 142, 66, 255)
    d.rectangle([cx - 21, wall - 2, cx + 21, h], fill=gold); d.rectangle([cx - 30, 12, cx + 30, wall - 2], fill=gold)
    # 染色层：255 = 国旗底色的 0.72 倍，177 = 0.5 倍
    lit, dark = (255, 255, 255, 255), (177, 177, 177, 255)
    t.rectangle([cx - 18, wall - 2, cx + 18, h], fill=lit)
    for y in range(wall + 28, h, 22): t.polygon([(cx, y), (cx + 6, y + 6), (cx, y + 12), (cx - 6, y + 6)], outline=dark)
    t.rectangle([cx - 29, 13, cx + 29, wall - 3], fill=dark); t.rectangle([cx - 26, 15, cx + 26, wall - 3], fill=lit)
    # 御座(压在染色层上，单独一张)
    seat = Image.new('RGBA', (w, h), (0, 0, 0, 0)); s = ImageDraw.Draw(seat)
    s.ellipse([cx - 13, 16, cx + 13, 42], fill=(212, 168, 76, 255), outline=(90, 62, 24, 255))
    s.rectangle([cx - 19, 40, cx + 19, wall - 2], fill=(150, 108, 44, 255), outline=(58, 38, 16, 255))
    s.rectangle([cx - 15, 44, cx + 15, wall - 6], fill=gold)
    return base, tint, seat


def senate(w=330, h=236, cx=165, cy=74):
    """元老院议事厅(空席)：护墙、主席台长案、台前红毯、扇形阶梯；席位由游戏按在任元老画(Scripts/UI/Shell/SenateChart.cs，几何两边一致)"""
    im = Image.new('RGBA', (w, h), (30, 33, 30, 255)); d = ImageDraw.Draw(im)
    for y in range(cy - 8, h, 10):
        d.rectangle([0, y, w, y + 9], fill=(44, 38, 29, 255) if (y // 10) % 2 else (40, 35, 27, 255)); d.line([(0, y), (w, y)], fill=(31, 27, 21, 255))
        for x in range((y * 7) % 40 - 40, w, 40): d.line([(x, y), (x, y + 9)], fill=(31, 27, 21, 255))
    d.rectangle([0, 0, w, cy - 8], fill=(36, 50, 70, 255))
    for x in range(0, w, 12): d.line([(x, 0), (x, cy - 8)], fill=(30, 42, 60, 255))
    d.rectangle([0, 0, w, 4], fill=(22, 30, 42, 255)); d.rectangle([0, 5, w, 6], fill=(160, 124, 60, 255))
    d.rectangle([0, cy - 16, w, cy - 8], fill=(62, 44, 28, 255)); d.line([(0, cy - 16), (w, cy - 16)], fill=(120, 88, 48, 255))
    for rr, c in ((158, (24, 22, 18, 255)), (155, (52, 45, 34, 255))): d.pieslice([cx - rr, cy - rr, cx + rr, cy + rr], 3, 177, fill=c)
    for i in range(11):
        r = 58 + i * 9.4; d.arc([cx - r - 5, cy - r - 5, cx + r + 5, cy + r + 5], 3, 177, fill=(70, 60, 44, 255), width=1)
    for a in (40, 90, 140):
        x, y = math.cos(math.radians(a)), math.sin(math.radians(a)); d.line([(cx + x * 50, cy + y * 50), (cx + x * 157, cy + y * 157)], fill=(112, 34, 28, 255), width=7)
    d.pieslice([cx - 44, cy - 42, cx + 44, cy + 46], 0, 180, fill=(22, 20, 16, 255)); d.pieslice([cx - 44, cy - 44, cx + 44, cy + 44], 0, 180, fill=(112, 34, 28, 255))
    d.arc([cx - 41, cy - 41, cx + 41, cy + 41], 0, 180, fill=(190, 148, 70, 255))
    d.rectangle([0, cy - 9, w, cy - 3], fill=(26, 23, 18, 255)); d.rectangle([0, cy - 12, w, cy - 5], fill=(94, 64, 38, 255)); d.line([(0, cy - 12), (w, cy - 12)], fill=(150, 108, 60, 255))
    return im


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for name in dict.fromkeys(ICONS):
        obj = getattr(jf, 'obj_' + name)
        if sum(a.default is a.empty for a in inspect.signature(obj).parameters.values()) > 1:
            print('要参数，略过', name); continue
        jf.make_tab(obj).convert('RGBA').save(OUT / f'{name}.png')
    jf.make_tab(lambda i: jf.obj_helmet(i, jf.IRON, jf.RED)).convert('RGBA').save(OUT / 'helmet.png')
    jf.make_tab(cf.obj_money_bag).convert('RGBA').save(OUT / 'money_bag.png')
    jf.make_tab(cf.obj_stock_chart).convert('RGBA').save(OUT / 'stock_chart.png')
    # 西方王国的王位之争(2026-12-23)
    for name in WESTERN: jf.make_tab(getattr(df, 'obj_' + name)).convert('RGBA').save(OUT / f'{name}.png')
    # 天下窗口·播报页(2026-12-31)
    jf.make_tab(df.obj_bell).convert('RGBA').save(OUT / 'bell.png')
    # 等级会议里的市民(2026-12-23)
    jf.make_tab(cf.obj_shop_sign).convert('RGBA').save(OUT / 'shop_sign.png')
    modern_icons.export(OUT)
    for theme in ('huaxia', 'stone'):
        base, tint, seat = hall(theme); base.save(OUT / f'hall_{theme}.png')
    tint.save(OUT / 'hall_tint.png'); seat.save(OUT / 'hall_seat.png')
    senate().save(OUT / 'hall_senate.png')
    print(len(list(OUT.glob('*.png'))), 'files')


if __name__ == '__main__': main()
