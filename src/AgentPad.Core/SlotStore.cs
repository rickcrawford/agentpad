namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Text.Json.Nodes;

    /// <summary>
    /// Reads ~/.agentboard/slots/*.json and applies the lifecycle rules that hooks alone can't:
    /// crashed sessions, interrupted sub-agents, and old results.
    /// </summary>
    public sealed class SlotStore
    {
        public static readonly TimeSpan DefaultDoneTtl = TimeSpan.FromSeconds(45);
        public static readonly TimeSpan IdleTtl = TimeSpan.FromSeconds(90);
        public static readonly TimeSpan ErrorTtl = TimeSpan.FromMinutes(3);
        public static readonly TimeSpan SubagentDoneTtl = DefaultDoneTtl;
        public static readonly TimeSpan SessionDoneToIdle = DefaultDoneTtl;
        public static readonly TimeSpan StaleTtl = TimeSpan.FromMinutes(3);
        public static readonly TimeSpan StickyAlertTtl = TimeSpan.FromDays(7);
        public static readonly TimeSpan AcknowledgedAlertDiskTtl = TimeSpan.FromHours(2);
        public const Int64 MaxSlotFileBytes = 65536;
        public const Int32 MaxSlotFiles = 256;
        private static readonly Int64 SettledMtimeDeltaTicks = TimeSpan.FromMilliseconds(100).Ticks;

        private readonly String _dir;
        private readonly Func<Int64> _now;
        private readonly Func<Int32, Boolean> _isAlive;
        private readonly Object _cacheGate = new();
        private readonly Dictionary<String, (Int64 MtimeTicks, Int64 Length, AgentRecord Parsed)> _fileCache = new(StringComparer.Ordinal);
        private Int64 _lastSweepTick = Int64.MinValue;

        public SlotStore(String dir, Func<Int64> now = null, Func<Int32, Boolean> isAlive = null, Double doneSeconds = 45)
        {
            this._dir = dir;
            this._now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            this._isAlive = isAlive ?? IsProcessAlive;
            this.DoneSeconds = doneSeconds;
        }

        public Double DoneSeconds { get; set; } = DefaultDoneTtl.TotalSeconds;

        public Int64 CacheHits { get; private set; }

        public static String DefaultDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agentboard", "slots");

        public String Directory => this._dir;

        /// <summary>Loads every record, deletes the ones that are finished for good, and returns the rest.</summary>
        public List<AgentRecord> Load()
        {
            var list = new List<AgentRecord>();
            if (!System.IO.Directory.Exists(this._dir))
            {
                lock (this._cacheGate)
                {
                    this._fileCache.Clear();
                }

                return list;
            }

            var nowUtcTicks = DateTime.UtcNow.Ticks;
            HashSet<String> seenKeys = null;
            lock (this._cacheGate)
            {
                if (this._fileCache.Count > 0)
                {
                    seenKeys = new HashSet<String>(StringComparer.Ordinal);
                }
            }

            var count = 0;
            foreach (var path in System.IO.Directory.EnumerateFiles(this._dir, "*.json"))
            {
                if (count >= MaxSlotFiles)
                {
                    break;
                }

                count++;
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length <= 0 || info.Length > MaxSlotFileBytes)
                    {
                        continue;
                    }

                    var key = Path.GetFileNameWithoutExtension(path);
                    seenKeys?.Add(key);
                    var mtimeTicks = info.LastWriteTimeUtc.Ticks;
                    var len = info.Length;
                    AgentRecord rec = null;
                    lock (this._cacheGate)
                    {
                        if (this._fileCache.TryGetValue(key, out var cached)
                            && cached.MtimeTicks == mtimeTicks
                            && cached.Length == len
                            && (nowUtcTicks - cached.MtimeTicks) > SettledMtimeDeltaTicks)
                        {
                            this.CacheHits++;
                            rec = cached.Parsed.CloneForApply();
                        }
                    }

                    if (rec == null)
                    {
                        var parsed = AgentRecord.Parse(key, File.ReadAllText(path));
                        lock (this._cacheGate)
                        {
                            this._fileCache[key] = (mtimeTicks, len, parsed);
                        }

                        rec = parsed.CloneForApply();
                    }

                    list.Add(rec);
                }
                catch (Exception)
                {
                    // Half-written or foreign file: skip it this round; the hook writes atomically.
                }
            }

            if (seenKeys != null)
            {
                lock (this._cacheGate)
                {
                    if (this._fileCache.Count != seenKeys.Count)
                    {
                        List<String> deadKeys = null;
                        foreach (var k in this._fileCache.Keys)
                        {
                            if (!seenKeys.Contains(k))
                            {
                                (deadKeys ??= new List<String>()).Add(k);
                            }
                        }

                        if (deadKeys != null)
                        {
                            for (var i = 0; i < deadKeys.Count; i++)
                            {
                                this._fileCache.Remove(deadKeys[i]);
                            }
                        }
                    }
                }
            }

            var tickNow = Environment.TickCount64;
            if (this._lastSweepTick == Int64.MinValue || (tickNow - this._lastSweepTick) >= 30_000)
            {
                this._lastSweepTick = tickNow;
                SweepStaleTempEntries(this._dir);
            }

            var keep = Apply(list, this._now(), this._isAlive, out var expired, this.DoneSeconds);
            for (var i = 0; i < expired.Count; i++)
            {
                this.Delete(expired[i]);
            }

            return keep;
        }

        public void Delete(String key)
        {
            lock (this._cacheGate)
            {
                this._fileCache.Remove(key);
            }

            try
            {
                File.Delete(Path.Combine(this._dir, key + ".json"));
            }
            catch (Exception)
            {
            }
        }

        public Boolean SetStopRequested(String key, Int64 now)
        {
            return this.MutateSlotJson(key, obj =>
            {
                obj["stop_requested"] = true;
                obj["stop_requested_at"] = now;
            });
        }

        public Boolean AcknowledgeAlert(String key, Int64 now, String by = "key")
        {
            return this.MutateSlotJson(key, obj =>
            {
                obj["acknowledged"] = true;
                obj["acknowledged_at"] = now;
                obj["acknowledged_by"] = by;
                obj["state"] = "done";
                obj["since"] = now;
                obj["ts"] = now;
            });
        }

        public Int32 AcknowledgeAllAlerts(Int64 now, String by = "key")
        {
            var count = 0;
            foreach (var r in this.Load())
            {
                if (r.IsUnacknowledgedAlert && this.AcknowledgeAlert(r.Key, now, by))
                {
                    count++;
                }
            }

            return count;
        }

        private Boolean MutateSlotJson(String key, Action<JsonObject> mutate)
        {
            if (String.IsNullOrEmpty(key) || !System.IO.Directory.Exists(this._dir))
            {
                return false;
            }

            try
            {
                var safeKey = QuestionPrompt.SanitizeKey(key);
                var path = Path.Combine(this._dir, safeKey + ".json");
                if (!File.Exists(path))
                {
                    return false;
                }

                var node = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
                if (node == null)
                {
                    return false;
                }

                mutate(node);
                var tmp = Path.Combine(this._dir, ".tmp." + Guid.NewGuid().ToString("N"));
                File.WriteAllText(tmp, node.ToJsonString(), new UTF8Encoding(false));
                File.Move(tmp, path, overwrite: true);
                lock (this._cacheGate)
                {
                    this._fileCache.Remove(safeKey);
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Pure lifecycle rules (unit-tested). Returns the records to show; <paramref name="expired"/> lists keys to delete.</summary>
        public static List<AgentRecord> Apply(
            List<AgentRecord> all,
            Int64 now,
            Func<Int32, Boolean> isAlive,
            out List<String> expired,
            Double doneSeconds = 45)
        {
            expired = new List<String>();
            var doneTtl = Math.Max(5.0, doneSeconds);
            var sessions = new Dictionary<String, AgentRecord>(StringComparer.Ordinal);
            foreach (var p in all.Where(r => !r.IsSubagent).OrderBy(r => r.Ts))
            {
                if (!String.IsNullOrEmpty(p.Session))
                {
                    sessions[p.Session] = p;
                }

                if (!String.IsNullOrEmpty(p.AgentId))
                {
                    sessions[p.AgentId] = p;
                }

                if (!String.IsNullOrEmpty(p.Key))
                {
                    sessions[p.Key] = p;
                }
            }

            var pidCache = new Dictionary<Int32, Boolean>();
            var keep = new List<AgentRecord>();

            foreach (var r in all)
            {
                var age = now - r.Ts;
                if (r.Sticky)
                {
                    if (!r.Acknowledged)
                    {
                        if (age > StickyAlertTtl.TotalSeconds)
                        {
                            expired.Add(r.Key);
                        }
                        else
                        {
                            keep.Add(r);
                        }

                        continue;
                    }

                    var ackAge = now - (r.AcknowledgedAt > 0 ? r.AcknowledgedAt : r.Since);
                    if (ackAge > AcknowledgedAlertDiskTtl.TotalSeconds)
                    {
                        expired.Add(r.Key);
                    }
                    else if (ackAge <= doneTtl)
                    {
                        keep.Add(r);
                    }

                    // Between doneTtl (45s) and 2h, omit from the keypad board so the key frees up,
                    // while leaving the acknowledged JSON file on disk for agents to read.
                    continue;
                }

                var pidDead = false;
                if (r.Pid > 0)
                {
                    if (!pidCache.TryGetValue(r.Pid, out var alive))
                    {
                        alive = isAlive(r.Pid);
                        pidCache[r.Pid] = alive;
                    }

                    pidDead = !alive;
                }

                var cwdGone = r.CwdExisted && !String.IsNullOrEmpty(r.Cwd) && !System.IO.Directory.Exists(r.Cwd);
                if (pidDead || cwdGone)
                {
                    expired.Add(r.Key);
                    continue;
                }

                if (r.IsSubagent)
                {
                    var pKey = r.EffectiveParent;
                    // A sub-agent whose parent has since finished (Esc, error) never got SubagentStop.
                    if ((r.State == AgentState.Running || r.State == AgentState.NeedsYou)
                        && !String.IsNullOrEmpty(pKey)
                        && sessions.TryGetValue(pKey, out var parent)
                        && parent.Ts > r.Ts
                        && (parent.State == AgentState.Done || parent.State == AgentState.Idle || parent.State == AgentState.Error))
                    {
                        r.State = AgentState.Done;
                        r.Since = parent.Ts;
                    }
                }

                // Finished boxes stay green for doneTtl (default 45s) and then disappear cleanly from the board.
                if (r.State == AgentState.Done && (now - r.Since) > doneTtl)
                {
                    expired.Add(r.Key);
                    continue;
                }

                if (r.State == AgentState.Idle && (now - r.Since) > IdleTtl.TotalSeconds)
                {
                    expired.Add(r.Key);
                    continue;
                }

                if (r.State == AgentState.Error && (now - r.Since) > ErrorTtl.TotalSeconds)
                {
                    expired.Add(r.Key);
                    continue;
                }

                keep.Add(r);
            }

            LinkSubagents(keep);

            // A session waiting on its sub-agents isn't stuck: its fire burns with their tool calls too.
            for (var i = 0; i < keep.Count; i++)
            {
                var parent = keep[i];
                if (!parent.IsSubagent && parent.State == AgentState.Running && parent.Subagents.Count > 0)
                {
                    var childBeats = parent.Subagents.SelectMany(r => r.Beats);
                    parent.Beats = parent.Beats.Concat(childBeats).Distinct().OrderBy(b => b).ToList();
                }
            }

            // Reap abandoned / finished items that turned stale and lingered past StaleTtl (default 3m after stale)
            // so dead sessions and in-process sub-agents never stick to keys forever.
            var staleExpired = false;
            for (var i = keep.Count - 1; i >= 0; i--)
            {
                var r = keep[i];
                if (!r.Sticky && r.IsStale(now) && r.StaleOverdueSeconds(now) > StaleTtl.TotalSeconds)
                {
                    expired.Add(r.Key);
                    keep.RemoveAt(i);
                    staleExpired = true;
                }
            }

            if (staleExpired)
            {
                LinkSubagents(keep);
            }

            return keep;
        }

        /// <summary>
        /// Attaches sub-agent records under their matching parent session and returns the top-level records
        /// (parents plus any orphan sub-agents whose parent session is not present).
        /// </summary>
        public static List<AgentRecord> LinkSubagents(IReadOnlyList<AgentRecord> records)
        {
            var parentsByKey = new Dictionary<String, AgentRecord>(StringComparer.Ordinal);
            var topLevel = new List<AgentRecord>();
            var hasSubRecords = records.Any(r => r.IsSubagent);

            foreach (var r in records)
            {
                if (r.IsSubagent)
                {
                    continue;
                }

                if (hasSubRecords)
                {
                    r.Subagents.Clear();
                }

                topLevel.Add(r);
                if (!String.IsNullOrEmpty(r.Session))
                {
                    parentsByKey[r.Session] = r;
                    parentsByKey[QuestionPrompt.SanitizeKey(r.Session)] = r;
                }

                if (!String.IsNullOrEmpty(r.AgentId))
                {
                    parentsByKey[r.AgentId] = r;
                    parentsByKey[QuestionPrompt.SanitizeKey(r.AgentId)] = r;
                }

                if (!String.IsNullOrEmpty(r.Key))
                {
                    parentsByKey[r.Key] = r;
                }
            }

            foreach (var sub in records)
            {
                if (!sub.IsSubagent)
                {
                    continue;
                }

                var pKey = sub.EffectiveParent;
                if (!String.IsNullOrEmpty(pKey)
                    && (parentsByKey.TryGetValue(pKey, out var parent)
                        || parentsByKey.TryGetValue(QuestionPrompt.SanitizeKey(pKey), out parent)))
                {
                    parent.Subagents.Add(sub);
                }
                else
                {
                    topLevel.Add(sub);
                }
            }

            foreach (var p in topLevel)
            {
                if (p.Subagents.Count > 1)
                {
                    p.Subagents = Board.ByUrgency(p.Subagents).ToList();
                }
            }

            return topLevel;
        }

        public static Boolean IsProcessAlive(Int32 pid)
        {
            if (pid <= 0)
            {
                return false;
            }

            // On macOS/Linux, Process.GetProcessById snapshots the entire kernel process table (KERN_PROC_ALL).
            // kill(pid, 0) checks liveness in a single zero-allocation syscall.
            if (!OperatingSystem.IsWindows())
            {
                var rc = PosixKill(pid, 0);
                return rc == 0 || Marshal.GetLastPInvokeError() == 1; // 1 = EPERM (exists, owned by another user)
            }

            try
            {
                using var p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch (Exception)
            {
                return false;
            }
        }

        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        private static extern Int32 PosixKill(Int32 pid, Int32 sig);

        private static void SweepStaleTempEntries(String dir)
        {
            try
            {
                var cutoff = DateTime.UtcNow.AddSeconds(-60);
                foreach (var entry in System.IO.Directory.EnumerateFileSystemEntries(dir, ".*"))
                {
                    var name = Path.GetFileName(entry);
                    if (!name.StartsWith(".tmp.", StringComparison.Ordinal) && !name.StartsWith(".lock.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (System.IO.Directory.GetLastWriteTimeUtc(entry) < cutoff)
                    {
                        if (System.IO.Directory.Exists(entry))
                        {
                            System.IO.Directory.Delete(entry, true);
                        }
                        else
                        {
                            File.Delete(entry);
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
