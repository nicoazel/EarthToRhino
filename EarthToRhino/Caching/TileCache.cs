using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EarthToRhino.Caching
{
    public class TileCache
    {
        private readonly Dictionary<string, CachedTile> _cache = new Dictionary<string, CachedTile>();
        private readonly int _maxCacheSize;
        private readonly long _maxCacheSizeBytes;

        public TileCache(int maxCacheSize = 1000, long maxCacheSizeBytes = 500 * 1024 * 1024) // 500MB default
        {
            _maxCacheSize = maxCacheSize;
            _maxCacheSizeBytes = maxCacheSizeBytes;
        }

        public void AddTile(string uri, string filePath, DateTime accessTime)
        {
            if (!File.Exists(filePath))
                return;

            var fileInfo = new FileInfo(filePath);
            
            if (_cache.Count >= _maxCacheSize || GetTotalCacheSize() + fileInfo.Length > _maxCacheSizeBytes)
            {
                CleanupOldestTiles(Math.Max(100, _maxCacheSize / 10));
            }

            _cache[uri] = new CachedTile
            {
                FilePath = filePath,
                LastAccessed = accessTime,
                FileSize = fileInfo.Length,
                Uri = uri
            };
        }

        public CachedTile GetTile(string uri)
        {
            if (_cache.TryGetValue(uri, out var tile))
            {
                tile.LastAccessed = DateTime.UtcNow;
                tile.AccessCount++;
                return tile;
            }
            return null;
        }

        public bool ContainsTile(string uri)
        {
            return _cache.ContainsKey(uri) && File.Exists(_cache[uri].FilePath);
        }

        public void RemoveTile(string uri)
        {
            if (_cache.TryGetValue(uri, out var tile))
            {
                try
                {
                    if (File.Exists(tile.FilePath))
                        File.Delete(tile.FilePath);
                }
                catch
                {
                }
                _cache.Remove(uri);
            }
        }

        private void CleanupOldestTiles(int count)
        {
            var tilesToRemove = _cache.Values
                .OrderBy(t => t.LastAccessed)
                .ThenBy(t => t.AccessCount)
                .Take(count)
                .ToList();

            foreach (var tile in tilesToRemove)
            {
                RemoveTile(tile.Uri);
            }
        }

        private long GetTotalCacheSize()
        {
            return _cache.Values.Sum(t => t.FileSize);
        }

        public void ClearCache()
        {
            var tilesToRemove = _cache.Keys.ToList();
            foreach (var uri in tilesToRemove)
            {
                RemoveTile(uri);
            }
        }

        public CacheStatistics GetStatistics()
        {
            return new CacheStatistics
            {
                TileCount = _cache.Count,
                TotalSizeBytes = GetTotalCacheSize(),
                MaxCacheSize = _maxCacheSize,
                MaxCacheSizeBytes = _maxCacheSizeBytes,
                HitRate = CalculateHitRate()
            };
        }

        private double CalculateHitRate()
        {
            var totalAccesses = _cache.Values.Sum(t => t.AccessCount);
            return totalAccesses > 0 ? (double)_cache.Count / totalAccesses : 0.0;
        }
    }

    public class CachedTile
    {
        public string Uri { get; set; }
        public string FilePath { get; set; }
        public DateTime LastAccessed { get; set; }
        public long FileSize { get; set; }
        public int AccessCount { get; set; }
    }

    public class CacheStatistics
    {
        public int TileCount { get; set; }
        public long TotalSizeBytes { get; set; }
        public int MaxCacheSize { get; set; }
        public long MaxCacheSizeBytes { get; set; }
        public double HitRate { get; set; }
    }
}
