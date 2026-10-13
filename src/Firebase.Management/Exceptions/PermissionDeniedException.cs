using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when the credential is authenticated but lacks a role the call needs (HTTP 403). <see cref="Permission"/> names the missing IAM permission when Google says which one.
    /// </summary>
    public class PermissionDeniedException : FirebaseManagementException
    {
        /// <summary>The IAM permission Google said was missing (e.g. <c>resourcemanager.projects.create</c>), when it named one.</summary>
        public string? Permission { get; }

        /// <summary>Creates a new <see cref="PermissionDeniedException"/>.</summary>
        public PermissionDeniedException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
            var match = System.Text.RegularExpressions.Regex.Match(message ?? "", @"[Pp]ermission[ '""`]+([a-z]+(?:\.[A-Za-z]+)+)");
            Permission = match.Success ? match.Groups[1].Value : null;
        }
    }
}
