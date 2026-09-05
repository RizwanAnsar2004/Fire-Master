using System;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// Polls a Google long-running operation until it finishes and returns its
    /// typed result. Shared by every client in the package — Cloud Resource
    /// Manager, Firebase Management, Service Usage, and App Distribution all
    /// expose the same <c>{name, done, error, response}</c> envelope (confirmed
    /// during Milestone 0 research), so one generic loop, parameterized by how
    /// to fetch/inspect the operation, covers all of them. Constraint 5: no
    /// public method ever returns the raw operation — every call site here
    /// extracts a finished, typed resource before returning.
    /// </summary>
    internal sealed class OperationPoller
    {
        private readonly TimeSpan _pollInterval;
        private readonly TimeSpan _timeout;

        /// <summary>Creates a poller with the given cadence and overall timeout.</summary>
        public OperationPoller(TimeSpan? pollInterval = null, TimeSpan? timeout = null)
        {
            _pollInterval = pollInterval ?? TimeSpan.FromSeconds(2);
            _timeout = timeout ?? TimeSpan.FromMinutes(5);
        }

        /// <summary>
        /// Repeatedly fetches the operation via <paramref name="fetchOperation"/> until
        /// <paramref name="isDone"/> reports completion, then returns the result extracted
        /// by <paramref name="getResult"/>. Throws <see cref="FirebaseManagementException"/>
        /// if the operation completes with an error, returns no result payload, or does not
        /// finish before the configured timeout.
        /// </summary>
        public async Task<TResult> PollAsync<TOperation, TResult>(
            Func<CancellationToken, Task<TOperation>> fetchOperation,
            Func<TOperation, bool> isDone,
            Func<TOperation, string?> getError,
            Func<TOperation, TResult?> getResult,
            CancellationToken cancellationToken)
            where TResult : class
        {
            var deadline = DateTime.UtcNow + _timeout;

            while (true)
            {
                var operation = await fetchOperation(cancellationToken).ConfigureAwait(false);

                if (isDone(operation))
                {
                    var error = getError(operation);
                    if (error != null)
                    {
                        throw new FirebaseManagementException($"Operation failed: {error}");
                    }

                    return getResult(operation)
                        ?? throw new FirebaseManagementException("Operation completed but returned no response payload.");
                }

                if (DateTime.UtcNow >= deadline)
                {
                    throw new FirebaseManagementException($"Timed out after {_timeout} waiting for the operation to complete.");
                }

                await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Convenience overload for the hand-written REST APIs (Firebase Management,
        /// App Distribution, Service Usage), whose operations are all deserialized into
        /// the shared internal <see cref="Operation"/> DTO.
        /// </summary>
        public Task<TResult> PollJsonOperationAsync<TResult>(
            ManagementApiTransport transport,
            string operationGetUrl,
            CancellationToken cancellationToken)
            where TResult : class
        {
            return PollAsync<Operation, TResult>(
                ct => transport.GetAsync<Operation>(operationGetUrl, ct),
                op => op.Done,
                op => op.Error?.Message,
                op => op.DeserializeResponse<TResult>(),
                cancellationToken);
        }

        /// <summary>
        /// Same as <see cref="PollJsonOperationAsync{TResult}(ManagementApiTransport, string, CancellationToken)"/>,
        /// but starts from an operation already in hand (e.g. the immediate response of the POST that
        /// kicked the operation off), avoiding a redundant GET when it happens to already be done.
        /// </summary>
        public Task<TResult> PollJsonOperationAsync<TResult>(
            ManagementApiTransport transport,
            Operation initialOperation,
            string operationBaseUrl,
            CancellationToken cancellationToken)
            where TResult : class
        {
            if (initialOperation.Done)
            {
                if (initialOperation.Error != null)
                {
                    throw new FirebaseManagementException($"Operation failed: {initialOperation.Error.Message}");
                }
                return Task.FromResult(
                    initialOperation.DeserializeResponse<TResult>()
                        ?? throw new FirebaseManagementException("Operation completed but returned no response payload."));
            }

            var operationGetUrl = $"{operationBaseUrl}/{initialOperation.Name}";
            return PollJsonOperationAsync<TResult>(transport, operationGetUrl, cancellationToken);
        }
    }
}
