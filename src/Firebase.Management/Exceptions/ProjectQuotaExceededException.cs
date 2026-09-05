using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when Cloud Resource Manager rejects a project creation request
    /// because the caller's (or organization's) project-creation quota is
    /// exhausted. See the "Request Project Quota Increase" process in the
    /// Google Cloud console to raise this quota; it does not go away on retry.
    /// </summary>
    public class ProjectQuotaExceededException : FirebaseManagementException
    {
        /// <summary>Creates a new <see cref="ProjectQuotaExceededException"/>.</summary>
        public ProjectQuotaExceededException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
        }
    }
}
