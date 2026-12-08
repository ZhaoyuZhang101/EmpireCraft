# -*- coding: utf-8 -*-
"""模组与政体编辑器更新服务的国内线路(2026-12-08 起)：和 Tools/UpdateService/worker.js(Cloudflare 那条)是同一套接口，
跑在大厅进程里(lobby_server.py 把 /releases/、/admin/、/health 交给这里)。Caddy 把 https://update.cmhai.tech 转到本机大厅端口。

  GET/HEAD /releases/latest.json         模组最新版清单；downloadUrl 按来访的域名现拼(经 Caddy 来的就是 https://update.cmhai.tech/…)
  GET/HEAD /releases/<名字>              模组包、编辑器清单与安装程序(支持 Range)
  PUT  /admin/releases/<名字>.zip        传一个文件(要令牌)
  POST /admin/uploads/<名字>.zip         分片上传：开一个 {size} → PUT …?uploadId=&part=N 传一片 →
       POST …/complete?uploadId= {parts} 合并；POST …/abort?uploadId= 作废(同 worker.js，发布脚本两条线共用一份代码)
  POST /admin/publish                    发模组清单 {version,fileName,sha256,size,releaseNotes[,core]}：先核对包的大小和 sha256，最后才换 latest.json。
       core={version,fileName,sha256,size} 是同一版的 Windows 服务器核心(2026-12-08 起不进模组包，另传一个包)，latest.json 里给出 core.url
       deltas=[{from,fileName,sha256,size}] 是从旧版升上来的增量包(只含改过的文件，2026-12-08)，latest.json 里各给出 url
  GET  /health

令牌：数据目录下的 release_token 文件(一行，update_lobby.bat token 设)；没有这个文件就一概不收上传。
文件都在数据目录的 releases/ 下；总量超过软上限时删最旧的，模组当前那版、编辑器清单和它指着的安装程序不删。
要 Python 3.6 或更高，只用标准库(同 lobby_server.py)。
"""
import asyncio
import hashlib
import hmac
import json
import os
import re
import shutil
import time
import uuid
from urllib.parse import quote, unquote

LATEST = 'latest.json'
MAX_RELEASE_BYTES = 128 * 1024 * 1024
MIN_PART_BYTES = 5 * 1024 * 1024
MAX_PART_BYTES = 95 * 1024 * 1024
MAX_PARTS = 64
MAX_JSON_BYTES = 64 * 1024
DEFAULT_QUOTA = 3 * 1024 * 1024 * 1024
CHUNK = 256 * 1024
# 收发一块最多等多久：国内服务器出口只有 3 Mbps，几个人同时下时一块要好几秒，别轻易掐断
RECEIVE_SECONDS, SEND_SECONDS = 60, 120
SAFE_NAME = re.compile(r'^[0-9A-Za-z._-]{1,180}$')
VERSION = re.compile(r'^[0-9A-Za-z][0-9A-Za-z._-]*$')
UPLOAD_ID = re.compile(r'^[0-9a-f]{32}$')
HOST = re.compile(r'^[0-9A-Za-z.\-:\[\]]{1,255}$')
STATUS = {100: 'Continue', 200: 'OK', 206: 'Partial Content', 400: 'Bad Request', 401: 'Unauthorized', 404: 'Not Found',
          405: 'Method Not Allowed', 409: 'Conflict', 411: 'Length Required', 413: 'Payload Too Large',
          416: 'Range Not Satisfiable', 500: 'Error', 503: 'Service Unavailable'}

conf = {'root': None, 'uploads': None, 'token_path': None, 'quota': DEFAULT_QUOTA}


def log(*parts):
    print(time.strftime('%Y-%m-%d %H:%M:%S'), 'update', *parts, flush=True)


def configure(data_dir, quota=None):
    conf['root'] = os.path.join(data_dir, 'releases')
    conf['uploads'] = os.path.join(data_dir, 'uploads')
    conf['token_path'] = os.path.join(data_dir, 'release_token')
    if quota:
        conf['quota'] = quota
    os.makedirs(conf['root'], exist_ok=True)
    os.makedirs(conf['uploads'], exist_ok=True)
    # 上回没传完、没合并的残片(一天以前的)清掉
    cutoff = time.time() - 86400
    for folder, is_dir in ((conf['uploads'], True), (conf['root'], False)):
        for name in os.listdir(folder):
            path = os.path.join(folder, name)
            try:
                if os.path.getmtime(path) >= cutoff:
                    continue
                if is_dir and os.path.isdir(path):
                    shutil.rmtree(path, ignore_errors=True)
                elif not is_dir and '.part-' in name:
                    os.remove(path)
            except OSError:
                pass


def handles(path):
    return path.startswith('/releases/') or path.startswith('/admin/') or path == '/health'


def safe_name(name):
    # .part- 是收到一半的临时文件
    return bool(SAFE_NAME.match(name or '')) and '..' not in name and '.part-' not in name


def json_bytes(value):
    return json.dumps(value, ensure_ascii=False, separators=(',', ':')).encode('utf-8')


async def respond(writer, status, content_type, body, keep, extra=None):
    headers = {'Content-Type': content_type, 'Content-Length': str(len(body)), 'X-Content-Type-Options': 'nosniff',
               'Cache-Control': 'no-store', 'Connection': 'keep-alive' if keep else 'close'}
    headers.update(extra or {})
    head = 'HTTP/1.1 %d %s\r\n' % (status, STATUS.get(status, 'Error')) + ''.join('%s: %s\r\n' % pair for pair in headers.items()) + '\r\n'
    writer.write(head.encode('latin-1') + body)
    await asyncio.wait_for(writer.drain(), SEND_SECONDS)
    return keep


async def text(writer, status, message, keep):
    return await respond(writer, status, 'text/plain; charset=utf-8', message.encode('utf-8'), keep)


async def reply_json(writer, value, keep, status=200):
    return await respond(writer, status, 'application/json; charset=utf-8', json_bytes(value), keep)


# 来访的地址：经本机 Caddy 转来的认它带的 X-Forwarded-Proto/Host(外头直连伪造这两个头没用)
def origin(headers, local):
    host = headers.get('host', '')
    proto = ''
    if local:
        host = headers.get('x-forwarded-host', '').split(',')[0].strip() or host
        proto = headers.get('x-forwarded-proto', '').split(',')[0].strip().lower()
    if not HOST.match(host):
        host = 'update.cmhai.tech'
    return ('https' if proto == 'https' else 'http') + '://' + host


def release_token():
    try:
        with open(conf['token_path'], 'r', encoding='utf-8') as handle:
            return handle.read().strip()
    except OSError:
        return ''


async def authorize(writer, headers, keep):
    """令牌对了回 None；不对就回话并返回该不该接着用这条连接(正文没读，一律断开)。"""
    token = release_token()
    if not token:
        return await text(writer, 503, 'Release token is not configured', False)
    provided = headers.get('authorization', '').encode('utf-8')
    if hmac.compare_digest(provided, ('Bearer ' + token).encode('utf-8')):
        return None
    await asyncio.sleep(1)  # 猜令牌的慢一点
    return await text(writer, 401, 'Unauthorized', False)


async def read_body(reader, length):
    if length > MAX_JSON_BYTES:
        raise ValueError('body too large')
    return await asyncio.wait_for(reader.readexactly(length), RECEIVE_SECONDS) if length else b''


async def continue_if_asked(writer, headers):
    # curl 传大文件默认先问一声(Expect: 100-continue)；令牌对了再让它发正文
    if headers.get('expect', '').lower() == '100-continue':
        writer.write(b'HTTP/1.1 100 Continue\r\n\r\n')
        await asyncio.wait_for(writer.drain(), SEND_SECONDS)


async def receive_file(reader, length, target, digest=None):
    """正文写进 target 旁边的临时文件，收全了返回临时文件名(调用方再换名)。"""
    temporary = target + '.part-' + uuid.uuid4().hex
    received = 0
    try:
        with open(temporary, 'wb') as handle:
            while received < length:
                chunk = await asyncio.wait_for(reader.read(min(CHUNK, length - received)), RECEIVE_SECONDS)
                if not chunk:
                    raise ConnectionError('upload cut short')
                handle.write(chunk)
                if digest:
                    digest.update(chunk)
                received += len(chunk)
        return temporary
    except BaseException:
        try:
            os.remove(temporary)
        except OSError:
            pass
        raise


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, 'rb') as handle:
        while True:
            block = handle.read(1024 * 1024)
            if not block:
                return digest.hexdigest()
            digest.update(block)


def read_json_file(path):
    try:
        with open(path, 'rb') as handle:
            return json.loads(handle.read().decode('utf-8-sig'))
    except (OSError, ValueError):
        return None


def write_json_atomic(path, value):
    temporary = path + '.part-' + uuid.uuid4().hex
    with open(temporary, 'wb') as handle:
        handle.write(json.dumps(value, ensure_ascii=False, indent=2).encode('utf-8'))
    os.replace(temporary, path)


# ───────── 只留前后两版(用户 2026-12-08："服务器上只保留前后两次更新包，不要多了") ─────────
# 模组包、编辑器安装程序各记"当前这版"和"上一版"的文件(数据目录的 retention.json，不对外)；发新版(模组 /admin/publish、
# 编辑器传清单)时当前挪成上一版，releases/ 里不在这两版里的包一概删掉(传了没发的、探路文件也删)。清单本身不删
def editor_files(manifest):
    files = []
    if isinstance(manifest, dict):
        if manifest.get('fileName'):
            files.append(str(manifest['fileName']))
        for part in manifest.get('parts') or []:
            if isinstance(part, dict) and part.get('fileName'):
                files.append(str(part['fileName']))
    return files


def retention_path():
    return os.path.join(os.path.dirname(conf['root']), 'retention.json')


def remember(kind, current, fallback_previous):
    state = read_json_file(retention_path())
    if not isinstance(state, dict):
        state = {}
    entry = state.get(kind) if isinstance(state.get(kind), dict) else {'current': list(fallback_previous), 'previous': []}
    if sorted(entry.get('current') or []) != sorted(current):
        entry = {'current': list(current), 'previous': list(entry.get('current') or [])}
    state[kind] = entry
    write_json_atomic(retention_path(), state)


def protected_names():
    keep = {LATEST}
    latest = read_json_file(os.path.join(conf['root'], LATEST))
    if isinstance(latest, dict) and latest.get('fileName'):
        keep.add(str(latest['fileName']))
    keep.update(extra_files(latest))
    # 编辑器的清单(名字里有 EditorManifest，内容是 JSON)和它指着的安装程序、分片
    for name in os.listdir(conf['root']):
        if 'EditorManifest' not in name or '.part-' in name:
            continue
        keep.add(name)
        keep.update(editor_files(read_json_file(os.path.join(conf['root'], name))))
    state = read_json_file(retention_path())
    if isinstance(state, dict):
        for entry in state.values():
            if isinstance(entry, dict):
                for key in ('current', 'previous'):
                    keep.update(str(name) for name in entry.get(key) or [])
    return keep


def prune_old_releases():
    keep = protected_names()
    for name in os.listdir(conf['root']):
        if name in keep or '.part-' in name:
            continue
        try:
            os.remove(os.path.join(conf['root'], name))
            log('retention: removed', name)
        except OSError:
            pass


def enforce_quota(incoming):
    entries = []
    total = incoming
    for name in os.listdir(conf['root']):
        path = os.path.join(conf['root'], name)
        try:
            info = os.stat(path)
        except OSError:
            continue
        total += info.st_size
        entries.append((info.st_mtime, name, info.st_size))
    if total <= conf['quota']:
        return
    keep = protected_names()
    for _, name, size in sorted(entries):
        if total <= conf['quota']:
            break
        if name in keep or '.part-' in name:
            continue
        try:
            os.remove(os.path.join(conf['root'], name))
            total -= size
            log('quota: removed', name)
        except OSError:
            pass


def extra_files(stored):
    """清单里模组包以外要一起留着的文件：服务器核心、增量包。"""
    names = []
    if not isinstance(stored, dict):
        return names
    if isinstance(stored.get('core'), dict) and stored['core'].get('fileName'):
        names.append(str(stored['core']['fileName']))
    for delta in stored.get('deltas') or []:
        if isinstance(delta, dict) and delta.get('fileName'):
            names.append(str(delta['fileName']))
    return names


# ───────── 下载 ─────────
def public_manifest(stored, base):
    public = {
        'version': stored.get('version'),
        'downloadUrl': base + '/releases/' + quote(str(stored['fileName'])),
        'sha256': stored.get('sha256'),
        'size': stored.get('size'),
        'publishedAt': stored.get('publishedAt'),
        'releaseNotes': stored.get('releaseNotes', '')
    }
    core = stored.get('core')
    if isinstance(core, dict) and core.get('fileName'):
        public['core'] = {'version': core.get('version'), 'url': base + '/releases/' + quote(str(core['fileName'])),
                          'sha256': core.get('sha256'), 'size': core.get('size')}
    deltas = [d for d in stored.get('deltas') or [] if isinstance(d, dict) and d.get('fileName')]
    if deltas:
        public['deltas'] = [{'from': d.get('from'), 'url': base + '/releases/' + quote(str(d['fileName'])),
                             'sha256': d.get('sha256'), 'size': d.get('size')} for d in deltas]
    return public


async def send_latest(writer, method, headers, local, keep):
    stored = read_json_file(os.path.join(conf['root'], LATEST))
    if not isinstance(stored, dict) or not stored.get('fileName'):
        return await text(writer, 404, 'Not found', keep)
    public = public_manifest(stored, origin(headers, local))
    body = json.dumps(public, ensure_ascii=False, indent=2).encode('utf-8')
    if method == 'HEAD':
        headers_out = {'Content-Type': 'application/json; charset=utf-8', 'Content-Length': str(len(body)), 'Cache-Control': 'no-cache',
                       'Connection': 'keep-alive' if keep else 'close'}
        head = 'HTTP/1.1 200 OK\r\n' + ''.join('%s: %s\r\n' % pair for pair in headers_out.items()) + '\r\n'
        writer.write(head.encode('latin-1'))
        await asyncio.wait_for(writer.drain(), SEND_SECONDS)
        return keep
    return await respond(writer, 200, 'application/json; charset=utf-8', body, keep, {'Cache-Control': 'no-cache'})


async def send_file(writer, method, path, headers, keep):
    try:
        info = os.stat(path)
        handle = open(path, 'rb')
    except OSError:
        return await text(writer, 404, 'Not found', keep)
    with handle:
        size = info.st_size
        start, end, status = 0, size - 1, 200
        wanted = headers.get('range', '').strip()
        match = re.match(r'^bytes=(\d*)-(\d*)$', wanted)
        if wanted and match and (match.group(1) or match.group(2)):
            if match.group(1):
                start = int(match.group(1))
                if match.group(2):
                    end = min(int(match.group(2)), size - 1)
            else:
                start = max(0, size - int(match.group(2)))
            if start > end or start >= size:
                return await respond(writer, 416, 'text/plain; charset=utf-8', b'', keep, {'Content-Range': 'bytes */%d' % size})
            status = 206
        length = end - start + 1 if size else 0
        out = {'Content-Type': 'application/zip', 'Content-Length': str(length), 'Accept-Ranges': 'bytes',
               'ETag': '"%x-%x"' % (size, int(info.st_mtime)),
               'Last-Modified': time.strftime('%a, %d %b %Y %H:%M:%S GMT', time.gmtime(info.st_mtime)),
               'Cache-Control': 'no-cache', 'X-Content-Type-Options': 'nosniff', 'Connection': 'keep-alive' if keep else 'close'}
        if status == 206:
            out['Content-Range'] = 'bytes %d-%d/%d' % (start, end, size)
        head = 'HTTP/1.1 %d %s\r\n' % (status, STATUS[status]) + ''.join('%s: %s\r\n' % pair for pair in out.items()) + '\r\n'
        writer.write(head.encode('latin-1'))
        await asyncio.wait_for(writer.drain(), SEND_SECONDS)
        if method == 'HEAD':
            return keep
        handle.seek(start)
        left = length
        while left > 0:
            block = handle.read(min(CHUNK, left))
            if not block:
                raise ConnectionError('file shrank while sending')
            writer.write(block)
            left -= len(block)
            await asyncio.wait_for(writer.drain(), SEND_SECONDS)
    return keep


# ───────── 上传 ─────────
async def put_release(reader, writer, name, headers, length, keep):
    if not safe_name(name) or not name.lower().endswith('.zip') or name == LATEST:
        return await text(writer, 400, 'Invalid release name', False)
    if length <= 0 or length > MAX_RELEASE_BYTES:
        return await text(writer, 413, 'Invalid package size', False)
    enforce_quota(length)
    await continue_if_asked(writer, headers)
    target = os.path.join(conf['root'], name)
    previous_editor = editor_files(read_json_file(target)) if 'EditorManifest' in name else []
    temporary = await receive_file(reader, length, target)
    os.replace(temporary, target)
    log('stored', name, length)
    if 'EditorManifest' in name:
        # 编辑器发新版的最后一步是传清单(publish-editor.ps1)：这时才算换版，只留新旧两版
        manifest = read_json_file(target)
        if editor_files(manifest):
            remember('editor', editor_files(manifest), previous_editor)
            prune_old_releases()
    return await reply_json(writer, {'ok': True, 'key': 'releases/' + name}, keep)


def upload_folder(upload_id, name):
    if not UPLOAD_ID.match(upload_id or ''):
        return None
    folder = os.path.join(conf['uploads'], upload_id)
    meta = read_json_file(os.path.join(folder, 'meta.json'))
    return folder if isinstance(meta, dict) and meta.get('name') == name else None


async def multipart(reader, writer, method, rest, query, headers, length, keep):
    action = ''
    if '/' in rest:
        rest, action = rest.split('/', 1)
    name = unquote(rest)
    if not safe_name(name) or not name.lower().endswith('.zip'):
        return await text(writer, 400, 'Invalid release name', False)
    params = dict(part.partition('=')[::2] for part in query.split('&') if part)
    upload_id = unquote(params.get('uploadId', ''))

    if method == 'POST' and action == '':
        body = json.loads((await read_body(reader, length)).decode('utf-8-sig') or '{}')
        size = body.get('size') if isinstance(body, dict) else 0
        if not isinstance(size, int) or isinstance(size, bool) or size <= 0 or size > MAX_RELEASE_BYTES:
            return await text(writer, 413, 'Invalid package size', keep)
        enforce_quota(size)
        upload_id = uuid.uuid4().hex
        folder = os.path.join(conf['uploads'], upload_id)
        os.makedirs(folder)
        write_json_atomic(os.path.join(folder, 'meta.json'), {'name': name, 'size': size, 'at': time.time()})
        return await reply_json(writer, {'ok': True, 'key': 'releases/' + name, 'uploadId': upload_id,
                                         'minPartBytes': MIN_PART_BYTES, 'maxPartBytes': MAX_PART_BYTES}, keep)

    folder = upload_folder(upload_id, name)
    if not upload_id:
        return await text(writer, 400, 'uploadId is required', False)
    if not folder:
        return await text(writer, 404, 'Upload not found', False)

    if method == 'PUT' and action == '':
        try:
            part = int(params.get('part', '0'))
        except ValueError:
            part = 0
        if part < 1 or part > MAX_PARTS:
            return await text(writer, 400, 'Invalid part number', False)
        if length <= 0 or length > MAX_PART_BYTES:
            return await text(writer, 413, 'Invalid part size', False)
        await continue_if_asked(writer, headers)
        digest = hashlib.md5()
        target = os.path.join(folder, 'part-%d' % part)
        temporary = await receive_file(reader, length, target, digest)
        os.replace(temporary, target)
        etag = digest.hexdigest()
        with open(target + '.etag', 'w') as handle:
            handle.write(etag)
        return await reply_json(writer, {'ok': True, 'partNumber': part, 'etag': etag}, keep)

    if method == 'POST' and action == 'complete':
        body = json.loads((await read_body(reader, length)).decode('utf-8-sig') or '{}')
        parts = body.get('parts') if isinstance(body, dict) else None
        if not isinstance(parts, list) or not parts or len(parts) > MAX_PARTS:
            return await text(writer, 400, 'Invalid parts', keep)
        clean = []
        for entry in parts:
            try:
                clean.append((int(entry.get('partNumber')), str(entry.get('etag') or '')))
            except (AttributeError, TypeError, ValueError):
                return await text(writer, 400, 'Invalid parts', keep)
        clean.sort()
        for number, etag in clean:
            piece = os.path.join(folder, 'part-%d' % number)
            try:
                with open(piece + '.etag', 'r') as handle:
                    saved = handle.read().strip()
            except OSError:
                saved = ''
            if number < 1 or not etag or saved != etag or not os.path.isfile(piece):
                return await text(writer, 400, 'Invalid parts', keep)
        target = os.path.join(conf['root'], name)
        temporary = target + '.part-' + uuid.uuid4().hex
        total = 0
        try:
            with open(temporary, 'wb') as out:
                for number, _ in clean:
                    with open(os.path.join(folder, 'part-%d' % number), 'rb') as piece:
                        shutil.copyfileobj(piece, out, 1024 * 1024)
                    total = out.tell()
                    if total > MAX_RELEASE_BYTES:
                        raise ValueError('too large')
            os.replace(temporary, target)
        except ValueError:
            os.remove(temporary)
            return await text(writer, 413, 'Invalid package size', keep)
        shutil.rmtree(folder, ignore_errors=True)
        log('assembled', name, total)
        return await reply_json(writer, {'ok': True, 'key': 'releases/' + name, 'size': total}, keep)

    if method == 'POST' and action == 'abort':
        await read_body(reader, length)
        shutil.rmtree(folder, ignore_errors=True)
        return await reply_json(writer, {'ok': True}, keep)

    return await text(writer, 404, 'Not found', False)


def validate_manifest(manifest):
    if not isinstance(manifest, dict):
        return 'Manifest body is required'
    if not VERSION.match(str(manifest.get('version') or '')):
        return 'Invalid version'
    name = manifest.get('fileName')
    if not isinstance(name, str) or not safe_name(name) or not name.lower().endswith('.zip'):
        return 'Invalid fileName'
    if not re.match(r'^[0-9a-fA-F]{64}$', str(manifest.get('sha256') or '')):
        return 'Invalid sha256'
    size = manifest.get('size')
    if not isinstance(size, int) or isinstance(size, bool) or size <= 0 or size > MAX_RELEASE_BYTES:
        return 'Invalid size'
    core = manifest.get('core')
    if core is not None:
        if not isinstance(core, dict):
            return 'Invalid core'
        if str(core.get('version') or '') != str(manifest.get('version')):
            return 'Core version must match the mod version'
        core_name = core.get('fileName')
        if not isinstance(core_name, str) or not safe_name(core_name) or not core_name.lower().endswith('.zip') or core_name == name:
            return 'Invalid core fileName'
        if not re.match(r'^[0-9a-fA-F]{64}$', str(core.get('sha256') or '')):
            return 'Invalid core sha256'
        core_size = core.get('size')
        if not isinstance(core_size, int) or isinstance(core_size, bool) or core_size <= 0 or core_size > MAX_RELEASE_BYTES:
            return 'Invalid core size'
    deltas = manifest.get('deltas')
    if deltas is not None:
        if not isinstance(deltas, list) or len(deltas) > 8:
            return 'Invalid deltas'
        seen = {name, (core or {}).get('fileName')}
        for delta in deltas:
            if not isinstance(delta, dict) or not VERSION.match(str(delta.get('from') or '')) or \
                    str(delta.get('from')) == str(manifest.get('version')):
                return 'Invalid delta from'
            delta_name = delta.get('fileName')
            if not isinstance(delta_name, str) or not safe_name(delta_name) or not delta_name.lower().endswith('.zip') or \
                    delta_name in seen:
                return 'Invalid delta fileName'
            seen.add(delta_name)
            if not re.match(r'^[0-9a-fA-F]{64}$', str(delta.get('sha256') or '')):
                return 'Invalid delta sha256'
            delta_size = delta.get('size')
            if not isinstance(delta_size, int) or isinstance(delta_size, bool) or delta_size <= 0 or \
                    delta_size > MAX_RELEASE_BYTES:
                return 'Invalid delta size'
    return None


async def check_package(name, size, sha256):
    """传上来的包在不在、大小和 sha256 对不对；对的话返回 None，不对返回原因。"""
    path = os.path.join(conf['root'], name)
    if not os.path.isfile(path) or os.path.getsize(path) != size:
        return 'Uploaded package %s is missing or has a different size' % name
    actual = await asyncio.get_event_loop().run_in_executor(None, sha256_of, path)
    if actual != sha256.lower():
        return 'Uploaded package %s has a different sha256' % name
    return None


async def publish(reader, writer, headers, length, local, keep):
    manifest = json.loads((await read_body(reader, length)).decode('utf-8-sig') or 'null')
    problem = validate_manifest(manifest)
    if problem:
        return await text(writer, 400, problem, keep)
    problem = await check_package(manifest['fileName'], manifest['size'], manifest['sha256'])
    core = manifest.get('core')
    if not problem and core:
        problem = await check_package(core['fileName'], core['size'], core['sha256'])
    deltas = manifest.get('deltas') or []
    for delta in deltas:
        if not problem:
            problem = await check_package(delta['fileName'], delta['size'], delta['sha256'])
    if problem:
        return await text(writer, 409, problem, keep)
    stored = {
        'version': manifest['version'],
        'fileName': manifest['fileName'],
        'sha256': manifest['sha256'].lower(),
        'size': manifest['size'],
        'publishedAt': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()),
        'releaseNotes': str(manifest.get('releaseNotes') or '')[:8000]
    }
    if core:
        stored['core'] = {'version': core['version'], 'fileName': core['fileName'], 'sha256': core['sha256'].lower(), 'size': core['size']}
    if deltas:
        stored['deltas'] = [{'from': d['from'], 'fileName': d['fileName'], 'sha256': d['sha256'].lower(), 'size': d['size']}
                            for d in deltas]
    old = read_json_file(os.path.join(conf['root'], LATEST))
    old_files = []
    if isinstance(old, dict) and old.get('fileName'):
        old_files.append(str(old['fileName']))
        old_files.extend(extra_files(old))
    write_json_atomic(os.path.join(conf['root'], LATEST), stored)
    remember('mod', [stored['fileName']] + extra_files(stored), old_files)
    prune_old_releases()
    enforce_quota(0)
    log('published', stored['version'], stored['fileName'], core['fileName'] if core else '-', '%d delta(s)' % len(deltas))
    public = public_manifest(stored, origin(headers, local))
    return await reply_json(writer, {'ok': True, 'manifest': public}, keep)


async def serve(method, path, query, headers, length, reader, writer, local, keep):
    """处理一个请求(正文还没读)。返回这条连接还能不能接着用。"""
    try:
        if path == '/health' and method in ('GET', 'HEAD'):
            await read_body(reader, length)
            return await reply_json(writer, {'ok': True, 'service': 'EmpireCraft Update', 'line': 'china'}, keep)

        if path.startswith('/releases/') and method in ('GET', 'HEAD'):
            await read_body(reader, length)
            name = unquote(path[len('/releases/'):])
            if name == LATEST:
                return await send_latest(writer, method, headers, local, keep)
            if not safe_name(name):
                return await text(writer, 404, 'Not found', keep)
            return await send_file(writer, method, os.path.join(conf['root'], name), headers, keep)

        if path.startswith('/admin/'):
            if method not in ('PUT', 'POST'):
                return await text(writer, 405, 'Method not allowed', False)
            refused = await authorize(writer, headers, keep)
            if refused is not None:
                return refused
            if method == 'PUT' and path.startswith('/admin/releases/'):
                return await put_release(reader, writer, unquote(path[len('/admin/releases/'):]), headers, length, keep)
            if path.startswith('/admin/uploads/'):
                return await multipart(reader, writer, method, path[len('/admin/uploads/'):], query, headers, length, keep)
            if method == 'POST' and path == '/admin/publish':
                return await publish(reader, writer, headers, length, local, keep)
            return await text(writer, 404, 'Not found', False)

        return await text(writer, 404, 'Not found', False)
    except ValueError as problem:
        log('bad request:', repr(problem))
        return await text(writer, 400, 'Bad request', False)
    except (ConnectionError, asyncio.TimeoutError, asyncio.IncompleteReadError):
        return False
    except Exception as problem:  # 一个请求出错不拖垮大厅
        log('request failed:', repr(problem))
        try:
            return await text(writer, 500, 'Failed', False)
        except Exception:
            return False
