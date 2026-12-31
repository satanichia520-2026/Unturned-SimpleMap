using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    public sealed class SimpleMapConfig
    {
        public static readonly string[] ValidShapes = { "Circle", "Square" };
        public static readonly string[] ValidCorners =
        {
            "TopRight", "TopLeft", "TopCenter",
            "BottomRight", "BottomLeft", "BottomCenter"
        };
        public static readonly string[] ValidDepthModes = { "Auto", "Always", "Off" };
        public static readonly string[] ValidDepthEngines = { "Camera", "Sonar" };

        // Minimap settings
        public bool MinimapEnabled { get; set; } = true;
        public string MinimapShape { get; set; } = "Circle";
        public string MinimapCorner { get; set; } = "TopRight";
        public int MinimapSize { get; set; } = 176;
        public int MinimapPlayerArrowSize { get; set; } = 24;
        public int MinimapMargin { get; set; } = 14;
        public float MinimapZoom { get; set; } = 2.5f;
        public bool MinimapRotateWithPlayer { get; set; } = false;
        public bool MinimapUseSatellite { get; set; } = true;
        public float MinimapOpacity { get; set; } = 0.92f;
        public bool ShowCardinals { get; set; } = true;
        public bool ShowCoordinates { get; set; } = true;
        public bool ShowLocationName { get; set; } = true;
        public bool ShowWaypointEdgeIndicators { get; set; } = true;
        public bool ShowOutOfBoundsGrid { get; set; } = true;
        public bool EnableArrowKeyAdjust { get; set; } = true;

        // Depth / cave / indoor minimap & world-map settings (both Camera and Sonar engines supported)
        public string DepthMapMode { get; set; } = "Auto";
        public string DepthMapEngine { get; set; } = "Camera";
        public int DepthRangeMeters { get; set; } = 120;
        public int DepthCameraFps { get; set; } = 12;
        public bool DepthRadarLayering { get; set; } = true;

        // Minimap keybinds (KeyCode names, or "None" to unbind)
        public string MinimapZoomOutKey { get; set; } = "LeftBracket";
        public string MinimapZoomInKey { get; set; } = "RightBracket";
        public string MinimapToggleStyleKey { get; set; } = "Backslash";

        // World Map (M) settings
        public bool OptimizeWorldMapLayout { get; set; } = true;
        public bool WorldMapScrollWheelZoom { get; set; } = true;
        public bool UnlockMapWithoutItem { get; set; } = true;
        public bool WorldMapShowWaypoints { get; set; } = true;

        // Radar settings
        public bool ShowZombies { get; set; } = true;
        public bool ShowAnimals { get; set; } = true;
        public bool ShowVehicles { get; set; } = true;
        public bool ShowPlayersAndNpcs { get; set; } = true;
        public bool ShowAirdrops { get; set; } = true;
        public int RadarRangeMeters { get; set; } = 120;
        public bool WorldMapRadarFullMap { get; set; } = true;

        // Waypoints & death point settings
        public bool ShowWorldWaypointBeacons { get; set; } = true;
        public bool AutoRecordDeathPoint { get; set; } = true;

        public void ClampInPlace()
        {
            if (!IsInList(MinimapShape, ValidShapes))
            {
                MinimapShape = "Circle";
            }

            if (!IsInList(MinimapCorner, ValidCorners))
            {
                MinimapCorner = "TopRight";
            }

            if (!IsInList(DepthMapMode, ValidDepthModes))
            {
                DepthMapMode = "Auto";
            }

            if (!IsInList(DepthMapEngine, ValidDepthEngines))
            {
                DepthMapEngine = "Camera";
            }

            MinimapSize = Mathf.Clamp(MinimapSize, 64, 640);
            MinimapPlayerArrowSize = Mathf.Clamp(MinimapPlayerArrowSize, 12, 44);
            MinimapMargin = Mathf.Clamp(MinimapMargin, 0, 64);
            MinimapZoom = Mathf.Clamp(MinimapZoom, 0.5f, 12.0f);
            MinimapOpacity = Mathf.Clamp(MinimapOpacity, 0.2f, 1.0f);
            DepthRangeMeters = Mathf.Clamp(DepthRangeMeters, 30, 400);
            DepthCameraFps = Mathf.Clamp(DepthCameraFps, 4, 30);
            RadarRangeMeters = Mathf.Clamp(RadarRangeMeters, 20, 500);

            MinimapZoomOutKey = NormalizeKeyName(MinimapZoomOutKey, "LeftBracket");
            MinimapZoomInKey = NormalizeKeyName(MinimapZoomInKey, "RightBracket");
            MinimapToggleStyleKey = NormalizeKeyName(MinimapToggleStyleKey, "Backslash");
        }

        [JsonIgnore]
        public bool IsCircle => string.Equals(MinimapShape, "Circle", StringComparison.OrdinalIgnoreCase);

        public static KeyCode ParseKeyCode(string raw, KeyCode fallback = KeyCode.None)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return fallback;
            }

            string trimmed = raw.Trim();
            if (trimmed == "[") return KeyCode.LeftBracket;
            if (trimmed == "]") return KeyCode.RightBracket;
            if (trimmed == "\\") return KeyCode.Backslash;
            if (trimmed == "-") return KeyCode.Minus;
            if (trimmed == "=" || trimmed == "+") return KeyCode.Equals;

            if (Enum.TryParse(trimmed, ignoreCase: true, out KeyCode parsed))
            {
                return parsed;
            }

            return fallback;
        }

        public static string NormalizeKeyName(string raw, string fallbackName)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return fallbackName;
            }

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
            {
                return "None";
            }

            KeyCode code = ParseKeyCode(trimmed, KeyCode.None);
            return code == KeyCode.None ? fallbackName : code.ToString();
        }

        public static string FormatKeyDisplay(string raw)
        {
            KeyCode code = ParseKeyCode(raw, KeyCode.None);
            switch (code)
            {
                case KeyCode.None:
                    return "未绑定";
                case KeyCode.LeftBracket:
                    return "[ (LeftBracket)";
                case KeyCode.RightBracket:
                    return "] (RightBracket)";
                case KeyCode.Backslash:
                    return "\\ (Backslash)";
                case KeyCode.Minus:
                    return "- (Minus)";
                case KeyCode.Equals:
                    return "= (Equals)";
                case KeyCode.Semicolon:
                    return "; (Semicolon)";
                case KeyCode.Quote:
                    return "' (Quote)";
                case KeyCode.Comma:
                    return ", (Comma)";
                case KeyCode.Period:
                    return ". (Period)";
                case KeyCode.Slash:
                    return "/ (Slash)";
                case KeyCode.BackQuote:
                    return "` (BackQuote)";
                default:
                    return code.ToString();
            }
        }

        public static SimpleMapConfig LoadOrCreate(string filePath)
        {
            SimpleMapConfig defaults = new SimpleMapConfig();
            if (string.IsNullOrEmpty(filePath))
            {
                return defaults;
            }

            try
            {
                if (!File.Exists(filePath))
                {
                    Save(filePath, defaults);
                    return defaults;
                }

                string json = File.ReadAllText(filePath);
                SimpleMapConfig loaded = JsonConvert.DeserializeObject<SimpleMapConfig>(json);
                if (loaded == null)
                {
                    return defaults;
                }

                loaded.ClampInPlace();

                // Seamlessly migrate legacy BigMap* keys to WorldMap* while preserving all existing user values.
                bool migratedLegacyKeys = false;
                try
                {
                    JObject rawObj = JObject.Parse(json);
                    migratedLegacyKeys |= MigrateLegacyBool(rawObj, "OptimizeBigMapLayout", "OptimizeWorldMapLayout", v => loaded.OptimizeWorldMapLayout = v);
                    migratedLegacyKeys |= MigrateLegacyBool(rawObj, "BigMapScrollWheelZoom", "WorldMapScrollWheelZoom", v => loaded.WorldMapScrollWheelZoom = v);
                    migratedLegacyKeys |= MigrateLegacyBool(rawObj, "BigMapShowWaypoints", "WorldMapShowWaypoints", v => loaded.WorldMapShowWaypoints = v);
                    migratedLegacyKeys |= MigrateLegacyBool(rawObj, "BigMapRadarFullMap", "WorldMapRadarFullMap", v => loaded.WorldMapRadarFullMap = v);
                }
                catch
                {
                    // Ignore malformed legacy check; fallback to standard deserialized values.
                }

                // Auto-migrate newly added or renamed config keys onto disk while preserving all existing user values.
                if (migratedLegacyKeys
                    || json.IndexOf("\"MinimapPlayerArrowSize\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"MinimapZoomOutKey\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"MinimapZoomInKey\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"MinimapToggleStyleKey\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"ShowAirdrops\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"ShowOutOfBoundsGrid\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"DepthMapMode\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"DepthMapEngine\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"DepthRangeMeters\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"DepthCameraFps\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"DepthRadarLayering\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"OptimizeWorldMapLayout\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"WorldMapScrollWheelZoom\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"WorldMapShowWaypoints\"", StringComparison.OrdinalIgnoreCase) < 0
                    || json.IndexOf("\"WorldMapRadarFullMap\"", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    Save(filePath, loaded);
                }

                return loaded;
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[SimpleMap] Failed to load config from {filePath}, using defaults.");
                return defaults;
            }
        }

        public static void Save(string filePath, SimpleMapConfig config)
        {
            if (string.IsNullOrEmpty(filePath) || config == null)
            {
                return;
            }

            try
            {
                config.ClampInPlace();
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tempPath = filePath + ".tmp";
                string json = JsonConvert.SerializeObject(config, Formatting.Indented);
                File.WriteAllText(tempPath, json);
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
                File.Move(tempPath, filePath);
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[SimpleMap] Failed to save config to {filePath}");
            }
        }

        private static bool MigrateLegacyBool(JObject obj, string oldKey, string newKey, System.Action<bool> apply)
        {
            JToken oldToken = obj.GetValue(oldKey, StringComparison.OrdinalIgnoreCase);
            if (oldToken == null)
            {
                return false;
            }

            if (obj.GetValue(newKey, StringComparison.OrdinalIgnoreCase) == null && oldToken.Type == JTokenType.Boolean)
            {
                apply(oldToken.Value<bool>());
            }

            return true;
        }

        private static bool IsInList(string value, string[] list)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
