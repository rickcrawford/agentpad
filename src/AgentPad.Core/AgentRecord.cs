namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;

    public enum AgentState
    {
        NeedsYou = 0,
        Error = 1,
        Running = 2,
        Done = 3,
        Idle = 4,
    }

    /// <summary>One agent or sub-agent, as written by hooks/agent-status or agentpad-mcp into ~/.agentboard/slots.</summary>
    public sealed class AgentRecord
    {
        public const Int64 StaleBeatSeconds = 600;

        public String Key { get; set; } = "";
        public String Tool { get; set; } = "";
        public Boolean IsSubagent { get; set; }
        public String Session { get; set; } = "";
        public String AgentId { get; set; } = "";
        public String ParentId { get; set; } = "";
        public String Agent { get; set; } = "";
        public String AgentType { get; set; } = "";
        public String Role { get; set; } = "";
        public String Name { get; set; } = "";
        public String Harness { get; set; } = "";
        public String Model { get; set; } = "";
        public String Task { get; set; } = "";
        public String Step { get; set; } = "";
        public String Project { get; set; } = "";
        public String Cwd { get; set; } = "";
        public Boolean CwdExisted { get; set; }
        public AgentState State { get; set; } = AgentState.Idle;
        public Boolean ExplicitStale { get; set; }
        public String Event { get; set; } = "";
        public String Detail { get; set; } = "";
        public String Tty { get; set; } = "";
        public Int32 Pid { get; set; }

        /// <summary>Optional task progress percentage (0..100), or -1 when unreported.</summary>
        public Int32 Progress { get; set; } = -1;

        /// <summary>Optional dead-man heartbeat timeout in seconds (defaults to 600s when &lt;= 0).</summary>
        public Int32 Ttl { get; set; }

        /// <summary>Optional URL or local log/file path opened when the key is pressed.</summary>
        public String OpenTarget { get; set; } = "";

        /// <summary>Graceful stop flag requested by the user from the keypad or CLI.</summary>
        public Boolean StopRequested { get; set; }

        public Int64 StopRequestedAt { get; set; }

        /// <summary>True when this slot is a sticky alert that stays on the pad until acknowledged.</summary>
        public Boolean Sticky { get; set; }

        public String AlertLevel { get; set; } = "";

        public Boolean Acknowledged { get; set; }

        public Int64 AcknowledgedAt { get; set; }

        public String AcknowledgedBy { get; set; } = "";

        /// <summary>Unix seconds of the last event.</summary>
        public Int64 Ts { get; set; }

        /// <summary>Unix seconds when the current state began.</summary>
        public Int64 Since { get; set; }

        /// <summary>Unix seconds of recent tool calls (newest last), for the heartbeat line and stale check.</summary>
        public List<Int64> Beats { get; set; } = new List<Int64>();

        /// <summary>Child sub-agents nested under this parent session.</summary>
        public List<AgentRecord> Subagents { get; set; } = new List<AgentRecord>();

        public String EffectiveRole => !String.IsNullOrEmpty(this.Role) ? this.Role : this.AgentType;

        public String EffectiveParent => !String.IsNullOrEmpty(this.ParentId) ? this.ParentId : (this.IsSubagent ? this.Session : "");

        public String EffectiveTool =>
            !String.IsNullOrEmpty(this.Harness)
            && (String.IsNullOrEmpty(this.Tool)
                || String.Equals(this.Tool, "mcp", StringComparison.OrdinalIgnoreCase)
                || String.Equals(this.Tool, "agent", StringComparison.OrdinalIgnoreCase))
                ? this.Harness.ToLowerInvariant()
                : this.Tool;

        public String Title =>
            !String.IsNullOrEmpty(this.Name) ? this.Name :
            (this.IsSubagent && !String.IsNullOrEmpty(this.EffectiveRole)) ? this.EffectiveRole :
            !String.IsNullOrEmpty(this.Project) ? this.Project :
            !String.IsNullOrEmpty(this.Detail) ? this.Detail :
            this.Session;

        public String WhoLabel =>
            (!String.IsNullOrEmpty(this.Harness) && !String.IsNullOrEmpty(this.Model)) ? $"{this.Harness} · {this.Model}" :
            !String.IsNullOrEmpty(this.Harness) ? this.Harness :
            this.Model;

        public String TaskStepLabel =>
            (!String.IsNullOrEmpty(this.Task) && !String.IsNullOrEmpty(this.Step)) ? $"{this.Task} · {this.Step}" :
            !String.IsNullOrEmpty(this.Task) ? this.Task :
            this.Step;

        public Int32 ActiveSubagentCount
        {
            get
            {
                var n = 0;
                for (var i = 0; i < this.Subagents.Count; i++)
                {
                    var st = this.Subagents[i].State;
                    if (st == AgentState.Running || st == AgentState.NeedsYou)
                    {
                        n++;
                    }
                }

                return n;
            }
        }

        public Int64 EffectiveStaleSeconds => this.Ttl > 0 ? this.Ttl : StaleBeatSeconds;

        public Boolean IsUnacknowledgedAlert => this.Sticky && !this.Acknowledged;

        public Int32 WaitingSubagentCount
        {
            get
            {
                var n = 0;
                for (var i = 0; i < this.Subagents.Count; i++)
                {
                    if (this.Subagents[i].State == AgentState.NeedsYou)
                    {
                        n++;
                    }
                }

                return n;
            }
        }

        public Boolean IsStale(Double nowSeconds)
        {
            if (this.ExplicitStale)
            {
                return true;
            }

            if (this.Sticky)
            {
                return false;
            }

            if (this.State != AgentState.Running && this.State != AgentState.NeedsYou)
            {
                return false;
            }

            var threshold = this.EffectiveStaleSeconds;
            if (this.Beats.Count > 0)
            {
                var lastBeat = this.Beats[0];
                for (var i = 1; i < this.Beats.Count; i++)
                {
                    if (this.Beats[i] > lastBeat)
                    {
                        lastBeat = this.Beats[i];
                    }
                }

                return (nowSeconds - lastBeat) >= threshold;
            }

            var anchor = this.Ts > 0 ? this.Ts : this.Since;
            return anchor > 0 && (nowSeconds - anchor) >= threshold;
        }

        public Double StaleSeconds(Double nowSeconds)
        {
            if (this.Beats.Count > 0)
            {
                var lastBeat = this.Beats[0];
                for (var i = 1; i < this.Beats.Count; i++)
                {
                    if (this.Beats[i] > lastBeat)
                    {
                        lastBeat = this.Beats[i];
                    }
                }

                return Math.Max(0, nowSeconds - lastBeat);
            }

            var anchor = this.Ts > 0 ? this.Ts : this.Since;
            return anchor > 0 ? Math.Max(0, nowSeconds - anchor) : 0;
        }

        /// <summary>Seconds elapsed after this record crossed its stale threshold (0 when not yet stale).</summary>
        public Double StaleOverdueSeconds(Double nowSeconds)
        {
            if (!this.IsStale(nowSeconds))
            {
                return 0;
            }

            if (this.ExplicitStale)
            {
                var anchor = this.Ts > 0 ? this.Ts : this.Since;
                return anchor > 0 ? Math.Max(0, nowSeconds - anchor) : 0;
            }

            return Math.Max(0, this.StaleSeconds(nowSeconds) - this.EffectiveStaleSeconds);
        }

        /// <summary>Creates a fresh lifecycle-safe copy from a cached parsed record so <see cref="SlotStore.Apply"/> can mutate <c>State</c>, <c>Since</c>, <c>Beats</c>, and <c>Subagents</c> without polluting the file cache.</summary>
        public AgentRecord CloneForApply() => new()
        {
            Key = this.Key,
            Tool = this.Tool,
            IsSubagent = this.IsSubagent,
            Session = this.Session,
            AgentId = this.AgentId,
            ParentId = this.ParentId,
            Agent = this.Agent,
            AgentType = this.AgentType,
            Role = this.Role,
            Name = this.Name,
            Harness = this.Harness,
            Model = this.Model,
            Task = this.Task,
            Step = this.Step,
            Project = this.Project,
            Cwd = this.Cwd,
            CwdExisted = this.CwdExisted,
            State = this.State,
            ExplicitStale = this.ExplicitStale,
            Event = this.Event,
            Detail = this.Detail,
            Tty = this.Tty,
            Pid = this.Pid,
            Progress = this.Progress,
            Ttl = this.Ttl,
            OpenTarget = this.OpenTarget,
            StopRequested = this.StopRequested,
            StopRequestedAt = this.StopRequestedAt,
            Sticky = this.Sticky,
            AlertLevel = this.AlertLevel,
            Acknowledged = this.Acknowledged,
            AcknowledgedAt = this.AcknowledgedAt,
            AcknowledgedBy = this.AcknowledgedBy,
            Ts = this.Ts,
            Since = this.Since,
            Beats = new List<Int64>(this.Beats),
            Subagents = new List<AgentRecord>(),
        };

        public static AgentRecord Parse(String key, String json)
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var rawState = Str(r, "state");
            var parentId = Str(r, "parent_id");
            var isSub = Str(r, "kind") == "subagent" || !String.IsNullOrEmpty(parentId);
            var role = Str(r, "role");
            var agentType = Str(r, "agent_type");
            if (String.IsNullOrEmpty(agentType) && !String.IsNullOrEmpty(role))
            {
                agentType = role;
            }

            if (String.IsNullOrEmpty(role) && isSub)
            {
                role = agentType;
            }

            var session = Str(r, "session");
            if (String.IsNullOrEmpty(session) && !String.IsNullOrEmpty(parentId))
            {
                session = parentId;
            }

            var explicitStale = String.Equals(rawState, "stale", StringComparison.Ordinal)
                || (r.TryGetProperty("stale", out var stProp) && stProp.ValueKind == JsonValueKind.True);

            var rec = new AgentRecord
            {
                Key = key,
                Tool = Str(r, "tool"),
                IsSubagent = isSub,
                Session = session,
                AgentId = Str(r, "agent_id"),
                ParentId = parentId,
                Agent = Str(r, "agent"),
                AgentType = agentType,
                Role = role,
                Name = Str(r, "name"),
                Harness = Str(r, "harness"),
                Model = Str(r, "model"),
                Task = Str(r, "task"),
                Step = Str(r, "step"),
                Project = Str(r, "project"),
                Cwd = Str(r, "cwd"),
                CwdExisted = Bool(r, "cwd_exists"),
                State = explicitStale && String.Equals(rawState, "stale", StringComparison.Ordinal) ? AgentState.Running : ParseState(rawState),
                ExplicitStale = explicitStale,
                Event = Str(r, "event"),
                Detail = Str(r, "detail"),
                Tty = Str(r, "tty"),
                Pid = (Int32)Num(r, "pid"),
                Progress = r.TryGetProperty("progress", out var pr) && (pr.ValueKind == JsonValueKind.Number || pr.ValueKind == JsonValueKind.String)
                    ? Math.Clamp((Int32)Num(r, "progress"), 0, 100)
                    : -1,
                Ttl = (Int32)Math.Max(0, Num(r, "ttl")),
                OpenTarget = Str(r, "open"),
                StopRequested = Bool(r, "stop_requested"),
                StopRequestedAt = Num(r, "stop_requested_at"),
                Sticky = Bool(r, "sticky"),
                AlertLevel = Str(r, "alert_level"),
                Acknowledged = Bool(r, "acknowledged"),
                AcknowledgedAt = Num(r, "acknowledged_at"),
                AcknowledgedBy = Str(r, "acknowledged_by"),
                Ts = Num(r, "ts"),
                Since = Num(r, "since"),
            };
            if (rec.Since == 0)
            {
                rec.Since = rec.Ts;
            }

            if (r.TryGetProperty("beats", out var beats) && beats.ValueKind == JsonValueKind.Array)
            {
                foreach (var b in beats.EnumerateArray())
                {
                    if (b.ValueKind == JsonValueKind.Number && b.TryGetInt64(out var v))
                    {
                        rec.Beats.Add(v);
                    }
                }
            }

            return rec;
        }

        public static AgentState ParseState(String s) => s switch
        {
            "needs_you" => AgentState.NeedsYou,
            "error" => AgentState.Error,
            "running" => AgentState.Running,
            "done" => AgentState.Done,
            _ => AgentState.Idle,
        };

        private static String Str(JsonElement e, String name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        private static Boolean Bool(JsonElement e, String name) =>
            e.TryGetProperty(name, out var v)
            && (v.ValueKind == JsonValueKind.True
                || (v.ValueKind == JsonValueKind.String && String.Equals(v.GetString(), "true", StringComparison.OrdinalIgnoreCase)));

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
}
