"""验证发布版导出。只使用临时自绘项目，不读取参考图，不启动视频编码。"""
import json
import os
import struct
import subprocess
import sys
import tempfile
import zlib
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE.parent / 'out'
PAINTER = OUT / 'Painter'


def read_png(path):
    """检查 Core 编码器输出的 RGBA8、无行过滤 PNG，返回尺寸和按坐标取样函数。"""
    compressed = bytearray()
    with path.open('rb') as stream:
        assert stream.read(8) == b'\x89PNG\r\n\x1a\n'
        while True:
            length, kind = struct.unpack('>I4s', stream.read(8))
            data = stream.read(length)
            crc, = struct.unpack('>I', stream.read(4))
            assert zlib.crc32(kind + data) == crc, (path, kind)
            if kind == b'IHDR':
                width, height, *format_info = struct.unpack('>IIBBBBB', data)
                assert format_info == [8, 6, 0, 0, 0]
            elif kind == b'IDAT':
                compressed.extend(data)
            elif kind == b'IEND':
                assert length == 0 and not stream.read(1)
                break
    pixels = zlib.decompress(compressed)
    stride = width * 4 + 1
    assert len(pixels) == height * stride and not any(pixels[::stride])

    def sample(x, y):
        start = y * stride + 1 + x * 4
        return tuple(pixels[start:start + 4])

    return (width, height), sample


def example():
    brush = dict(Name='墨线', Size=12, Hardness=1, Spacing=0.12, Flow=1, Opacity=1)

    def spot(layer, x, rgb, tag):
        return dict(Tool='stroke', Layer=layer, Brush=brush, Color=rgb, Phase='试笔',
                    Tag=tag, Points=[dict(X=x, Y=32, Pressure=1)])

    return dict(Width=96, Height=64, Names=['背景', '底色', '亮点'],
                Hidden=[0], LayerOrder=[0, 2, 1], Opacities={'2': 0.5},
                Marks=[spot(1, 24, 0xffffff, '白色'), spot(1, 48, 0xff0000, '红色'),
                       spot(2, 48, 0x0000ff, '蓝色'), spot(2, 72, 0x0000ff, '蓝色')])


def command_for(program):
    if program.suffix.lower() != '.dll':
        return [program]

    config = json.loads(program.with_suffix('.runtimeconfig.json').read_text(encoding='utf-8'))
    options = config['runtimeOptions']
    assert options['framework']['name'] == 'Microsoft.NETCore.App' and 'frameworks' not in options
    deps = json.loads(program.with_suffix('.deps.json').read_text(encoding='utf-8'))
    target = deps['runtimeTarget']['name']
    assert '/' not in target, f'通用 CLI 不应指定运行时标识：{target}'
    assert all('native' not in item for item in deps['targets'][target].values())
    return ['dotnet', program]


def verify(program, folder):
    command = command_for(program)
    usage = subprocess.check_output([*command, '--help'], encoding='utf-8')
    assert all(f' {name} ' in usage for name in ('info', 'render', 'video'))
    if program.suffix.lower() == '.dll':
        assert usage.startswith('dotnet ') and program.name in usage and '[open ' not in usage

    source = folder / '图层 练习.paintjson'
    target = folder / '合成.png'
    proof = folder / '检查.png'
    book = example()
    source.write_text(json.dumps(book, ensure_ascii=False), encoding='utf-8')
    info = json.loads(subprocess.check_output([*command, 'info', source]))
    assert info['count'] == 4 and info['LayerOrder'] == [0, 2, 1]
    assert info['BackgroundLayer'] == 0 and info['tags']['蓝色'] == 2

    def render(*options):
        subprocess.run([*command, 'render', source, target, *options], check=True)
        return read_png(target)

    size, pixel = render()
    assert size == (96, 64) and pixel(0, 0)[3] == 0
    assert pixel(24, 32) == (255, 255, 255, 255)
    assert pixel(48, 32) == (255, 0, 0, 255) and pixel(72, 32) == (0, 0, 255, 128)
    expected = target.read_bytes()
    before = target.stat().st_mtime_ns
    render()
    after = target.stat().st_mtime_ns
    assert after > before and expected == target.read_bytes()
    failed = subprocess.run([*command, 'render', source, target, '--layer', '99'], capture_output=True)
    assert failed.returncode == 1 and target.stat().st_mtime_ns == after
    assert target.read_bytes() == expected and not list(folder.glob('*.tmp'))

    _, pixel = render('--until', '1')
    assert pixel(24, 32)[3] == 255 and pixel(48, 32)[3] == 0
    _, pixel = render('--layer', '2')
    assert pixel(24, 32)[3] == 0 and pixel(48, 32) == (0, 0, 255, 128)
    size, pixel = render('--crop', '16', '16', '64', '32', '--width', '128',
                         '--highlight', 'tag', '红色', proof)
    proof_size, highlight = read_png(proof)
    assert proof_size == size == (128, 64)
    assert pixel(64, 32) == (255, 0, 0, 255) and highlight(64, 32) == (0, 108, 194, 255)
    assert pixel(16, 32) == highlight(16, 32) == (255, 255, 255, 255)
    book['Hidden'] = []
    source.write_text(json.dumps(book), encoding='utf-8')
    _, pixel = render()
    assert pixel(0, 0) == (255, 255, 255, 255)
    render('--transparent')
    assert target.read_bytes() == expected
    print(f'{program.name}：帮助、透明合成、白色保留、层序、单层、截断、裁切高亮、PNG 校验和覆盖保护通过')
    return info, expected, proof.read_bytes()


def main():
    programs = [Path(p).resolve() for p in sys.argv[1:]]
    if not programs:
        programs = [PAINTER / 'Painter.CLI.dll']
        if os.name == 'nt':
            programs.extend([PAINTER / 'Painter.CLI.exe', PAINTER / 'Painter.exe'])
    work = HERE / 'work'
    work.mkdir(exist_ok=True)
    results = []
    for program in programs:
        with tempfile.TemporaryDirectory(dir=work) as directory:
            results.append(verify(program, Path(directory)))
    if len(results) > 1:
        assert all(item == results[0] for item in results[1:])
        print('各入口的项目信息、普通图和高亮图一致')


if __name__ == '__main__':
    main()
