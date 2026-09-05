using System.Collections.Generic;
using Newtonsoft.Json;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// Deserialization shape for the standard Google API JSON error envelope:
    /// <c>{ "error": { "code": ..., "message": ..., "status": ..., "errors": [...] } }</c>.
    /// Internal — <see cref="ManagementApiTransport"/> is the only place that
    /// needs to know this shape; every other type in the package sees a typed
    /// <see cref="Exceptions.FirebaseManagementException"/> instead.
    /// </summary>
    internal sealed class GoogleErrorEnvelope
    {
        [JsonProperty("error")]
        public GoogleErrorPayload? Error { get; set; }
    }

    internal sealed class GoogleErrorPayload
    {
        [JsonProperty("code")]
        public int Code { get; set; }

        [JsonProperty("message")]
        public string? Message { get; set; }

        /// <summary>The canonical gRPC-style status, e.g. "ABORTED", "RESOURCE_EXHAUSTED", "PERMISSION_DENIED".</summary>
        [JsonProperty("status")]
        public string? Status { get; set; }

        [JsonProperty("errors")]
        public List<GoogleErrorDetail>? Errors { get; set; }
    }

    internal sealed class GoogleErrorDetail
    {
        [JsonProperty("domain")]
        public string? Domain { get; set; }

        /// <summary>The fine-grained reason, e.g. "resource-manager-project-creation-limit".</summary>
        [JsonProperty("reason")]
        public string? Reason { get; set; }

        [JsonProperty("message")]
        public string? Message { get; set; }
    }
}
