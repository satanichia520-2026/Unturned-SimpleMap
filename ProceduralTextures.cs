using System;
using UnityEngine;

namespace SimpleMap
{
    internal sealed class ProceduralTextures : IDisposable
    {
        public Texture2D CircleMaskTexture { get; private set; }
        public Sprite CircleMaskSprite { get; private set; }

        public Texture2D SquareMaskTexture { get; private set; }
        public Sprite SquareMaskSprite { get; private set; }

        public Texture2D CircleRingTexture { get; private set; }
        public Sprite CircleRingSprite { get; private set; }

        public Texture2D SquareBorderTexture { get; private set; }
        public Sprite SquareBorderSprite { get; private set; }

        public Texture2D DotTexture { get; private set; }
        public Sprite DotSprite { get; private set; }

        public Texture2D ArrowTexture { get; private set; }
        public Sprite ArrowSprite { get; private set; }

        public Texture2D DeathCrossTexture { get; private set; }
        public Sprite DeathCrossSprite { get; private set; }

        public Texture2D PlaneTexture { get; private set; }
        public Sprite PlaneSprite { get; private set; }

        public Texture2D AirdropCrateTexture { get; private set; }
        public Sprite AirdropCrateSprite { get; private set; }

        public Texture2D PulseRingTexture { get; private set; }
        public Sprite PulseRingSprite { get; private set; }

        public Texture2D DashLineTexture { get; private set; }
        public Sprite DashLineSprite { get; private set; }

        public Texture2D OutOfBoundsGridTexture { get; private set; }

        public ProceduralTextures()
        {
            CircleMaskTexture = CreateCircleMask(512);
            CircleMaskSprite = CreateSprite(CircleMaskTexture);

            SquareMaskTexture = CreateSolidWhite(16);
            SquareMaskSprite = CreateSprite(SquareMaskTexture);

            CircleRingTexture = CreateCircleRing(512, 7.0f);
            CircleRingSprite = CreateSprite(CircleRingTexture);

            SquareBorderTexture = CreateSquareBorder(256, 3);
            SquareBorderSprite = CreateSprite(SquareBorderTexture);

            DotTexture = CreateOutlinedDot(24);
            DotSprite = CreateSprite(DotTexture);

            ArrowTexture = CreateDirectionalArrow(64);
            ArrowSprite = CreateSprite(ArrowTexture);

            DeathCrossTexture = CreateDeathCross(28);
            DeathCrossSprite = CreateSprite(DeathCrossTexture);

            PlaneTexture = CreateTransportPlaneIcon(64);
            PlaneSprite = CreateSprite(PlaneTexture);

            AirdropCrateTexture = CreateAirdropParachuteIcon(64);
            AirdropCrateSprite = CreateSprite(AirdropCrateTexture);

            PulseRingTexture = CreateSignalPulseRing(128);
            PulseRingSprite = CreateSprite(PulseRingTexture);

            DashLineTexture = CreateFlightDash(16, 32);
            DashLineSprite = CreateSprite(DashLineTexture);

            OutOfBoundsGridTexture = CreateOutOfBoundsGrid(64);
        }

        private static Sprite CreateSprite(Texture2D tex)
        {
            return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Texture2D CreateSolidWhite(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] pixels = new Color32[size * size];
            Color32 white = new Color32(255, 255, 255, 255);
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = white;
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateCircleMask(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float radius = half - 2.0f;

            for (int y = 0; y < size; y++)
            {
                float dy = y - half;
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dist = Mathf.Sqrt((dx * dx) + (dy * dy));
                    float alpha = Mathf.Clamp01((radius - dist) * 1.25f + 0.5f);
                    pixels[rowOffset + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateCircleRing(int size, float thickness)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float outerRadius = half - 1.0f;
            float innerRadius = outerRadius - thickness;

            for (int y = 0; y < size; y++)
            {
                float dy = y - half;
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dist = Mathf.Sqrt((dx * dx) + (dy * dy));
                    float outerMask = Mathf.Clamp01((outerRadius - dist) * 1.5f + 0.5f);
                    float innerMask = Mathf.Clamp01((dist - innerRadius) * 1.5f + 0.5f);
                    float alpha = outerMask * innerMask;
                    pixels[rowOffset + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateSquareBorder(int size, int thickness)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Point;

            Color32[] pixels = new Color32[size * size];
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 clear = new Color32(0, 0, 0, 0);

            for (int y = 0; y < size; y++)
            {
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x < thickness || y < thickness || x >= size - thickness || y >= size - thickness;
                    pixels[rowOffset + x] = isBorder ? white : clear;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateOutlinedDot(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float outerRadius = half - 1.0f;
            float innerRadius = outerRadius - 2.2f;

            for (int y = 0; y < size; y++)
            {
                float dy = y - half;
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dist = Mathf.Sqrt((dx * dx) + (dy * dy));
                    if (dist <= innerRadius)
                    {
                        pixels[rowOffset + x] = new Color32(255, 255, 255, 255);
                    }
                    else if (dist <= outerRadius)
                    {
                        float alpha = Mathf.Clamp01((outerRadius - dist) * 1.4f + 0.25f);
                        pixels[rowOffset + x] = new Color32(18, 18, 22, (byte)(alpha * 235f));
                    }
                    else
                    {
                        pixels[rowOffset + x] = new Color32(0, 0, 0, 0);
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateDirectionalArrow(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            // Compact directional chevron triangle pointing UP (+Y in Texture2D coordinates).
            Vector2 tip = new Vector2(size * 0.5f, size * 0.90f);
            Vector2 left = new Vector2(size * 0.16f, size * 0.14f);
            Vector2 right = new Vector2(size * 0.84f, size * 0.14f);
            Vector2 notch = new Vector2(size * 0.5f, size * 0.34f);

            for (int y = 0; y < size; y++)
            {
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    bool inside = PointInTriangle(p, tip, left, notch) || PointInTriangle(p, tip, notch, right);
                    if (inside)
                    {
                        float edgeDist = Mathf.Min(
                            DistToSegment(p, tip, left),
                            Mathf.Min(DistToSegment(p, tip, right),
                                Mathf.Min(DistToSegment(p, left, notch), DistToSegment(p, notch, right))));
                        float outlinePx = size * 0.065f;
                        pixels[rowOffset + x] = edgeDist < outlinePx
                            ? new Color32(18, 20, 24, 250)
                            : new Color32(255, 255, 255, 255);
                    }
                    else
                    {
                        pixels[rowOffset + x] = new Color32(0, 0, 0, 0);
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateDeathCross(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            Vector2 a1 = new Vector2(size * 0.2f, size * 0.2f);
            Vector2 a2 = new Vector2(size * 0.8f, size * 0.8f);
            Vector2 b1 = new Vector2(size * 0.2f, size * 0.8f);
            Vector2 b2 = new Vector2(size * 0.8f, size * 0.2f);

            for (int y = 0; y < size; y++)
            {
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    float d = Mathf.Min(DistToSegment(p, a1, a2), DistToSegment(p, b1, b2));
                    if (d <= 2.4f)
                    {
                        pixels[rowOffset + x] = new Color32(255, 255, 255, 255);
                    }
                    else if (d <= 4.0f)
                    {
                        pixels[rowOffset + x] = new Color32(24, 10, 10, 240);
                    }
                    else
                    {
                        pixels[rowOffset + x] = new Color32(0, 0, 0, 0);
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// Unturned-style flat minimalist top-down cargo plane silhouette pointing UP (+Y),
        /// rendered with SDF anti-aliasing and a crisp subtle dark outline.
        /// </summary>
        private static Texture2D CreateTransportPlaneIcon(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            float inv = 1f / size;

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) * inv; // 0=bottom, 1=top (nose)
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    // Mirror horizontally across center line for perfect symmetry
                    float nx = Mathf.Abs(((x + 0.5f) * inv) - 0.5f);
                    Vector2 p = new Vector2(nx, ny);

                    // Fuselage capsule (center body from tail 0.14 to nose 0.88)
                    float fuselage = SdCapsule(p, new Vector2(0f, 0.15f), new Vector2(0f, 0.85f), 0.068f);

                    // Nose taper slight rounding
                    float nose = Vector2.Distance(p, new Vector2(0f, 0.86f)) - 0.052f;

                    // Main swept cargo wings (broad transport wings around y = 0.50..0.60)
                    float wing = SdSegmentTapered(p, new Vector2(0.03f, 0.58f), new Vector2(0.42f, 0.45f), 0.072f, 0.034f);

                    // Twin wing-mounted turboprop engine nacelles (signature C-130 dropship silhouette)
                    float engineInner = SdCapsule(p, new Vector2(0.16f, 0.53f), new Vector2(0.16f, 0.63f), 0.028f);
                    float engineOuter = SdCapsule(p, new Vector2(0.28f, 0.49f), new Vector2(0.28f, 0.58f), 0.025f);

                    // Tailplane horizontal stabilizer
                    float tail = SdSegmentTapered(p, new Vector2(0.02f, 0.21f), new Vector2(0.21f, 0.14f), 0.045f, 0.022f);

                    float sdf = Mathf.Min(fuselage, Mathf.Min(nose, Mathf.Min(wing, Mathf.Min(tail, Mathf.Min(engineInner, engineOuter)))));
                    pixels[rowOffset + x] = ShadeOutlinedSdf(sdf * size, outlineWidthPx: 2.2f);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// Unturned-style flat minimalist parachute + supply crate silhouette (upright),
        /// matching Unturned's crisp white Glazier iconography with dark edge contrast.
        /// </summary>
        private static Texture2D CreateAirdropParachuteIcon(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            float inv = 1f / size;

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) * inv;
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = Mathf.Abs(((x + 0.5f) * inv) - 0.5f);
                    Vector2 p = new Vector2(nx, ny);

                    // 1. Parachute dome canopy (upper semicircle centered at (0, 0.57), radius 0.34, cut at y >= 0.57)
                    float domeCircle = Vector2.Distance(p, new Vector2(0f, 0.57f)) - 0.34f;
                    float domeBottomCut = 0.57f - ny;
                    float canopy = Mathf.Max(domeCircle, domeBottomCut);

                    // 2. Suspension cords (outer cord + center cord from canopy rim down to crate top)
                    float cordOuter = SdCapsule(p, new Vector2(0.30f, 0.57f), new Vector2(0.11f, 0.36f), 0.018f);
                    float cordInner = SdCapsule(p, new Vector2(0.11f, 0.57f), new Vector2(0.05f, 0.36f), 0.016f);

                    // 3. Supply crate box (centered at (0, 0.24), half-size 0.16 x 0.13)
                    float crate = SdBox(p - new Vector2(0f, 0.24f), new Vector2(0.16f, 0.125f)) - 0.015f;

                    float sdf = Mathf.Min(canopy, Mathf.Min(crate, Mathf.Min(cordOuter, cordInner)));
                    Color32 col = ShadeOutlinedSdf(sdf * size, outlineWidthPx: 2.0f);

                    // Subtle dark horizontal & vertical crate strap detail inside the white crate
                    if (crate * size < -2.2f)
                    {
                        bool onStrap = Mathf.Abs(ny - 0.24f) < 0.018f || nx < 0.018f;
                        if (onStrap)
                        {
                            col = new Color32(36, 40, 46, 230);
                        }
                    }

                    // Subtle canopy rib lines for readability
                    if (canopy * size < -2.2f && Mathf.Abs(nx - 0.12f) < 0.012f && ny > 0.58f && ny < 0.87f)
                    {
                        col = new Color32(42, 46, 52, 160);
                    }

                    pixels[rowOffset + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// Smooth radiating radar pulse ring texture used for the animated airdrop signal effect.
        /// </summary>
        private static Texture2D CreateSignalPulseRing(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float ringCenter = half * 0.86f;
            float outerHalfWidth = size * 0.032f;
            float innerTrailWidth = size * 0.14f;

            for (int y = 0; y < size; y++)
            {
                float dy = y - half;
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dist = Mathf.Sqrt((dx * dx) + (dy * dy));
                    float alpha;
                    if (dist >= ringCenter)
                    {
                        // Sharp outer edge of the expanding signal wave
                        alpha = Mathf.Clamp01(1f - ((dist - ringCenter) / outerHalfWidth));
                    }
                    else
                    {
                        // Soft trailing inner glow behind the wave crest
                        float t = Mathf.Clamp01(1f - ((ringCenter - dist) / innerTrailWidth));
                        alpha = t * t * 0.85f;
                    }

                    pixels[rowOffset + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// Rounded vertical dash segment for tactical flight-path lines.
        /// </summary>
        private static Texture2D CreateFlightDash(int width, int height)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[width * height];
            float halfW = (width - 1) * 0.5f;
            float halfH = (height - 1) * 0.5f;
            float radiusX = halfW - 2.0f;
            float radiusY = halfH - 2.0f;

            for (int y = 0; y < height; y++)
            {
                float dy = Mathf.Abs(y - halfH);
                int rowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    float dx = Mathf.Abs(x - halfW);
                    float d = SdBox(new Vector2(dx, dy), new Vector2(radiusX - 1.5f, radiusY - 1.5f)) - 1.5f;
                    pixels[rowOffset + x] = ShadeOutlinedSdf(d, outlineWidthPx: 1.6f);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// Subtle dark tactical coordinate grid tiled behind the minimap outside [0,1] map boundaries.
        /// </summary>
        private static Texture2D CreateOutOfBoundsGrid(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Point;

            Color32[] pixels = new Color32[size * size];
            Color32 bg = new Color32(13, 18, 24, 240);
            Color32 majorLine = new Color32(28, 38, 49, 245);
            Color32 minorLine = new Color32(19, 26, 34, 240);
            int half = size / 2;

            for (int y = 0; y < size; y++)
            {
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    if (x == 0 || y == 0)
                    {
                        pixels[rowOffset + x] = majorLine;
                    }
                    else if (x == half || y == half)
                    {
                        pixels[rowOffset + x] = minorLine;
                    }
                    else
                    {
                        pixels[rowOffset + x] = bg;
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Color32 ShadeOutlinedSdf(float distPx, float outlineWidthPx)
        {
            if (distPx <= -0.6f)
            {
                return new Color32(255, 255, 255, 255);
            }

            if (distPx <= 0.6f)
            {
                float t = Mathf.InverseLerp(-0.6f, 0.6f, distPx);
                byte rgb = (byte)Mathf.Lerp(255f, 20f, t);
                return new Color32(rgb, rgb, (byte)Mathf.Min(255, rgb + 4), 255);
            }

            if (distPx <= outlineWidthPx)
            {
                float alpha = Mathf.Clamp01(1f - Mathf.InverseLerp(outlineWidthPx - 1.0f, outlineWidthPx, distPx));
                return new Color32(18, 20, 24, (byte)(alpha * 235f));
            }

            return new Color32(0, 0, 0, 0);
        }

        private static float SdCapsule(Vector2 p, Vector2 a, Vector2 b, float r)
        {
            Vector2 pa = p - a;
            Vector2 ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(0.00001f, Vector2.Dot(ba, ba)));
            return (pa - (ba * h)).magnitude - r;
        }

        private static float SdSegmentTapered(Vector2 p, Vector2 a, Vector2 b, float ra, float rb)
        {
            Vector2 pa = p - a;
            Vector2 ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(0.00001f, Vector2.Dot(ba, ba)));
            float r = Mathf.Lerp(ra, rb, h);
            return (pa - (ba * h)).magnitude - r;
        }

        private static float SdBox(Vector2 p, Vector2 halfExtents)
        {
            Vector2 d = new Vector2(Mathf.Abs(p.x) - halfExtents.x, Mathf.Abs(p.y) - halfExtents.y);
            return new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f);
        }

        private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Sign(p, a, b);
            float d2 = Sign(p, b, c);
            float d3 = Sign(p, c, a);
            bool hasNeg = d1 < 0f || d2 < 0f || d3 < 0f;
            bool hasPos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(hasNeg && hasPos);
        }

        private static float Sign(Vector2 p1, Vector2 p2, Vector2 p3)
        {
            return (p1.x - p3.x) * (p2.y - p3.y) - (p2.x - p3.x) * (p1.y - p3.y);
        }

        private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 0.0001f)
            {
                return Vector2.Distance(p, a);
            }

            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return Vector2.Distance(p, a + (ab * t));
        }

        public void Dispose()
        {
            DestroyObj(CircleMaskSprite);
            DestroyObj(CircleMaskTexture);
            DestroyObj(SquareMaskSprite);
            DestroyObj(SquareMaskTexture);
            DestroyObj(CircleRingSprite);
            DestroyObj(CircleRingTexture);
            DestroyObj(SquareBorderSprite);
            DestroyObj(SquareBorderTexture);
            DestroyObj(DotSprite);
            DestroyObj(DotTexture);
            DestroyObj(ArrowSprite);
            DestroyObj(ArrowTexture);
            DestroyObj(DeathCrossSprite);
            DestroyObj(DeathCrossTexture);
            DestroyObj(PlaneSprite);
            DestroyObj(PlaneTexture);
            DestroyObj(AirdropCrateSprite);
            DestroyObj(AirdropCrateTexture);
            DestroyObj(PulseRingSprite);
            DestroyObj(PulseRingTexture);
            DestroyObj(DashLineSprite);
            DestroyObj(DashLineTexture);
            DestroyObj(OutOfBoundsGridTexture);
        }

        private static void DestroyObj(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.Destroy(obj);
            }
        }
    }
}
