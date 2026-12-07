using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Cloudict.Abstractions;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Chromium;
using OpenQA.Selenium.Edge;
using OpenQA.Selenium.Support.UI;
using Newtonsoft.Json.Linq;

namespace Cloudict.Speech
{
    /// <summary>A status update, as a localization key plus arguments.</summary>
    public sealed class EngineStatusEventArgs : EventArgs
    {
        public EngineStatusEventArgs(string messageKey, params object[] args)
        {
            MessageKey = messageKey;
            Args = args ?? Array.Empty<object>();
        }

        public string MessageKey { get; }
        public object[] Args { get; }
    }

    /// <summary>
    /// Drives the Google Translate page in a helper Chrome window and reports what it hears.
    ///
    /// <para>This is Cloudict's speech engine: it has no API key and no local model, it simply
    /// automates the public Google Translate voice input. All of it used to live inside the WPF
    /// <c>MainWindow</c>, mixed with dispatcher calls and status-bar assignments, which meant the
    /// recognition logic could not be reused by any other front end. It is now UI-free — it raises
    /// events carrying localization keys and lets whoever owns a screen decide how to show
    /// them — so the same engine serves Windows, Linux and macOS.</para>
    ///
    /// <para>The selector strategy is carried over unchanged, because it is the product of a lot of
    /// trial against a page Google keeps changing: the voice button is found by a stable
    /// <c>jsname</c> rather than by position or label, and text is read through a chain of
    /// fallbacks. The user's own selectors from Settings are always tried first, so a future page
    /// change can be worked around without a new build.</para>
    /// </summary>
    public sealed class GoogleTranslateEngine : ISpeechEngine, IDisposable
    {
        /// <summary>
        /// The voice button's <c>jsname</c>. It is a single toggle, and carries the
        /// <c>XiUwde</c> class while actively listening — which is how we avoid switching an
        /// already-live microphone back off.
        /// </summary>
        private const string VoiceButtonJsName = "Sz6qce";
        private const string ListeningClass = "XiUwde";

        /// <summary>The page's own "clear source text" button — the X beside the box.</summary>
        private const string ClearButtonJsName = "r4nke";

        /// <summary>Structural fallbacks for the voice button, tried after the user's own selector.</summary>
        private static readonly string[] BuiltInMicXPaths =
        {
            "//button[@jsname='Sz6qce']",
            "//*[@id=\"yDmH0d\"]/c-wiz/div/div[2]/c-wiz/div[2]/c-wiz/div[1]/div[2]/div[2]/div/c-wiz/div[5]/div/div[1]/c-wiz/span[2]/span/button",
            "//*[@id=\"yDmH0d\"]/c-wiz/div/div[2]/c-wiz/div[2]/c-wiz/div[1]/div[2]/div[2]/div/c-wiz/div[4]/div/div[1]/c-wiz/span[2]/span/button"
        };

        private readonly BrowserProvisioner _provisioner;
        private readonly Func<AppSettings> _settings;
        private readonly object _gate = new object();

        private IWebDriver _driver;
        private BrowserProvisioner.Provision _provision;

        /// <summary>
        /// One microphone operation at a time — start, stop, the stop-clear-start of a reset, or the
        /// clear before a new session.
        ///
        /// <para>They used to run independently, and a stop pressed while a pause-reset was in
        /// flight could land between the reset's own stop and start: the user's stop switched the
        /// microphone off, and a moment later the reset switched it back on. That is the "I pressed
        /// stop and it carried on" report. Serialised, a stop waits for the reset and then wins.</para>
        /// </summary>
        private readonly SemaphoreSlim _micLock = new SemaphoreSlim(1, 1);

        /// <summary>The helper-browser preference <see cref="_provision"/> was resolved for. A
        /// different preference in Settings means resolving again on the next open.</summary>
        private string _provisionPreference;
        private bool _ready;
        private bool _disposed;

        /// <summary>The driver process, whose descendants are the helper browser.</summary>
        private DriverService _service;

        /// <summary>
        /// Set when the driver can no longer reach the browser: the window was closed by hand, Chrome
        /// crashed, or the driver itself went away. Every command then fails, and the only cure is a
        /// new browser — which used to mean the user opening Cloudict's window and pressing the
        /// browser button twice. The next start now does that itself.
        /// </summary>
        private volatile bool _sessionLost;

        /// <summary>The page should be loaded afresh before the microphone is next switched on.</summary>
        private volatile bool _pageStale;

        /// <summary>
        /// Recognition sessions in a row that died on a network error, or the instant they began.
        /// Each one escalates the next start: first a plain restart, then a fresh page, then a fresh
        /// browser. Cleared as soon as a session hears something.
        /// </summary>
        private int _networkFailures;

        /// <summary>The end of the last session already counted in <see cref="_networkFailures"/>.</summary>
        private long _countedEnd;

        private bool _trafficBlocked;
        private bool _networkDomainEnabled;
        private bool _lowLatency;

        /// <summary>The machine's addresses when the page was last loaded; see <see cref="OnNetworkAddressChanged"/>.</summary>
        private string _pageAddresses;
        private Timer _networkSettle;

        public GoogleTranslateEngine(BrowserProvisioner provisioner, Func<AppSettings> settingsAccessor)
        {
            _provisioner = provisioner ?? throw new ArgumentNullException(nameof(provisioner));
            _settings = settingsAccessor ?? throw new ArgumentNullException(nameof(settingsAccessor));

            try { NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged; }
            catch (Exception ex) { Log($"network changes cannot be watched here: {ex.GetType().Name}"); }
        }

        /// <summary>
        /// Raises the helper browser's priority while dictation runs. Optional: without one the
        /// engine behaves exactly as before.
        /// </summary>
        public ISpeechPriority Priority { get; set; }

        /// <summary>Progress and error updates, as localization keys.</summary>
        public event EventHandler<EngineStatusEventArgs> StatusChanged;

        /// <summary>Raised when the helper browser opens or closes.</summary>
        public event EventHandler<bool> BrowserOpenChanged;

        /// <summary>
        /// True while the helper browser is open <em>and finished opening</em>.
        ///
        /// <para>The second half matters. This used to be a plain null check on the driver, which
        /// goes non-null the moment Chrome launches — well before Google Translate has finished
        /// building its page. A second caller arriving in that gap, which is exactly what pressing
        /// the green button during a slow start does, was told the browser was ready and began
        /// issuing commands on a session the first call was still setting up. Two threads driving
        /// one WebDriver is not something WebDriver supports, and a session broken that way takes
        /// Chrome down with it.</para>
        ///
        /// <para>Reporting "not open" until the setup finishes makes the second caller wait on the
        /// same lock instead, and it then finds a browser that genuinely is ready.</para>
        /// </summary>
        public bool IsBrowserOpen => _driver != null && _ready;

        /// <summary>True between successful <see cref="StartListeningAsync"/> and stop.</summary>
        public bool IsListening { get; private set; }

        /// <summary>Chrome and driver details, once resolved. Null until the browser is first opened.</summary>
        public BrowserProvisioner.Provision Provision => _provision;

        private void Report(string key, params object[] args) =>
            StatusChanged?.Invoke(this, new EngineStatusEventArgs(key, args));

        private static void Log(string message) => DiagnosticLog.Write("GoogleTranslateEngine", message);

        #region Browser lifecycle

        /// <summary>
        /// Opens the helper browser on the Google Translate page. Safe to call when already open.
        /// </summary>
        public async Task<bool> OpenBrowserAsync(CancellationToken ct = default)
        {
            if (IsBrowserOpen) return true;

            return await Task.Run(() =>
            {
                lock (_gate)
                {
                    if (IsBrowserOpen) return true;
                    return OpenBrowserCore(ct);
                }
            }, ct);
        }

        /// <summary>The body of <see cref="OpenBrowserAsync"/>. Caller holds <see cref="_gate"/>.</summary>
        private bool OpenBrowserCore(CancellationToken ct)
        {
            try
            {
                var preference = HelperBrowsers.Normalise(_settings()?.HelperBrowser);
                if (_provisionPreference != preference) _provision = null;

                // Browsers found unusable while opening: in automatic mode the next one is
                // tried instead. Three rounds cover every browser there is to try.
                var skip = new List<BrowserKind>();

                for (var round = 0; round < 3; round++)
                {
                    _provision ??= _provisioner.Resolve(
                        status => Report(status.MessageKey, status.Args), ct: ct, preference: preference, skip: skip);
                    _provisionPreference = preference;

                    var browserName = _provision.Browser?.DisplayName ?? "Google Chrome";
                    Log($"helper browser: {browserName} {_provision.ChromeVersion}, driver {_provision.DriverVersion} [{_provision.DriverSource}]");

                    Report("Main_St_OpeningGT");
                    _driver = CreateDriver(_provision);
                    _sessionLost = false;
                    InstallSpeechWatch();

                    // The page is loaded up to three times before giving up. What used to happen
                    // instead: a page that failed to load — no network yet just after a reboot,
                    // a DNS hiccup, Google returning an error — left the voice button missing,
                    // the wait below simply timed out, and Cloudict announced the browser ready
                    // over a Chrome window showing an error. The result was a window that looked
                    // open and could not dictate a word.
                    if (!LoadPageWithRetries(3))
                    {
                        Report("Main_St_PageLoadFailed");
                        CloseInternal();
                        return false;
                    }

                    if (_provision.NeedsSpeechCheck)
                    {
                        Report("Browser_St_CheckingSpeech_Fmt", browserName);
                        var verdict = CheckSpeechRecognition();
                        Log($"{browserName} speech check: {verdict}");

                        if (verdict == SpeechVerdict.Unavailable)
                        {
                            _provisioner.RecordSpeechCheck(_provision.Browser, works: false);
                            CloseInternal();

                            if (preference == HelperBrowsers.Auto)
                            {
                                skip.Add(_provision.Kind);
                                _provision = null;
                                Report("Browser_St_SpeechFallback_Fmt", browserName);
                                continue;
                            }

                            _provision = null;
                            Report("Browser_Err_SpeechUnavailable_Fmt", browserName);
                            return false;
                        }

                        if (verdict == SpeechVerdict.Works)
                            _provisioner.RecordSpeechCheck(_provision.Browser, works: true);
                    }

                    _ready = true;

                    // Up from the start, not only once the microphone is on: the page itself
                    // is what runs recognition, and it is created now.
                    BoostHelperProcesses();

                    Report("Main_St_BrowserReadyPressGreen");
                    BrowserOpenChanged?.Invoke(this, true);
                    return true;
                }

                Report("Browser_Err_NoBrowser");
                return false;
            }
            catch (BrowserProvisioner.ProvisionException ex)
            {
                // Already an actionable message ("install Chrome"); pass the key through.
                Report(ex.MessageKey);
                CloseInternal();
                return false;
            }
            catch (Exception ex)
            {
                Report("Main_St_BrowserStartErrorPrefix_Fmt", ex.Message);
                CloseInternal();
                return false;
            }
        }

        /// <summary>Closes the helper browser and forgets the session.</summary>
        public Task CloseBrowserAsync() => Task.Run(() =>
        {
            lock (_gate)
            {
                CloseInternal();
                Report("Main_St_ChromeClosed");
            }
        });

        private void CloseInternal()
        {
            IsListening = false;
            _ready = false;
            _trafficBlocked = false;
            _networkDomainEnabled = false;
            _pageStale = false;
            Interlocked.Exchange(ref _networkFailures, 0);
            SetLowLatencyNetwork(false);

            if (_driver == null) return;

            try { _driver.Quit(); }
            catch (Exception ex) { Debug.WriteLine($"[GoogleTranslateEngine] quit failed: {ex.Message}"); }

            _driver = null;
            _service = null;
            _sessionLost = false;
            BrowserOpenChanged?.Invoke(this, false);
        }

        private enum SpeechVerdict { Works, Unavailable, Inconclusive }

        /// <summary>
        /// Asks the browser to start speech recognition on the Google Translate page and watches
        /// what happens for a few seconds — the same thing the page's microphone button does.
        ///
        /// <para>This is how a browser whose speech service cannot be reached is told apart from one
        /// that works. Measured: Edge and Brave both report a <c>network</c> error within a second
        /// when their service refuses them, while a working browser starts and simply waits for
        /// speech. Without this, such a browser opened normally, the button lit up, and nothing the
        /// user said was ever typed.</para>
        ///
        /// <para>A microphone problem — none plugged in, access refused — says nothing about the
        /// browser, so it counts as inconclusive rather than as a failure.</para>
        /// </summary>
        private SpeechVerdict CheckSpeechRecognition()
        {
            try
            {
                _driver.Manage().Timeouts().AsynchronousJavaScript = TimeSpan.FromSeconds(15);

                var result = ((IJavaScriptExecutor)_driver).ExecuteAsyncScript(@"
                    var done = arguments[arguments.length - 1];
                    var R = window.webkitSpeechRecognition || window.SpeechRecognition;
                    if (!R) { done('unsupported'); return; }
                    var r = new R(), finished = false;
                    function finish(v) { if (finished) return; finished = true; try { r.abort(); } catch (e) {} done(v); }
                    r.lang = 'en-US'; r.continuous = true;
                    r.onerror = function (e) { finish('error:' + e.error); };
                    r.onstart = function () { setTimeout(function () { finish('ok'); }, 5000); };
                    try { r.start(); } catch (e) { finish('exception:' + e.message); }
                    setTimeout(function () { finish('timeout'); }, 12000);") as string;

                return result switch
                {
                    "ok" => SpeechVerdict.Works,
                    "unsupported" or "error:network" or "error:service-not-allowed" or "error:language-not-supported"
                        => SpeechVerdict.Unavailable,
                    _ => SpeechVerdict.Inconclusive
                };
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GoogleTranslateEngine] speech check: {ex.Message}");
                return SpeechVerdict.Inconclusive;
            }
        }

        private IWebDriver CreateDriver(BrowserProvisioner.Provision provision)
        {
            var isEdge = provision.Kind == BrowserKind.Edge;
            ChromiumOptions options = isEdge ? new EdgeOptions() : new ChromeOptions();
            options.AddArgument("--disable-gpu");
            options.AddArgument("--window-size=450,540");
            options.AddArgument("--disable-extensions");
            options.AddArgument("--disable-popup-blocking");
            options.AddArgument("--disable-default-apps");
            options.AddArgument("--no-sandbox");
            options.AddArgument("--disable-dev-shm-usage");

            // Grants the microphone without a prompt; without it the page silently hears nothing.
            options.AddArgument("--use-fake-ui-for-media-stream");

            // The helper is a single page, not a browser, and everything Chrome does on its own
            // behalf in the background is switched off here.
            //
            // This matters beyond tidiness. On Windows, Chrome's component updater fetches its
            // downloads through BITS, the system's background transfer service — and a process that
            // creates a BITS job is a classic malware heuristic. An antivirus seeing it happen in a
            // Chrome launched by an unfamiliar application does not blame Chrome; it walks the
            // process ancestry and challenges every unsigned file it finds in Cloudict's own folder,
            // one dialog per file. The three component-updater switches below stop the job from
            // ever being created: the first two are what Puppeteer and Playwright pass for every
            // session, the third names the BITS downloader specifically.
            //
            // None of this reaches the page. Recognition is the page's own foreground traffic to
            // Google, which these switches do not touch.
            options.AddArgument("--disable-background-networking");
            options.AddArgument("--disable-component-update");
            options.AddArgument("--component-updater=disable-background-downloads");
            options.AddArgument("--disable-sync");
            options.AddArgument("--disable-breakpad");
            options.AddArgument("--disable-domain-reliability");
            options.AddArgument("--disable-client-side-phishing-detection");
            options.AddArgument("--metrics-recording-only");
            options.AddArgument("--no-first-run");
            options.AddArgument("--no-default-browser-check");
            options.AddArgument("--no-service-autorun");

            // The helper is always behind the window being dictated into, and browsers slow down
            // pages they believe nobody is looking at: timers throttled, and on macOS an occluded
            // window's renderer suspended outright. The page's own microphone button and the scripts
            // Cloudict runs in it then answer late or not at all — a stop that seemed not to reach
            // the browser. These three are in the set Puppeteer and Playwright pass for every session.
            options.AddArgument("--disable-background-timer-throttling");
            options.AddArgument("--disable-renderer-backgrounding");
            options.AddArgument("--disable-backgrounding-occluded-windows");

            var language = TypingLanguage();
            options.AddArgument($"--lang={language}");
            options.AddUserProfilePreference("profile.default_content_setting_values.media_stream_mic", 1);
            options.AddUserProfilePreference("intl.accept_languages", language);

            if (!string.IsNullOrWhiteSpace(provision.ChromePath))
                options.BinaryLocation = provision.ChromePath;

            // Edge speaks the same protocol through its own driver: ChromeDriver cannot start it.
            ChromiumDriverService service = isEdge
                ? EdgeDriverService.CreateDefaultService(provision.DriverDirectory, provision.DriverFileName)
                : ChromeDriverService.CreateDefaultService(provision.DriverDirectory, provision.DriverFileName);
            service.HideCommandPromptWindow = true;

            // Only when the browser outran every driver available and the network could not help.
            if (provision.RequiresBuildCheckOverride) service.DisableBuildCheck = true;

            _service = service;
            return isEdge
                ? new EdgeDriver((EdgeDriverService)service, (EdgeOptions)options)
                : new ChromeDriver((ChromeDriverService)service, (ChromeOptions)options);
        }

        private string TypingLanguage()
        {
            var language = _settings()?.TypingLanguage;
            return string.IsNullOrWhiteSpace(language) ? "en" : language;
        }

        /// <summary>
        /// Builds the Google Translate URL for the configured dictation language. <c>hl</c> follows
        /// that language so the page's own labels match what is being spoken, which keeps the
        /// microphone selectors working across languages.
        /// </summary>
        internal string BuildUrl()
        {
            var language = TypingLanguage();
            var target = language == "en" ? "fa" : "en";
            return $"https://translate.google.com/?hl={language}&sl={language}&tl={target}&op=translate";
        }

        #endregion

        #region Microphone

        /// <summary>
        /// The voice button's state, read from the page: <c>"on"</c>, <c>"off"</c>, <c>"none"</c> when
        /// the button is not there, or null when the page could not be asked.
        /// </summary>
        private string MicState()
        {
            if (!IsBrowserOpen) return null;

            var state = TryScriptValue($@"
                var b = document.querySelector('button[jsname=""{VoiceButtonJsName}""]');
                if (!b) return 'none';
                return b.classList.contains('{ListeningClass}') ? 'on' : 'off';");
            if (state != "none") return state;

            foreach (var xpath in MicXPaths())
            {
                try
                {
                    var button = _driver.FindElements(By.XPath(xpath)).FirstOrDefault(e => e.Displayed);
                    if (button != null)
                        return (button.GetAttribute("class") ?? "").Split(' ').Contains(ListeningClass) ? "on" : "off";
                }
                catch (WebDriverException) { }
            }
            return "none";
        }

        /// <summary>
        /// Whether Google Translate's own microphone is on, as the page shows it. Null when that
        /// cannot be told.
        ///
        /// <para>On macOS and Linux this is what keeps the session honest. Windows reports, at the
        /// operating-system level, whether the microphone is actually being captured; the other two
        /// cannot. Without it, a page that stopped listening on its own — after a silence, an error,
        /// or a long idle — left the session "running" over a dead microphone, so the start shortcut
        /// answered "already listening" and did nothing.</para>
        /// </summary>
        public Task<bool?> IsMicrophoneOnAsync() => Task.Run<bool?>(() =>
        {
            if (!IsBrowserOpen) return false;

            // A browser that has gone away is certainly not listening. Reporting "cannot tell"
            // instead is what left a session running over a closed Chrome window indefinitely.
            if (_sessionLost) return false;

            return MicState() switch
            {
                "on" => true,
                "off" => false,
                _ => null
            };
        });

        /// <summary>Waits up to <paramref name="timeout"/> for the button to reach <paramref name="wanted"/>.</summary>
        private bool WaitForMicState(string wanted, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                var state = MicState();
                if (state == wanted) return true;
                if (state == null || state == "none" || DateTime.UtcNow >= deadline) return false;
                Thread.Sleep(150);
            }
        }

        /// <summary>Starts Google Translate listening. Returns false if the button could not be found.</summary>
        public async Task<bool> StartListeningAsync()
        {
            await _micLock.WaitAsync().ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    SetMicrophonePermission("granted");
                    if (StartListeningCore()) return true;
                    StopListeningCore();
                    SetMicrophonePermission("denied");
                    return false;
                }).ConfigureAwait(false);
            }
            finally { _micLock.Release(); }
        }

        private bool StartListeningCore()
        {
            if (!IsBrowserOpen) return false;

            Report("Main_St_ActivatingMic");

            // A closed or crashed browser, a page that has been redirected (Google's consent page),
            // or one that has just failed on the network: put that right first, instead of clicking
            // at a page that cannot work and leaving the user to restart the browser by hand.
            if (!EnsureUsablePage()) return Failed();

            if (TryStartOnPage()) return Started();

            // The button would not come on. One fresh copy of the page before giving up: whatever
            // state the old one was in — after a long idle spell, a change of network, an error in
            // its own scripts — does not survive a reload.
            Log("the microphone would not start; loading Google Translate afresh and trying once more");
            if (!_sessionLost && ReloadPage() && TryStartOnPage()) return Started();

            if (_sessionLost && RebuildBrowser() && TryStartOnPage()) return Started();

            return Failed();

            bool Failed()
            {
                Report("Main_St_MicButtonNotFound");
                IsListening = false;
                return false;
            }

            bool Started()
            {
                IsListening = true;
                _pageStale = false;   // whatever it was stale for, it works
                ApplySpeechPriority(true);
                Report("Main_St_MicActivated");
                return true;
            }
        }

        /// <summary>Clicks the page's voice button on and watches it come on.</summary>
        private bool TryStartOnPage()
        {
            // Covers the case where the page reloaded after the browser was opened; when it is
            // already there this returns immediately.
            WaitForVoiceButton(TimeSpan.FromSeconds(10));

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (MicState() == "on") return true;
                if (attempt > 0)
                {
                    Report("Main_St_MicAttempt", attempt + 1);
                    Thread.Sleep(300);
                }

                // Click the toggle only when it is not already listening, so a live microphone is
                // never switched back off by a retry.
                if (TryScript($@"
                        var b = document.querySelector('button[jsname=""{VoiceButtonJsName}""]');
                        if(!b) return false;
                        if(!b.classList.contains('{ListeningClass}')) b.click();
                        return true;"))
                {
                    // Seen to switch on, not assumed: a click on a page that is still waking up can
                    // be lost. One more click only if the button is plainly still off — never while
                    // it is on, which would turn it back off.
                    if (!WaitForMicState("on", TimeSpan.FromSeconds(3)) && MicState() == "off")
                    {
                        Log("the voice button did not switch on; clicking it once more");
                        TryScript($@"
                            var b = document.querySelector('button[jsname=""{VoiceButtonJsName}""]');
                            if(b && !b.classList.contains('{ListeningClass}')) b.click();
                            return true;");
                        WaitForMicState("on", TimeSpan.FromSeconds(3));
                    }

                    if (MicState() != "on") continue;

                    Log("microphone activated via jsname toggle");
                    return true;
                }

                if (TryClickAny(MicXPaths()) && WaitForMicState("on", TimeSpan.FromSeconds(3)))
                    return true;

                if (_sessionLost) return false;
            }

            return false;
        }

        /// <summary>Stops Google Translate listening, and checks that it did.</summary>
        public async Task<bool> StopListeningAsync()
        {
            await _micLock.WaitAsync().ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    var stopped = StopListeningCore();
                    // The page can leave a level-meter MediaStream open after its speech button
                    // goes off. Revoke capture for this helper origin, including when already off.
                    // Start restores it. Other browsers, origins and applications are unaffected.
                    var released = SetMicrophonePermission("denied");
                    if (released) IsListening = false;

                    // Dictation is over: the machine's network and the page's own traffic go back
                    // to normal. Resets do not come through here, so priority holds across them.
                    ApplySpeechPriority(false);
                    return stopped || released;
                }).ConfigureAwait(false);
            }
            finally { _micLock.Release(); }
        }

        private bool SetMicrophonePermission(string setting)
        {
            if (_driver is not ChromiumDriver chromium || !IsBrowserOpen) return false;
            try
            {
                chromium.ExecuteCdpCommand("Browser.setPermission", new Dictionary<string, object>
                {
                    ["origin"] = new Uri(BuildUrl()).GetLeftPart(UriPartial.Authority),
                    ["permission"] = new Dictionary<string, object> { ["name"] = "microphone" },
                    ["setting"] = setting
                });
                Log($"helper microphone permission: {setting}");
                return true;
            }
            catch (Exception ex)
            {
                Log($"could not set helper microphone permission: {ex.GetType().Name}");
                return false;
            }
        }

        /// <summary>
        /// Clicks the voice button off and then <em>watches it go off</em>, clicking again if it did
        /// not. A single unverified click was not enough: on a page the browser had slowed down,
        /// the click could be lost and the microphone carried on listening after "stop".
        /// </summary>
        private bool StopListeningCore()
        {
            if (!IsBrowserOpen) return false;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                var state = MicState();

                if (state == "off")
                {
                    IsListening = false;
                    Report("Main_St_MicStopped");
                    return true;
                }

                if (state != "on") break;   // no button, or the page cannot be asked: fall back below

                // Same toggle, opposite condition: click only while it *is* listening.
                if (!TryScript($@"
                    var b = document.querySelector('button[jsname=""{VoiceButtonJsName}""]');
                    if(!b) return false;
                    if(b.classList.contains('{ListeningClass}')) b.click();
                    return true;"))
                    TryClickAny(MicXPaths());

                if (WaitForMicState("off", TimeSpan.FromSeconds(1.5)))
                {
                    IsListening = false;
                    Report("Main_St_MicStopped");
                    return true;
                }

                Log($"the voice button was still on after stop attempt {attempt + 1}");
            }

            // The user's own selector, when the page's structure has changed under the built-in one.
            if (MicState() == "none" && TryClickAny(MicXPaths()))
            {
                IsListening = false;
                Report("Main_St_MicStopped");
                return true;
            }

            // Escape is the last resort; the page treats it as "stop listening".
            try
            {
                new OpenQA.Selenium.Interactions.Actions(_driver).SendKeys(Keys.Escape).Perform();
                IsListening = false;
                Report("Main_St_StopViaEsc");
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GoogleTranslateEngine] escape fallback failed: {ex.Message}");
            }

            Report("Main_St_StopAllFailed");
            return false;
        }

        /// <summary>
        /// Stops and restarts listening, and clears the source box. Google Translate keeps revising
        /// a long dictation, so periodically restarting keeps its buffer short and the text stable.
        ///
        /// <para>The result says what actually happened rather than assuming it worked. Both halves
        /// can fail on a page that has been open for a long time — the box refuses to empty, or the
        /// voice button will not come back on — and the caller has to know, because text left in the
        /// box reads back as brand-new speech on the very next poll.</para>
        /// </summary>
        public async Task<MicResetResult> ResetMicrophoneAsync()
        {
            await _micLock.WaitAsync().ConfigureAwait(false);
            try { return await ResetMicrophoneCoreAsync().ConfigureAwait(false); }
            finally { _micLock.Release(); }
        }

        private async Task<MicResetResult> ResetMicrophoneCoreAsync()
        {
            await Task.Run(StopListeningCore);

            // Give the page time to actually stop before touching its box. Clearing while its own
            // recognition is still winding down is how the phrase came back: it finishes, writes
            // what it heard, and overwrites the empty box a moment after it was emptied. The stable
            // 2.x build waited about this long here, and the shorter wait that replaced it is why
            // the repeat became more frequent rather than less.
            await Task.Delay(700);

            var remaining = await ClearCoreAsync();
            await Task.Delay(300);

            var listening = await Task.Run(StartListeningCore);

            var cleared = remaining != null && remaining.Length == 0;

            if (!cleared)
                Log($"source box not verified empty after the reset (remaining: {remaining?.Length.ToString() ?? "unknown"})");
            if (!listening)
                Log("the voice button did not come back on after the reset");

            return new MicResetResult(cleared, remaining ?? string.Empty, listening);
        }

        /// <summary>The user's configured selector first, then the built-in structural fallbacks.</summary>
        private IEnumerable<string> MicXPaths()
        {
            var configured = _settings()?.MicButtonXPath;
            if (!string.IsNullOrWhiteSpace(configured)) yield return configured.Trim();

            foreach (var xpath in BuiltInMicXPaths) yield return xpath;
        }

        /// <summary>
        /// <summary>
        /// Navigates to Google Translate and waits for it to be genuinely usable, retrying the whole
        /// load when it is not.
        ///
        /// <para>"Usable" means the voice button exists, not that the document finished loading. An
        /// error page finishes loading perfectly well, and its <c>readyState</c> is <c>complete</c>
        /// just like a good one's — which is exactly how a Chrome window showing "this site can't be
        /// reached" was reported as a browser ready to dictate into.</para>
        /// </summary>
        private bool LoadPageWithRetries(int attempts)
        {
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    if (attempt > 1)
                    {
                        Report("Main_St_PageRetry", attempt, attempts);
                        Log($"reloading Google Translate, attempt {attempt} of {attempts}");
                        Thread.Sleep(1200);
                    }

                    // Before every navigation, not once: a new browser has an empty profile, and
                    // this is what keeps Google's cookie-consent page from standing in for the
                    // translator (see PresetConsentCookie).
                    PresetConsentCookie();
                    _driver.Navigate().GoToUrl(BuildUrl());

                    Report("Main_St_WaitingPageLoad");
                    new WebDriverWait(_driver, TimeSpan.FromSeconds(30)).Until(
                        d => ((IJavaScriptExecutor)d).ExecuteScript("return document.readyState").Equals("complete"));

                    if (OnConsentPage() && !PassConsentPage())
                    {
                        // Could not be answered from here. It is left to the user — with the window
                        // kept open and the reason on the status line — rather than waited out and
                        // the window closed under them, which is what the timeout below used to do.
                        Report("Main_St_ConsentNeeded");
                        Log("Google's consent page could not be answered automatically; waiting for the user");
                        if (WaitForVoiceButton(TimeSpan.FromSeconds(120))) return PageLoaded();
                        continue;
                    }

                    // Google Translate is a single-page app that builds its controls after the
                    // document is done, so the button is the only honest readiness signal.
                    // A shorter wait on the first go: a page that is going to work usually shows the
                    // button within a few seconds, and reloading beats waiting out a dead one.
                    var patience = attempt == attempts ? TimeSpan.FromSeconds(25) : TimeSpan.FromSeconds(12);
                    if (WaitForVoiceButton(patience)) return PageLoaded();
                }
                catch (WebDriverException ex)
                {
                    Log($"attempt {attempt} of {attempts} failed: {ex.Message}");
                    if (attempt == attempts) throw;
                }
            }

            Log("Google Translate never became usable");
            return false;

            bool PageLoaded()
            {
                _pageStale = false;
                _pageAddresses = AddressFingerprint();
                return true;
            }
        }

        /// <summary>
        /// Waits until the voice button actually exists in the page.
        ///
        /// <para>This is the difference between the shortcut working on the first press and needing
        /// a second one. Every other readiness signal — <c>readyState</c>, "some buttons exist" —
        /// goes true well before Google Translate has finished building its controls.</para>
        /// </summary>
        private bool WaitForVoiceButton(TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            var started = DateTime.UtcNow;
            Log(FormattableString.Invariant($"waiting for the voice button (up to {timeout.TotalSeconds:N0}s)"));

            while (DateTime.UtcNow < deadline)
            {
                if (TryScript($@"return document.querySelector('button[jsname=""{VoiceButtonJsName}""]') !== null;"))
                {
                    Log(FormattableString.Invariant($"voice button appeared after {(DateTime.UtcNow - started).TotalSeconds:N1}s"));
                    return true;
                }

                // Fall back to the user's own selector, in case Google has changed the jsname and
                // they have already corrected it in Settings.
                foreach (var xpath in MicXPaths())
                {
                    try
                    {
                        if (_driver.FindElements(By.XPath(xpath)).Count > 0) return true;
                    }
                    catch (Exception ex) { Debug.WriteLine($"[GoogleTranslateEngine] probe '{xpath}': {ex.Message}"); }
                }

                Thread.Sleep(200);
            }

            Log(FormattableString.Invariant($"voice button did not appear within {timeout.TotalSeconds:N0}s"));
            return false;
        }

        #endregion

        #region Reading and clearing text

        /// <summary>
        /// Reads whatever Google Translate currently has in its source box.
        ///
        /// <para>Runs entirely as one script so the page is sampled at a single instant — reading
        /// through several round trips would catch the box mid-revision. The chain of selectors
        /// (aria-label, then class, then any visible textarea) exists because Google changes the
        /// page's structure without notice and the labels are language-specific.</para>
        /// </summary>
        public Task<string> ReadRecognizedTextAsync() => Task.Run(() =>
        {
            if (!IsBrowserOpen) return string.Empty;

            var labels = string.Join(",", AriaLabels().Select(l => "\"" + l.Replace("\"", "\\\"") + "\""));
            var classes = string.Join(",", ClassSelectors().Select(c => "\"" + c.Replace("\"", "\\\"") + "\""));

            var script = $@"
                try {{
                    var labels = [{labels}];
                    for (var i = 0; i < labels.length; i++) {{
                        var t = document.querySelector('textarea[aria-label=""' + labels[i] + '""]');
                        if (t && t.value && t.value.trim()) return t.value.trim();
                    }}

                    var classes = [{classes}];
                    for (var j = 0; j < classes.length; j++) {{
                        var els = document.querySelectorAll(classes[j]);
                        for (var k = 0; k < els.length; k++) {{
                            if (els[k].value && els[k].value.trim()) return els[k].value.trim();
                        }}
                    }}

                    var all = document.querySelectorAll('textarea');
                    for (var m = 0; m < all.length; m++) {{
                        if (all[m].value && all[m].value.trim() && all[m].offsetParent !== null)
                            return all[m].value.trim();
                    }}

                    return '';
                }} catch (e) {{ return ''; }}";

            var result = TryScriptValue(script);
            if (!string.IsNullOrEmpty(result)) return result;

            // If scripting failed outright, fall back to WebDriver's own element lookup.
            return ReadViaElements();
        });

        /// <summary>
        /// Empties the source box and tells the page, so recognition starts from nothing.
        ///
        /// <para>Returns whatever is <em>still</em> in the box — empty when the clear worked, and null
        /// when the page could not be asked at all. It is checked rather than assumed because the
        /// page does not always comply: after a long session, or once its own speech recognition has
        /// errored, Google Translate puts the previous phrase straight back. Treating that as new
        /// speech is what made Cloudict type the same sentence again and again until it was stopped
        /// by hand.</para>
        /// </summary>
        public async Task<string> ClearSourceTextAsync()
        {
            if (!IsBrowserOpen) return null;

            await _micLock.WaitAsync().ConfigureAwait(false);
            try
            {
                // A recognizer still running from before — left on by a stop that did not take, or
                // by the page itself — holds the last phrase it heard, and writes the whole of it
                // back into the box a moment after the box is emptied. A new session then typed that
                // old phrase as if it had just been said: the "after an idle spell it typed what I
                // said earlier" report. It is switched off, and given time to finish, first.
                if (MicState() == "on")
                {
                    Log("the page was still listening before a new session; stopping it before clearing");
                    await Task.Run(StopListeningCore).ConfigureAwait(false);
                    await Task.Delay(700).ConfigureAwait(false);
                }

                return await ClearCoreAsync().ConfigureAwait(false);
            }
            finally { _micLock.Release(); }
        }

        private async Task<string> ClearCoreAsync()
        {
            if (!IsBrowserOpen) return null;

            var labels = string.Join(",", AriaLabels().Select(l => "\"" + l.Replace("\"", "\\\"") + "\""));

            for (int attempt = 0; attempt < 3; attempt++)
            {
                await Task.Run(() => TryScript($@"
                    try {{
                        // Google's own clear button first. Emptying .value only changes the DOM; the
                        // page keeps its own idea of the phrase and can put it straight back, which
                        // is exactly how a finished sentence ended up being typed a second time.
                        // Pressing the button the user would press resets that state properly.
                        var clearBtn = document.querySelector(
                            'button[jsname=""{ClearButtonJsName}""], button[aria-label=""Clear source text""], button[aria-label=""پاک کردن متن منبع""]');
                        if (clearBtn && clearBtn.offsetParent !== null) {{
                            try {{ clearBtn.click(); }} catch (e) {{ }}
                        }}

                        // Then the box itself, addressed by the labels the user configured before any
                        // guesswork. Both events are dispatched: some of the page's handlers listen
                        // for 'change' rather than 'input', and one without the other leaves half of
                        // its state stale.
                        var cleared = false;
                        var labels = [{labels}];
                        for (var i = 0; i < labels.length; i++) {{
                            var el = document.querySelector('textarea[aria-label=""' + labels[i] + '""]');
                            if (el) {{
                                el.value = '';
                                el.dispatchEvent(new Event('input', {{ bubbles: true }}));
                                el.dispatchEvent(new Event('change', {{ bubbles: true }}));
                                cleared = true;
                            }}
                        }}

                        if (!cleared) {{
                            var all = document.querySelectorAll('textarea');
                            for (var j = 0; j < all.length; j++) {{
                                if (all[j].offsetParent !== null) {{
                                    all[j].value = '';
                                    all[j].dispatchEvent(new Event('input', {{ bubbles: true }}));
                                    all[j].dispatchEvent(new Event('change', {{ bubbles: true }}));
                                }}
                            }}
                        }}

                        return true;
                    }} catch (e) {{ return false; }}"));

                // The page restores the value asynchronously when it is going to restore it at all,
                // so a read taken in the same breath as the write always looks like success.
                await Task.Delay(250);

                var remaining = await Task.Run(ReadVisibleSourceText);
                if (remaining != null && remaining.Length == 0) return string.Empty;

                Log($"clear attempt {attempt + 1} left text behind");
            }

            return await Task.Run(ReadVisibleSourceText);
        }

        /// <summary>
        /// The contents of the visible source box, with none of <see cref="ReadRecognizedTextAsync"/>'s
        /// fallbacks — an empty answer here has to mean "the box is empty", not "nothing was found".
        /// Null when the page could not be queried at all.
        /// </summary>
        private string ReadVisibleSourceText()
        {
            if (!IsBrowserOpen) return null;

            return TryScriptValue(@"
                try {
                    var all = document.querySelectorAll('textarea');
                    for (var i = 0; i < all.length; i++) {
                        if (all[i].offsetParent !== null && all[i].value && all[i].value.trim())
                            return all[i].value.trim();
                    }
                    return '';
                } catch (e) { return ''; }");
        }

        private IEnumerable<string> AriaLabels()
        {
            var configured = _settings()?.TextBoxAriaLabels;
            if (configured != null)
                foreach (var label in configured.Where(l => !string.IsNullOrWhiteSpace(l)))
                    yield return label.Trim();

            // Language-specific labels Google uses; harmless when they do not match.
            yield return "Source text";
            yield return "متن منبع";
            yield return "متن برای ترجمه";
            yield return "Text to translate";
            yield return "نوشتار مبدأ";
            yield return "نوشتن متن";
        }

        private IEnumerable<string> ClassSelectors()
        {
            var configured = _settings()?.TextBoxClassSelectors;
            if (configured != null)
                foreach (var selector in configured.Where(s => !string.IsNullOrWhiteSpace(s)))
                    yield return "textarea." + selector.Trim().TrimStart('.');

            yield return "textarea[jsname]";
            yield return "textarea[data-initial-value]";
        }

        private string ReadViaElements()
        {
            try
            {
                foreach (var label in AriaLabels())
                {
                    try
                    {
                        var element = _driver.FindElement(By.CssSelector($"textarea[aria-label='{label}']"));
                        var value = element.GetAttribute("value");
                        if (!string.IsNullOrEmpty(value)) return value;
                    }
                    catch (Exception ex) { Debug.WriteLine($"[GoogleTranslateEngine] aria '{label}': {ex.Message}"); }
                }

                foreach (var selector in ClassSelectors())
                {
                    try
                    {
                        foreach (var element in _driver.FindElements(By.CssSelector(selector)))
                        {
                            var value = element.GetAttribute("value");
                            if (!string.IsNullOrEmpty(value)) return value;
                        }
                    }
                    catch (Exception ex) { Debug.WriteLine($"[GoogleTranslateEngine] selector '{selector}': {ex.Message}"); }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GoogleTranslateEngine] element fallback failed: {ex.Message}");
            }

            return string.Empty;
        }

        #endregion

        #region Page health: consent, recovery and network changes

        /// <summary>
        /// Watches the page's own speech recognizer, so a stop can be told apart from a failure.
        ///
        /// <para>Google Translate's microphone is the browser's Web Speech API. The voice button only
        /// says "on" or "off"; the recognizer itself says <em>why</em> it stopped — nobody spoke
        /// (<c>no-speech</c>), the connection to Google failed (<c>network</c>), or it was cut off
        /// in the middle of speech. Without that, an idle timeout and a session that broke while the
        /// user was talking looked identical, and both were treated as the idle case.</para>
        ///
        /// <para>Read-only: listeners are added beside the page's own, nothing the page does is
        /// changed, and nothing leaves the page. Registered before the page's scripts run, and kept
        /// for every later load of the page.</para>
        /// </summary>
        private const string SpeechWatchScript = @"
(function () {
  if (window.__cloudictSpeech) return;
  var s = window.__cloudictSpeech = { running: false, startedAt: 0, endedAt: 0, error: '', resultAt: 0, speaking: false, stopAt: 0 };
  function watch(R) {
    if (!R || !R.prototype || R.prototype.__cloudictWatched) return;
    R.prototype.__cloudictWatched = true;
    var start = R.prototype.start, stop = R.prototype.stop, abort = R.prototype.abort;
    R.prototype.start = function () {
      if (!this.__cloudictListening) {
        this.__cloudictListening = true;
        this.addEventListener('start', function () { s.running = true; s.startedAt = Date.now(); s.endedAt = 0; s.error = ''; s.speaking = false; s.resultAt = 0; s.stopAt = 0; });
        this.addEventListener('speechstart', function () { s.speaking = true; });
        this.addEventListener('speechend', function () { s.speaking = false; });
        this.addEventListener('result', function () { s.resultAt = Date.now(); });
        this.addEventListener('error', function (e) { s.error = String((e && e.error) || 'unknown'); });
        this.addEventListener('end', function () { s.running = false; s.endedAt = Date.now(); });
      }
      return start.apply(this, arguments);
    };
    if (stop) R.prototype.stop = function () { s.stopAt = Date.now(); return stop.apply(this, arguments); };
    if (abort) R.prototype.abort = function () { s.stopAt = Date.now(); return abort.apply(this, arguments); };
  }
  watch(window.webkitSpeechRecognition);
  if (window.SpeechRecognition !== window.webkitSpeechRecognition) watch(window.SpeechRecognition);
})();";

        private void InstallSpeechWatch()
        {
            if (_driver is not ChromiumDriver chromium) return;
            try
            {
                chromium.ExecuteCdpCommand("Page.addScriptToEvaluateOnNewDocument",
                    new Dictionary<string, object> { ["source"] = SpeechWatchScript });
            }
            catch (Exception ex)
            {
                // Recovery then falls back on the button alone, exactly as before.
                Log($"speech watch unavailable: {ex.GetType().Name}");
            }
        }

        /// <summary>
        /// Why the page's microphone went off by itself. Only meaningful once it has been seen off.
        /// </summary>
        public Task<PageStopKind> ClassifyPageStopAsync() => Task.Run(() =>
        {
            if (_sessionLost) return PageStopKind.Fault;
            if (!IsBrowserOpen) return PageStopKind.Unknown;

            var json = TryScriptValue(@"
                var s = window.__cloudictSpeech;
                if (!s) return '';
                var c = {}; for (var k in s) c[k] = s[k];
                c.now = Date.now();
                return JSON.stringify(c);");

            if (_sessionLost) return PageStopKind.Fault;
            if (string.IsNullOrEmpty(json)) return PageStopKind.Unknown;

            SpeechWatchState state;
            try
            {
                var o = JObject.Parse(json);
                state = new SpeechWatchState
                {
                    Running = (bool?)o["running"] ?? false,
                    StartedAt = (long?)o["startedAt"] ?? 0,
                    EndedAt = (long?)o["endedAt"] ?? 0,
                    Error = (string)o["error"] ?? string.Empty,
                    ResultAt = (long?)o["resultAt"] ?? 0,
                    Speaking = (bool?)o["speaking"] ?? false,
                    StopAt = (long?)o["stopAt"] ?? 0,
                    Now = (long?)o["now"] ?? 0
                };
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GoogleTranslateEngine] speech state: {ex.Message}");
                return PageStopKind.Unknown;
            }

            var kind = Classify(state, out var networkFailure);

            // A session that heard speech, or simply ran its course, proves the page can work: the
            // escalation below is for failures in a row only.
            if (kind == PageStopKind.Idle || (state.ResultAt > state.StartedAt && state.StartedAt > 0 && !networkFailure))
                Interlocked.Exchange(ref _networkFailures, 0);

            // Each failed session counts once, however many times it is looked at.
            if (networkFailure && state.EndedAt > 0 && Interlocked.Exchange(ref _countedEnd, state.EndedAt) != state.EndedAt)
            {
                var failures = Interlocked.Increment(ref _networkFailures);
                Log($"recognition failed on the network or at once ({failures} in a row)");
            }

            if (kind != PageStopKind.Unknown)
                Log($"page microphone went off: {kind} (error '{state.Error}', speaking {state.Speaking}, " +
                    $"last result {(state.ResultAt > 0 ? (state.EndedAt - state.ResultAt) + " ms before the end" : "none")})");

            return kind;
        });

        /// <summary>What the speech watch recorded about the page's last recognition session.</summary>
        internal sealed class SpeechWatchState
        {
            public bool Running;
            public long StartedAt, EndedAt, ResultAt, StopAt, Now;
            public string Error = string.Empty;
            public bool Speaking;
        }

        /// <summary>
        /// A session that ended with a result this recently was cut off mid-speech, not left idle.
        /// Google's own silence timeouts come at least eight seconds after the last word.
        /// </summary>
        internal const int CutOffWindowMs = 4000;

        /// <summary>A session this short that heard nothing did not really start.</summary>
        internal const int StillbornMs = 1500;

        /// <summary>
        /// Sorts a finished recognition session into idle or fault. Measured against the live page
        /// (Chrome, December 2026): silence from the start ends with <c>no-speech</c> eight seconds
        /// in; silence after speech ends cleanly about fourteen seconds after the last word. Both are
        /// Google deciding nobody is talking — the case the "keep listening" switch is about. A
        /// network error, a session that dies the moment it starts, or one that ends while words are
        /// still arriving is a failure, and is recovered whatever that switch says.
        /// </summary>
        internal static PageStopKind Classify(SpeechWatchState s, out bool networkFailure)
        {
            networkFailure = false;
            if (s == null || s.StartedAt == 0 || s.Running) return PageStopKind.Unknown;

            var end = s.EndedAt > 0 ? s.EndedAt : s.Now;
            var heardSomething = s.ResultAt >= s.StartedAt && s.ResultAt > 0;
            var stoppedOnPurpose = s.StopAt >= s.StartedAt && s.StopAt > 0;

            switch (s.Error)
            {
                case "no-speech":
                    return PageStopKind.Idle;

                case "network":
                    networkFailure = true;
                    return PageStopKind.Fault;

                case "aborted":
                    return stoppedOnPurpose ? PageStopKind.Idle : PageStopKind.Fault;

                case "":
                    break;

                default:
                    // audio-capture, not-allowed, service-not-allowed and anything new.
                    return PageStopKind.Fault;
            }

            // Ended without an error. Someone pressed the button (in the helper window itself): that
            // is a stop, not a failure.
            if (stoppedOnPurpose) return PageStopKind.Idle;

            if (!heardSomething && end - s.StartedAt < StillbornMs)
            {
                networkFailure = true;
                return PageStopKind.Fault;
            }

            if (s.Speaking || (heardSomething && end - s.ResultAt < CutOffWindowMs))
                return PageStopKind.Fault;

            return PageStopKind.Idle;
        }

        /// <summary>
        /// Google's consent cookie, preset so its "Before you continue" page never appears.
        ///
        /// <para>From a European address Google redirects every first visit to
        /// <c>consent.google.com</c> until a choice is recorded in this cookie (measured: a 302 to the
        /// consent page without it, the translator directly with it). The helper starts with a fresh
        /// profile each time, so the question came back with every new browser — and since a VPN can
        /// put the machine in Europe from one connection to the next, it seemed to come and go with
        /// the IP address. <c>CAI</c> is the minimal recorded answer, the one widely used tools set
        /// for the same purpose; it records a decision, not consent to anything more.</para>
        /// </summary>
        private void PresetConsentCookie()
        {
            if (_driver is not ChromiumDriver chromium) return;
            try
            {
                chromium.ExecuteCdpCommand("Network.setCookie", new Dictionary<string, object>
                {
                    ["name"] = "SOCS",
                    ["value"] = "CAI",
                    ["domain"] = ".google.com",
                    ["path"] = "/",
                    ["secure"] = true,
                    ["sameSite"] = "Lax",
                    ["expires"] = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds()
                });
            }
            catch (Exception ex)
            {
                Log($"could not preset the consent cookie: {ex.GetType().Name}");
            }
        }

        private bool OnConsentPage() => HostStartsWith("consent.");

        private bool OnTranslatePage() => HostStartsWith("translate.");

        private bool HostStartsWith(string prefix)
        {
            try
            {
                var url = _driver?.Url;
                return Uri.TryCreate(url, UriKind.Absolute, out var uri)
                       && uri.Host.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                NoteFailure(ex);
                return false;
            }
        }

        /// <summary>
        /// Gets past Google's consent page without the user: first by setting the cookie and going
        /// straight back to the translator, then by submitting the page's own "Reject all" form. Two
        /// different consent pages were seen during testing, so neither is relied on alone.
        /// </summary>
        private bool PassConsentPage()
        {
            Log("Google asked for cookie consent; answering it");

            PresetConsentCookie();
            _driver.Navigate().GoToUrl(BuildUrl());
            if (!OnConsentPage()) return true;

            // The variant with plain forms: "Reject all" is the one that sets set_eom=true. Language-
            // independent, unlike the buttons' labels.
            var submitted = TryScript(@"
                var forms = document.forms;
                for (var i = 0; i < forms.length; i++) {
                    var f = forms[i];
                    if (/\/save/.test(f.action || '') && f.querySelector('input[name=""set_eom""][value=""true""]')) { f.submit(); return true; }
                }
                return false;");

            if (!submitted) return false;

            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(300);
                if (!OnConsentPage() && OnTranslatePage()) return true;
            }
            return false;
        }

        /// <summary>
        /// Puts the page in a state the microphone can work in before it is switched on: a new
        /// browser if the old one is gone or keeps failing on the network, a fresh page if it is
        /// stale or has been taken away from the translator. Does nothing, quickly, when all is well.
        /// </summary>
        private bool EnsureUsablePage()
        {
            if (_sessionLost || !DriverResponds())
            {
                Log("the helper browser no longer responds; opening a new one");
                return RebuildBrowser();
            }

            var failures = Volatile.Read(ref _networkFailures);
            if (failures >= 3)
            {
                Log("recognition kept failing on a reloaded page; opening a new browser");
                Interlocked.Exchange(ref _networkFailures, 0);
                return RebuildBrowser();
            }

            if (failures == 2 || _pageStale || !OnTranslatePage())
                return ReloadPage();

            return true;
        }

        private bool DriverResponds()
        {
            if (_driver == null) return false;
            try
            {
                _ = _driver.Url;
                return true;
            }
            catch (Exception ex)
            {
                NoteFailure(ex);
                return !_sessionLost;
            }
        }

        /// <summary>Loads Google Translate again in the open browser.</summary>
        private bool ReloadPage()
        {
            lock (_gate)
            {
                if (_driver == null || _sessionLost) return false;

                Report("Main_St_ReloadingPage");
                Log("reloading Google Translate");
                _trafficBlocked = false;

                try
                {
                    if (!LoadPageWithRetries(2)) return false;
                    SetMicrophonePermission("granted");
                    return true;
                }
                catch (Exception ex)
                {
                    NoteFailure(ex);
                    Log($"reload failed: {ex.GetType().Name}");
                    return false;
                }
            }
        }

        /// <summary>
        /// Closes whatever is left of the helper browser and opens a new one — what the user used
        /// to do by hand from Cloudict's window, and the only cure once the browser has gone away.
        /// </summary>
        private bool RebuildBrowser()
        {
            lock (_gate)
            {
                Report("Main_St_RestartingBrowser");
                CloseInternal();

                if (!OpenBrowserCore(CancellationToken.None)) return false;

                SetMicrophonePermission("granted");
                return true;
            }
        }

        /// <summary>
        /// While dictation runs: the helper's processes ahead of others, Wi-Fi scans paused, and the
        /// page's own background requests held back (see <see cref="SetBackgroundTrafficBlocked"/>).
        /// All of it undone when dictation stops. Governed by <see cref="AppSettings.PrioritizeSpeech"/>.
        /// </summary>
        private void ApplySpeechPriority(bool listening)
        {
            var wanted = listening && _settings()?.PrioritizeSpeech != false;

            if (wanted) BoostHelperProcesses();
            SetLowLatencyNetwork(wanted);
            SetBackgroundTrafficBlocked(wanted);
        }

        private void BoostHelperProcesses()
        {
            if (_settings()?.PrioritizeSpeech == false) return;

            var priority = Priority;
            var service = _service;
            if (priority == null || !priority.IsSupported || service == null) return;

            try { priority.BoostProcessTree(service.ProcessId); }
            catch (Exception ex) { Log($"could not raise the helper's priority: {ex.GetType().Name}"); }
        }

        private void SetLowLatencyNetwork(bool enabled)
        {
            var priority = Priority;
            if (priority == null || !priority.IsSupported || _lowLatency == enabled) return;

            try
            {
                priority.SetLowLatencyNetwork(enabled);
                _lowLatency = enabled;
            }
            catch (Exception ex) { Log($"low-latency network: {ex.GetType().Name}"); }
        }

        /// <summary>
        /// Requests the Google Translate page makes on its own while it is being dictated into, none
        /// of which recognition needs.
        ///
        /// <para>Measured over 17 seconds of dictation: 14 translation requests (<c>MkEWBc</c>, one
        /// for nearly every change of the recognised text), 26 follow-ups (<c>rPsWke</c>), and 33
        /// telemetry beacons — around five requests a second, sharing the connection with the
        /// recording being sent to Google. On a slow line they queue in front of it. Held back
        /// while the microphone is on, the page's recognition carried on exactly as before (verified
        /// against the live page); the translation simply catches up when dictation stops.</para>
        /// </summary>
        private static readonly string[] BackgroundTraffic =
        {
            "*rpcids=MkEWBc*",
            "*rpcids=rPsWke*",
            "*/TranslateWebserverUi/jserror*",
            "*play.google.com/log*"
        };

        private void SetBackgroundTrafficBlocked(bool block)
        {
            if (_driver is not ChromiumDriver chromium || _sessionLost) return;
            if (!block && !_trafficBlocked) return;

            try
            {
                // Blocking only takes effect with the network domain on (verified: without it the
                // requests went out regardless).
                if (block && !_networkDomainEnabled)
                {
                    chromium.ExecuteCdpCommand("Network.enable", new Dictionary<string, object>());
                    _networkDomainEnabled = true;
                }

                chromium.ExecuteCdpCommand("Network.setBlockedURLs", new Dictionary<string, object>
                {
                    ["urls"] = block ? BackgroundTraffic : Array.Empty<string>()
                });
                _trafficBlocked = block;
            }
            catch (Exception ex)
            {
                NoteFailure(ex);
                Log($"could not {(block ? "hold back" : "release")} the page's background requests: {ex.GetType().Name}");
            }
        }

        /// <summary>
        /// The machine's network addresses changed — a reconnect, a VPN coming up or going down, a
        /// different Wi-Fi.
        ///
        /// <para>A page left open across that is the one that failed the moment its microphone was
        /// next switched on. While nobody is dictating it is now simply loaded again, a few seconds
        /// after the network settles, so it is fresh before it is needed. During dictation it is left
        /// alone: if recognition does break, the recovery above deals with it, and if it does not,
        /// there is nothing to fix.</para>
        /// </summary>
        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            if (_disposed) return;

            try
            {
                // Changes come in bursts while an adapter reconnects; act once it has settled.
                _networkSettle ??= new Timer(_ => RefreshAfterNetworkChange(), null, Timeout.Infinite, Timeout.Infinite);
                _networkSettle.Change(TimeSpan.FromSeconds(4), Timeout.InfiniteTimeSpan);
            }
            catch (Exception ex) { Debug.WriteLine($"[GoogleTranslateEngine] network change: {ex.Message}"); }
        }

        private void RefreshAfterNetworkChange()
        {
            try
            {
                if (_disposed || !IsBrowserOpen) return;

                var now = AddressFingerprint();
                if (now == null || now == _pageAddresses) return;   // nothing that matters changed

                Log("the network changed since the page was loaded");

                if (IsListening) return;

                // Never in the middle of a start, stop or reset; if one is running the page is
                // marked and the next start reloads it.
                _pageStale = true;
                if (!_micLock.Wait(0)) return;
                try
                {
                    if (IsListening || !IsBrowserOpen || !_pageStale) return;
                    if (ReloadPage()) Report("Main_St_PageRefreshedAfterNetwork");
                }
                finally { _micLock.Release(); }
            }
            catch (Exception ex)
            {
                Log($"refresh after a network change failed: {ex.GetType().Name}");
            }
        }

        /// <summary>The machine's own addresses, as one comparable string. Null if they cannot be read.</summary>
        private static string AddressFingerprint()
        {
            try
            {
                var addresses = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                                && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(a => a.Address))
                    .Where(a => !a.IsIPv6LinkLocal)
                    .Select(a => a.ToString())
                    .OrderBy(a => a, StringComparer.Ordinal);

                return string.Join(",", addresses);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GoogleTranslateEngine] addresses: {ex.Message}");
                return null;
            }
        }

        #endregion

        #region Scripting helpers

        private bool TryScript(string script)
        {
            try
            {
                var result = ((IJavaScriptExecutor)_driver).ExecuteScript(script);
                return result is bool ok && ok;
            }
            catch (Exception ex)
            {
                NoteFailure(ex);
                return false;
            }
        }

        private string TryScriptValue(string script)
        {
            try
            {
                return ((IJavaScriptExecutor)_driver).ExecuteScript(script)?.ToString() ?? string.Empty;
            }
            catch (Exception ex)
            {
                NoteFailure(ex);
                return null;
            }
        }

        private void NoteFailure(Exception ex)
        {
            Debug.WriteLine($"[GoogleTranslateEngine] script failed: {ex.Message}");

            if (!_sessionLost && _driver != null && IsSessionLost(ex))
            {
                _sessionLost = true;
                Log($"the helper browser is gone ({ex.GetType().Name}); it will be reopened on the next start");
            }
        }

        /// <summary>
        /// True for the failures that mean the browser itself is gone, as opposed to a script that
        /// merely failed on the page. Matched on ChromeDriver's own wording, which has been stable
        /// for years, and on the driver no longer answering at all.
        /// </summary>
        internal static bool IsSessionLost(Exception ex)
        {
            if (ex is NoSuchWindowException) return true;
            if (ex is not WebDriverException) return false;
            if (ex is WebDriverTimeoutException) return false;
            if (ex.InnerException is System.Net.Http.HttpRequestException) return true;

            var message = ex.Message ?? string.Empty;
            return new[]
            {
                "invalid session id", "chrome not reachable", "msedge not reachable", "disconnected",
                "no such window", "target window already closed", "session deleted",
                "unknown exception was encountered sending an HTTP request"
            }.Any(m => message.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private bool TryClickAny(IEnumerable<string> xpaths)
        {
            foreach (var xpath in xpaths)
            {
                try
                {
                    var element = _driver.FindElement(By.XPath(xpath));
                    if (element == null || !element.Displayed) continue;

                    element.Click();
                    return true;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[GoogleTranslateEngine] xpath '{xpath}': {ex.Message}");
                }
            }

            return false;
        }

        #endregion

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try { NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged; }
            catch (Exception ex) { Debug.WriteLine($"[GoogleTranslateEngine] network watch: {ex.Message}"); }
            _networkSettle?.Dispose();

            lock (_gate) CloseInternal();
        }
    }

    /// <summary>
    /// What a microphone reset actually achieved. Both halves are reported because a reset that
    /// half-worked is worse than one that plainly failed: text left in the source box is read back
    /// as new speech, and a microphone that never came on leaves the session listening to nothing.
    /// </summary>
    public sealed class MicResetResult
    {
        public MicResetResult(bool sourceCleared, string remainingText, bool listening)
        {
            SourceCleared = sourceCleared;
            RemainingText = remainingText ?? string.Empty;
            Listening = listening;
        }

        /// <summary>True only when the source box was <em>confirmed</em> empty afterwards.</summary>
        public bool SourceCleared { get; }

        /// <summary>What the box still holds. Empty when it was cleared or could not be read.</summary>
        public string RemainingText { get; }

        /// <summary>True when the voice button came back on.</summary>
        public bool Listening { get; }
    }
}
