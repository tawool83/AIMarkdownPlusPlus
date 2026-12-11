using Xunit;

// 화면 글의 언어(UiText, CoreText)는 플러그인 하나에 하나뿐인 전역 상태다.
// LocalizationTests가 영어로 바꿔 보는 동안 다른 테스트가 한국어 글을 확인하면 어긋나므로,
// 테스트를 한 번에 하나씩 돌린다. 모두 Notepad++ 없이 도는 빠른 단위 테스트다.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
