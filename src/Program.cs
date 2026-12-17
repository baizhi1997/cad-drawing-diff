using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace CadDiffTool
{
    public static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                AttachConsole(-1);
                return RunCli(args);
            }

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static int RunCli(string[] args)
        {
            string oldPath = null;
            string newPath = null;
            string outPath = null;
            string reportPath = null;
            DiffOptions opts = new DiffOptions();

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if ((a == "--old" || a == "-o") && i + 1 < args.Length) oldPath = args[++i];
                else if ((a == "--new" || a == "-n") && i + 1 < args.Length) newPath = args[++i];
                else if ((a == "--out" || a == "-d") && i + 1 < args.Length) outPath = args[++i];
                else if (a == "--report" && i + 1 < args.Length) reportPath = args[++i];
                else if (a == "--layer" && i + 1 < args.Length) opts.LayerName = args[++i];
                else if (a == "--color" && i + 1 < args.Length)
                {
                    int col;
                    if (int.TryParse(args[++i], out col)) opts.LayerColor = col;
                }
                else if (a == "--font" && i + 1 < args.Length) opts.FontName = args[++i];
                else if (a == "--text-height" && i + 1 < args.Length)
                {
                    double th;
                    if (double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out th)) opts.TextHeight = th;
                }
                else if (a == "--tolerance" && i + 1 < args.Length)
                {
                    double tol;
                    if (double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out tol)) opts.Tolerance = tol;
                }
                else if (a == "--cluster" && i + 1 < args.Length)
                {
                    double cl;
                    if (double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out cl)) opts.ClusterDistance = cl;
                }
                else if (a == "--align" && i + 1 < args.Length)
                {
                    string mode = args[++i];
                    opts.Alignment = string.Equals(mode, "auto", StringComparison.OrdinalIgnoreCase)
                        ? AlignmentMode.AutoBounds
                        : AlignmentMode.Exact;
                }
                else if (a == "--include-hidden") opts.IncludeHiddenLayers = true;
                else if (a == "--include-layouts") opts.IncludeLayouts = true;
                else if (a == "--check-style") opts.CheckLayerColorLinetype = true;
                else if (a == "--no-summary") opts.DrawSummaryTable = false;
                else if (a == "--force-fallback") opts.ForceFallback = true;
                else if (a == "--ignore-layers" && i + 1 < args.Length) opts.IgnoredLayersCsv = args[++i];
            }

            if (string.IsNullOrEmpty(oldPath) || string.IsNullOrEmpty(newPath))
            {
                Console.WriteLine("用法: CAD图纸核对工具.exe --old <旧图.dwg|dxf> --new <新图.dwg|dxf> [--out <输出.dwg|dxf>] [--report <report.tsv>]");
                return 2;
            }

            if (string.IsNullOrEmpty(outPath))
            {
                string dir = Path.GetDirectoryName(newPath);
                string stem = Path.GetFileNameWithoutExtension(newPath);
                string ext = Path.GetExtension(newPath);
                outPath = Path.Combine(dir ?? "", stem + "_核对标注" + ext);
            }

            try
            {
                DiffResult res = AcadRunner.RunCompareAndMarkup(oldPath, newPath, outPath, opts, delegate(string m)
                {
                    Console.WriteLine(m);
                });

                if (!string.IsNullOrEmpty(reportPath))
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "SUMMARY\tmatched={0}\tadded={1}\tdeleted={2}\tmodified={3}\tclusters={4}\ttextHeight={5:F2}",
                        res.MatchedCount, res.AddedCount, res.DeletedCount, res.ModifiedCount,
                        res.Clusters.Count, res.ResolvedTextHeight));
                    for (int i = 0; i < res.Clusters.Count; i++)
                    {
                        DiffCluster c = res.Clusters[i];
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                            "CLUSTER\t{0}\t{1}\t{2}\t{3:F2}\t{4:F2}\t{5}\t{6}",
                            c.Index, c.DominantKind, c.Space, c.Cx, c.Cy, c.Items.Count, c.LabelText));
                    }
                    File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));
                }

                Console.WriteLine(string.Format("DONE clusters={0} out={1}", res.Clusters.Count, outPath));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR: " + ex.Message);
                return 1;
            }
        }
    }
}
