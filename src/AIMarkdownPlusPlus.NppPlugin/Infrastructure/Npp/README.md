# Notepad++ 연동 템플릿 (반입 코드)

이 폴더의 `.cs` 파일은 [NppCSharpPluginPack](https://github.com/molsonkiko/NppCSharpPluginPack)의
`NppCSharpPluginPack/PluginInfrastructure/`에서 그대로 가져왔다.

- 가져온 커밋: `6a24316f8196324302a4c1c78e635bb1167a08ff`
- 라이선스: Apache-2.0 (`LICENSE-NppCSharpPluginPack.md`)
- 가져온 파일: `CLikeStringArray`, `Docking_h`, `GatewayDomain`, `MenuCmdID_h`, `Msgs_h`,
  `NppPluginNETHelper`, `Preference_h`, `resource_h`, `Scintilla_iface`, `ScintillaGateway`, `Win32`
- 가져오지 않은 파일: `NppPluginNETBase`, `NotepadPPGateway`, `SettingsBase`, `UnmanagedExports`.
  템플릿의 데모 코드에 묶여 있어서 `Infrastructure/NppAdapters/`와 `PluginEntry.cs`가 대신한다.

## 규칙

이 폴더의 파일은 고치지 않는다. 템플릿을 새 버전으로 바꿀 때 그대로 덮어쓸 수 있어야 한다.
필요한 상수나 보조 함수는 `Infrastructure/NppAdapters/`에 따로 둔다.
