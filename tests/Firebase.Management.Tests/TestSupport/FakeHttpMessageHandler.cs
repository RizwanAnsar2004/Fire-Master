using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Firebase.Management.Tests.TestSupport
{
    /// <summary>
    /// A scripted <see cref="HttpMessageHandler"/>: enqueue the responses you
    /// expect, in the order the code under test should request them, and this
    /// hands them back one at a time. No network access, ever — this is what
    /// makes the whole package's test suite runnable in CI.
    /// </summary>
    public sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly object _sync = new object();
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responders = new Queue<Func<HttpRequestMessage, HttpResponseMessage>>();

        /// <summary>Every request this handler has received so far, in order.</summary>
        public List<HttpRequestMessage> Requests { get; } = new List<HttpRequestMessage>();

        /// <summary>Queues a JSON response with the given status code.</summary>
        public FakeHttpMessageHandler EnqueueJson(HttpStatusCode statusCode, string json)
        {
            _responders.Enqueue(_ => new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
            return this;
        }

        /// <summary>Queues an empty successful response (e.g. for a DELETE call).</summary>
        public FakeHttpMessageHandler EnqueueEmpty(HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _responders.Enqueue(_ => new HttpResponseMessage(statusCode));
            return this;
        }

        /// <summary>Queues a fully custom response, for tests that need to inspect the request first.</summary>
        public FakeHttpMessageHandler Enqueue(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responders.Enqueue(responder);
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Locked so concurrent callers (see TC-EDGE-007) exercise real concurrency in the
            // code under test without the test double itself racing on a plain List<T>/Queue<T>
            // and producing a false-positive failure that has nothing to do with the package.
            Func<HttpRequestMessage, HttpResponseMessage> responder;
            lock (_sync)
            {
                Requests.Add(request);

                if (_responders.Count == 0)
                {
                    throw new InvalidOperationException($"No fake response queued for {request.Method} {request.RequestUri}.");
                }

                responder = _responders.Dequeue();
            }
            return Task.FromResult(responder(request));
        }
    }
}
