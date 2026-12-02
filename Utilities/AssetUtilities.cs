/*
 * Seralyth Menu  Utilities/AssetUtilities.cs
 * A community driven mod menu for Gorilla Tag with over 1000+ mods
 *
 * Copyright (C) 2026  Seralyth Software
 * https://github.com/Seralyth/Seralyth-Menu
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using Seralyth.Managers;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using UnityEngine;
using UnityEngine.Networking;
using static Seralyth.Utilities.FileUtilities;

namespace Seralyth.Utilities
{
    public class AssetUtilities
    {
        private static AssetBundle assetBundle;
        private static void LoadAssetBundle()
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{PluginInfo.ClientResourcePath}.seralythmenu"); // Change later once we get the Unity project
            if (stream != null)
                assetBundle = AssetBundle.LoadFromStream(stream);
            else
                LogManager.LogError("Failed to load assetbundle");
        }

        public static T LoadObject<T>(string assetName) where T : Object
        {
            if (assetBundle == null)
                LoadAssetBundle();

            T gameObject = Object.Instantiate(assetBundle.LoadAsset<T>(assetName));
            return gameObject;
        }

        public static T LoadAsset<T>(string assetName) where T : Object
        {
            if (assetBundle == null)
                LoadAssetBundle();

            T gameObject = assetBundle.LoadAsset(assetName) as T;
            return gameObject;
        }

        public static readonly Dictionary<string, AudioClip> audioFilePool = new Dictionary<string, AudioClip>();

        public static void LoadSoundFromFile(string fileName, System.Action<AudioClip> onLoaded)
        {
            CoroutineManager.instance.StartCoroutine(Load());

            IEnumerator Load()
            {
                if (audioFilePool.TryGetValue(fileName, out var cached) && cached != null)
                {
                    onLoaded?.Invoke(cached);
                    yield break;
                }

                string filePath = $"{GetGamePath()}/{PluginInfo.BaseDirectory}/{fileName}";
                string url = $"file://{filePath}";
                var handler = new DownloadHandlerAudioClip(url, GetAudioType(GetFileExtension(fileName)));

                using UnityWebRequest request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET, handler, null);

                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    LogManager.LogError($"Failed to load audio file '{fileName}': {request.error}\nPath: {url}");
                    onLoaded?.Invoke(null);
                    yield break;
                }

                AudioClip clip = handler.audioClip;

                if (clip != null)
                    audioFilePool[fileName] = clip;

                onLoaded?.Invoke(clip);
            }
        }

        public static void LoadSoundFromURL(string resourcePath, string fileName, System.Action<AudioClip> action = null)
        {
            CoroutineManager.instance.StartCoroutine(Load());

            IEnumerator Load()
            {
                string filePath = $"{PluginInfo.BaseDirectory}/{fileName}";
                string directory = Path.GetDirectoryName(filePath);

                if (!Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                if (File.Exists(filePath))
                {
                    LoadSoundFromFile(fileName, action);
                    yield break;
                }

                using UnityWebRequest request = UnityWebRequest.Get(resourcePath);
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    LogManager.LogError($"Failed to download {fileName}: {request.error}");
                    action?.Invoke(null);
                    yield break;
                }

                byte[] remoteData = request.downloadHandler.data;
                LogManager.Log("Downloaded " + fileName);
                File.WriteAllBytes(filePath, remoteData);

                if (action == null)
                    yield break;

                LoadSoundFromFile(fileName, action);
            }
        }

        public static readonly Dictionary<string, Texture2D> textureResourceDictionary = new Dictionary<string, Texture2D>();
        public static Texture2D LoadTextureFromResource(string resourcePath)
        {
            if (textureResourceDictionary.TryGetValue(resourcePath, out Texture2D existingTexture))
                return existingTexture;

            Texture2D texture = new Texture2D(2, 2);

            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourcePath);
            if (stream != null)
            {
                byte[] fileData = new byte[stream.Length];
                // ReSharper disable once MustUseReturnValue
                stream.Read(fileData, 0, (int)stream.Length);
                texture.LoadImage(fileData);
            }
            else
                LogManager.LogError("Failed to load texture from resource: " + resourcePath);

            textureResourceDictionary[resourcePath] = texture;

            return texture;
        }

        public static readonly Dictionary<string, Texture2D> textureUrlDictionary = new Dictionary<string, Texture2D>();
        public static Texture2D LoadTextureFromURL(string resourcePath, string fileName)
        {
            if (textureUrlDictionary.TryGetValue(resourcePath, out Texture2D existingTexture))
                return existingTexture;

            string filePath = $"{PluginInfo.BaseDirectory}/{fileName}";
            string directory = Path.GetDirectoryName(filePath);
            if (!Directory.Exists(directory))
                // ReSharper disable once AssignNullToNotNullAttribute
                Directory.CreateDirectory(directory);

            if (!File.Exists(filePath))
            {
                LogManager.Log("Downloading " + fileName);
                if (!TryDownloadFile(resourcePath, filePath))
                {
                    // Cache a blank texture so callers that run every frame don't retry the download every frame
                    Texture2D placeholder = new Texture2D(2, 2);
                    textureUrlDictionary[resourcePath] = placeholder;
                    return placeholder;
                }
            }

            Texture2D texture = LoadTextureFromFile(fileName);

            textureUrlDictionary[resourcePath] = texture;

            return texture;
        }

        /// <summary>
        /// Non-blocking version of <see cref="LoadTextureFromURL"/>. Use this for images that aren't bundled with the menu
        /// (player icons, server prompts), since the first download would otherwise freeze the game.
        /// <paramref name="onLoaded"/> is not called if the download fails.
        /// </summary>
        public static void LoadTextureFromURLAsync(string resourcePath, string fileName, System.Action<Texture2D> onLoaded)
        {
            if (textureUrlDictionary.TryGetValue(resourcePath, out Texture2D existingTexture))
            {
                onLoaded?.Invoke(existingTexture);
                return;
            }

            string filePath = $"{PluginInfo.BaseDirectory}/{fileName}";
            if (File.Exists(filePath))
            {
                Texture2D texture = LoadTextureFromFile(fileName);
                textureUrlDictionary[resourcePath] = texture;
                onLoaded?.Invoke(texture);
                return;
            }

            DownloadFileAsync(resourcePath, filePath, success =>
            {
                if (!success)
                    return;

                Texture2D texture = LoadTextureFromFile(fileName);
                textureUrlDictionary[resourcePath] = texture;
                onLoaded?.Invoke(texture);
            });
        }

        /// <summary>
        /// Downloads to a temporary file and only moves it into place once complete, so a failed download never leaves
        /// a partial file behind that later passes a File.Exists check.
        /// </summary>
        public static void DownloadFileAsync(string url, string filePath, System.Action<bool> onComplete = null, bool overwrite = false)
        {
            if (CoroutineManager.instance == null)
            {
                onComplete?.Invoke(TryDownloadFile(url, filePath, overwrite));
                return;
            }

            CoroutineManager.instance.StartCoroutine(Download());

            IEnumerator Download()
            {
                using UnityWebRequest request = UnityWebRequest.Get(url);
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    LogManager.LogError($"Failed to download {url}: {request.error}");
                    onComplete?.Invoke(false);
                    yield break;
                }

                bool written;
                try
                {
                    WriteFileAtomically(filePath, request.downloadHandler.data, overwrite);
                    written = true;
                }
                catch (System.Exception e)
                {
                    LogManager.LogError($"Failed to save {filePath}: {e.Message}");
                    written = false;
                }

                onComplete?.Invoke(written);
            }
        }

        private static bool TryDownloadFile(string url, string filePath, bool overwrite = false)
        {
            try
            {
                using WebClient client = new WebClient();
                WriteFileAtomically(filePath, client.DownloadData(url), overwrite);
                return true;
            }
            catch (System.Exception e)
            {
                LogManager.LogError($"Failed to download {url}: {e.Message}");
                return false;
            }
        }

        private static void WriteFileAtomically(string filePath, byte[] data, bool overwrite)
        {
            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            string tempPath = $"{filePath}.{System.Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tempPath, data);

            if (File.Exists(filePath))
            {
                if (overwrite)
                {
                    File.Copy(tempPath, filePath, true);
                    File.Delete(tempPath);
                }
                else
                    File.Delete(tempPath); // Another download of the same file finished first
            }
            else
                File.Move(tempPath, filePath);
        }

        public static readonly Dictionary<string, Texture2D> textureFileDirectory = new Dictionary<string, Texture2D>();
        public static Texture2D LoadTextureFromFile(string fileName)
        {
            if (textureFileDirectory.TryGetValue(fileName, out Texture2D existingTexture))
                return existingTexture;

            string filePath = $"{PluginInfo.BaseDirectory}/{fileName}";
            string directory = Path.GetDirectoryName(filePath);
            if (!Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            Texture2D texture = new Texture2D(2, 2);

            byte[] bytes = File.ReadAllBytes(filePath);
            texture.LoadImage(bytes);

            textureFileDirectory[fileName] = texture;

            return texture;
        }
    }
}
