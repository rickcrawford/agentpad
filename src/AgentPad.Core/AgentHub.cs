namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;

    public readonly record struct WorkspaceSummary(
        Int32 Running,
        Int32 Waiting,
        Boolean UrgentWaiting,
        Int32 Done,
        Boolean HasQuestion,
        String ActiveLabel,
        Int32 Clearable = 0);

    /// <summary>
    /// Owns the live state: watches the status and question folders, keeps the board, prompt deck,
    /// steering mode and choreographer up to date, runs the animation clock, and tells keys &amp; dials
    /// when to update.
    /// </summary>
    public sealed class AgentHub : IDisposable
    {
        private readonly Object _gate = new();
        private readonly SlotStore _store;
        private readonly PromptStore _prompts;
        private readonly SteeringStore _steering;
        private readonly Board _board = new();
        private readonly Choreographer _choreographer = new();
        private readonly Boolean[] _animated = new Boolean[Board.Keys];
        private readonly String[] _signatures = new String[Board.Keys];
        private readonly CachedKeyFrame[] _cachePrimary = new CachedKeyFrame[Board.Keys];
        private readonly CachedKeyFrame[] _cacheSecondary = new CachedKeyFrame[Board.Keys];
        private readonly Func<Double> _clock;
        private readonly Func<Double> _idleSeconds;
        private readonly String _rootDir;
        private readonly IReadOnlyList<LauncherSpec> _launchers;
        private Timer _refreshTimer;
        private Timer _animTimer;
        private Boolean _animRunning;
        private Int32 _refreshPeriodMs = 1000;
        private FileSystemWatcher _watcher;
        private FileSystemWatcher _promptWatcher;
        private FileSystemWatcher _configWatcher;
        private Int32 _pendingRefresh;
        private Int32 _inRefresh;
        private Int32 _inAnimTick;
        private Int32 _waitingCursor;
        private String _activeQuestionId;
        private Int32 _selectedOption = -1;
        private Int32 _selectedKey = -1;
        private Double _selectedUntil;
        private Int64 _scrubFocusSeq;
        private WorkspaceSummary _summary;

        public AgentHub(
            SlotStore store = null,
            Func<Double> clock = null,
            PromptStore prompts = null,
            SteeringStore steering = null,
            Func<Double> idleSeconds = null,
            PadSettings settings = null)
        {
            this._store = store ?? new SlotStore(SlotStore.DefaultDir);
            this._rootDir = Path.GetDirectoryName(this._store.Directory);
            this._clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
            this._idleSeconds = idleSeconds ?? SystemIdle.GetIdleSeconds;
            this._prompts = prompts ?? new PromptStore(this._rootDir, () => (Int64)this._clock());
            this._steering = steering ?? new SteeringStore(this._rootDir);
            this.Settings = settings ?? PadSettings.Load(this._rootDir);
            this._store.DoneSeconds = this.Settings.DoneSeconds;
            this._launchers = this.Settings.Launchpad ? Launchpad.Resolve(this.Settings.Launchers) : null;
        }

        /// <summary>Raised when key <c>i</c> has actually changed and should be redrawn.</summary>
        public event Action<Int32> KeyChanged;

        /// <summary>Raised when the number of agents waiting on you changes.</summary>
        public event Action WaitingChanged;

        /// <summary>Raised when steering mode / effort or dial state changes.</summary>
        public event Action SteeringChanged;

        /// <summary>Raised when the closed workspace entry tile summary changes (zero idle redraws).</summary>
        public event Action SummaryChanged;

        public PadSettings Settings { get; }

        public Int32 WaitingCount { get; private set; }

        public WorkspaceSummary Summary
        {
            get
            {
                lock (this._gate)
                {
                    return this._summary;
                }
            }
        }

        public SteeringState CurrentSteering => this._steering.Load();

        public Boolean HasActiveQuestion
        {
            get
            {
                lock (this._gate)
                {
                    return this._activeQuestionId != null;
                }
            }
        }

        public void Start()
        {
            this.Stop();
            Directory.CreateDirectory(this._store.Directory);
            Directory.CreateDirectory(this._prompts.QuestionsDir);
            Directory.CreateDirectory(this._prompts.AnswersDir);
            lock (this._gate)
            {
                Array.Clear(this._signatures, 0, Board.Keys);
                Array.Clear(this._cachePrimary, 0, Board.Keys);
                Array.Clear(this._cacheSecondary, 0, Board.Keys);
            }

            this._refreshPeriodMs = 1000;
            this._refreshTimer = new Timer(_ => this.RefreshTimerTick(), null, 1000, 1000);
            this._animRunning = false;
            this._animTimer = new Timer(_ => this.AnimationTick(), null, Timeout.Infinite, Timeout.Infinite);
            this.Refresh();

            this._watcher = TryWatch(this._store.Directory);
            this._promptWatcher = TryWatch(this._prompts.QuestionsDir);
            this._configWatcher = this.TryWatchConfig();
        }

        private void StartAnimTimer()
        {
            lock (this._gate)
            {
                this.SyncAnimTimerLocked(this.AnyAnimatedLocked(this._clock()));
            }
        }

        private Boolean AnyAnimatedLocked(Double now)
        {
            if (!this.Settings.Animations)
            {
                return false;
            }

            if (this._activeQuestionId == null && this._choreographer.Current?.IsActive(now) == true)
            {
                return true;
            }

            for (var i = 0; i < Board.Keys; i++)
            {
                if (this._animated[i])
                {
                    return true;
                }
            }

            return false;
        }

        private void SyncAnimTimerLocked(Boolean shouldAnimate)
        {
            if (this._animTimer == null)
            {
                return;
            }

            if (!shouldAnimate || !this.Settings.Animations)
            {
                if (this._animRunning)
                {
                    this._animRunning = false;
                    this._animTimer.Change(Timeout.Infinite, Timeout.Infinite);
                }

                return;
            }

            var period = (Int32)Math.Round(1000.0 / Math.Clamp(this.Settings.Fps, 2, 15));
            this._animRunning = true;
            this._animTimer.Change(period, period);
        }

        private FileSystemWatcher TryWatch(String dir)
        {
            try
            {
                var w = new FileSystemWatcher(dir, "*.json")
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                    EnableRaisingEvents = true,
                };
                w.Changed += (_, _) => this.RefreshSoon();
                w.Created += (_, _) => this.RefreshSoon();
                w.Deleted += (_, _) => this.RefreshSoon();
                w.Renamed += (_, _) => this.RefreshSoon();
                return w;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public void Stop()
        {
            this._animRunning = false;
            this._refreshTimer?.Dispose();
            this._refreshTimer = null;
            this._animTimer?.Dispose();
            this._animTimer = null;
            this._watcher?.Dispose();
            this._watcher = null;
            this._promptWatcher?.Dispose();
            this._promptWatcher = null;
            this._configWatcher?.Dispose();
            this._configWatcher = null;
        }

        private FileSystemWatcher TryWatchConfig()
        {
            try
            {
                if (String.IsNullOrEmpty(this._rootDir) || !Directory.Exists(this._rootDir))
                {
                    return null;
                }

                var w = new FileSystemWatcher(this._rootDir, "config.json")
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                    EnableRaisingEvents = true,
                };
                void Reload(Object s, FileSystemEventArgs e)
                {
                    var fresh = PadSettings.Load(this._rootDir);
                    var timerChanged = false;
                    lock (this._gate)
                    {
                        timerChanged = this.Settings.Animations != fresh.Animations || this.Settings.Fps != fresh.Fps;
                        this.Settings.Animations = fresh.Animations;
                        this.Settings.Fps = fresh.Fps;
                        this.Settings.Shows = fresh.Shows;
                        this.Settings.IdleShows = fresh.IdleShows;
                        this.Settings.IdleSeconds = fresh.IdleSeconds;
                        this.Settings.DoneSeconds = fresh.DoneSeconds;
                        this._store.DoneSeconds = fresh.DoneSeconds;
                    }

                    if (timerChanged)
                    {
                        this.StartAnimTimer();
                    }

                    this.RefreshSoon();
                    this.SteeringChanged?.Invoke();
                }

                w.Changed += Reload;
                w.Created += Reload;
                w.Renamed += (_, e) => Reload(null, e);
                return w;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public void Dispose() => this.Stop();

        // ── state ───────────────────────────────────────────────────────────────

        private void RefreshTimerTick()
        {
            if (Interlocked.CompareExchange(ref this._inRefresh, 1, 0) != 0)
            {
                return;
            }

            try
            {
                this.Refresh();
            }
            finally
            {
                Interlocked.Exchange(ref this._inRefresh, 0);
            }
        }

        public void Refresh()
        {
            Int32 waiting;
            var summaryChanged = false;
            var dirty = new Boolean[Board.Keys];
            lock (this._gate)
            {
                var now = this._clock();
                var records = this._store.Load();
                var questions = this._prompts.Load();
                var activeQ = questions.FirstOrDefault();

                if (activeQ != null)
                {
                    if (!String.Equals(this._activeQuestionId, activeQ.Id, StringComparison.Ordinal))
                    {
                        this._activeQuestionId = activeQ.Id;
                        this._selectedOption = activeQ.RecommendedIndex;
                    }
                    else
                    {
                        this._selectedOption = Math.Clamp(this._selectedOption, 0, Math.Max(0, activeQ.Options.Count - 1));
                    }
                }
                else
                {
                    this._activeQuestionId = null;
                    this._selectedOption = -1;
                }

                var selKey = activeQ != null ? this._selectedOption : (now < this._selectedUntil ? this._selectedKey : -1);
                this._board.Update(records, (Int64)now, this._launchers, activeQ, selKey);

                if (this.Settings.Shows && activeQ == null)
                {
                    this._choreographer.Update(
                        this._board.Tiles,
                        now,
                        this.Settings.IdleShows,
                        this._idleSeconds(),
                        this.Settings.IdleSeconds);
                }

                var activeShow = activeQ == null && this._choreographer.Current?.IsActive(now) == true
                    ? this._choreographer.Current
                    : null;
                var anyAnimated = false;
                for (var i = 0; i < Board.Keys; i++)
                {
                    var tile = this._board.Tiles[i];
                    var keyShowActive = activeShow != null && activeShow.AffectsKey(i);
                    var tileAnim = IsTileAnimated(tile, now);
                    var sig = SignatureOf(tile, now, keyShowActive);
                    if (!String.Equals(sig, this._signatures[i], StringComparison.Ordinal))
                    {
                        this._signatures[i] = sig;
                        dirty[i] = true;
                    }

                    if (keyShowActive || tileAnim)
                    {
                        this._animated[i] = this.Settings.Animations;
                        anyAnimated = true;
                    }
                    else
                    {
                        this._animated[i] = false;
                    }
                }

                this.SyncAnimTimerLocked(anyAnimated);
                var targetRefreshMs = (records.Count > 0 || questions.Count > 0 || activeShow != null) ? 1000 : 5000;
                if (this._refreshTimer != null && targetRefreshMs != this._refreshPeriodMs)
                {
                    this._refreshPeriodMs = targetRefreshMs;
                    this._refreshTimer.Change(targetRefreshMs, targetRefreshMs);
                }

                var waitingRecords = records.Where(r => r.State == AgentState.NeedsYou).ToList();
                var runningRecords = records.Where(r => r.State == AgentState.Running).ToList();
                var doneCount = records.Count(r => r.State == AgentState.Done);
                var clearableCount = records.Count(r => r.State == AgentState.Done || r.State == AgentState.Idle || r.State == AgentState.Error);
                var urgentWaiting = waitingRecords.Any(r => (now - r.Since) > KeyFace.EscalateAfterSeconds);
                waiting = waitingRecords.Count + questions.Count;

                var activeLabel = activeQ != null
                    ? (activeQ.Project.Length > 0 ? activeQ.Project : "question")
                    : waitingRecords.Count == 1
                        ? waitingRecords[0].Title
                        : runningRecords.Count == 1
                            ? runningRecords[0].Title
                            : "";

                var nextSummary = new WorkspaceSummary(
                    runningRecords.Count,
                    waiting,
                    urgentWaiting,
                    doneCount,
                    activeQ != null,
                    activeLabel,
                    clearableCount);

                if (!nextSummary.Equals(this._summary))
                {
                    this._summary = nextSummary;
                    summaryChanged = true;
                }
            }

            if (waiting != this.WaitingCount)
            {
                this.WaitingCount = waiting;
                this.WaitingChanged?.Invoke();
            }

            if (summaryChanged)
            {
                this.SummaryChanged?.Invoke();
            }

            for (var i = 0; i < Board.Keys; i++)
            {
                if (dirty[i])
                {
                    this.KeyChanged?.Invoke(i);
                }
            }
        }

        private static Boolean IsTileAnimated(Tile tile, Double now) => tile.Kind switch
        {
            TileKind.QuestionHeader => true,
            TileKind.Overflow => tile.Hidden.Any(r => r.State == AgentState.NeedsYou),
            TileKind.Agent => tile.Agent.State == AgentState.Running
                || tile.Agent.State == AgentState.NeedsYou
                || tile.Agent.State == AgentState.Error
                || (tile.Agent.State == AgentState.Done && Math.Max(0, now - tile.Agent.Since) < 1.6),
            _ => false,
        };

        private static String SignatureOf(Tile tile, Double now, Boolean showActive)
        {
            if (showActive)
            {
                return "S:" + now.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            }

            switch (tile.Kind)
            {
                case TileKind.Launcher:
                    return "L:" + tile.Launcher.Id;
                case TileKind.QuestionHeader:
                    return $"QH:{tile.Question.Id}:{(Int64)now}";
                case TileKind.QuestionOption:
                    return $"QO:{tile.Question.Id}:{tile.OptionIndex}:{tile.Selected}";
                case TileKind.QuestionTerminal:
                    return $"QT:{tile.Question.Id}";
                case TileKind.Overflow:
                {
                    var waiting = tile.Hidden.Any(r => r.State == AgentState.NeedsYou);
                    var bucket = waiting ? (Int64)now : 0;
                    return $"O:{tile.OnLaterPage}:{tile.Hidden.Count}:{bucket}:" +
                           String.Join(",", tile.Hidden.Take(4).Select(h => (Int32)h.State));
                }

                case TileKind.Agent:
                {
                    var a = tile.Agent;
                    var inState = Math.Max(0, now - a.Since);
                    var fast = a.State == AgentState.Running || a.State == AgentState.NeedsYou || a.State == AgentState.Error
                               || (a.State == AgentState.Done && inState < 2.0);
                    var bucket = fast ? (Int64)now : (Int64)(inState / 15.0);
                    return $"A:{a.Key}:{(Int32)a.State}:{a.Tool}:{a.Title}:{a.Detail}:{a.Event}:{a.Progress}:{a.Beats.Count}:{tile.Selected}:{bucket}";
                }

                default:
                    return "E";
            }
        }

        private void RefreshSoon()
        {
            if (Interlocked.Exchange(ref this._pendingRefresh, 1) == 1)
            {
                return;
            }

            Task.Delay(80).ContinueWith(_ =>
            {
                Interlocked.Exchange(ref this._pendingRefresh, 0);
                this.Refresh();
            });
        }

        private void AnimationTick()
        {
            if (Interlocked.CompareExchange(ref this._inAnimTick, 1, 0) != 0)
            {
                return;
            }

            try
            {
                Show activeShow = null;
                var cancelledIdle = false;
                var anyStillAnimated = false;
                lock (this._gate)
                {
                    var now = this._clock();
                    if (this._choreographer.IsIdleShowActive && this._choreographer.CancelIfUserActive(this._idleSeconds()))
                    {
                        cancelledIdle = true;
                    }
                    else if (this._activeQuestionId == null && this._choreographer.Current?.IsActive(now) == true)
                    {
                        activeShow = this._choreographer.Current;
                        anyStillAnimated = true;
                    }

                    for (var i = 0; i < Board.Keys; i++)
                    {
                        if (this._animated[i])
                        {
                            anyStillAnimated = true;
                            break;
                        }
                    }

                    if (!cancelledIdle && !anyStillAnimated)
                    {
                        this.SyncAnimTimerLocked(false);
                        return;
                    }
                }

                if (cancelledIdle)
                {
                    this.Refresh();
                    return;
                }

                for (var i = 0; i < Board.Keys; i++)
                {
                    if ((activeShow != null && activeShow.AffectsKey(i)) || this._animated[i])
                    {
                        this.KeyChanged?.Invoke(i);
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref this._inAnimTick, 0);
            }
        }

        /// <summary>Renders key <c>i</c> at the given pixel size, with per-size frame caching to avoid duplicate rasterization.</summary>
        public KeyFrame Render(Int32 key, Int32 width, Int32 height)
        {
            Tile tile;
            Show show;
            Double now;
            String baseSig;
            Int64 animBucket;
            lock (this._gate)
            {
                now = this._clock();
                tile = this._board.Tiles[key];
                show = this._activeQuestionId == null ? this._choreographer.Current : null;
                var keyShowActive = show != null && show.IsActive(now) && show.AffectsKey(key);
                var isAnim = keyShowActive || IsTileAnimated(tile, now);
                baseSig = keyShowActive
                    ? $"SHOW:{(Int32)show.Kind}:{show.Start:0.###}:{SignatureOf(tile, now, false)}"
                    : SignatureOf(tile, now, false);
                animBucket = isAnim && this.Settings.Animations
                    ? (Int64)Math.Floor(now * Math.Clamp(this.Settings.Fps, 2, 15))
                    : 0L;

                var p = this._cachePrimary[key];
                if (p.Frame != null && p.Width == width && p.Height == height && p.Bucket == animBucket && String.Equals(p.Sig, baseSig, StringComparison.Ordinal))
                {
                    return p.Frame;
                }

                var s = this._cacheSecondary[key];
                if (s.Frame != null && s.Width == width && s.Height == height && s.Bucket == animBucket && String.Equals(s.Sig, baseSig, StringComparison.Ordinal))
                {
                    return s.Frame;
                }
            }

            var frame = KeyFace.Render(tile, width, height, now, show, key);
            lock (this._gate)
            {
                this._animated[key] = frame.Animated && this.Settings.Animations;
                var entry = new CachedKeyFrame(width, height, animBucket, baseSig, frame);
                if (this._cachePrimary[key].Frame == null || (this._cachePrimary[key].Width == width && this._cachePrimary[key].Height == height))
                {
                    this._cachePrimary[key] = entry;
                }
                else
                {
                    this._cacheSecondary[key] = entry;
                }

                if (this._animated[key] && !this._animRunning)
                {
                    this.SyncAnimTimerLocked(true);
                }
            }

            return frame;
        }

        /// <summary>Renders the single-key workspace entry badge when the AgentPad Workspace folder is closed.</summary>
        public KeyFrame RenderWorkspaceEntry(Int32 width, Int32 height)
        {
            WorkspaceSummary summary;
            Double now;
            lock (this._gate)
            {
                now = this._clock();
                summary = this._summary;
            }

            return KeyFace.RenderWorkspaceEntry(summary, width, height, now);
        }

        // ── Keypad & Dialpad actions ────────────────────────────────────────────

        public void Press(Int32 key)
        {
            Tile tile;
            lock (this._gate)
            {
                tile = this._board.Tiles[key];
                if (tile.Kind == TileKind.Overflow)
                {
                    this._board.NextPage((Int64)this._clock());
                }
            }

            switch (tile.Kind)
            {
                case TileKind.Overflow:
                    this.Refresh();
                    break;
                case TileKind.Agent:
                    Focus(tile.Agent);
                    break;
                case TileKind.Launcher:
                {
                    var spec = tile.Launcher;
                    var cwd = this.Settings.LaunchpadCwd;
                    Task.Run(() => Launchpad.Launch(spec, cwd));
                    break;
                }

                case TileKind.QuestionHeader:
                    FocusPrompt(tile.Question);
                    break;
                case TileKind.QuestionOption:
                    this._prompts.Answer(tile.Question, tile.OptionIndex, "keypad");
                    this.Refresh();
                    break;
                case TileKind.QuestionTerminal:
                    this._prompts.Answer(tile.Question, -1, "keypad");
                    this.Refresh();
                    FocusPrompt(tile.Question);
                    break;
            }
        }

        /// <summary>
        /// MX Creative Dialpad rotary scrub: highlights options A..G when a question is active,
        /// or scrubs through active agents on the board and switches to their terminal tab.
        /// </summary>
        public String Scrub(Int32 ticks)
        {
            if (ticks == 0)
            {
                return "";
            }

            var step = ticks > 0 ? 1 : -1;
            AgentRecord toFocus = null;
            String label = "";

            lock (this._gate)
            {
                var qTile = this._board.Tiles[0];
                if (qTile.Kind == TileKind.QuestionHeader && qTile.Question != null)
                {
                    var count = qTile.Question.Options.Count;
                    if (count > 0)
                    {
                        var cur = this._selectedOption < 0 ? qTile.Question.RecommendedIndex : this._selectedOption;
                        this._selectedOption = (((cur + step) % count) + count) % count;
                        label = ((Char)('A' + this._selectedOption)) + ": " + qTile.Question.Options[this._selectedOption].Label;
                    }
                }
                else
                {
                    var agentKeys = Enumerable.Range(0, Board.Keys).Where(i => this._board.Tiles[i].Kind == TileKind.Agent).ToList();
                    if (agentKeys.Count > 0)
                    {
                        var pos = agentKeys.IndexOf(this._selectedKey);
                        var nextPos = pos < 0 ? (step > 0 ? 0 : agentKeys.Count - 1) : (((pos + step) % agentKeys.Count) + agentKeys.Count) % agentKeys.Count;
                        this._selectedKey = agentKeys[nextPos];
                        this._selectedUntil = this._clock() + 5.0;
                        toFocus = this._board.Tiles[this._selectedKey].Agent;
                        label = toFocus.Title;
                    }
                }
            }

            this.Refresh();
            this.SteeringChanged?.Invoke();

            if (toFocus != null)
            {
                var seq = Interlocked.Increment(ref this._scrubFocusSeq);
                var target = toFocus;
                Task.Delay(130).ContinueWith(_ =>
                {
                    if (Interlocked.Read(ref this._scrubFocusSeq) == seq)
                    {
                        Focus(target);
                    }
                });
            }

            return label;
        }

        /// <summary>Confirms the dial-highlighted choice on an active question, or focuses the selected / waiting agent.</summary>
        public Boolean ConfirmSelection()
        {
            QuestionPrompt q = null;
            Int32 opt = -1;
            AgentRecord selectedAgent = null;

            lock (this._gate)
            {
                if (this._board.Tiles[0].Kind == TileKind.QuestionHeader)
                {
                    q = this._board.Tiles[0].Question;
                    opt = this._selectedOption < 0 ? q.RecommendedIndex : this._selectedOption;
                }
                else if (this._selectedKey >= 0 && this._selectedKey < Board.Keys && this._board.Tiles[this._selectedKey].Kind == TileKind.Agent)
                {
                    selectedAgent = this._board.Tiles[this._selectedKey].Agent;
                }
            }

            if (q != null)
            {
                this._prompts.Answer(q, opt, "dialpad");
                this.Refresh();
                return true;
            }

            if (selectedAgent != null)
            {
                Focus(selectedAgent);
                return true;
            }

            return this.FocusNextWaiting();
        }

        /// <summary>One-press Dialpad/Keypad action: accepts the ★ Recommended answer if a question is up, else jumps to next waiting agent.</summary>
        public Boolean AcceptRecommended()
        {
            QuestionPrompt q = null;
            lock (this._gate)
            {
                if (this._board.Tiles[0].Kind == TileKind.QuestionHeader)
                {
                    q = this._board.Tiles[0].Question;
                }
            }

            if (q != null)
            {
                this._prompts.Answer(q, q.RecommendedIndex, "recommended_key");
                this.Refresh();
                return true;
            }

            return this.FocusNextWaiting();
        }

        public SteeringState StepMode(Int32 delta)
        {
            var st = this._steering.StepMode(delta);
            this.SteeringChanged?.Invoke();
            return st;
        }

        public SteeringState StepEffort(Int32 delta)
        {
            var st = this._steering.StepEffort(delta);
            this.SteeringChanged?.Invoke();
            return st;
        }

        /// <summary>Live calm/motion dimmer roller for the keypad (0 = calm static, 4, 6, 10, 15 fps).</summary>
        public String StepCalmFps(Int32 delta)
        {
            Int32[] steps = { 0, 4, 6, 10, 15 };
            var cur = !this.Settings.Animations ? 0 : this.Settings.Fps;
            var idx = 0;
            for (var i = 0; i < steps.Length; i++)
            {
                if (Math.Abs(steps[i] - cur) <= Math.Abs(steps[idx] - cur))
                {
                    idx = i;
                }
            }

            idx = Math.Clamp(idx + (delta > 0 ? 1 : -1), 0, steps.Length - 1);
            if (steps[idx] == 0)
            {
                this.Settings.Animations = false;
            }
            else
            {
                this.Settings.Animations = true;
                this.Settings.Fps = steps[idx];
            }

            this.StartAnimTimer();
            this.Refresh();
            this.SteeringChanged?.Invoke();
            return steps[idx] == 0 ? "calm" : steps[idx] + " fps";
        }

        /// <summary>Steps keypad motion speed with wraparound (for single-button keypad tapping).</summary>
        public String CycleCalmFps()
        {
            Int32[] order = { 6, 10, 15, 0, 4 };
            var cur = !this.Settings.Animations ? 0 : this.Settings.Fps;
            var best = 0;
            for (var i = 0; i < order.Length; i++)
            {
                if (Math.Abs(order[i] - cur) < Math.Abs(order[best] - cur))
                {
                    best = i;
                }
            }

            var next = order[(best + 1) % order.Length];
            lock (this._gate)
            {
                if (next == 0)
                {
                    this.Settings.Animations = false;
                }
                else
                {
                    this.Settings.Animations = true;
                    this.Settings.Fps = next;
                }

                this.Settings.Save(this._rootDir);
            }

            this.StartAnimTimer();
            this.Refresh();
            this.SteeringChanged?.Invoke();
            return next == 0 ? "calm" : next + " fps";
        }

        /// <summary>Toggles automatic George &amp; Willow visits when the computer is idle and saves to config.json.</summary>
        public Boolean ToggleIdleShows()
        {
            Boolean enabled;
            lock (this._gate)
            {
                this.Settings.IdleShows = !this.Settings.IdleShows;
                enabled = this.Settings.IdleShows;
                this.Settings.Save(this._rootDir);
            }

            this.Refresh();
            this.SteeringChanged?.Invoke();
            return enabled;
        }

        public Boolean FocusNextWaiting()
        {
            QuestionPrompt q = null;
            lock (this._gate)
            {
                if (this._board.Tiles[0].Kind == TileKind.QuestionHeader)
                {
                    q = this._board.Tiles[0].Question;
                }
            }

            if (q != null)
            {
                FocusPrompt(q);
                return true;
            }

            List<AgentRecord> waiting;
            lock (this._gate)
            {
                waiting = this._store.Load().Where(r => r.State == AgentState.NeedsYou).OrderBy(r => r.Since).ToList();
            }

            if (waiting.Count == 0)
            {
                return false;
            }

            var pick = waiting[this._waitingCursor++ % waiting.Count];
            Focus(pick);
            return true;
        }

        public Int32 ClearFinished()
        {
            var n = 0;
            lock (this._gate)
            {
                foreach (var r in this._store.Load())
                {
                    if (r.State == AgentState.Done || r.State == AgentState.Idle || r.State == AgentState.Error)
                    {
                        this._store.Delete(r.Key);
                        n++;
                    }
                }
            }

            this.Refresh();
            this.SteeringChanged?.Invoke();
            return n;
        }

        public void PlayShow(ShowKind kind)
        {
            lock (this._gate)
            {
                this._choreographer.Play(kind, this._clock());
            }

            this.Refresh();
        }

        private static void Focus(AgentRecord a)
        {
            var tty = a.Tty;
            var pid = a.Pid;
            Task.Run(() => TerminalFocus.Focus(tty, pid));
        }

        private static void FocusPrompt(QuestionPrompt q)
        {
            if (q == null)
            {
                return;
            }

            var tty = q.Tty;
            var pid = q.Pid;
            Task.Run(() => TerminalFocus.Focus(tty, pid));
        }
        private readonly record struct CachedKeyFrame(Int32 Width, Int32 Height, Int64 Bucket, String Sig, KeyFrame Frame);
    }

    public sealed class PadSettings
    {
        private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true, NewLine = "\n" };

        public Int32 Fps { get; set; } = 6;
        public Boolean Animations { get; set; } = true;
        public Boolean Shows { get; set; } = true;
        public Boolean IdleShows { get; set; } = true;
        public Int32 IdleSeconds { get; set; } = 120;
        public Int32 DoneSeconds { get; set; } = 45;
        public Boolean Launchpad { get; set; } = true;
        public String LaunchpadCwd { get; set; } = "";
        public List<String> Launchers { get; set; }

        public static String DefaultRoot =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agentboard");

        public static PadSettings Load(String rootDir = null)
        {
            try
            {
                var root = String.IsNullOrEmpty(rootDir) ? DefaultRoot : rootDir;
                var path = Path.Combine(root, "config.json");
                if (File.Exists(path))
                {
                    return JsonSerializer.Deserialize<PadSettings>(File.ReadAllText(path, Encoding.UTF8),
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new PadSettings();
                }
            }
            catch (Exception)
            {
            }

            return new PadSettings();
        }

        public void Save(String rootDir = null)
        {
            try
            {
                var root = String.IsNullOrEmpty(rootDir) ? DefaultRoot : rootDir;
                if (String.IsNullOrEmpty(root))
                {
                    return;
                }

                Directory.CreateDirectory(root);
                var path = Path.Combine(root, "config.json");
                JsonObject obj = null;
                if (File.Exists(path))
                {
                    try
                    {
                        obj = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
                    }
                    catch (Exception)
                    {
                    }
                }

                obj ??= new JsonObject();
                obj["fps"] = this.Fps;
                obj["animations"] = this.Animations;
                obj["shows"] = this.Shows;
                obj["idleShows"] = this.IdleShows;
                obj["idleSeconds"] = Math.Max(15, this.IdleSeconds);
                obj["doneSeconds"] = Math.Max(5, this.DoneSeconds);

                var tmp = path + ".tmp." + Guid.NewGuid().ToString("N");
                File.WriteAllText(tmp, obj.ToJsonString(PrettyJson) + "\n", new UTF8Encoding(false));
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception)
            {
            }
        }
    }
}
