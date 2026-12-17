using System;
using System.Collections.Generic;

namespace CadDiffTool
{
    public struct CloudVertex
    {
        public double X;
        public double Y;
        public double Bulge;

        public CloudVertex(double x, double y, double bulge)
        {
            X = x;
            Y = y;
            Bulge = bulge;
        }
    }

    public static class CloudGeometry
    {
        public static List<CloudVertex> BuildCloudVertices(
            double minX, double minY, double maxX, double maxY, double textHeight)
        {
            double w = Math.Max(1e-3, maxX - minX);
            double h = Math.Max(1e-3, maxY - minY);
            double minDim = Math.Min(w, h);
            double targetChord = Math.Max(textHeight * 1.4, Math.Min(minDim * 0.45, textHeight * 4.0));
            if (targetChord <= 1e-6) targetChord = 10.0;

            int nx = ClampInt((int)Math.Round(w / targetChord), 2, 24);
            int ny = ClampInt((int)Math.Round(h / targetChord), 2, 24);

            List<CloudVertex> pts = new List<CloudVertex>((nx + ny) * 2);
            int segIdx = 0;

            // 1. Bottom: (minX, minY) -> (maxX, minY)
            for (int i = 0; i < nx; i++)
            {
                double t = (double)i / nx;
                pts.Add(new CloudVertex(minX + w * t, minY, PickBulge(segIdx++)));
            }
            // 2. Right: (maxX, minY) -> (maxX, maxY)
            for (int i = 0; i < ny; i++)
            {
                double t = (double)i / ny;
                pts.Add(new CloudVertex(maxX, minY + h * t, PickBulge(segIdx++)));
            }
            // 3. Top: (maxX, maxY) -> (minX, maxY)
            for (int i = 0; i < nx; i++)
            {
                double t = (double)i / nx;
                pts.Add(new CloudVertex(maxX - w * t, maxY, PickBulge(segIdx++)));
            }
            // 4. Left: (minX, maxY) -> (minX, minY)
            for (int i = 0; i < ny; i++)
            {
                double t = (double)i / ny;
                pts.Add(new CloudVertex(minX, maxY - h * t, PickBulge(segIdx++)));
            }

            return pts;
        }

        private static double PickBulge(int idx)
        {
            return (idx % 2 == 0) ? 0.48 : 0.42;
        }

        private static int ClampInt(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
