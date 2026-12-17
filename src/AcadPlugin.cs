using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

[assembly: CommandClass(typeof(CadDiffTool.AcadDiffCommands))]

namespace CadDiffTool
{
    public class AcadDiffCommands
    {
        [CommandMethod("CADDIFF_PING")]
        public void Ping()
        {
            string pingFile = Environment.GetEnvironmentVariable("CADDIFF_PING_OUT");
            if (!string.IsNullOrEmpty(pingFile))
            {
                File.WriteAllText(pingFile, "OK");
            }
        }

        [CommandMethod("CADDIFF_EXTRACT")]
        public void ExtractCommand()
        {
            string statusFile = Environment.GetEnvironmentVariable("CADDIFF_STATUS_OUT");
            try
            {
                bool includeHidden = Environment.GetEnvironmentVariable("CADDIFF_INCLUDE_HIDDEN") == "1";
                bool includeLayouts = Environment.GetEnvironmentVariable("CADDIFF_INCLUDE_LAYOUTS") == "1";

                string oldDwg = Environment.GetEnvironmentVariable("CADDIFF_OLD_DWG");
                string oldOut = Environment.GetEnvironmentVariable("CADDIFF_OLD_OUT");
                string newDwg = Environment.GetEnvironmentVariable("CADDIFF_NEW_DWG");
                string newOut = Environment.GetEnvironmentVariable("CADDIFF_NEW_OUT");

                if (!string.IsNullOrEmpty(oldDwg) && !string.IsNullOrEmpty(oldOut))
                {
                    DrawingSnapshot s1 = ExtractDwg(oldDwg, includeHidden, includeLayouts);
                    SnapshotCodec.WriteSnapshot(oldOut, s1);
                }
                if (!string.IsNullOrEmpty(newDwg) && !string.IsNullOrEmpty(newOut))
                {
                    DrawingSnapshot s2 = ExtractDwg(newDwg, includeHidden, includeLayouts);
                    SnapshotCodec.WriteSnapshot(newOut, s2);
                }

                if (!string.IsNullOrEmpty(statusFile))
                {
                    File.WriteAllText(statusFile, "OK");
                }
            }
            catch (System.Exception ex)
            {
                if (!string.IsNullOrEmpty(statusFile))
                {
                    File.WriteAllText(statusFile, "ERR:" + ex.ToString());
                }
            }
        }

        [CommandMethod("CADDIFF_MARKUP")]
        public void MarkupCommand()
        {
            string statusFile = Environment.GetEnvironmentVariable("CADDIFF_STATUS_OUT");
            try
            {
                string newDwg = Environment.GetEnvironmentVariable("CADDIFF_NEW_DWG");
                string planPath = Environment.GetEnvironmentVariable("CADDIFF_MARKUP_PLAN");
                string outDwg = Environment.GetEnvironmentVariable("CADDIFF_OUT_DWG");

                ApplyMarkupToDwg(newDwg, planPath, outDwg);

                if (!string.IsNullOrEmpty(statusFile))
                {
                    File.WriteAllText(statusFile, "OK");
                }
            }
            catch (System.Exception ex)
            {
                if (!string.IsNullOrEmpty(statusFile))
                {
                    File.WriteAllText(statusFile, "ERR:" + ex.ToString());
                }
            }
        }

        private class LayerInfo
        {
            public string Name;
            public bool IsVisible;
            public int ColorIndex;
            public string Linetype;
        }

        private class ExtractContext
        {
            public Database Db;
            public Transaction Tr;
            public Dictionary<string, LayerInfo> Layers = new Dictionary<string, LayerInfo>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<ObjectId, string> Linetypes = new Dictionary<ObjectId, string>();
            public List<double> TextHeights = new List<double>();
            public DrawingSnapshot Snapshot = new DrawingSnapshot();
            public bool IncludeHidden;
            public int NextId = 1;
            public double GlobalMinX = double.MaxValue;
            public double GlobalMinY = double.MaxValue;
            public double GlobalMaxX = double.MinValue;
            public double GlobalMaxY = double.MinValue;
        }

        private static DrawingSnapshot ExtractDwg(string dwgPath, bool includeHidden, bool includeLayouts)
        {
            ExtractContext ctx = new ExtractContext();
            ctx.IncludeHidden = includeHidden;
            ctx.Snapshot.SourcePath = dwgPath;
            ctx.Snapshot.EngineName = "AutoCAD2024_RealDWG";

            using (Database db = new Database(false, true))
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                HostApplicationServices.WorkingDatabase = db;
                try
                {
                    if (string.Equals(Path.GetExtension(dwgPath), ".dxf", StringComparison.OrdinalIgnoreCase))
                    {
                        db.DxfIn(dwgPath, null);
                    }
                    else
                    {
                        db.ReadDwgFile(dwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");
                        db.CloseInput(true);
                    }
                    ctx.Db = db;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    ctx.Tr = tr;

                    LinetypeTable ltTable = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                    foreach (ObjectId id in ltTable)
                    {
                        LinetypeTableRecord ltr = tr.GetObject(id, OpenMode.ForRead) as LinetypeTableRecord;
                        if (ltr != null) ctx.Linetypes[id] = ltr.Name;
                    }

                    LayerTable layerTable = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                    foreach (ObjectId id in layerTable)
                    {
                        LayerTableRecord lr = tr.GetObject(id, OpenMode.ForRead) as LayerTableRecord;
                        if (lr == null) continue;
                        LayerInfo li = new LayerInfo();
                        li.Name = lr.Name;
                        li.IsVisible = !lr.IsOff && !lr.IsFrozen;
                        li.ColorIndex = lr.Color != null ? lr.Color.ColorIndex : 7;
                        string ltName;
                        li.Linetype = ctx.Linetypes.TryGetValue(lr.LinetypeObjectId, out ltName) ? ltName : "Continuous";
                        ctx.Layers[lr.Name] = li;
                    }

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    TraverseBlock(ctx, ms, "MODEL", Matrix3d.Identity, "0", 7, "Continuous", "", "", 0, new HashSet<ObjectId>());

                    if (includeLayouts)
                    {
                        DBDictionary layoutDict = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                        foreach (DBDictionaryEntry entry in layoutDict)
                        {
                            Layout layout = tr.GetObject(entry.Value, OpenMode.ForRead) as Layout;
                            if (layout == null || layout.ModelType) continue;
                            BlockTableRecord ps = tr.GetObject(layout.BlockTableRecordId, OpenMode.ForRead) as BlockTableRecord;
                            if (ps != null)
                            {
                                TraverseBlock(ctx, ps, layout.LayoutName, Matrix3d.Identity, "0", 7, "Continuous", "", "", 0, new HashSet<ObjectId>());
                            }
                        }
                    }

                    tr.Commit();
                }
                }
                finally
                {
                    HostApplicationServices.WorkingDatabase = prevDb;
                }
            }

            if (ctx.GlobalMinX <= ctx.GlobalMaxX)
            {
                ctx.Snapshot.MinX = ctx.GlobalMinX;
                ctx.Snapshot.MinY = ctx.GlobalMinY;
                ctx.Snapshot.MaxX = ctx.GlobalMaxX;
                ctx.Snapshot.MaxY = ctx.GlobalMaxY;
            }

            ctx.Snapshot.MedianTextHeight = ComputeMedianTextHeight(ctx.TextHeights, ctx.Snapshot.Diag);
            return ctx.Snapshot;
        }

        private static void TraverseBlock(
            ExtractContext ctx,
            BlockTableRecord btr,
            string space,
            Matrix3d xform,
            string parentLayer,
            int parentColor,
            string parentLinetype,
            string groupId,
            string blockName,
            int depth,
            HashSet<ObjectId> stack)
        {
            if (btr == null || depth > 16) return;
            if (btr.IsFromExternalReference && !btr.IsResolved) return;
            if (!stack.Add(btr.ObjectId)) return;

            try
            {
                foreach (ObjectId entId in btr)
                {
                    Entity ent = ctx.Tr.GetObject(entId, OpenMode.ForRead) as Entity;
                    if (ent == null || ent.IsErased) continue;
                    if (depth == 0) ctx.Snapshot.RawEntityCount++;

                    string effLayer = ResolveLayer(ent.Layer, parentLayer, depth);
                    LayerInfo li;
                    if (ctx.Layers.TryGetValue(effLayer, out li) && !ctx.IncludeHidden && !li.IsVisible)
                    {
                        continue;
                    }
                    if (!ctx.IncludeHidden && !ent.Visible)
                    {
                        continue;
                    }

                    int effColor = ResolveColor(ent, li, parentColor);
                    string effLinetype = ResolveLinetype(ctx, ent, li, parentLinetype);
                    string curGroup = string.IsNullOrEmpty(groupId) ? ent.Handle.ToString() : groupId;

                    BlockReference bref = ent as BlockReference;
                    if (bref != null)
                    {
                        string bName = GetEffectiveBlockName(ctx.Tr, bref);
                        if (string.Equals(bName, "RM_SDB", StringComparison.OrdinalIgnoreCase)) continue;
                        // Extract attributes
                        if (bref.AttributeCollection != null)
                        {
                            foreach (ObjectId attId in bref.AttributeCollection)
                            {
                                AttributeReference att = ctx.Tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                                if (att == null || att.IsErased) continue;
                                if (!ctx.IncludeHidden && (att.Invisible || !att.Visible)) continue;
                                string attLayer = ResolveLayer(att.Layer, effLayer, depth + 1);
                                LayerInfo ali;
                                if (ctx.Layers.TryGetValue(attLayer, out ali) && !ctx.IncludeHidden && !ali.IsVisible) continue;
                                int attColor = ResolveColor(att, ali, effColor);
                                string attLt = ResolveLinetype(ctx, att, ali, effLinetype);
                                ExtractDbText(ctx, att, space, xform, attLayer, attColor, attLt, curGroup, bName);
                            }
                        }

                        BlockTableRecord childBtr = ctx.Tr.GetObject(bref.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                        if (childBtr != null)
                        {
                            Matrix3d childXform = xform * bref.BlockTransform;
                            TraverseBlock(ctx, childBtr, space, childXform, effLayer, effColor, effLinetype, curGroup, string.IsNullOrEmpty(blockName) ? bName : blockName, depth + 1, stack);
                        }
                        continue;
                    }

                    ExtractLeafEntity(ctx, ent, space, xform, effLayer, effColor, effLinetype, curGroup, blockName);
                }
            }
            finally
            {
                stack.Remove(btr.ObjectId);
            }
        }

        private static string GetEffectiveBlockName(Transaction tr, BlockReference bref)
        {
            try
            {
                ObjectId dynId = bref.DynamicBlockTableRecord;
                if (!dynId.IsNull)
                {
                    BlockTableRecord dynBtr = tr.GetObject(dynId, OpenMode.ForRead) as BlockTableRecord;
                    if (dynBtr != null) return dynBtr.Name;
                }
            }
            catch { }
            return bref.Name ?? "";
        }

        private static string ResolveLayer(string entLayer, string parentLayer, int depth)
        {
            if (depth > 0 && string.Equals(entLayer, "0", StringComparison.OrdinalIgnoreCase))
            {
                return string.IsNullOrEmpty(parentLayer) ? "0" : parentLayer;
            }
            return string.IsNullOrEmpty(entLayer) ? "0" : entLayer;
        }

        private static int ResolveColor(Entity ent, LayerInfo li, int parentColor)
        {
            int ci = ent.ColorIndex;
            if (ci == 256) return li != null ? li.ColorIndex : 7; // ByLayer
            if (ci == 0) return parentColor;                      // ByBlock
            return ci;
        }

        private static string ResolveLinetype(ExtractContext ctx, Entity ent, LayerInfo li, string parentLt)
        {
            string lt = ent.Linetype ?? "ByLayer";
            if (string.Equals(lt, "ByLayer", StringComparison.OrdinalIgnoreCase))
            {
                return li != null ? li.Linetype : "Continuous";
            }
            if (string.Equals(lt, "ByBlock", StringComparison.OrdinalIgnoreCase))
            {
                return string.IsNullOrEmpty(parentLt) ? "Continuous" : parentLt;
            }
            return lt;
        }

        private static void ExtractLeafEntity(
            ExtractContext ctx,
            Entity ent,
            string space,
            Matrix3d xform,
            string layer,
            int color,
            string linetype,
            string groupId,
            string blockName)
        {
            if (ent is Line)
            {
                Line ln = (Line)ent;
                Point3d p1 = ln.StartPoint.TransformBy(xform);
                Point3d p2 = ln.EndPoint.TransformBy(xform);
                AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, p1.X, p1.Y, p2.X, p2.Y);
            }
            else if (ent is Polyline)
            {
                ExtractPolyline(ctx, (Polyline)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Polyline2d)
            {
                ExtractPolyline2d(ctx, (Polyline2d)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Polyline3d)
            {
                ExtractPolyline3d(ctx, (Polyline3d)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Circle)
            {
                ExtractCircle(ctx, (Circle)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Arc)
            {
                ExtractArc(ctx, (Arc)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Ellipse)
            {
                ExtractEllipse(ctx, (Ellipse)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Spline)
            {
                ExtractSpline(ctx, (Spline)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is DBText)
            {
                ExtractDbText(ctx, (DBText)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is MText)
            {
                ExtractMText(ctx, (MText)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Dimension)
            {
                ExtractDimension(ctx, (Dimension)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Table)
            {
                ExtractTable(ctx, (Table)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is MLeader)
            {
                ExtractMLeader(ctx, (MLeader)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Leader)
            {
                ExtractLeader(ctx, (Leader)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is Hatch)
            {
                ExtractHatch(ctx, (Hatch)ent, space, xform, layer, color, linetype, groupId, blockName);
            }
            else if (ent is DBPoint)
            {
                Point3d pt = ((DBPoint)ent).Position.TransformBy(xform);
                CadPrimitive p = BasePrim(ctx, space, "POINT", layer, color, linetype, groupId, blockName);
                p.X1 = p.X2 = pt.X;
                p.Y1 = p.Y2 = pt.Y;
                p.MinX = p.MaxX = pt.X;
                p.MinY = p.MaxY = pt.Y;
                AddPrimitive(ctx, p, space == "MODEL");
            }
            else if (ent is Solid)
            {
                Solid s = (Solid)ent;
                List<double> coords = new List<double>();
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                for (short idx = 0; idx < 4; idx++)
                {
                    Point3d pt = s.GetPointAt(idx).TransformBy(xform);
                    coords.Add(pt.X); coords.Add(pt.Y);
                    if (pt.X < minX) minX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
                CadPrimitive p = BasePrim(ctx, space, "SOLID", layer, color, linetype, groupId, blockName);
                p.MinX = minX; p.MinY = minY; p.MaxX = maxX; p.MaxY = maxY;
                p.SampleCoords = coords.ToArray();
                AddPrimitive(ctx, p, space == "MODEL");
            }
            else
            {
                ExtractGenericByExtents(ctx, ent, space, xform, layer, color, linetype, groupId, blockName);
            }
        }

        private static void AddLinePrimitive(
            ExtractContext ctx, string space, string layer, int color, string linetype, string groupId, string blockName,
            double x1, double y1, double x2, double y2)
        {
            // Canonicalize endpoint ordering
            if (x1 > x2 || (Math.Abs(x1 - x2) < 1e-9 && y1 > y2))
            {
                double tx = x1; x1 = x2; x2 = tx;
                double ty = y1; y1 = y2; y2 = ty;
            }
            CadPrimitive p = BasePrim(ctx, space, "LINE", layer, color, linetype, groupId, blockName);
            p.X1 = x1; p.Y1 = y1; p.X2 = x2; p.Y2 = y2;
            p.MinX = Math.Min(x1, x2); p.MinY = Math.Min(y1, y2);
            p.MaxX = Math.Max(x1, x2); p.MaxY = Math.Max(y1, y2);
            AddPrimitive(ctx, p, space == "MODEL");
        }

        private static void ExtractPolyline(
            ExtractContext ctx, Polyline pl, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            int n = pl.NumberOfVertices;
            if (n < 2) return;
            Matrix3d ecsToWcs = xform * Matrix3d.PlaneToWorld(pl.Normal);
            int segCount = pl.Closed ? n : n - 1;
            for (int i = 0; i < segCount; i++)
            {
                SegmentType st = pl.GetSegmentType(i);
                if (st == SegmentType.Line)
                {
                    LineSegment3d seg = pl.GetLineSegmentAt(i);
                    Point3d p1 = seg.StartPoint.TransformBy(xform);
                    Point3d p2 = seg.EndPoint.TransformBy(xform);
                    AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, p1.X, p1.Y, p2.X, p2.Y);
                }
                else if (st == SegmentType.Arc)
                {
                    CircularArc3d arc = pl.GetArcSegmentAt(i);
                    AddArc3d(ctx, arc, space, xform, layer, color, linetype, groupId, blockName);
                }
            }
        }

        private static void ExtractPolyline2d(
            ExtractContext ctx, Polyline2d pl, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            List<Vertex2d> verts = new List<Vertex2d>();
            foreach (ObjectId vid in pl)
            {
                Vertex2d v = ctx.Tr.GetObject(vid, OpenMode.ForRead) as Vertex2d;
                if (v != null && v.VertexType != Vertex2dType.SplineControlVertex) verts.Add(v);
            }
            if (verts.Count < 2) return;
            int count = pl.Closed ? verts.Count : verts.Count - 1;
            for (int i = 0; i < count; i++)
            {
                Vertex2d v1 = verts[i];
                Vertex2d v2 = verts[(i + 1) % verts.Count];
                Point3d p1 = pl.VertexPosition(v1).TransformBy(xform);
                Point3d p2 = pl.VertexPosition(v2).TransformBy(xform);
                if (Math.Abs(v1.Bulge) < 1e-6)
                {
                    AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, p1.X, p1.Y, p2.X, p2.Y);
                }
                else
                {
                    Point3d mp = MidArcPoint2d(v1.Position.X, v1.Position.Y, v2.Position.X, v2.Position.Y, v1.Bulge);
                    Point3d w1 = new Point3d(v1.Position.X, v1.Position.Y, pl.Elevation).TransformBy(Matrix3d.PlaneToWorld(pl.Normal)).TransformBy(xform);
                    Point3d wm = new Point3d(mp.X, mp.Y, pl.Elevation).TransformBy(Matrix3d.PlaneToWorld(pl.Normal)).TransformBy(xform);
                    Point3d w2 = new Point3d(v2.Position.X, v2.Position.Y, pl.Elevation).TransformBy(Matrix3d.PlaneToWorld(pl.Normal)).TransformBy(xform);
                    AddArcFrom3Points(ctx, w1, wm, w2, space, layer, color, linetype, groupId, blockName);
                }
            }
        }

        private static void ExtractPolyline3d(
            ExtractContext ctx, Polyline3d pl, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            List<Point3d> pts = new List<Point3d>();
            foreach (ObjectId vid in pl)
            {
                PolylineVertex3d v = ctx.Tr.GetObject(vid, OpenMode.ForRead) as PolylineVertex3d;
                if (v != null) pts.Add(v.Position.TransformBy(xform));
            }
            if (pts.Count < 2) return;
            int count = pl.Closed ? pts.Count : pts.Count - 1;
            for (int i = 0; i < count; i++)
            {
                Point3d p1 = pts[i];
                Point3d p2 = pts[(i + 1) % pts.Count];
                AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, p1.X, p1.Y, p2.X, p2.Y);
            }
        }

        private static void ExtractCircle(
            ExtractContext ctx, Circle c, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            double sx, sy;
            if (IsUniform2dScale(xform, out sx, out sy))
            {
                Point3d center = c.Center.TransformBy(xform);
                double r = c.Radius * sx;
                CadPrimitive p = BasePrim(ctx, space, "CIRCLE", layer, color, linetype, groupId, blockName);
                p.X1 = center.X; p.Y1 = center.Y; p.R1 = r;
                p.MinX = center.X - r; p.MinY = center.Y - r;
                p.MaxX = center.X + r; p.MaxY = center.Y + r;
                AddPrimitive(ctx, p, space == "MODEL");
            }
            else
            {
                // Non-uniform block scaling: sample 16 segments
                int segs = 16;
                Point3d prev = c.GetPointAtParameter(0).TransformBy(xform);
                for (int i = 1; i <= segs; i++)
                {
                    double ang = 2.0 * Math.PI * i / segs;
                    Point3d cur = c.GetPointAtParameter(ang).TransformBy(xform);
                    AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, prev.X, prev.Y, cur.X, cur.Y);
                    prev = cur;
                }
            }
        }

        private static void ExtractArc(
            ExtractContext ctx, Arc a, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            double sx, sy;
            if (IsUniform2dScale(xform, out sx, out sy))
            {
                double midParam = GetArcMidParam(a.StartAngle, a.EndAngle);
                Point3d pStart = a.StartPoint.TransformBy(xform);
                Point3d pMid = a.GetPointAtParameter(midParam).TransformBy(xform);
                Point3d pEnd = a.EndPoint.TransformBy(xform);
                AddArcFrom3Points(ctx, pStart, pMid, pEnd, space, layer, color, linetype, groupId, blockName);
            }
            else
            {
                int segs = 12;
                double span = a.EndAngle - a.StartAngle;
                if (span <= 0) span += 2.0 * Math.PI;
                Point3d prev = a.StartPoint.TransformBy(xform);
                for (int i = 1; i <= segs; i++)
                {
                    Point3d cur = a.GetPointAtParameter(a.StartAngle + span * i / segs).TransformBy(xform);
                    AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, prev.X, prev.Y, cur.X, cur.Y);
                    prev = cur;
                }
            }
        }

        private static void AddArc3d(
            ExtractContext ctx, CircularArc3d arc, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            double sx, sy;
            if (IsUniform2dScale(xform, out sx, out sy))
            {
                Point3d p1 = arc.StartPoint.TransformBy(xform);
                Point3d pm = arc.EvaluatePoint(0.5 * (arc.StartAngle + arc.EndAngle)).TransformBy(xform);
                Point3d p2 = arc.EndPoint.TransformBy(xform);
                AddArcFrom3Points(ctx, p1, pm, p2, space, layer, color, linetype, groupId, blockName);
            }
            else
            {
                int segs = 8;
                Point3d prev = arc.StartPoint.TransformBy(xform);
                for (int i = 1; i <= segs; i++)
                {
                    double t = arc.StartAngle + (arc.EndAngle - arc.StartAngle) * i / segs;
                    Point3d cur = arc.EvaluatePoint(t).TransformBy(xform);
                    AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, prev.X, prev.Y, cur.X, cur.Y);
                    prev = cur;
                }
            }
        }

        private static void AddArcFrom3Points(
            ExtractContext ctx, Point3d p1, Point3d pm, Point3d p2,
            string space, string layer, int color, string linetype, string groupId, string blockName)
        {
            try
            {
                CircularArc2d arc2d = new CircularArc2d(
                    new Point2d(p1.X, p1.Y),
                    new Point2d(pm.X, pm.Y),
                    new Point2d(p2.X, p2.Y));
                Point2d c = arc2d.Center;
                double r = arc2d.Radius;
                double aStart = Math.Atan2(p1.Y - c.Y, p1.X - c.X);
                double aEnd = Math.Atan2(p2.Y - c.Y, p2.X - c.X);
                if (arc2d.IsClockWise)
                {
                    double tmp = aStart; aStart = aEnd; aEnd = tmp;
                }
                aStart = DiffEngine.NormalizeAngle(aStart);
                aEnd = DiffEngine.NormalizeAngle(aEnd);

                CadPrimitive p = BasePrim(ctx, space, "ARC", layer, color, linetype, groupId, blockName);
                p.X1 = c.X; p.Y1 = c.Y; p.R1 = r; p.A1 = aStart; p.A2 = aEnd;
                double minX = Math.Min(p1.X, p2.X);
                double maxX = Math.Max(p1.X, p2.X);
                double minY = Math.Min(p1.Y, p2.Y);
                double maxY = Math.Max(p1.Y, p2.Y);
                double[] quads = new double[] { 0.0, Math.PI * 0.5, Math.PI, Math.PI * 1.5 };
                for (int q = 0; q < quads.Length; q++)
                {
                    if (AngleInArc(quads[q], aStart, aEnd))
                    {
                        double qx = c.X + r * Math.Cos(quads[q]);
                        double qy = c.Y + r * Math.Sin(quads[q]);
                        if (qx < minX) minX = qx;
                        if (qx > maxX) maxX = qx;
                        if (qy < minY) minY = qy;
                        if (qy > maxY) maxY = qy;
                    }
                }
                p.MinX = minX; p.MinY = minY; p.MaxX = maxX; p.MaxY = maxY;
                AddPrimitive(ctx, p, space == "MODEL");
            }
            catch
            {
                AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, p1.X, p1.Y, p2.X, p2.Y);
            }
        }

        private static bool AngleInArc(double angle, double start, double end)
        {
            double a = DiffEngine.NormalizeAngle(angle);
            double s = DiffEngine.NormalizeAngle(start);
            double e = DiffEngine.NormalizeAngle(end);
            if (s <= e) return a >= s && a <= e;
            return a >= s || a <= e;
        }

        private static void ExtractEllipse(
            ExtractContext ctx, Ellipse el, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            Point3d center = el.Center.TransformBy(xform);
            Vector3d major = el.MajorAxis.TransformBy(xform);
            CadPrimitive p = BasePrim(ctx, space, "ELLIPSE", layer, color, linetype, groupId, blockName);
            p.X1 = center.X; p.Y1 = center.Y;
            p.X2 = major.X; p.Y2 = major.Y;
            p.R1 = el.RadiusRatio;
            p.A1 = el.StartParam; p.A2 = el.EndParam;
            ApplyExtents(el, xform, p);
            AddPrimitive(ctx, p, space == "MODEL");
        }

        private static void ExtractSpline(
            ExtractContext ctx, Spline sp, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            int samples = 12;
            double[] coords = new double[(samples + 1) * 2];
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            try
            {
                double t0 = sp.StartParam;
                double t1 = sp.EndParam;
                for (int i = 0; i <= samples; i++)
                {
                    double t = t0 + (t1 - t0) * i / samples;
                    Point3d pt = sp.GetPointAtParameter(t).TransformBy(xform);
                    coords[i * 2] = pt.X;
                    coords[i * 2 + 1] = pt.Y;
                    if (pt.X < minX) minX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
            }
            catch
            {
                ExtractGenericByExtents(ctx, sp, space, xform, layer, color, linetype, groupId, blockName);
                return;
            }
            CadPrimitive p = BasePrim(ctx, space, "SPLINE", layer, color, linetype, groupId, blockName);
            p.MinX = minX; p.MinY = minY; p.MaxX = maxX; p.MaxY = maxY;
            p.SampleCoords = coords;
            AddPrimitive(ctx, p, space == "MODEL");
        }

        private static void ExtractDbText(
            ExtractContext ctx, DBText txt, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            string norm = DiffEngine.NormalizeText(txt.TextString);
            if (string.IsNullOrEmpty(norm)) return;

            Point3d anchor = txt.Justify == AttachmentPoint.BaseLeft ? txt.Position : txt.AlignmentPoint;
            if (anchor.DistanceTo(Point3d.Origin) < 1e-6 && txt.Position.DistanceTo(Point3d.Origin) > 1e-6)
            {
                anchor = txt.Position;
            }
            Point3d wPos = anchor.TransformBy(xform);
            double sx, sy;
            IsUniform2dScale(xform, out sx, out sy);
            double h = txt.Height * Math.Max(1e-3, sy);

            CadPrimitive p = BasePrim(ctx, space, "TEXT", layer, color, linetype, groupId, blockName);
            p.Text = norm;
            p.RawText = txt.TextString ?? "";
            p.TextHeight = h;
            p.X1 = wPos.X; p.Y1 = wPos.Y;
            if (!TryApplyExtents(txt, xform, p))
            {
                double estW = Math.Max(h, norm.Length * h * 0.7);
                p.MinX = wPos.X; p.MinY = wPos.Y;
                p.MaxX = wPos.X + estW; p.MaxY = wPos.Y + h;
            }
            if (space == "MODEL" && h > 0) ctx.TextHeights.Add(h);
            AddPrimitive(ctx, p, space == "MODEL");
        }

        private static void ExtractMText(
            ExtractContext ctx, MText mt, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            string raw = !string.IsNullOrEmpty(mt.Text) ? mt.Text : mt.Contents;
            string norm = DiffEngine.NormalizeText(raw);
            if (string.IsNullOrEmpty(norm)) return;

            Point3d wPos = mt.Location.TransformBy(xform);
            double sx, sy;
            IsUniform2dScale(xform, out sx, out sy);
            double h = mt.TextHeight * Math.Max(1e-3, sy);

            CadPrimitive p = BasePrim(ctx, space, "TEXT", layer, color, linetype, groupId, blockName);
            p.Text = norm;
            p.RawText = mt.Contents ?? "";
            p.TextHeight = h;
            p.X1 = wPos.X; p.Y1 = wPos.Y;
            if (!TryApplyExtents(mt, xform, p))
            {
                double estW = Math.Max(h, mt.ActualWidth > 0 ? mt.ActualWidth : norm.Length * h * 0.7);
                p.MinX = wPos.X; p.MinY = wPos.Y - h;
                p.MaxX = wPos.X + estW; p.MaxY = wPos.Y + h;
            }
            if (space == "MODEL" && h > 0) ctx.TextHeights.Add(h);
            AddPrimitive(ctx, p, space == "MODEL");
        }

        private static void ExtractDimension(
            ExtractContext ctx, Dimension dim, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            double meas = 0.0;
            try { meas = dim.Measurement; } catch { }

            Point3d tpos = dim.TextPosition.TransformBy(xform);
            Point3d a1 = tpos;
            Point3d a2 = tpos;
            if (dim is RotatedDimension)
            {
                RotatedDimension rd = (RotatedDimension)dim;
                a1 = rd.XLine1Point.TransformBy(xform);
                a2 = rd.XLine2Point.TransformBy(xform);
                if (Math.Abs(meas) < 1e-9) meas = rd.XLine1Point.DistanceTo(rd.XLine2Point);
            }
            else if (dim is AlignedDimension)
            {
                AlignedDimension ad = (AlignedDimension)dim;
                a1 = ad.XLine1Point.TransformBy(xform);
                a2 = ad.XLine2Point.TransformBy(xform);
                if (Math.Abs(meas) < 1e-9) meas = ad.XLine1Point.DistanceTo(ad.XLine2Point);
            }
            else if (dim is RadialDimension)
            {
                RadialDimension radd = (RadialDimension)dim;
                a1 = radd.Center.TransformBy(xform);
                a2 = radd.ChordPoint.TransformBy(xform);
                if (Math.Abs(meas) < 1e-9) meas = radd.Center.DistanceTo(radd.ChordPoint);
            }
            else if (dim is DiametricDimension)
            {
                DiametricDimension dd = (DiametricDimension)dim;
                a1 = dd.ChordPoint.TransformBy(xform);
                a2 = dd.FarChordPoint.TransformBy(xform);
                if (Math.Abs(meas) < 1e-9) meas = dd.ChordPoint.DistanceTo(dd.FarChordPoint);
            }

            string disp = "";
            try
            {
                string dt = dim.DimensionText ?? "";
                string measStr = Math.Round(meas, 2).ToString("G15", CultureInfo.InvariantCulture);
                if (string.IsNullOrEmpty(dt)) disp = measStr;
                else if (dt.Contains("<>")) disp = dt.Replace("<>", measStr);
                else disp = dt;
            }
            catch { }
            disp = DiffEngine.NormalizeText(disp);

            CadPrimitive p = BasePrim(ctx, space, "DIM", layer, color, linetype, groupId, blockName);
            p.Text = disp;
            p.RawText = dim.DimensionText ?? "";
            p.DimMeasurement = meas;
            p.TextHeight = dim.Dimtxt * dim.Dimscale;
            p.X1 = a1.X; p.Y1 = a1.Y;
            p.X2 = a2.X; p.Y2 = a2.Y;
            p.ExtraTag = dim.GetRXClass().Name;
            if (!TryApplyExtents(dim, xform, p))
            {
                p.MinX = Math.Min(tpos.X, Math.Min(a1.X, a2.X));
                p.MinY = Math.Min(tpos.Y, Math.Min(a1.Y, a2.Y));
                p.MaxX = Math.Max(tpos.X, Math.Max(a1.X, a2.X));
                p.MaxY = Math.Max(tpos.Y, Math.Max(a1.Y, a2.Y));
            }
            if (space == "MODEL" && p.TextHeight > 0) ctx.TextHeights.Add(p.TextHeight);
            AddPrimitive(ctx, p, space == "MODEL");
        }

        private static void ExtractTable(
            ExtractContext ctx, Table tbl, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            // Extract table grid outline + individual cell text positions
            ExtractGenericByExtents(ctx, tbl, space, xform, layer, color, linetype, groupId, blockName);
            int rows = tbl.Rows.Count;
            int cols = tbl.Columns.Count;
            Point3d origin = tbl.Position.TransformBy(xform);

            double yOff = 0.0;
            for (int r = 0; r < rows; r++)
            {
                double rh = tbl.Rows[r].Height;
                double xOff = 0.0;
                for (int c = 0; c < cols; c++)
                {
                    double cw = tbl.Columns[c].Width;
                    string txt = "";
                    try { txt = DiffEngine.NormalizeText(tbl.Cells[r, c].TextString); } catch { }
                    if (!string.IsNullOrEmpty(txt))
                    {
                        Point3d cellPos = new Point3d(tbl.Position.X + xOff + 0.5 * cw, tbl.Position.Y - yOff - 0.5 * rh, tbl.Position.Z).TransformBy(xform);
                        CadPrimitive p = BasePrim(ctx, space, "TEXT", layer, color, linetype, groupId, blockName);
                        p.Text = txt;
                        p.RawText = txt;
                        p.TextHeight = Math.Max(1.0, rh * 0.45);
                        p.X1 = cellPos.X; p.Y1 = cellPos.Y;
                        p.MinX = cellPos.X - 0.4 * cw; p.MinY = cellPos.Y - 0.4 * rh;
                        p.MaxX = cellPos.X + 0.4 * cw; p.MaxY = cellPos.Y + 0.4 * rh;
                        AddPrimitive(ctx, p, space == "MODEL");
                    }
                    xOff += cw;
                }
                yOff += rh;
            }
        }

        private static void ExtractMLeader(
            ExtractContext ctx, MLeader ml, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            if (ml.ContentType == ContentType.MTextContent && ml.MText != null)
            {
                ExtractMText(ctx, ml.MText, space, xform, layer, color, linetype, groupId, blockName);
            }
            for (int i = 0; i < ml.LeaderCount; i++)
            {
                try
                {
                    int lineIdx = 0;
                    for (int k = 0; k < ml.VerticesCount(lineIdx) - 1; k++)
                    {
                        Point3d p1 = ml.GetVertex(lineIdx, k).TransformBy(xform);
                        Point3d p2 = ml.GetVertex(lineIdx, k + 1).TransformBy(xform);
                        AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, p1.X, p1.Y, p2.X, p2.Y);
                    }
                }
                catch { }
            }
        }

        private static void ExtractLeader(
            ExtractContext ctx, Leader ld, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            for (int i = 0; i < ld.NumVertices - 1; i++)
            {
                Point3d p1 = ld.VertexAt(i).TransformBy(xform);
                Point3d p2 = ld.VertexAt(i + 1).TransformBy(xform);
                AddLinePrimitive(ctx, space, layer, color, linetype, groupId, blockName, p1.X, p1.Y, p2.X, p2.Y);
            }
        }

        private static void ExtractHatch(
            ExtractContext ctx, Hatch ht, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            CadPrimitive p = BasePrim(ctx, space, "HATCH", layer, color, linetype, groupId, blockName);
            p.ExtraTag = ht.PatternName ?? "";
            try { p.Area = ht.Area; } catch { p.Area = 0.0; }
            if (!TryApplyExtents(ht, xform, p))
            {
                return;
            }
            AddPrimitive(ctx, p, space == "MODEL");
        }

        private static void ExtractGenericByExtents(
            ExtractContext ctx, Entity ent, string space, Matrix3d xform,
            string layer, int color, string linetype, string groupId, string blockName)
        {
            CadPrimitive p = BasePrim(ctx, space, "PROXY", layer, color, linetype, groupId, blockName);
            p.ExtraTag = ent.GetRXClass().Name;
            if (!TryApplyExtents(ent, xform, p)) return;
            AddPrimitive(ctx, p, space == "MODEL");
        }

        private static bool TryApplyExtents(Entity ent, Matrix3d xform, CadPrimitive p)
        {
            try
            {
                Extents3d ext = ent.GeometricExtents;
                ext.TransformBy(xform);
                p.MinX = ext.MinPoint.X; p.MinY = ext.MinPoint.Y;
                p.MaxX = ext.MaxPoint.X; p.MaxY = ext.MaxPoint.Y;
                return p.MinX <= p.MaxX && p.MinY <= p.MaxY;
            }
            catch
            {
                return false;
            }
        }

        private static void ApplyExtents(Entity ent, Matrix3d xform, CadPrimitive p)
        {
            if (!TryApplyExtents(ent, xform, p))
            {
                p.MinX = p.X1; p.MinY = p.Y1;
                p.MaxX = p.X1; p.MaxY = p.Y1;
            }
        }

        private static CadPrimitive BasePrim(
            ExtractContext ctx, string space, string kind, string layer, int color, string linetype, string groupId, string blockName)
        {
            CadPrimitive p = new CadPrimitive();
            p.Id = ctx.NextId++;
            p.Space = space;
            p.Kind = kind;
            p.Layer = layer;
            p.ColorIndex = color;
            p.Linetype = linetype;
            p.GroupId = groupId;
            p.BlockName = blockName;
            return p;
        }

        private static void AddPrimitive(ExtractContext ctx, CadPrimitive p, bool updateGlobal)
        {
            ctx.Snapshot.Primitives.Add(p);
            if (updateGlobal && p.MinX <= p.MaxX && p.MinY <= p.MaxY)
            {
                if (p.MinX < ctx.GlobalMinX) ctx.GlobalMinX = p.MinX;
                if (p.MinY < ctx.GlobalMinY) ctx.GlobalMinY = p.MinY;
                if (p.MaxX > ctx.GlobalMaxX) ctx.GlobalMaxX = p.MaxX;
                if (p.MaxY > ctx.GlobalMaxY) ctx.GlobalMaxY = p.MaxY;
            }
        }

        private static bool IsUniform2dScale(Matrix3d m, out double sx, out double sy)
        {
            Vector3d vx = new Vector3d(m[0, 0], m[1, 0], 0.0);
            Vector3d vy = new Vector3d(m[0, 1], m[1, 1], 0.0);
            sx = vx.Length;
            sy = vy.Length;
            if (sx < 1e-9 || sy < 1e-9) return false;
            double dot = Math.Abs(vx.DotProduct(vy) / (sx * sy));
            return Math.Abs(sx - sy) <= Math.Max(sx, sy) * 1e-3 && dot < 1e-3;
        }

        private static double GetArcMidParam(double startAngle, double endAngle)
        {
            double s = DiffEngine.NormalizeAngle(startAngle);
            double e = DiffEngine.NormalizeAngle(endAngle);
            double sweep = e - s;
            if (sweep <= 0) sweep += 2.0 * Math.PI;
            return s + 0.5 * sweep;
        }

        private static Point3d MidArcPoint2d(double x1, double y1, double x2, double y2, double bulge)
        {
            double dx = x2 - x1;
            double dy = y2 - y1;
            double chord = Math.Sqrt(dx * dx + dy * dy);
            double h = 0.5 * chord * bulge;
            double nx = -dy / Math.Max(chord, 1e-12);
            double ny = dx / Math.Max(chord, 1e-12);
            // Midpoint of arc displaced perpendicular to chord
            return new Point3d(0.5 * (x1 + x2) - nx * h, 0.5 * (y1 + y2) - ny * h, 0.0);
        }

        private static double ComputeMedianTextHeight(List<double> heights, double diag)
        {
            List<double> valid = new List<double>();
            double minH = Math.Max(0.1, diag * 1e-4);
            double maxH = diag > 10 ? diag * 0.06 : 500.0;
            for (int i = 0; i < heights.Count; i++)
            {
                double h = heights[i];
                if (h >= minH && h <= maxH) valid.Add(h);
            }
            if (valid.Count == 0) return 0.0;
            valid.Sort();
            return valid[valid.Count / 2];
        }

        private static void ApplyMarkupToDwg(string newDwgPath, string planPath, string outDwgPath)
        {
            string layerName, fontName;
            int layerColor;
            double textHeight;
            bool drawSummary;
            double newMinX, newMinY, newMaxX, newMaxY;
            List<DiffCluster> clusters;

            SnapshotCodec.ReadMarkupPlan(
                planPath,
                out layerName, out layerColor, out fontName, out textHeight, out drawSummary,
                out newMinX, out newMinY, out newMaxX, out newMaxY, out clusters);

            string outDir = Path.GetDirectoryName(outDwgPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            using (Database db = new Database(false, true))
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                HostApplicationServices.WorkingDatabase = db;
                try
                {
                    if (string.Equals(Path.GetExtension(newDwgPath), ".dxf", StringComparison.OrdinalIgnoreCase))
                    {
                        db.DxfIn(newDwgPath, null);
                    }
                    else
                    {
                        db.ReadDwgFile(newDwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");
                        db.CloseInput(true);
                    }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    // 1. Dedicated Layer
                    LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                    if (!lt.Has(layerName))
                    {
                        lt.UpgradeOpen();
                        LayerTableRecord ltr = new LayerTableRecord();
                        ltr.Name = layerName;
                        ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)layerColor);
                        ltr.LineWeight = LineWeight.LineWeight035;
                        ltr.IsPlottable = true;
                        lt.Add(ltr);
                        tr.AddNewlyCreatedDBObject(ltr, true);
                    }
                    else
                    {
                        LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(lt[layerName], OpenMode.ForWrite);
                        ltr.IsOff = false;
                        ltr.IsFrozen = false;
                        ltr.IsLocked = false;
                        ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)layerColor);
                        ltr.LineWeight = LineWeight.LineWeight035;
                        ltr.IsPlottable = true;
                    }

                    // 2. Dedicated TextStyle with TrueType font supporting CJK + English
                    string styleName = "REV_DIFF_STYLE";
                    TextStyleTable tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
                    ObjectId styleId;
                    if (!tst.Has(styleName))
                    {
                        tst.UpgradeOpen();
                        TextStyleTableRecord tsr = new TextStyleTableRecord();
                        tsr.Name = styleName;
                        tsr.Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor(fontName, false, false, 134, 0);
                        tsr.TextSize = 0.0; // non-fixed height so MText height applies freely
                        styleId = tst.Add(tsr);
                        tr.AddNewlyCreatedDBObject(tsr, true);
                    }
                    else
                    {
                        TextStyleTableRecord tsr = (TextStyleTableRecord)tr.GetObject(tst[styleName], OpenMode.ForWrite);
                        tsr.Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor(fontName, false, false, 134, 0);
                        tsr.TextSize = 0.0;
                        styleId = tsr.ObjectId;
                    }

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    Dictionary<string, BlockTableRecord> spaceMap = new Dictionary<string, BlockTableRecord>(StringComparer.OrdinalIgnoreCase);
                    spaceMap["MODEL"] = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    DBDictionary layoutDict = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                    foreach (DBDictionaryEntry entry in layoutDict)
                    {
                        Layout lay = tr.GetObject(entry.Value, OpenMode.ForRead) as Layout;
                        if (lay != null && !lay.ModelType)
                        {
                            BlockTableRecord btr = tr.GetObject(lay.BlockTableRecordId, OpenMode.ForWrite) as BlockTableRecord;
                            if (btr != null) spaceMap[lay.LayoutName] = btr;
                        }
                    }

                    double cloudWidth = textHeight * 0.06;
                    for (int i = 0; i < clusters.Count; i++)
                    {
                        DiffCluster c = clusters[i];
                        BlockTableRecord targetSpace;
                        if (!spaceMap.TryGetValue(c.Space ?? "MODEL", out targetSpace))
                        {
                            targetSpace = spaceMap["MODEL"];
                        }

                        // Revision Cloud Polyline
                        List<CloudVertex> verts = CloudGeometry.BuildCloudVertices(
                            c.CloudMinX, c.CloudMinY, c.CloudMaxX, c.CloudMaxY, textHeight);

                        Polyline cloud = new Polyline(verts.Count);
                        for (int v = 0; v < verts.Count; v++)
                        {
                            cloud.AddVertexAt(v, new Point2d(verts[v].X, verts[v].Y), verts[v].Bulge, cloudWidth, cloudWidth);
                        }
                        cloud.Closed = true;
                        cloud.Layer = layerName;
                        cloud.ColorIndex = 256; // ByLayer
                        targetSpace.AppendEntity(cloud);
                        tr.AddNewlyCreatedDBObject(cloud, true);

                        // Callout MText above cloud
                        MText label = new MText();
                        label.Layer = layerName;
                        label.ColorIndex = 256;
                        label.TextStyleId = styleId;
                        label.TextHeight = textHeight;
                        label.Attachment = AttachmentPoint.BottomLeft;
                        label.Location = new Point3d(c.CloudMinX, c.CloudMaxY + textHeight * 1.15, 0.0);
                        label.Width = Math.Max(textHeight * 28.0, c.CloudMaxX - c.CloudMinX);
                        label.Contents = c.LabelText;
                        try
                        {
                            label.BackgroundFill = true;
                            label.UseBackgroundColor = true;
                            label.BackgroundScaleFactor = 1.15;
                        }
                        catch { }
                        targetSpace.AppendEntity(label);
                        tr.AddNewlyCreatedDBObject(label, true);
                    }

                    // 3. Summary Table outside right edge of ModelSpace
                    if (drawSummary && clusters.Count > 0)
                    {
                        BlockTableRecord ms = spaceMap["MODEL"];
                        double rowH = textHeight * 2.2;
                        double col1 = textHeight * 6.0;
                        double col2 = textHeight * 8.0;
                        double col3 = textHeight * 42.0;
                        double totalW = col1 + col2 + col3;
                        double startX = (newMaxX > newMinX ? newMaxX : 100.0) + textHeight * 5.0;
                        double startY = (newMaxY > newMinY ? newMaxY : 100.0);

                        // Title + Header + Rows
                        int totalRows = clusters.Count + 2;
                        double totalH = totalRows * rowH;

                        // Outer box + horizontal grid lines + vertical dividers
                        AddSummaryLine(tr, ms, layerName, startX, startY, startX + totalW, startY);
                        for (int r = 1; r <= totalRows; r++)
                        {
                            double y = startY - r * rowH;
                            AddSummaryLine(tr, ms, layerName, startX, y, startX + totalW, y);
                        }
                        AddSummaryLine(tr, ms, layerName, startX, startY, startX, startY - totalH);
                        AddSummaryLine(tr, ms, layerName, startX + totalW, startY, startX + totalW, startY - totalH);
                        AddSummaryLine(tr, ms, layerName, startX + col1, startY - rowH, startX + col1, startY - totalH);
                        AddSummaryLine(tr, ms, layerName, startX + col1 + col2, startY - rowH, startX + col1 + col2, startY - totalH);

                        AddTableCellText(tr, ms, layerName, styleId, textHeight * 1.1,
                            startX + textHeight * 0.6, startY - 0.5 * rowH,
                            string.Format("CAD 图纸变更核对汇总 (共 {0} 处)", clusters.Count), totalW - textHeight);

                        AddTableCellText(tr, ms, layerName, styleId, textHeight * 0.9,
                            startX + textHeight * 0.6, startY - 1.5 * rowH, "序号", col1);
                        AddTableCellText(tr, ms, layerName, styleId, textHeight * 0.9,
                            startX + col1 + textHeight * 0.6, startY - 1.5 * rowH, "类型", col2);
                        AddTableCellText(tr, ms, layerName, styleId, textHeight * 0.9,
                            startX + col1 + col2 + textHeight * 0.6, startY - 1.5 * rowH, "变更内容与位置", col3);

                        for (int i = 0; i < clusters.Count; i++)
                        {
                            DiffCluster c = clusters[i];
                            double cy = startY - (i + 2.5) * rowH;
                            string kindCn = c.DominantKind == DiffKind.Added ? "新增" : (c.DominantKind == DiffKind.Deleted ? "删除" : "修改");
                            AddTableCellText(tr, ms, layerName, styleId, textHeight * 0.85,
                                startX + textHeight * 0.6, cy, "#" + c.Index, col1);
                            AddTableCellText(tr, ms, layerName, styleId, textHeight * 0.85,
                                startX + col1 + textHeight * 0.6, cy, kindCn, col2);
                            AddTableCellText(tr, ms, layerName, styleId, textHeight * 0.85,
                                startX + col1 + col2 + textHeight * 0.6, cy,
                                string.Format(CultureInfo.InvariantCulture, "{0} ({1:F0},{2:F0})", c.DetailSummary, c.Cx, c.Cy),
                                col3 - textHeight);
                        }
                    }

                    tr.Commit();
                }

                if (string.Equals(Path.GetExtension(outDwgPath), ".dxf", StringComparison.OrdinalIgnoreCase))
                {
                    db.DxfOut(outDwgPath, 16, DwgVersion.Current);
                }
                else
                {
                    db.SaveAs(outDwgPath, DwgVersion.Current);
                }
                }
                finally
                {
                    HostApplicationServices.WorkingDatabase = prevDb;
                }
            }
        }

        private static void AddSummaryLine(Transaction tr, BlockTableRecord btr, string layer, double x1, double y1, double x2, double y2)
        {
            Line ln = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
            ln.Layer = layer;
            ln.ColorIndex = 256;
            btr.AppendEntity(ln);
            tr.AddNewlyCreatedDBObject(ln, true);
        }

        private static void AddTableCellText(
            Transaction tr, BlockTableRecord btr, string layer, ObjectId styleId, double height,
            double x, double y, string text, double width)
        {
            MText mt = new MText();
            mt.Layer = layer;
            mt.ColorIndex = 256;
            mt.TextStyleId = styleId;
            mt.TextHeight = height;
            mt.Attachment = AttachmentPoint.MiddleLeft;
            mt.Location = new Point3d(x, y, 0.0);
            mt.Width = Math.Max(height * 4.0, width);
            mt.Contents = text;
            btr.AppendEntity(mt);
            tr.AddNewlyCreatedDBObject(mt, true);
        }
    }
}
