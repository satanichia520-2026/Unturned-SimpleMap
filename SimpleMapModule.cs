using System;
using System.IO;
using SDG.Framework.Modules;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    public sealed class SimpleMapModule : IModuleNexus
    {
        public const string ModuleName = "SimpleMap";
        public const string ModuleVersion = "1.1.0";
        public const string ModuleAuthor = "ChenXY";

        /// <summary>
        /// ABI-safe dedicated-server check across both Client and U3DS builds.
        /// Never read Dedicator.IsDedicatedServer (const bool on U3DS vs static property on Client -> MissingMethodException).
        /// </summary>
        internal static bool IsDedicatedServer => Dedicator.isStandaloneDedicatedServer || Application.isBatchMode;

        private GameObject runnerObject;

        public void initialize()
        {
            if (runnerObject != null)
            {
                return;
            }

            string moduleDir = ResolveModuleDirectory();

            if (IsDedicatedServer)
            {
                runnerObject = new GameObject("SimpleMapServerRunner");
                UnityEngine.Object.DontDestroyOnLoad(runnerObject);
                SimpleMapServerBehaviour serverBehaviour = runnerObject.AddComponent<SimpleMapServerBehaviour>();
                serverBehaviour.Init(moduleDir);
                UnturnedLog.info($"[SimpleMap] v{ModuleVersion} by {ModuleAuthor} initialized in Dedicated Server mode. Directory={moduleDir}");
                return;
            }

            runnerObject = new GameObject("SimpleMapRunner");
            UnityEngine.Object.DontDestroyOnLoad(runnerObject);
            SimpleMapBehaviour behaviour = runnerObject.AddComponent<SimpleMapBehaviour>();
            behaviour.Init(moduleDir);

            UnturnedLog.info($"[SimpleMap] v{ModuleVersion} by {ModuleAuthor} initialized. Directory={moduleDir}");
        }

        public void shutdown()
        {
            if (runnerObject != null)
            {
                UnityEngine.Object.Destroy(runnerObject);
                runnerObject = null;
            }

            UnturnedLog.info("[SimpleMap] Shut down.");
        }

        private static string ResolveModuleDirectory()
        {
            try
            {
                Module module = ModuleHook.getModuleByName(ModuleName);
                string dir = module?.config?.DirectoryPath;
                if (!string.IsNullOrEmpty(dir))
                {
                    return dir;
                }
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Failed to query ModuleHook for directory path.");
            }

            string location = typeof(SimpleMapModule).Assembly.Location;
            return string.IsNullOrEmpty(location)
                ? AppDomain.CurrentDomain.BaseDirectory
                : Path.GetDirectoryName(location);
        }
    }
}
