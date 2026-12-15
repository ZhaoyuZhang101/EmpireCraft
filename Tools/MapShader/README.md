# 显卡上色着色器

平滑国界的显卡上色（`Scripts/GeneralSystems/MapView/SmoothBorders.Gpu.cs`）用的着色器。

- `EmpireMapPalette.shader`：着色器源码。
- `BuildMapShader.cs.txt`：Unity 编辑器里的打包脚本（存成 `.cs.txt`，免得被模组加载器当源码编译）。
- 打好的包放在 `Assets/Shaders/empiremap.win64`，随仓库和发布包走。

## 重新打包

必须用和 WorldBox 一模一样的 Unity 版本（现在是 2022.3.60f1），别的版本打的包游戏里读不出来。

1. 建一个空的 Unity 2022.3.60f1 工程（本机是 `.mapshader`，不进仓库）。
2. 把 `EmpireMapPalette.shader` 放进 `Assets/Shaders/`，把 `BuildMapShader.cs.txt` 改名为 `BuildMapShader.cs` 放进 `Assets/Editor/`。
3. 命令行打包：

```powershell
& "<Unity 2022.3.60f1>\Editor\Unity.exe" -batchmode -quit -projectPath <工程目录> -executeMethod BuildMapShader.Build -logFile build.log
```

4. 把工程 `build/empiremap.win64` 拷到模组的 `Assets/Shaders/`。

现在只打了 Windows 的包；别的平台读不到包时照旧用 CPU 画。
