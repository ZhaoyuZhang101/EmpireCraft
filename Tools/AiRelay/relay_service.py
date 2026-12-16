#!/usr/bin/env python3
# EmpireCraft AI 充值：凭爱发电订单号发放 New API 的限额密钥(游戏端见 Scripts/GeneralSystems/History/ScribeRelay.cs)。
#   POST /redeem  {"order": "订单号", "key": "已有的密钥，可空"}  →  {"key": "sk-..."}
#     404 没有这笔(没付成、不在范围里)；429 试得太勤；502 爱发电或 New API 没应声，可以重试
#   · 订单以向爱发电查到的为准，不信别人推来的通知；
#   · 一笔订单只加一次额度。重贴发回同一把；带着已有的密钥来，新额度并进那一把；
#   · 半路断了的重试接着办完，不会加两次(见 grant)；
#   · 只监听本机，外面由 Caddy 转进来。订单号、密钥、Token 都不写日志。
# 配置在环境变量里，由 install.sh 写进 /etc/empirecraft-relay.env。只用标准库，Python 3.6 以上。
import argparse
import hashlib
import json
import os
import re
import sqlite3
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from decimal import Decimal, InvalidOperation
from http.server import BaseHTTPRequestHandler, HTTPServer
from socketserver import ThreadingMixIn

ORDER = re.compile(r'^[0-9]{16,40}$')
KEY = re.compile(r'^sk-[A-Za-z0-9_-]{16,160}$')


class Refused(Exception):
    """这笔不办：状态码与缘由"""
    def __init__(self, status, why):
        super().__init__(why)
        self.status, self.why = status, why


class NoRedirect(urllib.request.HTTPRedirectHandler):
    # 带着密钥，不跟着跳走
    def redirect_request(self, *args):
        return None


OPENER = urllib.request.build_opener(NoRedirect)


def log(*parts):
    print(time.strftime('%m-%d %H:%M:%S'), *parts, flush=True)


class Config:
    def __init__(self, env):
        def need(name):
            value = (env.get(name) or '').strip()
            if not value:
                raise SystemExit('缺配置 ' + name)
            return value
        self.afdian_user, self.afdian_token = need('AFDIAN_USER_ID'), need('AFDIAN_TOKEN')
        self.newapi_token, self.newapi_user = need('NEWAPI_TOKEN'), need('NEWAPI_USER_ID')
        self.afdian = (env.get('AFDIAN_URL') or 'https://afdian.com/api/open/query-order').strip()
        self.newapi = (env.get('NEWAPI_URL') or 'http://127.0.0.1:3000').strip().rstrip('/')
        self.model = (env.get('MODEL') or 'deepseek-flash').strip()
        # 只认这些方案(商品)的订单；空 = 都认
        self.plans = {p for p in re.split(r'[,\s]+', env.get('AFDIAN_PLAN_IDS') or '') if p}
        # 只认这天起的订单(单号开头八位是日期)，免得从前的赞助也拿来换
        self.since = (env.get('SINCE') or '').strip()
        if not re.match(r'^\d{8}$', self.since):
            raise SystemExit('SINCE 要写成 20261216 这样')
        # 这三样与模组 Scribe.json 的 relay 一致
        self.support, self.channel = Decimal(env.get('SUPPORT') or '0.01'), Decimal(env.get('CHANNEL') or '0.06')
        self.per_yuan = int(env.get('QUOTA_PER_YUAN') or 500000)
        if not (0 <= self.support < 1 and 0 <= self.channel and self.support + self.channel < 1 and self.per_yuan > 0):
            raise SystemExit('SUPPORT、CHANNEL、QUOTA_PER_YUAN 不对')
        self.days, self.pages = int(env.get('VALID_DAYS') or 0), int(env.get('AFDIAN_PAGES') or 5)

    def quota(self, paid):
        return int(paid * (1 - self.support - self.channel) * self.per_yuan)


def call(method, url, body=None, headers=None):
    """发一次，返回回话的 JSON；没应声、不是 JSON 都算 502"""
    request = urllib.request.Request(url, method=method, data=None if body is None else json.dumps(body).encode('utf-8'),
                                     headers=dict({'Content-Type': 'application/json', 'User-Agent': 'EmpireCraft-Relay/1.0'}, **(headers or {})))
    try:
        with OPENER.open(request, timeout=15) as answer:
            found = json.loads(answer.read(4 << 20).decode('utf-8'))
    except urllib.error.HTTPError as error:
        raise Refused(502, 'upstream %d' % error.code)
    except (OSError, ValueError):
        raise Refused(502, 'upstream silent')
    if not isinstance(found, dict):
        raise Refused(502, 'upstream garbled')
    return found


class Afdian:
    def __init__(self, config):
        self.config = config

    def query(self, params):
        text, now = json.dumps(params, separators=(',', ':')), int(time.time())
        c = self.config
        sign = hashlib.md5(('%sparams%sts%duser_id%s' % (c.afdian_token, text, now, c.afdian_user)).encode('utf-8')).hexdigest()
        found = call('POST', c.afdian, {'user_id': c.afdian_user, 'params': text, 'ts': now, 'sign': sign})
        if found.get('ec') != 200:
            # 多半是 Token、user_id 不对。em 是爱发电的说明，不含密钥
            log('爱发电不认', found.get('ec'), str(found.get('em'))[:80])
            raise Refused(502, 'afdian')
        return found.get('data') or {}

    def paid(self, order):
        """这笔付了多少元；不认的抛 404"""
        # 先指名查；不认这个参数的会照常回第一页，再往后翻几页
        found, page, pages = None, 0, 1
        while found is None and page < min(pages, self.config.pages):
            page += 1
            data = self.query({'page': page, 'out_trade_no': order} if page == 1 else {'page': page})
            rows = [row for row in data.get('list') or [] if isinstance(row, dict)]
            found = next((row for row in rows if str(row.get('out_trade_no')) == order), None)
            if found is None and page == 1:
                # 指名查时的总页数只算查到的，重新问一次全部的
                data = self.query({'page': 1})
                found = next((row for row in data.get('list') or [] if isinstance(row, dict) and str(row.get('out_trade_no')) == order), None)
            pages = int(data.get('total_page') or 1)
        if found is None or int(found.get('status') or 0) != 2:
            raise Refused(404, 'no such order')
        if self.config.plans and str(found.get('plan_id') or '') not in self.config.plans:
            raise Refused(404, 'other plan')
        try:
            paid = Decimal(str(found.get('total_amount')))
        except InvalidOperation:
            raise Refused(502, 'amount')
        if not paid.is_finite() or paid <= 0:
            raise Refused(404, 'nothing paid')
        return paid


class NewApi:
    def __init__(self, config):
        self.config = config

    def ask(self, method, path, body=None):
        c = self.config
        found = call(method, c.newapi + path, body, {'Authorization': 'Bearer ' + c.newapi_token, 'New-Api-User': c.newapi_user})
        if not found.get('success'):
            log('New API 不办', method, path.split('?')[0], str(found.get('message'))[:120])
            raise Refused(502, 'newapi')
        return found.get('data')

    def find(self, name):
        data = self.ask('GET', '/api/token/search?p=1&page_size=20&keyword=' + urllib.parse.quote(name)) or {}
        rows = data.get('items') if isinstance(data, dict) else data
        return next((row for row in rows or [] if row.get('name') == name), None)

    def get(self, at):
        return self.ask('GET', '/api/token/%d' % at)

    def key(self, at):
        key = str((self.ask('POST', '/api/token/%d/key' % at) or {}).get('key') or '')
        if not key:
            raise Refused(502, 'no key')
        return key if key.startswith('sk-') else 'sk-' + key

    def create(self, name, quota):
        self.ask('POST', '/api/token/', {
            'name': name, 'remain_quota': quota, 'unlimited_quota': False, 'expired_time': self.until(),
            'model_limits_enabled': True, 'model_limits': self.config.model, 'allow_user_quota_query': False})

    def until(self):
        return int(time.time()) + self.config.days * 86400 if self.config.days > 0 else -1

    def add(self, row, quota):
        # 照原样送回去，只改额度与期限。New API 只收改后的总数，读与写之间恰好用掉的那一点会补回去
        fresh = {k: row.get(k) for k in ('id', 'name', 'unlimited_quota', 'model_limits_enabled', 'model_limits', 'allow_ips', 'group', 'cross_group_retry')}
        fresh.update(remain_quota=int(row['remain_quota']) + quota, expired_time=self.until(), allow_user_quota_query=False)
        self.ask('PUT', '/api/token/', fresh)


def total(row):
    # 用了多少都不变，只随充值变：凭它认出上回到底加上了没有
    return int(row['remain_quota']) + int(row['used_quota'])


def digest(key):
    return hashlib.sha256(key.encode('utf-8')).hexdigest()


class Relay:
    def __init__(self, config, data):
        self.config, self.afdian, self.newapi = config, Afdian(config), NewApi(config)
        self.lock = threading.Lock()
        os.makedirs(data, exist_ok=True)
        self.db = sqlite3.connect(os.path.join(data, 'relay.db'), check_same_thread=False, isolation_level=None)
        self.db.execute('PRAGMA synchronous=FULL')
        # done=0：记下要办什么了，还没办完。before = 办之前那把的总额；token=0 = 要新开一把
        self.db.execute('CREATE TABLE IF NOT EXISTS orders(code TEXT PRIMARY KEY, paid TEXT, quota INTEGER, token INTEGER, before INTEGER, done INTEGER, at INTEGER)')
        # 密钥只存摘要
        self.db.execute('CREATE TABLE IF NOT EXISTS keys(digest TEXT PRIMARY KEY, token INTEGER)')

    def redeem(self, order, key):
        if not ORDER.match(order) or order[:8] < self.config.since:
            raise Refused(404, 'order')
        # 一次办一笔：同一笔、同一把密钥不会撞上
        with self.lock:
            row = self.row(order)
            if row is None:
                paid = self.afdian.paid(order)
                quota = self.config.quota(paid)
                if quota <= 0:
                    raise Refused(404, 'too little')
                token, before = self.holder(key)
                self.db.execute('INSERT INTO orders VALUES(?,?,?,?,?,0,?)', (order, str(paid), quota, token, before, int(time.time())))
                row = self.row(order)
            quota, token, before, done = row
            if not done:
                token = self.grant(order, quota, token, before)
                self.db.execute('UPDATE orders SET token=?, done=1 WHERE code=?', (token, order))
                log('开通一笔，额度', quota, '令牌', token)
            made = self.newapi.key(token)
            self.db.execute('INSERT OR REPLACE INTO keys VALUES(?,?)', (digest(made), token))
            return made

    def row(self, order):
        return self.db.execute('SELECT quota, token, before, done FROM orders WHERE code=?', (order,)).fetchone()

    def holder(self, key):
        """带来的密钥是不是这里发的、还在不在；不是就另开一把"""
        if not KEY.match(key or ''):
            return 0, 0
        found = self.db.execute('SELECT token FROM keys WHERE digest=?', (digest(key),)).fetchone()
        if found is None:
            return 0, 0
        # 还有没办完的并在这把上：先办完它，不然总额对不上
        for order, quota, before in self.db.execute('SELECT code, quota, before FROM orders WHERE token=? AND done=0', found).fetchall():
            self.grant(order, quota, found[0], before)
            self.db.execute('UPDATE orders SET done=1 WHERE code=?', (order,))
        try:
            return found[0], total(self.newapi.get(found[0]))
        except Refused as refused:
            # 那把在后台删掉了：另开一把。只是没应声的照旧报错，等重试
            if refused.why != 'newapi':
                raise
            return 0, 0

    def grant(self, order, quota, token, before):
        if token == 0:
            # 名字就是单号的摘要：上回开好了没记上的，这回找得到
            name = 'ec-' + digest(order)[:32]
            made = self.newapi.find(name)
            if made is None:
                self.newapi.create(name, quota)
                made = self.newapi.find(name)
            if made is None:
                raise Refused(502, 'created but missing')
            return int(made['id'])
        now = self.newapi.get(token)
        if total(now) < before + quota:
            self.newapi.add(now, quota)
            now = self.newapi.get(token)
        # 用尽、过期的自己不会活过来
        if int(now.get('status') or 1) != 1:
            self.newapi.ask('PUT', '/api/token/?status_only=1', {'id': token, 'status': 1})
        return token


class Gate:
    """试得太勤的拦下：每个地址十分钟 tries 次，全站每分钟 most 次"""
    def __init__(self, tries=12, most=60):
        self.tries, self.most, self.seen, self.lock = tries, most, {}, threading.Lock()

    def passes(self, address):
        now = time.time()
        with self.lock:
            if len(self.seen) > 5000:
                self.seen = {k: v for k, v in self.seen.items() if v and now - v[-1] < 600}
            for name, window, limit in ((address, 600, self.tries), ('*', 60, self.most)):
                kept = [at for at in self.seen.get(name, []) if now - at < window]
                self.seen[name] = kept
                if len(kept) >= limit:
                    return False
            for name in (address, '*'):
                self.seen[name].append(now)
            return True


class Server(ThreadingMixIn, HTTPServer):
    daemon_threads = True


def handler(relay, gate):
    class Handler(BaseHTTPRequestHandler):
        timeout = 20

        def log_message(self, *args):
            pass

        def reply(self, status, body):
            data = json.dumps(body).encode('utf-8')
            self.send_response(status)
            self.send_header('Content-Type', 'application/json; charset=utf-8')
            self.send_header('Content-Length', str(len(data)))
            self.send_header('Cache-Control', 'no-store')
            self.end_headers()
            self.wfile.write(data)

        def do_GET(self):
            self.reply(200, {'ok': True}) if self.path == '/healthz' else self.reply(404, {'error': 'path'})

        def do_POST(self):
            if self.path != '/redeem':
                return self.reply(404, {'error': 'path'})
            # 只有本机的 Caddy 连得进来；它把来客地址接在最后一个
            address = (self.headers.get('X-Forwarded-For') or self.client_address[0]).split(',')[-1].strip()
            if not gate.passes(address):
                return self.reply(429, {'error': 'busy'})
            try:
                size = int(self.headers.get('Content-Length') or 0)
                asked = json.loads(self.rfile.read(size).decode('utf-8')) if 0 < size <= 2048 else None
                order, key = str(asked['order']).strip(), str(asked.get('key') or '').strip()
            except (ValueError, TypeError, KeyError, AttributeError, OSError):
                return self.reply(400, {'error': 'body'})
            try:
                self.reply(200, {'key': relay.redeem(order, key)})
            except Refused as refused:
                log('没办成', refused.status, refused.why)
                self.reply(refused.status, {'error': refused.why})
            except Exception as error:
                log('出错', type(error).__name__)
                self.reply(500, {'error': 'server'})
    return Handler


def check(config):
    """装好后自查：两头的密钥通不通"""
    good = True
    for name, ask in (('爱发电', lambda: Afdian(config).query({'page': 1})), ('New API', lambda: NewApi(config).ask('GET', '/api/token/?p=1&page_size=1'))):
        try:
            ask()
            print('  通  ' + name)
        except Refused as refused:
            good = False
            print('  不通 %s：%s' % (name, refused.why))
    return good


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--port', type=int, default=8790)
    parser.add_argument('--data', default='/var/lib/empirecraft-relay')
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    config = Config(os.environ)
    if args.check:
        sys.exit(0 if check(config) else 1)
    log('充值服务在本机', args.port)
    Server(('127.0.0.1', args.port), handler(Relay(config, args.data), Gate())).serve_forever()


if __name__ == '__main__':
    main()
