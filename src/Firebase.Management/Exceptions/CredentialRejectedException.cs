using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when Google will not accept the credential at all — its token endpoint refused it (for example <c>invalid_grant: account not found</c>) or an API answered 401. The usual causes are a disabled or deleted service account, or a deleted or revoked key. <see cref="FirebaseManagementException.Reason"/> carries Google's error code.
    /// </summary>
    public class CredentialRejectedException : FirebaseManagementException
    {
        /// <summary>Creates a new <see cref="CredentialRejectedException"/>.</summary>
        public CredentialRejectedException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
        }
    }
}
