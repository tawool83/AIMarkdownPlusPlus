using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;

namespace AIMarkdownPlusPlus.Infrastructure.Settings
{
    /// <summary>
    /// {설정 폴더}\{kind}\{group}\{name}.json. 대화 기록이 쓴다. Design Ref: workspace-chat §14.7 기록
    /// 설정 파일과 같은 방식으로 임시 파일에 쓰고 바꿔치기한다.
    /// </summary>
    public sealed class RecordStore : IRecordStore
    {
        private const string Extension = ".json";
        private static readonly Regex SafeName = new Regex("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant);

        private readonly string _root;

        /// <param name="configDirectory">플러그인 설정 폴더.</param>
        /// <param name="kind">그 아래 폴더 이름. 예: chats</param>
        public RecordStore(string configDirectory, string kind)
        {
            if (string.IsNullOrEmpty(configDirectory)) throw new ArgumentException("config directory is required", nameof(configDirectory));
            if (!IsSafe(kind)) throw new ArgumentException("kind must be a simple name", nameof(kind));
            _root = Path.Combine(configDirectory, kind);
        }

        public static bool IsSafe(string name)
        {
            return name != null && SafeName.IsMatch(name);
        }

        public IReadOnlyList<string> List(string group)
        {
            if (!IsSafe(group)) return new string[0];

            string directory = Path.Combine(_root, group);
            try
            {
                if (!Directory.Exists(directory)) return new string[0];
                return Directory.GetFiles(directory, "*" + Extension)
                    .Select(Path.GetFileNameWithoutExtension)
                    .Where(IsSafe)
                    .ToArray();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Error("Records: could not list " + group, ex);
                return new string[0];
            }
        }

        public string Read(string group, string name)
        {
            string path = PathOf(group, name);
            if (path == null) return null;

            try
            {
                return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Error("Records: could not read " + group + "/" + name, ex);
                return null;
            }
        }

        public bool Write(string group, string name, string text)
        {
            string path = PathOf(group, name);
            if (path == null) return false;

            string temp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temp, text ?? "", new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null);
                }
                else
                {
                    File.Move(temp, path);
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Error("Records: could not write " + group + "/" + name, ex);
                return false;
            }
        }

        public bool Delete(string group, string name)
        {
            string path = PathOf(group, name);
            if (path == null) return false;

            try
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Error("Records: could not delete " + group + "/" + name, ex);
                return false;
            }
        }

        private string PathOf(string group, string name)
        {
            if (!IsSafe(group) || !IsSafe(name)) return null;
            return Path.Combine(_root, group, name + Extension);
        }
    }
}
