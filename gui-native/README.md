# GUI text rasterizer

The GUI uses FreeType 2.14.3 with Pillow 12.3.0 BASIC-layout-compatible positioning and integer grayscale blending. Reports and overlays retain their existing renderer.

`livemeter_gui_raster.dll` is embedded in the app; normal .NET builds do not require CMake or a Python installation. The native DLL statically links its C/C++ runtime and FreeType. The app extracts and verifies the DLL by SHA256 before loading it. The regular and semibold Segoe UI fonts come from the Windows Fonts directory; Windows font files are not redistributed here. Exact glyph pixels depend on those font file versions.

To rebuild the native DLL on Windows x64 with Visual Studio Build Tools, CMake, and the Windows SDK:

```powershell
New-Item -ItemType Directory -Force source | Out-Null
tar -xzf freetype-2.14.3.tar.gz -C source
cmake -S . -B build -G 'Visual Studio 18 2026' -A x64
cmake --build build --config Release --target livemeter_gui_raster --parallel 1
Copy-Item build/Release/livemeter_gui_raster.dll ./livemeter_gui_raster.dll
```

Run these commands in this directory. Other supported Visual Studio generators can be selected explicitly. Rebuild the .NET app afterward to embed the rebuilt DLL. Build output and extracted source are local build artifacts.

Pinned upstream archive: https://github.com/freetype/freetype/archive/refs/tags/VER-2-14-3.tar.gz

Archive SHA256: `DC49DE6B01A266EEF4876A4DD34D9842C475D3E28FF2EFF63BD2FB760AB56261`.

Layout contract source: https://github.com/python-pillow/Pillow/blob/12.3.0/src/_imagingft.c

Required notices are in `FreeType-LICENSE.txt` and `Pillow-LICENSE.txt`. Portions of this software are copyright © The FreeType Project (www.freetype.org). All rights reserved.
