from pathlib import Path
from PIL import Image, ImageFile

# The supplied JPEG may have an incomplete trailing segment; Pillow can still
# decode the complete visible image data and re-encode clean output assets.
ImageFile.LOAD_TRUNCATED_IMAGES = True, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "Flafyo.App" / "Assets"
ASSETS.mkdir(parents=True, exist_ok=True)
S = 512

# Reuse the exact user-supplied FLAFYO logo for every app icon output.
# The full logo remains the source of truth; only resize it for Windows icon sizes.
source_logo = ASSETS / "flafyo-brand.jpg"
if not source_logo.exists():
    raise FileNotFoundError(f"Required FLAFYO logo is missing: {source_logo}")

with Image.open(source_logo) as image:
    logo = image.convert("RGBA").resize((S, S), Image.Resampling.LANCZOS)

logo.save(ASSETS / "flafyo-brand.png", optimize=True)
logo.save(ASSETS / "logo.png", optimize=True)
logo.save(ASSETS / "flafyo.ico", format="ICO",
          sizes=[(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (16, 16)])
print("Generated all FLAFYO icons from the supplied brand logo")
