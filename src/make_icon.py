# Draws app.ico: a chat bubble floating over a see-through window. Each size is drawn on its
# own pixel grid instead of being shrunk, so the small tray sizes stay crisp.  (needs Pillow)
import sys
from PIL import Image, ImageDraw
SS = 8
def draw(n):
    u = n / 32; p = lambda v: round(v * u) * SS                    # snap to whole pixels
    im = Image.new('RGBA', (n * SS, n * SS), (0, 0, 0, 0))
    r = max(1, round(1.6 * u)) * SS; line = max(1, round(1.6 * u)) * SS
    L, T, R, B = p(1), p(2), p(24), p(20)                           # see-through window behind
    grey = (158, 154, 144, 255)
    back = Image.new('RGBA', im.size, (0, 0, 0, 0)); d = ImageDraw.Draw(back)
    d.rounded_rectangle((L, T, R - 1, B - 1), r, fill=grey)
    top = line * 2 if n >= 24 else line
    d.rectangle((L + line, T + top, R - 1 - line, B - 1 - line), fill=(120, 117, 109, 90))
    l, t, rr, b = p(9), p(10), p(31), p(26); tail = p(5)            # bubble in front
    mask = Image.new('L', im.size, 0); m = ImageDraw.Draw(mask)
    m.rounded_rectangle((l, t, rr - 1, b - 1), r, fill=255)
    m.polygon([(l + p(4), b - 1), (l + p(4), b + tail), (l + p(4) + tail, b - 1)], fill=255)
    g = max(1, round(1.5 * u)) * SS                                 # clear gap so the shapes read apart
    ImageDraw.Draw(back).rectangle((l - g, t - g, rr + g, b + g), fill=(0, 0, 0, 0))
    im.alpha_composite(back)
    im.paste((224, 122, 88, 255), (0, 0), mask)
    d = ImageDraw.Draw(im); h = max(1, round(2 * u)) * SS           # lines of text
    if n >= 20:
        for y, x2 in ((14, 26), (19, 21)): d.rectangle((p(13), p(y), p(x2) - 1, p(y) + h - 1), fill=(255, 246, 240, 255))
    else:
        d.rectangle((p(13), p(16), p(26) - 1, p(16) + h - 1), fill=(255, 246, 240, 255))
    return im.resize((n, n), Image.BOX)
sizes = [16, 20, 24, 28, 32, 40, 48, 64, 128, 256]
ims = [draw(n) for n in sizes]
ims[-1].save(sys.argv[1], format='ICO', sizes=[(n, n) for n in sizes], append_images=ims[:-1])
if len(sys.argv) > 2:
    s = Image.new('RGB', (1000, 420), (32, 32, 32)); ImageDraw.Draw(s).rectangle((0, 210, 1000, 420), fill=(238, 238, 238))
    for y in (10, 220):
        s.paste(ims[-2].resize((190, 190), Image.LANCZOS), (10, y), ims[-2].resize((190, 190), Image.LANCZOS)); x = 215
        for i in ims[:7]:
            z = i.resize((i.width * 4, i.height * 4), Image.NEAREST) if i.width <= 28 else i; s.paste(z, (x, y + 20), z); s.paste(i, (x, y + 150), i); x += z.width + 16
    s.save(sys.argv[2])
