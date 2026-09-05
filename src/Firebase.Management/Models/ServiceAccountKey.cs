using Newtonsoft.Json;

namespace Firebase.Management.Models
{
    /// <summary>
    /// A provisioned service account and a freshly minted private key for it.
    /// Returned by <c>ServiceAccounts.ProvisionAsync</c>.
    /// </summary>
    /// <remarks>
    /// <see cref="PrivateKeyJson"/> carries private key material. It is marked
    /// <see cref="JsonIgnoreAttribute"/> so serializing this type (for logging,
    /// caching, etc.) never accidentally writes the key out, and
    /// <see cref="ToString"/> is overridden so the key can never leak through a
    /// log statement or debugger display either. Callers who need to persist the
    /// key must read <see cref="PrivateKeyJson"/> explicitly and store it
    /// themselves — this package does not do that for you (see "Non-goals": no
    /// state persistence).
    /// </remarks>
    public sealed class ServiceAccountKey
    {
        /// <summary>The service account's email address, e.g. <c>"app-admin@acme-prod.iam.gserviceaccount.com"</c>.</summary>
        public string Email { get; set; } = "";

        /// <summary>The service account's fully qualified resource name.</summary>
        public string ServiceAccountName { get; set; } = "";

        /// <summary>The key's fully qualified resource name (needed to later call <c>DeleteKeyAsync</c>).</summary>
        public string KeyName { get; set; } = "";

        /// <summary>
        /// The full service account key JSON (the same document Google Cloud
        /// console downloads as a <c>.json</c> key file), decoded from the API's
        /// base64-encoded <c>privateKeyData</c>. Never serialized or printed —
        /// see the type-level remarks.
        /// </summary>
        [JsonIgnore]
        public string PrivateKeyJson { get; set; } = "";

        /// <summary>Prints a safe summary that never includes <see cref="PrivateKeyJson"/>.</summary>
        public override string ToString() => $"ServiceAccountKey {{ Email = {Email}, KeyName = {KeyName}, PrivateKeyJson = <redacted> }}";
    }
}
