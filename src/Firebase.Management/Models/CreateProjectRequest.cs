namespace Firebase.Management.Models
{
    /// <summary>Input to <c>Projects.CreateAsync</c>.</summary>
    public sealed class CreateProjectRequest
    {
        /// <summary>
        /// The globally unique project id to create (e.g. <c>"acme-prod"</c>).
        /// 6-30 characters, lowercase letters, digits and hyphens. Immutable
        /// once created.
        /// </summary>
        public string ProjectId { get; set; } = "";

        /// <summary>The human-readable display name. Defaults to <see cref="ProjectId"/> if omitted.</summary>
        public string? DisplayName { get; set; }

        /// <summary>
        /// The numeric id of the Cloud organization or folder the project should be
        /// created under, if any. Omit for a standalone (no-org) project.
        /// </summary>
        public string? Organization { get; set; }

        /// <summary>
        /// True if <see cref="Organization"/> refers to a folder rather than an
        /// organization. Ignored if <see cref="Organization"/> is not set.
        /// </summary>
        public bool OrganizationIsFolder { get; set; }

        /// <summary>
        /// The billing account to link (e.g. <c>"01ABCD-234567-89EFAB"</c>). Optional —
        /// if omitted, the project is created without billing and the link step is
        /// skipped rather than failing.
        /// </summary>
        public string? BillingAccount { get; set; }
    }
}
