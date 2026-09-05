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

        private static FirebaseManagementException Map(HttpStatusCode statusCode, string message, string? reason, string? rawBodyForMarkerSearch)
        {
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

            if ((int)statusCode == 429)
            {
                return new ProjectQuotaExceededException(message, statusCode, reason ?? "RESOURCE_EXHAUSTED");
            }

            return new FirebaseManagementException(message, statusCode, reason);
        }

        private static bool ContainsKeyCreationDisabledMarker(string? text)
            => text != null && text.IndexOf("disableServiceAccountKeyCreation", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
