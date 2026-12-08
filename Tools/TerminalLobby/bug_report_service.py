# -*- coding: utf-8 -*-
"""错误上报的国内线路(2026-12-08 起)：和 Cloudflare 上的 empirecraft-bug-report(Tools/BugReportWorker/worker.js)同一套接口，
跑在大厅进程里。国内连不上 workers.dev，游戏端两条线同时探一下、交给先回话的那条(Scripts/Diagnostics/BugReportUpload.cs)。

  POST https://bug.cmhai.tech/              Caddy 把 bug.cmhai.tech 整个转到本机大厅端口，大厅按 Host 以 bug. 开头交给这里
  POST https://lobby.cmhai.tech/bug-report  同一个接口挂在大厅域名下(bug.cmhai.tech 的解析或 Caddy 没配好时也能交)
  GET  上面两个地址 / /health               {"ok":true,"service":"EmpireCraft Bug Report","line":"china"}，游戏端拿它探线路

上报是 multipart/form-data：字段 empirecraftVersion、worldboxVersion，文件字段 files(只收 Player.log、EmpireCraft-report.txt、
EmpireCraft.debug.log、EmpireCraftModData.json，别的名字略过)。回话同 worker：
  {success, reportId, savedFiles, emailSent, emailError, stored, emailQueued, line}
存到数据目录 bug-reports/<日期>/<reportId>/，另有 manifest.json(版本、时间、各文件大小与 sha256、邮件发没发出去)。
拉回本机看：update_lobby.bat reports。

邮件提醒：数据目录下有 resend_api_key 和 bug_report_mail_to 两个文件(update_lobby.bat mail 设)就用 Resend 发一封，
小的文件作附件(服务器出口只有 3 Mbps，存档大多不附)。邮件在后台发，不耽误回话；发不出去报告照样存着，结果记在 manifest.json。
旧版游戏端只认 emailSent=true 才算交上：邮件排上队就回 true(emailQueued 同为 true)；新版看 stored。
要 Python 3.6 或更高，只用标准库(同 lobby_server.py)。
"""
import asyncio
import base64
import hashlib
import html
import json
import os
import re
import shutil
import time
import urllib.request
import uuid

ALLOWED_FILES = ('EmpireCraft-report.txt', 'EmpireCraft.debug.log', 'Player.log', 'EmpireCraftModData.json')
FIELDS = ('empirecraftVersion', 'worldboxVersion')
# 游戏端自己卡 90 MB(BugReportService.MaximumCombinedUploadBytes)，再给 multipart 的头留点余量
MAX_REPORT_BYTES = 96 * 1024 * 1024
MAX_PART_HEAD = 8 * 1024
MAX_FIELD = 200
DEFAULT_QUOTA = 2 * 1024 * 1024 * 1024
# 同一地址 10 分钟里至多交几份(玩家一般一次一份；连点几下也不该把盘塞满)
REPORTS_PER_WINDOW, WINDOW_SECONDS = 6, 600
# 邮件附件总量上限(原始字节)：出口 3 Mbps，8 MB 经 base64 后半分钟左右传完
MAIL_ATTACH_BYTES = 8 * 1024 * 1024
CHUNK = 256 * 1024
RECEIVE_SECONDS, SEND_SECONDS, MAIL_SECONDS = 60, 60, 120
REPORT_ID = re.compile(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$')
STATUS = {100: 'Continue', 200: 'OK', 400: 'Bad Request', 404: 'Not Found', 405: 'Method Not Allowed', 411: 'Length Required',
          413: 'Payload Too Large', 429: 'Too Many Requests', 500: 'Error', 507: 'Insufficient Storage'}

conf = {'root': None, 'data': None, 'quota': DEFAULT_QUOTA, 'resend_url': 'https://api.resend.com/emails',
        'mail_from': 'EmpireCraft Bug Report <onboarding@resend.dev>'}
recent = {}


def log(*parts):
    print(time.strftime('%Y-%m-%d %H:%M:%S'), 'bug', *parts, flush=True)


def configure(data_dir, quota=None):
    conf['data'] = data_dir
    conf['root'] = os.path.join(data_dir, 'bug-reports')
    if quota:
        conf['quota'] = quota
    os.makedirs(conf['root'], exist_ok=True)
    # 上回收到一半的(进程重启时还没收完的)清掉
    for name in os.listdir(conf['root']):
        if name.startswith('.incoming-'):
            shutil.rmtree(os.path.join(conf['root'], name), ignore_errors=True)


def handles(path, headers):
    if path == '/bug-report' or path.startswith('/bug-report/'):
        return True
    host = headers.get('host', '').split(':')[0].strip().lower()
    return host.startswith('bug.')


def json_bytes(value):
    return json.dumps(value, ensure_ascii=False, separators=(',', ':')).encode('utf-8')


async def respond(writer, status, value, keep):
    body = json_bytes(value)
    headers = {'Content-Type': 'application/json; charset=utf-8', 'Content-Length': str(len(body)), 'Cache-Control': 'no-store',
               'X-Content-Type-Options': 'nosniff', 'Connection': 'keep-alive' if keep else 'close'}
    head = 'HTTP/1.1 %d %s\r\n' % (status, STATUS.get(status, 'Error')) + ''.join('%s: %s\r\n' % pair for pair in headers.items()) + '\r\n'
    writer.write(head.encode('latin-1') + body)
    await asyncio.wait_for(writer.drain(), SEND_SECONDS)
    return keep


async def fail(writer, status, message, keep=False):
    return await respond(writer, status, {'success': False, 'error': message}, keep)


def read_text(name):
    try:
        with open(os.path.join(conf['data'], name), 'r', encoding='utf-8') as handle:
            return handle.read().strip()
    except OSError:
        return ''


def mail_settings():
    key, to = read_text('resend_api_key'), read_text('bug_report_mail_to')
    return (key, to) if key and '@' in to else (None, None)


def admit(address):
    """这个地址眼下还能不能交(近 10 分钟交过几份)。"""
    now = time.time()
    stamps = [at for at in recent.get(address, []) if now - at < WINDOW_SECONDS]
    if len(stamps) >= REPORTS_PER_WINDOW:
        recent[address] = stamps
        return False
    stamps.append(now)
    recent[address] = stamps
    if len(recent) > 5000:
        for key in [key for key, value in recent.items() if not value or now - value[-1] >= WINDOW_SECONDS]:
            recent.pop(key, None)
    return True


def folder_size(path):
    total = 0
    for folder, _, names in os.walk(path):
        for name in names:
            try:
                total += os.path.getsize(os.path.join(folder, name))
            except OSError:
                pass
    return total


def enforce_quota(incoming):
    """总量超了软上限就从最旧的报告删起(按日期目录、再按收到时间)。"""
    reports = []
    total = incoming
    for day in os.listdir(conf['root']):
        day_path = os.path.join(conf['root'], day)
        if day.startswith('.') or not os.path.isdir(day_path):
            continue
        for report in os.listdir(day_path):
            path = os.path.join(day_path, report)
            size = folder_size(path)
            total += size
            try:
                reports.append((day, os.path.getmtime(path), path, size))
            except OSError:
                pass
    for day, _, path, size in sorted(reports):
        if total <= conf['quota']:
            break
        shutil.rmtree(path, ignore_errors=True)
        total -= size
        log('quota: removed', path)
        try:
            os.rmdir(os.path.dirname(path))
        except OSError:
            pass
    return total <= conf['quota']


# ───────── multipart(边收边写盘，不整份进内存) ─────────
def parse_part_head(raw):
    disposition, content_type = '', ''
    for line in raw.decode('utf-8', 'replace').split('\r\n'):
        name, _, value = line.partition(':')
        name = name.strip().lower()
        if name == 'content-disposition':
            disposition = value
        elif name == 'content-type':
            content_type = value.strip()
    params = dict((key.lower(), value) for key, value in re.findall(r';\s*([A-Za-z*]+)="([^"]*)"', disposition))
    return params.get('name', ''), params.get('filename'), content_type


class Collector:
    """接住一段一段的内容：报告文件写进临时目录，表单字段攒成字符串，别的丢掉。"""

    def __init__(self, folder):
        self.folder = folder
        self.fields = {}
        self.files = {}
        self.current = None

    def begin(self, name, filename, content_type):
        self.current = None
        if filename is not None:
            if name == 'files' and filename in ALLOWED_FILES:
                handle = open(os.path.join(self.folder, filename), 'wb')
                self.current = ('file', filename, handle, hashlib.sha256(), [0], content_type)
        elif name in FIELDS:
            self.current = ('field', name, bytearray())

    def feed(self, data):
        if not data or not self.current:
            return
        if self.current[0] == 'file':
            self.current[2].write(data)
            self.current[3].update(data)
            self.current[4][0] += len(data)
        elif len(self.current[2]) < MAX_FIELD * 4:
            self.current[2].extend(data[:MAX_FIELD * 4 - len(self.current[2])])

    def end(self):
        if not self.current:
            return
        if self.current[0] == 'file':
            _, filename, handle, digest, size, content_type = self.current
            handle.close()
            self.files[filename] = {'name': filename, 'size': size[0], 'sha256': digest.hexdigest(), 'contentType': content_type}
        else:
            self.fields[self.current[1]] = self.current[2].decode('utf-8', 'replace').strip()[:MAX_FIELD]
        self.current = None

    def close(self):
        if self.current and self.current[0] == 'file':
            self.current[2].close()
        self.current = None


async def read_multipart(reader, length, boundary, collector):
    delimiter = b'--' + boundary
    marker = b'\r\n' + delimiter
    buffer = bytearray()
    remaining = [length]

    async def more():
        if remaining[0] <= 0:
            raise ValueError('multipart body ended early')
        chunk = await asyncio.wait_for(reader.read(min(CHUNK, remaining[0])), RECEIVE_SECONDS)
        if not chunk:
            raise ConnectionError('upload cut short')
        remaining[0] -= len(chunk)
        buffer.extend(chunk)

    # 开头：前言(一般没有)后面是第一个分隔线
    while True:
        at = buffer.find(delimiter)
        if at >= 0:
            del buffer[:at + len(delimiter)]
            break
        if len(buffer) > MAX_PART_HEAD:
            raise ValueError('no multipart boundary')
        await more()
    while True:
        while len(buffer) < 2:
            await more()
        if buffer[:2] == b'--':
            break
        if buffer[:2] != b'\r\n':
            raise ValueError('bad multipart delimiter')
        del buffer[:2]
        while True:
            at = buffer.find(b'\r\n\r\n')
            if at >= 0:
                break
            if len(buffer) > MAX_PART_HEAD:
                raise ValueError('part head too large')
            await more()
        collector.begin(*parse_part_head(bytes(buffer[:at])))
        del buffer[:at + 4]
        while True:
            at = buffer.find(marker)
            if at >= 0:
                collector.feed(bytes(buffer[:at]))
                del buffer[:at + len(marker)]
                collector.end()
                break
            keep_tail = len(marker) - 1
            if len(buffer) > keep_tail:
                collector.feed(bytes(buffer[:len(buffer) - keep_tail]))
                del buffer[:len(buffer) - keep_tail]
            await more()
    # 结尾分隔线后面剩下的(一般只有 \r\n)读掉，连接才能接着用
    while remaining[0] > 0:
        chunk = await asyncio.wait_for(reader.read(min(CHUNK, remaining[0])), RECEIVE_SECONDS)
        if not chunk:
            raise ConnectionError('upload cut short')
        remaining[0] -= len(chunk)


# ───────── 邮件(Resend，后台线程里发) ─────────
def build_mail(manifest, folder, to):
    attachments, attached, skipped = [], 0, []
    for name in ALLOWED_FILES:
        entry = next((item for item in manifest['files'] if item['name'] == name), None)
        if not entry:
            continue
        if attached + entry['size'] > MAIL_ATTACH_BYTES:
            skipped.append('%s (%.1f MB)' % (name, entry['size'] / 1048576.0))
            continue
        with open(os.path.join(folder, name), 'rb') as handle:
            attachments.append({'filename': name, 'content': base64.b64encode(handle.read()).decode('ascii')})
        attached += entry['size']
    rows = [('Report ID', manifest['reportId']), ('EmpireCraft version', manifest['empirecraftVersion']),
            ('WorldBox version', manifest['worldboxVersion']), ('Report time', manifest['reportTime']),
            ('Received', manifest['receivedAt']), ('Files', str(manifest['savedFiles'])), ('Line', 'china (bug.cmhai.tech)')]
    table = ''.join('<tr><td><strong>%s</strong></td><td>%s</td></tr>' % (html.escape(key), html.escape(str(value))) for key, value in rows)
    note = ''
    if skipped:
        note = '<p>Not attached (too large for mail): %s. Run <code>update_lobby.bat reports</code> to download them.</p>' % \
               html.escape(', '.join(skipped))
    return {
        'from': conf['mail_from'],
        'to': [to],
        'subject': '[EmpireCraft Bug] %s - %s' % (manifest['empirecraftVersion'], manifest['reportId']),
        'html': '<h2>New EmpireCraft Bug Report</h2><p>Received on the mainland line and saved on the Aliyun server.</p>'
                '<table>%s</table>%s' % (table, note),
        'attachments': attachments
    }


def send_mail(manifest, folder, key, to):
    payload = json.dumps(build_mail(manifest, folder, to)).encode('utf-8')
    request = urllib.request.Request(conf['resend_url'], data=payload, method='POST', headers={
        'Authorization': 'Bearer ' + key, 'Content-Type': 'application/json', 'User-Agent': 'EmpireCraft-BugReport/1'})
    with urllib.request.urlopen(request, timeout=MAIL_SECONDS) as response:
        response.read()
        if response.status < 200 or response.status >= 300:
            raise RuntimeError('Resend HTTP %d' % response.status)


def write_manifest(folder, manifest):
    temporary = os.path.join(folder, 'manifest.json.part')
    with open(temporary, 'wb') as handle:
        handle.write(json.dumps(manifest, ensure_ascii=False, indent=2).encode('utf-8'))
    os.replace(temporary, os.path.join(folder, 'manifest.json'))


async def mail_in_background(manifest, folder, key, to):
    loop = asyncio.get_event_loop()
    try:
        await loop.run_in_executor(None, send_mail, manifest, folder, key, to)
        manifest['mail'] = 'sent'
        log('mailed', manifest['reportId'])
    except Exception as problem:
        detail = repr(problem)
        if hasattr(problem, 'read'):
            try:
                detail += ' ' + problem.read()[:300].decode('utf-8', 'replace')
            except Exception:
                pass
        manifest['mail'] = 'failed: ' + detail[:500]
        log('mail failed', manifest['reportId'], detail[:500])
    try:
        write_manifest(folder, manifest)
    except OSError:
        pass  # 报告目录在发信期间被配额删了


# ───────── 收报告 ─────────
async def submit(reader, writer, headers, length, address):
    content_type = headers.get('content-type', '')
    match = re.search(r'boundary=(?:"([^"]+)"|([^;\s]+))', content_type, re.I)
    if not content_type.lower().startswith('multipart/form-data') or not match:
        return await fail(writer, 400, 'Expected multipart/form-data')
    boundary = (match.group(1) or match.group(2)).encode('latin-1')
    if length <= 0:
        return await fail(writer, 411, 'Content-Length is required')
    if length > MAX_REPORT_BYTES:
        return await fail(writer, 413, 'Report too large')
    if not admit(address):
        return await fail(writer, 429, 'Too many reports, try again later')
    if not enforce_quota(length):
        return await fail(writer, 507, 'Report storage is full')
    if headers.get('expect', '').lower() == '100-continue':
        writer.write(b'HTTP/1.1 100 Continue\r\n\r\n')
        await asyncio.wait_for(writer.drain(), SEND_SECONDS)

    report_id = str(uuid.uuid4())
    incoming = os.path.join(conf['root'], '.incoming-' + report_id)
    os.makedirs(incoming)
    collector = Collector(incoming)
    try:
        try:
            await read_multipart(reader, length, boundary, collector)
        finally:
            collector.close()
        if not collector.files:
            shutil.rmtree(incoming, ignore_errors=True)
            return await fail(writer, 400, 'No supported report files received', True)
        now = time.gmtime()
        day = time.strftime('%Y-%m-%d', now)
        manifest = {
            'success': True,
            'reportId': report_id,
            'receivedAt': time.strftime('%Y-%m-%dT%H:%M:%SZ', now),
            'empirecraftVersion': headers.get('x-empirecraft-version', '')[:MAX_FIELD] or collector.fields.get('empirecraftVersion') or 'unknown',
            'worldboxVersion': headers.get('x-worldbox-version', '')[:MAX_FIELD] or collector.fields.get('worldboxVersion') or 'unknown',
            'reportTime': headers.get('x-empirecraft-report-time', '')[:MAX_FIELD] or 'unknown',
            'savedFiles': len(collector.files),
            'files': [collector.files[name] for name in ALLOWED_FILES if name in collector.files],
            'line': 'china',
            'mail': 'off'
        }
        key, to = mail_settings()
        if key:
            manifest['mail'] = 'queued'
        write_manifest(incoming, manifest)
        final = os.path.join(conf['root'], day, report_id)
        os.makedirs(os.path.dirname(final), exist_ok=True)
        os.replace(incoming, final)
    except BaseException:
        shutil.rmtree(incoming, ignore_errors=True)
        raise
    log('stored', report_id, manifest['empirecraftVersion'], ','.join('%s:%d' % (f['name'], f['size']) for f in manifest['files']))
    if key:
        asyncio.ensure_future(mail_in_background(manifest, final, key, to))
    return await respond(writer, 200, {
        'success': True, 'reportId': report_id, 'savedFiles': manifest['savedFiles'],
        'emailSent': bool(key), 'emailQueued': bool(key),
        'emailError': None if key else 'Mail notification is not configured on this line; the report is stored on the server.',
        'stored': True, 'line': 'china'
    }, headers.get('connection', '').lower() != 'close')


async def serve(method, path, query, headers, length, reader, writer, address, keep):
    """处理一个请求(正文还没读)。返回这条连接还能不能接着用。"""
    try:
        if method in ('GET', 'HEAD') and path in ('/', '/health', '/bug-report', '/bug-report/', '/bug-report/health'):
            if length:
                return await fail(writer, 400, 'Unexpected body')
            return await respond(writer, 200, {'ok': True, 'service': 'EmpireCraft Bug Report', 'line': 'china'}, keep)
        if method == 'POST' and path in ('/', '/bug-report', '/bug-report/'):
            return await submit(reader, writer, headers, length, address)
        if method in ('GET', 'HEAD', 'POST'):
            return await fail(writer, 404, 'Not found')
        return await fail(writer, 405, 'Method Not Allowed')
    except ValueError as problem:
        log('bad report:', repr(problem))
        return await fail(writer, 400, 'Malformed multipart body')
    except (ConnectionError, asyncio.TimeoutError, asyncio.IncompleteReadError):
        return False
    except OSError as problem:
        log('storage failed:', repr(problem))
        try:
            return await fail(writer, 500, 'Could not store the report')
        except Exception:
            return False
    except Exception as problem:  # 一份报告出错不拖垮大厅
        log('request failed:', repr(problem))
        try:
            return await fail(writer, 500, 'Failed')
        except Exception:
            return False
