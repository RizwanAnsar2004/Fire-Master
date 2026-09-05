using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when a project create request is rejected with HTTP 409 because
    /// the requested project id is already taken. Project ids are globally
    /// unique across all of Google Cloud, not just within the caller's
    /// projects, so this can happen even for an id the caller has never used.
    /// Note this is distinct from the idempotent "project already exists and
    /// is owned by the caller" case, which <c>Projects.CreateAsync</c> handles
    /// by returning the existing project instead of throwing.
    /// </summary>
    public class ProjectIdUnavailableException : FirebaseManagementException
    {
        /// <summary>Creates a new <see cref="ProjectIdUnavailableException"/>.</summary>
        public ProjectIdUnavailableException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
        }
    }
}
