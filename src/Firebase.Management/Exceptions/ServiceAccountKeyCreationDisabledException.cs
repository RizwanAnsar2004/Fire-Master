using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when <c>ServiceAccounts.ProvisionAsync</c> fails to mint a key
    /// because the <c>iam.disableServiceAccountKeyCreation</c> organization
    /// policy constraint is enforced for the target project. Google enforces
    /// this constraint by default for organizations created on or after
    /// 2024-05-03 ("secure-by-default" organizations); it can be relaxed by an
    /// organization administrator, or the caller can move to Workload Identity
    /// Federation instead of per-project keys.
    /// </summary>
    public class ServiceAccountKeyCreationDisabledException : FirebaseManagementException
    {
        /// <summary>Creates a new <see cref="ServiceAccountKeyCreationDisabledException"/>.</summary>
        public ServiceAccountKeyCreationDisabledException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
        }
    }
}
