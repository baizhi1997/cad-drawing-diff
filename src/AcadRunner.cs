using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace CadDiffTool
{
    public static class AcadRunner
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetShortPathName(string lpszLongPath, StringBuilder lpszShortPath, uint cchBuffer);

        public static string ToShortPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            StringBuilder sb = new StringBuilder(512);
            uint len = GetShortPathName(path, sb, (uint)sb.Capacity);
            if (len > 0 && len < sb.Capacity) return sb.ToString();
            return path;
        }

        public static string FindAcadCoreConsole()
        {
            List<string> candidates = new List<string>();
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Autodesk\AutoCAD"))
                {
                    if (rk != null)
                    {
                        string[] vers = rk.GetSubKeyNames();
                        Array.Sort(vers);
                        Array.Reverse(vers);
                        for (int i = 0; i < vers.Length; i++)
                        {
                            using (RegistryKey vk = rk.OpenSubKey(vers[i]))
                            {
                                if (vk == null) continue;
                                string[] sub = vk.GetSubKeyNames();
                                for (int j = 0; j < sub.Length; j++)
                                {
                                    using (RegistryKey pk = vk.OpenSubKey(sub[j]))
                                    {
                                        if (pk == null) continue;
                                        object loc = pk.GetValue("Location");
                                        if (loc != null)
                                        {
                                            candidates.Add(Path.Combine(loc.ToString(), "accoreconsole.exe"));
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            string[] roots = new string[]
            {
                @"C:\Program Files\Autodesk",
                @"D:\Program Files\Autodesk",
                @"E:\Program Files\Autodesk",
                @"C:\Autodesk",
                @"D:\Autodesk",
                @"E:\Autodesk"
            };
            for (int r = 0; r < roots.Length; r++)
            {
                if (!Directory.Exists(roots[r])) continue;
                try
                {
                    string[] dirs = Directory.GetDirectories(roots[r], "AutoCAD*");
                    Array.Sort(dirs);
                    Array.Reverse(dirs);
                    for (int d = 0; d < dirs.Length; d++)
                    {
                        candidates.Add(Path.Combine(dirs[d], "accoreconsole.exe"));
                    }
                }
                catch { }
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        public static string FindAcadGuiExe(string coreConsolePath)
        {
            if (!string.IsNullOrEmpty(coreConsolePath))
            {
                string dir = Path.GetDirectoryName(coreConsolePath);
                string acad = Path.Combine(dir, "acad.exe");
                if (File.Exists(acad)) return acad;
            }
            return null;
        }

        public static string FindTemplateDwt(string coreConsolePath)
        {
            if (!string.IsNullOrEmpty(coreConsolePath))
            {
                string acadDir = Path.GetDirectoryName(coreConsolePath);
                string udc = Path.Combine(acadDir, "UserDataCache");
                if (Directory.Exists(udc))
                {
                    try
                    {
                        string[] found = Directory.GetFiles(udc, "acadiso.dwt", SearchOption.AllDirectories);
                        if (found.Length > 0) return found[0];
                    }
                    catch { }
                }
            }
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Autodesk");
            if (Directory.Exists(local))
            {
                try
                {
                    string[] found = Directory.GetFiles(local, "acadiso.dwt", SearchOption.AllDirectories);
                    if (found.Length > 0) return found[0];
                }
                catch { }
            }
            return null;
        }

        private static string EnsureWorkDir()
        {
            string baseDir = Path.Combine(Path.GetTempPath(), "CadDiffTool_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(baseDir);
            return ToShortPath(baseDir);
        }

        private static string StagePluginDll(string workDir)
        {
            string dst = Path.Combine(workDir, "CadDiffAcad2024.dll");
            // 1. Embedded resource inside EXE
            Assembly asm = Assembly.GetExecutingAssembly();
            string[] names = asm.GetManifestResourceNames();
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i].EndsWith("CadDiffAcad2024.dll", StringComparison.OrdinalIgnoreCase))
                {
                    using (Stream s = asm.GetManifestResourceStream(names[i]))
                    using (FileStream fs = new FileStream(dst, FileMode.Create, FileAccess.Write))
                    {
                        s.CopyTo(fs);
                    }
                    return dst;
                }
            }

            // 2. Fallback: look next to EXE or src/
            string exeDir = Path.GetDirectoryName(asm.Location);
            string[] probes = new string[]
            {
                Path.Combine(exeDir, "CadDiffAcad2024.dll"),
                Path.Combine(exeDir, "src", "CadDiffAcad2024.dll")
            };
            for (int i = 0; i < probes.Length; i++)
            {
                if (File.Exists(probes[i]))
                {
                    File.Copy(probes[i], dst, true);
                    return dst;
                }
            }
            return null;
        }

        public static DiffResult RunCompareAndMarkup(
            string oldPath,
            string newPath,
            string outPath,
            DiffOptions options,
            Action<string> log)
        {
            if (log == null) log = delegate(string s) { };

            bool oldIsDxf = string.Equals(Path.GetExtension(oldPath), ".dxf", StringComparison.OrdinalIgnoreCase);
            bool newIsDxf = string.Equals(Path.GetExtension(newPath), ".dxf", StringComparison.OrdinalIgnoreCase);

            // Pure DXF mode (works without AutoCAD installed)
            if (oldIsDxf && newIsDxf)
            {
                log("检测到两张图纸均为 DXF 格式，使用内置 DXF 引擎直接核对...");
                DrawingSnapshot s1 = DxfEngine.ExtractDxf(oldPath, options.IncludeHiddenLayers, options.IncludeLayouts);
                DrawingSnapshot s2 = DxfEngine.ExtractDxf(newPath, options.IncludeHiddenLayers, options.IncludeLayouts);
                log(string.Format("提取完成：旧图 {0} 个图元，新图 {1} 个图元。", s1.Primitives.Count, s2.Primitives.Count));
                DiffResult res = DiffEngine.Compare(s1, s2, options);
                string dxfOut = string.Equals(Path.GetExtension(outPath), ".dxf", StringComparison.OrdinalIgnoreCase)
                    ? outPath
                    : Path.ChangeExtension(outPath, ".dxf");
                DxfEngine.WriteAnnotatedDxf(newPath, dxfOut, res, options);
                log("核对结果已写入: " + dxfOut);
                return res;
            }

            string coreConsole = FindAcadCoreConsole();
            if (string.IsNullOrEmpty(coreConsole))
            {
                throw new InvalidOperationException("未在本机检测到 AutoCAD (accoreconsole.exe)。处理 DWG 文件需要本机安装 AutoCAD，或将图纸另存为 DXF 后直接使用本工具核对。");
            }
            log("发现 AutoCAD Core Console: " + coreConsole);

            string workDir = EnsureWorkDir();
            try
            {
                int acadMajor = 0;
                try { acadMajor = FileVersionInfo.GetVersionInfo(coreConsole).FileMajorPart; } catch { }

                string dllPath = StagePluginDll(workDir);
                string template = FindTemplateDwt(coreConsole);

                if (!options.ForceFallback && acadMajor == 24 && !string.IsNullOrEmpty(dllPath))
                {
                    log("正在使用 AutoCAD 原生引擎解析旧图与新图...");
                    string oldSnapPath = Path.Combine(workDir, "old_snap.tsv");
                    string newSnapPath = Path.Combine(workDir, "new_snap.tsv");
                    string statusPath = Path.Combine(workDir, "status.txt");

                    Dictionary<string, string> env = new Dictionary<string, string>();
                    env["CADDIFF_STATUS_OUT"] = statusPath;
                    env["CADDIFF_OLD_DWG"] = oldPath;
                    env["CADDIFF_OLD_OUT"] = oldSnapPath;
                    env["CADDIFF_NEW_DWG"] = newPath;
                    env["CADDIFF_NEW_OUT"] = newSnapPath;
                    env["CADDIFF_INCLUDE_HIDDEN"] = options.IncludeHiddenLayers ? "1" : "0";
                    env["CADDIFF_INCLUDE_LAYOUTS"] = options.IncludeLayouts ? "1" : "0";

                    string scrPath = Path.Combine(workDir, "extract.scr");
                    string dllSlash = dllPath.Replace('\\', '/');
                    string scrContent = string.Join("\r\n", new string[]
                    {
                        "(setq _cd_sl (getvar \"SECURELOAD\"))",
                        "(setvar \"SECURELOAD\" 0)",
                        "_.NETLOAD",
                        "\"" + dllSlash + "\"",
                        "CADDIFF_EXTRACT",
                        "(setvar \"SECURELOAD\" _cd_sl)",
                        "_.QUIT",
                        "_Y",
                        ""
                    });
                    File.WriteAllText(scrPath, scrContent, Encoding.ASCII);

                    RunCoreConsole(coreConsole, template, scrPath, env, 120000);

                    if (File.Exists(statusPath) && File.ReadAllText(statusPath).Trim() == "OK"
                        && File.Exists(oldSnapPath) && File.Exists(newSnapPath))
                    {
                        DrawingSnapshot s1 = SnapshotCodec.ReadSnapshot(oldSnapPath);
                        DrawingSnapshot s2 = SnapshotCodec.ReadSnapshot(newSnapPath);
                        log(string.Format("提取完成：旧图 {0} 个图元，新图 {1} 个图元（参考字高 {2:F2}）。",
                            s1.Primitives.Count, s2.Primitives.Count, s2.MedianTextHeight));

                        DiffResult res = DiffEngine.Compare(s1, s2, options);
                        log(string.Format("核对完成：匹配 {0}，新增 {1}，删除 {2}，修改 {3}，共聚合成 {4} 个云线区域。",
                            res.MatchedCount, res.AddedCount, res.DeletedCount, res.ModifiedCount, res.Clusters.Count));

                        string planPath = Path.Combine(workDir, "markup_plan.tsv");
                        SnapshotCodec.WriteMarkupPlan(planPath, res, options);

                        if (File.Exists(statusPath)) File.Delete(statusPath);
                        Dictionary<string, string> env2 = new Dictionary<string, string>();
                        env2["CADDIFF_STATUS_OUT"] = statusPath;
                        env2["CADDIFF_NEW_DWG"] = newPath;
                        env2["CADDIFF_MARKUP_PLAN"] = planPath;
                        env2["CADDIFF_OUT_DWG"] = outPath;

                        string scr2Path = Path.Combine(workDir, "markup.scr");
                        string scr2Content = string.Join("\r\n", new string[]
                        {
                            "(setq _cd_sl (getvar \"SECURELOAD\"))",
                            "(setvar \"SECURELOAD\" 0)",
                            "_.NETLOAD",
                            "\"" + dllSlash + "\"",
                            "CADDIFF_MARKUP",
                            "(setvar \"SECURELOAD\" _cd_sl)",
                            "_.QUIT",
                            "_Y",
                            ""
                        });
                        File.WriteAllText(scr2Path, scr2Content, Encoding.ASCII);

                        log("正在向新图纸写入云线标注、文字说明与独立图层...");
                        RunCoreConsole(coreConsole, template, scr2Path, env2, 120000);

                        string st2 = File.Exists(statusPath) ? File.ReadAllText(statusPath).Trim() : "";
                        if (st2 == "OK" && File.Exists(outPath))
                        {
                            log("输出图纸生成成功: " + outPath);
                            return res;
                        }
                        throw new InvalidOperationException("AutoCAD 写入标注失败: " + st2);
                    }
                    else
                    {
                        string st = File.Exists(statusPath) ? File.ReadAllText(statusPath).Trim() : "未加载插件";
                        log("原生 .NET 插件未适配当前 AutoCAD 版本 (" + st + ")，自动切换至 LISP+DXF 兼容模式...");
                    }
                }

                // Fallback for other AutoCAD versions (e.g., AutoCAD 2013-2020, 2025+, etc.)
                if (options.ForceFallback || acadMajor != 24)
                {
                    log(string.Format("检测到 AutoCAD 主版本号 R{0}，使用全版本通用 LISP+DXF 兼容引擎...", acadMajor));
                }
                return RunFallbackViaDxfAndLisp(coreConsole, acadMajor, workDir, oldPath, newPath, outPath, options, log);
            }
            finally
            {
                try { Directory.Delete(workDir, true); } catch { }
            }
        }

        private static DiffResult RunFallbackViaDxfAndLisp(
            string coreConsole,
            int acadMajor,
            string workDir,
            string oldPath,
            string newPath,
            string outPath,
            DiffOptions options,
            Action<string> log)
        {
            string oldDxf = string.Equals(Path.GetExtension(oldPath), ".dxf", StringComparison.OrdinalIgnoreCase)
                ? oldPath
                : Path.Combine(workDir, "old_conv.dxf");
            string newDxf = string.Equals(Path.GetExtension(newPath), ".dxf", StringComparison.OrdinalIgnoreCase)
                ? newPath
                : Path.Combine(workDir, "new_conv.dxf");

            if (!string.Equals(oldPath, oldDxf, StringComparison.OrdinalIgnoreCase))
            {
                ExportDwgToDxf(coreConsole, workDir, oldPath, oldDxf, "exp_old.scr");
            }
            if (!string.Equals(newPath, newDxf, StringComparison.OrdinalIgnoreCase))
            {
                ExportDwgToDxf(coreConsole, workDir, newPath, newDxf, "exp_new.scr");
            }

            if (!File.Exists(oldDxf) || !File.Exists(newDxf))
            {
                throw new InvalidOperationException("通过 AutoCAD 兼容模式转换 DXF 失败，请检查图纸文件是否损坏或被锁定。");
            }

            DrawingSnapshot s1 = DxfEngine.ExtractDxf(oldDxf, options.IncludeHiddenLayers, options.IncludeLayouts);
            DrawingSnapshot s2 = DxfEngine.ExtractDxf(newDxf, options.IncludeHiddenLayers, options.IncludeLayouts);
            DiffResult res = DiffEngine.Compare(s1, s2, options);
            log(string.Format("兼容模式提取完成：旧图 {0} 个图元，新图 {1} 个图元。", s1.Primitives.Count, s2.Primitives.Count));
            log(string.Format("兼容模式核对完成：匹配 {0}，新增 {1}，删除 {2}，修改 {3}，共聚合成 {4} 个云线区域。",
                res.MatchedCount, res.AddedCount, res.DeletedCount, res.ModifiedCount, res.Clusters.Count));

            if (string.Equals(Path.GetExtension(outPath), ".dxf", StringComparison.OrdinalIgnoreCase))
            {
                DxfEngine.WriteAnnotatedDxf(newDxf, outPath, res, options);
                return res;
            }

            // Copy new.dwg to temp ASCII path, clear ReadOnly attribute, run LISP markup, save to outPath
            string tmpNewDwg = Path.Combine(workDir, "target_edit.dwg");
            File.Copy(newPath, tmpNewDwg, true);
            try { File.SetAttributes(tmpNewDwg, FileAttributes.Normal); } catch { }

            string lspPath = Path.Combine(workDir, "apply_diff.lsp");
            Encoding lspEnc = (acadMajor >= 24) ? (Encoding)new UTF8Encoding(false) : Encoding.Default;
            WriteMarkupLisp(lspPath, res, options, lspEnc);
            string scrPath = Path.Combine(workDir, "apply_diff.scr");
            string lspSlash = lspPath.Replace('\\', '/');
            string scrContent = string.Join("\r\n", new string[]
            {
                "(setq _cd_sl (getvar \"SECURELOAD\"))",
                "(setvar \"SECURELOAD\" 0)",
                "_.FILEDIA", "0",
                "(load \"" + lspSlash + "\")",
                "(caddiff_apply)",
                "(setvar \"SECURELOAD\" _cd_sl)",
                "_.QSAVE",
                "_.QUIT", "_Y", ""
            });
            File.WriteAllText(scrPath, scrContent, Encoding.ASCII);
            RunCoreConsole(coreConsole, tmpNewDwg, scrPath, null, 120000);

            string outDir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
            File.Copy(tmpNewDwg, outPath, true);
            try { File.SetAttributes(outPath, FileAttributes.Normal); } catch { }
            log("兼容模式输出图纸已生成: " + outPath);
            return res;
        }

        private static void ExportDwgToDxf(string coreConsole, string workDir, string dwgPath, string dxfOut, string scrName)
        {
            string tmpDwg = Path.Combine(workDir, Path.GetFileNameWithoutExtension(scrName) + ".dwg");
            File.Copy(dwgPath, tmpDwg, true);
            try { File.SetAttributes(tmpDwg, FileAttributes.Normal); } catch { }
            string scrPath = Path.Combine(workDir, scrName);
            string dxfSlash = dxfOut.Replace('\\', '/');
            string scr = string.Join("\r\n", new string[]
            {
                "_.FILEDIA", "0",
                "_.DXFOUT",
                "\"" + dxfSlash + "\"",
                "16",
                "_.QUIT", "_Y", ""
            });
            File.WriteAllText(scrPath, scr, Encoding.ASCII);
            RunCoreConsole(coreConsole, tmpDwg, scrPath, null, 120000);
        }

        private static void WriteMarkupLisp(string lspPath, DiffResult res, DiffOptions options, Encoding lspEnc)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("(defun caddiff_apply ( / )");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  (if (not (tblsearch \"LAYER\" \"{0}\")) (entmake (list '(0 . \"LAYER\") '(100 . \"AcDbSymbolTableRecord\") '(100 . \"AcDbLayerTableRecord\") (cons 2 \"{0}\") '(70 . 0) (cons 62 {1}) '(6 . \"Continuous\") '(370 . 35))))",
                LispEsc(options.LayerName), options.LayerColor));
            sb.AppendLine("  (regapp \"ACAD\")");
            string ttfFile = MapFontFileName(options.FontName);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  (if (not (tblsearch \"STYLE\" \"REV_DIFF_STYLE\")) (entmake (list '(0 . \"STYLE\") '(100 . \"AcDbSymbolTableRecord\") '(100 . \"AcDbTextStyleTableRecord\") '(2 . \"REV_DIFF_STYLE\") '(70 . 0) '(40 . 0.0) '(41 . 1.0) '(50 . 0.0) '(71 . 0) '(42 . 2.5) (cons 3 \"{0}\") '(4 . \"\") (list -3 (list \"ACAD\" (cons 1000 \"{1}\") '(1071 . 34))))))",
                LispEsc(ttfFile), LispEsc(options.FontName)));

            double h = res.ResolvedTextHeight;
            double cw = h * 0.06;
            for (int i = 0; i < res.Clusters.Count; i++)
            {
                DiffCluster c = res.Clusters[i];
                string spaceTag = (string.IsNullOrEmpty(c.Space) || string.Equals(c.Space, "MODEL", StringComparison.OrdinalIgnoreCase))
                    ? "Model"
                    : c.Space;
                List<CloudVertex> verts = CloudGeometry.BuildCloudVertices(c.CloudMinX, c.CloudMinY, c.CloudMaxX, c.CloudMaxY, h);
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "  (entmake (list '(0 . \"LWPOLYLINE\") '(100 . \"AcDbEntity\") (cons 8 \"{0}\") (cons 410 \"{1}\") '(100 . \"AcDbPolyline\") (cons 90 {2}) '(70 . 1) (cons 43 {3:R})",
                    LispEsc(options.LayerName), LispEsc(spaceTag), verts.Count, cw));
                for (int v = 0; v < verts.Count; v++)
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "    (cons 10 (list {0:R} {1:R})) (cons 42 {2:R})", verts[v].X, verts[v].Y, verts[v].Bulge));
                }
                sb.AppendLine("  ))");

                double w = Math.Max(h * 28.0, c.CloudMaxX - c.CloudMinX);
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "  (entmake (list '(0 . \"MTEXT\") '(100 . \"AcDbEntity\") (cons 8 \"{0}\") (cons 410 \"{1}\") '(100 . \"AcDbMText\") (cons 10 (list {2:R} {3:R} 0.0)) (cons 40 {4:R}) (cons 41 {5:R}) '(71 . 7) '(72 . 5) '(7 . \"REV_DIFF_STYLE\") (cons 1 \"{6}\") '(90 . 3) '(63 . 256) '(45 . 1.15)))",
                    LispEsc(options.LayerName), LispEsc(spaceTag), c.CloudMinX, c.CloudMaxY + h * 1.15, h, w, LispEscUnicode(c.LabelText.Replace("\n", "\\P"))));
            }

            if (options.DrawSummaryTable && res.Clusters.Count > 0)
            {
                double rowH = h * 2.2;
                double col1 = h * 6.0;
                double col2 = h * 8.0;
                double col3 = h * 42.0;
                double totalW = col1 + col2 + col3;
                double startX = (res.NewSnapshot.MaxX > res.NewSnapshot.MinX ? res.NewSnapshot.MaxX : 100.0) + h * 5.0;
                double startY = (res.NewSnapshot.MaxY > res.NewSnapshot.MinY ? res.NewSnapshot.MaxY : 100.0);
                int totalRows = res.Clusters.Count + 2;
                double totalH = totalRows * rowH;

                for (int r = 0; r <= totalRows; r++)
                {
                    double y = startY - r * rowH;
                    AppendLispLine(sb, options.LayerName, startX, y, startX + totalW, y);
                }
                AppendLispLine(sb, options.LayerName, startX, startY, startX, startY - totalH);
                AppendLispLine(sb, options.LayerName, startX + totalW, startY, startX + totalW, startY - totalH);
                AppendLispLine(sb, options.LayerName, startX + col1, startY - rowH, startX + col1, startY - totalH);
                AppendLispLine(sb, options.LayerName, startX + col1 + col2, startY - rowH, startX + col1 + col2, startY - totalH);

                AppendLispMText(sb, options.LayerName, startX + h * 0.6, startY - 0.5 * rowH, h * 1.1, totalW - h,
                    string.Format("CAD 图纸变更核对汇总 (共 {0} 处)", res.Clusters.Count));
                AppendLispMText(sb, options.LayerName, startX + h * 0.6, startY - 1.5 * rowH, h * 0.9, col1, "序号");
                AppendLispMText(sb, options.LayerName, startX + col1 + h * 0.6, startY - 1.5 * rowH, h * 0.9, col2, "类型");
                AppendLispMText(sb, options.LayerName, startX + col1 + col2 + h * 0.6, startY - 1.5 * rowH, h * 0.9, col3, "变更内容与位置");

                for (int i = 0; i < res.Clusters.Count; i++)
                {
                    DiffCluster c = res.Clusters[i];
                    double cy = startY - (i + 2.5) * rowH;
                    string kindCn = c.DominantKind == DiffKind.Added ? "新增" : (c.DominantKind == DiffKind.Deleted ? "删除" : "修改");
                    AppendLispMText(sb, options.LayerName, startX + h * 0.6, cy, h * 0.85, col1, "#" + c.Index);
                    AppendLispMText(sb, options.LayerName, startX + col1 + h * 0.6, cy, h * 0.85, col2, kindCn);
                    AppendLispMText(sb, options.LayerName, startX + col1 + col2 + h * 0.6, cy, h * 0.85, col3 - h,
                        string.Format(CultureInfo.InvariantCulture, "{0} ({1:F0},{2:F0})", c.DetailSummary, c.Cx, c.Cy));
                }
            }

            sb.AppendLine("  (princ)");
            sb.AppendLine(")");
            File.WriteAllText(lspPath, sb.ToString(), lspEnc);
        }

        private static string MapFontFileName(string fontName)
        {
            if (string.Equals(fontName, "SimSun", StringComparison.OrdinalIgnoreCase)) return "simsun.ttc";
            if (string.Equals(fontName, "SimHei", StringComparison.OrdinalIgnoreCase)) return "simhei.ttf";
            if (string.Equals(fontName, "FangSong", StringComparison.OrdinalIgnoreCase)) return "simfang.ttf";
            return "msyh.ttc";
        }

        private static void AppendLispLine(StringBuilder sb, string layer, double x1, double y1, double x2, double y2)
        {
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  (entmake (list '(0 . \"LINE\") '(100 . \"AcDbEntity\") (cons 8 \"{0}\") '(410 . \"Model\") '(100 . \"AcDbLine\") (cons 10 (list {1:R} {2:R} 0.0)) (cons 11 (list {3:R} {4:R} 0.0))))",
                LispEsc(layer), x1, y1, x2, y2));
        }

        private static void AppendLispMText(StringBuilder sb, string layer, double x, double y, double h, double w, string text)
        {
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  (entmake (list '(0 . \"MTEXT\") '(100 . \"AcDbEntity\") (cons 8 \"{0}\") '(410 . \"Model\") '(100 . \"AcDbMText\") (cons 10 (list {1:R} {2:R} 0.0)) (cons 40 {3:R}) (cons 41 {4:R}) '(71 . 4) '(72 . 5) '(7 . \"REV_DIFF_STYLE\") (cons 1 \"{5}\")))",
                LispEsc(layer), x, y, h, Math.Max(h * 4.0, w), LispEscUnicode(text)));
        }

        private static string LispEscUnicode(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length * 2);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '\\') sb.Append("\\\\");
                else if (ch == '"') sb.Append("\\\"");
                else if (ch > 127) sb.Append("\\\\U+").Append(((int)ch).ToString("X4"));
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string LispEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static void RunCoreConsole(
            string coreConsole,
            string initialDwgOrDwt,
            string scrPath,
            Dictionary<string, string> envVars,
            int timeoutMs)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = coreConsole;
            psi.Arguments = !string.IsNullOrEmpty(initialDwgOrDwt)
                ? string.Format("/i \"{0}\" /s \"{1}\"", initialDwgOrDwt, scrPath)
                : string.Format("/s \"{0}\"", scrPath);

            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            if (envVars != null)
            {
                foreach (KeyValuePair<string, string> kv in envVars)
                {
                    psi.EnvironmentVariables[kv.Key] = kv.Value;
                }
            }

            using (Process proc = Process.Start(psi))
            {
                bool finished = proc.WaitForExit(timeoutMs);
                if (!finished)
                {
                    try { proc.Kill(); } catch { }
                    throw new TimeoutException("AutoCAD Core Console 执行超时。");
                }
            }
        }
    }
}
