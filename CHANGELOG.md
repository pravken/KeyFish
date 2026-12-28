2.10.0 2026-12-28
New:
• Typos are fixed in 13 more languages without Windows spell checking: Ukrainian, Belarusian, Bulgarian, Macedonian, German, French, Spanish, Italian, Portuguese, Polish, Czech, Turkish, Greek
• A missed space in English ("alot") and a missed apostrophe in English, French, Italian, Ukrainian and Belarusian ("dont") are fixed
Fixed:
• Text hotkeys such as Shift+F3 did not reach an app turned off in the exclusions, such as a remote desktop
Improved:
• Typo fixing in English finds more typos and picks a wrong word less often

2.9.0 2026-12-19
New:
• Word variants on a click: a click on a misspelled word shows up to three variants above it (turn it on in Settings)
• Typos are fixed without Windows spell checking too, by the built-in word lists
Fixed:
• Ctrl+Z pressed while a fix was being typed undid all the typed text, most often in Notepad
• Right Ctrl+Z did not undo a fix
• Modifier keys released on the lock screen could stay held for KeyFish
• Double-clicking the tray icon did not restore minimized Settings
• A word added to Never correct did not appear in Settings while they were open
• A fix withdrawn in a password field stayed in the recent corrections
Improved:
• KeyFish says when Windows spell checking for a language is not installed, and uses it once installed, without a restart
• Clipboard contents marked by a password manager are not read

2.8.0 2026-12-16
Fixed:
• Volume and other media keys pressed while typing got in the way of fixes
• A typo was not fixed if typing went on right after the word (Russian, English)
Improved:
• Typo fixing (turned on in Settings) finds more Russian typos and changes right words less often
• A missed space or hyphen in Russian ("неможет", "чтото"), words typed with a hand one key aside and typos in words typed in the other layout are fixed
• A fix that was erased and typed again as it was is not repeated

2.7.0 2026-12-13
New:
• New Year theme with snowfall, from December 15 to January 14
Fixed:
• Capital letters typed while a fix was being typed could come out wrong, most often in Notepad
• Change case pressed twice quickly could stop after the first step
• Enter pressed right after a word could turn into Shift+Enter, or the other way round
• A hotkey could do nothing in a slow app or while another app held the clipboard
• The password check process slowly took more memory; it is now restarted while the keyboard is idle
Improved:
• Change case and other text hotkeys respond faster
• A hotkey that could not be applied says why

2.6.4 2026-12-04
Fixed:
• Units such as kB or nM and runs of punctuation (....) were changed
• A layout switch while typing could reach another field if the focus moved in the middle of a word
• Right Ctrl and right Alt could be sent as the left ones
• A password from a password manager could be put back into the clipboard after a hotkey
• The first start of the Microsoft Store version copied all .txt files from the old KeyFish folder
• Serbian Cyrillic was transliterated by Russian rules
• Names for code were spoiled on Turkish Windows
Improved:
• Buttons and labels fit at interface sizes above 100%
• Settings follow a change of the Windows theme at once
• The text actions menu no longer waits for the spell checker to load
• Hotkey fields and reset buttons have names for screen readers

2.6.3 2026-11-23
Fixed:
• Ctrl, Alt or Win held during a fix could spoil it
• A fix given up after 3 seconds could still be typed later
• Typing froze for 3 seconds when another program (AutoHotkey, PowerToys) took the held keys
• Rare crashes in the mouse hook and in the check of a fix
Improved:
• Faster fixes: shorter waits for the layout switch and the password-field check
• The spelling fix no longer delays layout fixes
• Classic Notepad in Windows 10 is no longer slowed down

2.6.2 2026-11-15
Improved:
• Starting KeyFish by hand (the Start menu, Open in Microsoft Store) opens Settings, also when it is already running
• The tray icon tooltip tells a starting password-field check from waiting for an app

2.6.1 2026-11-14
Fixed:
• Shortcuts were intercepted in apps where KeyFish is off and in password fields
• A crash report offer after a Microsoft Store update; the buttons of that message didn't work
• A fix begun before a mouse click could be typed at the new caret
• Words in mixed case (eSIM, iOS, OAuth) were changed
• Caps Lock didn't work in apps where KeyFish is off
• Double Shift fired with Ctrl, Alt or Win held
• Hotkeys 9 and 10 were missing from exported and backed-up settings
• The tray icon tooltip was cut short
• Minor interface issues

2.6.0 2026-11-13
New:
• Greek typed without accents is recognized
• Hints: when KeyFish is not sure, the word is left as it is and the other layout's version is shown at the cursor; the layout fix key replaces the word (Settings → Correction, off by default)
Improved:
• Short words and whole phrases typed in the wrong layout are fixed together, up to 8 words
• More accurate detection of English words in Greek text and Greek words after English
• Layouts of the same alphabet (English, German, French, Czech; Russian, Ukrainian, Belarusian) are fixed by dictionary only; numbers stay as typed
• After a selection is erased, or text is erased back to a word's start, the next phrase is fixed whole
• More reliable input in Windows 11 Notepad and WinUI apps
• Updated icon
Fixed:
• A fix could go to another window when the focus moved during input
• Emoji and {cursor} in replacements were erased incorrectly
• Short words were lost while the password field check was running
• Undoing a one-letter fix added the letter to "Never correct"
• A hang with some window-title rules
• Password field check text was left in shared memory

2.5.0 2026-11-10
New:
• Correction while typing: a word begun plainly in the wrong layout is switched after 4–6 letters
• Interface size in Settings → Appearance, from 100 to 200 %
• A window color for the custom theme
• A mode for each app: on, hotkeys only or off
• App rules by window title
• A choice of layouts for automatic correction
• Placeholders in replacements: {date}, {time}, {clipboard}, {cursor}
Improved:
• More accurate detection of short words, words with a typo and words followed by punctuation
• A word fixed by hand is added to "Always correct" only after a second fix
• Appearance settings are arranged in cards
• The layout is read and switched in the window with the keyboard focus, including dialogs and Store apps
• Extended dictionaries no longer contain words typed in the wrong layout
Fixed:
• Words were left uncorrected on a heavily loaded computer

2.4.1 2026-11-10
New:
• Support for installation from the Microsoft Store
Improved:
• The password field check uses many times less processor time
• Less memory in use
Fixed:
• The Store version closes an earlier copy of KeyFish running at the same time
• A word is not corrected when the password field check fails

2.3.0 2026-10-30
New:
• Statistics in a Settings section of their own, with a chart for the last 30 days and a reset button
• In the text actions menu: typo correction, typographic quotes, non-breaking spaces, the letter ё
• "Do not correct in" the current app from the fish menu

2.2.1 2026-10-30
Fixed:
• Hotkeys did not work while the Settings window was open

2.2.0 2026-10-30
New:
• A text actions menu on Ctrl+Shift+F2: case, layout, spaces, lines, a name for code
• Calculating an expression in the selected text
• Paste without formatting on Ctrl+Shift+V in any app
Improved:
• A new layout of the About window

2.1.5 2026-10-29
Improved:
• Remote desktop clients other than mstsc are excluded by default
Fixed:
• A crash with the clipboard of a remote desktop session

2.1.4 2026-10-29
Fixed:
• The week and month statistics in About counted only the days recorded so far

2.1.3 2026-10-29
New:
• Settings apply as soon as they are changed
• Each layout from the third one on gets a color of its own
Improved:
• Settings sections reordered: Correction first, System last
• The same buttons in all lists
• Layout colors and the layout icons in one setting
• Formal wording throughout the interface
• Pictures in Settings play once and follow the Windows animation setting
• Unavailable controls are clearly grey

2.1.2 2026-10-29
Improved:
• Extended dictionary: a switch and a picture, like the other settings
Fixed:
• A look chosen during a holiday didn't apply

2.1.1 2026-10-29
New:
• A Windows notification with an "Undo the fix" button on the first corrections
• A custom look: an accent color and a fish color
Improved:
• Disabled switches look inactive
• A warning about stored hotkeys that can no longer be used
Fixed:
• A click in another window no longer prevents undoing the last fix
• Double Shift sometimes found no word to fix

2.1.0 2026-10-29
New:
• Looks: a gallery with a preview before applying, a Halloween look
• Sounds: a sound for each event, your own .wav files too
• Shift+F2 clears the formatting of selected text
• "Why wasn't it corrected?" in the fish menu
• Pressing Pause again goes through all installed layouts
• A hotkey to pause corrections
• A hotkey for the text in the clipboard
• Statistics in About: today, week, month, time saved
• A short introduction on the first start
Improved:
• High contrast mode
• Transliteration for Ukrainian, Belarusian, Serbian and Greek
• Fish menu: the current layout and quick switches
• Settings in groups
• What's new: each version on its own, changes in groups
• Less memory for the dictionaries
• What KeyFish remembers about typing is cleared when the computer is locked
Fixed:
• Pressing Pause twice on a correct word no longer teaches KeyFish to change it
• Small fixes from an audit

2.0.5 2026-10-29
New:
• Extended dictionary, downloaded on request
• Optional typography: dash, ellipsis, © ® ™
• Notice in apps run as administrator
• Offer to report a crash on the next start
• Tip on the first corrections
Improved:
• More accurate detection: contractions, abbreviations, punctuation
• MIT license

2.0.4 2026-10-26
New:
• Crash log (crash.log)
Fixed:
• Errors no longer interrupt work with a .NET error box

2.0.3 2026-10-25
New:
• Theme choice: system, light, dark
Improved:
• Dark scrollbars in the dark theme
Fixed:
• Word lists ignore punctuation

2.0.2 2026-10-22
New:
• Update check in Settings and About
• Layout letters in the tray instead of the fish (optional)
• Custom layout colors
• Illustrations for settings
Improved:
• Minor interface improvements

2.0.1 2026-10-22
Improved:
• Correct scaling on 125–200% displays
• Line breaks in replacements via Shift+Enter
• Microsoft Store apps in exclusions and per-app layouts
• Narrator support
• System DLLs load only from the Windows folder
Fixed:
• Password field detection
• Hotkeys disabled in password fields and excluded apps
• Undoing a fix after Enter no longer resends text
• Typo checking no longer delays typing
• Stuck Ctrl, long words, and pasting stale clipboard contents

2.0.0 2026-10-21
New:
• 19 languages: English, German, Polish, French, Spanish, Italian, Portuguese, Czech, Turkish, Serbian Latin ⇄ Russian, Ukrainian, Belarusian, Bulgarian, Macedonian, Serbian Cyrillic, Greek, Hebrew, Georgian
• Any key arrangement: QWERTZ, AZERTY, AltGr, accent keys
• Layout per app: Telegram in Russian, VS Code in English
• New Settings in the Windows 11 style, with a dark theme
• Interface in Ukrainian, Belarusian, German, Polish, Serbian, French and Spanish
• Fix the last word with double Shift or Caps Lock (optional)
• The layout next to the text cursor when it changes (optional)
• Fish menu: pause for an hour and recent corrections
• Import replacements and word lists: text, CSV/TSV, AutoHotkey, Espanso
• Export and import all settings as one file; a copy before every save
• Alt+Pause switches the layout of the whole line before the cursor
• A soft sound on corrections (optional)
• debug-log.txt: the reason for every word, never the word itself
• A signed build attestation for each release
Improved:
• The language is picked from the word and the words before it
• Serbian Latin is never "fixed" into Cyrillic; phonetic layouts only by dictionary
• Pause converts to any installed layout, not just English ⇄ Russian
• Learns from a manual fix too: erase, switch the layout, type again
• A word with the layout switched in the middle is fixed whole
• Links, paths and code are left alone
• Sharp on scaled screens, the menu in the Windows theme, a new fish
• Smooth text in Windows 11's font
• A Support button in Settings and About
• KeyFish turns keyboard watching back on if Windows turns it off
• Terminals, SSH, virtual machines, remote desktops and password managers excluded by default
• KeyFish's text stays out of clipboard history (Win+V) and cloud sync
• Starts from a read-only folder: files then go to %APPDATA%\KeyFish
Fixed:
• A backslash in a replacement turned into a line break
• Abbreviations with digits didn't expand
• Words learned while Settings was open were lost on Save
• Shift was lost when typing very fast right after a fix
• Pause with nothing selected duplicated the line in VS Code and Visual Studio
• With many heavy windows open, KeyFish corrected nothing for up to two minutes after starting

1.8.3 2026-10-21
New:
• About window: version, statistics, a link to the project; What's new opens from its own button

1.8.2 2026-10-21
New:
• tools/crash-dumps-on.reg to report a crash
Fixed:
• A crash on some login pages: the password-field check runs in a separate process

1.8.1 2026-10-20
Fixed:
• Autostart did nothing if KeyFish.exe was moved or deleted; the entry is now repaired on start

1.8.0 2026-10-18
New:
• Ctrl+Z right after an auto-fix undoes it, like Pause (can be turned off)

1.7.0 2026-10-17
New:
• Update in one click, with a checksum check
• Learns from you: a word you fix with Pause is corrected by itself next time
• Quiet mode in games and full-screen apps
• Statistics: how many mistakes the fish has caught
Improved:
• Password fields are left alone in every app, browsers included
• Releases are built by GitHub Actions

1.6.0 2026-10-17
New:
• New name — KeyFish 🐟 (formerly LayoutFix); settings and autostart carry over
• The tray fish shows the layout and blinks after a fix
• Text replacements: "thx" + space → "thank you"
• Transliteration of selected text: Shift+Pause
• Settings window: toggles, hotkeys, replacements, exclusions
• Update check on GitHub
• English interface

1.5.0 2026-10-16
New:
• Typo fixing via Windows spell check (optional)

1.4.0
New:
• Short words before a corrected word are fixed too: "f vj;yj" → "а можно"
• A correction erased with Backspace is remembered and not repeated
• The list of remembered words in the menu

1.3.0
New:
• Layout auto-correction while typing
• Case fixing: "hELLO" → "Hello", "HEllo" → "Hello"
• Pause right after a fix undoes it
• Excluded apps

1.2.0
Fixed:
• After Ctrl+A part of the text stayed in the old layout

1.1.0
New:
• Shift+F3 cycles the case of selected text

1.0.0
New:
• Pause or Ctrl+Shift+Space switches selected text between EN and RU
