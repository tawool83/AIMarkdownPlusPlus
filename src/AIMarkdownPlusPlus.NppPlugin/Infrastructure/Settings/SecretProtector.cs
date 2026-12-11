using System;
using System.Security.Cryptography;
using System.Text;

namespace AIMarkdownPlusPlus.Infrastructure.Settings
{
    /// <summary>
    /// API 키를 Windows DPAPI로 암호화한다. Design Ref: workspace-chat §14.6
    ///
    /// 암호를 푸는 열쇠는 이 PC의 Windows 사용자 계정에 묶여 있다. 설정 파일을 다른 PC나 다른 계정으로 가져가면
    /// 풀리지 않는다. 같은 계정으로 도는 다른 프로그램은 풀 수 있다.
    /// DPAPI를 쓰는 곳은 여기 하나다(테스트가 강제한다).
    /// </summary>
    public static class SecretProtector
    {
        // 다른 프로그램이 만든 DPAPI 값과 섞이지 않게 하는 용도 구분값. 비밀이 아니다.
        private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("AIMarkdownPlusPlus.ApiKey.v1");

        /// <summary>평문을 암호화해 base64로 돌려준다.</summary>
        public static string Protect(string plain)
        {
            if (plain == null) throw new ArgumentNullException(nameof(plain));

            byte[] data = Encoding.UTF8.GetBytes(plain);
            try
            {
                return Convert.ToBase64String(ProtectedData.Protect(data, Purpose, DataProtectionScope.CurrentUser));
            }
            finally
            {
                Array.Clear(data, 0, data.Length);
            }
        }

        /// <summary>암호문을 푼다. 다른 PC나 다른 계정에서 만든 값, 깨진 값이면 false.</summary>
        public static bool TryUnprotect(string cipher, out string plain)
        {
            plain = null;
            if (string.IsNullOrWhiteSpace(cipher)) return false;

            try
            {
                byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(cipher), Purpose, DataProtectionScope.CurrentUser);
                try
                {
                    plain = Encoding.UTF8.GetString(data);
                }
                finally
                {
                    Array.Clear(data, 0, data.Length);
                }
                return plain.Length > 0;
            }
            catch (FormatException)
            {
                return false;
            }
            catch (CryptographicException)
            {
                return false;
            }
        }
    }
}
