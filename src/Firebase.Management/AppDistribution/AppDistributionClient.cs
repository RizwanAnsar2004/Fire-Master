using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Firebase.Management.Internal;
using Firebase.Management.Models;
using Newtonsoft.Json.Linq;

namespace Firebase.Management.AppDistribution
{
    /// <summary>
    /// Uploads builds to Firebase App Distribution and distributes them to
    /// testers. The upload protocol (confirmed during Milestone 0 research
    /// against both <c>firebase-tools</c> and the official fastlane plugin,
    /// independently agreeing): a single-shot <c>X-Goog-Upload-Protocol: raw</c>
    /// POST of the whole binary — not chunked or resumable, despite the
    /// <c>X-Goog-Upload-*</c> header family's usual resumable-upload connotation.
    /// </summary>
    public sealed class AppDistributionClient
    {
        private const string UploadBaseUrl = ManagementApiTransport.AppDistributionUploadBaseUrl;
        private const string BaseUrl = ManagementApiTransport.AppDistributionBaseUrl;

        private readonly ManagementApiTransport _transport;
        private readonly OperationPoller _poller;

        internal AppDistributionClient(ManagementApiTransport transport, OperationPoller poller)
        {
            _transport = transport;
            _poller = poller;
        }

        /// <summary>
        /// Uploads an Android binary (APK or AAB), optionally sets its release
        /// notes, and optionally distributes it to tester groups and/or
        /// individual tester emails — in that order, matching the App
        /// Distribution upload sequence exactly. <paramref name="app"/>
        /// supplies the project number internally, so the caller never needs
        /// to know App Distribution addresses apps by project number rather
        /// than project id.
        /// </summary>
        public Task<AppDistributionRelease> UploadAsync(
            AndroidApp app,
            string binaryPath,
            IEnumerable<string>? groups = null,
            string? notes = null,
            IEnumerable<string>? emails = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(app, nameof(app));
            Guard.NotNullOrEmpty(binaryPath, nameof(binaryPath));
            return UploadCoreAsync(app.AppDistributionResourceName, binaryPath, groups, notes, emails, cancellationToken);
        }

        /// <summary>Uploads an iOS binary (IPA), optionally sets its release notes, and optionally distributes it to tester groups and/or individual tester emails.</summary>
        public Task<AppDistributionRelease> UploadAsync(
            IosApp app,
            string binaryPath,
            IEnumerable<string>? groups = null,
            string? notes = null,
            IEnumerable<string>? emails = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(app, nameof(app));
            Guard.NotNullOrEmpty(binaryPath, nameof(binaryPath));
            return UploadCoreAsync(app.AppDistributionResourceName, binaryPath, groups, notes, emails, cancellationToken);
        }

        private async Task<AppDistributionRelease> UploadCoreAsync(
            string appResourceName,
            string binaryPath,
            IEnumerable<string>? groups,
            string? notes,
            IEnumerable<string>? emails,
            CancellationToken cancellationToken)
        {
            var release = await UploadBinaryAsync(appResourceName, binaryPath, cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(notes))
            {
                await SetReleaseNotesAsync(release.Name, notes!, cancellationToken).ConfigureAwait(false);
            }

            var groupList = groups?.ToList() ?? new List<string>();
            var emailList = emails?.ToList() ?? new List<string>();
            if (groupList.Count > 0 || emailList.Count > 0)
            {
                await DistributeAsync(release.Name, groupList, emailList, cancellationToken).ConfigureAwait(false);
            }

            return release;
        }

        private async Task<AppDistributionRelease> UploadBinaryAsync(string appResourceName, string binaryPath, CancellationToken cancellationToken)
        {
            byte[] fileBytes;
            try
            {
                // netstandard2.0 has no File.ReadAllBytesAsync; this is a local disk read, not the network call.
                fileBytes = File.ReadAllBytes(binaryPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Every other failure mode in this package is a typed, catchable FirebaseManagementException —
                // a raw BCL exception leaking through here for a missing/unreadable file was the one
                // inconsistency (found during QA, see docs/BRIEF.md's "no URL string outside the
                // transport" spirit extended to "no untyped exception outside I/O boundaries").
                throw new FirebaseManagementException($"Could not read the binary at '{binaryPath}': {ex.Message}", innerException: ex);
            }
            var fileName = Path.GetFileName(binaryPath);

            var headers = new Dictionary<string, string>
            {
                ["X-Goog-Upload-File-Name"] = Uri.EscapeDataString(fileName),
                ["X-Goog-Upload-Protocol"] = "raw",
                ["Content-Type"] = "application/octet-stream",
            };

            var url = $"{UploadBaseUrl}/{appResourceName}/releases:upload";
            var operation = await _transport.UploadAsync<Operation>(url, fileBytes, headers, cancellationToken).ConfigureAwait(false);
            var uploadResult = await _poller.PollJsonOperationAsync<UploadReleaseResponse>(_transport, operation, BaseUrl, cancellationToken).ConfigureAwait(false);

            var release = uploadResult.Release
                ?? throw new FirebaseManagementException("App Distribution upload completed but returned no release.");
            release.Outcome = ParseOutcome(uploadResult.Result);
            return release;
        }

        private async Task SetReleaseNotesAsync(string releaseName, string notes, CancellationToken cancellationToken)
        {
            var url = $"{BaseUrl}/{releaseName}?updateMask=release_notes.text";
            var body = new { name = releaseName, releaseNotes = new { text = notes } };
            await _transport.PatchAsync<JObject>(url, body, cancellationToken).ConfigureAwait(false);
        }

        private async Task DistributeAsync(string releaseName, List<string> groupAliases, List<string> testerEmails, CancellationToken cancellationToken)
        {
            var url = $"{BaseUrl}/{releaseName}:distribute";
            var body = new { testerEmails, groupAliases };
            await _transport.PostAsync<JObject>(url, body, cancellationToken).ConfigureAwait(false);
        }

        private static UploadOutcome ParseOutcome(string? result)
        {
            switch (result)
            {
                case "RELEASE_UPDATED":
                    return UploadOutcome.Updated;
                case "RELEASE_UNMODIFIED":
                    return UploadOutcome.Unmodified;
                default:
                    return UploadOutcome.Created;
            }
        }
    }
}
