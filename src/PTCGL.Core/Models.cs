using System.Collections.Generic;
using Newtonsoft.Json;

namespace PTCGL.Core
{
    public sealed class TranslationSource
    {
        [JsonProperty("project")]
        public string Project { get; set; }

        [JsonProperty("url")]
        public string Url { get; set; }

        [JsonProperty("license")]
        public string License { get; set; }

        [JsonProperty("usage")]
        public string Usage { get; set; }
    }

    /// <summary>Metadata stored in translations/zh-CN/manifest.json.</summary>
    public sealed class TranslationManifest
    {
        [JsonProperty("schemaVersion")]
        public int SchemaVersion { get; set; }

        [JsonProperty("locale")]
        public string Locale { get; set; }

        [JsonProperty("generatedAt")]
        public string GeneratedAt { get; set; }

        [JsonProperty("sources")]
        public List<TranslationSource> Sources { get; set; }
    }
}
