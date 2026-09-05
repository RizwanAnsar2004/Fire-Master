using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Http;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// Forwards every request to a caller-supplied <see cref="HttpClient"/> instead
    /// of opening a new connection. A plain <see cref="HttpMessageHandler"/> cannot
    /// be extracted from an arbitrary <see cref="HttpClient"/>, so this wraps the
    /// client itself and delegates <see cref="SendAsync"/> to it.
    /// <para>
    /// Clones the request first: the generated Google.Apis clients' own
    /// <c>ConfigurableMessageHandler</c> retries a request in place (same
    /// <see cref="HttpRequestMessage"/> instance) on a retryable failure, and
    /// .NET refuses to send the same instance twice. Forwarding a clone each
    /// time means every retry attempt reaches the inner client fresh, exactly
    /// like a real network resend would.
    /// </para>
    /// </summary>
    internal sealed class HttpClientForwardingHandler : HttpMessageHandler
    {
        private readonly HttpClient _inner;

        public HttpClientForwardingHandler(HttpClient inner)
        {
            _inner = inner;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var clone = await CloneAsync(request).ConfigureAwait(false);
            return await _inner.SendAsync(clone, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage request)
        {
            var clone = new HttpRequestMessage(request.Method, request.RequestUri)
            {
                Version = request.Version,
            };

            if (request.Content != null)
            {
                var buffer = new MemoryStream();
                await request.Content.CopyToAsync(buffer).ConfigureAwait(false);
                buffer.Position = 0;
                clone.Content = new StreamContent(buffer);
                foreach (var header in request.Content.Headers)
                {
                    clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            foreach (var header in request.Headers)
            {
                clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            return clone;
        }
    }

    /// <summary>
    /// An <see cref="IHttpClientFactory"/> that routes the generated Google.Apis
    /// service clients (Cloud Resource Manager, Cloud Billing, IAM) through the
    /// same constructor-injected <see cref="HttpClient"/> that
    /// <see cref="ManagementApiTransport"/> uses, so a single fake handler makes
    /// every call in the package testable without network access — not just the
    /// hand-written REST calls.
    /// </summary>
    internal sealed class InjectedHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _httpClient;

        public InjectedHttpClientFactory(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public ConfigurableHttpClient CreateHttpClient(CreateHttpClientArgs args)
        {
            var handler = new ConfigurableMessageHandler(new HttpClientForwardingHandler(_httpClient));
            var client = new ConfigurableHttpClient(handler);
            foreach (var initializer in args.Initializers)
            {
                initializer.Initialize(client);
            }
            return client;
        }
    }
}
