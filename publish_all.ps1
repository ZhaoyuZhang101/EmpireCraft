# 一键发布：推送代码 → 编译检查 → 更新本机 Windows 核心 → 发布模组更新(Linux 服务器默认不部署)。
#   .\publish_all.bat                 推送、编译检查、更新本机核心(装了才更新)、发布模组更新
#   .\publish_all.bat -NoPush         不推送 GitHub
#   .\publish_all.bat -Server         另外部署 Linux 服务器(官方服务器 2026-11-18 起停服，默认不部署)
#   .\publish_all.bat -NoServer       连本机 Windows 核心也不更新
#   .\publish_all.bat -NoClient       不发布模组更新
#   .\publish_all.bat -Lobby          另外更新联机大厅(update_lobby.bat)
#   .\publish_all.bat -Server -ServerSaves Empty  部署 Linux 服务器并清空存档，开服后等待选剧本
# 只发布已经提交的东西：在一个干净的临时副本(当前提交)里编译、打包，工作区里没提交的改动(包括别的会话改到一半的)一概不带。
# 模组更新那一步要输入 Cloudflare 令牌、服务器那一步可能要输 SSH 密码：都在提示处自己输，脚本不存。
[CmdletBinding()]
param(
    [switch]$NoPush,
    [switch]$Server,
    [switch]$NoServer,
    [switch]$NoClient,
    [switch]$Lobby,
    [switch]$Yes,
    [ValidateSet("Keep", "Empty")]
    [string]$ServerSaves = "Keep"
)

$ErrorActionPreference = "Stop"
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = $utf8
$OutputEncoding = $utf8

# 官方服务器停服(用户 2026-11-18 "官方服务器停服""一键更新的代码里面也先把服务器的部署默认关掉")：
# 往 Linux 服务器部署要明说 -Server；-NoServer 连本机核心也跳过
$DeployLinux = $Server -and -not $NoServer
if ($PSBoundParameters.ContainsKey("ServerSaves") -and -not $DeployLinux) {
    Write-Host "-ServerSaves 只在部署 Linux 服务器(-Server)时有用，这回不部署，忽略。" -ForegroundColor Yellow
}

$Root = $PSScriptRoot
# 临时副本放在游戏目录下两层(同模组目录一样深)：模组工程按 ..\..\worldbox_Data 找游戏的库；不放进 Mods，免得被当成模组加载
$Game = (Resolve-Path (Join-Path $Root "..\..")).Path
$WorkParent = Join-Path $Game "ec_release"
$Work = Join-Path $WorkParent "EmpireCraft"
$failed = @()

function Step([string]$title) { Write-Host ""; Write-Host "===== $title =====" -ForegroundColor Cyan }

# git 的进度提示走 stderr：PowerShell 5.1 在"出错即停"下会把它当成错误，这里放宽了再看退出码
function Invoke-RepoGit {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { $output = @(& git -C $Root @args 2>&1 | ForEach-Object { "$_" }) }
    finally { $ErrorActionPreference = $previous }
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') 失败：`n$($output -join "`n")" }
    return $output
}

function Remove-Work {
    if (Test-Path $Work) {
        try { Invoke-RepoGit worktree remove --force $Work | Out-Null } catch { }
        if (Test-Path $Work) { Remove-Item -Recurse -Force $Work -ErrorAction SilentlyContinue }
    }
    try { Invoke-RepoGit worktree prune | Out-Null } catch { }
}

# ── 看一眼要发布的是什么 ──
$branch = (Invoke-RepoGit rev-parse --abbrev-ref HEAD) | Select-Object -First 1
$head = (Invoke-RepoGit log -1 --format="%h %s") | Select-Object -First 1
$version = (Get-Content -Raw -Encoding UTF8 (Join-Path $Root "mod.json") | ConvertFrom-Json).version
$dirty = @(Invoke-RepoGit status --porcelain --untracked-files=no)
$ahead = 0
try { $ahead = @(Invoke-RepoGit log --oneline "origin/$branch..HEAD").Count } catch { $ahead = -1 }
Step "要发布的"
Write-Host "  分支 $branch，提交 $head"
Write-Host "  模组版本 $version (mod.json)"
Write-Host "  还没推送的提交 $ahead 个"
if ($dirty.Count -gt 0) {
    Write-Host "  工作区有 $($dirty.Count) 个文件改了没提交：这些不会发布(要发布先提交)" -ForegroundColor Yellow
}
Write-Host ("  要做：" + (@(
    $(if (-not $NoPush) { "推送" }), "编译检查", $(if ($DeployLinux) { "更新本机核心和 Linux 服务器" } elseif (-not $NoServer) { "更新本机核心" }),
    $(if (-not $NoClient) { "发布模组更新" }),
    $(if ($Lobby) { "更新大厅" })) | Where-Object { $_ }) -join " → ")
if (-not $DeployLinux) {
    Write-Host "  Linux 服务器不部署(要部署加 -Server)。"
}
if ($DeployLinux) {
    if (-not $Yes -and -not $PSBoundParameters.ContainsKey("ServerSaves")) {
        Write-Host "  [1] 继续上次的世界（默认）"
        Write-Host "  [2] 清空线上存档和归档，重启后停在空房间"
        do { $choice = Read-Host "Linux 服务端存档选 1 或 2（回车选 1）" }
        until ($choice -in @("", "1", "2"))
        if ($choice -eq "2") { $ServerSaves = "Empty" }
    }
    if ($ServerSaves -eq "Empty") {
        Write-Host "  将永久清空 Linux 服务端的存档和归档，关闭开服自动载入剧本。" -ForegroundColor Yellow
    } else {
        Write-Host "  Linux 服务端将继续上次的世界。"
    }
}
if (-not $Yes) {
    $answer = Read-Host "继续吗？(y/n)"
    if ($answer -notin @("y", "Y", "yes")) { Write-Host "没做任何事。"; exit 0 }
}

try {
    # ── 1. 推送 ──
    if (-not $NoPush) {
        Step "推送 GitHub"
        try { Invoke-RepoGit push origin $branch | ForEach-Object { Write-Host "  $_" } }
        catch { throw "推送失败(网络或远端比本地新)。什么都没发布。`n$($_.Exception.Message)" }
    }

    # ── 2. 干净副本 + 编译检查 ──
    Step "准备干净副本(当前提交)"
    Remove-Work
    New-Item -ItemType Directory -Force $WorkParent | Out-Null
    Invoke-RepoGit worktree add --detach $Work HEAD | Out-Null
    foreach ($ignored in @("release.ps1", "release.cmd")) {
        if (Test-Path (Join-Path $Root $ignored)) { Copy-Item (Join-Path $Root $ignored) (Join-Path $Work $ignored) -Force }
    }
    Write-Host "  $Work"

    Step "编译检查(模组)"
    & dotnet build (Join-Path $Work "EmpireCraft.csproj") -c Debug -v q -nologo -clp:"NoSummary;ErrorsOnly"
    if ($LASTEXITCODE -ne 0) { throw "模组编译不过：游戏里会整个加载不了。先修好再发布。" }
    Write-Host "  通过"

    # ── 3. 服务器 ──
    if ($DeployLinux) {
        Step "更新本机 Windows 核心和 Linux 服务器"
        $env:EC_NOPAUSE = "1"
        $serverArgs = @()
        if ($ServerSaves -eq "Empty") { $serverArgs += "clear-saves" }
        & cmd.exe /c (Join-Path $Work "update_server.bat") @serverArgs
        if ($LASTEXITCODE -ne 0) { $failed += "本机核心或服务器" }
    }
    elseif (-not $NoServer) {
        Step "更新本机 Windows 核心"
        & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Work ".server\update-local.ps1") -IfInstalled
        if ($LASTEXITCODE -ne 0) { $failed += "本机核心" }
    }

    # ── 4. 模组更新 ──
    if (-not $NoClient) {
        # 核心单独发一个包(用户 2026-12-08 "把模组尽量弄小点"：带核心的模组包约 98 MB，国内线路只有 3 Mbps)：
        # 和模组同一个提交现编，打成 EmpireCraftCore_win-x64_<版本>.zip，release.ps1 跟模组包一起传到各条线路、记进 latest.json 的 core，
        # 游戏里开「用服务器核心」时才下(EmpireCraftUpdateService.FetchCore)。政体编辑器的安装程序自带一份核心，不靠模组包。
        # 编在干净副本外面：编进副本里的话 release.ps1 会把它当没跟踪的文件
        Step "编 Windows 核心(单独一个包)"
        $coreOut = Join-Path $WorkParent "core-win-x64"
        if (Test-Path $coreOut) { Remove-Item -Recurse -Force $coreOut }
        & dotnet publish (Join-Path $Work ".server\EmpireCraft.Server.csproj") -c Release -r win-x64 --self-contained true -p:DebugType=none -o $coreOut -v q -nologo
        if ($LASTEXITCODE -ne 0) { throw "核心编译不过，模组包没打。" }
        if (-not (Test-Path (Join-Path $coreOut "EmpireCraftServer.exe"))) { throw "核心没编出来：$coreOut 里没有 EmpireCraftServer.exe。" }
        # 只给调试器、崩溃转储用的几样运行时不进包(2026-12-08 0.4.7Beta13 包 101 MB，超过 Cloudflare 单次上传 100 MB 的上限)
        foreach ($debugOnly in @("Microsoft.DiaSymReader.Native.amd64.dll", "mscordaccore.dll", "mscordaccore_amd64_amd64_*.dll", "mscordbi.dll", "createdump.exe")) {
            Get-ChildItem (Join-Path $coreOut $debugOnly) -ErrorAction SilentlyContinue | Remove-Item -Force
        }
        $coreZip = Join-Path $WorkParent "EmpireCraftCore_win-x64_$version.zip"
        if (Test-Path $coreZip) { Remove-Item -Force $coreZip }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::CreateFromDirectory($coreOut, $coreZip, [IO.Compression.CompressionLevel]::Optimal, $false)
        Write-Host ("  {0} ({1:N1} MB)" -f $coreZip, ((Get-Item $coreZip).Length / 1MB))

        # release.ps1 出 EmpireCraft_Ver_<版本>.zip(通用)和同名的 .dll(放进模组根目录就不用编译)；
        # 更新线路上传的是 dist\online 里那份 zip，多带了这个 dll，不拷回项目，免得两个同名的弄混
        Step "发布模组更新 $version"
        if (-not (Test-Path (Join-Path $Work "release.ps1"))) { throw "找不到 release.ps1(它不在仓库里，要在 $Root 下)。" }
        # 核心目录 RegimeEditor\core 在 .gitignore 里：release.ps1 要求副本干净，不忽略的话刚编进来的核心算没跟踪的文件，
        # 它直接报 "working tree is not clean"(2026-11-16 头一回实跑就停在这里)。打包时由 release.ps1 另把这个目录拷进包
        & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Work "release.ps1") -CoreArchive $coreZip -DeltaBaseDirectory (Join-Path $Root "dist")
        $released = $LASTEXITCODE -eq 0
        # 打好的包拷回项目的 dist\
        $zips = @(Get-ChildItem (Join-Path $Work "dist") -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in @(".zip", ".dll") })
        if ($zips.Count -gt 0) {
            New-Item -ItemType Directory -Force (Join-Path $Root "dist") | Out-Null
            foreach ($zip in $zips) { Copy-Item $zip.FullName (Join-Path $Root "dist") -Force; Write-Host "  包在 $(Join-Path $Root "dist\$($zip.Name)")" }
        }
        if (Test-Path $coreZip) {
            New-Item -ItemType Directory -Force (Join-Path $Root "dist") | Out-Null
            Copy-Item $coreZip (Join-Path $Root "dist") -Force
            Write-Host "  核心包在 $(Join-Path $Root "dist\$(Split-Path -Leaf $coreZip)")"
        }
        if (-not $released) { $failed += "模组更新" }
        else {
            foreach ($line in @(@("Cloudflare", "https://empirecraft-update.zhangzhaoyu101.workers.dev"), @("国内线路", "https://update.cmhai.tech"))) {
                try {
                    $latest = Invoke-RestMethod -Uri "$($line[1])/releases/latest.json" -TimeoutSec 20
                    Write-Host "  $($line[0]) 线上最新版本：$($latest.version)" $(if ($latest.version -eq $version) { "(对上了)" } else { "(还不是 $version，等一会儿再看)" }) $(if ($latest.core) { "核心 $($latest.core.version)" } else { "(清单里没有核心)" })
                } catch { Write-Host "  $($line[0]) 线上版本查不到：$($_.Exception.Message)" -ForegroundColor Yellow }
            }
        }
    }

    # ── 5. 大厅 ──
    if ($Lobby) {
        Step "更新联机大厅"
        $env:EC_NOPAUSE = "1"
        & cmd.exe /c (Join-Path $Root "update_lobby.bat")
        if ($LASTEXITCODE -ne 0) { $failed += "大厅" }
    }
}
catch {
    Write-Host ""
    Write-Host $_.Exception.Message -ForegroundColor Red
    $failed += "中途停下"
}
finally {
    Remove-Work
}

Write-Host ""
if ($failed.Count -eq 0) { Write-Host "全部完成。" -ForegroundColor Green; exit 0 }
Write-Host ("没成的：" + ($failed -join "、") + "。看上面的说明。") -ForegroundColor Red
exit 1
