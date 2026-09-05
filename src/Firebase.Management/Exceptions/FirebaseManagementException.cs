using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Base exception for all failures raised by <c>Firebase.Management</c> clients.
    /// Carries the HTTP status code and the Google API error <c>reason</c> string
    /// (from the <c>error.errors[].reason</c> or <c>error.status</c> payload) so
    /// callers can branch on well-known failure modes without parsing JSON
    /// themselves. More specific exceptions derive from this type for the
    /// failure modes this package expects and names explicitly.
    /// </summary>
    public class FirebaseManagementException : Exception
    {
        /// <summary>The HTTP status code returned by the API, if the failure came from an HTTP response.</summary>
        public HttpStatusCode? StatusCode { get; }

        /// <summary>
        /// The Google API error reason or status string (e.g. <c>"ABORTED"</c>,
        /// <c>"RESOURCE_EXHAUSTED"</c>), when one could be parsed from the response body.
        /// </summary>
        public string? Reason { get; }

        /// <summary>Creates a new <see cref="FirebaseManagementException"/>.</summary>
        public FirebaseManagementException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, innerException)
        {
            StatusCode = statusCode;
            Reason = reason;
        }
    }
}
