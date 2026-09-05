using System.Collections.Generic;
using Newtonsoft.Json;

namespace Firebase.Management.Internal
{
    /// <summary>Deserialization shape shared by <c>androidApps.list</c> / <c>iosApps.list</c> / <c>webApps.list</c> — all three key their list under <c>"apps"</c>.</summary>
    internal sealed class ListAppsResponse<TApp>
    {
        [JsonProperty("apps")]
        public List<TApp>? Apps { get; set; }

        [JsonProperty("nextPageToken")]
        public string? NextPageToken { get; set; }
    }
}
