# 国内线路令牌对不上(401)时用：令牌只输一次，同一个值写到服务器、再拿它往国内线路补发(2026-12-08 Beta15 时两次手输对不上)。
# 令牌只在内存里，不落盘；SSH 会另问服务器 root 密码。
#   powershell -ExecutionPolicy Bypass -File Tools\TerminalLobby\sync_token_and_publish_cn.ps1
param(
    [string]$Server = "root@8.159.129.136",
    [string]$DataDir = "/var/lib/empirecraft-lobby"
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
Set-Location $root

$version = (Get-Content -Raw -Encoding UTF8 (Join-Path $root "mod.json") | ConvertFrom-Json).version
$secure = Read-Host "Release token (same as Cloudflare)" -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try { $token = ([Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)).Trim() }
finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
if (-not $token) { throw "Empty token." }

$sha = [Security.Cryptography.SHA256]::Create()
$local = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($token))).Replace("-", "").ToLowerInvariant()).Substring(0, 8)
Write-Host "Token fingerprint (sha256, first 8): $local"

Write-Host "Writing it to the server (SSH may ask for the root password)..." -ForegroundColor Cyan
$remote = "umask 077 && tr -d '\r\n' > $DataDir/release_token.new && [ -s $DataDir/release_token.new ] && mv $DataDir/release_token.new $DataDir/release_token && chown eclobby: $DataDir/release_token && printf 'Server fingerprint: ' && sha256sum $DataDir/release_token | cut -c1-8"
$token | & ssh.exe $Server $remote
if ($LASTEXITCODE -ne 0) { throw "Could not write the token on the server." }

$env:EMPIRECRAFT_RELEASE_TOKEN = $token
$env:EMPIRECRAFT_CN_RELEASE_TOKEN = $token
try {
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "release.ps1") -SkipCloudflare -SkipGitHub `
        -UseExistingPackage -AllowDirty -CoreArchive (Join-Path $root "dist\EmpireCraftCore_win-x64_$version.zip") `
        -DeltaBaseDirectory (Join-Path $root "dist")
}
finally {
    Remove-Item Env:EMPIRECRAFT_RELEASE_TOKEN, Env:EMPIRECRAFT_CN_RELEASE_TOKEN -ErrorAction SilentlyContinue
    $token = $null
}
