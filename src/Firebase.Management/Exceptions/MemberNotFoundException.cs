using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when granting a role is refused because Google has no account for the member — typically an email
    /// address that is not a Google account (a work address on a domain without Google Workspace). The person needs a
    /// Google account for that address, or a different address.
    /// </summary>
    public class MemberNotFoundException : FirebaseManagementException
    {
        /// <summary>Creates a new <see cref="MemberNotFoundException"/>.</summary>
        public MemberNotFoundException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
        }
    }
}
