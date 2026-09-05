using Newtonsoft.Json;

namespace Firebase.Management.Models
{
    /// <summary>
    /// An iOS app registered under a <see cref="FirebaseProject"/>. Carries
    /// <see cref="ProjectNumber"/> internally for the same reason as
    /// <see cref="AndroidApp"/>: App Distribution addresses apps by project
    /// number, not project id.
    /// </summary>
    public sealed class IosApp
    {
        /// <summary>The Firebase-assigned app id, e.g. <c>"1:1234567890:ios:abcdef"</c>.</summary>
        [JsonProperty("appId")]
        public string AppId { get; set; } = "";

        /// <summary>The fully qualified resource name.</summary>
        [JsonProperty("name")]
        public string? Name { get; set; }

        /// <summary>The project id this app belongs to.</summary>
        [JsonProperty("projectId")]
        public string? ProjectId { get; set; }

        /// <summary>The numeric project id, used by App Distribution's resource names.</summary>
        [JsonProperty("projectNumber")]
        public string ProjectNumber { get; set; } = "";

        /// <summary>The iOS bundle id, e.g. <c>"com.acme.app"</c>.</summary>
        [JsonProperty("bundleId")]
        public string BundleId { get; set; } = "";

        /// <summary>The human-readable display name.</summary>
        [JsonProperty("displayName")]
        public string? DisplayName { get; set; }

        /// <summary>The App Store id, if published.</summary>
        [JsonProperty("appStoreId")]
        public string? AppStoreId { get; set; }

        /// <summary>The App Distribution resource name for this app: <c>"projects/{projectNumber}/apps/{appId}"</c>.</summary>
        [JsonIgnore]
        public string AppDistributionResourceName => $"projects/{ProjectNumber}/apps/{AppId}";

        /// <inheritdoc />
        public override string ToString() => $"IosApp {{ AppId = {AppId}, BundleId = {BundleId}, DisplayName = {DisplayName} }}";
    }
}
