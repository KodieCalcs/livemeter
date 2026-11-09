"""Optional authoring tool; ordinary .NET builds consume the checked-in PNGs."""
from hashlib import sha256
import json
from pathlib import Path

import PIL
from PIL import Image

if PIL.__version__ != "12.3.0":
    raise SystemExit("Rebaking GUI portraits requires Pillow==12.3.0 for exact pixels.")

root = Path(__file__).resolve().parents[1]
source = root / "portraits"
output = root / "gui-portraits"
output.mkdir(exist_ok=True)
entries = []
for path in sorted(source.glob("*.png")):
    with Image.open(path) as original:
        rgba = original.convert("RGBA")
        for size in (30, 42, 86):
            target = output / f"{path.stem}-{size}.png"
            # This is the approved concept's exact operation. RGBA BICUBIC resizing
            # uses Pillow's premultiplied RGBa intermediate before converting back.
            rgba.resize((size, size)).save(target)
            entries.append({
                "source": path.name,
                "source_sha256": sha256(path.read_bytes()).hexdigest(),
                "size": size,
                "file": target.name,
                "sha256": sha256(target.read_bytes()).hexdigest(),
            })
(output / "manifest.json").write_text(
    json.dumps({"pillow": PIL.__version__, "images": entries}, indent=2) + "\n",
    encoding="utf-8",
)
print(f"Baked {len(entries)} GUI portraits into {output.name}/")
