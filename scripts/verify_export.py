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


def verify_brushes(command, folder):
    source = folder / '项目笔刷.paintjson'
    image = folder / '试笔.png'
    brush = dict(Name='Ink', Size=16, Hardness=1, Spacing=0.12, Flow=1, Opacity=1)
    dot = dict(Tool='stroke', Layer=1, Color=0x192334, Brush=brush,
               Points=[dict(X=24, Y=24, Pressure=0.5)])
    book = dict(Width=48, Height=48, Hidden=[0], Marks=[dot])

    def run(*args, fail=False):
        source.write_text(json.dumps(book), encoding='utf-8')
        original = source.read_bytes()
        process = subprocess.run([*command, args[0], source, *args[1:]], capture_output=True, timeout=30)
        assert process.returncode == int(fail), (args, process.stderr)
        assert original == source.read_bytes()
        return process.stdout

    def render(**changes):
        dot['Brush'] = dict(brush, **changes)
        run('render', image)
        return read_png(image)[1]

    # 未提供新字段的旧稿，直径随压力线性变化。预设与历史笔迹同名也不能改写笔迹。
    assert json.loads(run('info'))['Brushes'] == []
    assert render()(27, 24)[3] == 255
    original = image.read_bytes()
    preset = dict(brush, MinSize=0.35, PressureCurve=1.6, PressureFlow=0.4, PressureOpacity=0.7)
    book['Brushes'] = [preset]
    saved = json.loads(run('info'))['Brushes'][0]
    assert all(saved[key] == value for key, value in preset.items())
    render(MinSize=0, PressureCurve=1, PressureFlow=0, PressureOpacity=0)
    assert image.read_bytes() == original
    assert render(PressureCurve=2)(27, 24)[3] == 0
    assert render(MinSize=1)(30, 24)[3] == 255
    assert render(PressureFlow=1)(24, 24)[3] == 128
    assert render(PressureOpacity=1)(24, 24)[3] == 128
    assert render(PressureFlow=1, PressureOpacity=1)(24, 24)[3] == 64
    # 单笔多次印迹会继续积色，但不能超过当前压力下的不透明度上限。
    dot['Points'].append(dict(X=36, Y=24, Pressure=0.5))
    assert render(PressureFlow=1)(30, 24)[3] > 128
    assert render(PressureOpacity=1)(30, 24)[3] == 128
    dot['Points'].pop()
    dot['Brush'] = saved
    run('render', image)
    resumed = image.read_bytes()
    assert resumed != original
    book['Brushes'] = [brush]
    run('render', image)
    assert image.read_bytes() == resumed

    book['Marks'] = []
    book['Brushes'] = [dict(preset, Opacity=0.5)]
    run('swatch', 'ink', image)
    size, pixel = read_png(image)
    assert size == (420, 180) and pixel(300, 135)[0] < pixel(100, 135)[0] < 255
    preview = image.read_bytes()
    run('swatch', '未知', image, fail=True)
    run('swatch', 'Ink', source, fail=True)
    for invalid in ([brush, dict(brush, Name='ink')], [dict(brush, Name=' ')], [None],
                    [dict(brush, PressureCurve=0)], [dict(brush, MinSize=1.1)],
                    [dict(brush, PressureFlow=-1)], [dict(brush, PressureOpacity=2)]):
        book['Brushes'] = invalid
        run('render', image, fail=True)
    assert image.read_bytes() == preview
    return preview, resumed


def verify(program, folder):
    command = command_for(program)
    usage = subprocess.check_output([*command, '--help'], encoding='utf-8')
    assert all(f' {name} ' in usage for name in ('info', 'render', 'video', 'swatch'))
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
    brushes = verify_brushes(command, folder)
    print(f'{program.name}：导出、裁切高亮、PNG、旧稿兼容、项目笔刷、压感、试笔与覆盖保护通过')
    return info, expected, proof.read_bytes(), brushes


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
