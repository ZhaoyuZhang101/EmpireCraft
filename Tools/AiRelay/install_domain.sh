#!/bin/bash
# 给 Caddy 加上充值域名：只放行游戏要用的三处，New API 的后台不露出去。重复运行不会加两遍。
# 用法：sudo bash install_domain.sh [域名]
set -e
DOMAIN="${1:-ai.cmhai.tech}"
FILE=/etc/caddy/Caddyfile

if [ "$(id -u)" != "0" ]; then echo "请用 root 运行：sudo bash $0"; exit 1; fi
if ! command -v caddy >/dev/null || [ ! -f "$FILE" ]; then echo "没找到 Caddy 或 $FILE"; exit 1; fi
case "$DOMAIN" in *[!A-Za-z0-9.-]*) echo "域名不对"; exit 1;; esac

if grep -qF "$DOMAIN {" "$FILE"; then
    echo "$FILE 里已经有 $DOMAIN，没有改动"
else
    BACKUP="$FILE.$(date +%Y%m%d%H%M%S)"
    cp -p "$FILE" "$BACKUP"
    cat >> "$FILE" <<CADDY

$DOMAIN {
    handle /redeem {
        reverse_proxy 127.0.0.1:8790
    }
    handle /v1/chat/completions {
        reverse_proxy 127.0.0.1:3000
    }
    handle /api/usage/token/ {
        reverse_proxy 127.0.0.1:3000
    }
    handle {
        respond 404
    }
}
CADDY
    # 大厅也靠这份配置：不对就原样放回去，不重载
    if ! caddy validate --config "$FILE" --adapter caddyfile >/tmp/caddy-check.$$ 2>&1; then
        tail -n 5 /tmp/caddy-check.$$; rm -f /tmp/caddy-check.$$
        cp -p "$BACKUP" "$FILE"; echo "配置没通过检查，已放回原样"; exit 1
    fi
    rm -f /tmp/caddy-check.$$
    if ! systemctl reload caddy; then
        cp -p "$BACKUP" "$FILE"; systemctl reload caddy || true
        echo "Caddy 没能重载，已放回原样"; exit 1
    fi
    echo "加好了，原来的配置存在 $BACKUP"
fi

echo "等证书，最多一分钟……"
code() { curl -s -m 10 -o /dev/null -w '%{http_code}' "$@" || true; }
for _ in $(seq 12); do
    [ "$(code "https://$DOMAIN/")" = "404" ] && break
    sleep 5
done
good=1
look() { if [ "$2" = "$3" ]; then echo "  对    $1"; else echo "  不对  $1：应为 $3，实为 $2"; good=0; fi; }
look "充值开通"         "$(code -X POST -d '{"order":"1"}' "https://$DOMAIN/redeem")" 404
look "AI 调用要密钥"    "$(code -X POST -H 'Content-Type: application/json' -d '{}' "https://$DOMAIN/v1/chat/completions")" 401
look "查余额要密钥"     "$(code "https://$DOMAIN/api/usage/token/")" 401
look "后台没露出去"     "$(code "https://$DOMAIN/api/status")" 404
[ $good = 1 ] && echo "域名通了。" || { echo "有不对的。域名解析了没有？看 journalctl -u caddy -n 30 --no-pager"; exit 1; }
