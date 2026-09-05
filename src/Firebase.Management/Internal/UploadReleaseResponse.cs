using Firebase.Management.Models;
using Newtonsoft.Json;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// Deserialization shape for App Distribution's <c>releases:upload</c>
    /// operation response, confirmed during Milestone 0 research against both
    /// <c>firebase-tools</c> and the official fastlane plugin:
    /// <c>{ result: &lt;enum&gt;, release: {...} }</c>.
    /// </summary>
    internal sealed class UploadReleaseResponse
    {
        [JsonProperty("result")]
        public string? Result { get; set; }

        [JsonProperty("release")]
        public AppDistributionRelease? Release { get; set; }
    }
}
