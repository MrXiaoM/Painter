# Painter 命令行与绘画脚本

|入口|用途|运行环境|
|---|---|---|
|`dotnet out/Painter/Painter.CLI.dll`|通用 CLI，查看项目、导出 PNG 和视频，无需图形桌面|Windows、Linux、macOS，.NET 10 Runtime|
|`out/Painter/Painter.CLI.exe`|相同命令的单文件版|Windows x64，.NET 10 Runtime|
|`out/Painter/Painter.exe`|Windows 画室，也能执行相同的导出命令|Windows x64，.NET 10 Desktop Runtime|

**使用通用 CLI**：将以下四个文件一起放进 `out/Painter/`。换系统或 CPU 架构时可以沿用同一套文件，只需安装目标平台的 .NET 10 Runtime，不需要两个 EXE。

```text
Painter.CLI.dll
Painter.Core.dll
Painter.CLI.deps.json
Painter.CLI.runtimeconfig.json
```

**从源码发布**：安装 .NET 10 SDK，在仓库根目录运行以下命令。通用版不指定 `-r`，也不生成平台专用启动器。

```sh
dotnet publish src/Painter.CLI/Painter.CLI.csproj -c Release --self-contained false -p:UseAppHost=false -p:PublishSingleFile=false -o out/Painter
```

Windows 上运行 `publish.cmd painter` 可一次将通用 CLI 和两个 Windows x64 单文件程序发布到 `out/Painter/`。不加模块名的 `publish.cmd` 会发布全部模块。只需编译整个解决方案时运行 `dotnet build Painter.slnx -c Release`。`src/Painter.Core` 负责命令解析、执行与渲染，`src/Painter.CLI` 和 `src/Painter.WPF` 分别提供终端和画室入口。

## 直接打开或导出

各平台都在仓库根目录运行，按需替换画稿和输出路径。程序放在其他目录时，替换 `out/Painter/Painter.CLI.dll` 的路径即可。

```sh
dotnet out/Painter/Painter.CLI.dll --help
dotnet out/Painter/Painter.CLI.dll info "练习.paintjson"
dotnet out/Painter/Painter.CLI.dll render "练习.paintjson" "练习.png"
dotnet out/Painter/Painter.CLI.dll render "练习.paintjson" "透明.png" --transparent
```

无参数时 CLI 显示帮助。`info` 返回 JSON，包含画幅、图层状态、实际层序、项目笔刷 `Brushes`、操作数 `count` 和 `phases`、`tags` 计数。

只有 Windows 画室支持 `open`。在仓库根目录用 `cmd` 运行 `out\Painter\Painter.exe open "练习.paintjson"` 可打开项目，不带参数则启动空画室。

## 先试笔，再用同一支笔续画

先写一份独立的 `试笔.paintjson`，`Marks` 留空，`Brushes` 放参考图需要的配方。示例针对根部较实、末端细长的线：

```json
{"Width":320,"Height":192,"Marks":[],"Brushes":[{"Name":"发束细线","Size":8,"Hardness":0.94,"Spacing":0.08,"Flow":1,"Opacity":0.96,"MinSize":0.04,"PressureCurve":1.3,"PressureOpacity":0.15,"Taper":0.28}]}
```

```sh
dotnet out/Painter/Painter.CLI.dll swatch 试笔.paintjson 发束细线 样张.png
```

`swatch` 只读取项目笔刷，不查本机库，不改变画稿。输出为 420 × 180 像素：上排是 0.1 → 1 → 0.1 的压力弧线，下排为满压的一笔与分两笔叠色。实际直径较大时笔触可能交叠、出框，可用独立大画布 `render` 试真实色彩和笔迹。对照目标细节，不合适就改配方、重新生成并目视确认。

选定后把配方保留在正式项目的 `Brushes` 数组里。用 `brush = next(b for b in project["Brushes"] if b["Name"] == "发束细线")` 取回，写笔时用 `mark["Brush"] = brush.copy()` 固定当时的参数。修改项目预设不会追溯改画已经落下的笔。

## 导出绘画视频

仅视频需要本机 FFmpeg。MP4 使用 `libx264`，WebM 使用 `libvpx-vp9`。先在项目中隐藏不想导出的手绘背景。

```sh
dotnet out/Painter/Painter.CLI.dll video "练习.paintjson" "过程.mp4" --speed 2
dotnet out/Painter/Painter.CLI.dll video "练习.paintjson" "带背景.webm"
dotnet out/Painter/Painter.CLI.dll video "练习.paintjson" "透明.webm" --transparent
```

- `--speed` 默认 1，可选 0.25～8。普通 MP4 和 WebM 保留可见背景，透明区域补白。只有 WebM 支持 `--transparent`，此时移除内置白纸，保留可见实色和半透明笔迹。
- 查找顺序：本次命令的 `--ffmpeg "tools/ffmpeg/bin"`，程序旁 `data/video.json` 的 `FFmpegPath`，未配置时查系统 `PATH`。显式路径错误会报错，不会改用其他程序。
- 可指定程序文件或其所在目录。FFmpeg 相对路径以 DLL 或 EXE 所在目录为准，与当前工作目录无关。三个入口放在 `out/Painter/` 时共用 `out/Painter/data/video.json`。可在画室「文件 → 设置 → 回放与视频」填写，也可手动创建该文件：

```json
{"FFmpegPath":"tools/ffmpeg/bin"}
```

## 脚本工作区

绘画脚本统一用 **uv + Python**。每幅画独立放在 `scripts/work/<项目名>/`，不改上级环境。

|项目内路径|用途|
|---|---|
|`pyproject.toml`、`uv.lock`、`.venv/`|本项目依赖、锁、虚拟环境|
|`draw.py`、`log.md`|绘画脚本、逐轮记录与下一步|
|`steps/`、`review/`|编号检查点、同编号的普通图与高亮图|
|`artwork/`|待交付项目与导出图|

Git 已忽略 `scripts/work/` 和 `scripts/archives/`，勿用 `git add -f`。交付位置由用户选。

## 新建项目

在仓库根执行，换用新目录名。中文目录可加 `--name sketch-01`。

```sh
uv init --bare --no-workspace --vcs none --python 3.12 scripts/work/demo
```

在 `scripts/work/demo/` 打开终端：

```sh
uv lock
uv sync --locked --python 3.12
```

示例只用标准库。需要自绘路径运算时用 `uv add shapely` 更新依赖和锁。

## 画一笔，输出两张图

保存为 `draw.py`。脚本从自身位置定位仓库根目录，若程序另放，修改 `cli` 中的 DLL 路径。示例自绘弧线，不读参考图。

```python
import json
import subprocess
from pathlib import Path

here = Path(__file__).resolve().parent
cli = ["dotnet", here.parents[2] / "out" / "Painter" / "Painter.CLI.dll"]
steps, review = here / "steps", here / "review"
for folder in (steps, review):
    folder.mkdir(exist_ok=True)

brush = dict(Name="发束细线", Size=8, Hardness=0.94, Spacing=0.08, Flow=1,
             Opacity=0.96, MinSize=0.04, PressureCurve=1.3, PressureOpacity=0.15, Taper=0.28)
points = [dict(X=x, Y=64 + (x - 160)**2 / 300, Pressure=1)
          for x in range(40, 281, 8)]
mark = dict(Tool="stroke", Layer=1, Phase="净线", Tag="弧线",
            Brush=brush.copy(), Color=0x334155, Points=points)
step = "001"
project = dict(Width=320, Height=192, Names=["底色", "净线"],
               Hidden=[], InkLayers=[1], Brushes=[brush], Marks=[mark])

file = steps / f"{step}.paintjson"
with file.open("x", encoding="utf-8") as stream:
    json.dump(project, stream, ensure_ascii=False)

info = subprocess.check_output([*cli, "info", file])
print(json.loads(info))
subprocess.run([
    *cli, "render", file, review / f"{step}.png",
    "--highlight", "tag", mark["Tag"], review / f"{step}-check.png",
], check=True)
```

## 运行与核对

1. 在示例目录运行 `uv run --locked python draw.py`。若检查点已存在，换新 `step`，别覆盖旧稿。
2. 核对 `count` 为 1，阶段「净线」，标签「弧线」。
3. 对照 `review/001.png` 和 `review/001-check.png`：深色弧线与蓝色弧线应重合。
4. 看过再记入 `log.md`，例如：`001 / 净线弧线 / 新增 1，修复 0 / 两端对齐，通过 / 下一步画下弧线`。

## 放大同一局部

在示例目录运行，得到两张 560 × 200 的图：

```sh
dotnet ../../../out/Painter/Painter.CLI.dll render steps/001.paintjson review/crop.png --crop 20 40 280 100 --width 560 --highlight layer 1 review/check.png
```

## `render` 速查

先建输出目录。项目、普通图和对照图用不同路径。覆盖 PNG 会更新修改时间。

|参数|效果|
|---|---|
|`--transparent`|忽略内置白纸，不抠除白色笔迹。默认跟随项目，隐藏或删除背景层后不加此参数也能导出透明 PNG。|
|`--until N`|取前 N 个操作，含擦除与清空。0 为空白。|
|`--layer 1`|截取操作后仅画 1 号层，即使已隐藏。保留层不透明度，不包含内置白纸。|
|`--crop x y 宽 高`|作品内的像素矩形，左上为原点。先裁后缩。|
|`--width W`|等比缩放，指定时输出宽高均不得超过 8192。|
|`--highlight tag 弧线 对照.png`|同取景双图。也可用 `phase 净线` 或 `layer 1`。只选一个条件，无匹配报错。|

`--highlight layer 1` 保留其他可见层。脚本等进程退出再读图：`0` 成功，`1` 读取、选项或执行错误，`2` 命令格式错误，`130` 为 CLI 取消。

## 离线 `.paintjson` 字段

UTF-8，字段区分大小写。实时会话另用 `Agent.md` 的格式。

|字段|写法|
|---|---|
|`Width`、`Height`|各 32～4096 像素。|
|`Names`、`Hidden`、`InkLayers`|1～48 层，名称下标是层号。后两项存隐藏、线稿置顶层号。置顶层高于普通层。|
|`LayerOrder`|从底到顶的层号数组，不重复。省略时按层号递增，未列出的新层按号追加。移动不改笔序。|
|`BackgroundLayer`|承载内置白纸的层号，旧项目默认 0。设为 `null` 时没有白纸。|
|`Opacities`|按层号设置不透明度，例如 `{"2":0.5}`。范围 0～1，未指定为 1。|
|`Brushes`|可选，最多 128 支项目预设，每项是完整的 `Brush`。名称 1～64 字符，无首尾空白，不区分大小写去重。同名时项目优先，不覆盖本机。旧画稿缺此字段时按空列表读取。|
|`Marks`|按回放顺序保存。每笔指定 `Layer`，可加 `Phase`、`Tag`。|
|`Tool`|`stroke` 画线、`erase` 擦除、`block` 铺块、`fill` 本层填充、`clear` 清空本层。|
|`Points`|画布内像素 `X`、`Y`，`Pressure` 为 `(0,1]`。铺块至少 3 点，清空也传一个点。|
|`Color`、`Shade`|十进制 RGB 整数。默认只设 `Color`，省略 `Shade`；软色用低硬度、低流量的 `stroke` 分次叠涂。仅在确需线性渐变的 `block` 上指定末色 `Shade` 和角度 `Angle`。|
|`Brush`|每笔保存参数，不靠名称重新查表。`Size` 直径 1～300，`Spacing` 间距 0.04～2，`Flow` 与 `Opacity` 为 `(0,1]`，`Hardness` 与 `Grain` 为 0～1，`Taper` 收锋 0～0.5。|
|`Brush.Shape`|`round` 圆形、`square` 方形、`diamond` 菱形、`bristle` 毛刷、`spray` 喷点。默认 `round`。|
|`Brush.Aspect`、`Brush.Rotation`|短轴与长轴之比 0.1～1，顺时针旋转角度。默认 1 和 0。|
|`Brush.MinSize`|最小直径相对 `Size` 的比例 0～1，默认 0；设为 1 时直径不随压力变化。|
|`Brush.PressureCurve`|压力指数 0.25～4，默认 1。大于 1 时轻压更细，小于 1 时更易压粗。|
|`Brush.PressureFlow`、`Brush.PressureOpacity`|流量、整笔不透明度分别受压力影响的程度，0～1，默认均为 0。0 表示固定，1 表示完全跟随。|

`stroke` 和 `erase` 对每个印迹使用 `q = 压力 ** PressureCurve`。直径因子为 `MinSize + (1-MinSize) * q`，间距随实际直径变化；流量和不透明度分别乘以 `1 - 对应强度 * (1-q)`。收锋先调制输入压力。旧画稿省略新参数时仍是线性变径、固定流量和不透明度；填充与铺块不使用压感。

## 从检查点续画

1. 在原目录运行 `uv sync --locked --python 3.12`。查 `log.md`、`info` 和两张校样，确认 `001` 通过。
2. 把 `draw.py` 中从 `step = "001"` 开始的三行换成：

```python
step = "002"
project = json.loads((steps / "001.paintjson").read_text(encoding="utf-8"))
mark["Tag"] = "下弧线"
for point in mark["Points"]:
    point["Y"] += 40
project["Marks"].append(mark)
```

3. 再运行 `uv run --locked python draw.py`。看 `002` 两图：普通图两条弧线，高亮图仅下弧为蓝色。

## 交付与归档

- 重开成稿，对照回放末帧和 PNG。按需核对透明版，交到用户指定位置。
- 脚本、依赖声明与锁、记录、检查点、校样和成稿打包到 `scripts/archives/`，排除参考图、`.venv/` 和缓存。
- 校验 SHA-256，解压试跑后再按用户要求清理。
