using UnityEngine;

namespace PTCGL.Core
{
    /// <summary>Runtime facts about the host game used for logs and compatibility checks.</summary>
    public sealed class GameInfo
    {
        public string GameVersion { get; set; }
        public string UnityVersion { get; set; }
        public string Platform { get; set; }
        public string DataPath { get; set; }
        public string PersistentDataPath { get; set; }
        public bool IsIl2Cpp { get; set; }

        public static GameInfo Detect()
        {
            return new GameInfo
            {
                GameVersion = SafeGet(() => Application.version),
                UnityVersion = SafeGet(() => Application.unityVersion),
                Platform = SafeGet(() => Application.platform.ToString()),
                DataPath = SafeGet(() => Application.dataPath),
                PersistentDataPath = SafeGet(() => Application.persistentDataPath),
                // Mono builds ship Managed/ + MonoBleedingEdge; IL2CPP builds ship GameAssembly.dll.
                IsIl2Cpp = false,
            };
        }

        private static string SafeGet(System.Func<string> getter)
        {
            try
            {
                return getter() ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
