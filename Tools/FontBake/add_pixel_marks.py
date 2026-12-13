"""给像素字形包补几个原字体没有的符号(✓ ✔ › ‹ − ≥ ≤ ≈)：12 格点阵，一格两像素。

用法：python3 add_pixel_marks.py <字形包.glyphs>   (已有的字不动，可重复跑)
"""
import struct
import sys
import zlib

# 字符: (步进格数, 顶边离基线几格, 点阵)
CHECK = ['.......#', '......##', '#....##.', '##..##..', '.####...', '..##....']
MARKS = {
    '✓': (10, 7, CHECK),
    '✔': (10, 7, CHECK),
    '›': (6, 7, ['#...', '.#..', '..#.', '...#', '..#.', '.#..', '#...']),
    '‹': (6, 7, ['...#', '..#.', '.#..', '#...', '.#..', '..#.', '...#']),
    '−': (7, 4, ['#####']),
    '≥': (8, 8, ['#.....', '.##...', '...##.', '.....#', '...##.', '.##...', '#.....', '......', '######']),
    '≤': (8, 8, ['.....#', '...##.', '.##...', '#.....', '.##...', '...##.', '.....#', '......', '######']),
    '≈': (8, 6, ['.##..#', '#..##.', '......', '.##..#', '#..##.']),
}


def main():
    path = sys.argv[1]
    data = open(path, 'rb').read()
    head, count = data[:20], struct.unpack_from('<i', data, 20)[0]
    entries = [struct.unpack_from('<ihhhhhii', data, 24 + i * 22) for i in range(count)]
    blob = data[24 + count * 22:]
    have = {entry[0] for entry in entries}
    added = 0
    for mark, (advance, top, rows) in MARKS.items():
        if ord(mark) in have:
            continue
        pixels = b''.join(bytes(255 if cell == '#' else 0 for cell in row for _ in range(2)) * 2 for row in rows)
        packer = zlib.compressobj(9, zlib.DEFLATED, -15)
        packed = packer.compress(pixels) + packer.flush()
        entries.append((ord(mark), advance * 2, 2, top * 2, len(rows[0]) * 2, len(rows) * 2, len(blob), len(packed)))
        blob += packed
        added += 1
    entries.sort()
    with open(path, 'wb') as out:
        out.write(head + struct.pack('<i', len(entries)))
        for entry in entries:
            out.write(struct.pack('<ihhhhhii', *entry))
        out.write(blob)
    print(f'{added} added, {len(entries)} glyphs')


if __name__ == '__main__':
    main()
