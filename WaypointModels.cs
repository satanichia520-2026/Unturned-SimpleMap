using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimpleMap
{
    public sealed class WaypointColorPreset
    {
        public string Label { get; }
        public string Hex { get; }
        public Color Color { get; }

        public WaypointColorPreset(string label, string hex, Color color)
        {
            Label = label;
            Hex = hex;
            Color = color;
        }
    }

    public sealed class WaypointItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "新路径点";
        public string ColorHex { get; set; } = "#35CFF2";
        public string Group { get; set; } = "general";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public bool Visible { get; set; } = true;
        public bool Favorite { get; set; } = false;
        public long CreatedAtUnixSeconds { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        public Vector3 ToWorldPosition() => new Vector3(X, Y, Z);
    }

    public sealed class DeathPointData
    {
        public bool HasDeathPoint { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public bool Visible { get; set; } = true;
        public long TimestampUnixSeconds { get; set; }

        public Vector3 ToWorldPosition() => new Vector3(X, Y, Z);
    }

    public sealed class MapWaypointFile
    {
        public int SchemaVersion { get; set; } = 1;
        public string MapName { get; set; } = string.Empty;
        public DeathPointData DeathPoint { get; set; } = new DeathPointData();
        public List<WaypointItem> Waypoints { get; set; } = new List<WaypointItem>();
    }

    public static class WaypointPresets
    {
        public static readonly WaypointColorPreset[] Colors =
        {
            new WaypointColorPreset("天蓝", "#35CFF2", new Color(0.21f, 0.81f, 0.95f)),
            new WaypointColorPreset("翠绿", "#57C96B", new Color(0.34f, 0.79f, 0.42f)),
            new WaypointColorPreset("暖黄", "#F2C94C", new Color(0.95f, 0.79f, 0.30f)),
            new WaypointColorPreset("珊瑚红", "#EB5757", new Color(0.92f, 0.34f, 0.34f)),
            new WaypointColorPreset("橙色", "#F2994A", new Color(0.95f, 0.60f, 0.29f)),
            new WaypointColorPreset("紫罗兰", "#B07BFF", new Color(0.69f, 0.48f, 1.00f)),
            new WaypointColorPreset("粉红", "#FF6FB5", new Color(1.00f, 0.44f, 0.71f)),
            new WaypointColorPreset("纯白", "#FFFFFF", Color.white)
        };

        public static readonly string[] GroupIds = { "general", "base", "resources", "danger" };
        public static readonly string[] GroupLabels = { "常用", "基地", "物资", "危险" };

        public static string GetGroupDisplayName(string groupId)
        {
            for (int i = 0; i < GroupIds.Length; i++)
            {
                if (string.Equals(GroupIds[i], groupId, StringComparison.OrdinalIgnoreCase))
                {
                    return GroupLabels[i];
                }
            }

            return string.IsNullOrWhiteSpace(groupId) ? "常用" : groupId;
        }

        public static Color ParseColor(string hex)
        {
            if (TryParseHexColor(hex, out Color parsed))
            {
                return parsed;
            }

            return Colors[0].Color;
        }

        private static bool TryParseHexColor(string hex, out Color color)
        {
            color = default;
            if (string.IsNullOrWhiteSpace(hex))
            {
                return false;
            }

            ReadOnlySpan<char> span = hex.AsSpan().Trim();
            if (span.Length > 0 && span[0] == '#')
            {
                span = span.Slice(1);
            }

            if (span.Length == 6 || span.Length == 8)
            {
                if (!TryParseHexByte(span[0], span[1], out byte r)
                    || !TryParseHexByte(span[2], span[3], out byte g)
                    || !TryParseHexByte(span[4], span[5], out byte b))
                {
                    return false;
                }

                byte a = 255;
                if (span.Length == 8 && !TryParseHexByte(span[6], span[7], out a))
                {
                    return false;
                }

                color = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
                return true;
            }

            if (span.Length == 3 || span.Length == 4)
            {
                if (!TryParseHexNibble(span[0], out int r)
                    || !TryParseHexNibble(span[1], out int g)
                    || !TryParseHexNibble(span[2], out int b))
                {
                    return false;
                }

                int a = 15;
                if (span.Length == 4 && !TryParseHexNibble(span[3], out a))
                {
                    return false;
                }

                color = new Color((r * 17) / 255f, (g * 17) / 255f, (b * 17) / 255f, (a * 17) / 255f);
                return true;
            }

            return false;
        }

        private static bool TryParseHexByte(char hi, char lo, out byte value)
        {
            if (TryParseHexNibble(hi, out int h) && TryParseHexNibble(lo, out int l))
            {
                value = (byte)((h << 4) | l);
                return true;
            }

            value = 0;
            return false;
        }

        private static bool TryParseHexNibble(char c, out int value)
        {
            if (c >= '0' && c <= '9') { value = c - '0'; return true; }
            if (c >= 'a' && c <= 'f') { value = c - 'a' + 10; return true; }
            if (c >= 'A' && c <= 'F') { value = c - 'A' + 10; return true; }
            value = 0;
            return false;
        }
    }
}
