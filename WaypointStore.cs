using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    public sealed class WaypointStore
    {
        private readonly string waypointsDir;
        private string currentFilePath;
        private string currentScopeId = string.Empty;
        private MapWaypointFile data = new MapWaypointFile();
        private WaypointItem lastDeletedWaypoint;

        public event System.Action Changed;

        public string CurrentMapName => data.MapName;
        public string CurrentScopeId => currentScopeId;
        public DeathPointData DeathPoint => data.DeathPoint;
        public IReadOnlyList<WaypointItem> Waypoints => data.Waypoints;
        public bool CanUndoDelete => lastDeletedWaypoint != null;

        public WaypointStore(string moduleDirectory)
        {
            waypointsDir = Path.Combine(moduleDirectory ?? ".", "waypoints");
        }

        public void LoadForMap(string mapName, string serverScopeId = null)
        {
            lastDeletedWaypoint = null;
            string safeMapName = SanitizeFileSegment(string.IsNullOrWhiteSpace(mapName) ? "UnknownMap" : mapName);
            currentScopeId = string.IsNullOrWhiteSpace(serverScopeId) ? string.Empty : SanitizeFileSegment(serverScopeId.Trim());

            if (string.IsNullOrEmpty(currentScopeId))
            {
                // Singleplayer / host keeps legacy root waypoints_<map>.json for 100% backwards compatibility.
                currentFilePath = Path.Combine(waypointsDir, $"waypoints_{safeMapName}.json");
            }
            else
            {
                currentFilePath = Path.Combine(waypointsDir, "servers", currentScopeId, $"waypoints_{safeMapName}.json");
            }

            if (!File.Exists(currentFilePath))
            {
                data = new MapWaypointFile
                {
                    MapName = mapName ?? string.Empty,
                    DeathPoint = new DeathPointData(),
                    Waypoints = new List<WaypointItem>()
                };
                Changed?.Invoke();
                return;
            }

            try
            {
                string json = File.ReadAllText(currentFilePath);
                MapWaypointFile loaded = JsonConvert.DeserializeObject<MapWaypointFile>(json);
                if (loaded == null)
                {
                    loaded = new MapWaypointFile { MapName = mapName ?? string.Empty };
                }

                if (loaded.DeathPoint == null)
                {
                    loaded.DeathPoint = new DeathPointData();
                }

                if (loaded.Waypoints == null)
                {
                    loaded.Waypoints = new List<WaypointItem>();
                }

                loaded.MapName = mapName ?? loaded.MapName ?? string.Empty;
                data = loaded;
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[SimpleMap] Failed to load waypoints from {currentFilePath}, backing up corrupted file.");
                TryBackupCorruptedFile(currentFilePath);
                data = new MapWaypointFile
                {
                    MapName = mapName ?? string.Empty,
                    DeathPoint = new DeathPointData(),
                    Waypoints = new List<WaypointItem>()
                };
            }

            Changed?.Invoke();
        }

        public WaypointItem AddWaypoint(string name, Vector3 worldPos, string colorHex, string group)
        {
            string trimmedName = string.IsNullOrWhiteSpace(name) ? "新路径点" : name.Trim();
            if (trimmedName.Length > 40)
            {
                trimmedName = trimmedName.Substring(0, 40);
            }

            WaypointItem item = new WaypointItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = trimmedName,
                ColorHex = string.IsNullOrWhiteSpace(colorHex) ? "#35CFF2" : colorHex,
                Group = string.IsNullOrWhiteSpace(group) ? "general" : group,
                X = Mathf.Round(worldPos.x * 10f) / 10f,
                Y = Mathf.Round(worldPos.y * 10f) / 10f,
                Z = Mathf.Round(worldPos.z * 10f) / 10f,
                Visible = true,
                Favorite = false,
                CreatedAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };

            data.Waypoints.Add(item);
            Save();
            Changed?.Invoke();
            return item;
        }

        public void ToggleVisible(string id)
        {
            WaypointItem item = FindById(id);
            if (item == null)
            {
                return;
            }

            item.Visible = !item.Visible;
            Save();
            Changed?.Invoke();
        }

        public void ToggleFavorite(string id)
        {
            WaypointItem item = FindById(id);
            if (item == null)
            {
                return;
            }

            item.Favorite = !item.Favorite;
            Save();
            Changed?.Invoke();
        }

        public bool UpdateWaypoint(string id, string newName, string newColorHex, string newGroup)
        {
            WaypointItem item = FindById(id);
            if (item == null)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(newName))
            {
                string trimmed = newName.Trim();
                if (trimmed.Length > 40)
                {
                    trimmed = trimmed.Substring(0, 40);
                }
                item.Name = trimmed;
            }

            if (!string.IsNullOrWhiteSpace(newColorHex))
            {
                item.ColorHex = newColorHex.Trim();
            }

            if (!string.IsNullOrWhiteSpace(newGroup))
            {
                item.Group = newGroup.Trim();
            }

            Save();
            Changed?.Invoke();
            return true;
        }

        public bool DeleteWaypoint(string id)
        {
            for (int i = 0; i < data.Waypoints.Count; i++)
            {
                if (string.Equals(data.Waypoints[i].Id, id, StringComparison.Ordinal))
                {
                    lastDeletedWaypoint = data.Waypoints[i];
                    data.Waypoints.RemoveAt(i);
                    Save();
                    Changed?.Invoke();
                    return true;
                }
            }

            return false;
        }

        public bool UndoLastDelete()
        {
            if (lastDeletedWaypoint == null)
            {
                return false;
            }

            data.Waypoints.Add(lastDeletedWaypoint);
            lastDeletedWaypoint = null;
            Save();
            Changed?.Invoke();
            return true;
        }

        public void SetDeathPoint(Vector3 worldPos)
        {
            data.DeathPoint = new DeathPointData
            {
                HasDeathPoint = true,
                X = Mathf.Round(worldPos.x * 10f) / 10f,
                Y = Mathf.Round(worldPos.y * 10f) / 10f,
                Z = Mathf.Round(worldPos.z * 10f) / 10f,
                Visible = true,
                TimestampUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };

            Save();
            Changed?.Invoke();
        }

        public void ToggleDeathPointVisible()
        {
            if (!data.DeathPoint.HasDeathPoint)
            {
                return;
            }

            data.DeathPoint.Visible = !data.DeathPoint.Visible;
            Save();
            Changed?.Invoke();
        }

        public void ClearDeathPoint()
        {
            if (!data.DeathPoint.HasDeathPoint)
            {
                return;
            }

            data.DeathPoint = new DeathPointData();
            Save();
            Changed?.Invoke();
        }

        public WaypointItem PromoteDeathPointToWaypoint()
        {
            if (!data.DeathPoint.HasDeathPoint)
            {
                return null;
            }

            return AddWaypoint("上次死亡点", data.DeathPoint.ToWorldPosition(), "#EB5757", "danger");
        }

        private WaypointItem FindById(string id)
        {
            for (int i = 0; i < data.Waypoints.Count; i++)
            {
                if (string.Equals(data.Waypoints[i].Id, id, StringComparison.Ordinal))
                {
                    return data.Waypoints[i];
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
                string saveDir = Path.GetDirectoryName(currentFilePath);
                if (!string.IsNullOrEmpty(saveDir) && !Directory.Exists(saveDir))
                {
                    Directory.CreateDirectory(saveDir);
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
                UnturnedLog.exception(ex, $"[SimpleMap] Failed to save waypoints to {currentFilePath}");
            }
        }

        private static void TryBackupCorruptedFile(string path)
        {
            try
            {
                string backupPath = $"{path}.corrupt.{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.bak";
                File.Copy(path, backupPath, overwrite: true);
            }
            catch
            {
                // Best-effort backup.
            }
        }

        private static string SanitizeFileSegment(string raw)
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
