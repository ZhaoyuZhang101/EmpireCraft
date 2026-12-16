#!/bin/bash
# 装 New API(不用 docker)：官方单文件程序，核对校验值后装成开机自启的服务，只在本机开着。
# 用法：sudo bash install_newapi.sh
# 服务器连 GitHub 太慢时，在自己电脑上下载好，传到这个脚本旁边再跑一遍。
set -e
VERSION=v1.0.0-rc.52
SHA=3a9304ab86dae125fe2d55671b688464bd1fdd29dac4af295321f3ec6b687f9e
FILE="new-api-$VERSION"
URL="https://github.com/QuantumNous/new-api/releases/download/$VERSION/$FILE"
DIR="$(cd "$(dirname "$0")" && pwd)"
APP=/opt/new-api
DATA=/var/lib/new-api
ENV=/etc/new-api.env

if [ "$(id -u)" != "0" ]; then echo "请用 root 运行：sudo bash $0"; exit 1; fi
if [ "$(uname -m)" != "x86_64" ]; then echo "这份只给 x86_64，本机是 $(uname -m)"; exit 1; fi

right() { [ -f "$1" ] && echo "$SHA  $1" | sha256sum -c --status; }
# 国内连 GitHub 慢，先走加速线路。线路是别人的，下完要对上官方校验值才装
fetch() {
    local slow="$1" line
    for line in https://gh-proxy.com/ https://ghfast.top/ ""; do
        echo "线路：${line:-GitHub 直连}"
        # 换线路接着下，不从头来；二十秒都到不了 slow 字节每秒就换
        if curl -fL --proto '=https' --proto-redir '=https' --connect-timeout 15 --speed-limit "$slow" --speed-time 20 -C - -o "$DIR/$FILE.part" "$line$URL"; then
            if right "$DIR/$FILE.part"; then mv "$DIR/$FILE.part" "$DIR/$FILE"; return 0; fi
            echo "校验对不上，丢掉重下"
            rm -f "$DIR/$FILE.part"
        fi
    done
    return 1
}
if ! right "$DIR/$FILE"; then
    rm -f "$DIR/$FILE" "$DIR/$FILE.part"
    echo "下载 New API，约 137 MB……"
    # 头一遍挑快的，都慢就慢慢下
    if ! fetch 200000 && ! fetch 3000; then
        echo; echo "几条线路都下载不动。在自己电脑上下载这个文件，传到 $DIR/ 再跑一遍："; echo "  $URL"; exit 1
    fi
fi

id newapi >/dev/null 2>&1 || useradd --system --no-create-home --shell /sbin/nologin newapi
mkdir -p "$APP" "$DATA/logs"
chown -R newapi: "$DATA"; chmod 700 "$DATA"
systemctl stop new-api 2>/dev/null || true
install -m 755 "$DIR/$FILE" "$APP/new-api"

# 系统的 glibc 太旧就跑不起来。系统的不能动，另放一份(Debian 12 的)在它自己的目录里，只给它用
RUN="$APP/new-api"
if ! "$RUN" --version >/dev/null 2>&1; then
    echo "系统的 glibc 旧了，单独给它配一份……"
    DEB=libc6_2.36-9+deb12u15_amd64.deb
    DEBSHA=292f3899f35d62b04d97a519d099ed474bcf8208b4c2a367a80ed577810c2064
    rightdeb() { [ -f "$DIR/$DEB" ] && echo "$DEBSHA  $DIR/$DEB" | sha256sum -c --status; }
    for site in https://mirrors.aliyun.com/debian-security https://security.debian.org/debian-security; do
        rightdeb && break
        curl -fsSL --connect-timeout 15 -m 300 -o "$DIR/$DEB" "$site/pool/updates/main/g/glibc/$DEB" || true
    done
    if ! rightdeb; then echo "glibc 没下载到，或校验对不上，没有装完"; exit 1; fi
    rm -rf "$APP/lib"; mkdir -p "$APP/lib"
    # deb 是 ar 包，里头 data.tar.xz 才是文件；只取库，平铺进 lib
    python3 - "$DIR/$DEB" "$APP/lib" <<'PY'
import io, os, sys, tarfile
data, at = open(sys.argv[1], 'rb').read(), 8
while at < len(data):
    name, size = data[at:at + 16].decode().strip().rstrip('/'), int(data[at + 48:at + 58])
    if name.startswith('data.tar'):
        with tarfile.open(fileobj=io.BytesIO(data[at + 60:at + 60 + size])) as tar:
            for one in tar:
                folder, base = os.path.split(one.name)
                if one.isfile() and '.so' in base and folder in ('./lib/x86_64-linux-gnu', './usr/lib/x86_64-linux-gnu'):
                    with open(os.path.join(sys.argv[2], base), 'wb') as out:
                        out.write(tar.extractfile(one).read())
                    os.chmod(os.path.join(sys.argv[2], base), 0o755)
    at += 60 + size + size % 2
PY
    RUN="$APP/lib/ld-linux-x86-64.so.2 --library-path $APP/lib $APP/new-api"
    if ! $RUN --version; then echo "配了新的 glibc 还是跑不起来，把上面几行截图"; exit 1; fi
fi
# 会话密钥只生成一次，更新时不换
if [ ! -f "$ENV" ]; then
    ( umask 077; printf 'HOST=127.0.0.1\nPORT=3000\nTZ=Asia/Shanghai\nSESSION_SECRET=%s\n' "$(od -An -N32 -tx1 /dev/urandom | tr -d ' \n')" > "$ENV" )
fi

cat > /etc/systemd/system/new-api.service <<UNIT
[Unit]
Description=New API
After=network-online.target
Wants=network-online.target

[Service]
User=newapi
WorkingDirectory=$DATA
EnvironmentFile=$ENV
ExecStart=$RUN --log-dir $DATA/logs
Restart=always
RestartSec=5
NoNewPrivileges=true
ProtectSystem=full
ProtectHome=true
PrivateTmp=true

[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable new-api >/dev/null 2>&1
systemctl restart new-api

echo "等它启动……"
for _ in $(seq 60); do
    if curl -fs -m 3 -o /dev/null http://127.0.0.1:3000/api/status; then
        rm -f "$DIR/$FILE" "$DIR/"libc6_*.deb
        echo "New API 装好了，只在本机 3000 端口开着。"; exit 0
    fi
    sleep 1
done
systemctl stop new-api 2>/dev/null || true
echo "没起来，先停下了。看日志：journalctl -u new-api -n 30 --no-pager"; exit 1
