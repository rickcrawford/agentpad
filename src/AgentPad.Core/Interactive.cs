namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json;

    public sealed record PromptOption(String Label, String Detail, Boolean Recommended);

    public sealed record ExpiredQuestionNotice(String Id, String Project, String Question, String ChosenOption, Boolean HadDefault, Int64 ExpiredAt);

    /// <summary>
    /// An interactive multiple-choice question posted by an agent (via MCP <c>agentpad_ask</c> or
    /// CLI <c>agentpad ask</c>) into <c>~/.agentboard/questions/&lt;id&gt;.json</c>.
    /// </summary>
    public sealed class QuestionPrompt
    {
        public const Int32 MaxOptions = 7; // Key 1 = question card, Keys 2..8 = options A..G, Key 9 = reply in terminal

        public String Id { get; init; } = "";
        public String Session { get; init; } = "";
        public String Tool { get; init; } = "agent";
        public String Project { get; init; } = "";
        public String Question { get; init; } = "";
        public List<PromptOption> Options { get; init; } = new List<PromptOption>();
        public Int32 DefaultIndex { get; init; } = -1;
        public String Tty { get; init; } = "";
        public Int32 Pid { get; init; }
        public Int64 Ts { get; init; }
        public Int64 Expires { get; init; }

        public Int32 RecommendedIndex
        {
            get
            {
                var idx = this.Options.FindIndex(o => o.Recommended);
                return idx >= 0 ? idx : 0;
            }
        }

        public static QuestionPrompt Parse(String id, String json)
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var ts = Num(r, "ts");
            if (ts <= 0)
            {
                ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }

            var exp = Num(r, "expires");
            if (exp <= 0)
            {
                exp = ts + 300;
            }

            var recIndex = r.TryGetProperty("recommended", out var recProp) && recProp.ValueKind == JsonValueKind.Number && recProp.TryGetInt32(out var ri) ? ri : -1;
            var recText = r.TryGetProperty("recommended", out var recStr) && recStr.ValueKind == JsonValueKind.String ? recStr.GetString() ?? "" : "";

            var opts = new List<PromptOption>();
            if (r.TryGetProperty("options", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                var idx = 0;
                foreach (var el in arr.EnumerateArray())
                {
                    if (opts.Count >= MaxOptions)
                    {
                        break;
                    }

                    if (el.ValueKind == JsonValueKind.String)
                    {
                        var raw = (el.GetString() ?? "").Trim();
                        var isRec = idx == recIndex || (!String.IsNullOrEmpty(recText) && raw.Equals(recText, StringComparison.OrdinalIgnoreCase));
                        raw = StripRecommendedPrefix(raw, ref isRec);
                        if (raw.Length > 0)
                        {
                            opts.Add(new PromptOption(raw, "", isRec));
                        }
                    }
                    else if (el.ValueKind == JsonValueKind.Object)
                    {
                        var label = Str(el, "label");
                        if (String.IsNullOrEmpty(label))
                        {
                            label = Str(el, "title");
                        }

                        var detail = Str(el, "detail");
                        var isRec = (el.TryGetProperty("recommended", out var b) && b.ValueKind == JsonValueKind.True) || idx == recIndex;
                        label = StripRecommendedPrefix(label, ref isRec);
                        if (label.Length > 0)
                        {
                            opts.Add(new PromptOption(label, detail, isRec));
                        }
                    }

                    idx++;
                }
            }

            if (opts.Count == 0)
            {
                return null;
            }

            var defaultIndex = ResolveOptionIndex(r, "default_index", opts);
            if (defaultIndex < 0)
            {
                defaultIndex = ResolveOptionIndex(r, "default", opts);
            }

            return new QuestionPrompt
            {
                Id = Str(r, "id").Length > 0 ? SanitizeKey(Str(r, "id")) : SanitizeKey(id),
                Session = Str(r, "session"),
                Tool = Str(r, "tool").Length > 0 ? Str(r, "tool") : "agent",
                Project = Str(r, "project").Length > 0 ? Str(r, "project") : "question",
                Question = Str(r, "question"),
                Options = opts,
                DefaultIndex = defaultIndex,
                Tty = Str(r, "tty"),
                Pid = (Int32)Num(r, "pid"),
                Ts = ts,
                Expires = exp,
            };
        }

        private static Int32 ResolveOptionIndex(JsonElement root, String propName, List<PromptOption> opts)
        {
            if (!root.TryGetProperty(propName, out var prop))
            {
                return -1;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var idx))
            {
                return idx >= 0 && idx < opts.Count ? idx : -1;
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                var s = (prop.GetString() ?? "").Trim();
                if (s.Length == 0)
                {
                    return -1;
                }

                if (Int32.TryParse(s, out var parsed) && parsed >= 0 && parsed < opts.Count)
                {
                    return parsed;
                }

                return opts.FindIndex(o => o.Label.Equals(s, StringComparison.OrdinalIgnoreCase));
            }

            return -1;
        }

        private static String StripRecommendedPrefix(String s, ref Boolean isRec)
        {
            const String Prefix = "(Recommended)";
            if (s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                isRec = true;
                return s.Substring(Prefix.Length).Trim();
            }

            if (s.EndsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                isRec = true;
                return s.Substring(0, s.Length - Prefix.Length).Trim();
            }

            return s;
        }

        internal static String SanitizeKey(String s)
        {
            if (String.IsNullOrEmpty(s))
            {
                return "";
            }

            var clean = true;
            for (var i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                if (!Char.IsLetterOrDigit(ch) && ch != '_' && ch != '.' && ch != '-')
                {
                    clean = false;
                    break;
                }
            }

            if (clean)
            {
                return s;
            }

            var chars = new Char[s.Length];
            for (var i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                chars[i] = (Char.IsLetterOrDigit(ch) || ch == '_' || ch == '.' || ch == '-') ? ch : '_';
            }

            return new String(chars);
        }

        private static String Str(JsonElement e, String name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

        private static Int64 Num(JsonElement e, String name)
        {
            if (!e.TryGetProperty(name, out var v))
            {
                return 0;
            }

            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n))
            {
                return n;
            }

            return v.ValueKind == JsonValueKind.String && Int64.TryParse(v.GetString(), out var p) ? p : 0;
        }
    }

    /// <summary>Watches <c>~/.agentboard/questions</c> and writes answers to <c>~/.agentboard/answers</c>.</summary>
    public sealed class PromptStore
    {
        public const Int32 ExpiredNoticeSeconds = 8;
        private static readonly Int64 SettledMtimeDeltaTicks = TimeSpan.FromMilliseconds(100).Ticks;

        private readonly Object _noticeGate = new();
        private readonly Object _cacheGate = new();
        private readonly Dictionary<String, (Int64 MtimeTicks, Int64 Length, QuestionPrompt Parsed)> _cache = new(StringComparer.Ordinal);
        private readonly String _questionsDir;
        private readonly String _answersDir;
        private readonly Func<Int64> _now;
        private readonly Func<Int32, Boolean> _isAlive;
        private ExpiredQuestionNotice _lastExpired;

        public PromptStore(String rootDir = null, Func<Int64> now = null, Func<Int32, Boolean> isAlive = null)
        {
            var root = rootDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agentboard");
            this._questionsDir = Path.Combine(root, "questions");
            this._answersDir = Path.Combine(root, "answers");
            this._now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            this._isAlive = isAlive ?? SlotStore.IsProcessAlive;
        }

        public String QuestionsDir => this._questionsDir;
        public String AnswersDir => this._answersDir;

        public ExpiredQuestionNotice GetActiveExpiredNotice(Int64 now)
        {
            lock (this._noticeGate)
            {
                if (this._lastExpired != null && (now - this._lastExpired.ExpiredAt) <= ExpiredNoticeSeconds)
                {
                    return this._lastExpired;
                }

                return null;
            }
        }

        public void DismissExpiredNotice()
        {
            lock (this._noticeGate)
            {
                this._lastExpired = null;
            }
        }

        public List<QuestionPrompt> Load()
        {
            var list = new List<QuestionPrompt>();
            if (!Directory.Exists(this._questionsDir))
            {
                lock (this._cacheGate)
                {
                    this._cache.Clear();
                }

                return list;
            }

            var now = this._now();
            var nowUtcTicks = DateTime.UtcNow.Ticks;
            var count = 0;
            foreach (var path in Directory.EnumerateFiles(this._questionsDir, "*.json"))
            {
                if (count >= 64)
                {
                    break;
                }

                count++;
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length <= 0 || info.Length > SlotStore.MaxSlotFileBytes)
                    {
                        continue;
                    }

                    var id = Path.GetFileNameWithoutExtension(path);
                    var mtimeTicks = info.LastWriteTimeUtc.Ticks;
                    var len = info.Length;
                    QuestionPrompt q = null;
                    lock (this._cacheGate)
                    {
                        if (this._cache.TryGetValue(id, out var cached)
                            && cached.MtimeTicks == mtimeTicks
                            && cached.Length == len
                            && (nowUtcTicks - cached.MtimeTicks) > SettledMtimeDeltaTicks)
                        {
                            q = cached.Parsed;
                        }
                    }

                    if (q == null)
                    {
                        q = QuestionPrompt.Parse(id, File.ReadAllText(path));
                        if (q != null)
                        {
                            lock (this._cacheGate)
                            {
                                this._cache[id] = (mtimeTicks, len, q);
                            }
                        }
                    }

                    if (q == null || (q.Pid > 0 && !this._isAlive(q.Pid)))
                    {
                        lock (this._cacheGate)
                        {
                            this._cache.Remove(id);
                        }

                        TryDelete(path);
                        continue;
                    }

                    if (now >= q.Expires)
                    {
                        lock (this._cacheGate)
                        {
                            this._cache.Remove(id);
                        }

                        this.ExpireQuestion(q, now);
                        TryDelete(path);
                        continue;
                    }

                    list.Add(q);
                }
                catch (Exception)
                {
                }
            }

            if (list.Count > 1)
            {
                list.Sort((a, b) =>
                {
                    var c = a.Ts.CompareTo(b.Ts);
                    return c != 0 ? c : String.CompareOrdinal(a.Id, b.Id);
                });
            }

            return list;
        }

        public void Answer(QuestionPrompt q, Int32 optionIndex, String via = "keypad")
        {
            if (q == null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(this._answersDir);
                var now = this._now();
                var cancelled = optionIndex < 0 || optionIndex >= q.Options.Count;
                var opt = cancelled ? null : q.Options[optionIndex];
                var answeredBy = cancelled
                    ? "terminal"
                    : via switch
                    {
                        "recommended_key" => "quick_reply",
                        "dialpad" => "dialpad",
                        "timeout" => "timeout",
                        _ => "key",
                    };
                var human = !String.Equals(answeredBy, "timeout", StringComparison.Ordinal);
                var payload = JsonSerializer.Serialize(new
                {
                    id = q.Id,
                    session = q.Session,
                    selected_index = cancelled ? -1 : optionIndex,
                    selected_option = opt?.Label ?? "",
                    recommended = opt?.Recommended ?? false,
                    cancelled,
                    expired = false,
                    reason = cancelled ? "terminal" : "",
                    via,
                    answered_by = answeredBy,
                    human,
                    ts = now,
                });

                var safeId = QuestionPrompt.SanitizeKey(q.Id);
                var tmp = Path.Combine(this._answersDir, ".tmp." + Guid.NewGuid().ToString("N"));
                var dest = Path.Combine(this._answersDir, safeId + ".json");
                File.WriteAllText(tmp, payload);
                File.Move(tmp, dest, overwrite: true);
                lock (this._cacheGate)
                {
                    this._cache.Remove(safeId);
                }

                TryDelete(Path.Combine(this._questionsDir, safeId + ".json"));
            }
            catch (Exception)
            {
            }
        }

        private void ExpireQuestion(QuestionPrompt q, Int64 now)
        {
            try
            {
                Directory.CreateDirectory(this._answersDir);
                var safeId = QuestionPrompt.SanitizeKey(q.Id);
                var dest = Path.Combine(this._answersDir, safeId + ".json");
                var hasDefault = q.DefaultIndex >= 0 && q.DefaultIndex < q.Options.Count;
                var opt = hasDefault ? q.Options[q.DefaultIndex] : null;

                if (!File.Exists(dest))
                {
                    var payload = JsonSerializer.Serialize(new
                    {
                        id = q.Id,
                        session = q.Session,
                        selected_index = hasDefault ? q.DefaultIndex : -1,
                        selected_option = opt?.Label ?? "",
                        recommended = opt?.Recommended ?? false,
                        cancelled = !hasDefault,
                        expired = true,
                        reason = hasDefault ? "timeout_default" : "timeout",
                        via = "timeout",
                        answered_by = "timeout",
                        human = false,
                        ts = now,
                    });
                    var tmp = Path.Combine(this._answersDir, ".tmp." + Guid.NewGuid().ToString("N"));
                    File.WriteAllText(tmp, payload);
                    File.Move(tmp, dest, overwrite: true);
                }

                lock (this._noticeGate)
                {
                    this._lastExpired = new ExpiredQuestionNotice(
                        q.Id,
                        q.Project,
                        q.Question,
                        opt?.Label ?? "",
                        hasDefault,
                        now);
                }
            }
            catch (Exception)
            {
            }
        }

        private static void TryDelete(String path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>
    /// Physical agent steering settings controlled via the MX Creative Dialpad (or <c>agentpad mode</c>),
    /// persisted in <c>~/.agentboard/mode.json</c> for agents to read via MCP or hooks.
    /// </summary>
    public sealed class SteeringState
    {
        public static readonly String[] Modes = { "plan", "careful", "standard", "autopilot" };
        public static readonly String[] Efforts = { "fast", "balanced", "deep", "max" };
        public static readonly String[] KnownPools = { "claude", "codex", "agy", "deepseek" };
        public static readonly String[] PoolLevels = { "on", "low", "off" };

        public String Mode { get; set; } = "standard";
        public String Effort { get; set; } = "balanced";
        public Boolean Paused { get; set; }
        public Dictionary<String, String> Pools { get; set; } = CreateDefaultPools();
        public Int64 Ts { get; set; }

        public String GetPool(String pool) =>
            !String.IsNullOrEmpty(pool) && this.Pools != null && this.Pools.TryGetValue(pool.ToLowerInvariant(), out var v)
                ? v
                : "on";

        public static Dictionary<String, String> CreateDefaultPools()
        {
            var d = new Dictionary<String, String>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in KnownPools)
            {
                d[p] = "on";
            }

            return d;
        }

        public SteeringState Clone()
        {
            var copyPools = new Dictionary<String, String>(StringComparer.OrdinalIgnoreCase);
            if (this.Pools != null)
            {
                foreach (var kv in this.Pools)
                {
                    copyPools[kv.Key] = kv.Value;
                }
            }

            return new SteeringState
            {
                Mode = this.Mode,
                Effort = this.Effort,
                Paused = this.Paused,
                Pools = copyPools,
                Ts = this.Ts,
            };
        }
    }

    public sealed class SteeringStore
    {
        private static readonly JsonSerializerOptions ReadJsonOptions = new() { PropertyNameCaseInsensitive = true };
        private static readonly Int64 SettledMtimeDeltaTicks = TimeSpan.FromMilliseconds(100).Ticks;

        private readonly String _path;
        private readonly Object _gate = new();
        private Int64 _cachedMtimeTicks = -1;
        private Int64 _cachedLength = -1;
        private SteeringState _cachedState;

        public SteeringStore(String rootDir = null)
        {
            var root = rootDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agentboard");
            this._path = Path.Combine(root, "mode.json");
        }

        public Int64 CacheHits { get; private set; }

        public SteeringState Load()
        {
            lock (this._gate)
            {
                try
                {
                    var info = new FileInfo(this._path);
                    if (info.Exists && info.Length > 0 && info.Length <= SlotStore.MaxSlotFileBytes)
                    {
                        var mtimeTicks = info.LastWriteTimeUtc.Ticks;
                        var len = info.Length;
                        if (this._cachedState != null
                            && this._cachedMtimeTicks == mtimeTicks
                            && this._cachedLength == len
                            && (DateTime.UtcNow.Ticks - this._cachedMtimeTicks) > SettledMtimeDeltaTicks)
                        {
                            this.CacheHits++;
                            return this._cachedState.Clone();
                        }

                        var st = JsonSerializer.Deserialize<SteeringState>(File.ReadAllText(this._path), ReadJsonOptions);
                        if (st != null)
                        {
                            st.Mode = Normalize(st.Mode, SteeringState.Modes, "standard");
                            st.Effort = Normalize(st.Effort, SteeringState.Efforts, "balanced");
                            var normPools = SteeringState.CreateDefaultPools();
                            if (st.Pools != null)
                            {
                                foreach (var kv in st.Pools)
                                {
                                    if (!String.IsNullOrWhiteSpace(kv.Key))
                                    {
                                        normPools[kv.Key.Trim().ToLowerInvariant()] = Normalize(kv.Value, SteeringState.PoolLevels, "on");
                                    }
                                }
                            }

                            st.Pools = normPools;
                            this._cachedMtimeTicks = mtimeTicks;
                            this._cachedLength = len;
                            this._cachedState = st.Clone();
                            return st;
                        }
                    }
                    else
                    {
                        this._cachedState = null;
                        this._cachedMtimeTicks = -1;
                        this._cachedLength = -1;
                    }
                }
                catch (Exception)
                {
                }

                return new SteeringState();
            }
        }

        public SteeringState StepMode(Int32 delta)
        {
            lock (this._gate)
            {
                var st = this.Load();
                st.Mode = Step(st.Mode, SteeringState.Modes, delta, wrap: true);
                st.Ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                this.SaveUnlocked(st);
                return st;
            }
        }

        public SteeringState StepEffort(Int32 delta)
        {
            lock (this._gate)
            {
                var st = this.Load();
                st.Effort = Step(st.Effort, SteeringState.Efforts, delta, wrap: false);
                st.Ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                this.SaveUnlocked(st);
                return st;
            }
        }

        public SteeringState StepPool(String pool, Int32 delta = 1)
        {
            lock (this._gate)
            {
                var st = this.Load();
                var key = (pool ?? "claude").Trim().ToLowerInvariant();
                var cur = st.GetPool(key);
                st.Pools[key] = Step(cur, SteeringState.PoolLevels, delta, wrap: true);
                st.Ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                this.SaveUnlocked(st);
                return st;
            }
        }

        public SteeringState TogglePaused()
        {
            lock (this._gate)
            {
                var st = this.Load();
                st.Paused = !st.Paused;
                st.Ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                this.SaveUnlocked(st);
                return st;
            }
        }

        private void SaveUnlocked(SteeringState st)
        {
            try
            {
                var dir = Path.GetDirectoryName(this._path);
                Directory.CreateDirectory(dir);
                var tmp = Path.Combine(dir, ".tmp.mode." + Guid.NewGuid().ToString("N"));
                var pools = new Dictionary<String, String>(StringComparer.Ordinal);
                foreach (var kv in st.Pools ?? SteeringState.CreateDefaultPools())
                {
                    pools[kv.Key.ToLowerInvariant()] = Normalize(kv.Value, SteeringState.PoolLevels, "on");
                }

                var json = JsonSerializer.Serialize(new
                {
                    mode = st.Mode,
                    effort = st.Effort,
                    paused = st.Paused,
                    pools,
                    ts = st.Ts,
                });
                File.WriteAllText(tmp, json);
                File.Move(tmp, this._path, overwrite: true);
                this._cachedState = null;
                this._cachedMtimeTicks = -1;
                this._cachedLength = -1;
            }
            catch (Exception)
            {
            }
        }

        private static String Normalize(String val, String[] allowed, String fallback)
        {
            var m = allowed.FirstOrDefault(x => x.Equals(val ?? "", StringComparison.OrdinalIgnoreCase));
            return m ?? fallback;
        }

        private static String Step(String current, String[] list, Int32 delta, Boolean wrap)
        {
            var idx = Array.FindIndex(list, x => x.Equals(current, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                idx = 0;
            }

            var next = idx + delta;
            if (wrap)
            {
                next = ((next % list.Length) + list.Length) % list.Length;
            }
            else
            {
                next = Math.Clamp(next, 0, list.Length - 1);
            }

            return list[next];
        }
    }

    /// <summary>A quota or spend gauge written to <c>~/.agentboard/meters/&lt;name&gt;.json</c>.</summary>
    public sealed class MeterRecord
    {
        public String Key { get; init; } = "";
        public String Name { get; init; } = "";
        public Double Value { get; init; }
        public Double Max { get; init; } = 100;
        public Double Warn { get; init; } = -1;
        public String Unit { get; init; } = "";
        public Int64 Ts { get; init; }

        public Double Ratio => this.Max > 0 ? Math.Clamp(this.Value / this.Max, 0.0, 1.0) : 0.0;

        public Boolean IsCritical => this.Max > 0 && this.Value >= this.Max * 0.95;

        public Boolean IsWarning =>
            (this.Warn > 0 && this.Value >= this.Warn)
            || (this.Warn <= 0 && this.Max > 0 && this.Value >= this.Max * 0.85);

        public String FormatReading()
        {
            static String Fmt(Double v) => Math.Abs(v - Math.Round(v)) < 0.05
                ? ((Int64)Math.Round(v)).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

            if (this.Unit == "$")
            {
                return this.Max > 0 ? $"${Fmt(this.Value)}/${Fmt(this.Max)}" : $"${Fmt(this.Value)}";
            }

            if (this.Unit == "%" || (String.IsNullOrEmpty(this.Unit) && Math.Abs(this.Max - 100.0) < 0.01))
            {
                return $"{Fmt(this.Value)}%";
            }

            var suffix = String.IsNullOrEmpty(this.Unit) ? "" : " " + this.Unit;
            return this.Max > 0 ? $"{Fmt(this.Value)}/{Fmt(this.Max)}{suffix}" : $"{Fmt(this.Value)}{suffix}";
        }

        public static MeterRecord Parse(String key, String json)
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var name = r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? (n.GetString() ?? "").Trim() : key;
            var val = ReadDouble(r, "value", 0);
            var max = ReadDouble(r, "max", 100);
            var warn = ReadDouble(r, "warn", -1);
            var unit = r.TryGetProperty("unit", out var u) && u.ValueKind == JsonValueKind.String ? (u.GetString() ?? "").Trim() : "";
            var ts = r.TryGetProperty("ts", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt64(out var tv) ? tv : 0L;
            return new MeterRecord
            {
                Key = key,
                Name = name.Length > 0 ? name : key,
                Value = val,
                Max = max > 0 ? max : 100,
                Warn = warn,
                Unit = unit,
                Ts = ts,
            };
        }

        private static Double ReadDouble(JsonElement e, String prop, Double fallback)
        {
            if (!e.TryGetProperty(prop, out var v))
            {
                return fallback;
            }

            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && !Double.IsNaN(d) && !Double.IsInfinity(d))
            {
                return d;
            }

            return v.ValueKind == JsonValueKind.String
                && Double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p)
                ? p
                : fallback;
        }
    }

    public sealed class MeterStore
    {
        public static readonly TimeSpan MeterTtl = TimeSpan.FromHours(24);
        private static readonly Int64 SettledMtimeDeltaTicks = TimeSpan.FromMilliseconds(100).Ticks;

        private readonly Object _cacheGate = new();
        private readonly Dictionary<String, (Int64 MtimeTicks, Int64 Length, MeterRecord Parsed)> _cache = new(StringComparer.Ordinal);
        private readonly String _dir;
        private readonly Func<Int64> _now;

        public MeterStore(String rootDir = null, Func<Int64> now = null)
        {
            var root = rootDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agentboard");
            this._dir = Path.Combine(root, "meters");
            this._now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }

        public String MetersDir => this._dir;

        public Int64 CacheHits { get; private set; }

        public List<MeterRecord> Load()
        {
            var list = new List<MeterRecord>();
            if (!Directory.Exists(this._dir))
            {
                lock (this._cacheGate)
                {
                    this._cache.Clear();
                }

                return list;
            }

            var now = this._now();
            var nowUtcTicks = DateTime.UtcNow.Ticks;
            var count = 0;
            foreach (var path in Directory.EnumerateFiles(this._dir, "*.json"))
            {
                if (count >= 64)
                {
                    break;
                }

                count++;
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length <= 0 || info.Length > SlotStore.MaxSlotFileBytes)
                    {
                        continue;
                    }

                    var key = Path.GetFileNameWithoutExtension(path);
                    var mtimeTicks = info.LastWriteTimeUtc.Ticks;
                    var len = info.Length;
                    MeterRecord m = null;
                    lock (this._cacheGate)
                    {
                        if (this._cache.TryGetValue(key, out var cached)
                            && cached.MtimeTicks == mtimeTicks
                            && cached.Length == len
                            && (nowUtcTicks - cached.MtimeTicks) > SettledMtimeDeltaTicks)
                        {
                            this.CacheHits++;
                            m = cached.Parsed;
                        }
                    }

                    if (m == null)
                    {
                        m = MeterRecord.Parse(key, File.ReadAllText(path));
                        lock (this._cacheGate)
                        {
                            this._cache[key] = (mtimeTicks, len, m);
                        }
                    }

                    if (m.Ts > 0 && (now - m.Ts) > MeterTtl.TotalSeconds)
                    {
                        lock (this._cacheGate)
                        {
                            this._cache.Remove(key);
                        }

                        File.Delete(path);
                        continue;
                    }

                    list.Add(m);
                }
                catch (Exception)
                {
                }
            }

            if (list.Count > 1)
            {
                list.Sort((a, b) => String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            }

            return list;
        }
    }
}
