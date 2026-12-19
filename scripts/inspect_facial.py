"""用发布版 CLI 导出既有角色的透明拆层图，不改原件或角色绑定。"""
import argparse
import json
import subprocess
import tempfile
from pathlib import Path

CLI = Path(__file__).resolve().parents[1] / 'out/facial/Facial.CLI.dll'
GROUPS = {
    '脸底': {'脸底'},
    '脸与五官': {'脸底', '五官', '左眼', '右眼', '左眼珠', '右眼珠', '左眼白', '右眼白',
                '左下睑', '右下睑', '左眉', '右眉', '左颊', '右颊', '鼻尖', '嘴', '下唇'},
    '后发': {'后发'}, '前发': {'前发'}, '颈肩衣领': {'身体', '颈部', '领里'},
    '隐藏前发': None, '组合': None,
}


def export_layers(source, destination, cli=CLI):
    source, destination = Path(source).resolve(), Path(destination).resolve()
    if source.suffix.lower() != '.facial':
        raise ValueError('请使用独立 .facial 工程，画稿须先转换为草稿。')
    book = json.loads(source.read_text(encoding='utf-8-sig'))
    if book.get('Format') != 'Facial' or book.get('Version') != 1:
        raise ValueError('不支持的工程格式。')
    if destination.exists():
        raise FileExistsError('请指定尚不存在的检查目录：' + str(destination))
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=destination.parent) as tmp:
        proof = Path(tmp) / '拆层图'
        proof.mkdir()
        draft = Path(tmp) / '临时.facial'
        for name, roles in GROUPS.items():
            # 保留所有部件及原始层序，仅改变工作副本的显隐。纸张与固定背景不参与验收。
            nodes = []
            for item in book['Nodes']:
                role = item['Role']
                show = item.get('Visible', True) and role != '固定' and not item.get('Paper')
                if roles is not None:
                    show = show and role in roles
                if name == '隐藏前发' and role == '前发':
                    show = False
                nodes.append(dict(item, Visible=show))
            if not any(n['Visible'] and n['Art'] for n in nodes):
                print(name + '：没有独立可见画材，请核对角色结构与绑定。')
                continue
            draft.write_text(json.dumps(dict(book, Nodes=nodes), ensure_ascii=False), encoding='utf-8')
            subprocess.run(['dotnet', str(cli), 'render', str(draft), '自然', str(proof / (name + '.png'))], check=True)
        proof.rename(destination)
    return destination


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', help='独立角色工程')
    parser.add_argument('destination', help='新的检查图目录')
    args = parser.parse_args()
    print('已导出拆层图，请逐张检查：', export_layers(args.source, args.destination))
