using System;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace PTCGL.Core
{
    /// <summary>
    /// Workaround for Mono on non-ANSI install paths (PTCGL installs under
    /// "The Pokémon Company International\..."; on ANSI code pages without "é" Mono's
    /// RuntimeAssembly.GetCodeBase throws "Illegal byte sequence"). Harmony/MonoMod calls
    /// Assembly.GetName() while generating patch wrappers, which fails unless
    /// AssemblyName.Create is told not to fill the code base.
    ///
    /// Ported from Hill-98/ptcg-live-zh-mod's AssemblyNamePatcher (GPL-3.0).
    /// The patch only needs to be active while Harmony patches are being compiled.
    /// </summary>
    public static class AssemblyNameFix
    {
        private static Harmony _harmony;

        public static void Apply(ManualLogSource log)
        {
            try
            {
                var create = typeof(AssemblyName).GetMethod(
                    "Create",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(Assembly), typeof(bool) },
                    null);

                if (create == null)
                {
                    log.LogWarning("[zh-CN] AssemblyName.Create(Assembly, bool) not found; non-ASCII path workaround not applied.");
                    return;
                }

                _harmony = new Harmony("ptcgl.zh-cn.assemblynamefix");
                _harmony.Patch(create, prefix: new HarmonyMethod(typeof(AssemblyNameFix), nameof(CreatePrefix)));
                log.LogInfo("[zh-CN] Applied AssemblyName.Create workaround for non-ASCII install path.");
            }
            catch (Exception ex)
            {
                log.LogWarning($"[zh-CN] AssemblyName workaround could not be applied: {ex.Message}");
            }
        }

        private static void CreatePrefix(ref bool fillCodebase)
        {
            fillCodebase = false;
        }
    }
}
