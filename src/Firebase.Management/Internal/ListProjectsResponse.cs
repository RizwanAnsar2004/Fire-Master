using System.Collections.Generic;
using Firebase.Management.Models;
using Newtonsoft.Json;

namespace Firebase.Management.Internal
{
    /// <summary>Deserialization shape for <c>GET /v1beta1/projects</c> — the list key is <c>"results"</c>, confirmed against the live discovery document.</summary>
    internal sealed class ListProjectsResponse
    {
        [JsonProperty("results")]
        public List<FirebaseProject>? Results { get; set; }

        [JsonProperty("nextPageToken")]
        public string? NextPageToken { get; set; }
    }
}
