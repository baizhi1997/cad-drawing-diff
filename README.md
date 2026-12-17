# CAD 图纸智能核对工具 (`cad-drawing-diff`)

一款面向工程制图与审图校对的 **Windows 绿色免安装 CAD 图纸对比工具**。自动比对旧版与新版 CAD 图纸（`.dwg` / `.dxf`）的图面差异，并在新版图纸副本上以**标准修订云线**、**合理字号与中英兼容字体**、**独立图层**及**右侧变更汇总表**直接标出所有新增、修改与删除部位，避免漏标。

![云线核对效果图](docs/preview.svg)

## ✨ 核心特性

- **绿色免安装，直接运行**：单文件 `CAD图纸核对工具.exe`（仅 ~155 KB，基于 Windows 内置 .NET Framework 4.x），无需安装 Python 或额外运行库。
- **高精度、零遗漏核对**：
  - 递归展开嵌套块与动态块（含 `ATTRIB` 块属性），对比直线、多段线、圆/弧/椭圆、样条曲线、单行/多行文字（自动清洗格式符）、尺寸标注、表格单元格、引线、填充及专业代理对象边界。
  - 自动处理“4 条线段 vs 闭合多段线”等价转换及同位重叠冗余图元（避免 `OVERKILL` 误报）。
  - 旧图中被删除的内容也会在新图对应位置圈云线并标明 `[删除]`。
- **工程级云线标注与独立图层**：
  - 默认新建 `REV_DIFF_CLOUD` 独立图层（红色 ACI 1、0.35 mm 线宽），方便一键开关、打印或删除。
  - 自动统计图面文字中位字高匹配标注字高（支持手动指定），采用 `Microsoft YaHei`（或宋体/黑体/仿宋）+ 背景遮罩，中英文混排不乱码。
  - 可在图框外自动生成带编号、类型与中心坐标的变更汇总表，并支持导出 CSV 清单。
- **安全不覆盖原图**：只读解析原图，默认输出为 `<新图名>_核对标注.<扩展名>`。

## 🧩 多版本 CAD 兼容性（含 AutoCAD 2018）

| 本机 CAD 环境 | 自动启用引擎 | 说明 |
|---|---|---|
| **AutoCAD 2021–2024** (`R24`) | 原生 .NET RealDWG 引擎 | 通过 `accoreconsole.exe` 加载内嵌 `CadDiffAcad2024.dll` 原生读写 DWG |
| **AutoCAD 2013–2020（含 CAD 2018 / `R22`）及 2025+** | 全版本通用 LISP + DXF 兼容引擎 | 自动按版本号切换，调用对应 `accoreconsole.exe` 导出 DXF 核对后，以纯 `entmake` + `\U+XXXX` 脚本将云线、图层与微软雅黑标注写回 DWG |
| **无任何 CAD 软件** | 内置离线 DXF 引擎 | 输入均为 `.dxf` 时完全脱离 CAD 软件直接对比与标注 |

## 🚀 快速开始

1. 从 [Releases 页面](../../releases) 下载打包好的 **`CAD图纸核对工具.exe`** 与 **`CAD图纸核对工具使用说明.pdf`**。
2. 双击运行 `CAD图纸核对工具.exe`，拖入或选择 **旧版图纸** 与 **新版图纸**，点击 **“开始核对并生成云线标注”**。
3. 详细操作与参数说明请参阅 Release 内的 **`CAD图纸核对工具使用说明.pdf`** 或仓库中的 [使用说明.md](使用说明.md)。

### 命令行批量模式

```powershell
CAD图纸核对工具.exe --old old.dwg --new new.dwg --out result_核对标注.dwg --report diff.tsv
```

常用参数：`--layer`、`--color`、`--font`、`--text-height`、`--tolerance`、`--cluster`、`--align auto|exact`、`--include-hidden`、`--include-layouts`、`--check-style`、`--no-summary`、`--ignore-layers`。

## 🛠️ 从源码编译

本机需 Windows 10/11（自带 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）；执行 `build.bat` / `build.ps1` 时，若本机已安装 AutoCAD 2024（`AcCoreMgd.dll` / `AcDbMgd.dll`）会优先使用本地程序集，未安装时 `.\build.ps1 -ForceNuGetSdk` 可自动从 NuGet 拉取公开 SDK 参考程序集完成纯源码编译：

```powershell
.\build.bat
```

## 📁 目录结构

- `使用说明.md`：Markdown 版简要说明
- `docs/preview.svg`：核对结果示意图
- `src/`：全部 C# 源代码（`Models.cs`、`DiffEngine.cs`、`CloudGeometry.cs`、`SnapshotCodec.cs`、`DxfEngine.cs`、`AcadPlugin.cs`、`AcadRunner.cs`、`MainForm.cs`、`Program.cs`）
- `tests/`：基于 `ezdxf` 与 `accoreconsole.exe` 的自动化回归测试脚本
- `build.bat` / `build.ps1`：一键编译脚本
