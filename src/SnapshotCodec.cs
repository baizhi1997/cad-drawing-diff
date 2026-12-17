using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CadDiffTool
{
    public static class SnapshotCodec
    {
        public static void WriteSnapshot(string path, DrawingSnapshot snap)
        {
            using (StreamWriter sw = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                sw.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "META\t{0}\t{1}\t{2:R}\t{3:R}\t{4:R}\t{5:R}\t{6:R}\t{7}",
                    Esc(snap.SourcePath),
                    Esc(snap.EngineName),
                    snap.MinX, snap.MinY, snap.MaxX, snap.MaxY,
                    snap.MedianTextHeight,
                    snap.RawEntityCount));

                for (int i = 0; i < snap.Warnings.Count; i++)
                {
                    sw.WriteLine("WARN\t" + Esc(snap.Warnings[i]));
                }

                for (int i = 0; i < snap.Primitives.Count; i++)
                {
                    CadPrimitive p = snap.Primitives[i];
                    string coords = "";
                    if (p.SampleCoords != null && p.SampleCoords.Length > 0)
                    {
                        StringBuilder sb = new StringBuilder();
                        for (int k = 0; k < p.SampleCoords.Length; k++)
                        {
                            if (k > 0) sb.Append(',');
                            sb.Append(p.SampleCoords[k].ToString("R", CultureInfo.InvariantCulture));
                        }
                        coords = sb.ToString();
                    }

                    sw.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "PRIM\t{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7}\t{8:R}\t{9:R}\t{10:R}\t{11:R}\t{12:R}\t{13:R}\t{14:R}\t{15:R}\t{16:R}\t{17:R}\t{18:R}\t{19:R}\t{20:R}\t{21}\t{22}\t{23:R}\t{24:R}\t{25}\t{26}",
                        p.Id,
                        Esc(p.Space),
                        Esc(p.Kind),
                        Esc(p.Layer),
                        p.ColorIndex,
                        Esc(p.Linetype),
                        Esc(p.GroupId),
                        Esc(p.BlockName),
                        p.MinX, p.MinY, p.MaxX, p.MaxY,
                        p.X1, p.Y1, p.X2, p.Y2,
                        p.R1, p.R2, p.A1, p.A2, p.Area,
                        Esc(p.Text),
                        Esc(p.RawText),
                        p.TextHeight,
                        p.DimMeasurement,
                        Esc(p.ExtraTag),
                        coords));
                }
            }
        }

        public static DrawingSnapshot ReadSnapshot(string path)
        {
            DrawingSnapshot snap = new DrawingSnapshot();
            using (StreamReader sr = new StreamReader(path, Encoding.UTF8))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    string[] cols = line.Split('\t');
                    if (cols[0] == "META" && cols.Length >= 9)
                    {
                        snap.SourcePath = Unesc(cols[1]);
                        snap.EngineName = Unesc(cols[2]);
                        snap.MinX = ParseD(cols[3]);
                        snap.MinY = ParseD(cols[4]);
                        snap.MaxX = ParseD(cols[5]);
                        snap.MaxY = ParseD(cols[6]);
                        snap.MedianTextHeight = ParseD(cols[7]);
                        snap.RawEntityCount = ParseI(cols[8]);
                    }
                    else if (cols[0] == "WARN" && cols.Length >= 2)
                    {
                        snap.Warnings.Add(Unesc(cols[1]));
                    }
                    else if (cols[0] == "PRIM" && cols.Length >= 28)
                    {
                        CadPrimitive p = new CadPrimitive();
                        p.Id = ParseI(cols[1]);
                        p.Space = Unesc(cols[2]);
                        p.Kind = Unesc(cols[3]);
                        p.Layer = Unesc(cols[4]);
                        p.ColorIndex = ParseI(cols[5]);
                        p.Linetype = Unesc(cols[6]);
                        p.GroupId = Unesc(cols[7]);
                        p.BlockName = Unesc(cols[8]);
                        p.MinX = ParseD(cols[9]);
                        p.MinY = ParseD(cols[10]);
                        p.MaxX = ParseD(cols[11]);
                        p.MaxY = ParseD(cols[12]);
                        p.X1 = ParseD(cols[13]);
                        p.Y1 = ParseD(cols[14]);
                        p.X2 = ParseD(cols[15]);
                        p.Y2 = ParseD(cols[16]);
                        p.R1 = ParseD(cols[17]);
                        p.R2 = ParseD(cols[18]);
                        p.A1 = ParseD(cols[19]);
                        p.A2 = ParseD(cols[20]);
                        p.Area = ParseD(cols[21]);
                        p.Text = Unesc(cols[22]);
                        p.RawText = Unesc(cols[23]);
                        p.TextHeight = ParseD(cols[24]);
                        p.DimMeasurement = ParseD(cols[25]);
                        p.ExtraTag = Unesc(cols[26]);
                        if (!string.IsNullOrEmpty(cols[27]))
                        {
                            string[] parts = cols[27].Split(',');
                            double[] arr = new double[parts.Length];
                            for (int k = 0; k < parts.Length; k++) arr[k] = ParseD(parts[k]);
                            p.SampleCoords = arr;
                        }
                        snap.Primitives.Add(p);
                    }
                }
            }
            return snap;
        }

        public static void WriteMarkupPlan(string path, DiffResult result, DiffOptions options)
        {
            using (StreamWriter sw = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                sw.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "OPT\t{0}\t{1}\t{2}\t{3:R}\t{4}\t{5:R}\t{6:R}\t{7:R}\t{8:R}",
                    Esc(options.LayerName),
                    options.LayerColor,
                    Esc(options.FontName),
                    result.ResolvedTextHeight,
                    options.DrawSummaryTable ? "1" : "0",
                    result.NewSnapshot.MinX,
                    result.NewSnapshot.MinY,
                    result.NewSnapshot.MaxX,
                    result.NewSnapshot.MaxY));

                for (int i = 0; i < result.Clusters.Count; i++)
                {
                    DiffCluster c = result.Clusters[i];
                    sw.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "CLU\t{0}\t{1}\t{2}\t{3:R}\t{4:R}\t{5:R}\t{6:R}\t{7}\t{8}",
                        c.Index,
                        Esc(c.Space),
                        (int)c.DominantKind,
                        c.CloudMinX, c.CloudMinY, c.CloudMaxX, c.CloudMaxY,
                        Esc(c.LabelText),
                        Esc(c.DetailSummary)));
                }
            }
        }

        public static void ReadMarkupPlan(
            string path,
            out string layerName,
            out int layerColor,
            out string fontName,
            out double textHeight,
            out bool drawSummary,
            out double newMinX, out double newMinY, out double newMaxX, out double newMaxY,
            out List<DiffCluster> clusters)
        {
            layerName = "REV_DIFF_CLOUD";
            layerColor = 1;
            fontName = "Microsoft YaHei";
            textHeight = 5.0;
            drawSummary = true;
            newMinX = 0; newMinY = 0; newMaxX = 100; newMaxY = 100;
            clusters = new List<DiffCluster>();

            using (StreamReader sr = new StreamReader(path, Encoding.UTF8))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    string[] cols = line.Split('\t');
                    if (cols[0] == "OPT" && cols.Length >= 10)
                    {
                        layerName = Unesc(cols[1]);
                        layerColor = ParseI(cols[2]);
                        fontName = Unesc(cols[3]);
                        textHeight = ParseD(cols[4]);
                        drawSummary = cols[5] == "1";
                        newMinX = ParseD(cols[6]);
                        newMinY = ParseD(cols[7]);
                        newMaxX = ParseD(cols[8]);
                        newMaxY = ParseD(cols[9]);
                    }
                    else if (cols[0] == "CLU" && cols.Length >= 10)
                    {
                        DiffCluster c = new DiffCluster();
                        c.Index = ParseI(cols[1]);
                        c.Space = Unesc(cols[2]);
                        c.DominantKind = (DiffKind)ParseI(cols[3]);
                        c.CloudMinX = ParseD(cols[4]);
                        c.CloudMinY = ParseD(cols[5]);
                        c.CloudMaxX = ParseD(cols[6]);
                        c.CloudMaxY = ParseD(cols[7]);
                        c.LabelText = Unesc(cols[8]);
                        c.DetailSummary = Unesc(cols[9]);
                        clusters.Add(c);
                    }
                }
            }
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static string Unesc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char next = s[i + 1];
                    if (next == '\\') { sb.Append('\\'); i++; }
                    else if (next == 't') { sb.Append('\t'); i++; }
                    else if (next == 'r') { sb.Append('\r'); i++; }
                    else if (next == 'n') { sb.Append('\n'); i++; }
                    else sb.Append(s[i]);
                }
                else
                {
                    sb.Append(s[i]);
                }
            }
            return sb.ToString();
        }

        private static double ParseD(string s)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return 0.0;
        }

        private static int ParseI(string s)
        {
            int v;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }
    }
}
