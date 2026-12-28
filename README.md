<p align="center"><img src="docs/cover-en.png" alt="KeyFish fixes text typed in the wrong keyboard layout" width="100%"></p>

# KeyFish

[Русская версия](README.ru.md)

A tiny Windows tray app that fixes text typed in the wrong keyboard layout — for everyone who types in two alphabets.

> 🔒 **Your typing stays on your computer.** KeyFish sends nothing anywhere and keeps no log of what you type: it only looks at the word you are typing right now. It goes online only to ask GitHub whether a new version is out, and to download the extended dictionary if you turn it on — with no data about you. On disk there is only what you see in its Settings. [Details](#privacy)

**Languages:** English, German, Polish, French, Spanish, Italian, Portuguese, Czech, Turkish, Serbian Latin ⇄ Russian, Ukrainian, Belarusian, Bulgarian, Macedonian, Serbian Cyrillic, Greek, Hebrew, Georgian. KeyFish uses the layouts installed in Windows; with several layouts it picks the language from the word and the words before it.

- **Auto-correction as you type:** `ghbdtn vbh` → «привет мир», `руддщ` → "hello", `f vj;yj` → «а можно»
- **Case fixing:** "hELLO" (accidental CapsLock) → "Hello", "HEllo" → "Hello"
- **Whole phrases:** when a word is fixed, the short words typed before it in the same wrong layout are fixed with it: `f tckb` → «а если»
- **Hints** (optional, Settings → Correction): a word KeyFish isn't sure about is left as typed, and its version in the other layout is shown at the cursor; Pause takes it
- **Text replacements:** `thx` + space → "thank you" — your own list in Settings
- **Pause** or **Ctrl+Shift+Space** — switch the layout of selected text; Pause or Ctrl+Z right after an auto-fix undoes it
- **Shift+F3** — cycle the case of selected text, like in Word
- **Shift+Pause** — transliteration: «Привет» ⇄ "Privet"
- Typo fixing in 15 languages, offline (turn it on in Settings)
- Word variants on a click: a click on a misspelled word shows up to three variants above it, as on a phone keyboard (turn it on in Settings)
- **Layout per app:** Telegram always in Russian, VS Code in English — KeyFish switches when you go to the app
- The tray fish shows the current layout: blue — Latin, orange — another alphabet, or a color of your own per layout; or the tray can show the layout's letters (EN, RU…) instead
- Optional: **double Shift** or **Caps Lock** fixes the last word, like Pause; the layout shows next to the text cursor for a moment when it changes
- The fish menu: **pause for an hour**, **recent corrections** — click one and KeyFish won't correct it that way again — and **do not correct in** the app you were just typing in
- **Import** replacements and word lists from other programs: plain text, CSV/TSV, AutoHotkey hotstrings, Espanso; all settings export to one file, and a copy is kept before settings are changed
- **Alt+Pause** — switch the layout of the whole line before the cursor
- **Shift+F2** — clear the formatting of selected text: bold, italics, links, 𝐬𝐭𝐲𝐥𝐞𝐝 letters
- **Ctrl+Shift+F2** — a menu of actions on the selected text (or, with nothing selected, the line before the cursor), next to the cursor: case, layout, transliteration, formatting, typos, typographic quotes, non-breaking spaces, the letter ё, extra spaces, sorting lines and removing repeated ones, a name for code (`user_name`, `userName`…) and calculating an expression: `1250*12*0,87` → `13050`, `200+15%` → `230`
- **Ctrl+Shift+V** — paste the text from the clipboard without its formatting, in any app. Where Ctrl+Shift+V already does something of its own (VS Code, Visual Studio, JetBrains IDEs, Sublime Text, Windows Terminal, Outlook), it keeps doing that
- **Looks** with a preview before applying (classic, holiday, or your own from two colors) and **sounds** of your choice for each event, your own .wav files too

If you erase a correction with Backspace, KeyFish remembers the word and never touches it again; if you fix a word yourself — with Pause, or by erasing it and typing it again in the other layout — it learns to fix it next time. Links, paths and code are left alone. It stays quiet in games and full-screen apps. All hotkeys can be changed in Settings (double-click the fish). KeyFish updates itself in one click. The interface is in English, Russian, Ukrainian, Belarusian, German, Polish, Serbian, French and Spanish; the light or dark theme follows Windows, or you choose it in Settings.

KeyFish is free. If it saves you time, you can [buy me a coffee on Ko-fi](https://ko-fi.com/pravken) ☕

## Languages: how it decides

KeyFish fixes a word typed in a layout of *another alphabet*: say, Latin ⇄ Cyrillic or Latin ⇄ Greek. Between layouts of the same alphabet — English and German, Russian and Ukrainian — the same keys type nearly the same letters, so there it goes by the dictionaries alone: a word is fixed only when what you typed is no word of its language and the other layout gives a common word (`t;ten` → "töten", `ныяк` → «ніяк»).

For every word KeyFish compares what you typed with what the same keys give in your other installed layouts, using word lists and letter statistics of each language. Words it isn't sure about are left alone.

Serbian is written in both alphabets, so KeyFish treats a correct Serbian Latin word as your choice and never converts it to Cyrillic. Serbian Cyrillic, Macedonian and Greek are checked more strictly, by dictionary only: their layouts are phonetic, so an English word typed in them (hello → хелло, ηελλο) can look plausible.

## Install

<a href="https://apps.microsoft.com/detail/9P8BDBQM7G22?mode=direct"><img src="https://get.microsoft.com/images/en-us%20dark.svg" alt="Get it from Microsoft" width="200"></a>

**From the Microsoft Store** — the recommended way. This version is signed by Microsoft, so neither Windows nor an antivirus warns about it, and the Store keeps it up to date. KeyFish starts with Windows; you can turn that off in Settings or in Task Manager → Startup apps.

**From GitHub:** download `KeyFish.exe` from [Releases](../../releases/latest) and run it — no installation needed. Turn on autostart in Settings. This file isn't signed, so Windows may show "Windows protected your PC" on first run: click "More info" → "Run anyway".

Moving from the GitHub version to the Store one: close the old KeyFish first. On its first start the Store version takes over your settings and word lists, and the old copy turns its own autostart off once it sees the Store version.

**If an antivirus flags the GitHub version.** To fix your typing, KeyFish has to do what a keylogger does too: watch the keyboard in every app, type for you, use the clipboard and start with Windows. An antivirus that judges by behavior alone (Microsoft Defender may call it something like `Trojan:Win32/Bearfoos.A!ml`; the `!ml` means a machine-learning guess, not a known virus) can take it for one. KeyFish has no hidden behavior: the source code is here, every release is built from it by GitHub Actions, and it goes online only to check for updates and to fetch the extended dictionaries if you turn them on (see [Privacy](#privacy)). To be sure you have the genuine file:

- compare its SHA-256 with `KeyFish.exe.sha256` in the release (`Get-FileHash KeyFish.exe` in PowerShell), or run `gh attestation verify KeyFish.exe --repo pravken/KeyFish`;
- if it matches, you can restore the file from quarantine (Windows Security → Protection history) and report the false positive to Microsoft at https://www.microsoft.com/wdsi/filesubmission — that helps every user.

If you'd rather not trust a downloaded exe at all, build it yourself from the source (see [Build](#build)).

## Privacy

KeyFish has to see your keystrokes to fix them, so here is exactly what it does with them:

- **Nothing is logged.** Only the word you're typing and the last few words are kept in memory, and they're dropped when you click, move the cursor or switch windows.
- **Nothing about your typing leaves your computer.** KeyFish goes online only to check for updates (it asks GitHub for the latest release of this repository) and, if you turn on Extended dictionary in Settings, to fetch the extended dictionary from this repository's releases; the files are checked against the published SHA-256 checksums. Spell checking uses the one built into Windows.
- **Password fields are off-limits.** In a password field — in browsers and in apps that tell Windows a field is a password field, which most do — KeyFish doesn't correct or remember anything, and its hotkeys don't work there either. Until the check has answered, nothing is corrected at all. The check runs in a small separate process, so Task Manager shows two `KeyFish.exe`: the second one (`--password-guard`) only asks Windows UI Automation whether the focused field is a password field and where the text cursor is (to show the layout next to it), and it closes together with KeyFish. Some apps with their own interface (games and launchers, some Java or Qt apps) don't report password fields; add such an app in Settings → Apps with correction turned off.
- **Terminals, SSH clients, virtual machines and remote desktops are excluded by default.** A password prompt in a terminal isn't a password field Windows can recognize, and a remote computer types with its own layout. You can change the list in Settings → Apps.
- **What's stored on disk** is only what you can see and edit in Settings: your replacements, excluded apps, layouts per app and the two word lists. KeyFish adds a word to "Never correct" when you undo or erase its correction, and to "Always correct" when you fix a word yourself — single words, never sentences or anything typed around them. Before settings are changed, a copy of the previous settings goes to the `backups` folder (the last 10). All of this lives next to `KeyFish.exe` when that folder is yours — inside your user profile, already holding KeyFish's files, or marked with an empty `portable.txt` — and in `%APPDATA%\KeyFish` otherwise (a shared or read-only folder); settings and the statistics counters are in the registry under `HKCU\Software\KeyFish`: the total number of corrections, the date counting began and the corrections per day for the last 62 days — numbers only, no words, apps or times (Settings → Statistics). To show its notification with an "Undo the fix" button, KeyFish writes its name and icon under `HKCU\Software\Classes\AppUserModelId\KeyFish` and keeps the icon in `%LOCALAPPDATA%\KeyFish`; notifications never contain typed words. The diagnostic log is written only if you create `debug-log.txt` yourself, and it never contains the words. `crash.log` holds only errors and crash records, see [If KeyFish crashes](#if-keyfish-crashes).
- **The clipboard is put back.** Hotkeys on selected text go through the clipboard; KeyFish restores what was there and keeps its own text out of clipboard history (Win+V) and cloud sync. The copy of the selection itself is made by the app you're in, so Windows may still keep that one in the history.
- **Updates are verified.** One-click update downloads only from this repository's releases and checks the SHA-256 checksum published by the release build before replacing the app, so a damaged or swapped download is refused. Releases are built by GitHub Actions straight from the source code in this repository, and each one comes with a signed build attestation: `gh attestation verify KeyFish.exe --repo pravken/KeyFish` shows which commit and workflow built your file. The checksum and the attestation can't protect against someone taking over the repository itself; the open source code and the build log are there so anyone can check.
- **Keep KeyFish in a folder of its own** (or with your other programs), not among random downloads: KeyFish loads Windows libraries only from the system folder, but the .NET runtime starts a moment earlier and may pick a few up from the program's folder.
- **The Store version** works the same way, with three differences: it doesn't ask GitHub about updates, the Store updates it; its files, `crash.log` included, are in `%LOCALAPPDATA%\Packages\MaximPravko.KeyFish_q2dp1ns3fa4wr\LocalState` instead of next to `KeyFish.exe`; and it starts with Windows through its package, not the `Run` registry key.

## If KeyFish crashes

KeyFish writes what went wrong to `crash.log` next to `KeyFish.exe` (or in `%APPDATA%\KeyFish`): its own errors with the place in its code, and, when it was closed by a crash, the record Windows keeps of it, copied on the next start. The file has no typed text, your Windows user folder is written as `%USERPROFILE%`, and KeyFish never sends it anywhere: after a crash it offers to open a ready-made GitHub issue with the report, which you read and submit yourself, or to copy the report. You can also open an issue, attach `crash.log` and say what you were doing (which app or site, which key you pressed). If that isn't enough to find it, double-click `tools/crash-dumps-on.reg` (needs administrator rights): Windows will then save a small crash dump to `%LOCALAPPDATA%\CrashDumps` the next time, which shows exactly where it failed. The dump can contain the last few words you typed, so send it privately rather than attaching it to a public issue. `tools/crash-dumps-off.reg` turns this off.

## If KeyFish doesn't correct somewhere

Hotkeys don't work in the excluded apps either (Settings → Apps), not only auto-correction: code editors there have terminals inside, where the Ctrl+C a hotkey sends would stop a running command. Remove an editor from the list if you want the hotkeys there more than the safety.

Apps run as administrator (and Task Manager, which always is) are off-limits to programs with fewer rights: Windows doesn't let KeyFish see what you type there or type into them. The fish turns grey in such an app, and a hotkey there explains why nothing happens. To make KeyFish work in them too, run KeyFish as administrator as well.

Create an empty file `debug-log.txt` next to `KeyFish.exe` (or in `%APPDATA%\KeyFish`, if the settings files are there). Within a couple of seconds KeyFish starts writing a line for every word you finish: the app, what it decided and why (for example "excluded app" or "looks right as typed") and the word's length; why a word being typed was dropped (a click, another window, a shortcut); whether each fix came out in the app as typed; and the keyboard hook's timings. The words themselves are never written. Delete the file to turn this off.

## Build

Windows only: the C# compiler ships with .NET Framework 4.

```
build.bat
```

The icons are drawn by `tools\make-icon.ps1`. The version lives in `Version.cs`, the history in `CHANGELOG.md` (English) and `CHANGELOG.ru.md` (Russian).

## License

The code is under the [MIT License](LICENSE). The word lists in `data/` and `typos/` and the extended dictionaries are under CC BY-SA 4.0 (see below).

## Credits

The frequency dictionaries in `data/` are built from [FrequencyWords](https://github.com/hermitdave/FrequencyWords) by Hermit Dave; the Belarusian word list comes from the [Belarusian AOSP dictionary](https://codeberg.org/Anibyl/Belarusian-AOSP-dictionary) by Anibyl. Both are licensed under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), and the files in `data/` are distributed under the same terms. `tools/build-dictionaries.ps1` rebuilds them from the sources. The extended dictionaries (Settings → Extended dictionary) are the words of the full FrequencyWords lists seen at least 20 times that `data/` doesn't have; `tools/build-dictionaries.ps1 -Extended` builds them, and `.github/workflows/dictionaries.yml` publishes them as the `dictionaries-N` release, under the same license.

`typos/ru-model.txt.gz`, used to fix Russian typos, has word counts from [Russian Wikipedia](https://ru.wikipedia.org) (text by its contributors, [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)) and was trained on the corrected typos of [ai-forever/spellcheck_benchmark](https://huggingface.co/datasets/ai-forever/spellcheck_benchmark) (MIT). `typos/ru-more.txt.gz` is the extended Russian dictionary. The other files in `typos/`, for English and 13 more languages, have words and counts from the Wikipedias of those languages (CC BY-SA 4.0) and words with an apostrophe also from [Tatoeba](https://tatoeba.org) (CC BY 2.0); the rules were trained on the corrected typos of the [GitHub Typo Corpus](https://github.com/mhagiwara/github-typo-corpus) and [UA-GEC](https://github.com/grammarly/ua-gec) (CC BY 4.0) and on made slips. See [tools/typos](tools/typos/README.md).
