# AIMarkdownPlusPlus

*English · [한국어](README.ko.md)*

A Notepad++ plugin that previews Markdown inside the editor and lets you work on the documents in a
chosen folder through AI chat. It started from
[MarkdownViewer++](https://github.com/nea/MarkdownViewerPlusPlus) and the rendering was rewritten on WebView2.

![AIMarkdownPlusPlus previewing a document in Notepad++](data:image/jpeg;base64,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)

*The screenshot shows the Korean UI. The plugin also runs in English — see [Language](#language).*

What is implemented today: the viewer, a chat panel docked on its own, choosing a work folder, talking to an AI
(Claude, or an OpenAI-compatible server such as Ollama), and having the chat find and change the documents in that
folder (review a proposal, apply it, take it back). Index search that also finds documents with a similar meaning
(stage D) is an optional stage in the [plan document](docs/01-plan/features/ai-workspace-chat.plan.md) and has not
been done.

## Features

- Renders the current document live in a docking panel. While you type, only the body changes and your reading
  position stays.
- Code blocks: a language label, highlighting (highlight.js), and one click to copy the original text.
- Scroll the editor and the preview follows the same line; scroll the preview and the editor follows. Scrolling the
  preview never moves the caret.
- Shows images with a path relative to the document (`./a.png`, `../img/b.png`).
- Light and dark themes. It can follow Notepad++'s dark mode. You can add your own CSS.
- Exports to an HTML file, a PDF file, or the clipboard with formatting.
- An extension filter chooses which files are previewed.
- With the default settings nothing goes out to the network. `http(s)` images in a document are fetched only when
  "Show remote images" is on in the settings. Images on a network share (`\\host\share`) named by a document are
  never opened.
- Scripts inside a document are not executed.

Turning on "Enable AI features" (off by default) adds the following.

- A chat panel docked separately from the preview. It starts at the bottom; drag it elsewhere and Notepad++
  remembers that place.
- You choose one work folder. Use **Set Work Folder...** or **Use Current Document's Folder as Work Folder** in the
  menu, or the button in the chat panel. It changes often, so it is not in the settings dialog.
- The chosen folder opens in Notepad++'s "Folder as Workspace" pane, and the chat panel shows the folder name and
  the number of documents. Documents are counted by "Extensions the AI may read" on the AI tab of the settings
  dialog (md, markdown, txt, sql by default).
- A whole drive, your whole user folder, and network paths cannot be work folders. Dot folders such as `.git`,
  hidden items, and links (symbolic links, junctions) are not counted.
- Set the provider (Claude or OpenAI-compatible), the model and the API key on the AI tab, and you can ask in the
  chat panel and watch the answer stream in. While it streams, [Stop] stops it; a failed answer gets [Try again].
- Answers are shown as Markdown. Code blocks get [Copy], [Insert] (at the caret) and [Replace] (the selection).
  An answer cut off at the length limit gets [Continue]. Images inside an answer are not loaded, and links open in
  your default browser.
- Turn on [Current document] or [Selection] above the input box and what you send carries that text along (for that
  one question). Unsaved edits are attached exactly as you see them. Nothing is sent when the total passes 400,000
  characters. The bubble shows only "📎 file name (N lines)".
- Conversations are stored per work folder. Opening the panel continues that folder's last conversation; the bar at
  the top picks an earlier one or deletes it.
- Choosing **OpenAI-compatible** as the provider uses a local model on this PC (Ollama, LM Studio) or OpenAI.
  Write the endpoint up to `/v1` (Ollama's default is `http://localhost:11434/v1`); a local server needs no key.
  [Check connection] in the settings dialog loads the model list for you to pick from. When Ollama is not running,
  it says so.
- The first time you send something, a dialog asks once to confirm that the content goes to api.anthropic.com (or
  the server you chose). Refuse and nothing is sent. A server on this PC (localhost) is never asked about.

**Finding and changing the documents in the work folder**

- With a work folder set, the AI looks through and reads the documents in it on its own (list files, search text,
  read file). The folder's documents are never sent as a whole: the AI decides what to search for, and only the
  matching lines and the files (or line ranges) it chooses are sent. The search is literal text, not meaning.
- The folded "N tool calls" above an answer shows what it read, and clicking a source (`file:line`) opens that line
  in Notepad++. It reads only files with one of the "Extensions the AI may read", at most "Lines read at a time"
  per step (2,000 by default). It cannot read outside the folder.
- OpenAI-compatible servers (Ollama and the like) work the same way with a model that supports tool calls (with
  Ollama: qwen2.5, qwen3, llama3.1 and the like). A model without that support answers from the conversation alone
  and says so. Ollama quietly drops the front of the request when its context length is small, which makes tools
  work badly — it is worth raising it, for example `OLLAMA_CONTEXT_LENGTH=16384`. On a PC short of memory you can
  point the endpoint at Ollama on another PC.
- Ask for a file to be changed and the AI does not change it: it makes a **proposal**. A card under the answer shows
  how many lines change in each file and a preview, and you decide with [Apply], [Reject] and [Diff] (or
  [Apply all], [Reject all]). [Diff] opens the change in a new Notepad++ tab.
  - Applying keeps the original encoding (BOM, UTF-16, ANSI) and line endings (CRLF/LF), and leaves the original in
    `plugins\Config\AIMarkdownPlusPlus\backups\`.
  - Nothing is written if the file changed after the proposal was made, or if it has unsaved edits in Notepad++.
    A file that is open but unmodified is reloaded in its tab after the change is applied.
  - What you applied, rejected or took back is told to the AI along with your next question.
  - New files are proposed the same way (the card marks them "new file"). They are created only when you apply, and
    an existing file is never overwritten.
  - [Take back] on a card returns every file that proposal changed to how it was (and deletes the files it created).
    Files edited again after they were applied, and files with unsaved edits in Notepad++, are left alone. Copies of
    originals are kept for 30 days, for the 200 most recent proposals.
- If the AI calls too many tools (25 for one question), it stops and shows "Continue?" with a [Carry on] button.
- With a work folder set, common tasks sit above the input box (find duplicates, typos and spelling, consistent
  formatting, write a summary). Pressing one puts a starting text in the input box for you to edit and send.

**API keys and security**

- Keys are encrypted with Windows DPAPI (current user) and stored in `settings.json`. They cannot be unlocked on
  another PC or under another Windows account, so moving the config folder means entering the keys again. Other
  programs running as the same account can unlock them.
- The settings dialog never shows a stored key again. To change one, type a new key; to remove it, press [Clear].
- Keys are never written to the log, the chat panel, or an error message. Even so, do not hand `settings.json` to
  anyone.
- The AI is called by the plugin (C#) itself. The web page in the chat panel never goes out to the network.
- Conversations are kept under `plugins\Config\AIMarkdownPlusPlus\chats\` as **unencrypted JSON** (keys are not in
  there). Questions, answers, whatever you attached and the file content the AI read with its tools are all in it,
  so delete a conversation you would rather not keep with [Delete]. Nothing is deleted automatically.
- File content the AI read goes to the server of the provider you chose. Asking another question in the same
  conversation sends what was read earlier again, as history. Do not make a folder you would rather not send a work
  folder, or use a local model.
- The AI only proposes; it never writes. Files change only when you press [Apply], and only inside the work folder.

The folder does not always open in the pane automatically. That happens when "Open all files of folder instead of
launching Folder as Workspace on folder dropping" is on in Notepad++'s preferences. The chat panel then says so, and
you can add it yourself from **View > Folder as Workspace**. Changing the work folder leaves the earlier folder in
the pane; remove it there if you do not want it.

The printing and "send by Outlook mail" of the original are not here. The original's settings (INI) are not
imported.

## Language

The UI is Korean or English. Choose it on the General tab of the settings dialog:

| Setting | What it does |
|---------|--------------|
| Automatic (default) | Korean when the Windows display language is Korean, English otherwise |
| 한국어 | Always Korean |
| English | Always English |

It takes effect after you restart Notepad++, because menu names are registered when the plugin starts. The AI
answers in whichever language you write in, whatever this is set to.

## Requirements

| Item | Needs |
|------|-------|
| Notepad++ | x64. Verified on 8.5.7. Following dark mode needs 8.4.1 or newer |
| Windows | 10 or 11 |
| .NET Framework | 4.8 |
| WebView2 runtime | Required. It ships with Windows 11 and recent Windows 10; without it the panel shows how to get it |

It can be installed alongside the original MarkdownViewer++: the name, the menu and the config folder all differ.

## Build

The .NET SDK 9 or newer is all you need. Visual Studio is not required.

```powershell
dotnet build AIMarkdownPlusPlus.sln -c Release
dotnet test AIMarkdownPlusPlus.sln -c Release --no-build
```

The build leaves a deployment folder in `dist\AIMarkdownPlusPlus\`.
Name the solution file: pointing at the folder alone may fail to find what to build.

## Install

Close Notepad++ first. Installing under `C:\Program Files` needs an administrator PowerShell.

```powershell
.\scripts\install.ps1                               # C:\Program Files\Notepad++
.\scripts\install.ps1 -NppDir D:\tools\npp          # another location, or a portable copy
.\scripts\install.ps1 -Uninstall                    # remove it (settings and logs stay)
```

By hand: copy the whole `dist\AIMarkdownPlusPlus` folder into Notepad++'s `plugins` folder.

Once installed, open it with **Plugins > AIMarkdownPlusPlus > Open/Close Preview**. There is no default shortcut;
assign one in Notepad++'s shortcut mapper if you want it.

## Settings and logs

| File | Where |
|------|-------|
| Settings | `%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus\settings.json` |
| Log | `plugin.log` in the same folder (rolled once to `plugin.log.1` past 1MB) |
| WebView2 profile | `WebView2\` in the same folder |
| Conversations | `chats\` in the same folder (one per work folder) |
| Originals from before a proposal | `backups\` in the same folder (30 days, 200 most recent proposals) |

With a portable Notepad++ it is `<Notepad++ folder>\plugins\Config\AIMarkdownPlusPlus\`.
Change the settings from **Settings...** in the menu. Only the developer tools (`DevToolsEnabled`) are turned on by
editing `settings.json` directly.

## Verifying

### Automatic

```powershell
dotnet test AIMarkdownPlusPlus.sln -c Release --no-build
.\scripts\smoke-test.ps1 -NppDir <portable Notepad++ folder>
```

The smoke test puts the plugin in a portable Notepad++, starts it, checks the following and closes itself:
the plugin loads, WebView2 lives in the panel, rendering and highlighting, document images, scroll sync,
HTML and PDF export, and hiding the AI menu commands. An installed Notepad++ is left alone (a folder without
`doLocalConf.xml` is refused).

Give it settings and it checks the chat panel too.

```powershell
# With a work folder: the chat panel shows the document count (\ is JSON here, so write \\)
.\scripts\smoke-test.ps1 -NppDir <folder> `
    -SettingsJson '{"AiEnabled":true,"WorkFolder":"<repository path>\\tests\\samples"}' `
    -Expect 'Chat rendered: state=ok, scanning=False, documents=[1-9]'

# When the work folder is gone
.\scripts\smoke-test.ps1 -NppDir <folder> `
    -SettingsJson '{"AiEnabled":true,"WorkFolder":"C:\\no-such-folder\\x"}' -Expect 'Chat rendered: state=missing'
```

Conversations are checked through the `AIMDPP_SMOKE_AI` environment variable. No real key is used.

```powershell
# No network: a fake provider streams a fixed text, so one question goes through and the answer arrives in full
$env:AIMDPP_SMOKE_AI = 'fake'
.\scripts\smoke-test.ps1 -NppDir <folder> -SettingsJson '{"AiEnabled":true}' -Expect 'Smoke chat: mode=fake, turns=2, last=completed'

# Given a work folder, the fake provider calls search_text once, so the answer gets a folded tool list with sources
.\scripts\smoke-test.ps1 -NppDir <folder> -SettingsJson '{"AiEnabled":true,"WorkFolder":"<repository path>\\tests\\samples"}' `
    -Expect 'Smoke chat: mode=fake, turns=2, last=completed, .*tools=1, toolRefs=[1-9]'

# Calls the real Claude server once with a wrong key (checks TLS from inside Notepad++ and the 401 path; needs the internet)
$env:AIMDPP_SMOKE_AI = 'badkey'
.\scripts\smoke-test.ps1 -NppDir <folder> -SettingsJson '{"AiEnabled":true}' -Expect 'Smoke chat: mode=badkey, turns=2, last=error'
Remove-Item Env:AIMDPP_SMOKE_AI
```

The local-model flow is checked with a fake OpenAI-compatible server. `settings` is the mode that uses the provider
from the settings file as it is.

```powershell
# Starts a fake server on 127.0.0.1:18434 (the requests it gets are written to requests.log)
$server = Start-Process python -ArgumentList '-I', 'scripts\fake-openai-server.py', '18434', "$env:TEMP\requests.log" -PassThru -WindowStyle Hidden
$env:AIMDPP_SMOKE_AI = 'settings'
.\scripts\smoke-test.ps1 -NppDir <folder> `
    -SettingsJson '{"AiEnabled":true,"AiProvider":"openai-compatible","OpenAiBaseUrl":"http://127.0.0.1:18434/v1","OpenAiModel":"fake-llama"}' `
    -Expect 'Smoke chat: mode=settings, turns=2, last=completed'
Remove-Item Env:AIMDPP_SMOKE_AI; Stop-Process $server.Id
```

Adding `"WorkFolder":"<folder>"` to the settings makes the fake server call `list_files`, which checks the tool flow
as well (log: `Chat tool: name=list_files`). The model name `fake-notools` pretends to be a model without tool
support (log: `Chat tools: unsupported by the model`).

When checking against a real provider (`settings` mode, using the key from the settings file), `AIMDPP_SMOKE_QUESTION`
sets the question, and `AIMDPP_SMOKE_APPLY=apply` applies every proposal in the answer, `diff` opens the diff tab,
and `revert` takes an applied change back (you press the confirmation yourself). How long to wait for the answer is
`AIMDPP_SMOKE_ANSWER_SECONDS` (45 by default). Use a throwaway folder as the work folder, not the repository.

To watch it yourself, set `AIMDPP_SMOKE=1` and `AIMDPP_SMOKE_HOLD=1` and start the portable Notepad++ with
`-multiInst`: it stays open after the checks. Adding `AIMDPP_SMOKE_COMMAND=chat.useCurrentFolder` also runs that
command. Always start a portable Notepad++ with `-multiInst`; without it, the command goes to the Notepad++ window
already in use.

### By hand

Some things cannot be checked automatically: the panel while you type, export dialogs, IME input in the chat box,
focus between the panel and the editor, real conversations with Claude and with a local model, applying and taking
back proposals, and the environment (installed next to the original, `C:\Program Files`, no network, large files).
The list of those items, with what has and has not been verified, is kept in the Korean README:
[직접 눌러 봐야 하는 것](README.ko.md#직접-눌러-봐야-하는-것). It uses the documents in `tests\samples\`.

## Layout

```
src/AIMarkdownPlusPlus.NppPlugin/   the plugin (.NET Framework 4.8, x64)
  PluginEntry.cs, PluginRoot.cs     the Notepad++ entry points and where everything is put together
  Infrastructure/                   Notepad++ interop, the WebView2 host, panels, the message router, settings,
                                    and the Markdown conversion both panels share
  Viewer/                           the preview panel: rendering, scroll sync, export
  Chat/                             the chat panel: work folder state and the flow that sets it, running the
                                    conversation (ChatController), the answer's Markdown (ChatRenderer),
                                    conversations (ChatHistoryStore), attachments (ChatContextBuilder),
                                    settings to provider (ProviderFactory)
  assets/                           the web pages in the panels (index.html, chat.html, CSS, JS, highlight.js)
src/AIMarkdownPlusPlus.Core/        work folder path checks and counting files, the AI providers (Providers/:
                                    Claude, OpenAI-compatible, reading SSE, retries), and the work folder tools
                                    (Tasks/: WorkspaceTools, encoding-preserving reads and writes, proposals,
                                    BackupStore)
tests/                              unit tests and sample documents
build/                              putting the deployment folder together, the native export step
scripts/                            install.ps1, smoke-test.ps1, fake-openai-server.py (the fake local server for smoke tests)
docs/                               plan and design documents
```

`Viewer` and `Chat` do not reference each other and never touch the Notepad++ interop code directly. Each declares
its own panel and menu commands. "Is this path inside the work folder" is decided in one place, `WorkspacePath` in
`Core`. Network calls happen only in `Core/Providers`, and key encryption only in `SecretProtector`. The tests
(`ArchitectureTests`) check these rules. The design documents have the details (in Korean):
[the viewer](docs/02-design/features/ai-markdown-plusplus.design.md),
[the chat panel and the work folder](docs/02-design/features/ai-workspace-chat.design.md).

## License

MIT. See [LICENSE](LICENSE).

It started from MarkdownViewer++ (Savas Ziplies, MIT). The licenses of the libraries shipped with it are in
[licenses/](licenses/README.md).
