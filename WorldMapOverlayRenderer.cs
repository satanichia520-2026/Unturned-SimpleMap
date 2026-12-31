using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Single reusable Glazier overlay pool renderer driven exclusively by WorldMapOverlayPlan.
    /// Instantiated once for Surface View and once for Depth View, eliminating ~815 lines of duplicated pooling code.
    /// </summary>
    internal sealed class WorldMapOverlayRenderer
    {
        private readonly ProceduralTextures textures;
        private ISleekElement container;

        private readonly List<ISleekImage> radarPool = new List<ISleekImage>(64);
        private readonly List<ISleekImage> waypointPool = new List<ISleekImage>(16);
        private readonly List<string> waypointLabelCache = new List<string>(16);
        private readonly List<ISleekImage> airdropDashPool = new List<ISleekImage>(32);
        private readonly List<ISleekImage> airdropPulsePool = new List<ISleekImage>(8);
        private readonly List<ISleekImage> airdropCratePool = new List<ISleekImage>(8);
        private readonly List<string> airdropCrateLabelCache = new List<string>(8);
        private readonly List<ISleekImage> airdropPlanePool = new List<ISleekImage>(4);
        private ISleekImage deathPointImage;

        public WorldMapOverlayRenderer(ProceduralTextures textures)
        {
            this.textures = textures;
        }

        public void AttachTo(ISleekElement parent)
        {
            ClearReferences();
            if (parent == null)
            {
                return;
            }

            container = Glazier.Get().CreateFrame();
            container.SizeScale_X = 1f;
            container.SizeScale_Y = 1f;
            parent.AddChild(container);
        }

        public void RenderStaticPlan(WorldMapOverlayPlan plan)
        {
            if (container == null || plan == null)
            {
                return;
            }

            // 1. Radar markers
            int radarCount = plan.RadarMarkers.Count;
            for (int i = 0; i < radarCount; i++)
            {
                PlannedRadarMarker m = plan.RadarMarkers[i];
                ISleekImage img = GetOrCreateRadarImage(i);
                img.Texture = m.UseArrow ? textures.ArrowTexture : textures.DotTexture;
                img.RotationAngle = m.RotationDeg;
                img.TintColor = new SleekColor(m.Color);
                img.PositionScale_X = m.UV.x;
                img.PositionScale_Y = m.UV.y;
                img.PositionOffset_X = -m.Size * 0.5f;
                img.PositionOffset_Y = -m.Size * 0.5f;
                img.SizeOffset_X = m.Size;
                img.SizeOffset_Y = m.Size;
                img.IsVisible = true;
            }

            for (int i = radarCount; i < radarPool.Count; i++)
            {
                radarPool[i].IsVisible = false;
            }

            // 2. Waypoints & Server POIs
            int wpCount = plan.WaypointMarkers.Count;
            for (int i = 0; i < wpCount; i++)
            {
                PlannedWaypointMarker wp = plan.WaypointMarkers[i];
                ISleekImage img = GetOrCreateWaypointImage(i);
                img.PositionScale_X = wp.UV.x;
                img.PositionScale_Y = wp.UV.y;
                img.PositionOffset_X = -wp.Size * 0.5f;
                img.PositionOffset_Y = -wp.Size * 0.5f;
                img.SizeOffset_X = wp.Size;
                img.SizeOffset_Y = wp.Size;
                img.TintColor = new SleekColor(wp.Color);
                if (!string.Equals(waypointLabelCache[i], wp.Label, StringComparison.Ordinal))
                {
                    waypointLabelCache[i] = wp.Label;
                    img.UpdateLabel(wp.Label);
                }
                img.IsVisible = true;
            }

            for (int i = wpCount; i < waypointPool.Count; i++)
            {
                waypointPool[i].IsVisible = false;
            }

            // 3. Death Point
            if (plan.DeathMarker.Visible)
            {
                if (deathPointImage == null)
                {
                    deathPointImage = Glazier.Get().CreateImage(textures.DeathCrossTexture);
                    deathPointImage.SizeOffset_X = 18;
                    deathPointImage.SizeOffset_Y = 18;
                    deathPointImage.PositionOffset_X = -9;
                    deathPointImage.PositionOffset_Y = -9;
                    deathPointImage.TintColor = new SleekColor(new Color(0.96f, 0.28f, 0.28f, 1f));
                    deathPointImage.AddLabel("死亡点", ESleekSide.RIGHT);
                    container.AddChild(deathPointImage);
                }

                deathPointImage.PositionScale_X = plan.DeathMarker.UV.x;
                deathPointImage.PositionScale_Y = plan.DeathMarker.UV.y;
                deathPointImage.IsVisible = true;
            }
            else if (deathPointImage != null)
            {
                deathPointImage.IsVisible = false;
            }
        }

        public void RenderAirdropPlan(WorldMapOverlayPlan plan)
        {
            if (container == null || plan == null)
            {
                return;
            }

            // 1. Flight path dashes
            int dashCount = plan.AirdropDashes.Count;
            for (int i = 0; i < dashCount; i++)
            {
                PlannedAirdropDash d = plan.AirdropDashes[i];
                ISleekImage img = GetOrCreateAirdropDashImage(i);
                img.PositionScale_X = d.UV.x;
                img.PositionScale_Y = d.UV.y;
                img.PositionOffset_X = -2f;
                img.PositionOffset_Y = -6f;
                img.SizeOffset_X = 4f;
                img.SizeOffset_Y = 12f;
                img.RotationAngle = d.RotationDeg;
                img.TintColor = new SleekColor(d.Color);
                img.IsVisible = true;
            }

            for (int i = dashCount; i < airdropDashPool.Count; i++)
            {
                airdropDashPool[i].IsVisible = false;
            }

            // 2. Dropship planes
            int planeCount = plan.AirdropPlanes.Count;
            for (int i = 0; i < planeCount; i++)
            {
                PlannedAirdropPlane p = plan.AirdropPlanes[i];
                ISleekImage img = GetOrCreateAirdropPlaneImage(i);
                img.PositionScale_X = p.UV.x;
                img.PositionScale_Y = p.UV.y;
                img.PositionOffset_X = -15f;
                img.PositionOffset_Y = -15f;
                img.SizeOffset_X = 30f;
                img.SizeOffset_Y = 30f;
                img.RotationAngle = p.RotationDeg;
                img.TintColor = new SleekColor(p.Color);
                img.IsVisible = true;
            }

            for (int i = planeCount; i < airdropPlanePool.Count; i++)
            {
                airdropPlanePool[i].IsVisible = false;
            }

            // 3. Radiating crate signal rings
            int pulseCount = plan.AirdropPulses.Count;
            for (int i = 0; i < pulseCount; i++)
            {
                PlannedAirdropPulse r = plan.AirdropPulses[i];
                ISleekImage img = GetOrCreateAirdropPulseImage(i);
                img.PositionScale_X = r.UV.x;
                img.PositionScale_Y = r.UV.y;
                img.PositionOffset_X = -r.Size * 0.5f;
                img.PositionOffset_Y = -r.Size * 0.5f;
                img.SizeOffset_X = r.Size;
                img.SizeOffset_Y = r.Size;
                img.TintColor = new SleekColor(r.Color);
                img.IsVisible = true;
            }

            for (int i = pulseCount; i < airdropPulsePool.Count; i++)
            {
                airdropPulsePool[i].IsVisible = false;
            }

            // 4. Falling & landed airdrop crates
            int crateCount = plan.AirdropCrates.Count;
            for (int i = 0; i < crateCount; i++)
            {
                PlannedAirdropCrate c = plan.AirdropCrates[i];
                ISleekImage img = GetOrCreateAirdropCrateImage(i);
                img.PositionScale_X = c.UV.x;
                img.PositionScale_Y = c.UV.y;
                img.PositionOffset_X = -12f;
                img.PositionOffset_Y = -12f;
                img.SizeOffset_X = 24f;
                img.SizeOffset_Y = 24f;
                img.TintColor = new SleekColor(c.Color);
                if (!string.Equals(airdropCrateLabelCache[i], c.Label, StringComparison.Ordinal))
                {
                    airdropCrateLabelCache[i] = c.Label;
                    img.UpdateLabel(c.Label);
                }
                img.IsVisible = true;
            }

            for (int i = crateCount; i < airdropCratePool.Count; i++)
            {
                airdropCratePool[i].IsVisible = false;
            }
        }

        public void ClearReferences()
        {
            radarPool.Clear();
            waypointPool.Clear();
            waypointLabelCache.Clear();
            airdropDashPool.Clear();
            airdropPulsePool.Clear();
            airdropCratePool.Clear();
            airdropCrateLabelCache.Clear();
            airdropPlanePool.Clear();
            deathPointImage = null;
            container = null;
        }

        private ISleekImage GetOrCreateRadarImage(int index)
        {
            while (radarPool.Count <= index)
            {
                ISleekImage img = Glazier.Get().CreateImage(textures.DotTexture);
                img.CanRotate = true;
                img.IsVisible = false;
                container.AddChild(img);
                radarPool.Add(img);
            }

            return radarPool[index];
        }

        private ISleekImage GetOrCreateWaypointImage(int index)
        {
            while (waypointPool.Count <= index)
            {
                ISleekImage img = Glazier.Get().CreateImage(textures.DotTexture);
                img.AddLabel(string.Empty, ESleekSide.RIGHT);
                img.IsVisible = false;
                container.AddChild(img);
                waypointPool.Add(img);
                waypointLabelCache.Add(string.Empty);
            }

            return waypointPool[index];
        }

        private ISleekImage GetOrCreateAirdropDashImage(int index)
        {
            while (airdropDashPool.Count <= index)
            {
                ISleekImage img = Glazier.Get().CreateImage(textures.DashLineTexture);
                img.CanRotate = true;
                img.IsVisible = false;
                container.AddChild(img);
                airdropDashPool.Add(img);
            }

            return airdropDashPool[index];
        }

        private ISleekImage GetOrCreateAirdropPulseImage(int index)
        {
            while (airdropPulsePool.Count <= index)
            {
                ISleekImage img = Glazier.Get().CreateImage(textures.PulseRingTexture);
                img.IsVisible = false;
                container.AddChild(img);
                airdropPulsePool.Add(img);
            }

            return airdropPulsePool[index];
        }

        private ISleekImage GetOrCreateAirdropCrateImage(int index)
        {
            while (airdropCratePool.Count <= index)
            {
                ISleekImage img = Glazier.Get().CreateImage(textures.AirdropCrateTexture);
                img.AddLabel(string.Empty, ESleekSide.RIGHT);
                img.IsVisible = false;
                container.AddChild(img);
                airdropCratePool.Add(img);
                airdropCrateLabelCache.Add(string.Empty);
            }

            return airdropCratePool[index];
        }

        private ISleekImage GetOrCreateAirdropPlaneImage(int index)
        {
            while (airdropPlanePool.Count <= index)
            {
                ISleekImage img = Glazier.Get().CreateImage(textures.PlaneTexture);
                img.CanRotate = true;
                img.IsVisible = false;
                container.AddChild(img);
                airdropPlanePool.Add(img);
            }

            return airdropPlanePool[index];
        }
    }
}
