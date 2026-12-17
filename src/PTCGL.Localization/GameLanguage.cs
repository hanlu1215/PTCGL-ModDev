using TPCI.Localization;

namespace PTCGL.Localization
{
    /// <summary>
    /// Resolves the active language the same way StartupLocalization.GetString and
    /// DefaultGameSettingsEndpointController do. Mirrors Quaxly.Localization Runtime/GameLanguage.cs (Apache-2.0).
    /// </summary>
    public static class GameLanguage
    {
        public const string English = "en";

        public static bool IsEnglish(string localePassed)
        {
            string language;
            if (!string.IsNullOrEmpty(localePassed))
            {
                language = localePassed;
            }
            else
            {
                var manager = LocalizationManager.Instance;
                language = manager != null ? manager.GetCurrentLanguage() : English;
            }

            return language == English;
        }
    }
}
