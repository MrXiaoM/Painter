"""验证发布版的独立工程、无损转换、差分与动画。只用临时自绘稿和随程序发布的示例。"""
import json
import os
import shutil
import subprocess
import tempfile
from pathlib import Path

from verify_export import HERE, OUT, PAINTER, command_for, example, read_png

FACIAL = OUT / 'facial'
SHAPES = ('闭口', '微张', '啊', '咿', '呜', '欸', '哦', '笑', '撇嘴')


def verify(folder):
    # 只带通用包的五个文件，避免从同目录的 Windows 程序或跟踪环境误取依赖。
    package = folder / '独立 DLL'
    package.mkdir()
    for name in ('Facial.CLI.dll', 'Facial.CLI.runtimeconfig.json', 'Facial.CLI.deps.json',
                 'Facial.Core.dll', 'Painter.Core.dll'):
        shutil.copyfile(FACIAL / name, package / name)
    facial = command_for(package / 'Facial.CLI.dll')
    painter = command_for(PAINTER / 'Painter.CLI.dll')

    def run(cmd, *args, fail=False):
        result = subprocess.run([*cmd, *args], cwd=folder, capture_output=True, timeout=30)
        assert result.returncode == int(fail), (args, result.stderr.decode('utf-8', 'replace'))
        return result.stdout

    def write(name, value):
        file = folder / name
        file.write_text(json.dumps(value, ensure_ascii=False), encoding='utf-8')
        return file

    # 已满 48 层的源稿，包含眼、嘴但没有闭眼差分、口腔或发根。
    original = example()
    original['Names'] = ['背景', '左眼', '右眼', '嘴'] + [f'部件{i}' for i in range(44)]
    original['Marks'].append(dict(original['Marks'][0], Layer=3, Points=[dict(X=48, Y=52, Pressure=1)]))
    source = write('绘画 原稿.paintjson', original)
    before = source.read_bytes()
    run(painter, 'render', source, '原角色.png')
    draft = folder / '草稿.facial'
    run(facial, 'convert', source, draft)
    run(facial, 'convert', source, draft, fail=True)
    assert source.read_bytes() == before
    run(facial, 'render', source, '自然', '错误入口.png', fail=True)
    source.rename(folder / '已移开.paintjson')
    converted = json.loads(draft.read_bytes())
    assert converted['Format'] == 'Facial' and converted['Version'] == 1
    assert all(any(word in task for task in converted['Pending']) for word in ('隐藏前发', '后枕', '衣领', '不透明部件', '小幅转头'))
    assert len(converted['Nodes']) == 48 and not converted.get('MouthSheet')
    assert [n['SourceLayer'] for n in converted['Nodes'][:3]] == [0, 2, 1]
    for node in converted['Nodes']:
        marks = [m for m in original['Marks'] if m['Layer'] == node['SourceLayer']]
        assert len(marks) == len(node['Art']) and not node.get('Hair') and not node.get('Seam')
        for m, copy in zip(marks, node['Art']):
            assert copy['Layer'] == 0 and copy['Color'] == m['Color'] and copy['Tool'] == m['Tool']
            assert all(copy['Brush'][key] == val for key, val in m['Brush'].items())
            assert [(p['X'], p['Y'], p['Pressure']) for p in copy['Points']] == [
                (p['X'], p['Y'], p.get('Pressure', 1)) for p in m['Points']]
    assert json.loads(run(facial, 'check', draft, fail=3))['Issues']
    for name in ('自然', '闭眼', '啊'):
        png = folder / ('草稿' + name + '.png')
        run(facial, 'render', draft, name, png)
        assert png.read_bytes() == (folder / '原角色.png').read_bytes()
    converted['Nodes'].append(dict(converted['Nodes'][2], Name='新增', Role='固定'))
    extra = write('扩充.facial', converted)
    assert len(json.loads(run(facial, 'info', extra))['Nodes']) == 49
    run(facial, 'info', write('伪工程.facial', original), fail=True)
    run(facial, 'info', write('版本.facial', dict(converted, Version=99)), fail=True)
    print('绘画与面捕分离、原稿不变、独立回读、超过 48 部件、无自动补画和版本检查通过')

    role = folder / '分层 角色.facial'
    run(facial, 'example', role)
    rig = json.loads(run(facial, 'info', role))
    assert not json.loads(run(facial, 'check', role))['Issues'] and rig['LinkedHead']
    assert {'嘴', '左眼', '右眼', '左眼珠', '右眼珠', '左眉', '右眉', '左闭眼', '右闭眼',
            '左笑眼', '右笑眼', '左眼白', '右眼白'} <= set(rig['Parts'])
    assert any(n['Hair'] for n in rig['Nodes']) and rig['MouthSheet']

    from inspect_facial import export_layers
    saved = role.read_bytes()
    layers = export_layers(role, folder / '拆层', package / 'Facial.CLI.dll')
    assert role.read_bytes() == saved
    for group in ('脸底', '脸与五官', '后发', '前发', '颈肩衣领', '隐藏前发', '组合'):
        size, sample = read_png(layers / (group + '.png'))
        assert size == (rig['Width'], rig['Height']) and sample(0, 0)[3] == 0
        assert any(sample(x, y)[3] for y in range(0, size[1], 8) for x in range(0, size[0], 8)), group
    try:
        export_layers(role, layers, package / 'Facial.CLI.dll')
    except FileExistsError:
        pass
    else:
        raise AssertionError('不得覆盖已有拆层图')
    book = json.loads(role.read_bytes())
    assert book['Skeleton']['BrowsOnTop'] is True
    assert {'脸底', '前发', '后发', '鼻尖', '左颊', '右颊', '下唇'} <= set(rig['Parts'])
    seams = {n['Role']: n['Seam'] for n in book['Nodes'] if n.get('Seam')}
    assert {s + r for s in ('左', '右') for r in ('眼', '下睑', '闭眼', '笑眼', '单眨')} <= seams.keys()
    assert all(len(path) >= 2 and all(a['X'] < b['X'] for a, b in zip(path, path[1:])) for path in seams.values())
    springs = [n['Hair'] for n in book['Nodes'] if n.get('Hair')]
    assert any(h['TipY'] < h['Root']['Y'] for h in springs) and any(h['TipY'] > h['Root']['Y'] for h in springs)
    invalid = json.loads(role.read_bytes())
    curve = next(n['Seam'] for n in invalid['Nodes'] if n.get('Seam'))
    curve[1]['X'] = curve[0]['X']
    run(facial, 'info', write('重复横坐标.facial', invalid), fail=True)
    invalid = json.loads(role.read_bytes())
    spring = next(n['Hair'] for n in invalid['Nodes'] if n.get('Hair'))
    spring['TipY'] = spring['Root']['Y']
    run(facial, 'info', write('无长度.facial', invalid), fail=True)

    def render(preset, name, *options, cmd=facial, model=role):
        target = folder / (name + '.png')
        run(cmd, 'render', model, preset, target, *options)
        assert read_png(target)[0] == (rig['Width'], rig['Height'])
        return target.read_bytes()

    neutral = render('自然', '自然')
    assert neutral == render('自然', '内置', model='demo')
    assert neutral != render('闭眼', '闭眼') != render('大笑', '大笑')
    assert neutral == render('点头', '起始') == render('点头', '回正', '--time', '2.55')
    assert neutral != render('点头', '下压', '--time', '0.62')
    assert render('摇头', '转向', '--time', '0.4') != render('摇头', '反向', '--time', '0.96')
    test = write('试姿.json', {'BrowSlopeL': .9, 'BrowR': -.4, 'LookX': -.6})
    flip = write('反向.json', {'BrowSlopeR': .9, 'BrowL': -.4, 'LookX': .6})
    assert neutral != render(test, '眉形', '--mirror') == render(flip, '另一侧')
    run(facial, 'render', role, write('越界.json', {'Jaw': -1}), '越界.png', fail=True)
    fixed = json.loads(role.read_bytes())
    for node in fixed['Nodes']:
        node.pop('Hair', None)
    no_hair = write('固定发束.facial', fixed)
    assert neutral == render('自然', '无摆动', model=no_hair)
    assert render('摇头', '转头惯性', '--time', '.26') != render('摇头', '固定', '--time', '.26', model=no_hair)
    assert render('疑惑', '侧倾') != render('疑惑', '无重力', model=no_hair)
    left = render('眨左眼', '左')
    right = render('眨右眼', '右')
    assert left != right == render('眨左眼', '镜像', '--mirror')
    run(facial, 'render', role, '自然', '左.png', fail=True)
    assert left == (folder / '左.png').read_bytes()
    print('通用包独立运行、闭眼与笑眼、动作、发束惯性和重力、眉形与视线镜像、覆盖保护通过')

    # 用同一个姿态比较，排除五官和肩颈运动引起的假阳性。
    static = write('同姿态.json', dict(Yaw=.8, Pitch=-.04, Roll=.036, LookX=-.16))
    assert render(static, '固定同姿态', model=no_hair) == render('摇头', '固定右转', '--time', '.96', model=no_hair)
    assert render(static, '重力同姿态') != (folder / '反向.png').read_bytes()
    # 旧稿可以加载，不偷偷生成标定数据。关闭置顶时保持原始部件顺序。
    legacy = json.loads(role.read_bytes())
    legacy['Skeleton'].pop('BrowsOnTop')
    for n in legacy['Nodes']:
        n.pop('Seam', None)
        if n.get('Hair'):
            n['Hair'].pop('TipY', None)
    old = write('未标定.facial', legacy)
    assert json.loads(run(facial, 'check', old, fail=3))['Issues']
    assert render('自然', '兼容旧稿', model=old) == neutral
    original_order = dict(book, Skeleton=dict(book['Skeleton'], BrowsOnTop=False))
    behind = write('原层序.facial', original_order)
    # 故意把双眉放到遮挡层下，确保置顶选项即使在示例层序调整后也可测。
    brows = [n for n in book['Nodes'] if n['Role'] in ('左眉', '右眉')]
    blocked = [*brows, *(n for n in book['Nodes'] if n not in brows)]
    assert render('自然', '置顶', model=write('置顶.facial', dict(book, Nodes=blocked))) == neutral
    assert render('自然', '遮眉', model=write('遮眉.facial', dict(original_order, Nodes=blocked))) != neutral
    assert json.loads(run(facial, 'info', behind))['Skeleton']['BrowsOnTop'] is False
    # 只移去单眨差分，正常、笑眼应原样保留。半闭时不能在旧的 .70 阈值处硬切。
    simple = write('无单眨.facial', dict(book, Nodes=[n for n in book['Nodes'] if n['Role'] not in ('左单眨', '右单眨')]))
    assert render('眨左眼', '无单眨', model=simple) != left
    assert render('大笑', '无单眨笑眼', model=simple) == (folder / '大笑.png').read_bytes()
    samples = []
    for i, level in enumerate((.63, .655, .68, .705, .73, .755, .78, .805, .83)):
        name = '闭合' + str(i)
        render(write(name + '.json', dict(BlinkL=level, BlinkR=level)), name)
        pixel = read_png(folder / (name + '.png'))[1]
        samples.append(bytes(c for y in range(400, 550) for x in range(285, 475) for c in pixel(x, y)[:3]))
    delta = [sum(abs(x-y) for x, y in zip(a, b)) for a, b in zip(samples, samples[1:])]
    assert min(delta) > 0 and max(delta) < 4 * sorted(delta)[len(delta)//2], delta
    print('睑缘校验、半闭过渡、单眨差分、眉毛层序、旧工程兼容和同姿态发束对照通过')

    styles = set()
    for style in ('日系', '自然', '简笔', '露齿'):
        sheet = folder / (style + '.paintjson')
        direct = folder / (style + '九格.png')
        run(facial, 'mouths', sheet, style)
        run(facial, 'mouths', direct, style)
        info = json.loads(run(painter, 'info', sheet))
        assert info['BackgroundLayer'] is None and len(info['Names']) == 45
        run(painter, 'render', sheet, '普通.png', '--highlight', 'tag', '啊', '高亮.png')
        assert direct.read_bytes() == (folder / '普通.png').read_bytes()
        size, pixel = read_png(direct)
        proof_size, proof = read_png(folder / '高亮.png')
        assert size == proof_size == (720, 480)
        assert proof(600, 65) == (0, 108, 194, 255)
        r, g, b, alpha = proof(360, 65)
        assert r == g == b and alpha == pixel(360, 65)[3] == 255
        for row in range(3):
            for col in range(3):
                x, y = col * 240, row * 160
                assert pixel(x, y)[3] == 0 and any(pixel(x + 120, y + dy)[3] for dy in range(160))
        styles.add(render('啊', style + '开口', '--mouths', sheet))
    assert len(styles) == 4
    run(facial, 'mouths', '默认.paintjson')
    assert (folder / '默认.paintjson').read_bytes() == (folder / '日系.paintjson').read_bytes()
    delicate = json.loads((folder / '默认.paintjson').read_bytes())
    drawn = {delicate['Names'][mark['Layer']] for mark in delicate['Marks']}
    assert {'啊/舌头', '笑/上牙'} <= drawn and '啊/上牙' not in drawn
    assert not any(name.endswith('舌面亮部') for name in drawn)

    sheet = folder / '自然.paintjson'
    images = {name: render(name, '自绘' + name, '--mouths', sheet) for name in SHAPES}
    assert len(set(images.values())) == len(SHAPES)
    render('说话', '说话', '--time', '1.25', '--mouths', sheet)
    data = json.loads(sheet.read_bytes())
    changed = folder / '改画.paintjson'
    # 只改「啊」的上牙，验证真的读取了改稿、套用在原嘴附近，而且没串格。
    tooth = data['Names'].index('啊/上牙')
    for mark in data['Marks']:
        if mark['Layer'] == tooth:
            mark['Color'] = mark['Shade'] = 0x00ff00
    changed.write_text(json.dumps(data), encoding='utf-8')
    edited = render('啊', '改牙', '--mouths', changed)
    assert edited != images['啊']
    _, pixel = read_png(folder / '改牙.png')
    anchor = rig['Skeleton']['Mouth']
    x, y = round(anchor['X']), round(anchor['Y'])
    assert any(pixel(x, row) == (0, 255, 0, 255) for row in range(y - 16, y + 4))
    assert render('哦', '相邻', '--mouths', changed) == images['哦']
    packed = folder / '内嵌.facial'
    run(facial, 'attach', role, changed, packed)
    changed.unlink()
    assert render('啊', '独立口型', model=packed) == edited
    data['Marks'] = [m for m in data['Marks'] if m['Tag'] != '啊']
    changed.write_text(json.dumps(data), encoding='utf-8')
    for invalid in (role, changed, folder / '已移开.paintjson'):
        run(facial, 'render', role, '啊', '无效.png', '--mouths', invalid, fail=True)
        assert not (folder / '无效.png').exists()
    print('四种风格、日系默认、九格透明稿、Painter 普通图与高亮图、改画打包、说话及错误口型拒绝通过')

    if os.name == 'nt':
        single = folder / '单文件'
        single.mkdir()
        exe = shutil.copyfile(FACIAL / 'Facial.CLI.exe', single / 'Facial.CLI.exe')
        assert json.loads(run([exe], 'info', role)) == rig
        assert render('啊', '单文件', '--mouths', sheet, cmd=[exe]) == images['啊']
        assert render('眨左眼', '内置单眨', cmd=[exe], model='demo') == left
        print('Windows 单文件 CLI 与通用 DLL 的内置单眨、绑定和口型预览一致')


if __name__ == '__main__':
    work = HERE / 'work'
    work.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=work) as temp:
        verify(Path(temp))
