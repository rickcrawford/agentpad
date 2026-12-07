namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;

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
        public static readonly TimeSpan StaleTtl = TimeSpan.FromHours(12);
        public const Int64 MaxSlotFileBytes = 65536;
        public const Int32 MaxSlotFiles = 256;

        private readonly String _dir;
        private readonly Func<Int64> _now;
        private readonly Func<Int32, Boolean> _isAlive;

        public SlotStore(String dir, Func<Int64> now = null, Func<Int32, Boolean> isAlive = null, Double doneSeconds = 45)
        {
            this._dir = dir;
            this._now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            this._isAlive = isAlive ?? IsProcessAlive;
            this.DoneSeconds = doneSeconds;
        }

        public Double DoneSeconds { get; set; } = DefaultDoneTtl.TotalSeconds;

        public static String DefaultDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agentboard", "slots");

        public String Directory => this._dir;

        /// <summary>Loads every record, deletes the ones that are finished for good, and returns the rest.</summary>
        public List<AgentRecord> Load()
        {
            var list = new List<AgentRecord>();
            if (!System.IO.Directory.Exists(this._dir))
            {
                return list;
            }

            foreach (var path in System.IO.Directory.EnumerateFiles(this._dir, "*.json").Take(MaxSlotFiles))
            {
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length <= 0 || info.Length > MaxSlotFileBytes)
                    {
                        continue;
                    }

                    var key = Path.GetFileNameWithoutExtension(path);
                    list.Add(AgentRecord.Parse(key, File.ReadAllText(path)));
                }
                catch (Exception)
                {
                    // Half-written or foreign file: skip it this round; the hook writes atomically.
                }
            }

            SweepStaleTempEntries(this._dir);

            var keep = Apply(list, this._now(), this._isAlive, out var expired, this.DoneSeconds);
            foreach (var key in expired)
            {
                this.Delete(key);
            }

            return keep;
        }

        public void Delete(String key)
        {
            try
            {
                File.Delete(Path.Combine(this._dir, key + ".json"));
            }
            catch (Exception)
            {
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
            var sessions = all.Where(r => !r.IsSubagent && !String.IsNullOrEmpty(r.Session))
                .GroupBy(r => r.Session, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Ts).First(), StringComparer.Ordinal);
            var pidCache = new Dictionary<Int32, Boolean>();
            var keep = new List<AgentRecord>();

            foreach (var r in all)
            {
                var age = now - r.Ts;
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

                if (age > StaleTtl.TotalSeconds || pidDead)
                {
                    expired.Add(r.Key);
                    continue;
                }

                if (r.IsSubagent)
                {
                    // A sub-agent whose parent has since finished (Esc, error) never got SubagentStop.
                    if ((r.State == AgentState.Running || r.State == AgentState.NeedsYou)
                        && sessions.TryGetValue(r.Session, out var parent)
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

            // A session waiting on its sub-agents isn't stuck: its fire burns with their tool calls too.
            foreach (var parent in keep.Where(r => !r.IsSubagent && r.State == AgentState.Running))
            {
                var childBeats = keep.Where(r => r.IsSubagent && r.Session == parent.Session).SelectMany(r => r.Beats);
                parent.Beats = parent.Beats.Concat(childBeats).Distinct().OrderBy(b => b).ToList();
            }

            return keep;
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
