using Newtonsoft.Json;

namespace Firebase.Management.Internal
{
    /// <summary>Deserialization shape for <c>androidApps.getConfig</c> / <c>iosApps.getConfig</c> / <c>webApps.getConfig</c>: a base64-encoded config artifact.</summary>
    internal sealed class AppConfigResponse
    {
        [JsonProperty("configFilename")]
        public string? ConfigFilename { get; set; }

        [JsonProperty("configFileContents")]
        public string? ConfigFileContentsBase64 { get; set; }
    }
}
