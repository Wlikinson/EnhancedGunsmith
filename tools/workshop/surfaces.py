"""Deterministic albedo maps for the workbench. No game textures or screenshots."""
from pathlib import Path
import math
import random

import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter

rng = np.random.default_rng(71)
r = random.Random(712)


def noise(size, x, y):
    field = rng.normal(size=(y, x)).astype('f')
    return np.asarray(Image.fromarray(field).resize(size, Image.Resampling.BICUBIC))


def surface(size, base, grain=6, wood=False):
    w, h = size
    dirt = noise(size, 12, 10) * 7 + noise(size, 48, 32) * 4 + noise(size, 170, 128) * 3
    if wood:
        dirt += noise(size, 12, 700) * 8 + noise(size, 46, 300) * 5
    dirt += rng.normal(size=(h, w)) * grain
    return Image.fromarray(np.clip(np.array(base) + dirt[:, :, None], 0, 255).astype('uint8'))


def font(s, face='consolab'):
    return ImageFont.truetype(str(Path('C:/Windows/Fonts') / (face + '.ttf')), s)


def wear(im, count):
    d = ImageDraw.Draw(im, 'RGBA')
    w, h = im.size
    for _ in range(count):
        x, y = r.randrange(w), r.randrange(h)
        a, length = r.random() * 6.28, r.expovariate(1 / 22)
        col = r.choice([(8, 7, 4, 80), (230, 208, 165, 52), (34, 25, 19, 64)])
        d.line((x, y, x + math.cos(a) * length, y + math.sin(a) * length), col, r.choice([1, 1, 2]))
    for _ in range(count // 5):
        x, y = r.randrange(w), r.randrange(h)
        for j in range(r.randint(4, 14)):
            xx, yy = x + r.gauss(0, 9), y + r.gauss(0, 9)
            t = r.uniform(.4, 2.4)
            d.ellipse((xx-t, yy-t, xx+t, yy+t), (35, 20, 5, r.randrange(20, 90)))
    return im


def chart():
    im = surface((1024, 700), (193, 177, 142), 7)
    d = ImageDraw.Draw(im, 'RGBA')
    ink, red = (46, 44, 33), (130, 52, 35)
    d.rectangle((24, 24, 1000, 676), outline=ink, width=3)
    d.text((45, 34), 'ТАБЛИЦА  /  ОБРАЗЦЫ', ink, font(43, 'ARIALNB'))
    d.text((692, 43), 'ОТДЕЛ  04     Л. 17', ink, font(26))
    for i, name in enumerate(['Г-11', 'К-38', 'АП-6', 'С-92', 'М-17', 'А-08', 'Р-15', 'Т-54']):
        y = 125 + i * 65
        d.line((24, y - 32, 999, y - 32), ink, 2)
        d.text((48, y - 16), f'{i+1:02d}    {name}', ink, font(28))
        length, rad = r.randrange(105, 263), r.randrange(12, 21)
        x = 292
        d.rectangle((x, y-rad, x+length, y+rad), (80, 66, 42), ink, width=3)
        d.line((x+2, y-rad+6, x+length-2, y-rad+6), (172, 140, 84), 4)
        d.line((x+10, y-rad, x+10, y+rad), ink, 4)
        d.polygon([(x+length, y-rad+4), (x+length+34, y-rad+6), (x+length+66, y),
                   (x+length+34, y+rad-6), (x+length, y+rad-4)], ink)
        d.text((685, y-16), f'ОБР. {r.randrange(20,98)}    /   {i+13}', ink, font(25))
    for x in (254, 650):
        d.line((x, 93, x, 613), ink, 2)
    d.ellipse((265, 286, 533, 366), outline=(34, 52, 73), width=6)
    d.line((24, 613, 1000, 613), ink, 2)
    d.text((45, 630), 'МАСТЕРСКАЯ      •      УЧАСТОК  Б', ink, font(23))
    d.rectangle((788, 625, 974, 663), outline=red, width=3)
    d.text((803, 629), 'ПРОВЕРЕНО', red, font(27))
    return wear(im, 320)


def bench():
    im = surface((2048, 1024), (116, 86, 59), 10, True)
    d = ImageDraw.Draw(im, 'RGBA')
    for y in range(45, 1024, 126):
        d.line((0, y-1, 2048, y-1), (233, 194, 132, 86), width=2)
        d.line((0, y+1, 2048, y+1), (14, 11, 9, 210), width=3)
        for x in (368, 1660):
            d.ellipse((x, y+14, x+9, y+23), (25, 19, 14, 185), (143, 112, 78))
    for _ in range(31):
        x, y = r.randrange(2048), r.randrange(1024)
        d.ellipse((x, y, x+88, y+82), outline=(39, 24, 13, 70), width=3)
    return wear(im, 4300)


def mat():
    im = surface((2048, 1024), (75, 82, 73), 8)
    d = ImageDraw.Draw(im, 'RGBA')
    for i in range(3):
        t = 10 + 5*i
        d.rounded_rectangle((t, t, 2047-t, 1023-t), 22, outline=(25, 27, 24, 150), width=3)
    for x in range(64, 2000, 48):
        d.line((x, 76, x, 948), (202, 203, 174, 49 if (x-64) % 240 == 0 else 21))
    for y in range(84, 968, 48):
        d.line((64, y, 1984, y), (202, 203, 174, 45 if (y-84) % 240 == 0 else 21))
    for x in range(64, 1985, 6):
        a = x - 64
        d.line((x, 34, x, 50 if a % 48 == 0 else 41), (216, 207, 172, 155), 2)
        if a % 96 == 0:
            d.text((x-7, 54), str(a//48), (198, 195, 167, 155), font(16))
    for x, y in [(70,104), (1978,104), (70,918), (1978,918)]:
        d.line((x-17,y,x+17,y), (218, 202, 163, 180), 3)
        d.line((x,y-17,x,y+17), (218, 202, 163, 180), 3)
    d.text((115, 862), 'УЧАСТОК   /   06', (189, 181, 131, 140), font(33, 'ARIALNB'))
    d.text((117, 909), 'МЕХАНИЧЕСКИЙ ЦЕХ     •     1986', (174, 168, 138, 130), font(19))
    for x, y in [(1700, 710), (1690, 714), (285, 135)]:
        d.arc((x, y, x+130, y+130), 15, 310, (10, 9, 5, 70), 5)
    return wear(im, 2900)


def wall():
    im = surface((2048, 1024), (90, 82, 68), 10)
    d = ImageDraw.Draw(im, 'RGBA')
    for _ in range(460):
        x = r.randrange(2048)
        y = r.randrange(1024)
        d.line((x, y, x+r.uniform(-2, 2), y+r.expovariate(1/48)), (25, 18, 8, 29), r.randint(1, 6))
    for x in range(65, 2048, 460):
        d.line((x, 0, x, 1024), (23, 23, 19, 132), 4)
        d.line((x+4, 0, x+4, 1024), (195, 174, 137, 72), 2)
    return wear(im, 1700)


def label():
    im = surface((512, 256), (186, 164, 104))
    d = ImageDraw.Draw(im)
    d.rectangle((10, 10, 502, 246), outline='#423a27', width=6)
    d.text((32, 16), 'МАСЛО', '#323223', font(95, 'ARIALNB'))
    d.text((33, 139), 'М-8   •   0,5 Л', '#70291a', font(46))
    d.line((34, 207, 474, 207), '#423a27', 10)
    return wear(im, 200)


def maps():
    return {'planks': bench(), 'mat': mat(), 'chart': chart(), 'wall': wall(), 'label': label(),
            'enamel': wear(surface((512, 512), (66, 82, 70), 6), 670),
            'steel': wear(surface((512, 512), (95, 102, 102), 5, True), 540),
            'vise': wear(surface((512, 512), (58, 90, 104), 9), 830)}
