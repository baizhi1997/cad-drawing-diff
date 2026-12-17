using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CadDiffTool
{
    public static class DxfEngine
    {
        private struct DxfPair
        {
            public int Code;
            public string Value;
        }

        private class DxfLayer
        {
            public string Name;
            public int Color = 7;
            public int Flags = 0; // bit 1 = frozen
            public string Linetype = "Continuous";
            public bool IsVisible { get { return Color >= 0 && (Flags & 1) == 0; } }
        }

        private class DxfEntity
        {
            public string Type;
            public string Layer = "0";
            public int Color = 256; // ByLayer
            public string Linetype = "ByLayer";
            public int Space = 0; // 0 = Model, 1 = Paper
            public string Handle = "";
            public string BlockName = "";
            public double X, Y, X1, Y1, X2, Y2, X3, Y3;
            public double Radius, StartAngle, EndAngle, Ratio;
            public double Height = 2.5, Width = 0.0, Rotation = 0.0;
            public double ScaleX = 1.0, ScaleY = 1.0;
            public double DimMeas = 0.0;
            public int Flags = 0;
            public string Text = "";
            public List<double> Vx = new List<double>();
            public List<double> Vy = new List<double>();
            public List<double> VBulge = new List<double>();
            public List<DxfEntity> Attribs = new List<DxfEntity>();
        }

        private static List<DxfPair> ReadPairs(string path, out Encoding detectedEncoding)
        {
            byte[] raw = File.ReadAllBytes(path);
            string asciiProbe = Encoding.ASCII.GetString(raw, 0, Math.Min(raw.Length, 4096));
            bool isUtf8 = asciiProbe.Contains("AC1021") || asciiProbe.Contains("AC1024") || asciiProbe.Contains("AC1027") || asciiProbe.Contains("AC1032");
            if (!isUtf8)
            {
                // Also check UTF-8 BOM or valid multi-byte UTF-8
                if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) isUtf8 = true;
            }
            detectedEncoding = isUtf8 ? new UTF8Encoding(false) : Encoding.Default;

            List<DxfPair> pairs = new List<DxfPair>();
            using (StringReader sr = new StringReader(detectedEncoding.GetString(raw)))
            {
                string codeLine;
                while ((codeLine = sr.ReadLine()) != null)
                {
                    string valLine = sr.ReadLine();
                    if (valLine == null) break;
                    int code;
                    if (!int.TryParse(codeLine.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code))
                        continue;
                    pairs.Add(new DxfPair { Code = code, Value = valLine });
                }
            }
            return pairs;
        }

        public static DrawingSnapshot ExtractDxf(string dxfPath, bool includeHidden, bool includeLayouts)
        {
            Encoding enc;
            List<DxfPair> pairs = ReadPairs(dxfPath, out enc);

            Dictionary<string, DxfLayer> layers = new Dictionary<string, DxfLayer>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<DxfEntity>> blocks = new Dictionary<string, List<DxfEntity>>(StringComparer.OrdinalIgnoreCase);
            List<DxfEntity> modelEntities = new List<DxfEntity>();

            string section = "";
            string tableName = "";
            string currentBlock = null;
            DxfEntity curEnt = null;
            DxfLayer curLayer = null;
            DxfEntity polyParent = null;
            DxfEntity insertParent = null;

            for (int i = 0; i < pairs.Count; i++)
            {
                int code = pairs[i].Code;
                string val = pairs[i].Value.Trim();

                if (code == 0 && val == "SECTION")
                {
                    if (i + 1 < pairs.Count && pairs[i + 1].Code == 2)
                    {
                        section = pairs[i + 1].Value.Trim().ToUpperInvariant();
                        i++;
                    }
                    continue;
                }
                if (code == 0 && val == "ENDSEC")
                {
                    if (curEnt != null && section == "ENTITIES") { modelEntities.Add(curEnt); curEnt = null; }
                    section = "";
                    tableName = "";
                    currentBlock = null;
                    polyParent = null;
                    insertParent = null;
                    continue;
                }

                if (section == "TABLES")
                {
                    if (code == 0 && val == "TABLE")
                    {
                        if (i + 1 < pairs.Count && pairs[i + 1].Code == 2)
                        {
                            tableName = pairs[i + 1].Value.Trim().ToUpperInvariant();
                            i++;
                        }
                        continue;
                    }
                    if (code == 0 && val == "ENDTAB")
                    {
                        if (curLayer != null && !string.IsNullOrEmpty(curLayer.Name))
                            layers[curLayer.Name] = curLayer;
                        curLayer = null;
                        tableName = "";
                        continue;
                    }
                    if (tableName == "LAYER")
                    {
                        if (code == 0 && val == "LAYER")
                        {
                            if (curLayer != null && !string.IsNullOrEmpty(curLayer.Name))
                                layers[curLayer.Name] = curLayer;
                            curLayer = new DxfLayer();
                        }
                        else if (curLayer != null)
                        {
                            if (code == 2) curLayer.Name = val;
                            else if (code == 62) curLayer.Color = ParseI(val, 7);
                            else if (code == 70) curLayer.Flags = ParseI(val, 0);
                            else if (code == 6) curLayer.Linetype = val;
                        }
                    }
                }
                else if (section == "BLOCKS" || section == "ENTITIES")
                {
                    if (code == 0)
                    {
                        if (section == "BLOCKS" && val == "BLOCK")
                        {
                            curEnt = null; polyParent = null; insertParent = null;
                            currentBlock = "";
                            continue;
                        }
                        if (section == "BLOCKS" && val == "ENDBLK")
                        {
                            if (curEnt != null && !string.IsNullOrEmpty(currentBlock))
                            {
                                List<DxfEntity> blist;
                                if (!blocks.TryGetValue(currentBlock, out blist))
                                {
                                    blist = new List<DxfEntity>();
                                    blocks[currentBlock] = blist;
                                }
                                blist.Add(curEnt);
                            }
                            curEnt = null; polyParent = null; insertParent = null;
                            currentBlock = null;
                            continue;
                        }
                        if (val == "SEQEND")
                        {
                            if (curEnt != null && polyParent != null)
                            {
                                // vertex already pushed
                            }
                            else if (curEnt != null && insertParent != null && curEnt.Type == "ATTRIB")
                            {
                                insertParent.Attribs.Add(curEnt);
                            }
                            curEnt = null;
                            polyParent = null;
                            insertParent = null;
                            continue;
                        }

                        // Flush previous entity
                        if (curEnt != null)
                        {
                            if (curEnt.Type == "VERTEX" && polyParent != null)
                            {
                                polyParent.Vx.Add(curEnt.X);
                                polyParent.Vy.Add(curEnt.Y);
                                polyParent.VBulge.Add(curEnt.Ratio); // bulge stored temporarily in Ratio
                            }
                            else if (curEnt.Type == "ATTRIB" && insertParent != null)
                            {
                                insertParent.Attribs.Add(curEnt);
                            }
                            else
                            {
                                StoreEntity(section, currentBlock, blocks, modelEntities, curEnt);
                            }
                        }

                        curEnt = new DxfEntity();
                        curEnt.Type = val.ToUpperInvariant();
                        if (curEnt.Type == "POLYLINE") polyParent = curEnt;
                        else if (curEnt.Type == "INSERT") insertParent = curEnt;
                        continue;
                    }

                    if (section == "BLOCKS" && currentBlock == "" && curEnt == null)
                    {
                        if (code == 2) currentBlock = val;
                        continue;
                    }

                    if (curEnt != null)
                    {
                        ParseEntityField(curEnt, code, pairs[i].Value);
                    }
                }
            }

            if (curEnt != null) StoreEntity("ENTITIES", null, blocks, modelEntities, curEnt);

            DrawingSnapshot snap = new DrawingSnapshot();
            snap.SourcePath = dxfPath;
            snap.EngineName = "PureDXF";
            snap.RawEntityCount = modelEntities.Count;

            List<double> textHeights = new List<double>();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            int nextId = 1;

            for (int i = 0; i < modelEntities.Count; i++)
            {
                DxfEntity e = modelEntities[i];
                if (!includeLayouts && e.Space != 0) continue;
                string spaceName = e.Space == 0 ? "MODEL" : "PAPER";
                EmitDxfEntity(
                    e, spaceName, layers, blocks, includeHidden,
                    1.0, 0.0, 0.0, 0.0, 1.0, 0.0, // identity 2D affine [1 0 0; 0 1 0]
                    "0", 7, "Continuous", e.Handle, "", 0,
                    snap, textHeights, ref nextId,
                    ref minX, ref minY, ref maxX, ref maxY);
            }

            if (minX <= maxX)
            {
                snap.MinX = minX; snap.MinY = minY;
                snap.MaxX = maxX; snap.MaxY = maxY;
            }
            snap.MedianTextHeight = ComputeMedianTextHeight(textHeights, snap.Diag);
            return snap;
        }

        private static void StoreEntity(
            string section, string currentBlock,
            Dictionary<string, List<DxfEntity>> blocks,
            List<DxfEntity> modelEntities,
            DxfEntity ent)
        {
            if (section == "BLOCKS" && !string.IsNullOrEmpty(currentBlock))
            {
                List<DxfEntity> blist;
                if (!blocks.TryGetValue(currentBlock, out blist))
                {
                    blist = new List<DxfEntity>();
                    blocks[currentBlock] = blist;
                }
                blist.Add(ent);
            }
            else if (section == "ENTITIES")
            {
                modelEntities.Add(ent);
            }
        }

        private static void ParseEntityField(DxfEntity e, int code, string rawVal)
        {
            string val = rawVal.Trim();
            switch (code)
            {
                case 5: e.Handle = val; break;
                case 8: e.Layer = val; break;
                case 62: e.Color = ParseI(val, 256); break;
                case 6: e.Linetype = val; break;
                case 67: e.Space = ParseI(val, 0); break;
                case 2: e.BlockName = val; break;
                case 1:
                    if (e.Type == "MTEXT") e.Text += rawVal;
                    else e.Text = rawVal;
                    break;
                case 3:
                    if (e.Type == "MTEXT") e.Text = rawVal + e.Text;
                    break;
                case 10:
                    if (e.Type == "LWPOLYLINE") { e.Vx.Add(ParseD(val)); e.Vy.Add(0.0); e.VBulge.Add(0.0); }
                    else e.X = ParseD(val);
                    break;
                case 20:
                    if (e.Type == "LWPOLYLINE" && e.Vy.Count > 0) e.Vy[e.Vy.Count - 1] = ParseD(val);
                    else e.Y = ParseD(val);
                    break;
                case 42:
                    if (e.Type == "LWPOLYLINE" && e.VBulge.Count > 0) e.VBulge[e.VBulge.Count - 1] = ParseD(val);
                    else if (e.Type == "VERTEX") e.Ratio = ParseD(val);
                    else if (e.Type == "DIMENSION") e.DimMeas = ParseD(val);
                    break;
                case 11: e.X1 = ParseD(val); break;
                case 21: e.Y1 = ParseD(val); break;
                case 13: e.X2 = ParseD(val); break;
                case 23: e.Y2 = ParseD(val); break;
                case 14: e.X3 = ParseD(val); break;
                case 24: e.Y3 = ParseD(val); break;
                case 40:
                    if (e.Type == "ELLIPSE") e.Ratio = ParseD(val);
                    else if (e.Type == "TEXT" || e.Type == "MTEXT" || e.Type == "ATTRIB") e.Height = ParseD(val);
                    else e.Radius = ParseD(val);
                    break;
                case 41:
                    if (e.Type == "INSERT") e.ScaleX = ParseD(val);
                    else if (e.Type == "ELLIPSE") e.StartAngle = ParseD(val);
                    else e.Width = ParseD(val);
                    break;
                case 50:
                    if (e.Type == "INSERT" || e.Type == "TEXT") e.Rotation = ParseD(val);
                    else e.StartAngle = ParseD(val);
                    break;
                case 51: e.EndAngle = ParseD(val); break;
                case 70: e.Flags = ParseI(val, 0); break;
            }
        }

        private static void EmitDxfEntity(
            DxfEntity e, string space,
            Dictionary<string, DxfLayer> layers,
            Dictionary<string, List<DxfEntity>> blocks,
            bool includeHidden,
            double m00, double m01, double tx, double m10, double m11, double ty,
            string parentLayer, int parentColor, string parentLt,
            string groupId, string blockName, int depth,
            DrawingSnapshot snap, List<double> textHeights, ref int nextId,
            ref double gMinX, ref double gMinY, ref double gMaxX, ref double gMaxY)
        {
            if (depth > 16) return;
            string effLayer = (depth > 0 && string.Equals(e.Layer, "0", StringComparison.OrdinalIgnoreCase)) ? parentLayer : e.Layer;
            DxfLayer li;
            if (layers.TryGetValue(effLayer, out li) && !includeHidden && !li.IsVisible) return;

            int effColor = e.Color == 256 ? (li != null ? li.Color : 7) : (e.Color == 0 ? parentColor : e.Color);
            string effLt = string.Equals(e.Linetype, "ByLayer", StringComparison.OrdinalIgnoreCase)
                ? (li != null ? li.Linetype : "Continuous")
                : (string.Equals(e.Linetype, "ByBlock", StringComparison.OrdinalIgnoreCase) ? parentLt : e.Linetype);
            string curGroup = string.IsNullOrEmpty(groupId) ? e.Handle : groupId;

            if (e.Type == "INSERT")
            {
                if (string.Equals(e.BlockName, "RM_SDB", StringComparison.OrdinalIgnoreCase)) return;
                for (int a = 0; a < e.Attribs.Count; a++)
                {
                    DxfEntity att = e.Attribs[a];
                    if (!includeHidden && (att.Flags & 1) != 0) continue;
                    EmitDxfEntity(att, space, layers, blocks, includeHidden, m00, m01, tx, m10, m11, ty,
                        effLayer, effColor, effLt, curGroup, e.BlockName, depth + 1,
                        snap, textHeights, ref nextId, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
                }

                List<DxfEntity> childList;
                if (blocks.TryGetValue(e.BlockName, out childList))
                {
                    double rad = e.Rotation * Math.PI / 180.0;
                    double cos = Math.Cos(rad), sin = Math.Sin(rad);
                    double sx = Math.Abs(e.ScaleX) < 1e-9 ? 1.0 : e.ScaleX;
                    double sy = Math.Abs(e.ScaleY) < 1e-9 ? 1.0 : e.ScaleY;

                    // Local block matrix: [cos*sx, -sin*sy, e.X; sin*sx, cos*sy, e.Y]
                    double b00 = cos * sx, b01 = -sin * sy, btx = e.X;
                    double b10 = sin * sx, b11 = cos * sy, bty = e.Y;

                    double n00 = m00 * b00 + m01 * b10;
                    double n01 = m00 * b01 + m01 * b11;
                    double ntx = m00 * btx + m01 * bty + tx;
                    double n10 = m10 * b00 + m11 * b10;
                    double n11 = m10 * b01 + m11 * b11;
                    double nty = m10 * btx + m11 * bty + ty;

                    for (int c = 0; c < childList.Count; c++)
                    {
                        EmitDxfEntity(childList[c], space, layers, blocks, includeHidden,
                            n00, n01, ntx, n10, n11, nty,
                            effLayer, effColor, effLt, curGroup,
                            string.IsNullOrEmpty(blockName) ? e.BlockName : blockName, depth + 1,
                            snap, textHeights, ref nextId, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
                    }
                }
                return;
            }

            if (e.Type == "LINE")
            {
                double x1, y1, x2, y2;
                Xform(e.X, e.Y, m00, m01, tx, m10, m11, ty, out x1, out y1);
                Xform(e.X1, e.Y1, m00, m01, tx, m10, m11, ty, out x2, out y2);
                PushLine(snap, space, effLayer, effColor, effLt, curGroup, blockName, x1, y1, x2, y2, ref nextId, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
            }
            else if (e.Type == "LWPOLYLINE" || e.Type == "POLYLINE")
            {
                int n = e.Vx.Count;
                if (n < 2) return;
                bool closed = (e.Flags & 1) != 0;
                int segs = closed ? n : n - 1;
                for (int i = 0; i < segs; i++)
                {
                    int j = (i + 1) % n;
                    double x1, y1, x2, y2;
                    Xform(e.Vx[i], e.Vy[i], m00, m01, tx, m10, m11, ty, out x1, out y1);
                    Xform(e.Vx[j], e.Vy[j], m00, m01, tx, m10, m11, ty, out x2, out y2);
                    double b = i < e.VBulge.Count ? e.VBulge[i] : 0.0;
                    if (Math.Abs(b) < 1e-6)
                    {
                        PushLine(snap, space, effLayer, effColor, effLt, curGroup, blockName, x1, y1, x2, y2, ref nextId, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
                    }
                    else
                    {
                        // Midpoint of bulged segment
                        double dx = e.Vx[j] - e.Vx[i];
                        double dy = e.Vy[j] - e.Vy[i];
                        double ch = Math.Sqrt(dx * dx + dy * dy);
                        double nx = -dy / Math.Max(ch, 1e-12);
                        double ny = dx / Math.Max(ch, 1e-12);
                        double mxLocal = 0.5 * (e.Vx[i] + e.Vx[j]) + nx * (0.5 * ch * b);
                        double myLocal = 0.5 * (e.Vy[i] + e.Vy[j]) + ny * (0.5 * ch * b);
                        double xm, ym;
                        Xform(mxLocal, myLocal, m00, m01, tx, m10, m11, ty, out xm, out ym);
                        PushLine(snap, space, effLayer, effColor, effLt, curGroup, blockName, x1, y1, xm, ym, ref nextId, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
                        PushLine(snap, space, effLayer, effColor, effLt, curGroup, blockName, xm, ym, x2, y2, ref nextId, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
                    }
                }
            }
            else if (e.Type == "CIRCLE")
            {
                double cx, cy;
                Xform(e.X, e.Y, m00, m01, tx, m10, m11, ty, out cx, out cy);
                double s = Math.Sqrt(m00 * m00 + m10 * m10);
                double r = e.Radius * s;
                CadPrimitive p = new CadPrimitive();
                p.Id = nextId++; p.Space = space; p.Kind = "CIRCLE";
                p.Layer = effLayer; p.ColorIndex = effColor; p.Linetype = effLt;
                p.GroupId = curGroup; p.BlockName = blockName;
                p.X1 = cx; p.Y1 = cy; p.R1 = r;
                p.MinX = cx - r; p.MinY = cy - r; p.MaxX = cx + r; p.MaxY = cy + r;
                PushPrim(snap, p, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
            }
            else if (e.Type == "ARC")
            {
                double cx, cy;
                Xform(e.X, e.Y, m00, m01, tx, m10, m11, ty, out cx, out cy);
                double s = Math.Sqrt(m00 * m00 + m10 * m10);
                double r = e.Radius * s;
                double a1 = e.StartAngle * Math.PI / 180.0;
                double a2 = e.EndAngle * Math.PI / 180.0;
                double p1x, p1y, p2x, p2y;
                Xform(e.X + e.Radius * Math.Cos(a1), e.Y + e.Radius * Math.Sin(a1), m00, m01, tx, m10, m11, ty, out p1x, out p1y);
                Xform(e.X + e.Radius * Math.Cos(a2), e.Y + e.Radius * Math.Sin(a2), m00, m01, tx, m10, m11, ty, out p2x, out p2y);

                CadPrimitive p = new CadPrimitive();
                p.Id = nextId++; p.Space = space; p.Kind = "ARC";
                p.Layer = effLayer; p.ColorIndex = effColor; p.Linetype = effLt;
                p.GroupId = curGroup; p.BlockName = blockName;
                p.X1 = cx; p.Y1 = cy; p.R1 = r;
                p.A1 = DiffEngine.NormalizeAngle(Math.Atan2(p1y - cy, p1x - cx));
                p.A2 = DiffEngine.NormalizeAngle(Math.Atan2(p2y - cy, p2x - cx));
                p.MinX = Math.Min(p1x, p2x); p.MinY = Math.Min(p1y, p2y);
                p.MaxX = Math.Max(p1x, p2x); p.MaxY = Math.Max(p1y, p2y);
                PushPrim(snap, p, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
            }
            else if (e.Type == "TEXT" || e.Type == "MTEXT" || e.Type == "ATTRIB")
            {
                string norm = DiffEngine.NormalizeText(e.Text);
                if (string.IsNullOrEmpty(norm)) return;
                double px, py;
                Xform(e.X, e.Y, m00, m01, tx, m10, m11, ty, out px, out py);
                double s = Math.Sqrt(m00 * m00 + m10 * m10);
                double h = e.Height * s;
                double estW = Math.Max(h, norm.Length * h * 0.7);
                CadPrimitive p = new CadPrimitive();
                p.Id = nextId++; p.Space = space; p.Kind = "TEXT";
                p.Layer = effLayer; p.ColorIndex = effColor; p.Linetype = effLt;
                p.GroupId = curGroup; p.BlockName = blockName;
                p.Text = norm; p.RawText = e.Text; p.TextHeight = h;
                p.X1 = px; p.Y1 = py;
                p.MinX = px; p.MinY = py - (e.Type == "MTEXT" ? h : 0.0);
                p.MaxX = px + estW; p.MaxY = py + h;
                if (space == "MODEL" && h > 0) textHeights.Add(h);
                PushPrim(snap, p, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
            }
            else if (e.Type == "DIMENSION")
            {
                double txp, typ, a1x, a1y, a2x, a2y;
                Xform(e.X1, e.Y1, m00, m01, tx, m10, m11, ty, out txp, out typ);
                Xform(e.X2, e.Y2, m00, m01, tx, m10, m11, ty, out a1x, out a1y);
                Xform(e.X3, e.Y3, m00, m01, tx, m10, m11, ty, out a2x, out a2y);
                double meas = e.DimMeas;
                if (meas <= 0.0)
                {
                    double ddx = a2x - a1x;
                    double ddy = a2y - a1y;
                    meas = Math.Sqrt(ddx * ddx + ddy * ddy);
                }
                string disp = string.IsNullOrEmpty(e.Text)
                    ? Math.Round(meas, 2).ToString("G15", CultureInfo.InvariantCulture)
                    : DiffEngine.NormalizeText(e.Text.Replace("<>", Math.Round(meas, 2).ToString("G15", CultureInfo.InvariantCulture)));
                CadPrimitive p = new CadPrimitive();
                p.Id = nextId++; p.Space = space; p.Kind = "DIM";
                p.Layer = effLayer; p.ColorIndex = effColor; p.Linetype = effLt;
                p.GroupId = curGroup; p.BlockName = blockName;
                p.Text = disp; p.RawText = e.Text; p.DimMeasurement = meas;
                p.X1 = a1x; p.Y1 = a1y; p.X2 = a2x; p.Y2 = a2y;
                p.MinX = Math.Min(txp, Math.Min(a1x, a2x));
                p.MinY = Math.Min(typ, Math.Min(a1y, a2y));
                p.MaxX = Math.Max(txp, Math.Max(a1x, a2x));
                p.MaxY = Math.Max(typ, Math.Max(a1y, a2y));
                PushPrim(snap, p, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
            }
            else if (e.Type == "POINT")
            {
                double px, py;
                Xform(e.X, e.Y, m00, m01, tx, m10, m11, ty, out px, out py);
                CadPrimitive p = new CadPrimitive();
                p.Id = nextId++; p.Space = space; p.Kind = "POINT";
                p.Layer = effLayer; p.ColorIndex = effColor; p.Linetype = effLt;
                p.GroupId = curGroup; p.BlockName = blockName;
                p.X1 = p.X2 = p.MinX = p.MaxX = px;
                p.Y1 = p.Y2 = p.MinY = p.MaxY = py;
                PushPrim(snap, p, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
            }
        }

        private static void PushLine(
            DrawingSnapshot snap, string space, string layer, int color, string lt, string groupId, string blockName,
            double x1, double y1, double x2, double y2, ref int nextId,
            ref double gMinX, ref double gMinY, ref double gMaxX, ref double gMaxY)
        {
            if (x1 > x2 || (Math.Abs(x1 - x2) < 1e-9 && y1 > y2))
            {
                double tx = x1; x1 = x2; x2 = tx;
                double ty = y1; y1 = y2; y2 = ty;
            }
            CadPrimitive p = new CadPrimitive();
            p.Id = nextId++; p.Space = space; p.Kind = "LINE";
            p.Layer = layer; p.ColorIndex = color; p.Linetype = lt;
            p.GroupId = groupId; p.BlockName = blockName;
            p.X1 = x1; p.Y1 = y1; p.X2 = x2; p.Y2 = y2;
            p.MinX = Math.Min(x1, x2); p.MinY = Math.Min(y1, y2);
            p.MaxX = Math.Max(x1, x2); p.MaxY = Math.Max(y1, y2);
            PushPrim(snap, p, ref gMinX, ref gMinY, ref gMaxX, ref gMaxY);
        }

        private static void PushPrim(DrawingSnapshot snap, CadPrimitive p, ref double gMinX, ref double gMinY, ref double gMaxX, ref double gMaxY)
        {
            snap.Primitives.Add(p);
            if (p.Space == "MODEL")
            {
                if (p.MinX < gMinX) gMinX = p.MinX;
                if (p.MinY < gMinY) gMinY = p.MinY;
                if (p.MaxX > gMaxX) gMaxX = p.MaxX;
                if (p.MaxY > gMaxY) gMaxY = p.MaxY;
            }
        }

        private static void Xform(double x, double y, double m00, double m01, double tx, double m10, double m11, double ty, out double ox, out double oy)
        {
            ox = m00 * x + m01 * y + tx;
            oy = m10 * x + m11 * y + ty;
        }

        private static double ComputeMedianTextHeight(List<double> heights, double diag)
        {
            List<double> valid = new List<double>();
            double minH = Math.Max(0.1, diag * 1e-4);
            double maxH = diag > 10 ? diag * 0.06 : 500.0;
            for (int i = 0; i < heights.Count; i++)
            {
                if (heights[i] >= minH && heights[i] <= maxH) valid.Add(heights[i]);
            }
            if (valid.Count == 0) return 0.0;
            valid.Sort();
            return valid[valid.Count / 2];
        }

        public static void WriteAnnotatedDxf(string srcDxfPath, string outDxfPath, DiffResult result, DiffOptions options)
        {
            Encoding enc;
            List<DxfPair> pairs = ReadPairs(srcDxfPath, out enc);

            long maxHandle = 0x1000;
            bool hasLayer = false;
            bool hasStyle = false;
            for (int i = 0; i < pairs.Count; i++)
            {
                if (pairs[i].Code == 5)
                {
                    long h;
                    if (long.TryParse(pairs[i].Value.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h))
                    {
                        if (h > maxHandle) maxHandle = h;
                    }
                }
            }
            long nextHandle = maxHandle + 16;

            // Check existing layer / style
            string curTbl = "";
            for (int i = 0; i < pairs.Count; i++)
            {
                if (pairs[i].Code == 0 && pairs[i].Value.Trim() == "TABLE" && i + 1 < pairs.Count && pairs[i + 1].Code == 2)
                    curTbl = pairs[i + 1].Value.Trim().ToUpperInvariant();
                else if (pairs[i].Code == 0 && pairs[i].Value.Trim() == "ENDTAB")
                    curTbl = "";
                else if (curTbl == "LAYER" && pairs[i].Code == 2 && string.Equals(pairs[i].Value.Trim(), options.LayerName, StringComparison.OrdinalIgnoreCase))
                    hasLayer = true;
                else if (curTbl == "STYLE" && pairs[i].Code == 2 && string.Equals(pairs[i].Value.Trim(), "REV_DIFF_STYLE", StringComparison.OrdinalIgnoreCase))
                    hasStyle = true;
            }

            StringBuilder sb = new StringBuilder(1024 * 64);
            string section = "";
            string tableName = "";
            bool injectedEntities = false;

            for (int i = 0; i < pairs.Count; i++)
            {
                int code = pairs[i].Code;
                string val = pairs[i].Value;
                string tval = val.Trim();

                if (code == 0 && tval == "SECTION" && i + 1 < pairs.Count && pairs[i + 1].Code == 2)
                {
                    section = pairs[i + 1].Value.Trim().ToUpperInvariant();
                }
                else if (section == "TABLES" && code == 0 && tval == "TABLE" && i + 1 < pairs.Count && pairs[i + 1].Code == 2)
                {
                    tableName = pairs[i + 1].Value.Trim().ToUpperInvariant();
                }
                else if (section == "TABLES" && code == 0 && tval == "ENDTAB")
                {
                    if (tableName == "LAYER" && !hasLayer)
                    {
                        AppendDxfLayer(sb, ref nextHandle, options.LayerName, options.LayerColor);
                        hasLayer = true;
                    }
                    else if (tableName == "STYLE" && !hasStyle)
                    {
                        AppendDxfStyle(sb, ref nextHandle, "REV_DIFF_STYLE", options.FontName);
                        hasStyle = true;
                    }
                    tableName = "";
                }
                else if (section == "ENTITIES" && code == 0 && tval == "ENDSEC" && !injectedEntities)
                {
                    AppendDiffEntitiesDxf(sb, ref nextHandle, result, options);
                    injectedEntities = true;
                    section = "";
                }

                // Update $HANDSEED safely
                if (section == "HEADER" && code == 9 && tval == "$HANDSEED" && i + 1 < pairs.Count && pairs[i + 1].Code == 5)
                {
                    sb.AppendLine("  9");
                    sb.AppendLine("$HANDSEED");
                    sb.AppendLine("  5");
                    sb.AppendLine((nextHandle + 100000).ToString("X", CultureInfo.InvariantCulture));
                    i++;
                    continue;
                }

                sb.AppendLine(code.ToString(CultureInfo.InvariantCulture).PadLeft(3, ' '));
                sb.AppendLine(val);
            }

            string outDir = Path.GetDirectoryName(outDxfPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
            File.WriteAllText(outDxfPath, sb.ToString(), enc);
        }

        private static void AppendDxfLayer(StringBuilder sb, ref long handle, string name, int color)
        {
            AppendPair(sb, 0, "LAYER");
            AppendPair(sb, 5, (handle++).ToString("X", CultureInfo.InvariantCulture));
            AppendPair(sb, 100, "AcDbSymbolTableRecord");
            AppendPair(sb, 100, "AcDbLayerTableRecord");
            AppendPair(sb, 2, name);
            AppendPair(sb, 70, "0");
            AppendPair(sb, 62, color.ToString(CultureInfo.InvariantCulture));
            AppendPair(sb, 6, "Continuous");
            AppendPair(sb, 370, "35");
        }

        private static void AppendDxfStyle(StringBuilder sb, ref long handle, string name, string fontName)
        {
            AppendPair(sb, 0, "STYLE");
            AppendPair(sb, 5, (handle++).ToString("X", CultureInfo.InvariantCulture));
            AppendPair(sb, 100, "AcDbSymbolTableRecord");
            AppendPair(sb, 100, "AcDbTextStyleTableRecord");
            AppendPair(sb, 2, name);
            AppendPair(sb, 70, "0");
            AppendPair(sb, 40, "0.0");
            AppendPair(sb, 41, "1.0");
            AppendPair(sb, 50, "0.0");
            AppendPair(sb, 71, "0");
            AppendPair(sb, 42, "2.5");
            AppendPair(sb, 3, fontName);
            AppendPair(sb, 4, "");
        }

        private static void AppendDiffEntitiesDxf(StringBuilder sb, ref long handle, DiffResult result, DiffOptions options)
        {
            double h = result.ResolvedTextHeight;
            double cloudWidth = h * 0.06;

            for (int i = 0; i < result.Clusters.Count; i++)
            {
                DiffCluster c = result.Clusters[i];
                List<CloudVertex> verts = CloudGeometry.BuildCloudVertices(
                    c.CloudMinX, c.CloudMinY, c.CloudMaxX, c.CloudMaxY, h);

                AppendPair(sb, 0, "LWPOLYLINE");
                AppendPair(sb, 5, (handle++).ToString("X", CultureInfo.InvariantCulture));
                AppendPair(sb, 100, "AcDbEntity");
                AppendPair(sb, 8, options.LayerName);
                AppendPair(sb, 100, "AcDbPolyline");
                AppendPair(sb, 90, verts.Count.ToString(CultureInfo.InvariantCulture));
                AppendPair(sb, 70, "1");
                AppendPair(sb, 43, cloudWidth.ToString("R", CultureInfo.InvariantCulture));
                for (int v = 0; v < verts.Count; v++)
                {
                    AppendPair(sb, 10, verts[v].X.ToString("R", CultureInfo.InvariantCulture));
                    AppendPair(sb, 20, verts[v].Y.ToString("R", CultureInfo.InvariantCulture));
                    AppendPair(sb, 42, verts[v].Bulge.ToString("R", CultureInfo.InvariantCulture));
                }

                // MTEXT label
                double width = Math.Max(h * 28.0, c.CloudMaxX - c.CloudMinX);
                AppendDxfMText(sb, ref handle, options.LayerName, "REV_DIFF_STYLE",
                    c.CloudMinX, c.CloudMaxY + h * 1.15, h, width, 7, c.LabelText);
            }

            if (options.DrawSummaryTable && result.Clusters.Count > 0)
            {
                double rowH = h * 2.2;
                double col1 = h * 6.0;
                double col2 = h * 8.0;
                double col3 = h * 42.0;
                double totalW = col1 + col2 + col3;
                double startX = (result.NewSnapshot.MaxX > result.NewSnapshot.MinX ? result.NewSnapshot.MaxX : 100.0) + h * 5.0;
                double startY = (result.NewSnapshot.MaxY > result.NewSnapshot.MinY ? result.NewSnapshot.MaxY : 100.0);
                int totalRows = result.Clusters.Count + 2;
                double totalH = totalRows * rowH;

                for (int r = 0; r <= totalRows; r++)
                {
                    double y = startY - r * rowH;
                    AppendDxfLine(sb, ref handle, options.LayerName, startX, y, startX + totalW, y);
                }
                AppendDxfLine(sb, ref handle, options.LayerName, startX, startY, startX, startY - totalH);
                AppendDxfLine(sb, ref handle, options.LayerName, startX + totalW, startY, startX + totalW, startY - totalH);
                AppendDxfLine(sb, ref handle, options.LayerName, startX + col1, startY - rowH, startX + col1, startY - totalH);
                AppendDxfLine(sb, ref handle, options.LayerName, startX + col1 + col2, startY - rowH, startX + col1 + col2, startY - totalH);

                AppendDxfMText(sb, ref handle, options.LayerName, "REV_DIFF_STYLE",
                    startX + h * 0.6, startY - 0.5 * rowH, h * 1.1, totalW - h, 4,
                    string.Format("CAD 图纸变更核对汇总 (共 {0} 处)", result.Clusters.Count));
                AppendDxfMText(sb, ref handle, options.LayerName, "REV_DIFF_STYLE",
                    startX + h * 0.6, startY - 1.5 * rowH, h * 0.9, col1, 4, "序号");
                AppendDxfMText(sb, ref handle, options.LayerName, "REV_DIFF_STYLE",
                    startX + col1 + h * 0.6, startY - 1.5 * rowH, h * 0.9, col2, 4, "类型");
                AppendDxfMText(sb, ref handle, options.LayerName, "REV_DIFF_STYLE",
                    startX + col1 + col2 + h * 0.6, startY - 1.5 * rowH, h * 0.9, col3, 4, "变更内容与位置");

                for (int i = 0; i < result.Clusters.Count; i++)
                {
                    DiffCluster c = result.Clusters[i];
                    double cy = startY - (i + 2.5) * rowH;
                    string kindCn = c.DominantKind == DiffKind.Added ? "新增" : (c.DominantKind == DiffKind.Deleted ? "删除" : "修改");
                    AppendDxfMText(sb, ref handle, options.LayerName, "REV_DIFF_STYLE",
                        startX + h * 0.6, cy, h * 0.85, col1, 4, "#" + c.Index);
                    AppendDxfMText(sb, ref handle, options.LayerName, "REV_DIFF_STYLE",
                        startX + col1 + h * 0.6, cy, h * 0.85, col2, 4, kindCn);
                    AppendDxfMText(sb, ref handle, options.LayerName, "REV_DIFF_STYLE",
                        startX + col1 + col2 + h * 0.6, cy, h * 0.85, col3 - h, 4,
                        string.Format(CultureInfo.InvariantCulture, "{0} ({1:F0},{2:F0})", c.DetailSummary, c.Cx, c.Cy));
                }
            }
        }

        private static void AppendDxfLine(StringBuilder sb, ref long handle, string layer, double x1, double y1, double x2, double y2)
        {
            AppendPair(sb, 0, "LINE");
            AppendPair(sb, 5, (handle++).ToString("X", CultureInfo.InvariantCulture));
            AppendPair(sb, 100, "AcDbEntity");
            AppendPair(sb, 8, layer);
            AppendPair(sb, 100, "AcDbLine");
            AppendPair(sb, 10, x1.ToString("R", CultureInfo.InvariantCulture));
            AppendPair(sb, 20, y1.ToString("R", CultureInfo.InvariantCulture));
            AppendPair(sb, 11, x2.ToString("R", CultureInfo.InvariantCulture));
            AppendPair(sb, 21, y2.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void AppendDxfMText(
            StringBuilder sb, ref long handle, string layer, string styleName,
            double x, double y, double height, double width, int attach, string text)
        {
            AppendPair(sb, 0, "MTEXT");
            AppendPair(sb, 5, (handle++).ToString("X", CultureInfo.InvariantCulture));
            AppendPair(sb, 100, "AcDbEntity");
            AppendPair(sb, 8, layer);
            AppendPair(sb, 100, "AcDbMText");
            AppendPair(sb, 10, x.ToString("R", CultureInfo.InvariantCulture));
            AppendPair(sb, 20, y.ToString("R", CultureInfo.InvariantCulture));
            AppendPair(sb, 40, height.ToString("R", CultureInfo.InvariantCulture));
            AppendPair(sb, 41, width.ToString("R", CultureInfo.InvariantCulture));
            AppendPair(sb, 71, attach.ToString(CultureInfo.InvariantCulture));
            AppendPair(sb, 72, "5");
            AppendPair(sb, 7, styleName);
            AppendPair(sb, 1, text.Replace("\n", "\\P"));
            AppendPair(sb, 90, "3");
            AppendPair(sb, 45, "1.15");
        }

        private static void AppendPair(StringBuilder sb, int code, string val)
        {
            sb.AppendLine(code.ToString(CultureInfo.InvariantCulture).PadLeft(3, ' '));
            sb.AppendLine(val);
        }

        private static int ParseI(string s, int defVal)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : defVal;
        }

        private static double ParseD(string s)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0.0;
        }
    }
}
