using Newtonsoft.Json;

namespace Firebase.Management.Models
{
    /// <summary>
    /// An Android app registered under a <see cref="FirebaseProject"/>.
    /// Carries <see cref="ProjectNumber"/> internally so
    /// <c>AppDistribution.UploadAsync(app, ...)</c> never needs the caller to
    /// know App Distribution addresses apps by project *number*, not project id
    /// — a deliberate API affordance (see docs/BRIEF.md).
    /// </summary>
    public sealed class AndroidApp
    {
        /// <summary>The Firebase-assigned app id, e.g. <c>"1:1234567890:android:abcdef"</c>.</summary>
        [JsonProperty("appId")]
        public string AppId { get; set; } = "";

        /// <summary>The fully qualified resource name, e.g. <c>"projects/1234567890/androidApps/1:1234567890:android:abcdef"</c>.</summary>
        [JsonProperty("name")]
        public string? Name { get; set; }

        /// <summary>The project id this app belongs to.</summary>
        [JsonProperty("projectId")]
        public string? ProjectId { get; set; }

        /// <summary>
        /// The numeric project id, embedded in <see cref="AppId"/> as its second
        /// colon-delimited segment and used as-is by App Distribution's resource
        /// names. Populated from the project regardless of whether the discovery
        /// document's response includes it directly.
        /// </summary>
        [JsonProperty("projectNumber")]
        public string ProjectNumber { get; set; } = "";

        /// <summary>The Android package name, e.g. <c>"com.acme.app"</c>.</summary>
        [JsonProperty("packageName")]
        public string PackageName { get; set; } = "";

        /// <summary>The human-readable display name.</summary>
        [JsonProperty("displayName")]
        public string? DisplayName { get; set; }

        /// <summary>The App Distribution resource name for this app: <c>"projects/{projectNumber}/apps/{appId}"</c>.</summary>
        [JsonIgnore]
        public string AppDistributionResourceName => $"projects/{ProjectNumber}/apps/{AppId}";

        /// <inheritdoc />
        public override string ToString() => $"AndroidApp {{ AppId = {AppId}, PackageName = {PackageName}, DisplayName = {DisplayName} }}";
    }
}
