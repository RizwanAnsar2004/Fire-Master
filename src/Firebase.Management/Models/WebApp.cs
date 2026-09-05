using Newtonsoft.Json;

namespace Firebase.Management.Models
{
    /// <summary>A web app registered under a <see cref="FirebaseProject"/>.</summary>
    public sealed class WebApp
    {
        /// <summary>The Firebase-assigned app id, e.g. <c>"1:1234567890:web:abcdef"</c>.</summary>
        [JsonProperty("appId")]
        public string AppId { get; set; } = "";

        /// <summary>The fully qualified resource name.</summary>
        [JsonProperty("name")]
        public string? Name { get; set; }

        /// <summary>The project id this app belongs to.</summary>
        [JsonProperty("projectId")]
        public string? ProjectId { get; set; }

        /// <summary>The human-readable display name.</summary>
        [JsonProperty("displayName")]
        public string? DisplayName { get; set; }

        /// <inheritdoc />
        public override string ToString() => $"WebApp {{ AppId = {AppId}, DisplayName = {DisplayName} }}";
    }
}
