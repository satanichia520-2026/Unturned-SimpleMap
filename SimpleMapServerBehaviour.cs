using System;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Lightweight headless runner used exclusively on Dedicated Servers.
    /// Allocates ZERO client UI, ZERO cameras, ZERO textures, and ZERO HUD overlays.
    /// </summary>
    internal sealed class SimpleMapServerBehaviour : MonoBehaviour
    {
        private SimpleMapServerController serverController;
        private bool loggedError;

        public void Init(string moduleDir)
        {
            serverController = new SimpleMapServerController(moduleDir);
            UnturnedLog.info($"[SimpleMap] Dedicated Server controller started (Preset={serverController.ResolvedPolicy.PolicyPreset}, Enabled={serverController.ResolvedPolicy.Enabled}).");
        }

        private void Update()
        {
            try
            {
                serverController?.Tick();
            }
            catch (Exception ex)
            {
                if (!loggedError)
                {
                    loggedError = true;
                    UnturnedLog.exception(ex, "[SimpleMap] Error in dedicated server Tick (suppressing repeat logs):");
                }
            }
        }

        private void OnDestroy()
        {
            serverController?.Dispose();
            serverController = null;
        }
    }
}
