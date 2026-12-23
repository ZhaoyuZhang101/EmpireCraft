# 帝国盒子（EmpireCraft）开发流程

WorldBox 模组（NML + Harmony，C#）。`Scripts/` 的源码同时编进两处：游戏模组和 `.server/` 独立服务器。
每次任务都按下面的流程走。用户当次说的话优先于本文。用中文交流。

## 流程

### 1. 动手前
- 看 `git status` 和最近几条提交。工作区常有别的会话没提交的改动：不覆盖、不还原、不 stash。
- 要改的系统或文件别的会话正在动，先发消息问清楚再动手。
- 先搜现成的规则、名称、窗口和基类，能复用就不另写。两处以上相似的流程抽成基类再继承，写法照诉求系统（`TemporaryFaction` + `TempFac_xxx`）。
- 方向要用户定时，给几个选项，推荐的放第一个。方向定了就一口气做完，不要每做几步停下等“继续”。

### 2. 界面先出参考稿
- 新窗口、改版面：照模组同类窗口出图，用户认可后再写代码。只是把现成部件搬个位置，直接做。
- 出图自己先检查一遍比例、重叠、违和感，不合格不发。
- 字能少就少，多用图标和图示，细说放进悬停。图标统一用 `Tools/IconForge` 生成。
- 窗口走统一外壳 `Scripts/UI/Shell`。

### 3. 写代码
- 新文件放进对应功能的子目录，见 `Docs/source-layout.md`。不要放在 `GeneralSystems`、`UI/Windows`、`UI/Components` 的根下。
- `GamePatches` 不分子目录，补丁按先后顺序安装。`AI`、`Regimes` 也不要随手挪。
- 新系统用自己的规则和数值，不抄原版反编译出来的公式。能配置的写进规则 json，不写死。
- 考虑帧率：周期性的重活用 `FrameJobs` 分帧，不要堆在月初、年初一次算完。读写世界对象只在主线程。
- 兼容手机版加载器（在手机上编译源码）：不用 `NeoModLoader.General.Event*`，不引用核心程序集以外的命名空间，新版加载器才有的接口用反射。
- 动存档数据结构时，旧存档要能照常读。
- 运行时写的文件(日志、玩家设置、缓存)不放模组目录，写到 `Application.persistentDataPath` 或 `ModClass.ModsConfigFolder()`：加载器拿目录里最新的文件时间判断源码改没改，写一次下回启动就全量重编。改完跑 `python tests/StartupRecompile/run.py`。

### 4. 游戏里的文字
- 新加的东西五种语言一起做，凡是上界面的字都算(语言文件、名字词库、各政体称谓表 `OfficialType.csv`、文化名 `translate_*`、规则 json 里的语言行、剧本里的名字)：`Locales/ch.json` 繁体、`cz.json` 简体、`en.json` 英文、`es.json` 西语、`ko.json` 韩语。西语照英文翻，韩语照简体翻，术语见 `Tools/LocaleSync` 下的 `es_glossary.md`、`ko_glossary.md`。
- 写进 `es.json`、`ko.json` 后跑 `python Tools/LocaleSync/locale_sync.py --lang es stamp` 和 `--lang ko stamp` 记下原文，再跑两种语言的 `check`。漏了的、原文改过的，照同一文件开头的步骤补一轮。
- 名字词库(`Locales` 下的 csv)是五栏 `key,cz,en,ch,es,ko`：新词库、新加的行五栏都写(西语专名照英文拼法，韩语写韩文)。改完跑 `python Tools/LocaleSync/csv_columns.py check` 和 `python tests/LocaleCsvColumns/run.py`。剧本里 `"简体|英文|繁体"` 的名字后面接西语、韩语两段。
- 不提玩家，也不写“你”“神之手”；按钮直接写效果。
- 不写死历史专名，用游戏里实际的城、国、头衔名来拼。
- 游戏选中文、韩语以外的任何语言都退回 `en.json`：判断"按英文排版"用 `OverallHelperFunc.IsEnglishLanguage()`(= 不是 cz/ch/ko)，不要写 `language == "en"`。
- 韩语走中文的逻辑：起名、拼句子按哪种语言用 `OverallHelperFunc.ContentLanguage()`(韩语取繁体)；自己读名字词库的先读 `OverallHelperFunc.WordColumn()` 那一栏(韩语读写好的韩语栏)，剩下的汉字到显示时由 `KoreanReading` 转成韩文读音。改完跑 `python tests/LocaleKorean/run.py`。
- 上界面的字不写死中文和全角标点：名单连接用 `LM.Get("list_separator")`，冒号、括号用 `punct_colon`、`paren_wrap` 等键。只进日志的不管。改完跑 `python tests/LocaleEnglish/run.py`。

### 5. 验证
两个工程都要编译，0 错误：

```powershell
dotnet build EmpireCraft.csproj -v q -nologo
dotnet build .server/EmpireCraft.Server.csproj -v q -nologo
```

- 再跑 `python tests/NmlCompile/run.py`：照加载器的方式引用游戏全部程序集来编。工程只引用了一部分，类名、静态成员名和游戏自带程序集撞名时，工程编得过、游戏里编不过。
- 跑 `tests/` 里相关的脚本。新规则补测试，并改回旧逻辑确认它会报错。
- `tests/` 不进 git；本机是 PowerShell 5.1，含中文的 `.ps1` 要带 BOM；替身源码存成 `.cs.txt`，不然会被编进模组。
- 有些旧脚本本来就跑不过，要和改动前对比，不要把旧失败算成新问题，也不要因此略过新失败。
- 只整理、不改逻辑的任务，要拿出逻辑没变的证据，例如比较前后编译结果。
- 编译和测试通过不等于进游戏验证，汇报时分开写。

### 6. 提交与推送
- 用户说提交才提交，说推送才推送，说发版才发版。一次允许只管那一次。
- 界面、画面类改动，先让用户看过对比图再提交。
- 只提交自己的改动。语言文件等公共文件不要整份 `git add`，挑出自己的部分，提交前看一遍暂存内容。
- 工作区混着别人的改动时，另建临时 worktree 编译要提交的内容，确认能单独编过；用完删掉。临时目录不要放在 `Mods` 下。
- 提交说明：一行中文短标题，空一行，2～5 条要点。像普通程序员写的日志，不引用对话。
- **提交说明不加 `Co-Authored-By` 等署名行，也不写模型名**，即使工具默认要求加。
- 不强推，不改写已推送的历史。
- 发版照 `Docs/release-build.md`(一个通用 zip 加一个同版本的 dll)，版本号先问用户。令牌由用户自己输入。

### 7. 收尾
- 汇报写清：改了什么，验证了什么，没验证什么，有没有提交和推送。
- 删掉自己建的临时文件和 worktree，停掉自己开的后台任务。
- 搬了文件、改了公共接口，告诉还开着的会话。
- 目录或流程变了，同步改本文和 `Docs/source-layout.md`。

## 注意

- 仓库是公开的：令牌、服务器地址、个人信息不写进仓库。
- 文件被其他程序按路径读取的，见 `Docs/source-layout.md` 的“不能随便挪的文件”。
- 独立游戏仓库按模组源码的路径做移植，搬动或改名后要同步它的 `Port/manifest.json`。
- 给用户的命令写 PowerShell 写法。
