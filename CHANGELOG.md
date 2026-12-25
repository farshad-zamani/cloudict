# Changelog

All notable changes to **Cloudict** are documented here.
The format is based on [Keep a Changelog](https://keepachangelog.com/), and the
project aims to follow [Semantic Versioning](https://semver.org/).

> **About this project.** Cloudict is a mature application that was developed and refined
> over a long period before being published as free, open-source software. The entries below
> document the public releases.

## [3.3.56] – 2026-12-25

### Added
- A shortcut of its own for each AI model, in all 18 languages: press it in any app to switch
  language and go on speaking.
- More AI models to choose from, starting with Persian: Standard, Formal and Conversational.
- Start Cloudict with the computer, quietly in the system tray.
- A right-click menu on the tray icon: start or stop dictation, open the settings, quit.

### Changed
- With the tray option on, closing the window keeps Cloudict running in the tray.
- Automatic punctuation is now off by default. Turn it on in Settings → Speech Engine.

### Fixed
- The last word before a pause is no longer typed twice with the offline AI.
- Bug fixes and improvements.

## [3.3.55] – 2026-12-16

### Added
- AI voice typing that works offline: speech recognition on your own computer, with automatic
  punctuation and voice commands, in all 18 dictation languages — no browser, no Google Translate,
  and no internet after a one-time model download. Choose it in Settings → Speech Engine.

### Fixed
- Bug fixes and improvements.

## [3.2.17] – 2026-12-07

### Fixed
- After a change of network or IP address, starting the microphone no longer fails at once and leaves
  the helper browser to be reopened by hand: a failed start reloads Google Translate, repeated network
  failures open a new helper browser, and an idle page is reloaded when the network changes.
- Google's cookie-consent page no longer appears in the helper browser (the consent cookie is set
  before every load); if it ever does, Cloudict answers it or waits for you instead of closing the window.
- A helper browser closed by hand or crashed is reopened automatically on the next Start.
- When recognition breaks mid-dictation (network error, a session cut off while you speak, or Google
  Translate throwing away words it had shown), every word already seen is kept and recognition restarts
  at once — also with keep-listening off. After four failed recoveries dictation stops with a clear reason.

### Added
- **Give dictation priority while it runs** (on by default): above-normal priority for the helper
  browser, Windows Wi-Fi media streaming mode, and the page's own translation/telemetry requests held
  back while dictating. All undone on Stop.

## [3.2.16] – 2026-11-06

### Fixed
- Restored normal pause and long-dictation resets with the keep-listening option off.
- Keep-listening now controls only restarting the microphone after Google Translate stops it.
- Turning keep-listening off no longer interrupts normal resets or their activation retries.
- Windows upgrades wait for Cloudict to finish closing and continue without an unnecessary Retry prompt.

## [3.2.13] – 2026-11-06

### Added
- Optional continuous Google Translate listening, remembered between runs.
- Full settings export/import, including voice commands for all saved languages.
- Separate voice-command export/import.

### Changed
- Quick transfer moved to the down-arrow icon beside recognized text.
- Updated English/Persian guides and screenshots.
- Voice-command controls remain reachable in small windows.

### Fixed
- Saved selector lists no longer accumulate duplicate defaults on load.

## [3.2.12] – 2026-11-04

### Fixed
- Automatic microphone recovery and preservation of pending dictation.
- Microphone capture released on Stop.
- Verified microphone activation and reliable Stop during quick transfer.
- Leading spaces caused by invisible editor characters.
- Small-window layouts, button contrast and keyboard accessibility.
- Windows installer version and package filename synchronized with the application.

### Added
- Voice shortcuts with multiple modifiers, including Ctrl+Alt+S.
- Refreshed English/Persian guides and screenshots for commands, settings and 18 dictation languages.

## [3.2.8] – 2026-10-29

### Fixed
- **A voice command now runs once, exactly where it was spoken.** While dictating live, commands were
  looked for in the last *two* words, so every command matched twice: once as the word just reached,
  and again as the "previous word" of the one after it. A typed command (`ویرگول`, `نقطش`…) came out
  doubled and dragged the next word along with it; a key command (`اینتر`, `تبش`…) was pressed a
  second time one word late. A command that began a longer phrase (`علامت سوال`) was worse: its first
  word was typed as an ordinary word and then erased with Backspace once the second word arrived,
  which also removed the space in front of it and — for a key command — the key itself, so the word
  before the command came out damaged and glued to the one before that.
  Words are now handed to the command matcher strictly in the order they were spoken, each exactly
  once. A word that could be the first half of a longer command is held until the next word shows
  whether it is, and is typed normally if it is not (or if the speaker stops on it); nothing is ever
  typed and then taken back. The command itself is separated from the word before and after it by a
  single space, like any other word, and the words on either side are never touched.
- **Words can no longer arrive out of order when the "transfer everything now" button is pressed, or a
  pause-reset flushes, while the paced loop is mid-word.** Taking the next word and acting on it is now
  one step behind a single gate shared by the loop, the flush and the button.
- **Backspace, Delete and other editing keys keep the spacing right.** After a Backspace command the
  next word was spaced against the character that had just been deleted; it now tracks the one
  character taken back, leaves Delete alone (it acts after the caret), and asks the destination what
  precedes the caret after a word-delete or an arrow key.
- **A command that only contains a command is no longer ignored by the pause-reset.** A phrase made
  of commands alone never counted as "something was sent", so the page's buffer kept growing until a
  normal word came along.

### Changed
- **A stored command now matches what Google Translate shows.** Zero-width joiners (the half-space in
  `نقطه‌ ویر`) are ignored when comparing, and the Arabic *ye* and *kaf* count as the Persian ones.
- **Voice commands are matched by a small, immutable lookup built once** instead of rebuilding and
  re-sorting the command list and running a regular expression for every word.
- **ChromeDriver 156.0.8078.73 is bundled**, matching the current Chrome stable, so a fresh install on
  an up-to-date machine needs no driver download on first run. The Chrome for Testing fallback follows
  the bundled driver's version, so it moves to 156 as well, and the mirrors serve both.

## [3.2.7] – 2026-10-10

Every item below was reported from an Intel MacBook on macOS 13.7. Several turned out to affect
Windows and Linux too, and are fixed there as well.

### Fixed
- **The helper browser no longer closes and reopens by itself after an idle spell (macOS).** App
  Nap throttles the timers of an application idle in the background — a two-second wait could take a
  minute — and Cloudict's sleep detection read that as the Mac having slept and restarted the browser.
  Cloudict now opts out of App Nap (`NSAppSleepDisabled` plus an `NSProcessInfo` activity), and on
  macOS and Linux sleep is recognised by comparing two clocks: the wall clock keeps running during
  sleep, the system's uptime clock does not, so only real sleep separates them — throttling moves
  both alike. Windows keeps its rule, which is unaffected by App Nap.
- **"Stop" now always stops.** A stop pressed while a pause-reset was switching the microphone off and
  on could land in the middle, and the reset's "on" came after the user's "off": dictation resumed
  and typed. Microphone operations are now serialised, a stop waits for a reset in flight and then
  wins, nothing is typed after a stop, and the stop is verified on the page — clicked again if the
  button is still listening. A test reproducing the race fails on 3.2.6 and passes now; against the
  live Google Translate page, a stop raced against a reset left the microphone off.
- **No more old words after an idle spell.** A recognizer left running on the page holds the last
  phrase it heard and writes it back a moment after the box is emptied, so a new session typed
  something said earlier. Before a session starts, a page still listening is now switched off and
  given time to finish, and only then cleared. Stop also switches the page's microphone off when no
  session was running.
- **Cloudict notices when Google Translate stops listening on its own (macOS, Linux).** Windows reports
  microphone capture at the system level; macOS and Linux cannot, so a session was simply assumed
  live, and after the page stopped by itself the start shortcut answered "already listening" and did
  nothing — the start-stop-start workaround. The page's own microphone button is now watched instead,
  with the same rule as Windows.
- **One menu-bar icon, not three (macOS) — and startup no longer re-runs on every restore.** Avalonia
  raises `Opened` again each time a hidden window is shown; restoring from the tray re-ran all of
  startup — on macOS adding another menu-bar icon each time, on every system starting another
  microphone watch, switching system audio off and reopening a helper browser the user had closed.
- **No empty black window from the Dock (macOS).** Minimise-to-tray hid a window macOS had already put
  in the Dock; the Dock kept its thumbnail, and clicking it brought back a window that was no longer
  being drawn. On a Mac the window now minimises to the Dock like any other, and clicking the Dock
  icon brings Cloudict back. The option is hidden in Settings on macOS.
- **Launching Cloudict while it is already running brings it forward every time, not just once (all
  systems).** The short-lived second launch deleted the running instance's socket file on its way out,
  so only the first such launch ever reached it. Verified: four hide-and-restore cycles in a row.

### Added
- **The corner badge is clickable on macOS**, as on Windows: it starts and stops dictation, and the
  focus goes straight back to the app being typed into (a click on a Mac always activates the clicked
  app, so the previously frontmost app is re-activated at once).
- **A clear Accessibility window on macOS.** Switching on *Transfer to cursor* without the permission —
  or starting dictation with it on — opens a window with the steps for the running macOS version
  (System Settings from macOS 13, System Preferences with its padlock before that), a button that
  adds Cloudict to the list and opens the right pane, what to do after an update, and it closes by
  itself as soon as macOS confirms the permission.

### Changed
- **macOS shortcuts are Control+Command** — ⌃⌘A starts, ⌃⌘S stops — instead of Control+Option, which
  the settings had labelled "Ctrl+Alt". Settings now shows the Mac key names.
- **The helper browser is kept from throttling itself** while it sits behind other windows.

## [3.2.6] – 2026-10-02

### Added
- **Google Chrome is no longer required.** Asked for on GitHub by a Brave user. A new *helper
  browser* setting (Settings → Speech engine) defaults to *Automatic*, which uses installed Chrome
  if there is one; otherwise a Chrome for Testing that Cloudict already downloaded; otherwise
  **Microsoft Edge** — on every Windows 10 and 11 machine — if a quick check shows its speech
  recognition works on this network; and otherwise **Chrome for Testing**, Google's official portable
  Chrome build, downloaded once (about 200 MB). Chrome, Edge or Chrome for Testing can also be chosen
  outright.

  Every step was measured rather than assumed. With network logging in each browser on the Google
  Translate page: Chrome and Chrome for Testing send the audio to Google's speech endpoint with
  Google's own API key and get `200`; **Brave** sends it to the same endpoint with a key of its own
  and gets **`403 Forbidden`** — which is why Brave, and other Chromium browsers built without
  Google's key, cannot be supported in any configuration, and why the helper is limited to these
  three. **Edge** sends the audio to Microsoft's speech service instead, which a network may refuse
  — from the test machine it did, while Chrome's request to Google went through — so Edge is used
  only after a five-second speech check passes, and the result is remembered per Edge version. Edge
  needs Microsoft's own driver (ChromeDriver cannot start it — tried); it is fetched once from
  Microsoft and kept. Chrome for Testing is downloaded at exactly the version of the ChromeDriver
  already in the installer, so it never needs a driver download and can never be mismatched; the
  download comes from the same mirror as the drivers, shows its progress, and is unpacked under a
  marker so a half-finished one is never used.

  Verified end to end with the real engine and Chrome hidden from it: Edge's driver fetched, Edge
  opened, its speech check failed on this network, Cloudict fell back, downloaded Chrome for Testing
  (196 MB, ~30 s), opened Google Translate in it and pressed the microphone — 52 s the first time,
  4 s every time after. Choosing Edge outright on the same network opens it and then says clearly that
  its speech service cannot be reached. Existing installations with Chrome behave exactly as before.

- **The corner badge starts and stops dictation when clicked** (Windows), like the shortcuts: on
  when off, off when on — and **it no longer takes the focus** from the document being dictated
  into. Two things were needed for that. Avalonia windows take the keyboard focus on every mouse
  press, so the badge now handles the click itself in its window procedure and declines activation;
  measured with only the window style set, every second click lost the focus. And Windows draws
  desktop notifications in the same corner as the badge, so Cloudict's own "dictation started"
  notification covered the badge and caught the click meant to stop it — a click on the badge now
  toggles silently, since the badge changing colour under the cursor is the feedback. Verified with
  real mouse clicks: 6 of 6 toggled, and the focus stayed in the document every time. On Linux and
  macOS the badge stays display-only until the same can be verified there.

### Changed
- **The corner badge is about 30% smaller** — a 28 px disc instead of 40 px.

## [3.2.5] – 2026-10-01

### Fixed
- **No more doubled space after a stop and restart.** If the line already ended in a space — typed
  by hand while dictation was stopped — the first word after starting again sometimes got a second
  one. Two things had to go wrong together. Chrome, Edge and other Chromium applications build their
  accessibility tree only when first asked, and answer that first question "unknown" (measured:
  unknown at once, correct 0.4 s later); Cloudict asked only once per phrase. And on "unknown" it fell
  back on its memory of the last character *it* had typed, which knows nothing of a space the user
  added during a stop. The field is now asked again after 0.2 s and 0.4 s when it answers "unknown",
  and that memory is dropped whenever dictation stops — it bridges pauses within a session, where the
  user is speaking rather than editing, and nothing else. An application that cannot be asked at all
  gets no guessed space after a restart, as before 3.2.4, and never a doubled one. The scenario is
  reproduced in a test that fails on 3.2.4 and passes now.

- **The play button no longer points left in the Persian interface.** Media symbols are not mirrored
  in right-to-left layouts; it now points right in every language.

### Changed
- **The final-text box fades and locks while live transfer is on**, so it is plain at a glance that
  words are going to the application being typed into rather than into the box. The two mode switches
  beneath it stay fully usable.

## [3.2.4] – 2026-10-01

### Fixed
- **Words no longer run together at the start of a phrase.** With live transfer on, the first word
  after every pause was typed straight onto the last word before it, and the first word of a session
  straight onto whatever was already in the field. The leading-space decision only ever looked at the
  current phrase, and a pause wipes that. Cloudict now asks the field itself what sits before the
  caret, through UI Automation — the read-only accessibility interface screen readers use, which
  Notepad, Word, Chrome, Edge, Firefox, VS Code and the standard Windows controls all implement. A
  space goes in front of the first word when the caret follows a letter or punctuation, and not when
  it follows a space, a new line, an opening bracket or the start of the field. Nothing is moved,
  selected or sent to find out. Where an application cannot be asked, Cloudict uses what it typed
  there itself, and only while input is still going to the same window. Verified in a Windows text box
  across ten cases (Latin, Persian, punctuation, selection, mid-text, new line, empty field) and in a
  Chrome text area; every answer took under 60 ms.

- **Hibernation no longer leaves Cloudict typing scrambled text.** After the machine woke, the helper
  Chrome's microphone stream and its connection to Google were gone, and the page and Cloudict's
  record of what had already been typed no longer agreed, so the first moments after waking typed old
  and new words interleaved until the application was restarted. Cloudict now notices the wake —
  a short wait that took far longer than asked can only mean the machine slept — stops reading and
  typing on the spot, and then does what restarting used to: stops dictation, hands system audio back
  to the microphone, and closes and reopens the helper browser. Dictation is not switched back on by
  itself; the status line and a notification say to press start. Works on all three platforms without
  asking the operating system anything. Verified by freezing the running application for 25 seconds,
  idle and mid-dictation: the wake was caught both times and the helper browser came back fresh.

- **Clicking Cloudict's icon while it sits in the tray brings the window back.** It used to come back
  behind every other window, with no taskbar button, so it looked as if nothing had happened.
  Windows only lets a process take the foreground when the user has just interacted with *it*, and a
  click on the icon interacts with the short-lived second launch, not with the instance in the tray.
  The second launch now hands its right over, and the restore goes through the same path the tray
  icon uses. Verified: the window now returns in the foreground.

- **Persian voice commands only appear for Persian.** One stored list was doing three contradictory
  jobs — refilled with the Persian defaults on every load, mirrored from whichever language was
  active, and treated as Persian commands awaiting migration — so English commands could be adopted
  as Persian ones and deleted Persian commands came back on the next launch. It is now migrated once,
  by content, and retired. Each language gets its own defaults the first time it is used: the Persian
  set for Persian, an empty one for everything else.

- **The Settings reset no longer erases the voice commands.** *Reset to defaults* also switched the
  dictation language to English, whose command set is empty, so to a Persian user it simply deleted
  their commands. It now keeps both language choices and gives every language its own defaults, which
  for Persian is the full ready-made set. As before, nothing is written until Save.

- **Switching dictation languages back and forth no longer garbles the command list.** The grid now
  loads fresh copies of the commands each time, the same way *Restore defaults* always did — the one
  path that was reported to fix it.

### Changed
- **ChromeDriver 154.0.8037.92 is bundled**, matching the current Chrome stable, so a fresh install on
  an up-to-date machine needs no driver download on first run.

## [3.2.3] – 2026-09-17

### Changed
- **The Windows installer installs for the current user and asks for no elevation.** Cloudict
  goes under `%LocalAppData%\Programs\Cloudict`, as Chrome, VS Code and Discord do, with its own
  uninstall entry and Start Menu shortcut in the user's profile. Nothing about the application
  changes — it has needed no administrator rights to run since 3.0, so requiring them to install
  was the last UAC prompt left.

  It is also the answer to the last two antivirus prompts standing after 3.2.2. Both reported
  *"modifying key system file"* against `C:\Program Files\Cloudict\Cloudict.exe` — an unsigned
  installer writing an unsigned executable into Program Files, which is precisely the event a
  HIPS-style guard watches most closely. The Microsoft-signed `createdump.exe` written beside it
  drew nothing, which is what confirmed the cause. A user's own profile is not a protected
  location, so the prompt has nowhere to come from.

  Upgrades are seamless: when Setup finds an installation registered for all users — every version
  before this one — and none for the current user, it upgrades that one in place, elevating as
  before, without asking. Only a machine with no previous installation sees the choice, and *all
  users* remains available there for anyone who wants Program Files. Verified end to end: a
  per-user install from the built package, no elevation, the application launching from the
  profile and reaching ready, then a silent uninstall leaving nothing behind and the existing
  all-users installation untouched.

## [3.2.2] – 2026-09-15

### Fixed
- **The new-version notice could take up to a day to appear.** 3.2.0 checked once every 24 hours,
  keyed on the time of the last check — so someone who opened Cloudict in the evening, with a
  release going out overnight, saw nothing the next morning and nothing until the following
  evening. Reproduced on a real 3.2.0 install: with the gate reset, the same build showed the
  3.2.1 notice within thirty seconds of launch. The check now runs at every launch, and again once
  a day for as long as the window stays open, which covers leaving Cloudict in the tray for a
  week. One small request per launch; the daily timer never fires while a notice is already showing.

- **Downloading a driver no longer touches the certificate store either.** The same
  trusted-root write that 3.2.1 removed from the update check could also happen during a driver
  download, on a machine that had not yet cached the download host's root. The download now builds
  its certificate chain from what the machine already has; only if that genuinely fails — the
  root is absent — does it retry with downloads allowed, because getting a driver matters more
  than avoiding one prompt. Verified against all four hosts the app uses.

### Changed
- **ChromeDriver 153.0.8010.36 is bundled**, matching the current Chrome stable. The previous
  release still carried 152, so every fresh install on an up-to-date Chrome had to download a
  driver on first run — a network round trip, a wait, and an unsigned executable arriving on disk
  at runtime, which is one of the things an antivirus watches for most closely. With the driver
  shipped inside the package, none of that happens on a current machine. A newer driver already in
  the user's cache still takes precedence, as before.

## [3.2.1] – 2026-09-15

### Fixed
- **Antivirus products no longer see Chrome creating background transfer jobs.** On a machine
  running 360 Total Security, installing Cloudict produced a cascade of prompts — *"a process is
  creating a BITS task, it could be a malicious behaviour"* — one for the installer, one for the
  application, one for each of its libraries, one for the uninstaller. All of them named
  `chrome.exe` as the source.

  The cause was Chrome's own component updater. On Windows it fetches its downloads through BITS,
  the system's background transfer service, and a process creating a BITS job is a textbook malware
  heuristic. The antivirus did not blame Chrome; it walked the process ancestry back through
  ChromeDriver to Cloudict and challenged every unsigned file it found in the install folder. The
  helper Chrome is now launched with the component updater switched off, the BITS downloader named
  specifically, and the rest of Chrome's background networking disabled — the same set of switches
  Puppeteer and Playwright pass for every session. Verified on a machine with thirty-one BITS jobs
  already present, several of them Edge's own component updater: forty-five seconds with the helper
  open added none. Recognition is the page's foreground traffic and is untouched.

- **The update check no longer writes to the machine's trusted-root certificate store.** The same
  antivirus reported *"modifying certificate publisher"* against
  `HKLM\SOFTWARE\Microsoft\SystemCertificates\AuthRoot`. That write is Windows keeping its own
  root store current: the first HTTPS connection to a host whose root the machine has not yet cached
  makes CryptoAPI download the root and store it — inside whichever process made the connection. It
  was benign, but an unfamiliar application writing to the trusted-root list is exactly what a
  registry guard exists to stop. The check now builds the certificate chain from what the machine
  already has and fetches nothing; on a machine missing GitHub's root it simply fails, which this
  check is allowed to do.

### Added
- **The Windows build signs itself the day a certificate exists.** Everything an antivirus objected
  to above shares one property: the files carry no publisher's signature, so a heuristic has nothing
  to trust and asks about each one. The release pipeline now Authenticode-signs every unsigned
  binary in the publish folder, the installer and the uninstaller — with a SHA-256 digest and an
  RFC 3161 timestamp, so signatures outlive the certificate — the moment two repository secrets are
  set. Without them the build is byte-for-byte what it was. The whole path was exercised end to end
  with a throwaway certificate: thirty-six files signed, the hundred and ninety-one Microsoft-signed
  ones left alone, and Inno Setup calling the same script for the uninstaller it generates.

- **The README explains antivirus prompts** — what triggers them, why an unsigned free program gets
  them, and where to report a false positive so the program earns a reputation.

## [3.2.0] – 2026-09-08

### Added
- **Cloudict says when a new version is out.** Until now the only way to learn that a release
  existed was to go and look, which meant most installations simply stayed where they were. A bar
  now appears in the window when a newer version is published, naming both versions, with a button
  that downloads the right file for the machine it is running on — the `.exe` on Windows, the `.dmg`
  for the correct Mac architecture, the `.deb` or `.rpm` depending on which package manager is
  actually installed. When a release carries nothing recognisable for the platform, the button opens
  the release page instead of offering the wrong file.

  It only ever reports and links. It does not download or install anything by itself, it asks once a
  day rather than at every start, and **Not now** dismisses that version for good so the same bar
  does not keep returning. The whole thing can be switched off in Settings for anyone who would
  rather the application did not reach the network on its own.

  Failure is deliberately silent. Cloudict is used on networks where reaching a given host is not a
  given — the driver downloads already route around one that answers 403 in some countries — so a
  check that cannot get through looks exactly like one that found nothing. No error, no retry loop,
  nothing waiting on it at startup.

### Fixed
- **Linux packages now declare what .NET actually needs to start.** The build sets
  `InvariantGlobalization=false`, which means the runtime *requires* ICU and exits at startup
  without it — but ICU was never listed as a dependency, so on a minimal Debian, Ubuntu or Fedora
  install the application would fail before its window ever appeared, with nothing on screen to
  explain why. ICU is now required by both the `.deb` and the `.rpm`, spanning the versions shipped
  across current distributions, and the AppImage — which cannot demand anything of its host — falls
  back to invariant mode rather than refusing to start.

  The same audit added the X11, font and compression libraries an Avalonia application links
  against but never declared: `libX11`, `libXtst`, `libICE`, `libSM`, fontconfig, freetype, expat,
  libpng, zlib and `ca-certificates`. Each was present by default on a desktop install, which is
  why this went unnoticed, and each is a startup failure on a system without it. Nothing changes for
  a machine that already had them.

  One of those names needed care. Ubuntu's 64-bit `time_t` transition renamed `libpng16-16` to
  `libpng16-16t64`, and on 24.04 and later the old name survives only as a virtual package with no
  installation candidate — so a package depending on it by that name alone is not reliably
  installable on the current LTS. Debian 12 and Ubuntu 22.04 know only the old name. Both are now
  listed as alternatives, as are the ICU versions, which change with every distribution release.

## [3.1.20] – 2026-09-08

### Fixed
- **The macOS app is signed, which is what it needed in order to run at all.** Reported from a real
  Mac as *"the application is damaged and should be moved to the Trash"* — a message about loading
  rather than trust, which is why right-click → Open did nothing for it. Without an Apple certificate
  the build had been applying no signature whatsoever, and macOS refuses to execute an arm64 binary
  that carries none.

  Two things had to change for signing to be possible at all. Every file under `Contents/MacOS` is
  signed, not only the Mach-O ones, because codesign walks a bundle's nested code when sealing it and
  refuses the lot if anything inside is unsigned — and a self-contained .NET publish lays hundreds of
  managed assemblies beside the executable. And ChromeDriver moved to `Contents/Resources`, where
  macOS expects a helper tool: under `Contents/MacOS` its version-named folder was read as a nested
  bundle that codesign could not parse. Cloudict looks in both places, so nothing changes on Windows
  or Linux.

  Ad-hoc signing needs no Apple account and costs nothing. It makes the app *loadable*, not
  *trusted*: the first open still needs right-click → **Open**, or
  `xattr -dr com.apple.quarantine /Applications/Cloudict.app`. Removing that step needs a paid
  Developer ID, which the workflow is already wired for.

## [3.1.19] – 2026-09-08

### Fixed
- **The macOS app is signed, which is what it needed to run at all.** Reported from a real Mac as
  *"the application is damaged and should be moved to the Trash"* — a message about loading, not
  about trust, which is why right-click → Open did nothing for it. Without an Apple certificate the
  build had been applying no signature whatsoever, and macOS refuses to execute an arm64 binary that
  carries none.

  Every file under `Contents/MacOS` is now ad-hoc signed and the bundle sealed afterwards. Every
  *file*, not only the Mach-O ones: codesign walks a bundle's nested code when sealing it and
  refuses the lot if anything inside is unsigned, and a self-contained .NET publish lays hundreds of
  managed assemblies beside the executable. Ad-hoc signing needs no Apple account and costs nothing.

  It is signed, not *trusted*: the first open still needs right-click → **Open**, or
  `xattr -dr com.apple.quarantine /Applications/Cloudict.app`. Removing that step needs a paid
  Developer ID, which the workflow is already wired for.

## [3.1.18] – 2026-09-08

### Fixed
- **The macOS bundle is signed and the build proves it.** The verification added in 3.1.17 was
  stricter than macOS itself: a .NET publish lays managed assemblies beside the executable, those are
  PE files rather than Mach-O, and a nested-code check counts every one as an unsigned subcomponent
  even though dyld never loads them and `codesign` cannot sign them. The build now verifies the
  executable — which is what an Apple Silicon Mac was refusing — rather than walking the whole
  bundle.

## [3.1.17] – 2026-09-08

### Fixed
- **The macOS build is signed, so it can run at all.** Without an Apple certificate the build applied
  no signature whatsoever, and macOS refuses to execute an arm64 binary that carries none — the
  kernel requires at least an ad-hoc one. On an Apple Silicon Mac the app therefore did not warn, it
  failed outright, reported as *"the application is damaged and should be moved to the Trash"*. The
  advice to right-click and choose Open was wrong for that failure; it addresses trust, and this was
  the loader refusing the code.

  Each Mach-O inside the bundle is now ad-hoc signed and the bundle sealed afterwards — deliberately
  without `--deep`, which cannot cope with a self-contained .NET layout and gives up with "bundle
  format unrecognized". Signing costs nothing and needs no Apple account. The build verifies its own
  signature under `set -e`, so an unsigned bundle fails the job instead of shipping, and prints the
  signature into the CI log.

  It is signed, not *trusted*: the first open still needs right-click → **Open**, or
  `xattr -dr com.apple.quarantine /Applications/Cloudict.app`. Removing that step needs a paid
  Developer ID, which the workflow is already wired for.

## [3.1.16] – 2026-09-07

### Fixed
- **The macOS build is now signed, so it can actually run.** Without an Apple certificate the build
  applied no signature at all — and macOS refuses to execute an arm64 binary that carries none. The
  kernel requires at least an ad-hoc signature, so on an Apple Silicon Mac the app did not merely
  warn, it failed outright, reported as *"the application is damaged and should be moved to the
  Trash"*. It is now ad-hoc signed, which needs no Apple account and makes the code loadable.

  It is still not *trusted* — that needs a paid Developer ID — so the first open needs
  right-click → **Open**, or `xattr -dr com.apple.quarantine /Applications/Cloudict.app` if macOS
  still refuses. The build verifies its own signature and prints it into the CI log, so whether a
  release is signed is answerable from the run.

## [3.1.15] – 2026-09-07

First release whose packages are all built by CI, so it is also the first to carry macOS.

### Fixed
- **The Settings window no longer closes when you save.** Anyone adjusting two things in different
  tabs had to reopen Settings between them, and it threw away where they were. Save now saves and
  stays, confirming beside the buttons; the window closes when you say so. The second button is
  "Close" rather than "Cancel", which is what it now does.
- **The Persian footer labels were shown in the wrong order** — "گیت‌هاب" appeared as "هاب‌گیت" and
  "وب‌سایت" as "سایت‌وب". The footer was forced left-to-right so its buttons would keep a fixed
  order; that split each label at its zero-width non-joiner and laid the halves out left to right.
  The words were right in the resource file and wrong only on screen. The row now follows the
  interface direction, and the LinkedIn label is translated rather than left in English.
- **Every tagged release since 3.0.1 silently failed to build in CI.** The Windows job could not
  find Inno Setup because `"$env:ProgramFiles(x86)\..."` is read by PowerShell as the variable
  `ProgramFiles` followed by the literal text `(x86)`, producing a path with the space missing. The
  publish job needs all three platform jobs, so nothing was ever attached automatically — every
  release until now carried only the three packages built by hand, and no `.dmg` or `.AppImage` had
  ever been published even though the macOS jobs were succeeding the whole time.
- **A manual workflow run no longer stamps packages `3.0.0`**, a hard-coded fallback left over from
  that version. It reads the version from `Directory.Build.props`.

## [3.1.14] – 2026-08-26

### Fixed
- **A recording played straight through is no longer left to garble.** Every reset in Cloudict was
  triggered by the recognised text going *still* — which is what a person does constantly, pausing
  to breathe or to think. Each of those pauses flushes what is pending, empties Google Translate's
  box and restarts it, so the page never has to hold a long phrase. A voice note never goes still,
  so that trigger never fired: Google was left revising one ever-growing phrase, which is fine for
  slow, well-spaced speech and increasingly messy for anything faster.

  System audio now gets the pauses it does not have. A run is cut after 24 seconds at the latest,
  and much sooner if the audio itself falls quiet — so the reset lands in a gap between sentences
  rather than through the middle of one.

  **Dictating by microphone runs exactly the code it ran before.** Both values are left off for it,
  and a test pins that down.

### Notes
Measurements taken on the audio path while looking into this, for the record: WASAPI loopback
capture is *pre-volume* (a file peaking at 0.970 arrived at 0.971 with the speakers at 64%), the
bridge's buffer stays level over a run rather than drifting, and the cable delivers the audio at
full scale with no dropouts. The plumbing was never the problem, which is why the fix is in the
session's pacing rather than in the audio.

## [3.1.13] – 2026-08-26

### Changed
- **The two mode switches sit in one row** under the final text rather than stacked, which is both
  tidier and shorter.

### Fixed
- **Hovering a text box no longer lights up a dark rectangle behind it.** Fluent paints its own panel
  behind a text box and swaps it on hover and focus; the two big boxes sit on a card that already
  provides that surface, so the box now has none of its own in any state. The settings fields, which
  do want a surface, keep theirs and gain a quiet accent outline when focused.

## [3.1.12] – 2026-08-26

### Fixed
- **Switching system audio off now really does put the recording device back.** Three separate holes
  made this stick. `Disable()` restored only from an in-memory record and then deleted the file that
  was the *other* copy — so whenever that field was empty it cleared the only way back and left the
  machine recording from the cable. Restoring is now driven by the file, the file is kept unless the
  device is read back and confirmed changed, and a failed restore is retried at the next start
  instead of being forgotten.
- **The mode no longer re-arms itself at every launch.** It was remembered and switched straight back
  on when Cloudict started — which changes a machine-wide Windows setting without being asked, and is
  indistinguishable from "the setting never went back". System audio is now always off at start and
  is entered on purpose.
- **A restore point is never overwritten with the routing device itself.** Enabling while the default
  was already the cable used to save *the cable* as the thing to go back to, after which no restore
  could ever succeed.

### Changed
- **The warning now says to play the audio at normal speed** — Google Translate hears it the way it
  hears a voice, so anything sped up or scrubbed through comes out wrong or not at all.
- **The buttons under the two text boxes were rearranged.** Adding the system-audio button had pushed
  that row past the edge of its card. Copy and clear are now small icon-only discs beside each box,
  on the side the text does not start from; quick transfer sits alone under the recognised text; and
  live transfer and system audio moved under the final text.
- **Live transfer and system audio are switches rather than buttons.** They are states that stay on,
  and a button reads as something that happens once. They also carry the app's own green instead of
  Fluent's blue.

## [3.1.11] – 2026-08-25

### Added
- **Transcribe what the machine plays, not what the microphone hears.** A new *System audio* button
  beside live transfer. With it on, press the start shortcut and play a voice note, a podcast, an
  interview — anything, in any application — and the words are typed exactly as they would be if you
  had spoken them. Nothing is selected, imported or saved first; the only difference from dictating
  is that you press play instead of talking.

  The two sources are exclusive, because Chrome's speech recognition reads from one audio input
  device and there is no way to hand it a stream. Switching the mode on therefore asks first, and
  says plainly that the microphone will not be transcribed until it is switched back off.

  **Windows** needs one small free driver, [VB-CABLE](https://vb-audio.com/Cable/) — its licence does
  not permit bundling it in another installer, so Cloudict detects whether it is present and, if not,
  opens a window with the download link and the four steps. Everything after that is automatic:
  Cloudict captures the speakers with WASAPI loopback, which is passive and leaves playback alone —
  you go on hearing what you play — and feeds that into the cable, whose other end becomes the
  recording device Chrome reads. **Linux** needs nothing at all: PulseAudio and PipeWire already give
  every output a `.monitor` source. **macOS** is not implemented yet and says so.

  The recording device is put back when the mode is switched off, when Cloudict closes, and at the
  next start even if Cloudict is killed outright — the previous device is written to disk before
  anything is changed.

- **The corner badge shows which source is being listened to**: the microphone glyph for the room, a
  speaker glyph for the machine's own audio. Both still carry the listening/idle colours, so at a
  glance you can tell not just whether Cloudict is listening but to what.

## [3.0.6] – 2026-08-25

### Fixed
- **A helper browser that failed to load is no longer announced as ready.** Cloudict waited for the
  voice button to appear and then carried on regardless of whether it had — so a page that did not
  load (no network yet just after a reboot, a DNS hiccup, Google returning an error) left a Chrome
  window showing an error that Cloudict reported as ready to dictate into. The load is now checked,
  retried up to three times, and reported honestly when it will not come up.
- **The startup launch waits a moment first.** Starting Chrome in the same breath as the window made
  a cold start the least reliable moment there is; a short pause lets the machine settle.

### Changed
- **The helper-browser button changes colour with its state**: solid red with a globe while the
  browser is closed — something still to be done — and the calm panel colour with a red cross and
  red label once it is open, so it reads as "running, and this is how you close it".

## [3.0.5] – 2026-08-24

### Added
- **The live-transfer choice is remembered between runs.** It is the one control that decides where
  dictation actually goes, and someone who works that way works that way every time — having it come
  back off meant the first sentence of every session went into the wrong place. It is saved the
  moment it is switched, not when Settings is next opened.
- **The helper browser opens by itself when Cloudict starts.** Nothing can be dictated until it is
  open, so making the user press a button first was a step with only one sensible answer. There is a
  checkbox in *Settings → General* for machines where Chrome should not launch unasked.

## [3.0.4] – 2026-08-24

Four fixes found by comparing this build against the 2.x one that had been stable in daily use for
months. Three of them are things that release did better and that did not survive the port.

### Changed
- **The start and stop shortcuts now do one thing each.** `Ctrl+Alt+A` starts and only starts —
  pressing it again while listening does nothing rather than stopping. `Ctrl+Alt+S` stops. The start
  shortcut used to toggle, so its meaning depended on state the user could not see: once Google
  Translate had quietly switched the microphone off, a press was read as "stop", and it took a
  second press to get listening again. There is a dedicated stop shortcut, so start can just start.

### Fixed
- **The source box is now cleared the way the page expects.** Cloudict emptied the textarea by
  setting its value from script, which changes the DOM but leaves Google Translate's own idea of the
  phrase intact — so it could put the whole thing straight back, and the restored text read as new
  speech. The clear now presses the page's own "clear source text" button first, addresses the box
  by the aria-labels the user configured before falling back to guesswork, and raises `change` as
  well as `input`, because some of the page's handlers listen for one and not the other. This is
  what the 2.x build did.
- **The reset no longer rushes the page.** After stopping the microphone, Cloudict waited 200 ms
  before clearing. Google Translate's recognition is often still finishing in that window: it writes
  what it heard a moment later and overwrites the box that was just emptied. The wait is back to the
  ~700 ms the stable build used, which is why the repeat became *more* frequent in 3.x rather than
  less.
- **The voice-command matcher's word history is cleared on every reset and every start.** It keeps a
  short list of recent words so two-word phrases can match; carrying that across a pause let a
  phrase spoken before the pause match again after it. The method to do this was ported in 3.0.0 but
  never called.
- **A silence no longer lets the paced transfer and the flush overlap.** The flush now waits for any
  word already in flight to land before sending the remainder, so the two cannot interleave.

## [3.0.3] – 2026-08-22

### Fixed
- **The start shortcut needed pressing twice after the microphone stopped on its own.** Google
  Translate switches its own microphone off — after a long silence, or when its recognition errors —
  without telling anyone, and the session went on believing it was running. `Ctrl+Alt+A` was then read
  as "stop": it announced that dictation had stopped, did not switch the microphone on, and only the
  second press worked. A session whose microphone the page has already killed is now wound down as
  soon as that is detected, and the start shortcut means start.
- **Voice commands could disappear from the settings window.** They are stored per dictation
  language, but the grid was never reloaded when that language changed, so saving wrote the previous
  language's list — or an empty one — under the newly chosen language. Once an empty Persian set
  existed, the migration that carries pre-3.x commands forward stopped running, and a full set of
  commands became unreachable while still sitting in the settings file. Both halves are fixed, and an
  empty set no longer strands the older list.
- **Text already typed could be sent a second time on the next start.** Whatever Google Translate
  still had in its box when a session ended — most often because it had switched its own microphone
  off mid-dictation — was read on the first poll of the next session and typed again. The box is now
  cleared when dictation starts, and anything that will not clear is recorded as already handled.
- **The logo is legible again.** The full logo carries the app name as artwork, and squeezing that
  into sixty pixels turned the letters into a smear. Only the cloud-and-microphone mark is a picture
  now; "Cloudict" is set as real type, in the two weights the logo uses, so it stays sharp at any size
  and any display scale.

### Added
- **The voice-command editor.** Creating a command has not worked since 3.0.0: the WPF dialog did not
  survive the move to Avalonia, so "Add command" put a row named "new command" into a read-only grid
  with no way to fill it in. There is now a proper editor — phrase, action, and value — reachable from
  "Add command", from "Edit command", and by double-clicking a row.
- **Keys are chosen by pressing them.** A "send key" command took a SendKeys-style code such as `^c`
  or `%{F4}`, which the cross-platform key parser does not read at all, so a command written that way
  was accepted and then silently did nothing. Press the key — with Ctrl, Alt or Shift held if you want
  a combination — and the command records it. The help text has been rewritten to match.

### Changed
- **The selected settings tab is a filled chip** rather than a loose underline that sat unaligned
  under the label.
- **The action column in the commands list is translated.** It showed `TypeText` and `SendKeys` to
  everyone, from a model property that had those names hard-coded in Persian.

## [3.0.2] – 2026-08-20

### Fixed
- **A finished sentence could be typed over and over.** After a long idle period, dictating one
  phrase and then falling silent could set Cloudict typing that same phrase again and again until it
  was stopped by hand. On a silence Cloudict flushes what it has, clears Google Translate's source
  box and restarts the microphone — but the box does not always empty, most often once the page's
  own speech recognition has errored. Cloudict threw away its record of which words had already gone
  out the moment it *asked* for the box to be emptied, so the leftover text read back as brand-new
  speech — and the next silence repeated the whole cycle. That record is now kept until an empty box
  is actually *seen*. Leftover text stays recognised as already handled, and anything genuinely new
  the user says on top of it still goes out, exactly once.
- **Recognition that cannot be restarted now stops cleanly**, with a message, instead of leaving the
  session listening to a microphone that is off.
- **Pressing start during a slow browser launch no longer risks taking Chrome down with it.** The
  helper browser reported itself open the moment Chrome launched, rather than when Google Translate
  had finished loading, so a start arriving in that gap put two threads on one WebDriver session —
  which WebDriver does not support and which can end the session, closing the window. A start now
  waits for the launch to finish instead.
- **The microphone badge follows the microphone, not just the shortcut.** It reported whatever
  Cloudict last asked for, so when Google Translate stopped listening on its own the badge stayed
  green while nothing was being heard. It now also asks the operating system whether the microphone
  is actually being captured. Green means both — dictation running *and* the microphone live — so
  another application holding the microphone never turns it green on its own.
- **The microphone glyph sits in the middle of its disc.** A `Path` scales its geometry to the
  top-left of its own box, and the box was square while the glyph is taller than it is wide, leaving
  the icon a few pixels left of centre.

### Added
- **Desktop notifications when dictation starts and stops**, not only when a voice command runs —
  and one warning per session if the microphone goes quiet underneath you. Start and stop are
  usually driven by the shortcut while another application has focus, which is exactly when
  Cloudict's own status line cannot be seen.

## [3.0.1] – 2026-08-20

Four things that worked in 2.x and did not survive the move to Avalonia in 3.0.0.

### Fixed
- **The start/stop shortcut needed pressing twice.** `Ctrl+Alt+A` opened the helper browser on the
  first press and only started the microphone on the second. The browser was being reported ready
  as soon as the document finished loading, but Google Translate is a single-page app that builds
  its controls afterwards — the voice button did not exist yet, so activating it failed silently
  and the second press worked only because the page had caught up. Cloudict now waits for the voice
  button itself. One press takes about nine seconds on a cold start, and does the whole job.

### Added
- **The microphone badge is back, redrawn.** A small always-on-top disc in the corner of the screen,
  teal with a microphone while listening and muted red with a slash through it when not. It carries
  the state in both colour and shape rather than colour alone, and it exists because the helper
  browser and whatever you are dictating into normally cover Cloudict's own window. It can be turned
  off in *Settings → General*.
- **Minimize to the system tray**, as a setting again, with the tray icon that goes with it.
  Clicking the icon brings the window back.
- **Desktop notifications when a voice command runs**, using each system's own mechanism: a tray
  balloon on Windows, `notify-send` on Linux, User Notifications on macOS. These have to come from
  the desktop rather than from Cloudict's window, because a voice command fires precisely while you
  are working in another application.
- **`CLOUDICT_DEBUG=1` writes a trace file** next to the logs. `Debug.WriteLine` is compiled out of
  release builds and a windowed application has no console on Windows, so until now there was no way
  to find out why the browser would not come up on someone else's machine.

## [3.0.0] – 2026-08-19

Cloudict now runs on **Linux and macOS** as well as Windows, from one codebase and with one
interface.

### Added
- **Linux support** — `.deb`, `.rpm` and an AppImage. Typing uses X11's XTEST where available and
  `ydotool` on Wayland, which has no injection API of its own. Global shortcuts use `XGrabKey`.
- **macOS support** — signed-ready `.dmg` for Apple Silicon and Intel. Typing uses Quartz events,
  global shortcuts use Carbon hot keys. Builds are currently unsigned; the install notes cover the
  Gatekeeper step and CI switches signing on as soon as credentials exist.
- **`cloudict --diagnose`** prints what the current system supports and where Chrome and the driver
  were found. On Linux "dictation types nothing" nearly always comes down to the session type or a
  missing helper, none of which is visible from the interface.
- **`cloudict --toggle` / `--start` / `--stop`** talk to the running instance. This is the supported
  way to get a system-wide shortcut on Wayland, where no application may claim a global key: bind
  one in the desktop's own settings and point it at `cloudict --toggle`.
- **A cross-platform CI matrix** builds and smoke-tests all three systems on every push, so a change
  that compiles only on Windows fails immediately.

### Changed
- **The interface moved from WPF to Avalonia.** WPF exists only on Windows; one Avalonia
  application now serves all three systems rather than maintaining a second interface per platform.
  The layout, palette and behaviour are unchanged.
- **The code is split into three projects.** `Cloudict.Core` holds the application logic with no UI
  framework and no operating-system calls, `Cloudict.Platform` holds every OS call behind
  interfaces chosen at runtime, and `Cloudict.App` is the interface. Core compiling on its own is
  what stops a platform-specific assumption leaking back in unnoticed.
- **Windows no longer requires administrator rights.** That bought one rare capability — typing
  into a window running as administrator — at the cost of a UAC prompt on every launch, and means
  nothing on Linux or macOS, where permissions govern this instead. Start Cloudict as administrator
  if you need it.
- **Settings moved to the per-user configuration directory** on every platform. The old location
  beside the executable only ever worked because the Windows build ran elevated; it is read-only
  under a Linux prefix and inside a macOS bundle. Existing files are migrated on first run, and the
  Windows installer rescues one from a pre-2.2.6 install before cleaning the folder.
- **Icons are vector rather than emoji.** A Linux system with no emoji font rendered every one of
  them as an empty box, and two were baked into the localized strings themselves.
- **Interface strings moved from WPF resource dictionaries to JSON inside Core**, so the same
  dictionary serves the interface, Core and the platform layer on every system. A test asserts the
  English and Persian sets contain exactly the same keys.
- Upgrading on Windows now clears the install folder first. 3.0 shares almost no file names with
  2.x, so an upgrade previously left the entire WPF runtime behind — 321 MB where 3.0 needs 153.
- Selenium Manager (17 MB of driver-downloading binaries for three platforms) is no longer shipped.
  Cloudict resolves the driver itself and hands Selenium an explicit path, precisely so nothing
  reaches for the network unasked.
- Targets **.NET 10 LTS**, supported to November 2028.

### Fixed
- **The desktop status light wrote to a log file on every microphone poll** — twice a second, about
  173,000 lines a day. On one machine that file had reached 1.4 GB. It now repaints only when the
  state actually changes and writes no log.
- Removed `AngleSharp`, `Polly`, `SharpZipLib`, `Microsoft.Extensions.DependencyInjection`,
  `System.Reactive.Windows.Forms`, `WebDriverManager` and `H.InputSimulator` — all referenced, none
  used.

### Known limitations
- **macOS is built and smoke-tested in CI but has not been run on real hardware.** Treat typing and
  the Accessibility prompt as unverified until someone runs it on a Mac.
- On Wayland without `ydotool`, Cloudict can only type into X11/XWayland windows. It says so rather
  than failing silently.
- macOS builds are unsigned until an Apple Developer Program membership exists.

## [2.3.1] – 2026-08-07

### Added
- **The app version is now visible in the UI** — as a small badge beside the logo in the main
  window and beside the heading in Settings, so it's obvious which build is running without
  digging into file properties. It is read from the assembly, so it can never disagree with the
  build.

### Changed
- **Both windows now fit laptop screens.** Settings opened at 950×1100 with a 700 px minimum
  height — taller than the usable area of a 1366×768 laptop, so its bottom (including the Save
  and Cancel buttons) was pushed off-screen. It now opens at 960×700 with a more compact header,
  and both windows shrink further to fit whatever display they open on.
- **The status bar no longer cuts messages in half.** It was a fixed 35 px single line, so longer
  updates were clipped. It now wraps onto additional lines as needed, keeps the full text in a
  tooltip, and the main window is slightly taller (820 px) to accommodate it.
- **The settings button now reads "Settings"** next to its gear icon instead of being an
  unlabelled square, in both interface languages.
- **The helper-browser button now carries its label inside the button**, next to the globe icon,
  rather than as loose text underneath it.

### Removed
- The **"Select speech engine" button** from the main window. Google Translate is the only active
  engine, and the choice is still available in *Settings → Speech Engine*.

## [2.2.6] – 2026-08-07

### Fixed
- **The browser can no longer fail to start because of a blocked download.** On a fresh install
  the app reported *“Error preparing the browser: The remote server returned an error: (403)
  Forbidden”* (or an SSL/connection error on some networks), and the browser button then failed
  with *“We couldn't prepare the browser.”* The cause was that Cloudict asked WebDriverManager
  to fetch ChromeDriver from Google's host on every startup — and that host
  (`storage.googleapis.com`) answers **403 Forbidden** in a number of regions, while others see
  the TLS handshake intercepted. The installer also deliberately excluded the driver, so a
  first run *always* depended on that download succeeding.

  The same download was re-triggered whenever Chrome auto-updated to a new major version, which
  is why machines that had worked fine for months suddenly broke without anything changing.

- **The installer now ships a ChromeDriver.** The app works offline from the moment it is
  installed — no download, no waiting on a slow connection, nothing to configure.

### Added
- **`BrowserProvisioner`** — resolves Chrome and its driver from disk first, and only touches
  the network as a last resort:
  1. Chrome is located via the Windows *App Paths* registry entries plus the usual install
     folders, so per-user and non-standard installs are found too.
  2. Every ChromeDriver on the machine is collected — the bundled one, Cloudict's own download
     cache, `%LOCALAPPDATA%\ChromeDriver`, Selenium's cache, and `PATH` — and the **newest
     driver matching the installed Chrome wins**. A driver you already had is never overwritten
     or downgraded by the bundled one.
  3. If Chrome is newer than every local driver, the matching driver is fetched **once** into
     `%LOCALAPPDATA%\Cloudict\Drivers` (never the install folder, so no elevation is needed).
     Mirrors are tried **before** Google's host.
  4. If even that is impossible, the closest available driver is used with ChromeDriver's build
     check disabled, so an offline machine still gets a working browser instead of an error.
- **`scripts\fetch-chromedriver.ps1`** — refreshes the bundled driver for a newer Chrome before
  cutting a release.

### Changed
- Failed browser startup no longer dead-ends: the button stays enabled and a click retries the
  whole resolution, so a machine that was offline at launch recovers without a restart.
- Missing Chrome and missing-driver situations now produce an actionable message
  (*“Google Chrome was not found… install it, then press the browser button again”*) instead of
  a raw exception string, in both English and Persian.
- Diagnostics written on a browser failure (`page_debug.html`, `error_screenshot.png`) now go to
  `%LOCALAPPDATA%\Cloudict\Diagnostics` instead of the install folder.
- Dropped the `WebDriverManager` dependency, and stopped shipping Selenium Manager's Linux and
  macOS binaries.

## [2.2.3] – 2026-06-29

### Changed
- **Cleaner main-window layout.** The two box titles (“Recognized text” / “Final text”) are
  now centered and no longer end with a colon, and the action buttons under each box are
  centered within the box.
- **Correct text alignment per interface language.** Text in the Recognized/Final boxes now
  aligns to the right in Persian and to the left in English (previously reversed), following
  the app's UI language.

## [2.2.4] – 2026-06-29

### Fixed
- **No more duplicate / from-scratch re-typing on microphone reset.** Under weak internet, or
  when speech arrived in the final moments before an automatic reset, the app could re-transfer
  everything it had already typed (or leftover text from Google Translate). The reset now:
  1. only fires when a word was actually transferred since the last reset (a pause with no new
     speech no longer triggers a reset that re-sends old text);
  2. **stops observing the Google Translate box first** — no reading, no transfer — before the
     reset begins;
  3. clears Google Translate's box and all word buffers during the reset, so nothing stale can
     be re-read or re-sent, then resumes cleanly.

### Changed
- **New default delays** tuned for reliability: text-processing 600 ms, word-by-word 700 ms
  (transfer-start 2000 ms and reset pause 3500 ms unchanged).
- **Expanded delay explanations** with clearer suggested ranges and explicit **internet-speed**
  guidance (slower/weaker connections need higher values), in English and Persian.

## [2.2.1.1] – 2026-06-29

### Fixed
- **Stop no longer wipes your text when you're using the app locally.** When live transfer
  is *off* (you want to read/copy the text inside Cloudict), pressing Stop now keeps the
  Final-text box intact. In live-transfer mode, the boxes still reset as before.
- **No more false “unsaved changes” prompt.** Closing Settings without changing anything no
  longer asks to confirm — the dirty flag is now a clean baseline after the window loads, so
  the prompt only appears after a real edit.

### Changed
- **Nicer delay tooltips.** Each delay in *Settings → Text Transfer Delays* now has a small
  ⓘ icon next to its title; hovering it opens a clean, rounded, app-font info card with the
  explanation (instead of a long one-line tooltip on the field).

## [2.2.1] – 2026-06-29

### Fixed
- **First two words no longer stick together during live typing.** The leading-space
  decision for each word is now made at send time (reading the up-to-date already-typed
  text), fixing a race where two words dispatched close together were typed with no space
  between them.

### Changed
- **Clearer delay settings.** Each field in *Settings → Text Transfer Delays* now has a
  detailed hover tooltip explaining what it does and *why* it exists (e.g. Google Translate
  revising words as you keep speaking) — in both English and Persian.
- **Documentation.** The README now presents Cloudict as free, Google-powered voice typing
  (like Gboard, but for any Windows app), emphasizes free typing via Google Translate,
  many-language support, and voice commands, and adds a “Tips for best results” section
  (don't minimize the helper browser; tune the delays to stay in sync).

## [2.2.0] – 2026-06-29

### Changed
- Unified the entire app — window titles, assembly metadata, documentation, and the
  published executable (`Cloudict.exe`) — under the **Cloudict** name, with titles in the
  `Cloudict │ …` format.
- Reworded the tagline/description from “any app” to **“anywhere”** (e.g. *“Speak to type
  anywhere”*) in both English and Persian.
- Cleaned the **default Google Translate selectors** so they no longer ship with
  language-specific (Persian) text-box labels; language-agnostic class/auto-detection is now
  the primary path.

### Added
- The personal **website is now a footer button** (globe icon + “Website / وب‌سایت”),
  alongside the GitHub and LinkedIn buttons.
- **In-app help for the Google Translate selectors**: each field now has an inline
  explanation, and a full “how to update these via Inspect Element” guide appears on hover.
- A polished **Windows installer** (Inno Setup) for distributing the final build —
  see [`installer/`](installer/).

### Fixed
- **Automatic microphone reset / re-activation.** The user-configured *Microphone button
  XPath* (Settings → Google Translate) was previously ignored — only built-in structural
  XPaths were tried, which break when Google changes its page and are not reliable across
  dictation languages. The configured selector is now tried **first**, so the microphone can
  be fixed for any language or page change directly from Settings, without recompiling.

## [2.1.0] – 2026

### Added
- Complete **glass / frameless UI redesign** for all windows, with a custom slim scrollbar
  and standardized typography.
- **Bilingual interface** — English by default, Persian selectable — with full RTL/LTR
  support, using the Inter (English) and Vazirmatn (Persian) fonts.
- **Speech-engine selection** scaffold (Google Translate active; others marked “coming
  soon”) and a **typing-language** selector that drives the Google Translate page.
- **Per-language voice commands** (Persian defaults, English defaults, extensible).

## [2.0.0] – 2026

### Changed
- **Open-source preparation:** relicensed under the **MIT License**, removed all
  licensing/activation code, and made the app free. English-first, bilingual documentation
  (`README.md` + `README.fa.md`).

