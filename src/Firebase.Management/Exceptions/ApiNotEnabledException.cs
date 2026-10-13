using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when a Google API the call depends on is not enabled in the project the credential's requests are billed to (Google's <c>SERVICE_DISABLED</c>). Enable it under APIs &amp; Services in that project; Google's message includes the link.
    /// </summary>
    public class ApiNotEnabledException : FirebaseManagementException
    {
        /// <summary>Creates a new <see cref="ApiNotEnabledException"/>.</summary>
        public ApiNotEnabledException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
        }
    }
}
