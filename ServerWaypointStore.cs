using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    public sealed class ServerWaypointFile
    {
        public int SchemaVersion { get; set; } = 1;
        public string MapName { get; set; } = string.Empty;
        public List<ServerWaypointItem> Waypoints { get; set; } = new List<ServerWaypointItem>();
    }

    /// <summary>
    /// Server-side persistent store for public POIs (safezones, shops, event hubs, teleport points).
    /// Stored per map under &lt;ModuleDir&gt;/server_waypoints/server_waypoints_&lt;Map&gt;.json.
    /// </summary>
    internal sealed class ServerWaypointStore
    {
        private readonly string directoryPath;
        private string currentFilePath;
        private ServerWaypointFile data = new ServerWaypointFile();
        private int snapshotVersion = 1;

        public IReadOnlyList<ServerWaypointItem> Waypoints => data.Waypoints;
        public int SnapshotVersion => snapshotVersion;
        public string CurrentMapName => data.MapName;

        public ServerWaypointStore(string moduleDirectory)
        {
            directoryPath = Path.Combine(moduleDirectory ?? ".", "server_waypoints");
        }

        public void LoadForMap(string mapName)
        {
            string safeMap = SanitizeSegment(string.IsNullOrWhiteSpace(mapName) ? "UnknownMap" : mapName);
            currentFilePath = Path.Combine(directoryPath, $"server_waypoints_{safeMap}.json");
            snapshotVersion++;

            if (!File.Exists(currentFilePath))
            {
                data = new ServerWaypointFile
                {
                    MapName = mapName ?? string.Empty,
                    Waypoints = new List<ServerWaypointItem>()
                };
                return;
            }

            try
            {
                string json = File.ReadAllText(currentFilePath);
                ServerWaypointFile loaded = JsonConvert.DeserializeObject<ServerWaypointFile>(json);
                if (loaded == null)
                {
                    loaded = new ServerWaypointFile { MapName = mapName ?? string.Empty };
                }

                if (loaded.Waypoints == null)
                {
                    loaded.Waypoints = new List<ServerWaypointItem>();
                }

                for (int i = 0; i < loaded.Waypoints.Count; i++)
                {
                    ServerWaypointItem item = loaded.Waypoints[i];
                    if (item == null) continue;
                    if (string.IsNullOrWhiteSpace(item.Id))
                    {
                        item.Id = $"poi_{i + 1}";
                    }
                    item.Id = SimpleMapProtocol.SanitizeToken(item.Id, 24);
                    item.Name = SimpleMapProtocol.SanitizeToken(item.Name, 32);
                    if (string.IsNullOrWhiteSpace(item.Name)) item.Name = $"POI #{i + 1}";
                    item.Group = string.IsNullOrWhiteSpace(item.Group) ? "poi" : SimpleMapProtocol.SanitizeToken(item.Group, 16);
                    item.ColorHex = string.IsNullOrWhiteSpace(item.ColorHex) ? "#F2C94C" : item.ColorHex.Trim();
                }

                loaded.MapName = mapName ?? loaded.MapName ?? string.Empty;
                data = loaded;
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[SimpleMap] Failed to load server waypoints from {currentFilePath}.");
                data = new ServerWaypointFile
                {
                    MapName = mapName ?? string.Empty,
                    Waypoints = new List<ServerWaypointItem>()
                };
            }
        }

        public ServerWaypointItem AddOrUpdatePoi(string name, Vector3 pos, string group, string colorHex, bool canTeleport)
        {
            string cleanName = SimpleMapProtocol.SanitizeToken(name, 32);
            if (string.IsNullOrWhiteSpace(cleanName))
            {
                cleanName = $"地标 #{data.Waypoints.Count + 1}";
            }

            string cleanGroup = string.IsNullOrWhiteSpace(group) ? "poi" : SimpleMapProtocol.SanitizeToken(group, 16);
            string cleanColor = string.IsNullOrWhiteSpace(colorHex) ? "#F2C94C" : colorHex.Trim();

            ServerWaypointItem existing = FindByNameOrId(cleanName);
            if (existing != null)
            {
                existing.X = Mathf.Round(pos.x * 10f) / 10f;
                existing.Y = Mathf.Round(pos.y * 10f) / 10f;
                existing.Z = Mathf.Round(pos.z * 10f) / 10f;
                existing.Group = cleanGroup;
                existing.ColorHex = cleanColor;
                existing.CanTeleport = canTeleport;
                snapshotVersion++;
                Save();
                return existing;
            }

            ServerWaypointItem item = new ServerWaypointItem
            {
                Id = "p" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = cleanName,
                Group = cleanGroup,
                ColorHex = cleanColor,
                X = Mathf.Round(pos.x * 10f) / 10f,
                Y = Mathf.Round(pos.y * 10f) / 10f,
                Z = Mathf.Round(pos.z * 10f) / 10f,
                CanTeleport = canTeleport
            };

            data.Waypoints.Add(item);
            snapshotVersion++;
            Save();
            return item;
        }

        public bool RemovePoi(string nameOrId, out string removedName)
        {
            removedName = null;
            if (string.IsNullOrWhiteSpace(nameOrId))
            {
                return false;
            }

            string q = nameOrId.Trim();
            for (int i = 0; i < data.Waypoints.Count; i++)
            {
                ServerWaypointItem item = data.Waypoints[i];
                if (string.Equals(item.Id, q, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Name, q, StringComparison.OrdinalIgnoreCase))
                {
                    removedName = item.Name;
                    data.Waypoints.RemoveAt(i);
                    snapshotVersion++;
                    Save();
                    return true;
                }
            }

            return false;
        }

        public ServerWaypointItem FindById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            for (int i = 0; i < data.Waypoints.Count; i++)
            {
                if (string.Equals(data.Waypoints[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return data.Waypoints[i];
                }
            }
            return null;
        }

        public ServerWaypointItem FindByNameOrId(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return null;
            string q = query.Trim();
            for (int i = 0; i < data.Waypoints.Count; i++)
            {
                ServerWaypointItem item = data.Waypoints[i];
                if (string.Equals(item.Id, q, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Name, q, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }
            return null;
        }

        private void Save()
        {
            if (string.IsNullOrEmpty(currentFilePath))
            {
                return;
            }

            try
            {
                if (!Directory.Exists(directoryPath))
                {
                    Directory.CreateDirectory(directoryPath);
                }

                string tempPath = currentFilePath + ".tmp";
                string json = JsonConvert.SerializeObject(data, Formatting.Indented);
                File.WriteAllText(tempPath, json);
                if (File.Exists(currentFilePath))
                {
                    File.Delete(currentFilePath);
                }
                File.Move(tempPath, currentFilePath);
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[SimpleMap] Failed to save server waypoints to {currentFilePath}");
            }
        }

        private static string SanitizeSegment(string raw)
        {
            StringBuilder sb = new StringBuilder(raw.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                bool isInvalid = ch == ' ' || ch == '.' || Array.IndexOf(invalid, ch) >= 0;
                sb.Append(isInvalid ? '_' : ch);
            }

            return sb.Length > 0 ? sb.ToString() : "UnknownMap";
        }
    }
}
