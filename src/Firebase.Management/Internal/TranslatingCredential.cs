using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Http;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// The generated Google.Apis clients fetch access tokens inside their own message handler, so a rejected
    /// credential would surface from them as Google.Apis.Auth's <see cref="TokenResponseException"/> at whichever
    /// call happened to go first. This sits in the handler's single <c>Credential</c> slot in place of the real
    /// credential and turns that into the package's <c>CredentialRejectedException</c> — one place, every client.
    /// </summary>
    internal sealed class TranslatingCredential : IConfigurableHttpClientInitializer, IHttpExecuteInterceptor, IHttpUnsuccessfulResponseHandler
    {
        private readonly GoogleCredential _credential;
        private IHttpExecuteInterceptor? _installed;

        public TranslatingCredential(GoogleCredential credential) => _credential = credential;

        /// <summary>Lets the real credential set the client up, then takes its place, keeping whatever it installed to delegate to.</summary>
        public void Initialize(ConfigurableHttpClient httpClient)
        {
            ((IConfigurableHttpClientInitializer)_credential).Initialize(httpClient);
            _installed = httpClient.MessageHandler.Credential;
            httpClient.MessageHandler.Credential = this;
        }

        public async Task InterceptAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_installed == null) return;
            try
            {
                await _installed.InterceptAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (TokenResponseException ex)
            {
                throw ExceptionMapper.FromTokenResponse(ex);
            }
        }

        public Task<bool> HandleResponseAsync(HandleUnsuccessfulResponseArgs args)
            => _installed is IHttpUnsuccessfulResponseHandler handler ? handler.HandleResponseAsync(args) : Task.FromResult(false);
    }
}
