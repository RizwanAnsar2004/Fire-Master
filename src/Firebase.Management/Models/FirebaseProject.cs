using Newtonsoft.Json;

namespace Firebase.Management.Models
{
    /// <summary>
    /// A Google Cloud project with Firebase resources added. Returned by
    /// <c>Projects.CreateAsync</c>, <c>Projects.GetAsync</c>, and
    /// <c>Projects.ListAsync</c>.
    /// </summary>
    public sealed class FirebaseProject
    {
        /// <summary>The globally unique, user-assigned project id (e.g. <c>"acme-prod"</c>).</summary>
        [JsonProperty("projectId")]
        public string ProjectId { get; set; } = "";

        /// <summary>
        /// The globally unique, Google-assigned numeric project identifier.
        /// App Distribution's resource names are keyed by this number, not the
        /// project id — see <see cref="AndroidApp"/>.
        /// </summary>
        [JsonProperty("projectNumber")]
        public string ProjectNumber { get; set; } = "";

        /// <summary>The human-readable display name.</summary>
        [JsonProperty("displayName")]
        public string? DisplayName { get; set; }

        /// <summary>The fully qualified resource name, e.g. <c>"projects/acme-prod"</c>.</summary>
        [JsonProperty("name")]
        public string? Name { get; set; }

        /// <summary>The lifecycle state of the Firebase project (e.g. <c>"ACTIVE"</c>).</summary>
        [JsonProperty("state")]
        public string? State { get; set; }

        /// <inheritdoc />
        public override string ToString() => $"FirebaseProject {{ ProjectId = {ProjectId}, ProjectNumber = {ProjectNumber}, DisplayName = {DisplayName} }}";
    }
}
