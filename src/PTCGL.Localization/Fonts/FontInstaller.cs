using System;
using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;

namespace PTCGL.Localization.Fonts
{
    /// <summary>
    /// Loads the Chinese TMP font AssetBundle and attaches the three weights as fallbacks:
    /// Medium is appended to TMP_Settings.fallbackFontAssets (global fallback for every
    /// TMP component); each weight is appended to the matching game Akko font asset's
    /// fallbackFontAssetTable so weight/preset matching keeps working.
    /// Ported from Quaxly.Localization Runtime/FontInstaller.cs (Apache-2.0).
    /// All members must be called on the Unity main thread.
    /// </summary>
    public sealed class FontInstaller
    {
        public const string BundleLoadFailedReason = "AssetBundle.LoadFromFile returned null";

        private readonly Dictionary<string, TMP_FontAsset> _assets;
        private readonly ManualLogSource _log;

        private FontInstaller(Dictionary<string, TMP_FontAsset> assets, ManualLogSource log)
        {
            _assets = assets;
            _log = log;
        }

        public static FontAvailability TryInstall(string bundlePath, ManualLogSource log, out FontInstaller installer)
        {
            installer = null;
            AssetBundle bundle;
            try
            {
                bundle = AssetBundle.LoadFromFile(bundlePath);
            }
            catch (Exception ex)
            {
                log.LogWarning("[zh-CN] Font bundle AssetBundle.LoadFromFile failed: " + ex.GetType().Name);
                return FontAvailability.Unavailable(BundleLoadFailedReason);
            }

            if (bundle == null)
            {
                return FontAvailability.Unavailable(BundleLoadFailedReason);
            }

            var loaded = new Dictionary<string, TMP_FontAsset>(StringComparer.Ordinal);
            foreach (var name in FontAvailability.RequiredAssetNames)
            {
                var asset = bundle.LoadAsset(name, typeof(TMP_FontAsset)) as TMP_FontAsset;
                if (asset != null)
                {
                    loaded[name] = asset;
                }
            }

            var availability = FontAvailability.FromLoadedAssets(loaded.Keys);
            if (!availability.AllowsTextLocalization)
            {
                bundle.Unload(true);
                return availability;
            }

            installer = new FontInstaller(loaded, log);
            installer.AttachGlobalFallback();
            return availability;
        }

        public int AttachToLoadedFontAssets()
        {
            var attached = 0;
            foreach (var candidate in Resources.FindObjectsOfTypeAll(typeof(TMP_FontAsset)))
            {
                var fontAsset = candidate as TMP_FontAsset;
                if (fontAsset == null || !FontWeightMap.TryGetAssetName(fontAsset.name, out var assetName))
                {
                    continue;
                }

                var cjk = _assets[assetName];
                var table = fontAsset.fallbackFontAssetTable;
                if (table == null)
                {
                    table = new List<TMP_FontAsset>();
                    fontAsset.fallbackFontAssetTable = table;
                }

                if (!table.Contains(cjk))
                {
                    table.Add(cjk);
                    attached++;
                }
            }

            return attached;
        }

        private void AttachGlobalFallback()
        {
            if (TMP_Settings.instance == null)
            {
                _log.LogWarning("[zh-CN] TMP Settings could not be loaded; only per-font fallback tables will be used.");
                return;
            }

            var medium = _assets[FontAvailability.MediumAssetName];
            var global = TMP_Settings.fallbackFontAssets;
            if (global == null)
            {
                global = new List<TMP_FontAsset>();
                TMP_Settings.fallbackFontAssets = global;
            }

            if (!global.Contains(medium))
            {
                global.Add(medium);
            }
        }
    }
}
