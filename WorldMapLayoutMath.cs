using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Pure in-process viewport sizing, zoom stepping, and NaN-safe scroll-center math
    /// for the World Map Surface View and Depth View. Zero Glazier or Unity runtime side effects.
    /// </summary>
    internal static class WorldMapLayoutMath
    {
        public static Vector2 SanitizeNormalizedCenter(Vector2 raw, Vector2 fallback)
        {
            if (!float.IsNaN(raw.x) && !float.IsInfinity(raw.x)
                && !float.IsNaN(raw.y) && !float.IsInfinity(raw.y))
            {
                return new Vector2(Mathf.Clamp01(raw.x), Mathf.Clamp01(raw.y));
            }

            if (!float.IsNaN(fallback.x) && !float.IsInfinity(fallback.x)
                && !float.IsNaN(fallback.y) && !float.IsInfinity(fallback.y))
            {
                return new Vector2(Mathf.Clamp01(fallback.x), Mathf.Clamp01(fallback.y));
            }

            return new Vector2(0.5f, 0.5f);
        }

        public static Vector2 ComputeSurfaceContentSize(
            int screenWidth,
            int screenHeight,
            float uiScale,
            float mapAspectRatio,
            float bottomReservePx,
            int zoomMultiplier)
        {
            float safeScale = Mathf.Max(0.5f, uiScale);
            float logicalW = screenWidth / safeScale;
            float logicalH = screenHeight / safeScale;
            float aspect = Mathf.Clamp(mapAspectRatio, 0.25f, 4.0f);
            float viewW = Mathf.Max(320f, (logicalW * 0.6f) - 35f);
            float viewH = Mathf.Max(320f, logicalH - (100f + bottomReservePx));
            float baseH = Mathf.Min(viewH, viewW / aspect);
            float baseW = baseH * aspect;
            int zoom = Mathf.Max(1, zoomMultiplier);
            return new Vector2(baseW * zoom, baseH * zoom);
        }

        public static Vector2 ComputeDepthContentSize(
            int screenWidth,
            int screenHeight,
            float uiScale,
            float bottomReservePx,
            int depthZoom)
        {
            float safeScale = Mathf.Max(0.5f, uiScale);
            float logicalW = screenWidth / safeScale;
            float logicalH = screenHeight / safeScale;
            float viewW = Mathf.Max(320f, (logicalW * 0.6f) - 35f);
            float viewH = Mathf.Max(280f, logicalH - (134f + bottomReservePx));
            float baseSize = Mathf.Min(viewW, viewH);
            int zoom = Mathf.Clamp(depthZoom, 1, 8);
            return new Vector2(baseSize * zoom, baseSize * zoom);
        }

        public static int ComputeNextZoom(int currentZoom, int minZoom, int maxZoom, float scrollDelta)
        {
            if (Mathf.Abs(scrollDelta) < 0.01f)
            {
                return Mathf.Clamp(currentZoom, minZoom, maxZoom);
            }

            int next = scrollDelta > 0f ? currentZoom + 1 : currentZoom - 1;
            return Mathf.Clamp(next, minZoom, maxZoom);
        }

        public static bool IsCursorOverWorldMapViewport(Vector2 mousePosition, int screenWidth, int screenHeight)
        {
            return mousePosition.x <= screenWidth * 0.59f
                && mousePosition.y >= 110f
                && mousePosition.y <= screenHeight - 60f;
        }
    }
}
