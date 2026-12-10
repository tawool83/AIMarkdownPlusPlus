using System;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;

namespace AIMarkdownPlusPlus.Infrastructure.Web
{
    /// <summary>
    /// 모듈에 넘기는 IWebPage. WebViewHost는 패널을 처음 열 때 만들어지므로,
    /// 그 전에 만들어지는 ModuleContext에는 이 대리자를 넣는다.
    /// </summary>
    internal sealed class WebPageProxy : IWebPage
    {
        private readonly Func<WebViewHost> _host;

        public WebPageProxy(Func<WebViewHost> host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        public Task<string> EvaluateAsync(string expression)
        {
            WebViewHost host = _host();
            return host != null ? host.EvaluateAsync(expression) : Task.FromResult<string>(null);
        }

        public Task<bool> PrintToPdfAsync(string path, PdfPrintOptions options)
        {
            WebViewHost host = _host();
            return host != null ? host.PrintToPdfAsync(path, options) : Task.FromResult(false);
        }
    }
}
