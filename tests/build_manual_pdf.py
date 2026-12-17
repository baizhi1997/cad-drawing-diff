import base64
import subprocess
from pathlib import Path
import pymupdf

ROOT = Path(__file__).resolve().parent.parent
IMG_PATH = ROOT / "docs" / "preview.svg"
if not IMG_PATH.exists():
    IMG_PATH = ROOT / "docs" / "preview.png"
if not IMG_PATH.exists():
    IMG_PATH = ROOT / "tests" / "result_test.png"
HTML_PATH = ROOT / "tests" / "_manual.html"
PDF_PATH = ROOT / "CAD图纸核对工具使用说明.pdf"
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
if not Path(EDGE).exists():
    EDGE = r"C:\Program Files\Microsoft\Edge\Application\msedge.exe"


def main():
    img_b64 = ""
    if IMG_PATH.exists():
        img_b64 = base64.b64encode(IMG_PATH.read_bytes()).decode("ascii")

    mime = "image/svg+xml" if IMG_PATH.suffix.lower() == ".svg" else "image/png"
    img_block = (
        f'<div class="figure"><img src="data:{mime};base64,{img_b64}" alt="云线核对效果图"/>'
        f'<div class="caption">图 1：云线自动圈选、微软雅黑背景遮罩标注及右侧变更汇总表示例（独立图层 REV_DIFF_CLOUD）</div></div>'
        if img_b64 else ""
    )

    html = f"""<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8"/>
<title>CAD 图纸智能核对工具使用说明</title>
<style>
  @page {{
    size: A4;
    margin: 12mm 14mm 12mm 14mm;
  }}
  body {{
    font-family: "Microsoft YaHei", "PingFang SC", "SimSun", sans-serif;
    color: #1f2937;
    font-size: 9.5pt;
    line-height: 1.48;
    margin: 0;
  }}
  .header-banner {{
    border-left: 5px solid #186cd6;
    background: #f0f6ff;
    padding: 14px 18px;
    border-radius: 4px;
    margin-bottom: 16px;
  }}
  .header-banner h1 {{
    margin: 0 0 6px 0;
    font-size: 18pt;
    color: #0f3d7a;
  }}
  .header-banner p {{
    margin: 0;
    font-size: 9.5pt;
    color: #4b5563;
  }}
  h2 {{
    font-size: 12.5pt;
    color: #0f3d7a;
    border-bottom: 1.5px solid #cbd5e1;
    padding-bottom: 4px;
    margin-top: 16px;
    margin-bottom: 8px;
    page-break-after: avoid;
  }}
  h3 {{
    font-size: 10.5pt;
    color: #1e40af;
    margin-top: 10px;
    margin-bottom: 4px;
    page-break-after: avoid;
  }}
  p, ul, ol {{
    margin: 4px 0 8px 0;
  }}
  ul, ol {{
    padding-left: 20px;
  }}
  li {{
    margin-bottom: 3px;
  }}
  table {{
    width: 100%;
    border-collapse: collapse;
    margin: 6px 0 10px 0;
    font-size: 8.8pt;
  }}
  tr {{
    page-break-inside: avoid;
  }}
  th, td {{
    border: 1px solid #cbd5e1;
    padding: 4px 7px;
    text-align: left;
    vertical-align: top;
  }}
  th {{
    background: #f1f5f9;
    color: #0f172a;
    font-weight: 600;
  }}
  code {{
    font-family: Consolas, "Courier New", monospace;
    background: #f1f5f9;
    padding: 1px 4px;
    border-radius: 3px;
    font-size: 8.8pt;
    color: #0f3d7a;
  }}
  pre {{
    font-family: Consolas, "Courier New", monospace;
    background: #f8fafc;
    border: 1px solid #e2e8f0;
    border-radius: 4px;
    padding: 8px 10px;
    font-size: 8.5pt;
    line-height: 1.45;
    white-space: pre-wrap;
    page-break-inside: avoid;
  }}
  .note {{
    background: #fffbeb;
    border-left: 4px solid #d97706;
    padding: 8px 12px;
    margin: 8px 0;
    font-size: 9.2pt;
    page-break-inside: avoid;
  }}
  .ok-box {{
    background: #ecfdf5;
    border-left: 4px solid #059669;
    padding: 8px 12px;
    margin: 8px 0;
    font-size: 9.2pt;
    page-break-inside: avoid;
  }}
  .figure {{
    margin: 8px 0 10px 0;
    text-align: center;
    page-break-inside: avoid;
  }}
  .figure img {{
    max-width: 90%;
    max-height: 195px;
    object-fit: contain;
    border: 1px solid #cbd5e1;
    border-radius: 3px;
  }}
  .caption {{
    font-size: 8.5pt;
    color: #64748b;
    margin-top: 4px;
  }}
</style>
</head>
<body>

<div class="header-banner">
  <h1>CAD 图纸智能核对工具 — 使用说明</h1>
  <p>单文件绿色免安装 · 云线自动圈选 · 独立图层与自适应字高 · 兼容 AutoCAD 2013–2026（含 CAD 2018）及离线 DXF</p>
</div>

<h2>一、工具概述与运行环境</h2>
<p>本工具用于在工程设计及施工出图核对中，自动对比<strong>旧版图纸</strong>与<strong>新版图纸</strong>的图面差异，并在新版图纸副本上以标准修订云线、清晰中文/英文标注和独立图层的形式完整标出所有新增、修改与删除部位，防止人工漏标。</p>
<ul>
  <li><strong>免安装即点即用</strong>：主程序 <code>CAD图纸核对工具.exe</code> 为单文件绿色程序（内置 AutoCAD .NET 原生引擎及全版本兼容引擎），无需安装 Python、.NET SDK 或任何第三方转换器，直接复制到任意 Windows 10/11 电脑即可运行。</li>
  <li><strong>安全只读不覆盖原图</strong>：核对时仅以只读方式解析原图，默认输出至 <code>&lt;新图名&gt;_核对标注.&lt;原扩展名&gt;</code>，绝不修改原始旧图或新图。</li>
</ul>

<h3>多版本 CAD 兼容性说明（含 AutoCAD 2018）</h3>
<table>
  <thead>
    <tr><th style="width:24%">本机 CAD 环境</th><th style="width:26%">自动启用引擎</th><th style="width:50%">运行机制与实测说明</th></tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>AutoCAD 2021–2024</strong><br/>（主版本 R24）</td>
      <td>原生 .NET RealDWG 引擎</td>
      <td>通过后台无界面 <code>accoreconsole.exe</code> 加载内嵌 <code>CadDiffAcad2024.dll</code>，原生读写 DWG 并保留专业对象与动态块。</td>
    </tr>
    <tr>
      <td><strong>AutoCAD 2013–2020（含 CAD 2018 / R22）及 2025+</strong></td>
      <td>全版本通用 LISP + DXF 兼容引擎</td>
      <td>自动识别版本号并切换，利用对应版本的 <code>accoreconsole.exe</code> 导出 DXF 完成全图元对比，再以纯 <code>entmake</code> + <code>\\U+XXXX</code> 通用脚本直接将云线、图层、微软雅黑标注与汇总表写入新版 DWG。</td>
    </tr>
    <tr>
      <td><strong>无任何 CAD 软件</strong></td>
      <td>内置离线 DXF 引擎</td>
      <td>若输入均为 <code>.dxf</code> 文件，可完全脱离 CAD 软件直接对比并输出带云线标注的 DXF 文件。</td>
    </tr>
  </tbody>
</table>
<div class="ok-box">
  <strong>多版本跨机提示</strong>：使用本工具处理 <code>.dwg</code> 图纸时，仅需目标电脑安装有任意版本 AutoCAD（2013–2026，含 AutoCAD 2018，且随软件自带 <code>accoreconsole.exe</code>），无需额外配置。若同时保留了多个版本，程序优先使用检测到的高版本，并自动匹配对应引擎。
</div>

<h2>二、快速操作步骤</h2>
<ol>
  <li><strong>启动程序</strong>：双击目录中的 <code>CAD图纸核对工具.exe</code> 打开主界面。</li>
  <li><strong>选择对比图纸</strong>：点击“浏览...”或直接将旧版、新版 <code>.dwg</code> / <code>.dxf</code> 文件拖入对应输入框；输出路径会自动生成，也可按需修改。</li>
  <li><strong>设置标注与核对参数</strong>（通常保持默认即可）：
    <ul>
      <li><strong>云线图层名 / 颜色</strong>：默认图层名为 <code>REV_DIFF_CLOUD</code>，颜色为红色（ACI 1），便于单独显示、隐藏或打印。</li>
      <li><strong>标注字体 / 字高</strong>：默认使用 <code>Microsoft YaHei（微软雅黑）</code>（支持中英文混排不乱码，并自动添加背景遮罩）；字高填 <code>0</code> 时自动按图面现有文字中位字高适配（约 1.15 倍），也可输入固定字高。</li>
      <li><strong>对齐模式</strong>：默认“原坐标直接核对”；若两张图存在整体平移错位，可改为“自动对齐外框/整体平移”。</li>
    </ul>
  </li>
  <li><strong>开始核对</strong>：点击“开始核对并生成云线标注”，完成后可在下方明细表查看每处变更编号、坐标与说明，并可一键“在 AutoCAD 中打开结果图”或“导出变更明细 (CSV)”。</li>
</ol>

{img_block}

<h2>三、核心功能与参数详解</h2>
<table>
  <thead>
    <tr><th style="width:26%">参数 / 选项</th><th style="width:18%">默认值</th><th style="width:56%">说明</th></tr>
  </thead>
  <tbody>
    <tr><td>坐标容差</td><td><code>0.1</code></td><td>两点坐标或圆半径差异小于该值视为无变化，可根据绘图精度调整。</td></tr>
    <tr><td>聚云距离 (0=自动)</td><td><code>0</code></td><td>将同一部位相邻的多个零碎图元改动聚合成一个整洁云线；填 <code>0</code> 自动按字高与图幅计算。</td></tr>
    <tr><td>核对几何图形与块</td><td>勾选</td><td>递归分解嵌套块与动态块，对比直线、多段线、圆、圆弧、椭圆、样条、填充及代理对象边界。</td></tr>
    <tr><td>核对文字、属性与尺寸</td><td>勾选</td><td>对比单行文字、多行文字、块属性 <code>ATTRIB</code>、表格单元格文字及尺寸标注值。</td></tr>
    <tr><td>合并完全重叠图元</td><td>勾选</td><td>忽略同位置完全重叠的冗余图元，避免因 <code>OVERKILL</code> 清理导致的误报。</td></tr>
    <tr><td>在图面右侧生成变更汇总表</td><td>勾选</td><td>在图框外右侧绘制编号汇总表（含序号、类型、变更内容与中心坐标）。</td></tr>
    <tr><td>检查图层/颜色/线型变化</td><td>不勾选</td><td>需要核查仅改图层或颜色、未改几何位置的对象时勾选。</td></tr>
    <tr><td>包含隐藏/冻结图层</td><td>不勾选</td><td>默认仅核对当前可见图面内容；勾选后将把关闭或冻结图层一并纳入对比。</td></tr>
    <tr><td>同时核对布局空间</td><td>不勾选</td><td>勾选后除模型空间外，也会核对图纸空间各布局（Layouts）中的图框或标注变化。</td></tr>
    <tr><td>忽略图层(逗号)</td><td>空</td><td>填写不需要核对的参考线或辅助图层名，多个图层以英文逗号分隔。</td></tr>
  </tbody>
</table>

<h2>四、命令行批量模式（供自动化调用）</h2>
<p>程序同样支持命令行无界面运行，适合脚本批量核对图纸并导出结构化 TSV 清单：</p>
<pre>CAD图纸核对工具.exe --old 旧图.dwg --new 新图.dwg --out 结果_核对标注.dwg --report 变更清单.tsv</pre>
<p>常用可选参数：<code>--layer 图层名</code>、<code>--color 1</code>、<code>--font "Microsoft YaHei"</code>、<code>--text-height 5</code>、<code>--tolerance 0.1</code>、<code>--cluster 15</code>、<code>--align auto|exact</code>、<code>--include-hidden</code>、<code>--include-layouts</code>、<code>--check-style</code>、<code>--no-summary</code>、<code>--ignore-layers "DEFPOINTS,AUX"</code>。</p>

<div class="note">
  <strong>常见问题提示</strong>：<br/>
  1. 若旧图或新图正被 CAD 打开且勾选了只读锁，可放心运行——程序以共享只读方式读取原图并另存新文件；仅需注意“输出图纸”路径不要指向正在被 CAD 占用的同名文件。<br/>
  2. 若图纸中存在大量“整体同向位移”差异，系统会自动弹窗提示切换为“自动对齐外框/整体平移”后重跑一次。<br/>
  3. 需取消或隐藏核对标记时，只需在 CAD 图层管理器中关闭、冻结或删除 <code>REV_DIFF_CLOUD</code> 图层即可，不影响原图任何内容。
</div>

</body>
</html>
"""
    HTML_PATH.write_text(html, encoding="utf-8")

    subprocess.run(
        [
            EDGE,
            "--headless",
            "--disable-gpu",
            "--no-pdf-header-footer",
            f"--print-to-pdf={PDF_PATH}",
            HTML_PATH.as_uri(),
        ],
        check=True,
        timeout=60,
    )

    # Render PDF pages to PNG for visual inspection
    with pymupdf.open(PDF_PATH) as doc:
        print(f"PDF pages: {len(doc)}, size: {PDF_PATH.stat().st_size} bytes")
        for idx, page in enumerate(doc, start=1):
            pix = page.get_pixmap(dpi=150)
            out_png = ROOT / "tests" / f"_manual_p{idx}.png"
            pix.save(str(out_png))
            print(f"Rendered {out_png}")


if __name__ == "__main__":
    main()
