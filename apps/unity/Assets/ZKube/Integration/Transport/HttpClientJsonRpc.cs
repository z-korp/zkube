using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZKube.Integration.Transport
{
    public sealed class HttpClientJsonRpc : IJsonRpcHttp, IPublicReadHttp, IDisposable
    {
        private readonly HttpClient client;
        private readonly TimeSpan requestTimeout;
        public HttpClientJsonRpc() : this(new HttpClientHandler { AllowAutoRedirect = false }, TimeSpan.FromSeconds(30)) { }

        public HttpClientJsonRpc(HttpMessageHandler handler, TimeSpan requestTimeout)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (requestTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(requestTimeout));
            this.requestTimeout = requestTimeout;
            client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        }
        public void Dispose() => client.Dispose();
        public Task<string> Post(Uri endpoint, string json, int maximumResponseBytes, CancellationToken cancellation) =>
            Send(new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(json, Encoding.UTF8, "application/json") },
                maximumResponseBytes, cancellation);
        public Task<string> Get(Uri endpoint, int maximumResponseBytes, CancellationToken cancellation) =>
            Send(new HttpRequestMessage(HttpMethod.Get, endpoint), maximumResponseBytes, cancellation);
        private async Task<string> Send(HttpRequestMessage message, int maximumResponseBytes, CancellationToken cancellation)
        {
            using var request = message;
            var caller = cancellation;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(requestTimeout);
            cancellation = deadline.Token;
            try { return await Receive(request, maximumResponseBytes, cancellation).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!caller.IsCancellationRequested)
            { throw new TimeoutException("No answer within " + (int)requestTimeout.TotalSeconds + " s"); }
        }
        private static async Task<string> Said(HttpResponseMessage response, CancellationToken cancellation)
        {
            try
            {
                if (response.Content == null) return null;
                using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                var buffer = new byte[HttpStatusException.BodyBytes]; int filled = 0, count;
                while (filled < buffer.Length && (count = await input.ReadAsync(buffer, filled, buffer.Length - filled, cancellation).ConfigureAwait(false)) > 0) filled += count;
                return new UTF8Encoding(false, false).GetString(buffer, 0, filled);
            }
            catch (Exception error) when (!(error is OperationCanceledException)) { return null; }
        }
        private async Task<string> Receive(HttpRequestMessage request, int maximumResponseBytes, CancellationToken cancellation)
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new HttpStatusException((int)response.StatusCode, await Said(response, cancellation).ConfigureAwait(false));
            if (response.Content.Headers.ContentLength > maximumResponseBytes) throw new FormatException("RPC response exceeds its bound");
            using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await input.ReadAsync(buffer, 0, buffer.Length, cancellation).ConfigureAwait(false)) > 0)
            {
                if (output.Length + count > maximumResponseBytes) throw new FormatException("RPC response exceeds its bound");
                output.Write(buffer, 0, count);
            }
            return new UTF8Encoding(false, true).GetString(output.ToArray());
        }
    }
}
