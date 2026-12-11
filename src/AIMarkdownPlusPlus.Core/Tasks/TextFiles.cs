using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AIMarkdownPlusPlus.Core.Tasks
{
    /// <summary>파일을 어떤 인코딩으로 읽었는가. 고쳐 쓸 때 같은 것으로 쓴다.</summary>
    public enum TextEncodingKind
    {
        Utf8,
        Utf8Bom,
        Utf16Le,
        Utf16Be,

        /// <summary>시스템 코드 페이지(한국어 Windows는 CP949).</summary>
        Ansi,
    }

    /// <summary>읽은 글과 그 인코딩, 줄바꿈.</summary>
    public sealed class DecodedText
    {
        public DecodedText(string text, TextEncodingKind encoding)
        {
            Text = text ?? "";
            Encoding = encoding;
            LineEnding = DetectLineEnding(Text);
        }

        public string Text { get; }

        public TextEncodingKind Encoding { get; }

        /// <summary>가장 많이 쓴 줄바꿈. 줄바꿈이 없으면 "\r\n"(Windows 기본).</summary>
        public string LineEnding { get; }

        private static string DetectLineEnding(string text)
        {
            int crlf = 0, lf = 0, cr = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        crlf++;
                        i++;
                    }
                    else
                    {
                        cr++;
                    }
                }
                else if (text[i] == '\n')
                {
                    lf++;
                }
            }
            if (crlf == 0 && lf == 0 && cr == 0) return "\r\n";
            if (lf > crlf && lf >= cr) return "\n";
            if (cr > crlf && cr > lf) return "\r";
            return "\r\n";
        }
    }

    /// <summary>
    /// 문서 파일 읽기와 쓰기. Notepad++처럼 BOM, UTF-8, 시스템 코드 페이지 순으로 본다. Design Ref: workspace-chat §15.3, §15.6
    /// 고쳐 쓸 때는 읽은 인코딩(BOM 포함)을 그대로 쓴다.
    /// </summary>
    public static class TextFiles
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static string Read(string path)
        {
            return Decode(File.ReadAllBytes(path));
        }

        public static string Decode(byte[] bytes)
        {
            return DecodeDetailed(bytes).Text;
        }

        public static DecodedText DecodeDetailed(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return new DecodedText(Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), TextEncodingKind.Utf8Bom);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return new DecodedText(Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), TextEncodingKind.Utf16Le);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return new DecodedText(Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), TextEncodingKind.Utf16Be);
            }

            try
            {
                return new DecodedText(StrictUtf8.GetString(bytes), TextEncodingKind.Utf8);
            }
            catch (DecoderFallbackException)
            {
                // UTF-8이 아니면 ANSI(한국어 Windows는 CP949)로 본다.
                return new DecodedText(Encoding.Default.GetString(bytes), TextEncodingKind.Ansi);
            }
        }

        /// <summary>
        /// 글을 그 인코딩의 바이트로. ANSI에 없는 글자(이모지 등)가 있으면 null을 돌려준다(물음표로 바꿔 쓰지 않는다).
        /// </summary>
        public static byte[] Encode(string text, TextEncodingKind kind)
        {
            text = text ?? "";
            switch (kind)
            {
                case TextEncodingKind.Utf8Bom: return WithPreamble(new byte[] { 0xEF, 0xBB, 0xBF }, Encoding.UTF8.GetBytes(text));
                case TextEncodingKind.Utf16Le: return WithPreamble(new byte[] { 0xFF, 0xFE }, Encoding.Unicode.GetBytes(text));
                case TextEncodingKind.Utf16Be: return WithPreamble(new byte[] { 0xFE, 0xFF }, Encoding.BigEndianUnicode.GetBytes(text));
                case TextEncodingKind.Ansi:
                    var ansi = (Encoding)Encoding.Default.Clone();
                    ansi.EncoderFallback = EncoderFallback.ExceptionFallback;
                    try
                    {
                        return ansi.GetBytes(text);
                    }
                    catch (EncoderFallbackException)
                    {
                        return null;
                    }
                default: return new UTF8Encoding(false).GetBytes(text);
            }
        }

        /// <summary>파일 내용의 SHA-256(16진수). 제안한 뒤에 파일이 바뀌었는지 볼 때 쓴다.</summary>
        public static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(bytes);
                var text = new StringBuilder(digest.Length * 2);
                foreach (byte b in digest) text.Append(b.ToString("x2"));
                return text.ToString();
            }
        }

        private static byte[] WithPreamble(byte[] preamble, byte[] body)
        {
            var result = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
            return result;
        }
    }
}
