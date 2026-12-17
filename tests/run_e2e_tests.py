import os
import subprocess
import sys
from pathlib import Path
import ezdxf

TEST_DIR = Path(r"E:\CAD画图测试\图纸核对\tests")
EXE_PATH = Path(r"E:\CAD画图测试\图纸核对\CAD图纸核对工具.exe")
ACAD_CONSOLE = Path(r"D:\Autodesk\AutoCAD 2024\accoreconsole.exe")


def build_test_dxf(path: Path, is_new: bool):
    doc = ezdxf.new("R2013")
    msp = doc.modelspace()

    # Layers
    doc.layers.add("WALL", color=7)
    doc.layers.add("PIPE", color=5)
    doc.layers.add("TEXT", color=3)
    doc.layers.add("DIM", color=2)
    doc.layers.add("EQUIP", color=4)

    # Block definition: VALVE_GATE with attribute TAG
    blk = doc.blocks.new(name="VALVE_GATE")
    blk.add_lwpolyline([(-6, -4), (6, 4), (6, -4), (-6, 4)], close=True, dxfattribs={"layer": "0"})
    blk.add_line((0, 0), (0, 7), dxfattribs={"layer": "0"})
    blk.add_line((-3, 7), (3, 7), dxfattribs={"layer": "0"})
    blk.add_attdef("TAG", (0, -9), dxfattribs={"height": 3.5, "layer": "0"})

    # Sheet Border (420 x 297) - identical in both
    msp.add_lwpolyline([(0, 0), (420, 0), (420, 297), (0, 297)], close=True, dxfattribs={"layer": "WALL"})
    msp.add_text("设备平面布置图 RRLC-TEST", height=6.0, dxfattribs={"layer": "TEXT", "insert": (280, 15)})

    # Control 1 (should NOT diff): 4 separate lines in Old vs 1 closed polyline in New
    if not is_new:
        msp.add_line((30, 220), (90, 220), dxfattribs={"layer": "EQUIP"})
        msp.add_line((90, 220), (90, 260), dxfattribs={"layer": "EQUIP"})
        msp.add_line((90, 260), (30, 260), dxfattribs={"layer": "EQUIP"})
        msp.add_line((30, 260), (30, 220), dxfattribs={"layer": "EQUIP"})
        # Duplicate overlapping line (OVERKILL test)
        msp.add_line((30, 220), (90, 220), dxfattribs={"layer": "EQUIP"})
    else:
        msp.add_lwpolyline([(30, 220), (90, 220), (90, 260), (30, 260)], close=True, dxfattribs={"layer": "EQUIP"})

    msp.add_text("控制箱(无改动)", height=3.5, dxfattribs={"layer": "TEXT", "insert": (38, 238)})

    # Change #1: Text modification
    if not is_new:
        msp.add_text("材质: Q235B / DN100", height=3.5, dxfattribs={"layer": "TEXT", "insert": (35, 175)})
    else:
        msp.add_text("材质: S30408 / DN150", height=3.5, dxfattribs={"layer": "TEXT", "insert": (35, 175)})

    # Change #2: Dimension modification (1200 -> 1350 via geometry + dim)
    if not is_new:
        msp.add_line((130, 210), (210, 210), dxfattribs={"layer": "WALL"})
        dim = msp.add_linear_dim(base=(170, 225), p1=(130, 210), p2=(210, 210), dxfattribs={"layer": "DIM"})
        dim.render()
    else:
        msp.add_line((130, 210), (225, 210), dxfattribs={"layer": "WALL"})
        dim = msp.add_linear_dim(base=(170, 225), p1=(130, 210), p2=(225, 210), dxfattribs={"layer": "DIM"})
        dim.render()

    # Change #3: Block attribute change (V-101 -> V-102)
    br1 = msp.add_blockref("VALVE_GATE", (160, 140), dxfattribs={"layer": "PIPE"})
    br1.add_auto_attribs({"TAG": "V-102" if is_new else "V-101"})

    # Change #4: Added equipment circle + text in New
    if is_new:
        msp.add_circle((310, 195), 18, dxfattribs={"layer": "EQUIP"})
        msp.add_line((292, 195), (328, 195), dxfattribs={"layer": "EQUIP"})
        msp.add_text("新增离心泵 P-201", height=3.5, dxfattribs={"layer": "TEXT", "insert": (290, 170)})

    # Change #5: Deleted standby valve + pipe in New
    if not is_new:
        msp.add_line((110, 75), (210, 75), dxfattribs={"layer": "PIPE"})
        br2 = msp.add_blockref("VALVE_GATE", (160, 75), dxfattribs={"layer": "PIPE"})
        br2.add_auto_attribs({"TAG": "V-105"})

    # Change #6: Circle radius modified (R15 -> R22)
    msp.add_circle((310, 95), 22 if is_new else 15, dxfattribs={"layer": "EQUIP"})
    msp.add_text("罐体 TK-01", height=3.5, dxfattribs={"layer": "TEXT", "insert": (295, 62)})

    doc.saveas(path)


def convert_dxf_to_dwg(dxf_path: Path, dwg_path: Path):
    import shutil, tempfile
    stage = Path(tempfile.mkdtemp(prefix="caddiff_conv_"))
    try:
        st_dxf = stage / "in.dxf"
        st_dwg = stage / "out.dwg"
        st_scr = stage / "conv.scr"
        shutil.copyfile(dxf_path, st_dxf)
        dwg_s = str(st_dwg).replace("\\", "/")
        st_scr.write_text(
            f'_.FILEDIA\n0\n_.SAVEAS\n2018\n"{dwg_s}"\n_.QUIT\n_Y\n',
            encoding="ascii",
        )
        proc = subprocess.run(
            [str(ACAD_CONSOLE), "/i", str(st_dxf), "/s", str(st_scr)],
            capture_output=True,
            timeout=60,
        )
        if not st_dwg.exists():
            raise RuntimeError(f"Failed converting {dxf_path} to {dwg_path}: rc={proc.returncode}")
        shutil.copyfile(st_dwg, dwg_path)
    finally:
        shutil.rmtree(stage, ignore_errors=True)


def render_dwg_to_pdf_and_png(dwg_path: Path, pdf_path: Path, png_path: Path):
    import pymupdf, shutil, tempfile

    stage = Path(tempfile.mkdtemp(prefix="caddiff_plot_"))
    try:
        st_dwg = stage / "in.dwg"
        st_pdf = stage / "out.pdf"
        st_scr = stage / "plot.scr"
        shutil.copyfile(dwg_path, st_dwg)
        pdf_s = str(st_pdf).replace("\\", "/")
        st_scr.write_text(
            "\n".join([
                "_.FILEDIA", "0",
                "_.BACKGROUNDPLOT", "0",
                "_.ZOOM", "_E",
                "_-PLOT",
                "_Y",
                "",
                "DWG To PDF.pc3",
                "",
                "_M",
                "_L",
                "_N",
                "_E",
                "_F",
                "_C",
                "_Y",
                "acad.ctb",
                "_Y",
                "_A",
                f'"{pdf_s}"',
                "_N",
                "_Y",
                "_.QUIT", "_Y", ""
            ]),
            encoding="ascii",
        )
        subprocess.run(
            [str(ACAD_CONSOLE), "/i", str(st_dwg), "/s", str(st_scr)],
            capture_output=True,
            timeout=90,
        )
        if not st_pdf.exists():
            raise RuntimeError(f"PDF plot failed for {dwg_path}")
        shutil.copyfile(st_pdf, pdf_path)
        with pymupdf.open(pdf_path) as doc:
            pix = doc[0].get_pixmap(dpi=200)
            pix.save(str(png_path))
    finally:
        shutil.rmtree(stage, ignore_errors=True)


def main():
    TEST_DIR.mkdir(parents=True, exist_ok=True)
    old_dxf = TEST_DIR / "old_test.dxf"
    new_dxf = TEST_DIR / "new_test.dxf"
    out_dxf = TEST_DIR / "result_test.dxf"
    rep_dxf = TEST_DIR / "report_dxf.tsv"

    build_test_dxf(old_dxf, is_new=False)
    build_test_dxf(new_dxf, is_new=True)

    # 1. Pure DXF test
    print("[Test 1] Running pure DXF comparison...")
    r1 = subprocess.run(
        [str(EXE_PATH), "--old", str(old_dxf), "--new", str(new_dxf), "--out", str(out_dxf), "--report", str(rep_dxf)],
        capture_output=True, text=True, encoding="utf-8", errors="replace"
    )
    print(r1.stdout)
    if r1.returncode != 0:
        print("STDERR:", r1.stderr)
        sys.exit(1)
    print(rep_dxf.read_text(encoding="utf-8"))

    # 2. Native DWG test via AutoCAD 2024
    print("[Test 2] Converting test DXFs to native DWGs and running CAD图纸核对工具.exe...")
    old_dwg = TEST_DIR / "old_test.dwg"
    new_dwg = TEST_DIR / "new_test.dwg"
    out_dwg = TEST_DIR / "result_test.dwg"
    rep_dwg = TEST_DIR / "report_dwg.tsv"
    convert_dxf_to_dwg(old_dxf, old_dwg)
    convert_dxf_to_dwg(new_dxf, new_dwg)

    r2 = subprocess.run(
        [str(EXE_PATH), "--old", str(old_dwg), "--new", str(new_dwg), "--out", str(out_dwg), "--report", str(rep_dwg)],
        capture_output=True, text=True, encoding="utf-8", errors="replace"
    )
    print(r2.stdout)
    if r2.returncode != 0:
        print("STDERR:", r2.stderr)
        sys.exit(1)
    print(rep_dwg.read_text(encoding="utf-8"))

    # 3. Render result_test.dwg to PDF & PNG for visual inspection
    print("[Test 3] Rendering result_test.dwg to PDF & PNG...")
    pdf_out = TEST_DIR / "result_test.pdf"
    png_out = TEST_DIR / "result_test.png"
    render_dwg_to_pdf_and_png(out_dwg, pdf_out, png_out)
    print(f"Rendered PNG: {png_out} ({png_out.stat().st_size} bytes)")

    # 4. Optional self-comparison sanity test on a large DWG (via CADDIFF_REAL_DWG env var)
    real_dwg_env = os.environ.get("CADDIFF_REAL_DWG", "").strip()
    real_dwg = Path(real_dwg_env) if real_dwg_env else None
    if real_dwg and real_dwg.exists():
        print("[Test 4] Self-comparison test on real 3.2MB DWG (must yield 0 diffs)...")
        self_out = TEST_DIR / "self_check.dwg"
        self_rep = TEST_DIR / "report_self.tsv"
        r4 = subprocess.run(
            [str(EXE_PATH), "--old", str(real_dwg), "--new", str(real_dwg), "--out", str(self_out), "--report", str(self_rep)],
            capture_output=True, text=True, encoding="utf-8", errors="replace"
        )
        print(r4.stdout)
        print(self_rep.read_text(encoding="utf-8"))


if __name__ == "__main__":
    main()
