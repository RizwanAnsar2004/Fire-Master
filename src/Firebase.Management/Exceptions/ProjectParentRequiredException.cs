using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when Google refuses to create a project because it has no parent. A service account can only create projects inside an organization or folder: set <c>CreateProjectRequest.Organization</c> (and <c>OrganizationIsFolder</c> for a folder) to one the credential holds <c>roles/resourcemanager.projectCreator</c> on.
    /// </summary>
    public class ProjectParentRequiredException : FirebaseManagementException
    {
        /// <summary>Creates a new <see cref="ProjectParentRequiredException"/>.</summary>
        public ProjectParentRequiredException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
        }
    }
}
