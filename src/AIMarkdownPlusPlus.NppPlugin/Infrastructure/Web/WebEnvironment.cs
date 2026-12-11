using System;
using System.IO;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using Microsoft.Web.WebView2.Core;

namespace AIMarkdownPlusPlus.Infrastructure.Web
{
    /// <summary>
    /// 모든 패널의 WebView2가 함께 쓰는 환경. Design Ref: workspace-chat §4.5 공유 환경
    /// 환경이 같으면 브라우저 프로세스와 프로필 폴더가 하나다.
    ///
    /// UI 스레드에서만 쓴다.
    /// </summary>
    internal sealed class WebEnvironment
    {
        private readonly string _userDataFolder;
        private Task<CoreWebView2Environment> _task;
        private bool _loaderPrepared;

        public WebEnvironment(string userDataFolder)
        {
            _userDataFolder = userDataFolder;
        }

        /// <summary>
        /// WebView2Loader.dll을 찾을 폴더를 알려 준다. WebView2의 다른 API보다 먼저, 프로세스에서 한 번만 해야 한다.
        /// (두 번째로 부르면 예외가 난다. 패널이 둘이므로 여기서 한 번으로 묶는다.)
        /// </summary>
        public void PrepareLoader()
        {
            if (_loaderPrepared) return;

            CoreWebView2Environment.SetLoaderDllFolderPath(PluginInfo.PluginDirectory);
            _loaderPrepared = true;
        }

        /// <summary>환경을 돌려준다. 처음 부를 때 만들고, 만들기에 실패했으면 다음에 다시 시도한다.</summary>
        public Task<CoreWebView2Environment> GetAsync()
        {
            if (_task == null || _task.IsFaulted || _task.IsCanceled)
            {
                Directory.CreateDirectory(_userDataFolder);
                _task = CoreWebView2Environment.CreateAsync(null, _userDataFolder, null);
                Logger.Info("WebView2 environment created");
            }
            return _task;
        }

        /// <summary>
        /// 이 환경의 브라우저 프로세스가 죽었다. 다음 GetAsync가 새 환경을 만든다.
        /// 다른 패널이 이미 새 환경을 만들었거나 만드는 중이면 그대로 둔다.
        /// </summary>
        public void Invalidate(CoreWebView2Environment failed)
        {
            if (_task == null) return;

            // 죽은 환경은 이미 만들어진 것이므로, 아직 끝나지 않은 작업은 다른 패널이 시작한 새 환경이다.
            if (!_task.IsCompleted) return;
            if (_task.Status == TaskStatus.RanToCompletion && !ReferenceEquals(_task.Result, failed)) return;

            _task = null;
        }
    }
}
