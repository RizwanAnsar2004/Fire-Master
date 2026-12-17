using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Auth.OAuth2;
using Newtonsoft.Json;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// The only place in this package that knows a raw URL, host, or HTTP verb
    /// for the Firebase Management, App Distribution, and Service Usage REST
    /// APIs. These calls are hand-written rather than going through Google's
    /// generated clients for those APIs; when they break, this is the one file
    /// that needs to change. Cloud Resource Manager, Cloud Billing, and IAM go through
    /// their generated Google.Apis.* clients instead — see
    /// <see cref="InjectedHttpClientFactory"/> for how those share the same
    /// constructor-injected <see cref="HttpClient"/>.
    /// <para>
    /// Owns authentication (a bearer token minted from the supplied
    /// <see cref="GoogleCredential"/> on every request), exponential
    /// backoff-with-jitter retry on HTTP 429 and 503, and mapping failed
    /// responses to typed exceptions from <see cref="Firebase.Management.Exceptions"/>.
    /// </para>
    /// </summary>
    internal sealed class ManagementApiTransport
    {
        /// <summary>Base URL for the Firebase Management API (v1beta1, confirmed current as of 2026-09-05 — see docs/research-findings.md).</summary>
        internal const string FirebaseManagementBaseUrl = "https://firebase.googleapis.com/v1beta1";

        /// <summary>Base URL for the Firebase App Distribution API (v1).</summary>
        internal const string AppDistributionBaseUrl = "https://firebaseappdistribution.googleapis.com/v1";

        /// <summary>Base URL for App Distribution's media-upload host, distinct from the regular API host.</summary>
        internal const string AppDistributionUploadBaseUrl = "https://firebaseappdistribution.googleapis.com/upload/v1";

        /// <summary>Base URL for the Service Usage API (used only for <c>services:batchEnable</c>).</summary>
        internal const string ServiceUsageBaseUrl = "https://serviceusage.googleapis.com/v1";

        private const int MaxAttempts = 5;
        private const int BaseDelayMillis = 250;
        private const int MaxJitterMillis = 250;

        private static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
        };

        private readonly HttpClient _httpClient;
        private readonly GoogleCredential _credential;
        private readonly Random _jitter = new Random();

        /// <summary>Creates a transport that authenticates with <paramref name="credential"/> and sends requests through <paramref name="httpClient"/>.</summary>
        public ManagementApiTransport(HttpClient httpClient, GoogleCredential credential)
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _credential = credential ?? throw new ArgumentNullException(nameof(credential));
        }

        /// <summary>Sends a GET request and deserializes the JSON response body as <typeparamref name="T"/>.</summary>
        public Task<T> GetAsync<T>(string url, CancellationToken cancellationToken) where T : class
            => SendAsync<T>(() => new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);

        /// <summary>Sends a POST request with an optional JSON body and deserializes the JSON response body as <typeparamref name="T"/>.</summary>
        public Task<T> PostAsync<T>(string url, object? body, CancellationToken cancellationToken) where T : class
            => SendAsync<T>(() => CreateJsonRequest(HttpMethod.Post, url, body), cancellationToken);

        /// <summary>Sends a PATCH request with a JSON body and deserializes the JSON response body as <typeparamref name="T"/>.</summary>
        public Task<T> PatchAsync<T>(string url, object? body, CancellationToken cancellationToken) where T : class
            => SendAsync<T>(() => CreateJsonRequest(HttpMethodPatch, url, body), cancellationToken);

        /// <summary>Sends a DELETE request, discarding any response body.</summary>
        public Task DeleteAsync(string url, CancellationToken cancellationToken)
            => SendAsync<VoidResult>(() => new HttpRequestMessage(HttpMethod.Delete, url), cancellationToken);

        /// <summary>
        /// Sends a raw binary POST (the App Distribution upload protocol: single-shot,
        /// <c>X-Goog-Upload-Protocol: raw</c>, not chunked/resumable — see docs/research-findings.md
        /// Q3) with caller-supplied headers, and deserializes the JSON response as <typeparamref name="T"/>.
        /// </summary>
        public Task<T> UploadAsync<T>(string url, byte[] content, IDictionary<string, string> headers, CancellationToken cancellationToken) where T : class
        {
            return SendAsync<T>(() =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new ByteArrayContent(content),
                };
                foreach (var header in headers)
                {
                    if (string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(header.Value);
                    }
                    else
                    {
                        request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }
                }
                return request;
            }, cancellationToken);
        }

        private static readonly HttpMethod HttpMethodPatch = new HttpMethod("PATCH");

        private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string url, object? body)
        {
            var request = new HttpRequestMessage(method, url);
            if (body != null)
            {
                var json = JsonConvert.SerializeObject(body, SerializerSettings);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }
            return request;
        }

        private async Task<T> SendAsync<T>(Func<HttpRequestMessage> requestFactory, CancellationToken cancellationToken) where T : class
        {
            Exception? lastTransportError = null;

            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                if (attempt > 0)
                {
                    await Task.Delay(BackoffDelay(attempt), cancellationToken).ConfigureAwait(false);
                }

                using var request = requestFactory();
                await AttachAuthorizationAsync(request, cancellationToken).ConfigureAwait(false);

                HttpResponseMessage response;
                try
                {
                    response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    lastTransportError = ex;
                    if (attempt == MaxAttempts - 1)
                    {
                        throw;
                    }
                    continue;
                }

                using (response)
                {
                    if (response.IsSuccessStatusCode)
                    {
                        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (string.IsNullOrEmpty(body))
                        {
                            return null!;
                        }
                        return JsonConvert.DeserializeObject<T>(body)!;
                    }

                    var errorBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (IsRetryable(response.StatusCode) && attempt < MaxAttempts - 1)
                    {
                        continue;
                    }

                    throw ExceptionMapper.FromResponse(response.StatusCode, errorBody);
                }
            }

            // Only reached if every attempt threw a transport-level exception that wasn't rethrown above.
            throw lastTransportError ?? new Exceptions.FirebaseManagementException("Request failed after retries with no response.");
        }

        private static bool IsRetryable(HttpStatusCode statusCode)
            => (int)statusCode == 429 || statusCode == HttpStatusCode.ServiceUnavailable;

        private TimeSpan BackoffDelay(int attempt)
        {
            var exponentialMillis = BaseDelayMillis * Math.Pow(2, attempt - 1);
            // System.Random is not thread-safe, and this transport is designed to be shared as a
            // singleton behind FirebaseManagementClient (see README/docs/integration.html) — under
            // concurrent retries, multiple threads could call Next() on the same instance at once.
            // netstandard2.0 has no Random.Shared, so a lock is the minimal safe fix here.
            int jitterMillis;
            lock (_jitter)
            {
                jitterMillis = _jitter.Next(0, MaxJitterMillis);
            }
            return TimeSpan.FromMilliseconds(exponentialMillis + jitterMillis);
        }

        private async Task AttachAuthorizationAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var tokenAccess = (ITokenAccess)_credential;
            string accessToken;
            try
            {
                accessToken = await tokenAccess.GetAccessTokenForRequestAsync(null, cancellationToken).ConfigureAwait(false);
            }
            catch (Google.Apis.Auth.OAuth2.Responses.TokenResponseException ex)
            {
                throw ExceptionMapper.FromTokenResponse(ex);
            }
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        /// <summary>Marker type used internally to mean "no response body expected" (DELETE calls).</summary>
        private sealed class VoidResult
        {
        }
    }
}
