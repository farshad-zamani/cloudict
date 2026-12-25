# Cloudict

> Free, open-source **AI voice typing for Windows, Linux and macOS** — just speak, and it types into
> *any* app. With **AI that runs on your own computer, even offline**, or with **Google's speech
> recognition**. Automatic punctuation, voice commands that press keys for you, **18 languages**, and
> a bilingual (English / Persian) interface.

<p align="center">
  <em>Built by <a href="https://cloudtart.com">Farshad Zamani · cloudtart.com</a></em>
</p>

English | [فارسی](README.fa.md)

---

## What it does

Cloudict turns your speech into text and types it directly into whatever app is in focus —
your editor, browser, chat, Word, anywhere. Choose how it hears you:

- 🤖 **On-device AI (offline)** — speech recognition that runs on your own computer: no internet,
  no browser, no account, and your voice never leaves your machine.
- 🌐 **Google Translate** — Google's speech recognition, among the most accurate available,
  completely free, through a helper browser window.

No paid API either way.

## 🤖 AI voice typing, offline

- **Speak and it types** — into any app, with the text shown live as you talk. Smooth and natural,
  much like voice-to-text in Telegram.
- **Switch with one key** — give each language's AI model its own shortcut and change languages
  while you work. Some languages offer several models, such as formal and conversational.
- **Punctuation your way** — say the marks, or let the AI add periods, commas and question marks by
  itself (*Settings → Speech Engine*).
- **Voice commands** — say a word to insert a mark or a ready-made text, press Enter, Tab or any
  shortcut, delete words, or switch the keyboard language.
- **Private and offline** — download your language once (about 30–40 MB) and dictate without any
  connection.
- **Nothing gets lost** — keep talking through pauses; every word is heard and typed.

**Get started:** *Settings → Speech Engine → AI on this computer* → choose your typing language →
**Download** → press the green button. Words are typed once they are settled, a few seconds behind
your voice. Powered by the open-source [TinyASR](https://github.com/dkaraush/tinyasr) engine.

It also includes a **voice-command** system: say a keyword to insert punctuation, press a
key or shortcut (Enter, Tab, Ctrl+Alt+S, …), or switch the keyboard language.

> ℹ️ **About the Google Translate engine:** it relies on the public Google Translate web page. It's
> free and needs no API key, but it can break if Google changes that page. The selectors are
> editable in *Settings → Google Translate Settings*. The offline engine does not depend on it.

## Features

- 🎙️ **Dictate anywhere** — recognized text is typed into the active window, with a space added
  where the text before the caret needs one, so phrases never run together.
- 🖥️ **Windows, Linux and macOS** — one application, one interface, three systems.
- 🌍 **18 dictation languages** — pick your speech/typing language from Settings
  (English, Persian, Arabic, French, German, Spanish, Russian, Hindi, Chinese, and more).
- 🤖 **On-device AI** — offline recognition, a choice of models, optional automatic punctuation.
- 🌐 **Bilingual UI** — English by default, Persian selectable (and easy to add more
  languages). Full RTL/LTR support.
- ⌨️ **Global hotkeys** — `Ctrl+Alt+A` to start, `Ctrl+Alt+S` to stop (configurable).
- 🚀 **Always ready** — starts with your computer and waits in the system tray, if you like.
- 🗣️ **Voice commands** — punctuation, text snippets, keyboard-language switching and shortcuts
  with multiple modifiers.
- 🎙️ **Optional continuous listening** — keep Google Translate listening automatically, or restart it yourself.
- 💾 **Portable settings** — export/import the complete configuration or voice commands separately.
- 🛠️ **Tunable** — adjust transfer delays and Google Translate selectors from Settings.
- 🔌 **Bundled browser driver** — every package includes a driver for the Google Translate engine.
- 🔔 **Tells you about new versions** — a notice in the window when a release is out, with a
  direct download for your system. It only reports and links; it never installs anything by
  itself, and it can be switched off in Settings.

## See Cloudict in action

Actual Windows application captures in English. The text and custom commands below are examples
configured for this guide. [View the Persian interface](README.fa.md#نمای-برنامه).

<p align="center"><img src="docs/images/main-en.png" width="420" alt="Cloudict main window with an example of collected dictation" /></p>

**Keep Google Translate listening**, below the recognized-text box, remembers your choice. It is
on by default: when Google Translate stops its own microphone, Cloudict restarts it to stay ready
for speech until you press Stop or turn this option off. With the option off, the site is allowed
to remain stopped; pending words are transferred once and you press Start to listen again.
**Normal typing, text transfer, pause resets and long-dictation resets work the same in both modes.**
Turning this option off while dictating does not stop dictation or cancel a normal reset in progress.
The option is about Google stopping because **nobody spoke**. When recognition instead **breaks while
you are dictating** — a network error, a session that dies the moment it starts, one cut off
mid-sentence, or Google Translate throwing away words it had already shown — Cloudict keeps every word
it has seen and restarts recognition at once, in both modes. If that keeps failing it loads the page
afresh, then opens a new helper browser, and only after four failed recoveries stops and says so.
The red **down-arrow** between Copy and Clear transfers pending words immediately.

### Back up settings and voice commands

Open **Settings → Backup** to export all settings, including voice commands for every saved
language, to a JSON file. On the other computer, import that file, review the settings and press
**Save**. Restart Cloudict after saving for all imported options to take effect. Closing without
saving discards the import. Browser profiles and operating-system microphone permissions are
configured separately on each computer.

**Export voice commands** and **Import voice commands** are also available in the Voice Commands
tab. These include all saved language sets and command options. Import replaces the languages in
the file while preserving your other language sets and app settings. Both backup types use
versioned JSON files up to 8 MB; choose the matching import action.

![Export or import all settings and voice commands separately](docs/images/backup-en.png)

### Turn spoken phrases into actions

Keep commands for each dictation language separately. Add or edit a phrase to insert punctuation,
type a reusable snippet, press a key or shortcut, or switch the keyboard to Persian or English.
Persian includes a ready-made command set; other languages start with an empty set you can customize.

![Voice commands with example punctuation, editing shortcuts, snippets and a stop command](docs/images/voice-commands-en.png)

To stop dictation by voice, add **stop typing**, choose **Send key**, select **S**, and tick
**Ctrl** and **Alt**. Save the command, then save Settings. Say the phrase while dictation is
running. It sends `Ctrl+Alt+S`, the default Stop shortcut. If you changed your Stop shortcut,
choose that combination instead. Once stopped, use the Start button or hotkey to listen again.

![Choose multiple modifiers for a voice shortcut without pressing the shortcut itself](docs/images/command-shortcut-en.png)

<details>
<summary>More command possibilities: text snippets and keyboard actions</summary>

Type text inserts exactly the value you enter — from a comma to a signature or a complete sentence.
Send key supports letters, digits, F1–F12, navigation/editing keys, and combinations of Ctrl, Alt,
Shift and Win / Cmd. Layout-switch commands change the operating-system keyboard layout; they do
not change the recognition language. Keyboard-layout switching is currently implemented on Windows.

![A reusable text-snippet command](docs/images/command-text-en.png)

![The four available voice-command action types](docs/images/command-actions-en.png)

</details>

### Pick your language and helper browser

Cloudict offers these **18 dictation languages**, with either engine. Google Translate recognition
uses the selected browser's online speech service, so it depends on that service and your
connection. The interface itself is available in **English and Persian**.

**Give dictation priority while it runs** (Settings → Speech Engine, under the helper browser; on by default) helps on slow or busy
connections: while dictating, the helper browser runs ahead of other programs, Wi-Fi background scans
pause on Windows, and the Google Translate page's own translation and tracking requests are held back
so your voice has the connection to itself. Everything returns to normal when you press Stop. It
cannot change how other programs use the network — Windows offers no per-application bandwidth
priority without administrator rights.

| | | |
|---|---|---|
| English | فارسی — Persian | العربية — Arabic |
| Français — French | Deutsch — German | Español — Spanish |
| Italiano — Italian | Português — Portuguese | Русский — Russian |
| Türkçe — Turkish | Nederlands — Dutch | Polski — Polish |
| Українська — Ukrainian | Svenska — Swedish | हिन्दी — Hindi |
| 中文 — Chinese | 日本語 — Japanese | 한국어 — Korean |

![Speech-engine settings and the dictation-language selector](docs/images/speech-engine-en.png)

<details>
<summary>Language picker, general settings and Google Translate settings</summary>

![The language picker in the running application](docs/images/languages-en.png)

![Interface language, global shortcuts and general preferences](docs/images/general-en.png)

![Editable Google Translate page selectors](docs/images/google-settings-en.png)

</details>

For tested scenarios and remaining limits, see the [release verification](docs/VALIDATION.md)
and [interface review](docs/UI-REVIEW.md).

## Requirements

- **For Google Translate, a helper browser — usually nothing to install.** Cloudict opens Google
  Translate in a browser window it controls (the offline engine needs none). With the default
  *Automatic* setting it uses, in order:
  1. **Google Chrome**, if installed;
  2. **Microsoft Edge** (on every Windows 10/11 machine), if a quick check shows its speech
     recognition works on your network — Edge sends audio to Microsoft's speech service rather
     than Google's;
  3. **Chrome for Testing** — Google's official portable Chrome build — downloaded once (about
     200 MB) into Cloudict's data folder.

  A specific browser can be chosen in *Settings → Speech engine*.

  **Brave, Opera, Vivaldi and other Chromium-based browsers cannot be used.** They send the audio
  to Google's speech service like Chrome does, but with a key Google refuses — measured: Brave's
  request comes back `403 Forbidden` — so the microphone appears to listen and nothing is ever
  recognised. On a machine with only Brave, Automatic simply uses Edge or Chrome for Testing.
- Windows 10/11 (x64), a current Linux distribution (x64), or macOS 11+ (Apple Silicon or Intel).

Everything else is bundled. Cloudict is self-contained — there is no .NET to install.

## Install

Download the package for your system from the [Releases](../../releases) page.

### Windows

Run **`Cloudict-x.y.z-Setup.exe`**.

It installs for the current user, under `%LocalAppData%\Programs\Cloudict`, and needs **no
administrator rights** — the same arrangement as Chrome, VS Code or Discord. The first dialog
offers *all users* instead, which installs under Program Files and asks for elevation once; an
installation from before 3.2.3 is simply upgraded in place, wherever it is.

Cloudict does not need administrator rights to run either. The one thing it cannot do without them
is type into a window that is *itself* running as administrator — Windows refuses synthetic input
from a lower integrity level. If you need that, start Cloudict as administrator.

#### If your antivirus objects

Some antivirus products — 360 Total Security in particular — challenge Cloudict with prompts
such as *"a process is performing risk operations"* or *"modifying certificate publisher"*, and
SmartScreen may show *"Windows protected your PC"* the first time the installer runs.

Cloudict does what a voice-typing tool has to do: it launches Chrome, it types into other
applications, and it asks GitHub once a day whether a newer version exists. To a heuristic scanner,
an application it has never seen doing those things looks like something worth asking about. What
would make the prompts stop is a publisher's **code-signing certificate** on the binaries. Cloudict
is free software with no company behind it, and it does not carry one yet; the build is already
wired to sign every file the moment a certificate exists.

The releases are built by [GitHub Actions](https://github.com/farshad-zamani/cloudict/actions)
from the source in this repository, so what you download is what you can read. If you want to
check a file yourself, upload it to [VirusTotal](https://www.virustotal.com/); if you would like to
help, report it as a false positive — that is how an unsigned program earns a reputation:
[360 Total Security](https://www.360totalsecurity.com/en/suspicion/false-positive/) ·
[Microsoft Defender / SmartScreen](https://www.microsoft.com/en-us/wdsi/filesubmission).

### Linux

```bash
sudo apt install ./cloudict_x.y.z_amd64.deb      # Debian, Ubuntu, Mint
sudo dnf install ./cloudict-x.y.z-1.x86_64.rpm   # Fedora, RHEL, openSUSE
chmod +x Cloudict-x.y.z-x86_64.AppImage && ./Cloudict-x.y.z-x86_64.AppImage   # anything else
```

**X11 sessions work with no further setup.**

**Wayland needs one extra step.** Wayland deliberately gives no application a way to type into
another, so Cloudict uses `ydotool`, which goes through the kernel's virtual-input device:

```bash
sudo apt install ydotool
systemctl --user enable --now ydotool
```

Wayland also prevents any application from claiming a global shortcut. Bind one in your desktop's
own keyboard settings instead, pointing it at:

```
cloudict --toggle
```

Not sure what your system supports? Run `cloudict --diagnose`; it prints exactly what was detected.

### macOS

Open the `.dmg` and **drag Cloudict onto the Applications folder**. Pick the **arm64** build for
Apple Silicon and **x64** for Intel. Then eject the disk image — don't run the app from inside it,
because a mounted `.dmg` is read-only and neither of the steps below can be applied there.

The build is **not notarised by Apple** (notarisation needs a paid Developer Program membership),
so Gatekeeper blocks the first launch with *"Cloudict can't be opened because Apple cannot check it
for malicious software."* That message is about the absence of an Apple notarisation ticket, not
about anything found in the app.

**On macOS 15 (Sequoia) and later**, open it once through Settings — Apple removed the old
right-click → Open shortcut in Sequoia, which is why no bypass appears in the dialog itself:

1. Double-click Cloudict in Applications and dismiss the warning.
2. Open **System Settings → Privacy & Security** and scroll to **Security**.
3. Next to *"Cloudict was blocked to protect your Mac"*, click **Open Anyway**, then authenticate.

On macOS 14 and earlier, right-click the app and choose **Open** instead.

Either version can skip all of that from Terminal:

```bash
xattr -dr com.apple.quarantine /Applications/Cloudict.app
```

Only the first launch is affected; afterwards Cloudict opens normally.

**Typing into other apps needs Accessibility permission.** Without it macOS silently discards every
keystroke Cloudict sends. When you switch on *Transfer to cursor*, Cloudict opens a window with the
steps for your macOS version and closes it by itself once the permission is on:

- **macOS 13 Ventura and later:** *System Settings → Privacy & Security → Accessibility* → turn
  Cloudict on (if it is missing, add it with **+** from the Applications folder).
- **macOS 12 and earlier:** *System Preferences → Security & Privacy → Privacy → Accessibility* →
  click the padlock, then tick Cloudict.
- **After every Cloudict update**, macOS may keep the old entry, which no longer applies to the new
  version: remove Cloudict with **−** and add it again. If words are still not typed, quit Cloudict
  (⌘Q) and open it again.

**Shortcuts on a Mac** use Control and Command: **⌃⌘A** starts dictation and **⌃⌘S** stops it.
The corner badge can also be clicked to start and stop; the focus goes straight back to the app you
were typing in.

## Usage

1. Launch Cloudict.
2. With Google Translate, click **Open helper browser**; offline, download your language model the
   first time. Then press the green button (or `Ctrl+Alt+A`) to start listening.
3. Speak — your words are typed into the app that has focus.
4. Manage delays, shortcuts and voice commands in **Settings**.

Prefer to collect text inside Cloudict instead of typing into another app? Leave **Transfer to
cursor position** off and the words gather in the *Final text* box.

### Command line

| Command | Effect |
|---------|--------|
| `cloudict --toggle` | Start or stop dictation in the running instance |
| `cloudict --start` / `--stop` | Start or stop explicitly |
| `cloudict --quit` | Close the running instance |
| `cloudict --diagnose` | Print what this system supports, and where Chrome and the driver were found |
| `cloudict --version` | Print the version |

### Switching language

Open **Settings → General Settings → Interface language**, choose English or فارسی, save, and
restart. English is the default and the fallback for any untranslated text.

## Tips for best results

- **Don't minimize the helper browser window** (Google Translate engine). Keep it open; you may
  place other windows **on top of** it, but minimizing it stops recognition.
- **Offline, a good microphone matters:** speak close to it in a quiet room.
- **Tune the delays to your setup.** With Google Translate, Cloudict works *through* the live page,
  which keeps revising each word as you speak, so a few timing delays keep the two in sync. The
  defaults suit most people; adjust them in **Settings → Text Transfer Delays** until typing stays
  in step with your voice.

## About the bundled browser driver

Cloudict talks to Chrome through **ChromeDriver**, which must match your Chrome's major version.
Every package **ships one**, so the app works the moment it is installed — no download, no waiting,
nothing to configure, even with no internet connection.

Chrome updates itself, so sooner or later it moves past the bundled driver. Cloudict handles that:

1. **Any newer, matching driver already on your machine wins.** Cloudict scans its own folder, its
   download cache, the system driver locations, Selenium's cache and your `PATH`, and always picks
   the newest driver matching your Chrome. A driver you already had is never overwritten or
   downgraded by the bundled one.
2. **If your Chrome is newer than every driver present**, Cloudict fetches the matching one *once*,
   into its per-user data directory — never the install folder. Mirrors are tried before Google's
   own host, which is unreachable from some regions.
3. **If that download can't happen either** (offline or blocked), Cloudict falls back to the
   closest driver it has rather than refusing to start.

So the only thing you ever need is a helper browser — and with the Automatic setting, Cloudict
finds or fetches one itself. Edge uses Microsoft's `msedgedriver`, fetched once for your Edge
version; Chrome for Testing is downloaded at exactly the version of the bundled driver, so it never
needs a driver download at all.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and for the offline
engine [Rust](https://rustup.rs) (on Linux also `libasound2-dev`).

```bash
git clone https://github.com/farshad-zamani/cloudict.git
cd cloudict

cargo build --release --manifest-path native/cloudict-asr/Cargo.toml   # offline engine
dotnet run --project src/Cloudict.App          # run
dotnet test src/Cloudict.Core.Tests            # tests
```

### Packages

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-all.ps1
```

Each package needs tooling that only exists on its own operating system — Inno Setup for the
Windows installer, `dpkg`/`rpmbuild` for the Linux packages, and macOS-only tooling for the `.app`
bundle — so one machine rarely builds all of them. The
[release workflow](.github/workflows/release.yml) builds the full set using one runner per platform.

To bundle drivers for a newer Chrome:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\fetch-chromedriver.ps1
```

#### Code signing

Both signing paths are wired and switched off, waiting only for credentials. Add the secrets to
the repository and the next tagged release is signed; nothing else changes.

| Platform | Secrets | Effect |
|---|---|---|
| Windows | `WINDOWS_SIGN_PFX_BASE64` (the `.pfx`, base64) and `WINDOWS_SIGN_PFX_PASSWORD` | Every unsigned `.exe`/`.dll` in the publish folder, `Setup.exe` and the uninstaller are Authenticode-signed and timestamped. See [`packaging/windows/sign.ps1`](packaging/windows/sign.ps1). |
| macOS | `MACOS_SIGN_IDENTITY`, plus `APPLE_ID`, `APPLE_TEAM_ID`, `APPLE_APP_PASSWORD` to notarise | The bundle is signed with a Developer ID and notarised, so it opens with no warning. |

A Windows certificate is the one thing that makes antivirus prompts stop. For an open-source
project, [SignPath Foundation](https://signpath.org/apply) signs releases for free; otherwise any
OV or EV code-signing certificate works. Locally, `scripts\build-all.ps1` honours the same two
environment variables.

## Project structure

```
src/
├─ Cloudict.Core/       application logic — no UI framework, no OS calls
├─ Cloudict.Platform/   every OS call, behind interfaces, chosen at runtime
├─ Cloudict.App/        the Avalonia interface
└─ Cloudict.Core.Tests/ tests for Core
native/cloudict-asr/    the offline speech engine (GPL-3.0)
packaging/              windows · linux · macos
```

Core compiles on its own, with no UI framework and no runtime identifier — which is what keeps a
platform-specific assumption from leaking back in unnoticed. See
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Roadmap

- More offline languages in the dictation list.
- More UI languages (contributions welcome — see [CONTRIBUTING.md](CONTRIBUTING.md)).
- Signed and notarised macOS builds.

## Contributing

Issues and pull requests are welcome — including new translations. See
[CONTRIBUTING.md](CONTRIBUTING.md).

## Credits

Created by **Farshad Zamani** — [cloudtart.com](https://cloudtart.com).
Available for website design and software projects worldwide.

Offline recognition uses [TinyASR](https://github.com/dkaraush/tinyasr) and its language models
(GPL-3.0; trained mainly on [YODAS](https://huggingface.co/datasets/espnet/yodas3), CC BY 3.0),
[Shenava](https://huggingface.co/Reza2kn/Shenava-Rizeh-v1.6) for conversational Persian (GPL-3.0) and
[Silero VAD](https://github.com/snakers4/silero-vad) (MIT).

## License

Released under the [MIT License](LICENSE) — free to use, modify, and distribute. The offline speech
engine in [`native/cloudict-asr`](native/cloudict-asr), a separate program shipped with Cloudict, is
licensed under [GPL-3.0-or-later](native/cloudict-asr/LICENSE).
