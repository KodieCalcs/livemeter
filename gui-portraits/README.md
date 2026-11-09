# GUI portrait images

These checked-in PNGs reproduce the GUI concept's portrait pixels at30,42 and86 logical pixels. Ordinary .NET builds embed them directly; no Python installation, external image folder or download is required at runtime. Original images in `portraits/` remain unchanged and continue to serve reports and overlays.

To regenerate after updating source portraits, run from the repository root:

```powershell
python -m pip install Pillow==12.3.0
python tools/bake_gui_portraits.py
```

The script applies the concept's exact `convert("RGBA").resize((size, size))` operation. Pillow12.3.0 selects BICUBIC and uses its premultiplied alpha intermediate. `manifest.json` records source and derived image hashes. `GuiPortraits` composites these pixels using Pillow's integer alpha equation instead of resampling them with GDI+.
