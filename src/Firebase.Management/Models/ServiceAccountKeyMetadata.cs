using System;

namespace Firebase.Management.Models
{
    /// <summary>
    /// Metadata about a service account key, without the private key material
    /// itself — <c>keys.list</c> never returns it. Used for rotation: enumerate
    /// old keys with <c>ServiceAccounts.ListKeysAsync</c> and remove them with
    /// <c>DeleteKeyAsync</c> after minting a replacement via
    /// <c>ProvisionAsync</c>.
    /// </summary>
    public sealed class ServiceAccountKeyMetadata
    {
        /// <summary>The key's fully qualified resource name, needed by <c>DeleteKeyAsync</c>.</summary>
        public string Name { get; set; } = "";

        /// <summary>Either <c>"USER_MANAGED"</c> (created via this API) or <c>"SYSTEM_MANAGED"</c>.</summary>
        public string? KeyType { get; set; }

        /// <summary>The time from which this key is valid.</summary>
        public DateTimeOffset? ValidAfterTime { get; set; }

        /// <summary>The time after which this key is no longer valid.</summary>
        public DateTimeOffset? ValidBeforeTime { get; set; }
    }
}
