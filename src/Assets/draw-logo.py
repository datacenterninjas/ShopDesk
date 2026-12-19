import math, cairocffi as cairo
from PIL import Image

TEAL = (0x0F/255, 0x6E/255, 0x56/255)
TEAL_DARK = (0x08/255, 0x50/255, 0x41/255)
MINT = (0x9F/255, 0xE1/255, 0xCB/255)
MINT_SOFT = (0xE1/255, 0xF5/255, 0xEE/255)
AMBER = (0xEF/255, 0x9F/255, 0x27/255)
WHITE = (1, 1, 1)

def rrect(c, x, y, w, h, r):
    c.new_sub_path()
    c.arc(x + w - r, y + r, r, -math.pi / 2, 0)
    c.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
    c.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
    c.arc(x + r, y + r, r, math.pi, 3 * math.pi / 2)
    c.close_path()

def draw(size, path):
    s = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size)
    c = cairo.Context(s)
    c.scale(size, size)
    small = size <= 24
    # background tile
    rrect(c, 0.02, 0.02, 0.96, 0.96, 0.22)
    c.set_source_rgb(*TEAL); c.fill()
    # printed sheet coming up out of the printer
    sx, sy, sw, sh = 0.25, 0.12 if not small else 0.14, 0.50, 0.52
    c.move_to(sx, sy)
    fold = 0.0 if small else 0.11
    c.line_to(sx + sw - fold, sy)
    c.line_to(sx + sw, sy + fold)
    c.line_to(sx + sw, sy + sh)
    c.line_to(sx, sy + sh)
    c.close_path()
    c.set_source_rgb(*WHITE); c.fill()
    if fold:
        c.move_to(sx + sw - fold, sy); c.line_to(sx + sw - fold, sy + fold); c.line_to(sx + sw, sy + fold); c.close_path()
        c.set_source_rgb(*MINT); c.fill()
    if not small:
        # Malayalam "ka" for Kannan, on the sheet
        c.select_font_face("Manjari", cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_BOLD)
        c.set_font_size(0.37)
        xb, yb, tw, th, _, _ = c.text_extents("ക")
        cx, cy = sx + sw / 2, 0.335
        c.move_to(cx - tw / 2 - xb, cy - th / 2 - yb)
        c.set_source_rgb(*TEAL); c.show_text("ക")
    # printer body
    rrect(c, 0.12, 0.55, 0.76, 0.30, 0.08)
    c.set_source_rgb(*MINT_SOFT); c.fill()
    # output slot
    rrect(c, 0.22, 0.605, 0.56, 0.05, 0.025)
    c.set_source_rgb(*TEAL_DARK); c.fill()
    # sheet continues into the slot
    c.rectangle(sx, 0.55, sw, 0.078)
    c.set_source_rgb(*WHITE); c.fill()
    # status light
    c.arc(0.76, 0.76, 0.045 if not small else 0.06, 0, 2 * math.pi)
    c.set_source_rgb(*AMBER); c.fill()
    s.write_to_png(path)

sizes = [16, 24, 32, 48, 64, 128, 256]
for n in sizes:
    draw(n, f"/home/claude/logo/logo-{n}.png")
draw(1024, "/home/claude/logo/logo-preview.png")
imgs = [Image.open(f"/home/claude/logo/logo-{n}.png").convert("RGBA") for n in sizes]
imgs[-1].save("/home/claude/shopdesk/src/Assets/app.ico", format="ICO", sizes=[(n, n) for n in sizes],
              append_images=imgs[:-1], bitmap_format="bmp")
Image.open("/home/claude/logo/logo-256.png").save("/home/claude/shopdesk/src/Assets/logo.png")
ico = Image.open("/home/claude/shopdesk/src/Assets/app.ico")
print("ico sizes:", sorted(ico.info.get("sizes", [])))
