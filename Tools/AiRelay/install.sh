#!/bin/bash
# EmpireCraft AI 充值服务一键安装：逐项问配置(密钥输入时不显示)，装成开机自启的服务。
# 用法：sudo bash install.sh          重复运行 = 更新程序；直接回车保留原来的配置，可留空的项填 - 清空
set -e
DIR="$(cd "$(dirname "$0")" && pwd)"
APP=/opt/empirecraft-relay
DATA=/var/lib/empirecraft-relay
ENV=/etc/empirecraft-relay.env
PORT=8790

if [ "$(id -u)" != "0" ]; then echo "请用 root 运行：sudo bash $0"; exit 1; fi
PY="$(command -v python3 || true)"
if [ -z "$PY" ] || ! "$PY" -c 'import sys; sys.exit(0 if sys.version_info >= (3, 6) else 1)'; then echo "要先装 python3(3.6 以上)"; exit 1; fi

old() { [ -f "$ENV" ] && sed -n "s/^$1=//p" "$ENV" | head -n 1 || true; }
# ask 变量名 说明 默认值 [secret]
ask() {
    local now value; now="$(old "$1")"; [ -n "$now" ] || now="$3"
    while true; do
        if [ "$4" = "secret" ]; then
            read -r -s -p "$2$([ -n "$now" ] && echo '(已填过，回车保留)')：" value; echo
        else
            read -r -p "$2$([ -n "$now" ] && echo " [$now]")$([ -n "$now" ] && [ "$4" = "optional" ] && echo "(填 - 清空)")：" value
        fi
        value="$(printf '%s' "$value" | tr -d '[:space:]')"
        if [ "$value" = "-" ] && [ "$4" = "optional" ]; then value=""; break; fi
        [ -n "$value" ] || value="$now"
        case "$value" in *[!A-Za-z0-9_.,:/+=-]*) echo "有不该出现的字符，再填一次"; continue;; esac
        if [ -n "$value" ] || [ "$4" = "optional" ]; then break; fi
        echo "这一项不能空"
    done
    printf -v "$1" '%s' "$value"
}

echo "—— 爱发电(后台 → 开发者) ——"
ask AFDIAN_USER_ID "user_id" ""
ask AFDIAN_TOKEN "API Token，输入时不显示" "" secret
echo "只认哪个商品的订单。留空 = 所有订单都能换额度"
ask AFDIAN_PLAN_IDS "商品的 plan_id" "" optional
echo "限了商品时，自选发电(不挑商品、自填金额，订单里没有 plan_id)也能换额度吗"
ask AFDIAN_CUSTOM "1 = 能，0 = 不能" "1"
echo "—— New API(个人设置里生成访问令牌，权限勾 api_key 的 read、write、reveal) ——"
ask NEWAPI_URL "地址" "http://127.0.0.1:3000"
ask NEWAPI_USER_ID "用户编号" "1"
ask NEWAPI_TOKEN "访问令牌，输入时不显示" "" secret
ask MODEL "开放的模型" "deepseek-flash"
echo "—— 其余 ——"
ask CHANNEL "爱发电抽成(0.06 = 6%)" "0.06"
ask SUPPORT "赞助模组开发者(0.01 = 1%)" "0.01"
ask VALID_DAYS "充值后几天内有效(0 = 不过期)" "0"
ask SINCE "只认这天起的订单" "$(date +%Y%m%d)"

id ecrelay >/dev/null 2>&1 || useradd --system --no-create-home --shell /sbin/nologin ecrelay
mkdir -p "$APP" "$DATA"
install -m 644 "$DIR/relay_service.py" "$APP/relay_service.py"
chown ecrelay: "$DATA"; chmod 700 "$DATA"

# 先建成只有 root 能读的空文件再写，密钥不会有一刻是敞着的
umask 077
TMP="$(mktemp "$ENV.XXXXXX")"
trap 'rm -f "$TMP"' EXIT
for name in AFDIAN_USER_ID AFDIAN_TOKEN AFDIAN_PLAN_IDS AFDIAN_CUSTOM NEWAPI_URL NEWAPI_USER_ID NEWAPI_TOKEN MODEL CHANNEL SUPPORT VALID_DAYS SINCE; do
    printf '%s=%s\n' "$name" "${!name}" >> "$TMP"
done
mv "$TMP" "$ENV"; chmod 600 "$ENV"
umask 022

cat > /etc/systemd/system/empirecraft-relay.service <<UNIT
[Unit]
Description=EmpireCraft AI top-up
After=network-online.target
Wants=network-online.target

[Service]
User=ecrelay
EnvironmentFile=$ENV
ExecStart=$PY $APP/relay_service.py --port $PORT --data $DATA
Restart=always
RestartSec=3
NoNewPrivileges=true
ProtectSystem=full
ProtectHome=true
PrivateTmp=true

[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable empirecraft-relay >/dev/null 2>&1
systemctl restart empirecraft-relay

echo; echo "自查："
set +e
( set -a; . "$ENV"; set +a; "$PY" "$APP/relay_service.py" --check ); CHECKED=$?
sleep 1
curl -s -m 5 "http://127.0.0.1:$PORT/healthz" | grep -q ok; UP=$?
if [ $UP -ne 0 ]; then echo "服务没起来：journalctl -u empirecraft-relay -n 30 --no-pager"; exit 1; fi
if [ $CHECKED -ne 0 ]; then echo "服务起来了，但上面有一头不通。重跑这个脚本，改填那一项。"; exit 1; fi
echo "装好了。接下来照 说明.md 给 Caddy 加一段。"
