using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace AIMarkdownPlusPlus.Core.Providers
{
    /// <summary>
    /// 공급자들이 함께 쓰는 HTTP 창구. 네트워크로 나가는 곳은 여기 하나다. Design Ref: workspace-chat §14.2, §14.4
    ///
    /// - 응답 헤더를 받는 데까지만 기다린다. 본문(스트림)은 호출한 쪽이 읽는다.
    /// - 첫 응답을 받기 전의 실패만 다시 시도한다(최대 2번). 스트림이 시작된 뒤에는 다시 시도하지 않는다.
    /// - 프록시는 시스템 설정을 따른다.
    /// </summary>
    public sealed class HttpSender : IDisposable
    {
        public const int MaxRetries = 2;

        private static readonly TimeSpan[] Backoff = { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3) };

        /// <summary>서버가 이보다 오래 기다리라고 하면 기다리지 않고 실패로 돌려준다.</summary>
        private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);

        private readonly HttpClient _client;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private readonly TimeSpan _firstResponseTimeout;

        /// <param name="handler">테스트는 가짜 처리기를 준다.</param>
        /// <param name="delay">다시 시도하기 전의 기다림. 테스트는 기다리지 않는 것을 준다.</param>
        public HttpSender(
            HttpMessageHandler handler,
            Func<TimeSpan, CancellationToken, Task> delay = null,
            TimeSpan? firstResponseTimeout = null)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            // 답이 몇 분씩 이어질 수 있다. 전체 시간은 제한하지 않고, 첫 응답과 스트림의 공백만 따로 잰다.
            _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            _delay = delay ?? ((time, cancellation) => Task.Delay(time, cancellation));
            _firstResponseTimeout = firstResponseTimeout ?? TimeSpan.FromSeconds(60);
        }

        /// <summary>실제 네트워크를 쓰는 창구.</summary>
        public static HttpSender CreateDefault()
        {
            var handler = new HttpClientHandler();
            try
            {
                // 이 코드는 notepad++.exe 안에서 돈다. 그 프로세스의 .NET 기본값은 오래된 TLS일 수 있어 직접 정한다.
                handler.SslProtocols = SslProtocols.Tls12;
            }
            catch (PlatformNotSupportedException)
            {
            }
            return new HttpSender(handler);
        }

        /// <summary>
        /// 요청을 보내고 성공(2xx) 응답을 돌려준다. 응답은 호출한 쪽이 Dispose한다.
        /// </summary>
        /// <param name="createRequest">시도할 때마다 새 요청을 만든다(요청은 다시 쓸 수 없다).</param>
        /// <param name="describeError">(상태 코드, 본문, 응답 헤더) → 실패. 공급자마다 오류 본문의 모양이 다르다.</param>
        /// <param name="maxRetries">다시 시도할 횟수. 사람이 기다리는 확인 작업은 0을 준다.</param>
        public async Task<HttpResponseMessage> SendAsync(
            Func<HttpRequestMessage> createRequest,
            Func<int, string, HttpResponseHeaders, ProviderException> describeError,
            CancellationToken cancellation,
            int maxRetries = MaxRetries)
        {
            for (int attempt = 0; ; attempt++)
            {
                ProviderException failure;
                TimeSpan? retryAfter = null;

                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(_firstResponseTimeout);
                    HttpResponseMessage response = null;
                    try
                    {
                        using (HttpRequestMessage request = createRequest())
                        {
                            request.Headers.ExpectContinue = false;
                            response = await _client
                                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                                .ConfigureAwait(false);
                        }

                        if (response.IsSuccessStatusCode) return response;

                        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        failure = describeError((int)response.StatusCode, body, response.Headers);
                        retryAfter = RetryAfterOf(response.Headers);
                        response.Dispose();
                    }
                    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                    {
                        if (response != null) response.Dispose();
                        throw new OperationCanceledException(cancellation);
                    }
                    catch (OperationCanceledException ex)
                    {
                        if (response != null) response.Dispose();
                        failure = new ProviderException(ProviderErrorKind.Timeout, null, ex);
                    }
                    catch (ProviderException)
                    {
                        if (response != null) response.Dispose();
                        throw;
                    }
                    catch (Exception ex)
                    {
                        // 연결 실패, DNS, TLS, 중간에 끊김.
                        if (response != null) response.Dispose();
                        failure = new ProviderException(ProviderErrorKind.Network, null, ex);
                    }
                }

                if (!failure.Retryable || attempt >= Math.Min(maxRetries, MaxRetries)) throw failure;

                TimeSpan wait = retryAfter ?? Backoff[attempt];
                if (wait > MaxRetryAfter) throw failure;

                await _delay(wait, cancellation).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            _client.Dispose();
        }

        private static TimeSpan? RetryAfterOf(HttpResponseHeaders headers)
        {
            RetryConditionHeaderValue value = headers.RetryAfter;
            if (value == null) return null;

            if (value.Delta.HasValue) return value.Delta.Value < TimeSpan.Zero ? TimeSpan.Zero : value.Delta.Value;
            if (value.Date.HasValue)
            {
                TimeSpan until = value.Date.Value - DateTimeOffset.UtcNow;
                return until < TimeSpan.Zero ? TimeSpan.Zero : until;
            }
            return null;
        }
    }
}
