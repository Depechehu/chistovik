"""Рисует assets/icon.ico для «Чистовика» (нужен Pillow: pip install pillow).

Концепт: «чистовик» — белый лист на индиго-градиенте с загнутым уголком,
галочкой и искрой. Свежая, оригинальная иконка обновления 2.0.
"""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "assets" / "icon.ico"
PREVIEW = ROOT / "assets" / "icon-preview.png"
S = 1024
MARGIN = 44


def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(3))


def make_gradient():
    img = Image.new("RGBA", (S, S))
    draw = ImageDraw.Draw(img)
    top = (129, 140, 248)     # светлый индиго
    mid = (99, 102, 241)      # индиго
    bottom = (55, 48, 163)    # глубокий индиго
    for y in range(S):
        t = y / (S - 1)
        if t < 0.5:
            c = lerp(top, mid, t / 0.5)
        else:
            c = lerp(mid, bottom, (t - 0.5) / 0.5)
        draw.line([(0, y), (S, y)], fill=c + (255,))
    return img


def rounded_mask(size, box, radius):
    mask = Image.new("L", size, 0)
    ImageDraw.Draw(mask).rounded_rectangle(box, radius=radius, fill=255)
    return mask


def star_points(cx, cy, outer, inner_ratio=0.3, rotation=0.0):
    import math
    pts = []
    for i in range(8):
        ang = math.radians(rotation + i * 45)
        r = outer if i % 2 == 0 else outer * inner_ratio
        pts.append((cx + r * math.cos(ang), cy + r * math.sin(ang)))
    return pts


def make_icon():
    canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    grad = make_gradient()
    outer_mask = rounded_mask((S, S), [MARGIN, MARGIN, S - MARGIN, S - MARGIN], 236)
    canvas.paste(grad, (0, 0), outer_mask)

    # мягкое световое пятно вверху
    glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse([-180, -320, 760, 380], fill=(255, 255, 255, 40))
    glow.putalpha(Image.composite(glow.getchannel("A"), Image.new("L", (S, S), 0), outer_mask))
    canvas = Image.alpha_composite(canvas, glow)
    d = ImageDraw.Draw(canvas, "RGBA")

    # лист «чистовика»: тень, тело, загнутый уголок
    paper = [292, 214, 740, 822]
    d.rounded_rectangle([paper[0] + 18, paper[1] + 26, paper[2] + 18, paper[3] + 26], radius=52, fill=(30, 27, 75, 90))
    d.rounded_rectangle(paper, radius=52, fill=(255, 255, 255, 255))

    # загнутый уголок (верхний правый)
    fold = 118
    d.polygon([(paper[2] - fold, paper[1]), (paper[2], paper[1]), (paper[2], paper[1] + fold)], fill=(224, 231, 255, 255))
    d.line([(paper[2] - fold, paper[1]), (paper[2] - fold, paper[1] + fold), (paper[2], paper[1] + fold)], fill=(165, 180, 252, 255), width=10, joint="curve")

    # строки текста на листе
    line_color = (165, 180, 252, 255)
    for i, (y, w) in enumerate([(388, 286), (470, 232), (552, 268)]):
        d.rounded_rectangle([paper[0] + 68, y, paper[0] + 68 + w, y + 30], radius=15, fill=line_color)

    # бирюзовая галочка внизу листа
    check = [(paper[0] + 86, 690), (paper[0] + 152, 752), (paper[0] + 286, 622)]
    d.line(check, fill=(13, 148, 136, 255), width=46, joint="curve")
    for pt in check:
        r = 23
        d.ellipse([pt[0] - r, pt[1] - r, pt[0] + r, pt[1] + r], fill=(13, 148, 136, 255))

    # искра справа сверху
    d.polygon(star_points(762, 258, 88, 0.3, -90), fill=(255, 255, 255, 250))
    d.ellipse([806, 432, 842, 468], fill=(255, 255, 255, 210))

    # финальная маска
    result = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    result.paste(canvas, (0, 0), outer_mask)
    return result


def main():
    icon = make_icon()
    OUT.parent.mkdir(parents=True, exist_ok=True)
    icon.save(PREVIEW)
    icon.resize((256, 256), Image.LANCZOS).save(
        OUT,
        format="ICO",
        sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)],
    )
    print("Saved", OUT, OUT.stat().st_size, "bytes")


if __name__ == "__main__":
    main()
