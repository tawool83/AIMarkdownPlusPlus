using System.Collections.Generic;

namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>
    /// 설정 폴더 아래의 작은 글 파일들. 모듈이 경로를 직접 만들지 않게 한다. Design Ref: workspace-chat §14.7 기록
    ///
    /// 묶음(group)과 이름(name)은 영문 소문자, 숫자, '-'만 쓴다. 그 밖의 값은 아무것도 하지 않는다(경로 밖으로 나가지 않는다).
    /// 실패는 예외 대신 반환값으로 알린다. 모두 UI 스레드에서 불러도 될 만큼 작은 파일을 다룬다.
    /// </summary>
    public interface IRecordStore
    {
        /// <summary>묶음 안의 이름들. 묶음이 없으면 빈 목록.</summary>
        IReadOnlyList<string> List(string group);

        /// <summary>내용. 없거나 읽지 못하면 null.</summary>
        string Read(string group, string name);

        /// <summary>임시 파일에 쓴 뒤 바꿔치기한다. 쓰는 도중에 꺼져도 앞의 내용이 남는다.</summary>
        bool Write(string group, string name, string text);

        bool Delete(string group, string name);
    }
}
