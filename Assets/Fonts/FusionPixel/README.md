# 缝合像素字体 12px

来源：https://github.com/TakWolf/fusion-pixel-font （TakWolf），SIL Open Font License 1.1（见 OFL.txt）。
源字体文件 SHA-256 `e332a1a1e7f0b4ec321261fa642a99614fd2378844f2b64186ae1d38184b25cb`。

模组里放的是 `FusionPixel12.glyphs`：用 Tools/FontBake/bake_seal_glyphs.py 把字体逐字画好的字形包，
窗口界面的字都按它自己排版(见 Scripts/UI/Shell/PixelLabel.cs)，不靠 Unity 读字体文件。
重新生成：python3 Tools/FontBake/bake_seal_glyphs.py fusion-pixel-12px.ttf Assets/Fonts/FusionPixel/FusionPixel12.glyphs 24 2
补字：python3 Tools/FontBake/add_pixel_marks.py Assets/Fonts/FusionPixel/FusionPixel12.glyphs（✓ › − ≥ ≤ ≈ 等原字体没有的符号，自己画的点阵）

韩文字(韩语界面用)取自同一字体 2026.11.10 版的韩语版 `fusion-pixel-12px-proportional-ko`，字形出自 Galmuri（Lee Minseo，OFL 1.1，见 Galmuri-OFL.txt）。
补字：python3 Tools/FontBake/add_hangul_glyphs.py fusion-pixel-12px-proportional-ko.ttf.woff2 Assets/Fonts/FusionPixel/FusionPixel12.glyphs
