using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rhino.Geometry;
using EarthToRhino.SpatialIndex;
using EarthToRhino.Caching;

namespace EarthToRhino.Tests
{
    [TestClass]
    public class TileLoadingPerformanceTests
    {
        [TestMethod]
        public async Task TestZoomedOutPerformance()
        {
            var boundary = new Rectangle3d(
                Plane.WorldXY,
                new Interval(-1000000, 1000000), // Large area
                new Interval(-1000000, 1000000)
            );

            var tileHandler = new TileHandler(boundary, false);
            tileHandler.SetRecursionDepth(2); // Low detail for zoomed out

            var stopwatch = Stopwatch.StartNew();
            
            var viewerPosition = new Point3d(0, 0, 1000000); // High altitude
            
            var mockTiles = CreateMockTiles(1000);
            tileHandler.InitializeSpatialIndex(mockTiles);
            
            var selectedTiles = tileHandler.QuerySpatialIndex(viewerPosition, 500000, 10.0);
            
            stopwatch.Stop();

            Assert.IsTrue(selectedTiles.Count < mockTiles.Count / 2, 
                "Should select fewer tiles when zoomed out");
            Assert.IsTrue(stopwatch.ElapsedMilliseconds < 1000, 
                "Spatial query should complete quickly");
        }

        [TestMethod]
        public void TestSpatialIndexEfficiency()
        {
            var mockTiles = CreateMockTiles(10000);
            
            var linearStopwatch = Stopwatch.StartNew();
            var linearResults = mockTiles.Where(t => IsInBounds(t, new Point3d(0, 0, 0), 1000)).ToList();
            linearStopwatch.Stop();

            var bounds = new SpatialIndex.BoundingBox(
                new System.Numerics.Vector3(-1000000, -1000000, -1000000),
                new System.Numerics.Vector3(1000000, 1000000, 1000000)
            );
            var octree = new OctreeNode(bounds);
            
            foreach (var tile in mockTiles)
            {
                octree.Insert(tile);
            }

            var queryBounds = new SpatialIndex.BoundingBox(
                new System.Numerics.Vector3(-1000, -1000, -1000),
                new System.Numerics.Vector3(1000, 1000, 1000)
            );

            var octreeStopwatch = Stopwatch.StartNew();
            var octreeResults = octree.Query(queryBounds);
            octreeStopwatch.Stop();

            Assert.IsTrue(octreeStopwatch.ElapsedMilliseconds < linearStopwatch.ElapsedMilliseconds,
                "Octree should be faster than linear search for large datasets");
        }

        [TestMethod]
        public void TestBoundaryCheckCaching()
        {
            var boundary = new Rectangle3d(
                Plane.WorldXY,
                new Interval(-1000, 1000),
                new Interval(-1000, 1000)
            );

            CoordinateCache.ClearCache();

            var stopwatch1 = Stopwatch.StartNew();
            var result1 = CoordinateCache.GetCachedBoundaryECEF(boundary);
            stopwatch1.Stop();

            var stopwatch2 = Stopwatch.StartNew();
            var result2 = CoordinateCache.GetCachedBoundaryECEF(boundary);
            stopwatch2.Stop();

            Assert.IsTrue(stopwatch2.ElapsedMilliseconds < stopwatch1.ElapsedMilliseconds / 2,
                "Cached boundary conversion should be significantly faster");
            
            Assert.AreEqual(result1.Count, result2.Count, "Cached results should match original");
        }

        [TestMethod]
        public async Task TestAsyncBatchDownloading()
        {
            var mockTiles = CreateMockTiles(10).Take(3).ToList(); // Small set for testing
            
            var stopwatch = Stopwatch.StartNew();
            
            try
            {
                var results = await WebAPI.DownloadTilesBatchAsync(mockTiles, 2);
                stopwatch.Stop();
                
                Assert.IsTrue(stopwatch.ElapsedMilliseconds < 30000, "Batch download should not hang");
            }
            catch (Exception)
            {
                stopwatch.Stop();
                Assert.IsTrue(stopwatch.ElapsedMilliseconds < 10000, "Should fail quickly without hanging");
            }
        }

        private List<ChildDTO> CreateMockTiles(int count)
        {
            var tiles = new List<ChildDTO>();
            var random = new Random(42); // Fixed seed for reproducible tests

            for (int i = 0; i < count; i++)
            {
                var tile = new ChildDTO
                {
                    BoundingVolume = new BoundingVolumeDTO
                    {
                        Box = new List<double>
                        {
                            random.NextDouble() * 2000000 - 1000000, // Center X
                            random.NextDouble() * 2000000 - 1000000, // Center Y
                            random.NextDouble() * 100000,            // Center Z
                            100, 0, 0,    // X half-axis
                            0, 100, 0,    // Y half-axis
                            0, 0, 100     // Z half-axis
                        }
                    },
                    GeometricError = random.NextDouble() * 100 + 1,
                    Content = new ContentDTO
                    {
                        Uri = $"/test/tile_{i}.glb"
                    }
                };
                tiles.Add(tile);
            }

            return tiles;
        }

        private bool IsInBounds(ChildDTO tile, Point3d center, double radius)
        {
            var tileCenter = new Point3d(
                tile.BoundingVolume.Box[0],
                tile.BoundingVolume.Box[1],
                tile.BoundingVolume.Box[2]
            );
            return center.DistanceTo(tileCenter) <= radius;
        }
    }
}
