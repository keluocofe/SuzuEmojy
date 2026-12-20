# WinUI native assets

These are the native runtime components used by the shared SuzuEmojy runtime
(`win_frontend/Runtime`) when it is hosted by the WinUI 3 frontend. They are
taken unchanged from the official SuzuEmojy Windows 2.1.2 x64 portable package
(`SuzuEmojy-Windows-2.1.2-win-x64-system-runtime.zip`), matching the WPF
frontend's packaged binaries.

- `suzu-webp.dll` — WebP decoding, built from libwebp (see `libwebp-COPYING.txt`,
  `libwebp-PATENTS.txt`).
- `suzu-legacy-palette.dll` — legacy GIF palette quantizer (Pillow-derived;
  see `Pillow-LICENSE.txt`).
- `rlottie.dll` — TGS/Lottie renderer (see `rlottie-LICENSE.txt`).
- `suzu-jbig.dll` — WXGF alpha-layer decoder (see `JBIG-KIT-COPYING.txt` and
  `jbigkit-2.1.tar.gz` for the corresponding source).
- `ffmpeg/ffmpeg.exe` — minimal FFmpeg build (see
  `ffmpeg/THIRD_PARTY.txt`).

The repository-level `LICENSE` is copied to the WinUI output by the project
file. When replacing these binaries, keep the version aligned with the upstream
runtime and retain their license files.
