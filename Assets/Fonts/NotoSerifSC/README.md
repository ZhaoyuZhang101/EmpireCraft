# 思源宋体（Noto Serif SC）

来源：Google Noto CJK 项目，© 2017-2023 Adobe，https://github.com/notofonts/noto-cjk
烘制所用文件 `NotoSerifSC-VF.ttf`（随 Windows 11 提供的可变字体），
SHA-256 `a4aed9985a5916fbf6690456f8732a9fccd517938e353165d4142b4f11a39280`。
许可：SIL Open Font License 1.1（见同目录 OFL.txt），可免费商用、可再分发。

模组里只放 `BookSong.glyphs`：取字重 700，按 72 号字、8 级灰阶逐字画好的字形包（常用汉字简繁与模组用到的字约一万一千字，加西文、希腊字母、标点、假名，没有韩文）。
史册导出 EPUB 时，西方、阿拉伯、草原、印度等横题的封面用它写书名（见 Scripts/GeneralSystems/History/BookCover.cs）。
重新生成：python3 Tools/FontBake/bake_book_song.py NotoSerifSC-VF.ttf Assets/Fonts/NotoSerifSC/BookSong.glyphs
