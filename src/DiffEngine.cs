using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CadDiffTool
{
    public static class DiffEngine
    {
        private static readonly Regex MTextFormatRegex = new Regex(
            @"\{\\[^;]*;|\\[fFhHwWqQcCtTaAlLoOkK][^;\\]*;|\\[LlOoKk~]|\\[pP]|\{|\}",
            RegexOptions.Compiled);

        public static string NormalizeText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw;
            s = s.Replace("%%c", "φ").Replace("%%C", "φ");
            s = s.Replace("%%d", "°").Replace("%%D", "°");
            s = s.Replace("%%p", "±").Replace("%%P", "±");
            s = s.Replace("\\P", "\n").Replace("\\p", "\n");
            s = s.Replace("\\~", " ");
            // Strip stacked fractions \Snum^den; -> num/den
            s = Regex.Replace(s, @"\\[Ss]([^;\^]*)\^([^;]*);", "$1/$2");
            s = MTextFormatRegex.Replace(s, "");
            s = s.Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = s.Split('\n');
            List<string> cleaned = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = Regex.Replace(lines[i], @"\s+", " ").Trim();
                if (line.Length > 0) cleaned.Add(line);
            }
            return string.Join("\n", cleaned.ToArray());
        }

        public static double NormalizeAngle(double rad)
        {
            double twoPi = Math.PI * 2.0;
            double v = rad % twoPi;
            if (v < 0) v += twoPi;
            if (Math.Abs(v - twoPi) < 1e-9) v = 0.0;
            return v;
        }

        private static double AngleDiff(double a, double b)
        {
            double d = Math.Abs(NormalizeAngle(a) - NormalizeAngle(b));
            if (d > Math.PI) d = 2.0 * Math.PI - d;
            return d;
        }

        public static double ResolveTextHeight(DrawingSnapshot newSnap, DrawingSnapshot oldSnap, DiffOptions options)
        {
            double diag = Math.Max(newSnap.Diag, oldSnap.Diag);
            if (diag <= 1e-6) diag = 1000.0;
            if (options.TextHeight > 0.0) return options.TextHeight;

            double med = newSnap.MedianTextHeight > 0.0 ? newSnap.MedianTextHeight : oldSnap.MedianTextHeight;
            double h;
            if (med > 0.0)
            {
                h = med * 1.15;
                double maxH = Math.Max(1.0, diag * 0.03);
                if (h < 0.5) h = 0.5;
                if (h > maxH) h = maxH;
            }
            else
            {
                h = diag * 0.008;
                double minH = Math.Max(0.5, diag * 0.003);
                double maxH = Math.Max(minH, diag * 0.022);
                if (h < minH) h = minH;
                if (h > maxH) h = maxH;
            }
            return Math.Round(h, 2);
        }

        public static DiffResult Compare(DrawingSnapshot oldSnap, DrawingSnapshot newSnap, DiffOptions options)
        {
            DiffResult result = new DiffResult();
            result.OldSnapshot = oldSnap;
            result.NewSnapshot = newSnap;

            double diag = Math.Max(newSnap.Diag, oldSnap.Diag);
            if (diag <= 1e-6) diag = 1000.0;

            double tol = options.Tolerance > 0.0 ? options.Tolerance : Math.Max(0.05, diag * 1e-5);
            double textHeight = ResolveTextHeight(newSnap, oldSnap, options);
            double clusterDist = options.ClusterDistance > 0.0
                ? options.ClusterDistance
                : Math.Max(textHeight * 3.0, diag * 0.012);

            result.ResolvedTolerance = tol;
            result.ResolvedTextHeight = textHeight;
            result.ResolvedClusterDistance = clusterDist;

            HashSet<string> ignoredLayers = ParseIgnoredLayers(options);

            List<CadPrimitive> oldPrims = FilterPrimitives(oldSnap.Primitives, options, ignoredLayers);
            List<CadPrimitive> newPrims = FilterPrimitives(newSnap.Primitives, options, ignoredLayers);

            if (options.DeduplicateOverlapping)
            {
                oldPrims = Deduplicate(oldPrims, tol * 0.25, options);
                newPrims = Deduplicate(newPrims, tol * 0.25, options);
            }

            double offsetX = 0.0;
            double offsetY = 0.0;
            if (options.Alignment == AlignmentMode.AutoBounds)
            {
                ComputeAutoOffset(oldSnap, newSnap, oldPrims, newPrims, tol, out offsetX, out offsetY);
            }
            result.OffsetX = offsetX;
            result.OffsetY = offsetY;

            // Shift copies of Old primitives into New coordinate space if offset != 0
            List<CadPrimitive> shiftedOld = new List<CadPrimitive>(oldPrims.Count);
            for (int i = 0; i < oldPrims.Count; i++)
            {
                shiftedOld.Add(CloneWithOffset(oldPrims[i], offsetX, offsetY));
            }

            // Pass 1: Spatial grid exact matching
            double cellSize = Math.Max(tol * 4.0, Math.Max(diag * 0.002, 1.0));
            Dictionary<GridKey, List<int>> newGrid = BuildGrid(newPrims, cellSize);
            bool[] oldMatched = new bool[shiftedOld.Count];
            bool[] newMatched = new bool[newPrims.Count];
            int matchedCount = 0;

            for (int i = 0; i < shiftedOld.Count; i++)
            {
                CadPrimitive o = shiftedOld[i];
                int cx = (int)Math.Floor(o.Cx / cellSize);
                int cy = (int)Math.Floor(o.Cy / cellSize);
                int bestJ = -1;
                double bestScore = double.MaxValue;

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        GridKey key = new GridKey(o.Space ?? "MODEL", o.Kind ?? "", cx + dx, cy + dy);
                        List<int> bucket;
                        if (!newGrid.TryGetValue(key, out bucket)) continue;
                        for (int k = 0; k < bucket.Count; k++)
                        {
                            int j = bucket[k];
                            if (newMatched[j]) continue;
                            double score;
                            if (IsExactMatch(o, newPrims[j], tol, options, out score))
                            {
                                if (score < bestScore)
                                {
                                    bestScore = score;
                                    bestJ = j;
                                }
                            }
                        }
                    }
                }

                if (bestJ >= 0)
                {
                    oldMatched[i] = true;
                    newMatched[bestJ] = true;
                    matchedCount++;
                }
            }

            result.MatchedCount = matchedCount;

            // Alignment hint check if Exact mode had very low match ratio
            if (options.Alignment == AlignmentMode.Exact && shiftedOld.Count >= 20 && newPrims.Count >= 20)
            {
                double ratio = (double)matchedCount / Math.Max(1, Math.Min(shiftedOld.Count, newPrims.Count));
                if (ratio < 0.25)
                {
                    double candDx, candDy;
                    ComputeAutoOffset(oldSnap, newSnap, oldPrims, newPrims, tol, out candDx, out candDy);
                    if (Math.Abs(candDx) > tol * 5 || Math.Abs(candDy) > tol * 5)
                    {
                        result.AlignmentHint = string.Format(
                            CultureInfo.InvariantCulture,
                            "提示：当前匹配率较低 ({0:P0})，两张图可能存在整体平移 (ΔX={1:F2}, ΔY={2:F2})，可尝试启用“自动对齐基准”。",
                            ratio, candDx, candDy);
                    }
                }
            }

            // Collect unmatched items
            List<CadPrimitive> remOld = new List<CadPrimitive>();
            List<CadPrimitive> remNew = new List<CadPrimitive>();
            for (int i = 0; i < shiftedOld.Count; i++) if (!oldMatched[i]) remOld.Add(shiftedOld[i]);
            for (int j = 0; j < newPrims.Count; j++) if (!newMatched[j]) remNew.Add(newPrims[j]);

            // Pass 2: Modified pairing (Text/Dim first, then Geometry)
            double modifyRadius = Math.Max(tol * 25.0, Math.Max(textHeight * 3.5, diag * 0.015));
            bool[] remOldUsed = new bool[remOld.Count];
            bool[] remNewUsed = new bool[remNew.Count];

            double modCellSize = Math.Max(modifyRadius, 1.0);
            Dictionary<GridKey, List<int>> remNewGrid = BuildGrid(remNew, modCellSize);

            // 2A: Text & Dim modifications (same position different content, or same content shifted slightly)
            for (int i = 0; i < remOld.Count; i++)
            {
                if (remOldUsed[i]) continue;
                CadPrimitive o = remOld[i];
                if (o.Kind != "TEXT" && o.Kind != "DIM") continue;

                int cx = (int)Math.Floor(o.Cx / modCellSize);
                int cy = (int)Math.Floor(o.Cy / modCellSize);
                int bestJ = -1;
                double bestCost = double.MaxValue;

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        GridKey key = new GridKey(o.Space ?? "MODEL", o.Kind, cx + dx, cy + dy);
                        List<int> bucket;
                        if (!remNewGrid.TryGetValue(key, out bucket)) continue;
                        for (int k = 0; k < bucket.Count; k++)
                        {
                            int j = bucket[k];
                            if (remNewUsed[j]) continue;
                            CadPrimitive n = remNew[j];
                            double dist = Dist(o.Cx, o.Cy, n.Cx, n.Cy);
                            bool overlap = BoxesOverlap(o.MinX, o.MinY, o.MaxX, o.MaxY, n.MinX, n.MinY, n.MaxX, n.MaxY, textHeight * 0.8);
                            if (dist > modifyRadius && !overlap) continue;

                            bool sameText = string.Equals(o.Text ?? "", n.Text ?? "", StringComparison.Ordinal);
                            double cost = dist + (sameText ? 0.0 : textHeight * 0.5);
                            if (cost < bestCost)
                            {
                                bestCost = cost;
                                bestJ = j;
                            }
                        }
                    }
                }

                if (bestJ >= 0)
                {
                    remOldUsed[i] = true;
                    remNewUsed[bestJ] = true;
                    CadPrimitive n = remNew[bestJ];
                    DiffItem item = new DiffItem();
                    item.Kind = DiffKind.Modified;
                    item.Space = n.Space ?? "MODEL";
                    item.OldItem = o;
                    item.NewItem = n;
                    item.MinX = Math.Min(o.MinX, n.MinX);
                    item.MinY = Math.Min(o.MinY, n.MinY);
                    item.MaxX = Math.Max(o.MaxX, n.MaxX);
                    item.MaxY = Math.Max(o.MaxY, n.MaxY);
                    item.Summary = BuildModifiedDescription(o, n, tol);
                    result.Items.Add(item);
                    result.ModifiedCount++;
                }
            }

            // 2B: Geometric modifications (same Kind, overlapping or close, comparable scale)
            for (int i = 0; i < remOld.Count; i++)
            {
                if (remOldUsed[i]) continue;
                CadPrimitive o = remOld[i];
                if (o.Kind == "TEXT" || o.Kind == "DIM") continue;

                int cx = (int)Math.Floor(o.Cx / modCellSize);
                int cy = (int)Math.Floor(o.Cy / modCellSize);
                int bestJ = -1;
                double bestCost = double.MaxValue;

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        GridKey key = new GridKey(o.Space ?? "MODEL", o.Kind ?? "", cx + dx, cy + dy);
                        List<int> bucket;
                        if (!remNewGrid.TryGetValue(key, out bucket)) continue;
                        for (int k = 0; k < bucket.Count; k++)
                        {
                            int j = bucket[k];
                            if (remNewUsed[j]) continue;
                            CadPrimitive n = remNew[j];
                            double dist = Dist(o.Cx, o.Cy, n.Cx, n.Cy);
                            bool overlap = BoxesOverlap(o.MinX, o.MinY, o.MaxX, o.MaxY, n.MinX, n.MinY, n.MaxX, n.MaxY, tol * 5.0);
                            if (dist > modifyRadius && !overlap) continue;
                            double maxD = Math.Max(o.Diag, n.Diag);
                            double minD = Math.Min(o.Diag, n.Diag);
                            if (maxD > textHeight * 2.0 && minD < maxD * 0.25) continue;

                            if (dist < bestCost)
                            {
                                bestCost = dist;
                                bestJ = j;
                            }
                        }
                    }
                }

                if (bestJ >= 0)
                {
                    remOldUsed[i] = true;
                    remNewUsed[bestJ] = true;
                    CadPrimitive n = remNew[bestJ];
                    DiffItem item = new DiffItem();
                    item.Kind = DiffKind.Modified;
                    item.Space = n.Space ?? "MODEL";
                    item.OldItem = o;
                    item.NewItem = n;
                    item.MinX = Math.Min(o.MinX, n.MinX);
                    item.MinY = Math.Min(o.MinY, n.MinY);
                    item.MaxX = Math.Max(o.MaxX, n.MaxX);
                    item.MaxY = Math.Max(o.MaxY, n.MaxY);
                    item.Summary = BuildModifiedDescription(o, n, tol);
                    result.Items.Add(item);
                    result.ModifiedCount++;
                }
            }

            // Remaining unmatched -> Added / Deleted (ZERO OMISSIONS!)
            for (int j = 0; j < remNew.Count; j++)
            {
                if (remNewUsed[j]) continue;
                CadPrimitive n = remNew[j];
                DiffItem item = new DiffItem();
                item.Kind = DiffKind.Added;
                item.Space = n.Space ?? "MODEL";
                item.NewItem = n;
                item.MinX = n.MinX;
                item.MinY = n.MinY;
                item.MaxX = n.MaxX;
                item.MaxY = n.MaxY;
                item.Summary = BuildSingleDescription("新增", n);
                result.Items.Add(item);
                result.AddedCount++;
            }

            for (int i = 0; i < remOld.Count; i++)
            {
                if (remOldUsed[i]) continue;
                CadPrimitive o = remOld[i];
                DiffItem item = new DiffItem();
                item.Kind = DiffKind.Deleted;
                item.Space = o.Space ?? "MODEL";
                item.OldItem = o;
                item.MinX = o.MinX;
                item.MinY = o.MinY;
                item.MaxX = o.MaxX;
                item.MaxY = o.MaxY;
                item.Summary = BuildSingleDescription("删除", o);
                result.Items.Add(item);
                result.DeletedCount++;
            }

            result.Clusters = BuildClusters(result.Items, diag, textHeight, clusterDist);
            return result;
        }

        private static HashSet<string> ParseIgnoredLayers(DiffOptions options)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(options.LayerName))
            {
                set.Add(options.LayerName.Trim());
            }
            if (!string.IsNullOrEmpty(options.IgnoredLayersCsv))
            {
                string[] parts = options.IgnoredLayersCsv.Split(new char[] { ',', ';', '，' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string t = parts[i].Trim();
                    if (t.Length > 0) set.Add(t);
                }
            }
            return set;
        }

        private static List<CadPrimitive> FilterPrimitives(List<CadPrimitive> source, DiffOptions options, HashSet<string> ignoredLayers)
        {
            List<CadPrimitive> list = new List<CadPrimitive>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                CadPrimitive p = source[i];
                if (p == null) continue;
                string space = p.Space ?? "MODEL";
                if (!options.IncludeLayouts && !string.Equals(space, "MODEL", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrEmpty(p.Layer) && ignoredLayers.Contains(p.Layer))
                    continue;
                bool isTextOrDim = (p.Kind == "TEXT" || p.Kind == "DIM");
                if (isTextOrDim && !options.CheckTextAndDim) continue;
                if (!isTextOrDim && !options.CheckGeometry) continue;
                if (p.Kind == "TEXT" && string.IsNullOrEmpty((p.Text ?? "").Trim())) continue;
                list.Add(p);
            }
            return list;
        }

        private static List<CadPrimitive> Deduplicate(List<CadPrimitive> items, double tol, DiffOptions options)
        {
            double cell = Math.Max(tol * 4.0, 0.5);
            Dictionary<GridKey, List<CadPrimitive>> seen = new Dictionary<GridKey, List<CadPrimitive>>();
            List<CadPrimitive> unique = new List<CadPrimitive>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                CadPrimitive p = items[i];
                int cx = (int)Math.Floor(p.Cx / cell);
                int cy = (int)Math.Floor(p.Cy / cell);
                bool dup = false;
                for (int dx = -1; dx <= 1 && !dup; dx++)
                {
                    for (int dy = -1; dy <= 1 && !dup; dy++)
                    {
                        GridKey k = new GridKey(p.Space ?? "MODEL", p.Kind ?? "", cx + dx, cy + dy);
                        List<CadPrimitive> bucket;
                        if (!seen.TryGetValue(k, out bucket)) continue;
                        for (int b = 0; b < bucket.Count; b++)
                        {
                            double score;
                            if (IsExactMatch(p, bucket[b], tol, options, out score))
                            {
                                dup = true;
                                break;
                            }
                        }
                    }
                }
                if (!dup)
                {
                    unique.Add(p);
                    GridKey key = new GridKey(p.Space ?? "MODEL", p.Kind ?? "", cx, cy);
                    List<CadPrimitive> bucket;
                    if (!seen.TryGetValue(key, out bucket))
                    {
                        bucket = new List<CadPrimitive>();
                        seen[key] = bucket;
                    }
                    bucket.Add(p);
                }
            }
            return unique;
        }

        private static void ComputeAutoOffset(
            DrawingSnapshot oldSnap,
            DrawingSnapshot newSnap,
            List<CadPrimitive> oldPrims,
            List<CadPrimitive> newPrims,
            double tol,
            out double offsetX,
            out double offsetY)
        {
            // Try matching unique text strings first for sub-millimeter alignment
            Dictionary<string, List<CadPrimitive>> oldByText = new Dictionary<string, List<CadPrimitive>>(StringComparer.Ordinal);
            for (int i = 0; i < oldPrims.Count; i++)
            {
                CadPrimitive p = oldPrims[i];
                if (p.Kind != "TEXT" || string.IsNullOrEmpty(p.Text) || p.Text.Length < 3) continue;
                List<CadPrimitive> list;
                if (!oldByText.TryGetValue(p.Text, out list))
                {
                    list = new List<CadPrimitive>();
                    oldByText[p.Text] = list;
                }
                list.Add(p);
            }

            Dictionary<string, List<CadPrimitive>> newByText = new Dictionary<string, List<CadPrimitive>>(StringComparer.Ordinal);
            for (int i = 0; i < newPrims.Count; i++)
            {
                CadPrimitive p = newPrims[i];
                if (p.Kind != "TEXT" || string.IsNullOrEmpty(p.Text) || p.Text.Length < 3) continue;
                List<CadPrimitive> list;
                if (!newByText.TryGetValue(p.Text, out list))
                {
                    list = new List<CadPrimitive>();
                    newByText[p.Text] = list;
                }
                list.Add(p);
            }

            Dictionary<string, int> shiftVotes = new Dictionary<string, int>();
            Dictionary<string, double[]> shiftSum = new Dictionary<string, double[]>();
            double q = Math.Max(tol * 4.0, 1.0);
            foreach (KeyValuePair<string, List<CadPrimitive>> kv in oldByText)
            {
                List<CadPrimitive> nl;
                if (kv.Value.Count != 1) continue;
                if (!newByText.TryGetValue(kv.Key, out nl) || nl.Count != 1) continue;
                double dx = nl[0].X1 - kv.Value[0].X1;
                double dy = nl[0].Y1 - kv.Value[0].Y1;
                long qx = (long)Math.Round(dx / q);
                long qy = (long)Math.Round(dy / q);
                string key = qx.ToString() + ":" + qy.ToString();
                int cnt;
                shiftVotes.TryGetValue(key, out cnt);
                shiftVotes[key] = cnt + 1;
                double[] acc;
                if (!shiftSum.TryGetValue(key, out acc))
                {
                    acc = new double[2];
                    shiftSum[key] = acc;
                }
                acc[0] += dx;
                acc[1] += dy;
            }

            string bestKey = null;
            int bestVotes = 0;
            foreach (KeyValuePair<string, int> kv in shiftVotes)
            {
                if (kv.Value > bestVotes)
                {
                    bestVotes = kv.Value;
                    bestKey = kv.Key;
                }
            }

            if (bestKey != null && bestVotes >= 3)
            {
                double[] acc = shiftSum[bestKey];
                offsetX = acc[0] / bestVotes;
                offsetY = acc[1] / bestVotes;
                return;
            }

            // Fallback: bounding box min-corner shift
            offsetX = newSnap.MinX - oldSnap.MinX;
            offsetY = newSnap.MinY - oldSnap.MinY;
        }

        private static CadPrimitive CloneWithOffset(CadPrimitive p, double dx, double dy)
        {
            if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12) return p;
            CadPrimitive c = new CadPrimitive();
            c.Id = p.Id;
            c.Space = p.Space;
            c.Kind = p.Kind;
            c.Layer = p.Layer;
            c.ColorIndex = p.ColorIndex;
            c.Linetype = p.Linetype;
            c.GroupId = p.GroupId;
            c.BlockName = p.BlockName;
            c.MinX = p.MinX + dx;
            c.MinY = p.MinY + dy;
            c.MaxX = p.MaxX + dx;
            c.MaxY = p.MaxY + dy;
            c.X1 = p.X1 + dx;
            c.Y1 = p.Y1 + dy;
            c.X2 = p.X2 + dx;
            c.Y2 = p.Y2 + dy;
            c.R1 = p.R1;
            c.R2 = p.R2;
            c.A1 = p.A1;
            c.A2 = p.A2;
            c.Area = p.Area;
            c.Text = p.Text;
            c.RawText = p.RawText;
            c.TextHeight = p.TextHeight;
            c.DimMeasurement = p.DimMeasurement;
            c.ExtraTag = p.ExtraTag;
            if (p.SampleCoords != null)
            {
                double[] coords = new double[p.SampleCoords.Length];
                for (int i = 0; i + 1 < coords.Length; i += 2)
                {
                    coords[i] = p.SampleCoords[i] + dx;
                    coords[i + 1] = p.SampleCoords[i + 1] + dy;
                }
                c.SampleCoords = coords;
            }
            return c;
        }

        private static Dictionary<GridKey, List<int>> BuildGrid(List<CadPrimitive> items, double cellSize)
        {
            Dictionary<GridKey, List<int>> grid = new Dictionary<GridKey, List<int>>();
            for (int i = 0; i < items.Count; i++)
            {
                CadPrimitive p = items[i];
                int cx = (int)Math.Floor(p.Cx / cellSize);
                int cy = (int)Math.Floor(p.Cy / cellSize);
                GridKey k = new GridKey(p.Space ?? "MODEL", p.Kind ?? "", cx, cy);
                List<int> bucket;
                if (!grid.TryGetValue(k, out bucket))
                {
                    bucket = new List<int>();
                    grid[k] = bucket;
                }
                bucket.Add(i);
            }
            return grid;
        }

        private static bool IsExactMatch(CadPrimitive a, CadPrimitive b, double tol, DiffOptions options, out double score)
        {
            score = double.MaxValue;
            if (!string.Equals(a.Kind, b.Kind, StringComparison.Ordinal)) return false;
            if (!string.Equals(a.Space ?? "MODEL", b.Space ?? "MODEL", StringComparison.OrdinalIgnoreCase)) return false;

            if (options.CheckLayerColorLinetype)
            {
                if (!string.Equals(a.Layer ?? "", b.Layer ?? "", StringComparison.OrdinalIgnoreCase)) return false;
                if (a.ColorIndex != b.ColorIndex) return false;
                if (!string.Equals(a.Linetype ?? "", b.Linetype ?? "", StringComparison.OrdinalIgnoreCase)) return false;
            }

            double angTol = 0.015; // ~0.86 deg
            switch (a.Kind)
            {
                case "LINE":
                    {
                        double d1 = Dist(a.X1, a.Y1, b.X1, b.Y1) + Dist(a.X2, a.Y2, b.X2, b.Y2);
                        double d2 = Dist(a.X1, a.Y1, b.X2, b.Y2) + Dist(a.X2, a.Y2, b.X1, b.Y1);
                        double d = Math.Min(d1, d2);
                        if (d1 > tol * 2.0 && d2 > tol * 2.0) return false;
                        // Verify both endpoints individually
                        bool ok1 = Dist(a.X1, a.Y1, b.X1, b.Y1) <= tol && Dist(a.X2, a.Y2, b.X2, b.Y2) <= tol;
                        bool ok2 = Dist(a.X1, a.Y1, b.X2, b.Y2) <= tol && Dist(a.X2, a.Y2, b.X1, b.Y1) <= tol;
                        if (!ok1 && !ok2) return false;
                        score = d;
                        return true;
                    }
                case "CIRCLE":
                    {
                        double dc = Dist(a.X1, a.Y1, b.X1, b.Y1);
                        double dr = Math.Abs(a.R1 - b.R1);
                        if (dc > tol || dr > tol) return false;
                        score = dc + dr;
                        return true;
                    }
                case "ARC":
                    {
                        double dc = Dist(a.X1, a.Y1, b.X1, b.Y1);
                        double dr = Math.Abs(a.R1 - b.R1);
                        double da1 = AngleDiff(a.A1, b.A1);
                        double da2 = AngleDiff(a.A2, b.A2);
                        if (dc > tol || dr > tol || da1 > angTol || da2 > angTol) return false;
                        score = dc + dr + (da1 + da2) * Math.Max(1.0, a.R1);
                        return true;
                    }
                case "ELLIPSE":
                    {
                        double dc = Dist(a.X1, a.Y1, b.X1, b.Y1);
                        double dm1 = Dist(a.X2, a.Y2, b.X2, b.Y2);
                        double dm2 = Dist(a.X2, a.Y2, -b.X2, -b.Y2);
                        double dr = Math.Abs(a.R1 - b.R1);
                        if (dc > tol || Math.Min(dm1, dm2) > tol || dr > 0.02) return false;
                        score = dc + Math.Min(dm1, dm2);
                        return true;
                    }
                case "TEXT":
                    {
                        if (!string.Equals(a.Text ?? "", b.Text ?? "", StringComparison.Ordinal)) return false;
                        double dpos = Dist(a.X1, a.Y1, b.X1, b.Y1);
                        double dbox = Dist(a.Cx, a.Cy, b.Cx, b.Cy);
                        double posTol = Math.Max(tol, Math.Min(a.TextHeight, b.TextHeight) * 0.25);
                        if (Math.Min(dpos, dbox) > posTol) return false;
                        double dh = Math.Abs(a.TextHeight - b.TextHeight);
                        if (dh > Math.Max(tol, Math.Max(a.TextHeight, b.TextHeight) * 0.12)) return false;
                        score = Math.Min(dpos, dbox) + dh;
                        return true;
                    }
                case "DIM":
                    {
                        if (!string.Equals(a.Text ?? "", b.Text ?? "", StringComparison.Ordinal)) return false;
                        if (Math.Abs(a.DimMeasurement - b.DimMeasurement) > Math.Max(tol, 0.05)) return false;
                        double d1 = Dist(a.X1, a.Y1, b.X1, b.Y1);
                        double d2 = Dist(a.X2, a.Y2, b.X2, b.Y2);
                        double db = Dist(a.Cx, a.Cy, b.Cx, b.Cy);
                        double dimTol = Math.Max(tol * 2.0, 0.5);
                        if (d1 > dimTol || d2 > dimTol || db > dimTol) return false;
                        score = d1 + d2 + db;
                        return true;
                    }
                case "HATCH":
                    {
                        if (!string.Equals(a.ExtraTag ?? "", b.ExtraTag ?? "", StringComparison.OrdinalIgnoreCase)) return false;
                        double db = Math.Max(Math.Abs(a.MinX - b.MinX), Math.Abs(a.MaxX - b.MaxX))
                                  + Math.Max(Math.Abs(a.MinY - b.MinY), Math.Abs(a.MaxY - b.MaxY));
                        if (db > tol * 4.0) return false;
                        double areaTol = Math.Max(tol * tol, Math.Max(a.Area, b.Area) * 0.02);
                        if (Math.Abs(a.Area - b.Area) > areaTol) return false;
                        score = db;
                        return true;
                    }
                case "SPLINE":
                case "SOLID":
                case "IMAGE":
                case "WIPEOUT":
                case "PROXY":
                    {
                        if (!string.Equals(a.ExtraTag ?? "", b.ExtraTag ?? "", StringComparison.OrdinalIgnoreCase)) return false;
                        double db = Math.Max(Math.Abs(a.MinX - b.MinX), Math.Abs(a.MaxX - b.MaxX))
                                  + Math.Max(Math.Abs(a.MinY - b.MinY), Math.Abs(a.MaxY - b.MaxY));
                        if (db > tol * 4.0) return false;
                        if (a.SampleCoords != null && b.SampleCoords != null && a.SampleCoords.Length == b.SampleCoords.Length)
                        {
                            double maxPt = 0.0;
                            for (int i = 0; i + 1 < a.SampleCoords.Length; i += 2)
                            {
                                double d = Dist(a.SampleCoords[i], a.SampleCoords[i + 1], b.SampleCoords[i], b.SampleCoords[i + 1]);
                                if (d > maxPt) maxPt = d;
                            }
                            if (maxPt > tol * 2.0) return false;
                            score = maxPt;
                            return true;
                        }
                        score = db;
                        return true;
                    }
                case "POINT":
                case "RAY":
                case "XLINE":
                default:
                    {
                        double d1 = Dist(a.X1, a.Y1, b.X1, b.Y1);
                        double d2 = Dist(a.X2, a.Y2, b.X2, b.Y2);
                        if (d1 > tol || d2 > tol) return false;
                        score = d1 + d2;
                        return true;
                    }
            }
        }

        private static string BuildSingleDescription(string verb, CadPrimitive p)
        {
            if (p.Kind == "TEXT")
            {
                return verb + "文字 \"" + TruncateText(p.Text, 24) + "\"";
            }
            if (p.Kind == "DIM")
            {
                return verb + "尺寸 \"" + TruncateText(p.Text, 20) + "\"";
            }
            if (!string.IsNullOrEmpty(p.BlockName))
            {
                return verb + "块 \"" + TruncateText(p.BlockName, 20) + "\" (" + KindToCn(p.Kind) + ")";
            }
            return verb + KindToCn(p.Kind);
        }

        private static string BuildModifiedDescription(CadPrimitive o, CadPrimitive n, double tol)
        {
            if (o.Kind == "TEXT" || o.Kind == "DIM")
            {
                string kindCn = o.Kind == "DIM" ? "尺寸" : "文字";
                if (!string.Equals(o.Text ?? "", n.Text ?? "", StringComparison.Ordinal))
                {
                    return "修改" + kindCn + " \"" + TruncateText(o.Text, 16) + "\" → \"" + TruncateText(n.Text, 16) + "\"";
                }
                return kindCn + "位置/字高变动 \"" + TruncateText(n.Text, 20) + "\"";
            }
            if (o.Kind == "CIRCLE" && Math.Abs(o.R1 - n.R1) > tol)
            {
                return string.Format(CultureInfo.InvariantCulture, "圆半径修改 R{0:G4} → R{1:G4}", o.R1, n.R1);
            }
            return KindToCn(n.Kind) + "变动";
        }

        private static string KindToCn(string kind)
        {
            switch (kind)
            {
                case "LINE": return "线段";
                case "ARC": return "圆弧";
                case "CIRCLE": return "圆";
                case "ELLIPSE": return "椭圆";
                case "SPLINE": return "样条曲线";
                case "TEXT": return "文字";
                case "DIM": return "尺寸标注";
                case "HATCH": return "填充";
                case "SOLID": return "实体填充";
                case "POINT": return "点";
                case "IMAGE": return "图像";
                case "WIPEOUT": return "遮罩";
                case "PROXY": return "专业/代理对象";
                default: return "图元";
            }
        }

        private static string TruncateText(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string single = s.Replace("\n", " ");
            if (single.Length <= maxLen) return single;
            return single.Substring(0, maxLen - 1) + "…";
        }

        private static List<DiffCluster> BuildClusters(List<DiffItem> items, double diag, double textHeight, double clusterDist)
        {
            List<DiffCluster> clusters = new List<DiffCluster>();
            if (items.Count == 0) return clusters;

            int n = items.Count;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;

            // Keep huge whole-sheet entities isolated so they don't swallow the whole drawing
            double hugeThreshold = diag * 0.45;
            bool[] isHuge = new bool[n];
            for (int i = 0; i < n; i++)
            {
                double w = items[i].MaxX - items[i].MinX;
                double h = items[i].MaxY - items[i].MinY;
                isHuge[i] = (w > hugeThreshold || h > hugeThreshold);
            }

            // Spatial grid for fast O(N) clustering
            double bucketSize = Math.Max(clusterDist, 1.0);
            Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
            for (int i = 0; i < n; i++)
            {
                if (isHuge[i]) continue;
                int x0 = (int)Math.Floor((items[i].MinX - clusterDist) / bucketSize);
                int x1 = (int)Math.Floor((items[i].MaxX + clusterDist) / bucketSize);
                int y0 = (int)Math.Floor((items[i].MinY - clusterDist) / bucketSize);
                int y1 = (int)Math.Floor((items[i].MaxY + clusterDist) / bucketSize);
                // Cap cell fan-out for medium-large items
                if ((x1 - x0) > 20 || (y1 - y0) > 20)
                {
                    int cx = (int)Math.Floor(0.5 * (items[i].MinX + items[i].MaxX) / bucketSize);
                    int cy = (int)Math.Floor(0.5 * (items[i].MinY + items[i].MaxY) / bucketSize);
                    x0 = x1 = cx; y0 = y1 = cy;
                }
                for (int gx = x0; gx <= x1; gx++)
                {
                    for (int gy = y0; gy <= y1; gy++)
                    {
                        long hk = (((long)gx) << 32) ^ (uint)gy;
                        List<int> cell;
                        if (!grid.TryGetValue(hk, out cell))
                        {
                            cell = new List<int>();
                            grid[hk] = cell;
                        }
                        cell.Add(i);
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                if (isHuge[i]) continue;
                int x0 = (int)Math.Floor((items[i].MinX - clusterDist) / bucketSize);
                int x1 = (int)Math.Floor((items[i].MaxX + clusterDist) / bucketSize);
                int y0 = (int)Math.Floor((items[i].MinY - clusterDist) / bucketSize);
                int y1 = (int)Math.Floor((items[i].MaxY + clusterDist) / bucketSize);
                if ((x1 - x0) > 20 || (y1 - y0) > 20)
                {
                    int cx = (int)Math.Floor(0.5 * (items[i].MinX + items[i].MaxX) / bucketSize);
                    int cy = (int)Math.Floor(0.5 * (items[i].MinY + items[i].MaxY) / bucketSize);
                    x0 = x1 = cx; y0 = y1 = cy;
                }
                for (int gx = x0; gx <= x1; gx++)
                {
                    for (int gy = y0; gy <= y1; gy++)
                    {
                        long hk = (((long)gx) << 32) ^ (uint)gy;
                        List<int> cell;
                        if (!grid.TryGetValue(hk, out cell)) continue;
                        for (int k = 0; k < cell.Count; k++)
                        {
                            int j = cell[k];
                            if (j <= i) continue;
                            if (!string.Equals(items[i].Space, items[j].Space, StringComparison.OrdinalIgnoreCase)) continue;
                            if (BoxesOverlap(
                                items[i].MinX, items[i].MinY, items[i].MaxX, items[i].MaxY,
                                items[j].MinX, items[j].MinY, items[j].MaxX, items[j].MaxY,
                                clusterDist))
                            {
                                Union(parent, i, j);
                            }
                        }
                    }
                }
            }

            // Also merge items sharing the exact same non-empty GroupId if not huge
            Dictionary<string, int> byGroup = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
            {
                if (isHuge[i]) continue;
                CadPrimitive refP = items[i].NewItem ?? items[i].OldItem;
                if (refP == null || string.IsNullOrEmpty(refP.GroupId)) continue;
                string gkey = (items[i].Space ?? "MODEL") + "|" + refP.GroupId;
                int firstIdx;
                if (!byGroup.TryGetValue(gkey, out firstIdx))
                {
                    byGroup[gkey] = i;
                }
                else
                {
                    // Only merge if within reasonable block extent (< diag * 0.25)
                    double spanX = Math.Max(items[i].MaxX, items[firstIdx].MaxX) - Math.Min(items[i].MinX, items[firstIdx].MinX);
                    double spanY = Math.Max(items[i].MaxY, items[firstIdx].MaxY) - Math.Min(items[i].MinY, items[firstIdx].MinY);
                    if (spanX < diag * 0.25 && spanY < diag * 0.25)
                    {
                        Union(parent, firstIdx, i);
                    }
                }
            }

            Dictionary<int, DiffCluster> map = new Dictionary<int, DiffCluster>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(parent, i);
                DiffCluster c;
                if (!map.TryGetValue(root, out c))
                {
                    c = new DiffCluster();
                    c.Space = items[i].Space ?? "MODEL";
                    c.MinX = items[i].MinX;
                    c.MinY = items[i].MinY;
                    c.MaxX = items[i].MaxX;
                    c.MaxY = items[i].MaxY;
                    map[root] = c;
                }
                else
                {
                    if (items[i].MinX < c.MinX) c.MinX = items[i].MinX;
                    if (items[i].MinY < c.MinY) c.MinY = items[i].MinY;
                    if (items[i].MaxX > c.MaxX) c.MaxX = items[i].MaxX;
                    if (items[i].MaxY > c.MaxY) c.MaxY = items[i].MaxY;
                }
                c.Items.Add(items[i]);
                if (items[i].Kind == DiffKind.Added) c.AddedCount++;
                else if (items[i].Kind == DiffKind.Deleted) c.DeletedCount++;
                else c.ModifiedCount++;
            }

            List<DiffCluster> rawClusters = new List<DiffCluster>(map.Values);
            // Compute padded cloud bounds
            double minBox = textHeight * 2.8;
            for (int i = 0; i < rawClusters.Count; i++)
            {
                DiffCluster c = rawClusters[i];
                double w = c.MaxX - c.MinX;
                double h = c.MaxY - c.MinY;
                double pad = Math.Max(textHeight * 0.9, Math.Min(Math.Min(w, h) * 0.08, textHeight * 2.5));
                double cMinX = c.MinX - pad;
                double cMinY = c.MinY - pad;
                double cMaxX = c.MaxX + pad;
                double cMaxY = c.MaxY + pad;

                if (cMaxX - cMinX < minBox)
                {
                    double mid = 0.5 * (cMinX + cMaxX);
                    cMinX = mid - 0.5 * minBox;
                    cMaxX = mid + 0.5 * minBox;
                }
                if (cMaxY - cMinY < minBox)
                {
                    double mid = 0.5 * (cMinY + cMaxY);
                    cMinY = mid - 0.5 * minBox;
                    cMaxY = mid + 0.5 * minBox;
                }

                c.CloudMinX = cMinX;
                c.CloudMinY = cMinY;
                c.CloudMaxX = cMaxX;
                c.CloudMaxY = cMaxY;
            }

            // Sort top-to-bottom, left-to-right for natural reading order
            rawClusters.Sort(delegate(DiffCluster a, DiffCluster b)
            {
                int sp = string.Compare(a.Space, b.Space, StringComparison.OrdinalIgnoreCase);
                if (sp != 0) return sp;
                double yBand = Math.Max(textHeight * 4.0, diag * 0.03);
                int ay = (int)Math.Round(-a.CloudMaxY / yBand);
                int by = (int)Math.Round(-b.CloudMaxY / yBand);
                if (ay != by) return ay.CompareTo(by);
                return a.CloudMinX.CompareTo(b.CloudMinX);
            });

            for (int i = 0; i < rawClusters.Count; i++)
            {
                DiffCluster c = rawClusters[i];
                c.Index = i + 1;
                FinalizeClusterLabel(c);
                clusters.Add(c);
            }

            return clusters;
        }

        private static void FinalizeClusterLabel(DiffCluster c)
        {
            if (c.ModifiedCount > 0 && c.AddedCount == 0 && c.DeletedCount == 0)
                c.DominantKind = DiffKind.Modified;
            else if (c.AddedCount > 0 && c.DeletedCount == 0 && c.ModifiedCount == 0)
                c.DominantKind = DiffKind.Added;
            else if (c.DeletedCount > 0 && c.AddedCount == 0 && c.ModifiedCount == 0)
                c.DominantKind = DiffKind.Deleted;
            else
                c.DominantKind = DiffKind.Modified;

            string tag;
            if (c.DominantKind == DiffKind.Added) tag = "新增";
            else if (c.DominantKind == DiffKind.Deleted) tag = "删除";
            else tag = "修改";

            // Prioritize informative Text / Dim / Block summaries
            List<string> highlights = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < c.Items.Count; i++)
            {
                DiffItem it = c.Items[i];
                CadPrimitive p = it.NewItem ?? it.OldItem;
                if (p != null && (p.Kind == "TEXT" || p.Kind == "DIM"))
                {
                    if (seen.Add(it.Summary)) highlights.Add(it.Summary);
                }
            }
            if (highlights.Count == 0)
            {
                for (int i = 0; i < c.Items.Count; i++)
                {
                    if (seen.Add(c.Items[i].Summary)) highlights.Add(c.Items[i].Summary);
                    if (highlights.Count >= 2) break;
                }
            }

            string detail;
            if (c.Items.Count == 1)
            {
                detail = c.Items[0].Summary;
            }
            else if (highlights.Count > 0)
            {
                string joined = highlights.Count > 2
                    ? highlights[0] + "；" + highlights[1] + " 等"
                    : string.Join("；", highlights.ToArray());
                detail = joined + string.Format(" (共{0}处)", c.Items.Count);
            }
            else
            {
                detail = string.Format("共{0}处图元变动 (+{1}/-{2}/~{3})",
                    c.Items.Count, c.AddedCount, c.DeletedCount, c.ModifiedCount);
            }

            c.DetailSummary = detail;
            c.LabelText = string.Format("#{0} [{1}] {2}", c.Index, tag, detail);
        }

        private static int Find(int[] parent, int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb) parent[rb] = ra;
        }

        private static bool BoxesOverlap(
            double ax0, double ay0, double ax1, double ay1,
            double bx0, double by0, double bx1, double by1,
            double margin)
        {
            return ax0 - margin <= bx1 && ax1 + margin >= bx0 &&
                   ay0 - margin <= by1 && ay1 + margin >= by0;
        }

        private static double Dist(double x1, double y1, double x2, double y2)
        {
            double dx = x1 - x2;
            double dy = y1 - y2;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private struct GridKey : IEquatable<GridKey>
        {
            public readonly string Space;
            public readonly string Kind;
            public readonly int X;
            public readonly int Y;

            public GridKey(string space, string kind, int x, int y)
            {
                Space = space;
                Kind = kind;
                X = x;
                Y = y;
            }

            public bool Equals(GridKey other)
            {
                return X == other.X && Y == other.Y &&
                       string.Equals(Space, other.Space, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(Kind, other.Kind, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is GridKey && Equals((GridKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = 17;
                    h = h * 31 + X;
                    h = h * 31 + Y;
                    h = h * 31 + StringComparer.OrdinalIgnoreCase.GetHashCode(Space ?? "");
                    h = h * 31 + StringComparer.Ordinal.GetHashCode(Kind ?? "");
                    return h;
                }
            }
        }
    }
}
