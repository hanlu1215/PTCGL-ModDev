using System;
using System.IO;
using System.Text;
using BepInEx.Logging;
using Newtonsoft.Json;
using PTCGL.Core;

namespace PTCGL.Updater
{
    public sealed class VersionState
    {
        [JsonProperty("pluginVersion")]
        public string PluginVersion { get; set; }

        [JsonProperty("gameVersion")]
        public string GameVersion { get; set; }

        [JsonProperty("unityVersion")]
        public string UnityVersion { get; set; }

        [JsonProperty("translationGeneratedAt")]
        public string TranslationGeneratedAt { get; set; }

        [JsonProperty("uiKeys")]
        public int UiKeys { get; set; }

        [JsonProperty("cards")]
        public int Cards { get; set; }

        [JsonProperty("lastRunUtc")]
        public string LastRunUtc { get; set; }
    }

    /// <summary>
    /// Lightweight version tracking for phase 1: records the game/plugin/translation
    /// versions seen at startup and logs a warning when the game version changed since the
    /// previous run. Full diff reporting is implemented in the Updater phase.
    /// </summary>
    public static class VersionReporter
    {
        public static void Report(GameInfo game, TranslationStore store, ModPaths paths, ManualLogSource log, string pluginVersion)
        {
            var stateDir = Path.Combine(paths.PluginDir, "state");
            var stateFile = Path.Combine(stateDir, "version-state.json");

            VersionState previous = null;
            try
            {
                if (File.Exists(stateFile))
                {
                    previous = JsonConvert.DeserializeObject<VersionState>(File.ReadAllText(stateFile, Encoding.UTF8));
                }
            }
            catch
            {
                // ignore corrupt state file
            }

            var current = new VersionState
            {
                PluginVersion = pluginVersion,
                GameVersion = game.GameVersion,
                UnityVersion = game.UnityVersion,
                TranslationGeneratedAt = store.TranslationVersion,
                UiKeys = store.UiKeyCount,
                Cards = store.CardCount,
                LastRunUtc = DateTime.UtcNow.ToString("o")
            };

            if (previous != null && !string.IsNullOrEmpty(previous.GameVersion) && previous.GameVersion != current.GameVersion)
            {
                log.LogWarning($"[zh-CN] Game version changed: {previous.GameVersion} -> {current.GameVersion}. Run the updater tools to review new or changed text.");
            }

            log.LogInfo($"[zh-CN] versions: plugin={pluginVersion}, game={current.GameVersion}, unity={current.UnityVersion}, translations={current.TranslationGeneratedAt}");

            try
            {
                Directory.CreateDirectory(stateDir);
                File.WriteAllText(stateFile, JsonConvert.SerializeObject(current, Formatting.Indented), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                log.LogWarning($"[zh-CN] Could not write version state: {ex.Message}");
            }
        }
    }
}
