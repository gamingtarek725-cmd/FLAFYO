from pathlib import Path
from PIL import Image, ImageFile

# Use the verified, valid PNG logo already stored in the repository.

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "Flafyo.App" / "Assets"
ASSETS.mkdir(parents=True, exist_ok=True)
S = 512

# Reuse the verified FLAFYO logo PNG as the single source of truth.
source_logo = ASSETS / "logo.png"
if not source_logo.exists():
    raise FileNotFoundError(f"Required FLAFYO logo is missing: {source_logo}")

with Image.open(source_logo) as image:
    logo = image.convert("RGBA").resize((S, S), Image.Resampling.LANCZOS)

logo.save(ASSETS / "flafyo-brand.png", optimize=True)
logo.convert("RGB").save(ASSETS / "flafyo-brand.jpg", format="JPEG", quality=95, optimize=True)
logo.save(ASSETS / "logo.png", optimize=True)
logo.save(ASSETS / "flafyo.ico", format="ICO",
          sizes=[(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (16, 16)])
print("Generated all FLAFYO icons from the supplied brand logo")
