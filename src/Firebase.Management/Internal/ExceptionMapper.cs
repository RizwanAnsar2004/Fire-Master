using System.Linq;
using System.Net;
using Firebase.Management.Exceptions;
using Newtonsoft.Json;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// Turns a failed Google API response into one of the package's typed
    /// exceptions. Matches on status code first and the fine-grained
    /// <c>reason</c>/<c>status</c> string second, so an unexpected or renamed
    /// reason string degrades to the generic <see cref="FirebaseManagementException"/>
    /// instead of silently mismatching (see docs/research-findings.md, "Error
    /// handling" — the exact reason strings for quota-exceeded and
    /// key-creation-disabled were corroborated from secondary sources, not a
    /// captured live fixture).
    /// <para>
    /// Two entry points feed the same mapping: <see cref="FromResponse"/> for
    /// <see cref="ManagementApiTransport"/>'s hand-written REST calls, and
    /// <see cref="FromGoogleApiException"/> for the generated Cloud Resource
    /// Manager / Cloud Billing / IAM clients, which parse the identical error
    /// envelope themselves and throw <see cref="Google.GoogleApiException"/>.
    /// </para>
    /// </summary>
    internal static class ExceptionMapper
    {
        public static FirebaseManagementException FromResponse(HttpStatusCode statusCode, string? errorBody)
        {
            string? parsedMessage = null;
            string? reason = null;

            if (!string.IsNullOrEmpty(errorBody))
            {
                try
                {
                    var envelope = JsonConvert.DeserializeObject<GoogleErrorEnvelope>(errorBody!);
                    parsedMessage = envelope?.Error?.Message;
                    reason = envelope?.Error?.Status ?? envelope?.Error?.Errors?.Find(e => e.Reason != null)?.Reason;
                }
                catch (JsonException)
                {
                    // Body wasn't the expected error envelope; fall through with the raw body as the message.
                }
            }

            var fallbackMessage = $"Request failed with status {(int)statusCode}.";
            string message = !string.IsNullOrEmpty(parsedMessage) ? parsedMessage! : (!string.IsNullOrEmpty(errorBody) ? errorBody! : fallbackMessage);
            return Map(statusCode, message, reason, errorBody);
        }

        public static FirebaseManagementException FromGoogleApiException(Google.GoogleApiException ex)
        {
            var reason = ex.Error?.Errors?.FirstOrDefault(e => e.Reason != null)?.Reason;
            var message = ex.Error?.Message ?? ex.Message;
            return Map(ex.HttpStatusCode, message, reason, ex.Error?.ErrorResponseContent ?? ex.Message);
        }

        /// <summary>
        /// Google's token endpoint refused the credential before any API was called — a disabled or deleted service
        /// account (<c>invalid_grant: account not found</c>), a deleted or revoked key (<c>invalid_grant: Invalid JWT
        /// Signature</c>), and so on. Surfaced as <see cref="CredentialRejectedException"/> rather than leaking
        /// Google.Apis.Auth's own exception type.
        /// </summary>
        public static CredentialRejectedException FromTokenResponse(Google.Apis.Auth.OAuth2.Responses.TokenResponseException ex)
        {
            var code = ex.Error?.Error;
            var description = ex.Error?.ErrorDescription;
            var detail = string.IsNullOrEmpty(description) ? code ?? ex.Message : $"{code}: {description}";
            return new CredentialRejectedException(
                $"Google rejected the credential ({detail}). The service account may be disabled or deleted, or the key " +
                "deleted or revoked — check it under IAM & Admin → Service Accounts.",
                ex.StatusCode, code, ex);
        }

        private static FirebaseManagementException Map(HttpStatusCode statusCode, string message, string? reason, string? rawBodyForMarkerSearch)
        {
            // Checked first and on any status: Google has answered this with more than one status code.
            if (ContainsMarker(message, "without a parent") || ContainsMarker(rawBodyForMarkerSearch, "without a parent"))
            {
                return new ProjectParentRequiredException(
                    $"{message} A service account can only create projects inside an organization or folder: set " +
                    "CreateProjectRequest.Organization (and OrganizationIsFolder for a folder) to one the credential holds " +
                    "roles/resourcemanager.projectCreator on.",
                    statusCode, reason);
            }

            // Also status-independent. Google's live wording (seen against a 2026 secure-by-default organization) is
            // "Key creation is not allowed on this service account." with no constraint name in it.
            if (ContainsKeyCreationDisabledMarker(message) || ContainsKeyCreationDisabledMarker(rawBodyForMarkerSearch))
            {
                return new ServiceAccountKeyCreationDisabledException(
                    $"{message} The organization policy iam.disableServiceAccountKeyCreation (on by default for organizations " +
                    "created since May 2024) blocks it; an organization policy administrator can relax it for this project or folder.",
                    statusCode, reason);
            }

            // "User someone@example.com does not exist." — narrow on purpose: "The project does not exist" is something else.
            if (System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(User|Group|Service account|serviceAccount):?\s*\S+\s+does not exist", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                return new MemberNotFoundException(
                    $"{message} Google has no account for that member — an email address must be a Google account (or a Google " +
                    "Workspace / Cloud Identity user) to be given access.",
                    statusCode, reason);
            }

            if (ContainsMarker(message, "do not belong to a permitted customer") || ContainsMarker(rawBodyForMarkerSearch, "allowedPolicyMemberDomains"))
            {
                return new MemberNotAllowedException(
                    $"{message} The organization only allows members from its own domain (iam.allowedPolicyMemberDomains); use an " +
                    "account in that domain or have an organization policy administrator relax it.",
                    statusCode, reason);
            }

            if (statusCode == HttpStatusCode.Unauthorized)
            {
                return new CredentialRejectedException(
                    $"{message} Google did not accept the credential — the service account may be disabled or deleted, or the " +
                    "key deleted or revoked.",
                    statusCode, reason);
            }
            if (statusCode == HttpStatusCode.Conflict)
            {
                // 409 is overloaded across these APIs: "ALREADY_EXISTS" (a real create
                // conflict — ids are globally unique) is a completely different situation
                // from "ABORTED" (a setIamPolicy etag conflict from concurrent writers,
                // which the caller is expected to retry, not treat as an unavailable id).
                // firebase-tools checks status code alone for project creation with no
                // reason string available (see docs/research-findings.md, Q6), so an
                // absent/unparsed reason still defaults to the create-conflict case; an
                // explicit "ABORTED" is the one value that must NOT be treated that way.
                if (reason != "ABORTED")
                {
                    return new ProjectIdUnavailableException(message, statusCode, reason);
                }

                return new FirebaseManagementException(message, statusCode, reason);
            }

            if (statusCode == HttpStatusCode.Forbidden)
            {
                if (ContainsKeyCreationDisabledMarker(message) || ContainsKeyCreationDisabledMarker(rawBodyForMarkerSearch))
                {
                    return new ServiceAccountKeyCreationDisabledException(message, statusCode, reason);
                }

                if (reason == "resource-manager-project-creation-limit" ||
                    reason == "RESOURCE_EXHAUSTED" ||
                    (message.IndexOf("quota", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                     message.IndexOf("project", System.StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return new ProjectQuotaExceededException(message, statusCode, reason);
                }
            }

            if (statusCode == HttpStatusCode.Forbidden)
            {
                if (reason == "SERVICE_DISABLED" || reason == "accessNotConfigured" ||
                    ContainsMarker(rawBodyForMarkerSearch, "SERVICE_DISABLED") ||
                    ContainsMarker(message, "has not been used in project") || ContainsMarker(message, "it is disabled"))
                {
                    return new ApiNotEnabledException(message, statusCode, reason ?? "SERVICE_DISABLED");
                }

                // Every other 403: authenticated, but missing a role.
                return new PermissionDeniedException(
                    $"{message} The credential is missing a role this call needs.", statusCode, reason ?? "PERMISSION_DENIED");
            }

            if ((int)statusCode == 429)
            {
                return new ProjectQuotaExceededException(message, statusCode, reason ?? "RESOURCE_EXHAUSTED");
            }

            return new FirebaseManagementException(message, statusCode, reason);
        }

        private static bool ContainsKeyCreationDisabledMarker(string? text) =>
            ContainsMarker(text, "disableServiceAccountKeyCreation") || ContainsMarker(text, "Key creation is not allowed");

        private static bool ContainsMarker(string? text, string marker)
            => text != null && text.IndexOf(marker, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
