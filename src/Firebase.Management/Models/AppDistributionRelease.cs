using Newtonsoft.Json;

namespace Firebase.Management.Models
{
    /// <summary>The outcome of <c>AppDistribution.UploadAsync</c>: the release a binary was uploaded, noted, and distributed as.</summary>
    public sealed class AppDistributionRelease
    {
        /// <summary>The release's fully qualified resource name, e.g. <c>"projects/123/apps/1:123:android:abc/releases/456"</c>.</summary>
        [JsonProperty("name")]
        public string Name { get; set; } = "";

        /// <summary>The app-facing version string (e.g. <c>"1.2.3"</c>).</summary>
        [JsonProperty("displayVersion")]
        public string? DisplayVersion { get; set; }

        /// <summary>The build number (e.g. Android's <c>versionCode</c>, iOS's <c>CFBundleVersion</c>).</summary>
        [JsonProperty("buildVersion")]
        public string? BuildVersion { get; set; }

        /// <summary>The link testers use to install this release.</summary>
        [JsonProperty("testingUri")]
        public string? TestingUri { get; set; }

        /// <summary>
        /// Whether uploading this binary created a brand new release, updated an
        /// existing one, or was a no-op because an identical binary was already
        /// uploaded (App Distribution deduplicates by binary content).
        /// </summary>
        [JsonIgnore]
        public UploadOutcome Outcome { get; set; }
    }

    /// <summary>How <c>AppDistribution.UploadAsync</c>'s binary upload resolved against any existing releases.</summary>
    public enum UploadOutcome
    {
        /// <summary>A new release was created.</summary>
        Created,

        /// <summary>An existing release was updated (e.g. a new AAB re-signing certificate).</summary>
        Updated,

        /// <summary>The binary exactly matched an existing release; nothing changed.</summary>
        Unmodified,
    }
}
