using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// The standard <c>google.longrunning.Operation</c> envelope, shared across
    /// Cloud Resource Manager, Firebase Management, Service Usage, and App
    /// Distribution (confirmed during Milestone 0 research: the envelope is
    /// identical across all four; only the polymorphic <c>response</c> payload
    /// differs). Internal — constraint 5 forbids ever returning this type from
    /// a public method. <see cref="OperationPoller"/> polls it and each client
    /// deserializes <see cref="Response"/> into its own typed result once
    /// <see cref="Done"/> is true.
    /// </summary>
    internal sealed class Operation
    {
        [JsonProperty("name")]
        public string Name { get; set; } = "";

        [JsonProperty("done")]
        public bool Done { get; set; }

        [JsonProperty("error")]
        public OperationError? Error { get; set; }

        [JsonProperty("response")]
        public JObject? Response { get; set; }

        [JsonProperty("metadata")]
        public JObject? Metadata { get; set; }

        /// <summary>Deserializes <see cref="Response"/> as <typeparamref name="T"/>. Only valid once <see cref="Done"/> is true and <see cref="Error"/> is null.</summary>
        public T? DeserializeResponse<T>() where T : class
        {
            return Response?.ToObject<T>();
        }
    }

    /// <summary>The <c>google.rpc.Status</c> shape used for <see cref="Operation.Error"/>.</summary>
    internal sealed class OperationError
    {
        [JsonProperty("code")]
        public int Code { get; set; }

        [JsonProperty("message")]
        public string? Message { get; set; }
    }
}
