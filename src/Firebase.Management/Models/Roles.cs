namespace Firebase.Management.Models
{
    /// <summary>
    /// Predefined IAM role names commonly granted to Firebase service accounts,
    /// for use with <c>ServiceAccounts.ProvisionAsync</c>. This is a convenience
    /// list, not exhaustive — any valid <c>roles/...</c> or custom role string
    /// can be passed to <c>ProvisionAsync</c> directly.
    /// </summary>
    public static class Roles
    {
        /// <summary>
        /// "Firebase Admin SDK Administrator Service Agent" — the role the
        /// Firebase Admin SDK expects its service account to hold. Grants
        /// broad read/write access across Firebase services.
        /// </summary>
        public const string FirebaseSdkAdmin = "roles/firebase.sdkAdminServiceAgent";

        /// <summary>"Firebase Admin" — full read/write access to a project's Firebase resources and console settings.</summary>
        public const string FirebaseAdmin = "roles/firebase.admin";

        /// <summary>"Firebase Viewer" — read-only access to a project's Firebase resources and console settings.</summary>
        public const string FirebaseViewer = "roles/firebase.viewer";
    }
}
