using Newtonsoft.Json;
using Rhino.Geometry;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web;
using EarthToRhino.SpatialIndex;
using EarthToRhino.Caching;

namespace EarthToRhino
{
    public class TileHandler
    {
        public Rectangle3d Boundary { get; private set; }

        public bool IgnoreBoundary { get; private set; }

        public Brep QueryVolume { get; private set; }

        public int MaxRecursionDepth { get; private set; }

        public List<string> DownloadedFilePaths { get; private set; }

        public List<ChildDTO> ChildrenToDownload { get; private set; }

        private OctreeNode _spatialIndex;
        private readonly Dictionary<ChildDTO, bool> _cachedBoundaryCheck = new Dictionary<ChildDTO, bool>();
        private Region _cachedRegion;
        private readonly TileCache _tileCache;

        public TileHandler(Rectangle3d boundary, bool ignoreBoundary=false)
        {
            ChildrenToDownload = new List<ChildDTO>();
            Boundary = boundary;
            DownloadedFilePaths = new List<string>();
            IgnoreBoundary = ignoreBoundary;
            _tileCache = new TileCache();
            
            if (!ignoreBoundary)
            {
                _cachedRegion = new Region(boundary);
            }
        }

        public void SetRecursionDepth(int depth)
        {
            MaxRecursionDepth = depth;
        }

        public void DownloadAllChildren()
        {
            foreach (ChildDTO child in this.ChildrenToDownload)
            {
                TrySaveChild(child);
            }
        }

        public List<BoundingVolumeDTO> GetAllBoundingVolumes()
        {
            return this.ChildrenToDownload.Select(c => c.BoundingVolume).ToList();
        }

        public TileClusterDTO GetTileCluster(string partialUri)
        {
            // Check if the partialUri has the session
            Uri uri = new Uri(RoutesController.GetFullUri(partialUri));
            NameValueCollection session = HttpUtility.ParseQueryString(uri.Query);
            if (session["session"] != null)
            {
                WebAPI.SetSession(session["session"]);
            }

            string rootObject = WebAPI.GetFromPartialUri(partialUri);

            TileClusterDTO data = JsonConvert.DeserializeObject<TileClusterDTO>(rootObject);

            return data;
        }

        public bool TrySaveChild(ChildDTO child)
        {
            if (child.Content == null)
            {
                return false;
            }

            string uri = child.Content.Uri;

            

            if (string.IsNullOrEmpty(uri) || !uri.EndsWith(".glb"))
            {
                return false;
            }

            string filename = Utilities.GenerateHash(uri.Split('/').Last()) + ".glb";
            //string filename = Guid.NewGuid().ToString() + ".glb";

            string fullpath = Path.Combine(PathController.TempFolder, filename);
            bool result = WebAPI.DownloadGLB(uri, fullpath);
            if (result) DownloadedFilePaths.Add(fullpath);
            return result;
        }

        public void UnpackTileRecursive(ChildDTO child, int recursionDepth, Point3d viewerPosition = default)
        {
            // If max recursion depth is reached, add the child 
            // to the download list and return
            if (recursionDepth >= this.MaxRecursionDepth)
            {
                this.ChildrenToDownload.Add(child);
                return;
            }

            NextStepCondition nextStep = EvaluateNextStep(child);

            switch (nextStep)
            {
                case NextStepCondition.HasUnpackableChildren:
                    foreach (ChildDTO c in child.Children)
                    {
                        if (IsViableTile(c, viewerPosition))
                        {
                            UnpackTileRecursive(c, recursionDepth + 1, viewerPosition);
                        }
                    }
                    break;
                case NextStepCondition.NextIsJSON:
                    ChildDTO jsonChild = child.Children.First();

                    TileClusterDTO cluster = this.GetTileCluster(jsonChild.Content.Uri);

                    foreach (ChildDTO c in cluster.Root.Children)
                    {
                        if (IsViableTile(c, viewerPosition))
                        {
                            UnpackTileRecursive(c, recursionDepth + 1, viewerPosition);
                        }
                    }
                    break;
                case NextStepCondition.IsLeaf:
                    this.ChildrenToDownload.Add(child);
                    return;
            }
        }

        public bool IsViableTile(ChildDTO child, Point3d viewerPosition = default, double screenSpaceError = 16.0)
        {
            if (IgnoreBoundary) return true;

            if (viewerPosition != default)
            {
                var tileCenter = GetTileCenterECEF(child.BoundingVolume);
                double distance = viewerPosition.DistanceTo(tileCenter);
                
                if (distance > 0 && child.GeometricError > 0)
                {
                    double projectedError = child.GeometricError / distance;
                    
                    if (projectedError < screenSpaceError)
                    {
                        return false; // Skip this tile, geometric error too small for current zoom
                    }
                }
            }

            if (!_cachedBoundaryCheck.ContainsKey(child))
            {
                var boundingBox = new EarthToRhino.BoundingBox(child.BoundingVolume);
                _cachedBoundaryCheck[child] = EcefChecker.IsBoundingBoxInRegion(boundingBox, _cachedRegion);
            }

            return _cachedBoundaryCheck[child];
        }

        private Point3d GetTileCenterECEF(BoundingVolumeDTO boundingVolume)
        {
            return new Point3d(boundingVolume.Box[0], boundingVolume.Box[1], boundingVolume.Box[2]);
        }


        public NextStepCondition EvaluateNextStep(ChildDTO child)
        {
            if (child.Children == null || child.Children.Count == 0)
            {
                return NextStepCondition.IsLeaf;
            }

            if (child.Children.Any(c => c.Content != null && !string.IsNullOrEmpty(c.Content.Uri) && c.Content.Uri.Contains(".json")))
            {
                return NextStepCondition.NextIsJSON;
            }

            if (child.Children.Any(c => (c.Content != null && !string.IsNullOrEmpty(c.Content.Uri) && c.Content.Uri.EndsWith(".glb")) || (c.Children != null && c.Children.Count > 0)))
            {
                return NextStepCondition.HasUnpackableChildren;
            }

            return NextStepCondition.IsLeaf;
        }

        public enum NextStepCondition
        {
            HasUnpackableChildren = 0,
            NextIsJSON = 1,
            IsLeaf = 2
        }

        public async Task<List<string>> LoadTilesProgressivelyAsync(
            Point3d viewerPosition, 
            double screenSpaceError = 16.0)
        {
            var allFiles = new List<string>();

            var coarseTiles = GetTilesByErrorThreshold(viewerPosition, screenSpaceError * 4);
            if (coarseTiles.Any())
            {
                var coarseFiles = await WebAPI.DownloadTilesBatchAsync(coarseTiles, 3);
                allFiles.AddRange(coarseFiles);
                DownloadedFilePaths.AddRange(coarseFiles);
            }

            var mediumTiles = GetTilesByErrorThreshold(viewerPosition, screenSpaceError * 2)
                .Where(t => !coarseTiles.Contains(t)).ToList();
            if (mediumTiles.Any())
            {
                var mediumFiles = await WebAPI.DownloadTilesBatchAsync(mediumTiles, 5);
                allFiles.AddRange(mediumFiles);
                DownloadedFilePaths.AddRange(mediumFiles);
            }

            var fineTiles = GetTilesByErrorThreshold(viewerPosition, screenSpaceError)
                .Where(t => !coarseTiles.Contains(t) && !mediumTiles.Contains(t)).ToList();
            if (fineTiles.Any())
            {
                var fineFiles = await WebAPI.DownloadTilesBatchAsync(fineTiles, 8);
                allFiles.AddRange(fineFiles);
                DownloadedFilePaths.AddRange(fineFiles);
            }

            return allFiles;
        }

        private List<ChildDTO> GetTilesByErrorThreshold(Point3d viewerPosition, double errorThreshold)
        {
            return ChildrenToDownload
                .Where(tile => 
                {
                    if (tile.GeometricError <= 0) return true; // Include tiles without geometric error
                    
                    var tileCenter = GetTileCenterECEF(tile.BoundingVolume);
                    double distance = viewerPosition.DistanceTo(tileCenter);
                    
                    if (distance <= 0) return true;
                    
                    double projectedError = tile.GeometricError / distance;
                    return projectedError >= errorThreshold;
                })
                .ToList();
        }

        public void InitializeSpatialIndex(List<ChildDTO> allTiles)
        {
            if (allTiles == null || !allTiles.Any()) return;

            var minX = allTiles.Min(t => t.BoundingVolume.Box[0] - Math.Max(Math.Max(Math.Abs(t.BoundingVolume.Box[3]), Math.Abs(t.BoundingVolume.Box[6])), Math.Abs(t.BoundingVolume.Box[9])));
            var maxX = allTiles.Max(t => t.BoundingVolume.Box[0] + Math.Max(Math.Max(Math.Abs(t.BoundingVolume.Box[3]), Math.Abs(t.BoundingVolume.Box[6])), Math.Abs(t.BoundingVolume.Box[9])));
            var minY = allTiles.Min(t => t.BoundingVolume.Box[1] - Math.Max(Math.Max(Math.Abs(t.BoundingVolume.Box[4]), Math.Abs(t.BoundingVolume.Box[7])), Math.Abs(t.BoundingVolume.Box[10])));
            var maxY = allTiles.Max(t => t.BoundingVolume.Box[1] + Math.Max(Math.Max(Math.Abs(t.BoundingVolume.Box[4]), Math.Abs(t.BoundingVolume.Box[7])), Math.Abs(t.BoundingVolume.Box[10])));
            var minZ = allTiles.Min(t => t.BoundingVolume.Box[2] - Math.Max(Math.Max(Math.Abs(t.BoundingVolume.Box[5]), Math.Abs(t.BoundingVolume.Box[8])), Math.Abs(t.BoundingVolume.Box[11])));
            var maxZ = allTiles.Max(t => t.BoundingVolume.Box[2] + Math.Max(Math.Max(Math.Abs(t.BoundingVolume.Box[5]), Math.Abs(t.BoundingVolume.Box[8])), Math.Abs(t.BoundingVolume.Box[11])));

            var bounds = new SpatialIndex.BoundingBox(
                new System.Numerics.Vector3((float)minX, (float)minY, (float)minZ),
                new System.Numerics.Vector3((float)maxX, (float)maxY, (float)maxZ)
            );

            _spatialIndex = new OctreeNode(bounds);

            foreach (var tile in allTiles)
            {
                _spatialIndex.Insert(tile);
            }
        }

        public List<ChildDTO> QuerySpatialIndex(Point3d center, double radius, double minGeometricError = 0)
        {
            if (_spatialIndex == null) return new List<ChildDTO>();

            var queryBounds = new SpatialIndex.BoundingBox(
                new System.Numerics.Vector3((float)(center.X - radius), (float)(center.Y - radius), (float)(center.Z - radius)),
                new System.Numerics.Vector3((float)(center.X + radius), (float)(center.Y + radius), (float)(center.Z + radius))
            );

            return _spatialIndex.Query(queryBounds, minGeometricError);
        }


    }
}
