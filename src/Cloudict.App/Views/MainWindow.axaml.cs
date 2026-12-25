using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Cloudict.Abstractions;
using Cloudict.App.Services;
using Cloudict.Services;
using Cloudict.Speech;
using Cloudict.Speech.Offline;

namespace Cloudict.App.Views
{
    /// <summary>
    /// The main window.
    ///
    /// <para>Deliberately thin compared with its 3,600-line WPF predecessor. Recognition, timing and
    /// text transfer now live in <see cref="DictationSession"/> and <see cref="GoogleTranslateEngine"/>
    /// in Core; this class only shows state and forwards clicks. That is what makes the same
    /// behaviour available on three operating systems instead of one.</para>
    /// </summary>
    public partial class MainWindow : Window, IDictationOutput
    {
        private readonly GoogleTranslateEngine _engine;
        private readonly OfflineSpeechEngine _offline;
        private readonly DictationSession _session;
        private readonly GlobalShortcuts _shortcuts;

        private AppSettings _settings;
        private VoiceCommandManager _commandManager;
        private bool _closing;

        private StatusIndicatorWindow _indicator;
        private TrayIcon _trayIcon;

        private bool _micLossAnnounced;

        public MainWindow()
        {
            InitializeComponent();

            WindowSizing.FitToWorkArea(this, 520, 820);
            TxtVersion.Text = AppInfo.DisplayVersion;

            _settings = AppServices.Settings.LoadSettings();

            _engine = new GoogleTranslateEngine(AppServices.Browser, () => _settings)
            {
                Priority = AppServices.Platform.SpeechPriority
            };
            _engine.StatusChanged += OnEngineStatus;
            _engine.BrowserOpenChanged += OnBrowserOpenChanged;

            _offline = new OfflineSpeechEngine(AppServices.SpeechModels, AppServices.SpeechEnginePath, () => _settings)
            {
                Priority = AppServices.Platform.SpeechPriority
            };
            _offline.StatusChanged += OnEngineStatus;
            _offline.LiveTextChanged += OnLiveTextChanged;
            AppServices.SpeechModels.Changed += OnSpeechModelsChanged;

            // One session for whichever engine is chosen in Settings.
            var speech = new SwitchingSpeechEngine(() => Offline ? _offline : _engine);
            _session = new DictationSession(speech, AppServices.Platform.TextInjector, () => _settings, this);
            _session.StatusChanged += OnEngineStatus;
            _session.RecognizedTextChanged += OnRecognizedTextChanged;
            _session.CommandExecuted += OnCommandExecuted;

            _shortcuts = new GlobalShortcuts(AppServices.Platform.GlobalHotkeys);

            AppServices.UserMessage += OnUserMessage;
            SingleInstance.CommandReceived += OnInstanceCommand;

            // A voice command fires while the user is working in another application, so the
            // feedback has to come from the desktop rather than from a window they cannot see.
            _session.CommandExecuted += OnCommandNotification;

            _session.AutoStopped += OnSessionAutoStopped;
            _session.SystemResumed += (_, _) => Dispatcher.UIThread.Post(async () => await RecoverFromSleepAsync());

            // Lets the first word after a pause know whether the field already ends in a space.
            _session.CaretContext = AppServices.Platform.CaretContext;

            Opened += OnOpened;
            Closing += OnClosing;
            PropertyChanged += OnWindowPropertyChanged;

            SetStatus(Loc.Get("Main_Ready"));
        }


        /// <summary>Whether speech is recognized on this computer rather than through Google Translate.</summary>
        private bool Offline => SpeechEngines.IsOffline(_settings?.SpeechEngine);

        #region Lifecycle

        private bool _started;

        /// <summary>
        /// Everything that has to happen once, when the window first appears.
        ///
        /// <para>Once — and that needs saying, because Avalonia raises <c>Opened</c> again every time
        /// a hidden window is shown (its <c>Hide()</c> resets the window's "shown" state). Restoring
        /// from the tray therefore ran all of this a second and third time: on macOS each run added
        /// another icon to the menu bar — three after a few restores — and on every system it started
        /// another microphone watch and wake watch, re-registered the shortcuts, switched system audio
        /// back off and reopened a helper browser the user had closed.</para>
        /// </summary>
        private void OnOpened(object sender, EventArgs e) => StartUp();

        /// <summary>
        /// Starts Cloudict without showing its window, as when it is started with the computer: the
        /// shortcuts, the tray icon and the badge are there, and the window waits in the tray.
        /// </summary>
        public void StartInTray()
        {
            ShowInTaskbar = false;
            StartUp();
        }

        private void StartUp()
        {
            if (_started) return;
            _started = true;

            // Before anything else touches audio: if a previous run was killed while the machine's
            // recording device was switched over, put it back.
            try { AppServices.Platform.AudioRouting?.RecoverInterruptedSession(); }
            catch (Exception ex) { Debug.WriteLine($"[MainWindow] audio recovery: {ex.Message}"); }

            ReloadCommands();
            RegisterShortcuts();
            SetUpTray();
            ListenForQuit();
            RefreshAutoStart();
            ShowIndicator();
            ReportPlatformLimitations();
            RestoreLiveTransfer();
            ResetSystemAudio();
            ReflectEngine();
            OpenBrowserOnStartup();
            PreloadOfflineModel();
            CheckForUpdate();
            StartWakeWatch();
            ListenForReopen();
            CheckTypingPermissionAtStartup();
        }

        /// <summary>
        /// Brings the window back when the Dock icon is clicked (macOS). macOS sends "reopen" for
        /// that click; without an answer, a Cloudict whose window was closed into the menu bar showed
        /// nothing at all when its Dock icon was clicked.
        /// </summary>
        private void ListenForReopen()
        {
            try
            {
                if (Application.Current?.TryGetFeature(typeof(Avalonia.Controls.ApplicationLifetimes.IActivatableLifetime))
                    is Avalonia.Controls.ApplicationLifetimes.IActivatableLifetime lifetime)
                {
                    lifetime.Activated += (_, args) =>
                    {
                        if (args.Kind == Avalonia.Controls.ApplicationLifetimes.ActivationKind.Reopen)
                            Dispatcher.UIThread.Post(RestoreFromTray);
                    };
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] reopen events unavailable: {ex.Message}");
            }
        }

        #region Typing permission (macOS)

        private bool _permissionDialogOpen;

        /// <summary>
        /// On macOS, typing into other applications needs the user's Accessibility approval, and
        /// without it every word is silently discarded. A line in the status bar is gone before
        /// anyone reads it, so this is a window that explains it properly — shown when transfer to
        /// the cursor is switched on, when dictation starts with it on, and once at startup if it
        /// was left on. It closes by itself the moment macOS confirms the permission.
        /// </summary>
        private async Task EnsureTypingPermissionAsync()
        {
            if (!OperatingSystem.IsMacOS() || _permissionDialogOpen) return;

            var injector = AppServices.Platform.TextInjector;
            try { injector.Refresh(); } catch (Exception ex) { Debug.WriteLine(ex.Message); }
            if (injector.IsAvailable) return;

            _permissionDialogOpen = true;
            try
            {
                if (!IsVisible || WindowState == WindowState.Minimized) RestoreFromTray();

                var dialog = new AccessibilityPermissionDialog(injector);
                await dialog.ShowDialog(this);

                if (dialog.Granted) SetStatus(Loc.Get("Access_Granted"));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] permission dialog: {ex.Message}");
            }
            finally
            {
                _permissionDialogOpen = false;
            }
        }

        private void CheckTypingPermissionAtStartup()
        {
            if (!OperatingSystem.IsMacOS() || !_session.IsLiveTransfer) return;

            // After the window has settled, so the dialog has something to sit on.
            DispatcherTimer.RunOnce(async () => await EnsureTypingPermissionAsync(), TimeSpan.FromSeconds(2));
        }

        #endregion

        #region Sleep and hibernation

        private CancellationTokenSource _wakeWatch;
        private bool _recovering;
        private DateTime _lastRecovery = DateTime.MinValue;

        /// <summary>
        /// Watches for the machine waking from sleep or hibernation while dictation is <em>not</em>
        /// running. A running session notices for itself, from inside its own loops; this covers the
        /// helper browser left open and idle, whose page goes just as stale over a sleep.
        /// </summary>
        private void StartWakeWatch()
        {
            _wakeWatch = new CancellationTokenSource();
            var token = _wakeWatch.Token;

            _ = Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        if (await SuspendDetector.DelayAsync(TimeSpan.FromSeconds(2), token))
                            Dispatcher.UIThread.Post(async () => await RecoverFromSleepAsync());
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex) { Debug.WriteLine($"[MainWindow] wake watch: {ex.Message}"); }
                }
            }, token);
        }

        /// <summary>
        /// Puts Cloudict back in the state a fresh start would leave it in, after the machine woke.
        ///
        /// <para>This is exactly what restarting the application used to achieve, which until now
        /// was the only cure: after hibernation the helper Chrome's microphone stream and its link to
        /// Google are dead, and the page and the record of typed words disagree, so dictation typed
        /// old and new words interleaved. Dictation is stopped, system audio is handed back to the
        /// microphone, and the helper browser — if it was open — is closed and opened afresh.</para>
        ///
        /// <para>Dictation is deliberately not switched back on by itself. A microphone that comes
        /// alive on its own the moment a laptop is opened is not something anyone should have to
        /// discover; the user presses start, as after any launch.</para>
        /// </summary>
        private async Task RecoverFromSleepAsync()
        {
            // The session and the watch both notice the same wake; it is handled once.
            if (_closing || _recovering) return;
            if (DateTime.UtcNow - _lastRecovery < TimeSpan.FromSeconds(30)) return;

            _recovering = true;
            _lastRecovery = DateTime.UtcNow;

            var wasRunning = _session.IsRunning;
            var browserWasOpen = _engine.IsBrowserOpen;

            // Nothing was open, so nothing went stale — and saying "restarted" would be untrue.
            if (!wasRunning && !browserWasOpen)
            {
                _recovering = false;
                return;
            }

            DiagnosticLog.Write("MainWindow", $"woke from sleep (dictation {(wasRunning ? "on" : "off")}, browser {(browserWasOpen ? "open" : "closed")}); restarting");
            SetStatus(Loc.Get("Main_St_ResumedRestarting"));
            BtnHelperBrowser.IsEnabled = false;

            try
            {
                try { await StopDictationAsync(notify: false).WaitAsync(TimeSpan.FromSeconds(15)); }
                catch (Exception ex) { Debug.WriteLine($"[MainWindow] stop after wake: {ex.Message}"); }

                var routing = AppServices.Platform.AudioRouting;
                if (routing?.IsActive == true)
                {
                    try { routing.Disable(); }
                    catch (Exception ex) { Debug.WriteLine($"[MainWindow] system audio after wake: {ex.Message}"); }
                    ApplySystemAudioState(false);
                }

                if (browserWasOpen)
                {
                    try { await _engine.CloseBrowserAsync().WaitAsync(TimeSpan.FromSeconds(20)); }
                    catch (Exception ex) { Debug.WriteLine($"[MainWindow] close after wake: {ex.Message}"); }

                    await _engine.OpenBrowserAsync();
                }

                SetStatus(Loc.Get(wasRunning ? "Main_St_ResumedPressStart" : "Main_St_ResumedReady"));
                if (wasRunning) Notify(Loc.Get("Notify_ResumedStopped"));
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_St_OpenBrowserErrorPrefix") + ex.Message);
            }
            finally
            {
                BtnHelperBrowser.IsEnabled = true;
                _recovering = false;
                ReflectRunningState();
            }
        }

        #endregion

        /// <summary>
        /// Asks whether a newer release exists — at every launch, and again once a day for as long
        /// as the window stays open — and says so in a bar if one does.
        ///
        /// <para>At every launch rather than once a day. The first version of this kept a
        /// once-a-day gate, and it produced exactly the wrong experience: someone opened Cloudict,
        /// a release went out an hour later, they opened it again and saw nothing until the
        /// following day. One small request per launch costs nothing, and the daily timer covers
        /// the other habit, which is leaving Cloudict in the tray for a week.</para>
        ///
        /// <para>Read-only and entirely optional: it reports and links, and never downloads or
        /// installs anything. Failure is silent by design — Cloudict is used behind restrictive
        /// networks, and a check that cannot reach GitHub must be indistinguishable from one that
        /// found nothing.</para>
        /// </summary>
        private void CheckForUpdate()
        {
            if (_settings?.CheckForUpdates != true) return;

            RunUpdateCheck(TimeSpan.FromSeconds(12));

            if (_updateTimer == null)
            {
                _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(24) };
                _updateTimer.Tick += (_, _) =>
                {
                    if (_settings?.CheckForUpdates == true && !UpdateBar.IsVisible)
                        RunUpdateCheck(TimeSpan.Zero);
                };
                _updateTimer.Start();
            }
        }

        private DispatcherTimer _updateTimer;

        private void RunUpdateCheck(TimeSpan delay)
        {
            _ = Task.Run(async () =>
            {
                // At launch, well after the browser starts, so the two never compete for a cold start.
                if (delay > TimeSpan.Zero) await Task.Delay(delay);

                var update = await new UpdateChecker().CheckAsync();

                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        _settings.LastUpdateCheck = DateTime.Now;
                        AppServices.Settings.SaveSettings(_settings);

                        if (update == null) return;
                        if (string.Equals(update.Version, _settings.SkippedUpdateVersion, StringComparison.Ordinal)) return;

                        ShowUpdateBar(update);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[MainWindow] update notice: {ex.Message}");
                    }
                });
            });
        }

        private UpdateInfo _availableUpdate;

        private void ShowUpdateBar(UpdateInfo update)
        {
            _availableUpdate = update;

            TxtUpdate.Text = Loc.Get("Update_Available", update.Version, AppInfo.Version);

            // A direct link when the release carries something this machine can install, and the
            // release page when it does not — better than handing someone the wrong architecture.
            BtnUpdate.Content = Loc.Get(update.DownloadUrl != null ? "Update_Download" : "Update_Open");
            UpdateBar.IsVisible = true;
        }

        private void OnUpdateClick(object sender, RoutedEventArgs e)
        {
            var target = _availableUpdate?.DownloadUrl
                         ?? _availableUpdate?.ReleaseUrl
                         ?? UpdateChecker.ReleasesPage;

            try
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_OpenLinkError", ex.Message));
            }
        }

        /// <summary>Passes over this version, so the bar does not reappear until the next one.</summary>
        private void OnUpdateLaterClick(object sender, RoutedEventArgs e)
        {
            UpdateBar.IsVisible = false;

            if (_settings == null || _availableUpdate == null) return;

            try
            {
                _settings.SkippedUpdateVersion = _availableUpdate.Version;
                AppServices.Settings.SaveSettings(_settings);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] could not remember the skipped version: {ex.Message}");
            }
        }

        /// <summary>
        /// System audio always starts off.
        ///
        /// <para>Deliberately not remembered across runs, unlike live transfer. Switching it on
        /// changes a machine-wide Windows setting, and re-arming that at every launch — without the
        /// user asking for it — is both surprising and indistinguishable from "the setting never
        /// went back", which is exactly how it looked. A mode that reaches outside the application
        /// should be entered on purpose, every time.</para>
        /// </summary>
        private void ResetSystemAudio()
        {
            BtnSystemAudio.IsChecked = false;
            _indicator?.SetListeningToSystemAudio(false);
        }

        /// <summary>Brings back the live-transfer choice from the last run.</summary>
        private void RestoreLiveTransfer()
        {
            _session.IsLiveTransfer = _settings?.LiveTransferEnabled == true;
            BtnLiveTransfer.IsChecked = _session.IsLiveTransfer;
            BtnKeepMicrophone.IsChecked = _settings?.KeepMicrophoneActive == true;
            ApplyFinalTextAvailability();
        }

        /// <summary>
        /// Fades and locks the final-text box while live transfer is on, so it is plain at a glance
        /// that words are going elsewhere. Only its title and text area; the mode switches below stay
        /// usable, since one of them is how this is undone.
        /// </summary>
        private void ApplyFinalTextAvailability()
        {
            var usable = !_session.IsLiveTransfer;

            FinalTextArea.IsEnabled = usable;
            FinalTextArea.Opacity = usable ? 1.0 : 0.38;
            TxtFinalLabel.Opacity = usable ? 1.0 : 0.45;
        }

        /// <summary>
        /// Opens the helper browser as the window comes up, unless the user has turned that off.
        ///
        /// <para>Deliberately not awaited: the browser takes several seconds to start and the window
        /// has to be usable in the meantime. The button is disabled while it happens, and the same
        /// lock that serialises a manual open covers this one, so pressing start during the launch
        /// waits for it rather than racing it.</para>
        /// </summary>
        private void OpenBrowserOnStartup()
        {
            if (Offline || _settings?.OpenBrowserOnStartup != true) return;

            _ = Task.Run(async () =>
            {
                try
                {
                    // A moment's grace before launching Chrome. Starting a browser in the same
                    // breath as the window is what made this the least reliable part of a cold
                    // start — most visibly just after a reboot, when Cloudict can be up before the
                    // network is, and the page then loads as an error.
                    await Task.Delay(TimeSpan.FromMilliseconds(1200));
                    if (Offline) return;

                    await Dispatcher.UIThread.InvokeAsync(() => BtnHelperBrowser.IsEnabled = false);
                    await _engine.OpenBrowserAsync();
                }
                catch (Exception ex)
                {
                    Dispatcher.UIThread.Post(() =>
                        SetStatus(Loc.Get("Main_St_OpenBrowserErrorPrefix") + ex.Message));
                }
                finally
                {
                    Dispatcher.UIThread.Post(() => BtnHelperBrowser.IsEnabled = true);
                }
            });
        }

        #region Offline engine

        /// <summary>
        /// Shows what belongs to the chosen engine: the helper browser's button, or — offline —
        /// the language model's download the first time, and a line saying where speech is heard.
        /// </summary>
        private void ReflectEngine()
        {
            var offline = Offline;
            var model = OfflineModels.Active(_settings);
            var installed = offline && AppServices.SpeechModels.IsInstalled(model?.File);

            BtnHelperBrowser.IsVisible = !offline;
            BtnKeepMicrophone.IsVisible = !offline;     // the offline microphone never stops by itself

            TxtOfflineInfo.IsVisible = installed;
            if (installed)
                TxtOfflineInfo.Text = Loc.Get("Main_OfflineEngine", DictationLanguages.ModelName(_settings.TypingLanguage, model));

            ModelBar.IsVisible = offline && !installed;
            if (offline) MainModelPanel.Show(_settings.TypingLanguage, model);
        }

        private bool IsActiveModelInstalled => AppServices.SpeechModels.IsInstalled(OfflineModels.Active(_settings)?.File);

        /// <summary>Loads the language model in the background, so that Start is immediate.</summary>
        private void PreloadOfflineModel()
        {
            if (!Offline || _session.IsRunning || !IsActiveModelInstalled) return;

            _ = Task.Run(async () =>
            {
                try { await _offline.OpenBrowserAsync(); }
                catch (Exception ex) { Debug.WriteLine($"[MainWindow] offline preload: {ex.Message}"); }
            });
        }

        private void OnSpeechModelsChanged(object sender, EventArgs e) =>
            Dispatcher.UIThread.Post(() =>
            {
                ReflectEngine();
                PreloadOfflineModel();
            });

        private ModelShortcut _nextModel;
        private bool _switchingModel;

        /// <summary>
        /// A model's shortcut was pressed: from here on, speech goes through that model. What was said
        /// so far is typed first, by the model that heard it, and the microphone is on afterwards —
        /// pressing the shortcut is all it takes to go on speaking.
        /// </summary>
        private async Task SwitchModelAsync(ModelShortcut shortcut)
        {
            // Pressed again while a switch is under way: the last one pressed is the one wanted.
            _nextModel = shortcut;
            if (_switchingModel) return;
            _switchingModel = true;

            try
            {
                while (_nextModel is { } wanted && !_closing)
                {
                    _nextModel = null;

                    var model = OfflineModels.Find(wanted.Language, wanted.Model);
                    var name = DictationLanguages.ModelName(wanted.Language, model);
                    if (!AppServices.SpeechModels.IsInstalled(model?.File))
                    {
                        SetStatus(Loc.Get("Main_St_ModelNotDownloaded", name));
                        Notify(Loc.Get("Main_St_ModelNotDownloaded", name));
                        continue;
                    }

                    var current = _settings.TypingLanguage == wanted.Language && OfflineModels.Active(_settings) == model;
                    if (!current)
                    {
                        if (_session.IsRunning)
                        {
                            // Closing the microphone settles the last words, so none is lost.
                            await _offline.StopListeningAsync();
                            await SendAllAsync();
                            await StopDictationAsync(notify: false);
                        }

                        _settings.TypingLanguage = wanted.Language;
                        _settings.ChooseOfflineModel(wanted.Language, model.Id);
                        AppServices.Settings.SaveSettings(_settings);
                        ReloadCommands();
                        ReflectEngine();
                    }

                    if (!_session.IsRunning) await StartDictationAsync(notify: false);
                    if (!_session.IsRunning) continue;      // StartDictationAsync has said why

                    SetStatus(Loc.Get("Main_St_ModelActive", name));
                    Notify(Loc.Get("Main_St_ModelActive", name));
                }
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_St_MicEnableErrorPrefix") + ex.Message);
            }
            finally
            {
                _switchingModel = false;
            }
        }

        /// <summary>Releases what the other engine was using and prepares the newly chosen one.</summary>
        private async Task ApplyEngineAsync()
        {
            ReflectEngine();

            if (Offline)
            {
                if (_engine.IsBrowserOpen) await _engine.CloseBrowserAsync();
                PreloadOfflineModel();
            }
            else
            {
                await _offline.CloseAsync();
                OpenBrowserOnStartup();
            }
        }

        #endregion

        /// <summary>
        /// Shows the corner badge that reports whether the microphone is live. Cloudict's own window
        /// is normally covered by the helper browser and whatever the user is dictating into, so
        /// without this there is no way to tell at a glance.
        /// </summary>
        private void ShowIndicator()
        {
            try
            {
                if (_settings?.ShowStatusIndicator == false)
                {
                    _indicator?.Hide();
                    return;
                }

                if (_indicator == null)
                {
                    _indicator = new StatusIndicatorWindow();

                    // On when off, off when on — without a desktop notification, which Windows
                    // would draw over the badge itself (see StartDictationAsync).
                    _indicator.Clicked += async (_, _) => await ToggleDictationAsync(notify: false);
                }
                _indicator.Show();
                _indicator.SetActive(_session.IsRunning);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] status indicator unavailable: {ex.Message}");
            }
        }

        /// <summary>
        /// Sets up the tray presence.
        ///
        /// <para>Windows supplies its own through the platform layer, because a balloon notification
        /// there is only shown on behalf of a registered tray icon - so whatever notifies must also
        /// own the icon, and creating a second one here is what produced the stray blue information
        /// icon in 2.x. Elsewhere the platform returns null and Avalonia's own tray icon is used.</para>
        /// </summary>
        private void SetUpTray()
        {
            var native = AppServices.Platform.TrayPresence;
            if (native != null)
            {
                native.Activated += (_, __) => Dispatcher.UIThread.Post(RestoreFromTray);
                native.SetTooltip("Cloudict");
                native.SetMenu(() => new[]
                {
                    new TrayMenuItem(Loc.Get("Tray_Show"), () => Dispatcher.UIThread.Post(RestoreFromTray)),
                    null,
                    new TrayMenuItem(DictationMenuText, () => Dispatcher.UIThread.Post(async () => await ToggleDictationAsync())),
                    new TrayMenuItem(Loc.Get("Tray_Settings"), () => Dispatcher.UIThread.Post(OpenSettingsFromTray)),
                    null,
                    new TrayMenuItem(Loc.Get("Tray_Quit"), () => Dispatcher.UIThread.Post(RequestExit))
                }, LocalizationManager.IsRightToLeft);
                return;
            }

            try
            {
                var show = new NativeMenuItem(Loc.Get("Tray_Show"));
                show.Click += (_, __) => Dispatcher.UIThread.Post(RestoreFromTray);

                _trayDictation = new NativeMenuItem(DictationMenuText);
                _trayDictation.Click += (_, __) => Dispatcher.UIThread.Post(async () => await ToggleDictationAsync());

                var settings = new NativeMenuItem(Loc.Get("Tray_Settings"));
                settings.Click += (_, __) => Dispatcher.UIThread.Post(OpenSettingsFromTray);

                var quit = new NativeMenuItem(Loc.Get("Tray_Quit"));
                quit.Click += (_, __) => Dispatcher.UIThread.Post(RequestExit);

                _trayIcon = new TrayIcon
                {
                    ToolTipText = "Cloudict",
                    IsVisible = true,
                    Menu = new NativeMenu
                    {
                        Items = { show, new NativeMenuItemSeparator(), _trayDictation, settings, new NativeMenuItemSeparator(), quit }
                    }
                };

                _trayIcon.Clicked += (_, __) => Dispatcher.UIThread.Post(RestoreFromTray);

                using var stream = AssetLoader.Open(new Uri("avares://Cloudict/Assets/app-icon.ico"));
                _trayIcon.Icon = new WindowIcon(stream);
            }
            catch (Exception ex)
            {
                // Optional: GNOME needs an extension to show one at all, and may simply not.
                Debug.WriteLine($"[MainWindow] tray icon unavailable: {ex.Message}");
            }
        }

        private NativeMenuItem _trayDictation;

        private string DictationMenuText => Loc.Get(_session.IsRunning ? "Tray_StopDictation" : "Tray_StartDictation");

        private void OpenSettingsFromTray()
        {
            RestoreFromTray();
            OnSettingsClick(this, null);
        }

        /// <summary>Whether the window goes to the tray when it is minimised or closed.</summary>
        private bool LivesInTray => _settings?.MinimizeToTray == true && !OperatingSystem.IsMacOS();

        private void HideToTray()
        {
            Hide();
            ShowInTaskbar = false;
        }

        /// <summary>Sends the window to the tray rather than the taskbar, when the user asked for that.</summary>
        private void OnWindowPropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != WindowStateProperty) return;
            if (WindowState != WindowState.Minimized) return;

            // Not on macOS, where a minimised window is already in the Dock. Hiding it there did not
            // take it out of the Dock: the Dock kept its thumbnail, and clicking that brought back a
            // window Avalonia had stopped drawing — the empty black window from the macOS report. On
            // a Mac the window minimises to the Dock as every other application's does, and the
            // menu-bar icon is there either way.
            if (LivesInTray) HideToTray();
        }

        /// <summary>
        /// Brings the window back — from the tray, from the taskbar, or because the user launched
        /// Cloudict again while it was already running.
        ///
        /// <para>A second launch used to run its own copy of this without restoring the taskbar
        /// button, and Windows refused it the foreground (see Program.LetTheRunningInstanceComeForward),
        /// so the window reappeared behind everything with no button to reach it by. Both paths now
        /// come through here. If activation is still refused — some focus-assist and full-screen
        /// states do that — briefly raising the window above the others puts it in view without
        /// leaving it pinned there.</para>
        /// </summary>
        private void RestoreFromTray()
        {
            ShowInTaskbar = true;
            Show();
            WindowState = WindowState.Normal;
            Activate();

            if (!IsActive)
            {
                Topmost = true;
                Topmost = false;
                Activate();
            }
        }

        /// <summary>Ends Cloudict, whatever closing the window does.</summary>
        private void RequestExit() => Close();

        private bool _readyToClose;
        private bool _toldAboutTray;

        private async void OnClosing(object sender, WindowClosingEventArgs e)
        {
            if (_readyToClose) return;

            // The computer is shutting down or the user is signing out. Holding the window open here
            // would hold that up — Windows names the program that does — so only what outlives
            // Cloudict is put right, at once; the helper programs end with the session.
            if (e.CloseReason == WindowCloseReason.OSShutdown)
            {
                try { AppServices.Platform.AudioRouting?.Disable(); }
                catch (Exception ex) { Debug.WriteLine($"[MainWindow] audio restore: {ex.Message}"); }
                return;
            }

            // Shutting the browser down takes a moment; let it finish rather than orphaning Chrome.
            e.Cancel = true;
            if (_closing) return;

            // The window's own close button, not RequestExit: with the tray in use, it closes the
            // window and leaves Cloudict running there.
            if (LivesInTray && !e.IsProgrammatic && e.CloseReason == WindowCloseReason.WindowClosing)
            {
                HideToTray();
                if (!_toldAboutTray) Notify(Loc.Get("Tray_StillRunning"));
                _toldAboutTray = true;
                return;
            }

            _closing = true;

            try
            {
                try { _wakeWatch?.Cancel(); } catch (Exception ex) { Debug.WriteLine(ex.Message); }

                // Before the window goes: the machine's recording device is the user's, not ours.
                try { AppServices.Platform.AudioRouting?.Disable(); }
                catch (Exception ex) { Debug.WriteLine($"[MainWindow] audio restore: {ex.Message}"); }

                _shortcuts.Dispose();
                AppServices.SpeechModels.Changed -= OnSpeechModelsChanged;
                await _session.StopAsync();
                await _engine.CloseBrowserAsync();
                await _offline.CloseAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] shutdown: {ex.Message}");
            }
            finally
            {
                try { _indicator?.Close(); } catch (Exception ex) { Debug.WriteLine(ex.Message); }
                try { _trayIcon?.Dispose(); } catch (Exception ex) { Debug.WriteLine(ex.Message); }

                _session.Dispose();
                _engine.Dispose();
                _offline.Dispose();
                _readyToClose = true;
                Close();
            }
        }

        /// <summary>
        /// Lets the installer end Cloudict before it replaces the program. It asks the window with a
        /// message of its own, because an ordinary close may only send Cloudict to the tray.
        /// See packaging/windows/close-running-app.iss.
        /// </summary>
        private void ListenForQuit()
        {
            if (!OperatingSystem.IsWindows()) return;

            try
            {
                var quit = RegisterWindowMessage("Cloudict.Quit");
                if (quit == 0) return;

                Win32Properties.AddWndProcHookCallback(this, (IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
                {
                    if (msg != quit) return IntPtr.Zero;
                    handled = true;
                    Dispatcher.UIThread.Post(RequestExit);
                    return IntPtr.Zero;
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] quit message: {ex.Message}");
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);

        private static void RefreshAutoStart()
        {
            try { AppServices.Platform.AutoStart.Refresh(); }
            catch (Exception ex) { Debug.WriteLine($"[MainWindow] start with the computer: {ex.Message}"); }
        }

        /// <summary>
        /// Surfaces anything this platform cannot do, once, at startup. A user whose Wayland session
        /// silently cannot receive typed text should be told so, not left to conclude the app is
        /// broken.
        /// </summary>
        private void ReportPlatformLimitations()
        {
            var caps = AppServices.Capabilities;
            if (caps?.LimitationKeys == null) return;

            foreach (var key in caps.LimitationKeys)
            {
                SetStatus(Loc.Get(key));
                break;   // the first is the most relevant; the rest are in --diagnose
            }
        }

        #endregion

        #region Buttons

        private async Task ReopenHelperBrowserAsync()
        {
            BtnHelperBrowser.IsEnabled = false;
            try
            {
                await StopDictationAsync(notify: false);
                await _engine.CloseBrowserAsync();
                await _engine.OpenBrowserAsync();
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_St_OpenBrowserErrorPrefix") + ex.Message);
            }
            finally
            {
                BtnHelperBrowser.IsEnabled = true;
            }
        }

        private async void OnHelperBrowserClick(object sender, RoutedEventArgs e)
        {
            BtnHelperBrowser.IsEnabled = false;

            try
            {
                if (_engine.IsBrowserOpen)
                {
                    await _session.StopAsync();
                    await _engine.CloseBrowserAsync();
                }
                else
                {
                    await _engine.OpenBrowserAsync();
                }
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_St_OpenBrowserErrorPrefix") + ex.Message);
            }
            finally
            {
                BtnHelperBrowser.IsEnabled = true;
            }
        }

        private async void OnStartClick(object sender, RoutedEventArgs e) => await StartDictationAsync();

        private async void OnStopClick(object sender, RoutedEventArgs e) => await StopDictationAsync();

        /// <summary>
        /// Starts listening. Only ever starts — pressing it twice does not stop anything.
        ///
        /// <para>The session watches the page and recovers a dropped microphone itself. A second
        /// start must not tear down that recovery or discard its pending words.</para>
        /// </summary>
        /// <param name="notify">
        /// False when started from the corner badge. Windows draws desktop notifications in the very
        /// corner the badge sits in, so the "dictation started" notification appeared on top of the
        /// badge — and the click meant to stop dictation landed on the notification instead, taking
        /// the focus out of the user's document with it. The badge changing colour under the cursor
        /// is the feedback there.
        /// </param>
        private async Task StartDictationAsync(bool notify = true)
        {
            if (_session.IsRunning)
            {
                // Genuinely already listening: say so rather than doing nothing silently.
                SetStatus(Loc.Get("Main_St_AlreadyListening"));
                return;
            }

            BtnStart.IsEnabled = false;
            _micLossAnnounced = false;

            try
            {
                if (_session.IsLiveTransfer) AppServices.Platform.TextInjector.Refresh();

                if (!AppServices.Platform.TextInjector.IsAvailable && _session.IsLiveTransfer)
                {
                    // Typing into other applications is exactly what live transfer needs.
                    var reason = AppServices.Platform.TextInjector.UnavailableReasonKey;
                    if (reason != null) SetStatus(Loc.Get(reason));

                    if (OperatingSystem.IsMacOS()) _ = EnsureTypingPermissionAsync();
                }

                // Start and stop are usually driven by the shortcut while another application has
                // focus, so this is exactly the moment the user cannot see Cloudict's own status
                // line and the desktop has to say it instead.
                var started = await _session.StartAsync();
                if (started && notify) Notify(Loc.Get("Notify_Started"));

                // Start is usually pressed by shortcut, over another application.
                if (!started && notify && Offline && !IsActiveModelInstalled)
                    Notify(Loc.Get("Offline_St_ModelMissing"));
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_St_MicEnableErrorPrefix") + ex.Message);
            }
            finally
            {
                BtnStart.IsEnabled = true;
                ReflectRunningState();
            }
        }

        /// <param name="notify">
        /// False when the caller has its own, more specific thing to say — announcing a plain
        /// "dictation stopped" alongside it would be two pop-ups for one event.
        /// </param>
        private async Task StopDictationAsync(bool notify = true)
        {
            BtnStop.IsEnabled = false;

            var wasRunning = _session.IsRunning;

            try
            {
                await _session.StopAsync();

                // Stop always means the microphone ends up off — including when no session was
                // running but the page was still listening (after a session wound down on its own,
                // or a stop that did not take). Otherwise the page carried on hearing, and the next
                // start began from whatever it had collected.
                if (!wasRunning && _engine.IsBrowserOpen)
                    await _engine.StopListeningAsync();
                if (!wasRunning && _offline.IsListening)
                    await _offline.StopListeningAsync();

                if (wasRunning && notify) Notify(Loc.Get("Notify_Stopped"));
            }
            catch (Exception ex) { SetStatus(Loc.Get("Main_St_MicDisableErrorPrefix") + ex.Message); }
            finally { BtnStop.IsEnabled = true; ReflectRunningState(); }
        }

        /// <summary>Types everything heard so far now.</summary>
        private async Task SendAllAsync()
        {
            if (Offline)
            {
                // Words still settling are included, once the session has read them.
                _offline.ReleaseAll();
                await Task.Delay(_settings.ProcessDelayMs + 150);
            }

            await _session.FlushPendingWordsAsync();
        }

        private async void OnQuickTransferClick(object sender, RoutedEventArgs e)
        {
            try
            {
                await SendAllAsync();
                SetStatus(Loc.Get("Main_St_AllTransferred"));
            }
            catch (Exception ex) { SetStatus(Loc.Get("Main_St_QuickTransferErrorPrefix") + ex.Message); }
        }

        /// <summary>
        /// Switches between hearing the room and hearing the machine. The two are exclusive, which
        /// is the whole point: Chrome reads one audio input device, so whichever is chosen is the
        /// only one the speech engine gets.
        /// </summary>
        private async void OnSystemAudioClick(object sender, RoutedEventArgs e)
        {
            var routing = AppServices.Platform.AudioRouting;
            var wanted = BtnSystemAudio.IsChecked == true;

            if (routing == null)
            {
                BtnSystemAudio.IsChecked = false;
                return;
            }

            BtnSystemAudio.IsEnabled = false;

            try
            {
                if (!wanted)
                {
                    routing.Disable();
                    ApplySystemAudioState(false);
                    SetStatus(Loc.Get("SystemAudio_Off"));
                    return;
                }

                // Ask first: this changes which sound the machine transcribes, and — where a helper
                // is missing — is the moment to say what needs installing.
                var dialog = new SystemAudioDialog(routing.Probe());
                await dialog.ShowDialog(this);

                if (!dialog.Confirmed)
                {
                    ApplySystemAudioState(false);
                    return;
                }

                var status = routing.Enable();

                if (status.State != AudioRoutingState.Active)
                {
                    ApplySystemAudioState(false);
                    SetStatus(Loc.Get(status.MessageKey ?? "SystemAudio_SwitchFailed"));
                    Notify(Loc.Get(status.MessageKey ?? "SystemAudio_SwitchFailed"));
                    return;
                }

                ApplySystemAudioState(true);
                SetStatus(Loc.Get("SystemAudio_On", status.CaptureDevice ?? "-"));
                Notify(Loc.Get("SystemAudio_OnNotify"));
            }
            catch (Exception ex)
            {
                ApplySystemAudioState(false);
                SetStatus(Loc.Get("SystemAudio_SwitchFailed") + " " + ex.Message);
            }
            finally
            {
                BtnSystemAudio.IsEnabled = true;
            }
        }

        /// <summary>Puts the button, the badge and the saved setting in step with each other.</summary>
        /// <summary>Puts the button, the badge and the session's pacing in step with each other.</summary>
        private void ApplySystemAudioState(bool active)
        {
            BtnSystemAudio.IsChecked = active;
            _indicator?.SetListeningToSystemAudio(active);
            ApplyContinuousAudioPacing(active);
        }

        /// <summary>
        /// Arms the long-run reset, and only for system audio.
        ///
        /// <para>Every reset until now was triggered by the recognised text going still — which is
        /// what a person does constantly, pausing to breathe or to think. Each of those pauses
        /// flushes what is pending and empties Google Translate's box, so the page never has to hold
        /// a long phrase. A recording played straight through never goes still, so that never fired,
        /// and Google was left revising one ever-growing phrase: fine for slow, well-spaced speech,
        /// and increasingly garbled for anything faster. This gives that mode the pauses it does not
        /// have.</para>
        ///
        /// <para>Both values are left at zero for the microphone, so dictating by voice runs exactly
        /// the code it ran before.</para>
        /// </summary>
        private void ApplyContinuousAudioPacing(bool systemAudio)
        {
            if (!systemAudio)
            {
                _session.MaxContinuousMs = 0;
                _session.SourceIsQuiet = null;
                return;
            }

            // Well beyond any single sentence, so the cap itself is the last resort; in practice the
            // quiet check below cuts in at a gap long before this.
            _session.MaxContinuousMs = 24000;

            var routing = AppServices.Platform.AudioRouting;
            _session.SourceIsQuiet = () =>
            {
                var level = routing?.CurrentLevel ?? -1f;

                // -1 means the platform cannot tell; then only the hard cap applies.
                return level >= 0f && level < 0.012f;
            };
        }

        private void OnKeepMicrophoneClick(object sender, RoutedEventArgs e)
        {
            _settings.KeepMicrophoneActive = BtnKeepMicrophone.IsChecked == true;
            AppServices.Settings.SaveSettings(_settings);
            SetStatus(Loc.Get(_settings.KeepMicrophoneActive ? "Main_St_KeepMicrophoneOn" : "Main_St_KeepMicrophoneOff"));
        }

        private void OnLiveTransferClick(object sender, RoutedEventArgs e)
        {
            _session.IsLiveTransfer = BtnLiveTransfer.IsChecked == true;
            ApplyFinalTextAvailability();
            SetStatus(Loc.Get(_session.IsLiveTransfer ? "Main_St_LiveOn" : "Main_St_LiveOff"));

            if (_session.IsLiveTransfer) _ = EnsureTypingPermissionAsync();

            // Saved as soon as it is flipped, not when Settings is next opened: this is a main-window
            // control and the user has no reason to expect a separate save step for it.
            if (_settings == null) return;

            try
            {
                _settings.LiveTransferEnabled = _session.IsLiveTransfer;
                AppServices.Settings.SaveSettings(_settings);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] could not remember the live-transfer choice: {ex.Message}");
            }
        }

        private async void OnCopyRecognizedClick(object sender, RoutedEventArgs e) =>
            await CopyAsync(TxtRecognized.Text, "Main_St_RecognizedCopied");

        private async void OnCopyFinalClick(object sender, RoutedEventArgs e) =>
            await CopyAsync(TxtFinal.Text, "Main_St_FinalCopied");

        private void OnClearRecognizedClick(object sender, RoutedEventArgs e)
        {
            TxtRecognized.Text = string.Empty;
            SetStatus(Loc.Get("Main_St_RecognizedCleared"));
        }

        private void OnClearFinalClick(object sender, RoutedEventArgs e)
        {
            TxtFinal.Text = string.Empty;
            SetStatus(Loc.Get("Main_St_FinalCleared"));
        }

        private async Task CopyAsync(string text, string statusKey)
        {
            try
            {
                var clipboard = GetTopLevel(this)?.Clipboard;
                if (clipboard == null || string.IsNullOrEmpty(text)) return;

                await clipboard.SetTextAsync(text);
                SetStatus(Loc.Get(statusKey));
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_St_CopyErrorPrefix") + ex.Message);
            }
        }

        private bool _settingsOpen;

        private async void OnSettingsClick(object sender, RoutedEventArgs e)
        {
            if (_settingsOpen) return;      // the tray menu can ask again while it is open
            _settingsOpen = true;

            try
            {
                var browserBefore = Cloudict.Speech.HelperBrowsers.Normalise(_settings?.HelperBrowser);

                var window = new SettingsWindow(_commandManager);
                await window.ShowDialog(this);

                if (window.Saved)
                {
                    var updated = AppServices.Settings.LoadSettings();
                    var switching = SpeechEngines.IsOffline(updated.SpeechEngine) != Offline
                                    || (Offline && (updated.TypingLanguage != _settings.TypingLanguage
                                                    || OfflineModels.Active(updated) != OfflineModels.Active(_settings)));

                    // Stopped while the engine that is running is still the current one.
                    if (switching) await StopDictationAsync(notify: false);

                    _settings = updated;
                    ReloadCommands();
                    RegisterShortcuts();
                    ShowIndicator();
                    RestoreLiveTransfer();

                    // A different helper browser takes effect at once rather than at the next
                    // launch: the open one is closed and the newly chosen one opened in its place.
                    var browserAfter = Cloudict.Speech.HelperBrowsers.Normalise(_settings?.HelperBrowser);
                    if (switching)
                        await ApplyEngineAsync();
                    else if (!Offline && browserAfter != browserBefore && _engine.IsBrowserOpen)
                        await ReopenHelperBrowserAsync();
                }

                // A model may have been downloaded or removed, or the language changed.
                ReflectEngine();
                PreloadOfflineModel();
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_OpenSettingsError", ex.Message));
            }
            finally
            {
                _settingsOpen = false;
            }
        }

        private void OnOpenUrlClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Control control || control.Tag is not string url) return;

            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Get("Main_OpenLinkError", ex.Message));
            }
        }

        #endregion

        #region Engine events

        private void OnEngineStatus(object sender, EngineStatusEventArgs e) =>
            Dispatcher.UIThread.Post(() => SetStatus(
                e.Args.Length > 0 ? Loc.Get(e.MessageKey, e.Args) : Loc.Get(e.MessageKey)));

        // Offline, the box shows everything heard, not only the words settled enough to type.
        private void OnRecognizedTextChanged(object sender, string text)
        {
            if (!Offline) Dispatcher.UIThread.Post(() => TxtRecognized.Text = text);
        }

        private void OnLiveTextChanged(object sender, string text) =>
            Dispatcher.UIThread.Post(() => { if (Offline) TxtRecognized.Text = text; });

        private void OnCommandExecuted(object sender, string phrase) =>
            Dispatcher.UIThread.Post(() => SetStatus(Loc.Get("Main_St_CommandExecuted_Fmt", phrase)));

        private void OnBrowserOpenChanged(object sender, bool open) =>
            Dispatcher.UIThread.Post(() =>
            {
                // Swap the vector geometry rather than an emoji glyph: a Linux box without an
                // emoji font renders those as empty squares.
                var iconKey = open ? "IconClose" : "IconGlobe";
                if (Avalonia.Application.Current?.Resources.TryGetResource(iconKey, null, out var geometry) == true
                    && geometry is Avalonia.Media.Geometry shape)
                    IconBrowser.Data = shape;

                TxtBrowserLabel.Text = Loc.Get(open ? "Main_CloseHelperBrowser" : "Main_OpenHelperBrowser");
                Avalonia.Automation.AutomationProperties.SetName(BtnHelperBrowser, TxtBrowserLabel.Text);

                // Colour carries the state as well as the icon. Closed is the accent red — something
                // still to be done, since nothing can be dictated until the browser is up. Open is
                // the calm panel colour with the cross and its label in red, so the button reads as
                // "this is running, and this is how you close it" at a glance.
                BtnHelperBrowser.Classes.Set("accent", !open);
                BtnHelperBrowser.Classes.Set("subtle", open);

                var foreground = open
                    ? Application.Current?.FindResource("ErrorTextBrush") as IBrush
                    : Brushes.White;

                if (foreground != null)
                {
                    IconBrowser.Fill = foreground;
                    TxtBrowserLabel.Foreground = foreground;
                }
            });

        private void OnUserMessage(object sender, UserMessageEventArgs e) =>
            Dispatcher.UIThread.Post(() => SetStatus(
                e.Args.Length > 0 ? Loc.Get(e.MessageKey, e.Args) : Loc.Get(e.MessageKey)));

        private void SetStatus(string text) => TxtStatus.Text = text;

        /// <summary>
        /// Keeps the corner badge and the tray tooltip in step with the dictation state.
        ///
        /// <para>This paints the badge straight away on a button press or shortcut, so the feedback
        /// is immediate; the session monitors the page and recovers recognition before requesting a stop.</para>
        /// </summary>
        private void ReflectRunningState()
        {
            var running = _session.IsRunning;

            _indicator?.SetActive(running);

            var tooltip = "Cloudict - " + Loc.Get(running ? "Indicator_Listening" : "Indicator_Idle");
            AppServices.Platform.TrayPresence?.SetTooltip(tooltip);
            if (_trayIcon != null) _trayIcon.ToolTipText = tooltip;
            if (_trayDictation != null) _trayDictation.Header = DictationMenuText;
        }

        /// <summary>
        /// Shows a desktop notification, the only kind visible while the user is dictating into
        /// another application. Never fatal: a system with notifications switched off must still
        /// dictate.
        /// </summary>
        private void Notify(string message)
        {
            try
            {
                AppServices.Platform.Notifier?.Show("Cloudict", message);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] notification failed: {ex.Message}");
            }
        }

        /// <summary>
        /// The page stopped with automatic restart disabled, or recovery failed. The session
        /// cannot tear itself down from inside its own loops, so it asks here.
        /// </summary>
        private void OnSessionAutoStopped(object sender, EventArgs e) =>
            Dispatcher.UIThread.Post(async () =>
            {
                if (!_session.IsRunning) return;

                var alreadyTold = _micLossAnnounced;
                _micLossAnnounced = true;
                var keepAliveDisabled = _session.StoppedForDisabledKeepAlive;

                await StopDictationAsync(notify: false);

                var reason = _session.AutoStopReasonKey;
                var message = keepAliveDisabled ? "Main_St_MicStoppedManualMode" : reason ?? "Main_St_MicLost";
                SetStatus(Loc.Get(message));
                if (!alreadyTold) Notify(Loc.Get(keepAliveDisabled || reason != null ? message : "Notify_MicLost"));
            });

        /// <summary>
        /// Announces a voice command through the desktop's own notification system, which is the
        /// only kind visible while the user is working in another application.
        /// </summary>
        private void OnCommandNotification(object sender, string phrase) =>
            Notify(Loc.Get("Main_St_CommandExecuted_Fmt", phrase));

        #endregion

        #region Shortcuts, commands and instance verbs

        private void RegisterShortcuts()
        {
            var refused = _shortcuts.Apply(
                _settings,
                onStart: () => Dispatcher.UIThread.Post(async () => await StartDictationAsync()),
                onStop: () => Dispatcher.UIThread.Post(async () => await StopDictationAsync()),
                onModel: model => Dispatcher.UIThread.Post(async () => await SwitchModelAsync(model)));

            if (refused.Count > 0) SetStatus(Loc.Get("Main_St_ShortcutTaken", string.Join(", ", refused)));
        }

        /// <summary>
        /// The <c>--toggle</c> command-line verb, which exists for desktop environments that can
        /// bind a shortcut to a command but cannot hand Cloudict a global hotkey — Wayland, mainly.
        /// The keyboard shortcuts themselves do not toggle: start starts and stop stops.
        /// </summary>
        private async Task ToggleDictationAsync(bool notify = true)
        {
            if (_session.IsRunning)
            {
                await StopDictationAsync(notify);
                return;
            }

            await StartDictationAsync(notify);
        }

        private void ReloadCommands()
        {
            try
            {
                _commandManager = new VoiceCommandManager(_settings);
                _commandManager.LoadCommands();

                _session.UpdateCommands(new VoiceCommandProcessor(
                    _commandManager.ActiveCommands,
                    AppServices.Platform.TextInjector,
                    AppServices.Platform.KeyboardLayout,
                    _settings.CaseSensitiveCommands,
                    ignorePunctuation: Offline));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainWindow] could not load voice commands: {ex.Message}");
            }
        }

        /// <summary>
        /// Handles a verb sent by a second launch — the route a Wayland user's desktop shortcut
        /// takes, since no application can grab a global key there.
        /// </summary>
        private void OnInstanceCommand(object sender, InstanceCommand command) =>
            Dispatcher.UIThread.Post(async () =>
            {
                switch (command)
                {
                    case InstanceCommand.Toggle: await ToggleDictationAsync(); break;
                    case InstanceCommand.Start: await StartDictationAsync(); break;
                    case InstanceCommand.Stop: await StopDictationAsync(); break;
                    case InstanceCommand.Show: RestoreFromTray(); break;
                    case InstanceCommand.Quit: RequestExit(); break;
                }
            });

        #endregion

        #region IDictationOutput

        /// <summary>
        /// The session writes buffered words here. Both members are touched from background loops,
        /// so each hops to the UI thread; Avalonia controls may only be read or written there.
        /// </summary>
        string IDictationOutput.FinalText
        {
            get => Dispatcher.UIThread.Invoke(() => TxtFinal.Text ?? string.Empty);
            set => Dispatcher.UIThread.Post(() => TxtFinal.Text = value);
        }

        int IDictationOutput.CaretIndex
        {
            get => Dispatcher.UIThread.Invoke(() => TxtFinal.CaretIndex);
            set => Dispatcher.UIThread.Post(() => TxtFinal.CaretIndex = value);
        }

        void IDictationOutput.FocusFinalText() => Dispatcher.UIThread.Post(() => TxtFinal.Focus());

        #endregion
    }
}
