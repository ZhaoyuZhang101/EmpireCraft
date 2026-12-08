@echo off
setlocal
pushd "%~dp0" || exit /b 1

rem Update both lobby routes by default. Modes: cf, cn, check, token.
rem The mainland lobby also serves mod/editor updates at update.cmhai.tech (update_service.py).
rem token: store the release token on the server (typed by hand, never saved locally).
rem The mainland lobby also takes bug reports at bug.cmhai.tech and lobby.cmhai.tech/bug-report (bug_report_service.py).
rem mail: store the Resend API key and the mail recipient for bug-report notices on the server (typed by hand).
rem reports: download the bug reports stored on the server into BugReports\cn\.
set "SERVER=8.159.129.136"
set "SERVER_USER=root"
set "SERVER_DIR=/opt/empirecraft-lobby"
set "SERVER_PORT=8765"
set "SERVER_DATA=/var/lib/empirecraft-lobby"
set "LOBBY_DIR=Tools\TerminalLobby"
set "CF_URL=https://empirecraft-lobby.zhangzhaoyu101.workers.dev"
set "CN_URL=https://lobby.cmhai.tech"
set "CN_UPDATE_URL=https://update.cmhai.tech"
set "CN_BUG_URL=https://bug.cmhai.tech"
set "MODE=%~1"
set "RESULT=0"

if not defined MODE goto :update_cf
if /i "%MODE%"=="check" goto :check
if /i "%MODE%"=="cf" goto :update_cf
if /i "%MODE%"=="cn" goto :update_cn
if /i "%MODE%"=="token" goto :set_token
if /i "%MODE%"=="mail" goto :set_mail
if /i "%MODE%"=="reports" goto :get_reports
echo Usage: %~nx0 [cf^|cn^|check^|token^|mail^|reports]
set "RESULT=1"
goto :finish

:update_cf
echo.
echo ===== International lobby - Cloudflare =====
call :deploy_cf
if errorlevel 1 set "RESULT=1"
if /i "%MODE%"=="cf" goto :check

:update_cn
echo.
echo ===== Mainland lobby - Aliyun %SERVER% =====
call :deploy_cn
if errorlevel 1 set "RESULT=1"

:check
echo.
echo ===== Lobby health checks =====
where curl.exe >nul 2>&1
if errorlevel 1 (
    echo curl.exe is required to verify the lobby.
    set "RESULT=1"
    goto :finish
)
if /i not "%MODE%"=="cn" call :health "International lobby" "%CF_URL%"
if /i not "%MODE%"=="cf" call :health "Mainland lobby" "%CN_URL%"
if /i not "%MODE%"=="cf" call :update_health "Mainland update line" "%CN_UPDATE_URL%"
if /i not "%MODE%"=="cf" call :bug_health "Mainland bug-report line" "%CN_BUG_URL%/health"
if /i not "%MODE%"=="cf" call :bug_health "Mainland bug-report line via lobby host" "%CN_URL%/bug-report"
goto :finish

:set_mail
where ssh.exe >nul 2>&1
if errorlevel 1 (
    echo ssh.exe was not found. Install the Windows OpenSSH Client and try again.
    set "RESULT=1"
    goto :finish
)
echo SSH may ask for the %SERVER_USER% password first, then for the Resend API key ^(hidden^) and the address that receives bug-report mail.
ssh.exe -t %SERVER_USER%@%SERVER% "umask 077 && read -rsp 'Resend API key: ' k && echo && read -rp 'Send bug reports to: ' m && [ -n \"$k\" ] && [ -n \"$m\" ] && printf '%%s' \"$k\" > %SERVER_DATA%/resend_api_key && printf '%%s' \"$m\" > %SERVER_DATA%/bug_report_mail_to && chown eclobby: %SERVER_DATA%/resend_api_key %SERVER_DATA%/bug_report_mail_to && echo Saved. New reports will be mailed. || { echo Not saved.; exit 1; }"
if errorlevel 1 set "RESULT=1"
goto :finish

:get_reports
where ssh.exe >nul 2>&1
if errorlevel 1 (
    echo ssh.exe was not found. Install the Windows OpenSSH Client and try again.
    set "RESULT=1"
    goto :finish
)
where tar.exe >nul 2>&1
if errorlevel 1 (
    echo tar.exe was not found.
    set "RESULT=1"
    goto :finish
)
set "REPORTS_ARCHIVE=%TEMP%\EmpireCraftBugReports-%RANDOM%-%RANDOM%.tar"
echo SSH may ask for the %SERVER_USER% password. Typing it will not show any characters.
ssh.exe %SERVER_USER%@%SERVER% "cd %SERVER_DATA% && mkdir -p bug-reports && tar -cf - --exclude='.incoming-*' bug-reports" > "%REPORTS_ARCHIVE%"
if errorlevel 1 (
    if exist "%REPORTS_ARCHIVE%" del /q "%REPORTS_ARCHIVE%"
    echo Could not download the bug reports. See the SSH error above.
    set "RESULT=1"
    goto :finish
)
if not exist "BugReports\cn" mkdir "BugReports\cn"
tar.exe -xf "%REPORTS_ARCHIVE%" -C "BugReports\cn"
set "TAR_RESULT=%errorlevel%"
del /q "%REPORTS_ARCHIVE%"
if not "%TAR_RESULT%"=="0" (
    echo Could not unpack the bug reports.
    set "RESULT=1"
    goto :finish
)
echo Bug reports are in %CD%\BugReports\cn\bug-reports\^<date^>\^<report id^>\ ^(manifest.json lists versions and mail status^).
goto :finish

:set_token
where ssh.exe >nul 2>&1
if errorlevel 1 (
    echo ssh.exe was not found. Install the Windows OpenSSH Client and try again.
    set "RESULT=1"
    goto :finish
)
echo SSH may ask for the %SERVER_USER% password first, then for the release token. Neither will show any characters.
ssh.exe -t %SERVER_USER%@%SERVER% "umask 077 && read -rsp 'Release token: ' t && echo && [ -n \"$t\" ] && printf '%%s' \"$t\" > %SERVER_DATA%/release_token && chown eclobby: %SERVER_DATA%/release_token && echo Saved. || { echo Not saved.; exit 1; }"
if errorlevel 1 set "RESULT=1"

:finish
echo.
if "%RESULT%"=="0" (
    echo Done.
) else (
    echo One or more steps failed. See the messages above.
)
if not defined EC_NOPAUSE pause
popd
exit /b %RESULT%

:deploy_cf
if not exist "%LOBBY_DIR%\wrangler.toml" (
    echo Missing %LOBBY_DIR%\wrangler.toml.
    exit /b 1
)
where npx >nul 2>&1
if errorlevel 1 (
    echo npx was not found. Install Node.js and try again.
    exit /b 1
)
call npx --yes wrangler@3 deploy --config "%LOBBY_DIR%\wrangler.toml"
if errorlevel 1 (
    echo Cloudflare deploy failed. If Wrangler is not authenticated, run npx wrangler@3 login.
    exit /b 1
)
echo Cloudflare deploy completed.
exit /b 0

:deploy_cn
if not exist "%LOBBY_DIR%\install.sh" (
    echo Missing %LOBBY_DIR%\install.sh.
    exit /b 1
)
where ssh.exe >nul 2>&1
if errorlevel 1 (
    echo ssh.exe was not found. Install the Windows OpenSSH Client and try again.
    exit /b 1
)
where tar.exe >nul 2>&1
if errorlevel 1 (
    echo tar.exe was not found. See the manual deployment instructions.
    exit /b 1
)
set "ARCHIVE=%TEMP%\EmpireCraftLobby-%RANDOM%-%RANDOM%.tar"
tar.exe -cf "%ARCHIVE%" --exclude=.wrangler --exclude=node_modules --exclude=*.md -C "%LOBBY_DIR%" .
if errorlevel 1 (
    if exist "%ARCHIVE%" del /q "%ARCHIVE%"
    echo Failed to package the lobby. No files were sent.
    exit /b 1
)
echo SSH may ask for the %SERVER_USER% password. Typing it will not show any characters.
ssh.exe %SERVER_USER%@%SERVER% "mkdir -p %SERVER_DIR% && tar -xf - --no-same-owner -C %SERVER_DIR% && sed -i 's/\r$//' %SERVER_DIR%/install.sh && bash %SERVER_DIR%/install.sh %SERVER_PORT%" < "%ARCHIVE%"
set "SSH_RESULT=%errorlevel%"
del /q "%ARCHIVE%"
if not "%SSH_RESULT%"=="0" (
    echo Aliyun update failed. See the SSH or installation error above.
    exit /b 1
)
echo Aliyun update completed.
exit /b 0

:health
curl.exe -fsS --max-time 20 -A "EmpireCraft-LobbyUpdate/1" "%~2/healthz" | findstr.exe /x /c:"ok" >nul
if errorlevel 1 (
    echo %~1: health check failed at %~2/healthz
    set "RESULT=1"
) else (
    echo %~1: healthy at %~2/
)
exit /b 0

:bug_health
curl.exe -fsS --max-time 20 -A "EmpireCraft-LobbyUpdate/1" "%~2" | findstr.exe /c:"EmpireCraft Bug Report" >nul
if errorlevel 1 (
    echo %~1: health check failed at %~2
    set "RESULT=1"
) else (
    echo %~1: healthy at %~2
)
exit /b 0

:update_health
curl.exe -fsS --max-time 20 -A "EmpireCraft-LobbyUpdate/1" "%~2/health" | findstr.exe /c:"EmpireCraft Update" >nul
if errorlevel 1 (
    echo %~1: health check failed at %~2/health
    set "RESULT=1"
) else (
    echo %~1: healthy at %~2/
)
exit /b 0
