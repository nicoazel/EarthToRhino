using System;
using System.Collections.Generic;
using System.Numerics;
using Rhino.Geometry;
using Rhino.DocObjects;

namespace EarthToRhino.Caching
{
    public static class CoordinateCache
    {
        private static readonly Dictionary<Rectangle3d, List<Vector3>> _boundaryCache = new Dictionary<Rectangle3d, List<Vector3>>();
        private static readonly Dictionary<string, Transform> _transformCache = new Dictionary<string, Transform>();
        private static readonly Dictionary<string, Point3d> _ecefPointCache = new Dictionary<string, Point3d>();

        public static List<Vector3> GetCachedBoundaryECEF(Rectangle3d boundary)
        {
            if (!_boundaryCache.ContainsKey(boundary))
            {
                _boundaryCache[boundary] = ConvertBoundaryToECEFInternal(boundary);
            }
            return _boundaryCache[boundary];
        }

        public static Transform GetCachedModelToEarthTransform()
        {
            string key = "modelToEarth";
            if (!_transformCache.ContainsKey(key))
            {
                var earthAnchor = Rhino.RhinoDoc.ActiveDoc.EarthAnchorPoint;
                _transformCache[key] = earthAnchor.GetModelToEarthTransform(
                    Rhino.RhinoDoc.ActiveDoc.ModelUnitSystem);
            }
            return _transformCache[key];
        }

        public static Point3d GetCachedECEFPoint(Point3d modelPoint)
        {
            string key = $"{modelPoint.X:F6},{modelPoint.Y:F6},{modelPoint.Z:F6}";
            
            if (!_ecefPointCache.ContainsKey(key))
            {
                _ecefPointCache[key] = ConvertModelPointToECEF(modelPoint);
            }
            
            return _ecefPointCache[key];
        }

        private static List<Vector3> ConvertBoundaryToECEFInternal(Rectangle3d boundary)
        {
            var transform = GetCachedModelToEarthTransform();
            var corners = new List<Vector3>();

            for (int i = 0; i < 4; i++)
            {
                Point3d corner = boundary.Corner(i);
                Point3d earthCorner = corner;
                earthCorner.Transform(transform);

                double cornerLatitude = earthCorner.Y;
                double cornerLongitude = earthCorner.X;
                double cornerAltitude = earthCorner.Z;

                Vector3 cornerECEF = LatLonToECEF(cornerLatitude, cornerLongitude, cornerAltitude);
                corners.Add(cornerECEF);
            }

            return corners;
        }

        private static Point3d ConvertModelPointToECEF(Point3d modelPoint)
        {
            var transform = GetCachedModelToEarthTransform();
            Point3d earthPoint = modelPoint;
            earthPoint.Transform(transform);

            double targetLatitude = earthPoint.Y;
            double targetLongitude = earthPoint.X;
            double targetAltitude = earthPoint.Z;

            Vector3 ecefVector = LatLonToECEF(targetLatitude, targetLongitude, targetAltitude);
            return new Point3d(ecefVector.X, ecefVector.Y, ecefVector.Z);
        }

        private static Vector3 LatLonToECEF(double latitude, double longitude, double altitude)
        {
            double a = 6378137.0;
            double e2 = 0.00669437999014;

            double latRad = latitude * (Math.PI / 180);
            double lonRad = longitude * (Math.PI / 180);

            double N = a / Math.Sqrt(1 - e2 * Math.Sin(latRad) * Math.Sin(latRad));

            double x = (N + altitude) * Math.Cos(latRad) * Math.Cos(lonRad);
            double y = (N + altitude) * Math.Cos(latRad) * Math.Sin(lonRad);
            double z = ((1 - e2) * N + altitude) * Math.Sin(latRad);

            return new Vector3((float)x, (float)y, (float)z);
        }

        public static void ClearCache()
        {
            _boundaryCache.Clear();
            _transformCache.Clear();
            _ecefPointCache.Clear();
        }

        public static void ClearBoundaryCache()
        {
            _boundaryCache.Clear();
        }

        public static int GetCacheSize()
        {
            return _boundaryCache.Count + _transformCache.Count + _ecefPointCache.Count;
        }
    }
}
