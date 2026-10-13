using System;
using System.Net;

namespace Firebase.Management.Exceptions
{
    /// <summary>
    /// Thrown when granting a role is refused because the member is outside the domains the organization allows (the
    /// <c>iam.allowedPolicyMemberDomains</c> policy, on by default for organizations created since May 2024) — typically a
    /// personal Gmail account. Use an account in the organization's domain, or have an organization policy administrator
    /// relax the constraint.
    /// </summary>
    public class MemberNotAllowedException : FirebaseManagementException
    {
        /// <summary>Creates a new <see cref="MemberNotAllowedException"/>.</summary>
        public MemberNotAllowedException(string message, HttpStatusCode? statusCode = null, string? reason = null, Exception? innerException = null)
            : base(message, statusCode, reason, innerException)
        {
        }
    }
}
