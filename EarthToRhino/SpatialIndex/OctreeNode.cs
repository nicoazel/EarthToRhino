using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rhino.Geometry;

namespace EarthToRhino.SpatialIndex
{
    public class OctreeNode
    {
        public BoundingBox Bounds { get; set; }
        public List<ChildDTO> Tiles { get; set; }
        public OctreeNode[] Children { get; set; }
        public int MaxTilesPerNode { get; set; } = 10;
        public int MaxDepth { get; set; } = 8;
        public int CurrentDepth { get; set; }

        public OctreeNode(BoundingBox bounds, int maxTilesPerNode = 10, int maxDepth = 8, int currentDepth = 0)
        {
            Bounds = bounds;
            Tiles = new List<ChildDTO>();
            MaxTilesPerNode = maxTilesPerNode;
            MaxDepth = maxDepth;
            CurrentDepth = currentDepth;
        }

        public void Insert(ChildDTO tile, int currentDepth = 0)
        {
            if (!IntersectsBounds(tile.BoundingVolume))
                return;

            if (Children == null)
            {
                Tiles.Add(tile);

                if (Tiles.Count > MaxTilesPerNode && currentDepth < MaxDepth)
                {
                    Subdivide();
                    
                    foreach (var existingTile in Tiles.ToList())
                    {
                        foreach (var child in Children)
                        {
                            child.Insert(existingTile, currentDepth + 1);
                        }
                    }
                    Tiles.Clear();
                }
            }
            else
            {
                foreach (var child in Children)
                {
                    child.Insert(tile, currentDepth + 1);
                }
            }
        }

        public List<ChildDTO> Query(BoundingBox queryBounds, double minGeometricError = 0)
        {
            var result = new List<ChildDTO>();

            if (!Bounds.Intersects(queryBounds))
                return result;

            if (Children == null)
            {
                result.AddRange(Tiles.Where(tile => 
                    tile.GeometricError >= minGeometricError && 
                    IntersectsBounds(tile.BoundingVolume, queryBounds)));
            }
            else
            {
                foreach (var child in Children)
                {
                    result.AddRange(child.Query(queryBounds, minGeometricError));
                }
            }

            return result;
        }

        private void Subdivide()
        {
            var center = Bounds.Center;
            var halfSize = (Bounds.Max - Bounds.Min) * 0.5f;

            Children = new OctreeNode[8];

            for (int i = 0; i < 8; i++)
            {
                var offset = new Vector3(
                    (i & 1) == 0 ? -halfSize.X * 0.5f : halfSize.X * 0.5f,
                    (i & 2) == 0 ? -halfSize.Y * 0.5f : halfSize.Y * 0.5f,
                    (i & 4) == 0 ? -halfSize.Z * 0.5f : halfSize.Z * 0.5f
                );

                var childCenter = center + offset;
                var childBounds = new BoundingBox(
                    childCenter - halfSize * 0.5f,
                    childCenter + halfSize * 0.5f
                );

                Children[i] = new OctreeNode(childBounds, MaxTilesPerNode, MaxDepth, CurrentDepth + 1);
            }
        }

        private bool IntersectsBounds(BoundingVolumeDTO boundingVolume, BoundingBox queryBounds = null)
        {
            var tileBounds = GetTileBounds(boundingVolume);
            var targetBounds = queryBounds ?? Bounds;
            return tileBounds.Intersects(targetBounds);
        }

        private BoundingBox GetTileBounds(BoundingVolumeDTO boundingVolume)
        {
            var center = new Vector3((float)boundingVolume.Box[0], (float)boundingVolume.Box[1], (float)boundingVolume.Box[2]);
            var xHalf = new Vector3((float)boundingVolume.Box[3], (float)boundingVolume.Box[4], (float)boundingVolume.Box[5]);
            var yHalf = new Vector3((float)boundingVolume.Box[6], (float)boundingVolume.Box[7], (float)boundingVolume.Box[8]);
            var zHalf = new Vector3((float)boundingVolume.Box[9], (float)boundingVolume.Box[10], (float)boundingVolume.Box[11]);

            var corners = new[]
            {
                center + xHalf + yHalf + zHalf,
                center + xHalf + yHalf - zHalf,
                center + xHalf - yHalf + zHalf,
                center + xHalf - yHalf - zHalf,
                center - xHalf + yHalf + zHalf,
                center - xHalf + yHalf - zHalf,
                center - xHalf - yHalf + zHalf,
                center - xHalf - yHalf - zHalf
            };

            var min = new Vector3(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Min(c => c.Z));
            var max = new Vector3(corners.Max(c => c.X), corners.Max(c => c.Y), corners.Max(c => c.Z));

            return new BoundingBox(min, max);
        }
    }

    public class BoundingBox
    {
        public Vector3 Min { get; set; }
        public Vector3 Max { get; set; }
        public Vector3 Center => (Min + Max) * 0.5f;

        public BoundingBox(Vector3 min, Vector3 max)
        {
            Min = min;
            Max = max;
        }

        public bool Intersects(BoundingBox other)
        {
            return !(Max.X < other.Min.X || Min.X > other.Max.X ||
                     Max.Y < other.Min.Y || Min.Y > other.Max.Y ||
                     Max.Z < other.Min.Z || Min.Z > other.Max.Z);
        }
    }
}
