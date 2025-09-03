using Newtonsoft.Json;
using Rhino.FileIO;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;

namespace EarthToRhino
{
    public static class WebAPI
    {
        public static string ApiKey { get; private set; }
        public static string Session { get; private set; }
        private static readonly HttpClient client = new HttpClient();


        public static void SetApiKey(string apiKey)
        {
            ApiKey = apiKey;
        }

        public static void SetSession(string session)
        {
            Session = session;
        }

        public static bool DownloadGLB(string partialUri, string filePath)
        {
            try
            {
                string finalUri = RoutesController.GetFullUri(partialUri);
                finalUri += $"?key={ApiKey}&session={Session}";

                HttpResponseMessage response = client.GetAsync(finalUri).Result;

                if (!response.IsSuccessStatusCode)
                {
                    return false;
                }

                var byteArray = response.Content.ReadAsByteArrayAsync().Result.ToArray();

                using (BinaryWriter writer = new BinaryWriter(new FileStream(filePath, FileMode.Create)))
                {
                    writer.Write(byteArray);
                }

                return true;
            }
            catch (Exception e)
            {
                return false;
            }
        }

        public static string GetFromPartialUri(string partialUri)
        {
            return Get(RoutesController.GetFullUri(partialUri), true);
        }

        public static string Get(string url, bool authenticated)
        {
            List<KeyValuePair<string, string>> queryParams = null;
            
            if (authenticated)
            {
                queryParams = new List<KeyValuePair<string, string>>()
                {
                    new KeyValuePair<string, string>("key", ApiKey)
                };
            }

            if (!RoutesController.IsRoot(url))
            {
                queryParams.Add(new KeyValuePair<string, string>("session", Session));
            }
            
            return Get(url, queryParams);
        }

        public static string Get(string url, List<KeyValuePair<string, string>> queryParams = null)
        {
            string finalUrl = url;

            if (queryParams != null)
            {
                if (!finalUrl.Contains("?"))
                {
                    finalUrl += "?";
                }

                foreach (KeyValuePair<string, string> queryParam in queryParams)
                {
                    finalUrl += $"&{queryParam.Key}={queryParam.Value}";
                }
            }

            HttpResponseMessage response = client.GetAsync(finalUrl).Result;
            string responseBody = response.Content.ReadAsStringAsync().Result;

            ResponseBodyDTO responseBodyDTO = JsonConvert.DeserializeObject<ResponseBodyDTO>(responseBody);

            if (!response.IsSuccessStatusCode) throw new Exception(responseBodyDTO.Error.Message);


            return responseBody;

        }

        public static async Task<List<string>> DownloadTilesBatchAsync(
            List<ChildDTO> tiles, 
            int maxConcurrency = 5)
        {
            var semaphore = new SemaphoreSlim(maxConcurrency);
            var downloadTasks = tiles.Where(tile => tile.Content != null && !string.IsNullOrEmpty(tile.Content.Uri))
                .Select(async tile =>
                {
                    await semaphore.WaitAsync();
                    try
                    {
                        string filename = Utilities.GenerateHash(tile.Content.Uri.Split('/').Last()) + ".glb";
                        string fullpath = Path.Combine(PathController.TempFolder, filename);
                        
                        var success = await DownloadGLBAsync(tile.Content.Uri, fullpath);
                        return success ? fullpath : null;
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                });

            var results = await Task.WhenAll(downloadTasks);
            return results.Where(path => !string.IsNullOrEmpty(path)).ToList();
        }

        public static async Task<bool> DownloadGLBAsync(string partialUri, string filePath)
        {
            try
            {
                string finalUri = RoutesController.GetFullUri(partialUri);
                finalUri += $"?key={ApiKey}&session={Session}";

                var response = await client.GetAsync(finalUri);

                if (!response.IsSuccessStatusCode)
                {
                    return false;
                }

                var byteArray = await response.Content.ReadAsByteArrayAsync();

                using (var fileStream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
                {
                    await fileStream.WriteAsync(byteArray, 0, byteArray.Length);
                }

                return true;
            }
            catch (Exception e)
            {
                return false;
            }
        }

        public static async Task<string> GetFromPartialUriAsync(string partialUri)
        {
            return await GetAsync(RoutesController.GetFullUri(partialUri), true);
        }

        public static async Task<string> GetAsync(string url, bool authenticated)
        {
            List<KeyValuePair<string, string>> queryParams = null;
            
            if (authenticated)
            {
                queryParams = new List<KeyValuePair<string, string>>()
                {
                    new KeyValuePair<string, string>("key", ApiKey)
                };
            }

            if (!RoutesController.IsRoot(url))
            {
                queryParams.Add(new KeyValuePair<string, string>("session", Session));
            }
            
            return await GetAsync(url, queryParams);
        }

        public static async Task<string> GetAsync(string url, List<KeyValuePair<string, string>> queryParams = null)
        {
            string finalUrl = url;

            if (queryParams != null)
            {
                if (!finalUrl.Contains("?"))
                {
                    finalUrl += "?";
                }

                foreach (KeyValuePair<string, string> queryParam in queryParams)
                {
                    finalUrl += $"&{queryParam.Key}={queryParam.Value}";
                }
            }

            HttpResponseMessage response = await client.GetAsync(finalUrl);
            string responseBody = await response.Content.ReadAsStringAsync();

            ResponseBodyDTO responseBodyDTO = JsonConvert.DeserializeObject<ResponseBodyDTO>(responseBody);

            if (!response.IsSuccessStatusCode) throw new Exception(responseBodyDTO.Error.Message);

            return responseBody;
        }


    }
}
