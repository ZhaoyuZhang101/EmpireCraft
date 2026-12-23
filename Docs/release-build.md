# 发布包：一个 zip，一个 dll

每次发版由 `release.ps1`(本机文件，不进仓库)打包，平时经 `publish_all.bat` 调用。给玩家的是两个同版本的文件，放在 GitHub 和 `dist/`：

- `EmpireCraft_Ver_<版本>.zip`：完整的模组，带源码。单独就能用，由加载器现编。
- `EmpireCraft_Ver_<版本>.dll`：编译好的代码。放进模组文件夹根目录，加载器就直接用它，不再编译源码。配置和图片都在 zip 里，光有 dll 跑不起来。dll 对着电脑版游戏编，手机上没有验证过。

更新线路上传的是 `dist/online/EmpireCraft_Ver_<版本>.zip`：同一个 zip，根目录多放了这个 dll。电脑在线更新后就不用再编译。增量包也按这份做。

## dll 的版本要和模组一致

加载器会把根目录里的 dll 全装上，有 dll 就不看源码。留着旧 dll，跑的就一直是旧代码。

- 手动更新：先删旧 dll，再放新的。
- 忘了删：模组启动时发现版本和 `mod.json` 对不上，会把它改名成 `.dll.old`，写一条警告，重启后生效(`PrebuiltAssembly.Tidy`)。
- 在线更新：换版时自动清掉旧 dll(`PrebuiltAssembly.Remove`)。
- 改源码、用政体编辑器同步代码枚举：先删 dll，改动才会生效。

## dll 怎么编

`release.ps1` 的 `Build-ModAssembly` 照 NeoModLoader 现编源码的方式来：引用游戏和加载器的全部程序集，开 `unsafe`(游戏的私有成员靠它才访问得到)，不优化。pdb 嵌在 dll 里，错误报告照样有行号。

- 要在装了 WorldBox 和 NeoModLoader 的电脑上打包。默认按仓库往上两层找游戏，别处用 `-GameDirectory` 指定。
- dll 对着打包这台电脑上的游戏版本编，**游戏更新后要重新发版**。
- 编不过就不出包。

## 只打包不发布

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1 -PackageOnly
```

要求工作区干净，所以在单独的 worktree 里跑，把 `release.ps1` 拷进去。

## 发布前必测

把 zip 和 dll 装进游戏(先挪走原来的模组目录)，看两样：

1. 开新世界，`Player.log` 里有 `detected as precompiled`，`[EmpireCraft][启动]` 那行写着“用的是编译好的 DLL”。
2. 读一个旧存档，数据都在。

## 混淆

`build/pack-release.ps1` 和 `build/Obfuscar.xml` 是早先试的 DLL 加混淆流程，发版没有用它。它的包不带 `Scripts/` 里的配置，直接发会缺数据。
