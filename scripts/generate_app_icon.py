from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "Flafyo.App" / "Assets"
ASSETS.mkdir(parents=True, exist_ok=True)
S = 512

# FLAFYO Gaming Tech mark: instant translation + gaming controls.
# Deep navy rounded-square base with a cyan-to-violet neon rim.
base = Image.new("RGBA", (S, S), (0, 0, 0, 0))
mask = Image.new("L", (S, S), 0)
md = ImageDraw.Draw(mask)
md.rounded_rectangle((20, 20, S - 20, S - 20), radius=112, fill=255)

bg = Image.new("RGBA", (S, S))
px = bg.load()
for y in range(S):
    for x in range(S):
        t = max(0.0, min(1.0, (x * 0.55 + y * 0.45) / (S - 1)))
        px[x, y] = (int(7 + 20 * t), int(12 + 5 * t), int(30 + 48 * t), 255)
base.paste(bg, (0, 0), mask)

# Neon glow behind the translation symbol.
glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
gd = ImageDraw.Draw(glow)
gd.rounded_rectangle((82, 74, 430, 300), radius=76, fill=(40, 166, 255, 175))
gd.rounded_rectangle((154, 150, 430, 330), radius=66, fill=(145, 70, 255, 165))
glow = glow.filter(ImageFilter.GaussianBlur(32))
base.alpha_composite(glow)

# Two overlapping speech panels represent live text recognition and translation.
bubbles = Image.new("RGBA", (S, S), (0, 0, 0, 0))
bd = ImageDraw.Draw(bubbles)
bd.rounded_rectangle((66, 70, 360, 258), radius=58,
                     fill=(17, 31, 65, 255), outline=(55, 205, 255, 255), width=13)
bd.polygon([(116, 235), (105, 298), (190, 250)], fill=(55, 205, 255, 255))
bd.rounded_rectangle((166, 128, 448, 306), radius=54,
                     fill=(28, 24, 69, 255), outline=(164, 104, 255, 255), width=13)
bd.polygon([(358, 286), (412, 338), (411, 278)], fill=(164, 104, 255, 255))

# Crisp text strokes inside both bubbles (language-neutral, no tiny lettering).
bd.rounded_rectangle((112, 126, 292, 145), radius=9, fill=(218, 247, 255, 255))
bd.rounded_rectangle((112, 168, 260, 187), radius=9, fill=(102, 202, 255, 255))
bd.rounded_rectangle((218, 183, 396, 202), radius=9, fill=(245, 236, 255, 255))
bd.rounded_rectangle((218, 224, 370, 243), radius=9, fill=(190, 151, 255, 255))

# Small opposing arrows between the panels communicate instant translation.
bd.line([(294, 156), (342, 156), (330, 143)], fill=(104, 224, 255, 255), width=10)
bd.line([(342, 156), (330, 169)], fill=(104, 224, 255, 255), width=10)
bd.line([(220, 270), (174, 270), (186, 257)], fill=(198, 150, 255, 255), width=10)
bd.line([(174, 270), (186, 283)], fill=(198, 150, 255, 255), width=10)
base.alpha_composite(bubbles)

# Compact game controller at the bottom, kept clear of the translation mark.
controller = Image.new("RGBA", (S, S), (0, 0, 0, 0))
cd = ImageDraw.Draw(controller)
cd.rounded_rectangle((126, 340, 390, 452), radius=54,
                     fill=(229, 239, 255, 255), outline=(123, 151, 255, 255), width=9)
# D-pad
cd.rounded_rectangle((170, 369, 194, 426), radius=7, fill=(23, 32, 64, 255))
cd.rounded_rectangle((153, 386, 211, 410), radius=7, fill=(23, 32, 64, 255))
# Action buttons
cd.ellipse((304, 365, 342, 403), fill=(135, 76, 255, 255))
cd.ellipse((346, 397, 384, 435), fill=(35, 177, 255, 255))
base.alpha_composite(controller)

# Neon rim and consistent outputs used by the window, taskbar, and installer.
rim = Image.new("RGBA", (S, S), (0, 0, 0, 0))
rd = ImageDraw.Draw(rim)
rd.rounded_rectangle((20, 20, S - 20, S - 20), radius=112,
                     outline=(105, 139, 255, 235), width=5)
base.alpha_composite(rim)

base.save(ASSETS / "flafyo-brand.png", optimize=True)
base.save(ASSETS / "logo.png", optimize=True)
base.save(ASSETS / "flafyo.ico", format="ICO",
          sizes=[(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (16, 16)])
print("Generated Assets/flafyo.ico, Assets/flafyo-brand.png, and Assets/logo.png")
