using System;
using System.Collections.Generic;

namespace CadDiffTool
{
    public enum AlignmentMode
    {
        Exact = 0,
        AutoBounds = 1
    }

    public enum DiffKind
    {
        Added = 0,
        Deleted = 1,
        Modified = 2
    }

    public class DiffOptions
    {
        public double Tolerance { get; set; }
        public double ClusterDistance { get; set; } // <= 0 means auto
        public double TextHeight { get; set; }      // <= 0 means auto
        public string LayerName { get; set; }
        public int LayerColor { get; set; }         // ACI 1..255
        public string FontName { get; set; }        // TrueType font family
        public bool CheckGeometry { get; set; }
        public bool CheckTextAndDim { get; set; }
        public bool CheckLayerColorLinetype { get; set; }
        public bool IncludeHiddenLayers { get; set; }
        public bool IncludeLayouts { get; set; }
        public bool DeduplicateOverlapping { get; set; }
        public bool DrawSummaryTable { get; set; }
        public AlignmentMode Alignment { get; set; }
        public string IgnoredLayersCsv { get; set; }
        public bool ForceFallback { get; set; }

        public DiffOptions()
        {
            Tolerance = 0.1;
            ClusterDistance = 0.0;
            TextHeight = 0.0;
            LayerName = "REV_DIFF_CLOUD";
            LayerColor = 1; // Red
            FontName = "Microsoft YaHei";
            CheckGeometry = true;
            CheckTextAndDim = true;
            CheckLayerColorLinetype = false;
            IncludeHiddenLayers = false;
            IncludeLayouts = false;
            DeduplicateOverlapping = true;
            DrawSummaryTable = true;
            Alignment = AlignmentMode.Exact;
            IgnoredLayersCsv = "";
        }
    }

    public class CadPrimitive
    {
        public int Id { get; set; }
        public string Space { get; set; }
        public string Kind { get; set; } // LINE, ARC, CIRCLE, ELLIPSE, SPLINE, TEXT, DIM, HATCH, SOLID, POINT, IMAGE, PROXY
        public string Layer { get; set; }
        public int ColorIndex { get; set; }
        public string Linetype { get; set; }
        public string GroupId { get; set; }
        public string BlockName { get; set; }

        public double MinX { get; set; }
        public double MinY { get; set; }
        public double MaxX { get; set; }
        public double MaxY { get; set; }

        // Canonical geometry values depending on Kind
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
        public double R1 { get; set; } // radius or major radius
        public double R2 { get; set; } // radiusRatio or startAngle
        public double A1 { get; set; } // startAngle / param1
        public double A2 { get; set; } // endAngle / param2
        public double Area { get; set; }
        public double[] SampleCoords { get; set; } // for SPLINE / HATCH / SOLID

        // Text / Dimension / Table content
        public string Text { get; set; }
        public string RawText { get; set; }
        public double TextHeight { get; set; }
        public double DimMeasurement { get; set; }
        public string ExtraTag { get; set; } // e.g., DimType, PatternName, ProxyType

        public double Cx
        {
            get { return 0.5 * (MinX + MaxX); }
        }

        public double Cy
        {
            get { return 0.5 * (MinY + MaxY); }
        }

        public double Width
        {
            get { return Math.Max(0.0, MaxX - MinX); }
        }

        public double Height
        {
            get { return Math.Max(0.0, MaxY - MinY); }
        }

        public double Diag
        {
            get
            {
                double w = Width;
                double h = Height;
                return Math.Sqrt(w * w + h * h);
            }
        }
    }

    public class DrawingSnapshot
    {
        public string SourcePath { get; set; }
        public string EngineName { get; set; }
        public double MinX { get; set; }
        public double MinY { get; set; }
        public double MaxX { get; set; }
        public double MaxY { get; set; }
        public double MedianTextHeight { get; set; }
        public int RawEntityCount { get; set; }
        public List<CadPrimitive> Primitives { get; set; }
        public List<string> Warnings { get; set; }

        public DrawingSnapshot()
        {
            Primitives = new List<CadPrimitive>();
            Warnings = new List<string>();
        }

        public double Diag
        {
            get
            {
                double w = Math.Max(0.0, MaxX - MinX);
                double h = Math.Max(0.0, MaxY - MinY);
                return Math.Sqrt(w * w + h * h);
            }
        }
    }

    public class DiffItem
    {
        public DiffKind Kind { get; set; }
        public string Space { get; set; }
        public CadPrimitive OldItem { get; set; }
        public CadPrimitive NewItem { get; set; }
        public string Summary { get; set; }
        public double MinX { get; set; }
        public double MinY { get; set; }
        public double MaxX { get; set; }
        public double MaxY { get; set; }
    }

    public class DiffCluster
    {
        public int Index { get; set; }
        public string Space { get; set; }
        public DiffKind DominantKind { get; set; }
        public double MinX { get; set; }
        public double MinY { get; set; }
        public double MaxX { get; set; }
        public double MaxY { get; set; }
        public double CloudMinX { get; set; }
        public double CloudMinY { get; set; }
        public double CloudMaxX { get; set; }
        public double CloudMaxY { get; set; }
        public string LabelText { get; set; }
        public string DetailSummary { get; set; }
        public int AddedCount { get; set; }
        public int DeletedCount { get; set; }
        public int ModifiedCount { get; set; }
        public List<DiffItem> Items { get; set; }

        public DiffCluster()
        {
            Items = new List<DiffItem>();
        }

        public double Cx { get { return 0.5 * (CloudMinX + CloudMaxX); } }
        public double Cy { get { return 0.5 * (CloudMinY + CloudMaxY); } }
    }

    public class DiffResult
    {
        public DrawingSnapshot OldSnapshot { get; set; }
        public DrawingSnapshot NewSnapshot { get; set; }
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public double ResolvedTextHeight { get; set; }
        public double ResolvedClusterDistance { get; set; }
        public double ResolvedTolerance { get; set; }
        public List<DiffItem> Items { get; set; }
        public List<DiffCluster> Clusters { get; set; }
        public int MatchedCount { get; set; }
        public int AddedCount { get; set; }
        public int DeletedCount { get; set; }
        public int ModifiedCount { get; set; }
        public string AlignmentHint { get; set; }

        public DiffResult()
        {
            Items = new List<DiffItem>();
            Clusters = new List<DiffCluster>();
        }
    }
}
