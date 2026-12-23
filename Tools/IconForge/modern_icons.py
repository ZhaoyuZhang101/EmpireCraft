"""近代的图标(国情页、近代外交)：28×28 像素图，描一圈深边，同 shell_forge 的物件一套。由 shell_forge.main 一并导出。"""
from PIL import Image, ImageDraw


def rocket(d):
    d.polygon([(14, 2), (18, 8), (18, 20), (10, 20), (10, 8)], fill=(206, 204, 192)); d.rectangle([15, 8, 18, 20], fill=(150, 150, 142)); d.polygon([(14, 2), (18, 8), (10, 8)], fill=(178, 50, 38))
    d.rectangle([12, 10, 15, 13], fill=(70, 110, 140)); d.polygon([(10, 15), (6, 21), (10, 21)], fill=(178, 50, 38)); d.polygon([(18, 15), (22, 21), (18, 21)], fill=(128, 34, 26)); d.polygon([(11, 22), (17, 22), (14, 26)], fill=(236, 168, 60))


def plane(d):
    d.polygon([(14, 3), (16, 7), (16, 22), (12, 22), (12, 7)], fill=(150, 160, 156)); d.polygon([(12, 10), (2, 18), (2, 20), (12, 17)], fill=(120, 130, 126)); d.polygon([(16, 10), (26, 18), (26, 20), (16, 17)], fill=(92, 100, 98))
    d.polygon([(12, 20), (8, 24), (20, 24), (16, 20)], fill=(110, 120, 116)); d.rectangle([13, 7, 15, 10], fill=(80, 140, 170))


def atom(d):
    d.polygon([(6, 12), (9, 7), (19, 7), (22, 12), (20, 16), (8, 16)], fill=(214, 150, 70)); d.rectangle([10, 4, 18, 9], fill=(232, 190, 96)); d.rectangle([12, 16, 16, 22], fill=(206, 130, 60)); d.rectangle([8, 22, 20, 25], fill=(170, 96, 48)); d.rectangle([8, 12, 12, 15], fill=(240, 206, 120))


def globe(d):
    d.ellipse([3, 3, 24, 24], fill=(54, 96, 128)); d.polygon([(8, 6), (14, 5), (15, 10), (10, 14), (6, 11)], fill=(106, 140, 76)); d.polygon([(16, 13), (22, 12), (21, 18), (17, 21)], fill=(106, 140, 76)); d.arc([3, 3, 24, 24], 90, 200, fill=(34, 64, 92), width=2)


def tank(d):
    d.rectangle([3, 16, 24, 22], fill=(60, 62, 50)); d.rectangle([5, 13, 22, 17], fill=(104, 110, 72)); d.rectangle([9, 8, 18, 13], fill=(122, 128, 84)); d.rectangle([18, 10, 26, 11], fill=(90, 96, 64))
    for x in range(5, 24, 4): d.rectangle([x, 18, x + 1, 20], fill=(130, 130, 110))


def phone(d):
    d.rectangle([5,15,22,23],fill=(168,44,34)); d.rectangle([7,12,20,15],fill=(196,60,46)); d.rectangle([3,6,24,9],fill=(196,60,46)); d.rectangle([3,9,8,12],fill=(150,36,28)); d.rectangle([19,9,24,12],fill=(150,36,28)); d.ellipse([10,15,17,22],fill=(226,216,190)); d.ellipse([12,17,15,20],fill=(90,30,24))


def eye(d):
    d.polygon([(2,14),(8,8),(14,6),(20,8),(26,14),(20,20),(14,22),(8,20)],fill=(222,214,194)); d.ellipse([9,9,19,19],fill=(70,110,128)); d.rectangle([12,12,16,16],fill=(20,24,28)); d.rectangle([12,12,13,13],fill=(240,240,230))


def base(d):
    d.polygon([(3,22),(14,5),(25,22)],fill=(108,116,76)); d.polygon([(14,5),(25,22),(14,22)],fill=(82,88,58)); d.polygon([(10,22),(14,13),(18,22)],fill=(36,34,26)); d.rectangle([13,2,14,6],fill=(150,130,90)); d.rectangle([14,2,20,5],fill=(178,50,38))


def embassy(d):
    d.polygon([(3,11),(14,4),(25,11)],fill=(190,180,152)); d.rectangle([4,11,24,13],fill=(214,206,178)); [d.rectangle([x,14,x+2,21],fill=(214,206,178)) for x in(5,10,15,20)]; d.rectangle([3,22,25,24],fill=(170,160,134))


def hands(d):
    d.rectangle([2,11,9,18],fill=(52,70,100)); d.rectangle([18,11,25,18],fill=(110,44,36)); d.polygon([(9,11),(16,10),(19,14),(16,19),(9,18)],fill=(222,180,140)); d.polygon([(18,11),(13,12),(11,15),(15,18),(18,18)],fill=(196,148,110))


def fire(d):
    d.polygon([(14,2),(19,9),(22,15),(20,23),(14,26),(8,23),(6,15),(10,11),(11,6)],fill=(206,72,38)); d.polygon([(14,10),(18,17),(16,24),(11,24),(10,17)],fill=(240,180,70))


def veto(d):
    d.ellipse([3,3,24,24],fill=(170,44,34)); d.ellipse([7,7,20,20],fill=(46,30,26)); d.polygon([(6,8),(9,5),(22,19),(19,22)],fill=(170,44,34))


def baby(d):
    """襁褓里的婴儿(人物档案：诞下子嗣)"""
    d.ellipse([7,11,20,25],fill=(160,48,36)); d.ellipse([8,12,13,22],fill=(200,78,56)); d.rectangle([8,18,19,19],fill=(222,178,84)); d.ellipse([8,2,19,13],fill=(232,188,148))
    d.rectangle([12,2,15,4],fill=(44,34,28)); d.rectangle([11,7,11,8],fill=(44,34,28)); d.rectangle([16,7,16,8],fill=(44,34,28)); d.rectangle([13,10,14,10],fill=(160,48,36))


def bride(d):
    """盖头掀起的新娘(人物档案：纳后宫)"""
    d.ellipse([5,3,22,20],fill=(160,48,36)); d.rectangle([5,12,22,24],fill=(160,48,36)); d.rectangle([5,12,7,24],fill=(200,78,56)); d.ellipse([9,8,18,19],fill=(232,188,148)); d.rectangle([10,8,17,10],fill=(44,34,28))
    d.rectangle([11,13,12,13],fill=(44,34,28)); d.rectangle([15,13,16,13],fill=(44,34,28)); d.rectangle([13,17,14,17],fill=(160,48,36)); d.rectangle([5,23,22,24],fill=(222,178,84)); d.rectangle([11,2,16,4],fill=(222,178,84))


def make(paint):
    art = Image.new('RGBA', (28, 28))
    paint(ImageDraw.Draw(art))
    mask, out = art.split()[3], Image.new('RGBA', (28, 28))
    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)): out.paste((18, 14, 12, 255), (dx, dy), mask)
    out.paste(art, (0, 0), art)
    return out


ICONS = dict(rocket=rocket, plane=plane, atom=atom, globe=globe, tank=tank, phone=phone, eye=eye, base=base, embassy=embassy,
             hands=hands, fire=fire, veto=veto, baby=baby, bride=bride)


def export(folder):
    for name, paint in ICONS.items(): make(paint).save(folder / f'{name}.png')
