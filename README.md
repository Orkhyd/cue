<h1 align="center"><img src="docs/logo.webp" width="560" alt="Cue"></h1>
<p align="center">Your next line, when you need it. For any prompt or message on Windows.</p>
<p align="center"><a href="https://github.com/Orkhyd/cue/actions/workflows/verify.yml"><img src="https://github.com/Orkhyd/cue/actions/workflows/verify.yml/badge.svg" alt="verify"></a> · <a href="https://orkhyd.github.io/cue/">See it move</a></p>

![Grey suggestions after the text being typed, with the Tab Tab and Enter hints](docs/preview.png)

A cue light is the lamp that tells an actor to go on. Cue does that where you type: it finds the link you half remember, and finishes the sentence you started.

| | You | Cue |
| --- | --- | --- |
| **References** | type `fais comme le tweet que j'ai vu hier sur les touches volantes`, pause, press Tab twice | types the title and link behind your prompt |
| **Replies** | start a message in a chat, on a web page or in an agent prompt and tap **right Ctrl** | Claude Code suggests the rest in grey, right after your text. Tab Tab adds it, Enter adds and sends it, Esc or typing drops it, right Ctrl asks for another |
| **Memory** | ask your agent what you were reading | looks it up over MCP |

French and English. With several matches, the up and down arrows go through them. A single Tab still does what it always did, and Tab is only touched while an offer is on screen.

## Run

`dist\Cue.App.exe` puts an icon in the tray: pause, start with Windows, settings, forget everything.
The first start imports 90 days of browser history (Chrome, Edge, Brave, Vivaldi, Firefox, Zen, LibreWolf) and Claude Code / Codex prompts.

Memory for Claude Code (optional; this lets the agent search your history):

    claude mcp add --scope user cue -- "<full path>\dist\cue.exe" mcp

Command line: `cue import | search <words> | offer <prompt> | stats | clear --yes`

## Where it works

- Prompts: T3 Code, Claude, Codex, ChatGPT, Cursor and OpenCode apps; Claude Code and Codex in Windows Terminal; claude.ai, chatgpt.com, gemini.google.com, t3.chat, grok.com.
- Add your own in `%LOCALAPPDATA%\Cue\settings.json`: `AgentApps`, `AgentHosts`, `TerminalApps`, `ChatApps`, `BrowserApps`. Then "Restart to apply settings".

## Privacy

- History stays in `%LOCALAPPDATA%\Cue\memory.sqlite`, encrypted, with a key that Windows ties to your account. Any program running as you can still ask for it.
- What leaves the PC: a reference you accept (title and link), what your agent looks up over MCP, and, when you tap right Ctrl, the text on screen, the window title and your draft, to Claude through your own login.
- Not stored: private windows, banks and payment pages, password resets, password managers, and `ExcludedHosts` / `ExcludedApps`. What looks like a secret is replaced with `[hidden]`. That works by patterns and can miss one.
- Browsers: the page text is stored too, so intranet and client pages are included. Exclude hosts, or set `CapturePageText` to false.
- The keyboard hook sees that a key was pressed and keeps only the time.
- Reading a locked browser history makes a plain copy for a moment, deleted right after. If Cue is stopped at that moment, the copy goes at its next start or import, within minutes.

## Known limits

- Search is by words, not by meaning: there is no ranking model as in the original. Use a word that was on the page.
- No picture is attached.
- The grey text needs an app that tells where its cursor is, with the cursor at the end. Else, and in terminals, a label shows the same thing.
- Apps running as administrator cannot be read or typed into.

## Build and check

    powershell -File scripts/verify.ps1
    dotnet publish src/Cue.App -c Release -o dist; dotnet publish src/Cue.Cli -c Release -o dist
    dist\Cue.App.exe --self-check report.txt   # drives a window of its own for ten seconds: hands off the keyboard

`--preview folder` draws the label to pictures. `--probe report.txt` lists which open windows can be read, without their content.

## Credits

After [Athren Recall](https://github.com/LucasDuys/athren-recall) for macOS. Cue is written new in C#; the ideas and part of the privacy patterns come from there, under the MIT licence in `LICENSE.athren-recall`. Cue ships the Inter font (`src/Cue.App/fonts/OFL.txt`).

The wet red look is borrowed from [Blood](https://blood-lang.org) and [Bloodshot](https://github.com/anomalyco/bloodshot); Cue is not affiliated with them. Licences: [docs/licences.txt](docs/licences.txt).

## Licence

[MIT](LICENSE), except the fonts and the work named above, which keep their own licences.
