# Cloudict 3.2.17 verification

Date: 2026-12-07. Scope: recovery after network/IP changes, Google's consent page, broken or
truncated recognition, and dictation priority. Measured from a European (Italy) address, Chrome 158.

## What the live page does

| Observation | Result |
|---|---|
| First load without a consent cookie | 302 to `consent.google.com` (two page variants seen) |
| Load with `SOCS=CAI` preset | Translator directly, voice button present |
| Speech recognition with all cookies deleted from a loaded page | Still works: consent gates page loads, not recognition |
| Silence from the start | `no-speech` error 8 s after start; speech beginning before ~7.85 s is kept |
| Silence after speech | Clean end ~14 s after the last result |
| Page requests during 17 s of dictation | 14 translation (`MkEWBc`), 26 follow-up (`rPsWke`), ~33 telemetry |

Speech was fed to the page's own recognizer as a WebAudio track (`SpeechRecognition.start(track)`),
so nothing was spoken aloud; Chrome's fake-capture file did not reach the recognizer.

## End to end, real engine and session against the live page

| Scenario | Result |
|---|---|
| Open helper browser from a European address | No consent page; watch installed |
| Dictation | Full text received; translation and telemetry requests blocked while listening, resumed after Stop |
| Priority | Browser and driver processes AboveNormal (audio service included once the mic starts); Chrome's updater and the console host left alone |
| Network error mid-dictation, keep-listening **off** | Recovered in ~2 s, no auto-stop, words kept |
| Second failure in a row | Page reloaded, listening again in ~4 s |
| Third failure in a row | New helper browser, old driver gone, listening again in ~4.5 s |
| Helper Chrome killed while idle, then Start | New browser opened automatically, microphone on |
| Page redirected to the consent screen, then Start | Page reloaded with the cookie, microphone on |
| Page cut to three words mid-sentence | Detected; all 11 words Cloudict had read typed once, recognition restarted, no duplicates |
| Network-address change while idle / while dictating | Idle page reloaded and dictation worked on it / page left untouched |

The network-address change was triggered by invoking the engine's handler with a changed address
record, not by switching a real adapter. The Wi-Fi media streaming call returns S_OK on this machine
but it is on a wired connection, so its effect on Wi-Fi latency was not measured. The real IP-change
symptom could not be reproduced here; the recovery is built from the measured failure modes above.
Edge, macOS and Linux paths were compiled but not run. All 278 Core tests pass, 24 of them new.

# Cloudict 3.2.16 verification

Date: 2026-11-06. Scope: Windows upgrade shutdown, plus the verified microphone corrections below.

## Windows installer shutdown

The existing async window-close handler cancels the first close while audio/browser cleanup
finishes. Avalonia propagates that cancellation to Windows' shutdown query; Inno Setup treats
the resulting Restart Manager failure as a reason to show Retry, even though Cloudict is already
exiting. This was reproduced with the actual MainWindow/lifetime and a delayed browser cleanup:
the previous installer required one Retry before completing successfully.

The installer now closes the matching installed Cloudict executable normally in `PrepareToInstall`
and waits for its process to exit before any migration or file cleanup. It checks the full executable
path, keeps process handles to avoid PID-reuse races, includes tray-hidden main windows, and never
force-terminates the application. If closure is declined or does not finish within 60 seconds,
preparation stops before file replacement. Restart Manager remains available for other file locks.

Integration checks used a separate install directory and test installer identity, no shortcuts,
and the real Cloudict MainWindow with isolated settings and 1.8-second simulated browser cleanup:

| Scenario | Result |
|---|---|
| Previous installer, running app | One Retry required; installation then succeeded |
| Updated installer, visible app | One close confirmation, no Retry, exit code 0 |
| Updated installer, tray-hidden app | One close confirmation, no Retry, exit code 0 |
| Close declined | App left running; preparation stopped before deleting files |
| Cloudict running from another path | Other process left running; installation succeeded |
| Silent upgrade with running app | No close prompt or Retry; app exited and installation succeeded |

Visible/tray/declined-close cases were also checked through the interactive wizard. Silent mode
keeps Inno's automatic-close behavior; `/NOCLOSEAPPLICATIONS` stops preparation with the app left
running. The temporary fixture disables directory-exists warnings for its unregistered test folder.

The timeout is a bounded fallback; a full 60-second hung-process scenario was not part of this
integration run. Existing installed user files/settings were not used as the test installation.
The change is installer-only; the runtime shutdown and dictation code remain those verified in
3.2.14. Native package builds and the complete Core suite run in the release workflow.

Implementation references: [Inno preparation event](https://jrsoftware.org/ishelp/topic_scriptevents.htm),
[Inno shutdown handling](https://github.com/jrsoftware/issrc/blob/main/Projects/Src/Setup.Install.HelperFunc.pas),
[Avalonia 11.2.3 shutdown](https://github.com/AvaloniaUI/Avalonia/blob/11.2.3/src/Avalonia.Controls/ApplicationLifetimes/ClassicDesktopStyleApplicationLifetime.cs).

---

# Previous verification: Cloudict 3.2.14

Date: 2026-11-06. Scope: restore normal dictation resets independently of the keep-listening option.

Version 3.2.13 incorrectly made normal pause/continuous-run resets conditional on
`KeepMicrophoneActive`. That changed typing behavior when the option was off. The two normal
reset-trigger methods are restored to their 3.2.12 behavior; only resets explicitly requested to
recover a page-stopped microphone consult the option, including cancellation during their retries.
Turning the option off does not stop dictation or interrupt an ordinary reset already in progress.

## Regression and browser checks

- **254 Core tests passed** in Release configuration. Self-contained win-x64 publishing and
  local Inno Setup compilation succeeded; the executable and installer metadata report 3.2.14.
- Repeated phrases with pending words flush once and reset normally with keep-listening both on
  and off, in both buffered and live-transfer modes. Only a subsequent page-owned microphone stop
  produces different behavior: recover with the option on, leave stopped with it off.
- Long-dictation limits, normal reset retries, Stop during reset and failure reporting work in
  both modes. Switching the option off during an ordinary reset or its retry does not cancel it.
- Voice commands spanning repeated pause resets execute once in order in both modes, including
  Enter, punctuation and Ctrl+Alt+S. Existing spacing, command and settings-transfer tests remain
  included in the complete Core suite.
- Real Chrome / Google Translate check with a synthetic audio device and injected source text:
  normal pause flush/reset restarted the actual microphone with the option off and on. Clicking
  the site's real voice toggle off was left stopped with the option off and recovered with it on.
  The transferred text was unchanged, and explicit Stop left the microphone off in both cases.
  This uses the real engine and page state; it does not establish natural-speech accuracy or a
  multi-hour idle/endurance result.
- Existing settings/command backup behavior and window layouts are retained. Tooltip and mode
  status messages now explicitly distinguish keep-alive from normal dictation resets.

The release uses the existing native package matrix and installer-version validation. The
pre-existing dependency warnings and broader verification limits recorded below still apply.

---

# Previous verification: Cloudict 3.2.13

**Superseded behavior:** the 3.2.13 checks below included the incorrect expectation that disabling
keep-listening should suppress normal resets. Version 3.2.14 replaces that expectation and restores
the normal reset behavior in both modes, as described above.

Date: 2026-11-06. Scope: optional continuous listening, portable settings and voice commands,
recognized-text controls, and refreshed English/Persian screenshots.

- **240 Core tests passed** in Release configuration. New coverage checks manual listening in
  buffered/live modes, final-tail transfer exactly once without clearing the source, no automatic
  pause/continuous-run resets when disabled, and disabling continuous listening during a browser
  reset or start retry. Existing continuous-recovery, Stop, spacing and command regressions remain included.
- Full settings and all saved command languages round-trip without modifying their source.
  Separate command imports preserve unrelated settings/languages, including intentionally empty
  sets and disabled commands. Legacy commands migrate on a copy. Invalid JSON, incompatible
  format/version, duplicate properties, trailing documents, oversized files, invalid settings,
  null commands and unsupported key commands are rejected.
- Saving an imported configuration preserves exact selector lists and writes the previous
  configuration to the existing rollback backup. Deserialization replaces initialized lists,
  preventing default selectors from accumulating on every load.
- Actual Windows English/Persian windows passed minimum-size layout checks: main 470×560,
  settings 820×520 and editor 600×460. The new down-arrow and listening switch have localized
  accessible names. The command grid retains usable height; its actions scroll into view above
  the settings footer. The backup tab scrolls at the minimum size.
- The real settings-window export/import handlers were exercised with a controlled picker result
  and native Windows storage-file streams: export includes unsaved edits without applying them,
  imported main-window options survive Save/reload, invalid/cancelled imports retain the draft,
  and closing without Save discards imported settings. This checks the app's file workflow;
  interactive navigation of the platform's file-picker dialog was not automated.
- **20 real Windows captures** (10 per interface language) were refreshed from isolated example
  settings, including the new Backup tab and updated command controls. No transfer-delay
  screenshot is included. The main, Backup and command layouts were visually reviewed.
- The release workflow builds native Windows, Linux and both macOS architectures, validates the
  Windows installer filename/embedded version, and uploads packages to a draft release before
  public publication.
- Local self-contained win-x64 publishing and Inno Setup compilation succeeded. Both
  `Cloudict.exe --version` and the generated `Cloudict-3.2.13-Setup.exe` metadata report 3.2.13.

Continuous listening defaults on to preserve existing behavior; turning it off is remembered.
Full imports are staged until Save; restart after saving for every imported option to take effect.
Browser profiles and OS permissions are configured separately. Local UI checks were on Windows;
the multi-hour speech and pre-existing dependency limitations below still apply. There was no new
multi-hour microphone endurance run in this update.

---

# Previous verification: Cloudict 3.2.12

Date: 2026-11-04. Scope: intermittent recognition stops, retained microphone capture, initial
spacing in browser editors, multi-modifier voice commands, bilingual documentation and packages.

## Findings and changes

The former Windows UI microphone watch treated three negative machine-wide WASAPI samples as a
reason to call Stop. It did not flush the pending source text or attempt recovery. This is a code
path matching the reported symptoms; no trace from the user's original incidents was available,
so it is not proof that every incident had the same cause. The watch is replaced by page-state
checks in Core and a bounded recovery through the existing serialized flush/reset path.

The engine previously reported a successful Start after clicking even when the page remained off.
Start now verifies the listening state. Explicit Stop also revokes capture permission for the
helper's Google Translate origin, and Start restores it. A browser stream can outlive the site's
button state, so checking that button alone is insufficient to establish resource release.

In a real Chrome contenteditable field, UI Automation reported U+200F and U+200B before the caret
in otherwise empty fields. Both previously required a leading space. The caret probe now walks
past layout markers; the spacing decision also excludes them. Actual whitespace and Persian
U+200C/U+200D joiners keep their existing behavior. This is a limited fix for demonstrated markers,
not a rewrite of caret inference for every VS Code extension. Some contenteditable providers omit
trailing line breaks in their accessibility ranges; that separate case remains unproven here.

The parser and native injectors already supported multiple modifiers. The editor now exposes
independent checkboxes and a main-key selector, avoiding global-shortcut interception while
defining a command. The existing saved format is unchanged.

## Verification performed

- Baseline: 191 tests passed before changes.
- Updated Core suite: **214 tests passed**, including page loss with pending words, recovery before
  speech, transient and unknown states, retry exhaustion, Stop during recovery, no duplicate
  transfer, multi-modifier command execution and invisible-marker spacing.
- A Stop shortcut delivered during a quick-transfer flush prevents both the later text and later
  key commands in that flush from running. Recovery with pending words is tested in both live
  injection and buffered-output modes.
- Windows Release build and self-contained win-x64 publish succeeded. `--version` reports 3.2.12;
  `--diagnose` resolves the bundled 156 driver against installed Chrome 156.
- With a real Google Translate page in Chrome 156 and a synthetic audio device, a `getUserMedia`
  stream was `live` while the page's voice button was off. Stop made its track `ended`; Start
  restored permission to `granted` and the page to listening. Stop preserved test source text.
- Chrome UI Automation probes: empty, direction-marker-only and zero-width-only fields report
  whitespace/start after the change; Persian and Latin word endings still report their actual
  last character. Probes are read-only and do not move the selection or clipboard.
- A native Windows multi-modifier command produced one registered `Ctrl+Alt+Shift+F12` event and
  released its modifiers. The exact `Ctrl+Alt+S` chord is covered through the parser, session and
  real editor. Its native registration was already reserved on the test desktop, so another
  application's reservation was left alone.
- The real English and Persian command editors selected, saved and reloaded `Ctrl+Alt+S` correctly.
  Screenshots were captured from running application windows with isolated sample settings, then
  visually reviewed. No transfer-delay tab is included in the guide.

## Limits and pre-existing findings

No multi-hour reproduction of the user's original incident or visual observation of their Windows
privacy indicator was available. The stream-ending check verifies capture release by the helper;
another application's capture or Windows' delayed indicator refresh is outside that check.
Linux/macOS packages use the repository's existing native GitHub Actions jobs; local interactive
verification was on Windows. System-audio routing behavior and the user's saved settings were not
changed by this update.

The existing build emits NU1510 (redundant Registry reference), CS0067 (an unused notifier event),
and AVLN3001 (views with parameterized constructors). It also reports **NU1903** for the existing
transitive `Tmds.DBus.Protocol` 0.20.0 dependency used by Avalonia's Linux integration. That existing
dependency issue is **not fixed in this release**; no claim of a security-clean dependency audit
is made. See the [advisory and patched versions](https://github.com/advisories/GHSA-xrw6-gwf8-vvr9).

## Rollback

Reinstall 3.2.8 from the existing release if needed. There is no settings schema migration in
3.2.10; existing commands keep the same format. A multi-modifier command is understood by 3.2.8's
existing parser as well. The previous release and tag remain available.


## Interface follow-up

The final public build includes the [interface review](UI-REVIEW.md), normal/minimum-window checks, refreshed captures and the same 214-test regression suite. Intermediate build tags were retained without publishing their releases.


## Installer version check

The Windows installer previously contained a hard-coded 3.2.8 version. It now derives its version from the actual published app host. CI checks both the expected installer filename and its executable version metadata before uploading. Local Inno Setup compilation verifies this independently of the application build.
