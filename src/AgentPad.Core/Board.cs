namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public enum TileKind
    {
        Empty,
        Agent,
        Overflow,
        Launcher,
        QuestionHeader,
        QuestionOption,
        QuestionTerminal,
        ExpiredNotice,
    }

    public sealed class Tile
    {
        public static readonly Tile Empty = new Tile { Kind = TileKind.Empty };

        public TileKind Kind { get; init; }
        public AgentRecord Agent { get; init; }
        public LauncherSpec Launcher { get; init; }
        public QuestionPrompt Question { get; init; }
        public ExpiredQuestionNotice ExpiredNotice { get; init; }
        public Int32 OptionIndex { get; init; }
        public Boolean Selected { get; init; }

        /// <summary>True on Key 1 (top-left) when viewing a parent agent's running sub-agents.</summary>
        public Boolean IsSubagentViewParent { get; init; }

        /// <summary>For the overflow tile: the agents not on screen, most urgent first.</summary>
        public IReadOnlyList<AgentRecord> Hidden { get; init; } = Array.Empty<AgentRecord>();

        /// <summary>For the overflow tile: true while showing a later page (press returns to page 1).</summary>
        public Boolean OnLaterPage { get; init; }
    }

    /// <summary>
    /// Maps agents onto the 9 keys. Agents keep their key once they have one, so the pad doesn't
    /// reshuffle under your finger. With more than 9 agents, key 9 becomes an overflow key, and an
    /// agent that needs you swaps in for the least important visible one.
    /// </summary>
    public sealed class Board
    {
        public const Int32 Keys = 9;
        public static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(20);

        private readonly String[] _assigned = new String[Keys];
        private readonly String[] _subAssigned = new String[Keys - 1];
        private Tile[] _tiles = Enumerable.Repeat(Tile.Empty, Keys).ToArray();
        private List<AgentRecord> _hidden = new List<AgentRecord>();
        private List<AgentRecord> _subHidden = new List<AgentRecord>();
        private Int32 _page;
        private Int64 _pageSetAt;
        private String _focusedParentKey;
        private Int32 _subPage;
        private Int64 _subPageSetAt;

        public IReadOnlyList<Tile> Tiles => this._tiles;

        public Int32 Page => this._focusedParentKey != null ? this._subPage : this._page;

        public String FocusedParentKey => this._focusedParentKey;

        public Boolean IsInSubagentView => this._focusedParentKey != null;

        public static Boolean HasMultipleRunningSubagents(AgentRecord r) =>
            r != null
            && !r.IsSubagent
            && (r.ActiveSubagentCount >= 2 || r.Subagents.Count(s => s.State != AgentState.Idle) >= 2);

        public void OpenSubagentView(String parentKey)
        {
            if (String.IsNullOrEmpty(parentKey))
            {
                return;
            }

            this._focusedParentKey = parentKey;
            Array.Clear(this._subAssigned, 0, this._subAssigned.Length);
            this._subHidden = new List<AgentRecord>();
            this._subPage = 0;
        }

        public void CloseSubagentView()
        {
            this._focusedParentKey = null;
            Array.Clear(this._subAssigned, 0, this._subAssigned.Length);
            this._subHidden = new List<AgentRecord>();
            this._subPage = 0;
        }

        public static Int32 Rank(AgentRecord r)
        {
            if (r.IsUnacknowledgedAlert)
            {
                return 0;
            }

            var rank = (Int32)r.State;
            for (var i = 0; i < r.Subagents.Count; i++)
            {
                var subRank = r.Subagents[i].IsUnacknowledgedAlert ? 0 : (Int32)r.Subagents[i].State;
                if (subRank < rank)
                {
                    rank = subRank;
                }
            }

            return rank;
        }

        /// <summary>Most urgent first; among agents that need you, the one waiting longest first.</summary>
        public static IEnumerable<AgentRecord> ByUrgency(IEnumerable<AgentRecord> records) =>
            records.OrderBy(Rank)
                   .ThenBy(r => r.State == AgentState.NeedsYou ? r.Since : -r.Ts)
                   .ThenBy(r => r.Key, StringComparer.Ordinal);

        public static Boolean IsDormant(IReadOnlyList<AgentRecord> records, Int64 now) =>
            records.Count == 0
            || records.All(r => r.State == AgentState.Idle && now - r.Since > SlotStore.IdleTtl.TotalSeconds);

        public static Tile[] BuildQuestionTiles(QuestionPrompt q, Int32 selectedOption)
        {
            var tiles = new Tile[Keys];
            tiles[0] = new Tile { Kind = TileKind.QuestionHeader, Question = q };
            var count = Math.Min(QuestionPrompt.MaxOptions, q.Options.Count);
            var sel = Math.Clamp(selectedOption, 0, Math.Max(0, count - 1));
            for (var i = 1; i < Keys - 1; i++)
            {
                var optIdx = i - 1;
                tiles[i] = optIdx < count
                    ? new Tile { Kind = TileKind.QuestionOption, Question = q, OptionIndex = optIdx, Selected = optIdx == sel }
                    : Tile.Empty;
            }

            tiles[Keys - 1] = new Tile { Kind = TileKind.QuestionTerminal, Question = q };
            return tiles;
        }

        public void Update(
            IReadOnlyList<AgentRecord> records,
            Int64 now,
            IReadOnlyList<LauncherSpec> launchers = null,
            QuestionPrompt activeQuestion = null,
            Int32 selectedIndex = -1,
            ExpiredQuestionNotice expiredNotice = null)
        {
            if (activeQuestion != null && activeQuestion.Options.Count > 0)
            {
                this._tiles = BuildQuestionTiles(activeQuestion, selectedIndex < 0 ? activeQuestion.RecommendedIndex : selectedIndex);
                return;
            }

            if (launchers != null && launchers.Count > 0 && IsDormant(records, now))
            {
                this.CloseSubagentView();
                Array.Clear(this._assigned, 0, Keys);
                this._hidden = new List<AgentRecord>();
                this._page = 0;
                var launchTiles = new Tile[Keys];
                for (var i = 0; i < Keys; i++)
                {
                    launchTiles[i] = i < launchers.Count
                        ? new Tile { Kind = TileKind.Launcher, Launcher = launchers[i] }
                        : Tile.Empty;
                }

                if (expiredNotice != null)
                {
                    launchTiles[0] = new Tile { Kind = TileKind.ExpiredNotice, ExpiredNotice = expiredNotice };
                }

                this._tiles = launchTiles;
                return;
            }

            var topLevel = SlotStore.LinkSubagents(records);

            if (this._focusedParentKey != null)
            {
                var focusedParent = topLevel.FirstOrDefault(r =>
                    String.Equals(r.Key, this._focusedParentKey, StringComparison.Ordinal)
                    || String.Equals(r.Session, this._focusedParentKey, StringComparison.Ordinal)
                    || (!String.IsNullOrEmpty(r.AgentId) && String.Equals(r.AgentId, this._focusedParentKey, StringComparison.Ordinal)));

                var visibleChildren = focusedParent?.Subagents
                    .Where(s => s.State != AgentState.Idle)
                    .ToList();

                if (focusedParent != null && visibleChildren != null && visibleChildren.Count > 0)
                {
                    this._tiles = this.BuildSubagentViewTiles(focusedParent, visibleChildren, now, selectedIndex);
                    return;
                }

                this.CloseSubagentView();
            }

            var byKey = topLevel.ToDictionary(r => r.Key, r => r, StringComparer.Ordinal);
            var overflow = topLevel.Count > Keys;
            var capacity = overflow ? Keys - 1 : Keys;

            // 1. Forget agents that are gone, and free key 9 when it becomes the overflow key.
            for (var i = 0; i < Keys; i++)
            {
                if (this._assigned[i] != null && (!byKey.ContainsKey(this._assigned[i]) || i >= capacity))
                {
                    this._assigned[i] = null;
                }
            }

            var shown = new HashSet<String>(this._assigned.Where(k => k != null), StringComparer.Ordinal);
            var pending = ByUrgency(topLevel.Where(r => !shown.Contains(r.Key))).ToList();

            // 2. New agents fill free keys in order.
            for (var i = 0; i < capacity && pending.Count > 0; i++)
            {
                if (this._assigned[i] == null)
                {
                    this._assigned[i] = pending[0].Key;
                    pending.RemoveAt(0);
                }
            }

            // 3. A more urgent hidden agent replaces the least urgent visible one, in place.
            while (pending.Count > 0)
            {
                var candidate = pending[0];
                var victim = Enumerable.Range(0, capacity)
                    .Select(i => (i, r: byKey[this._assigned[i]]))
                    .OrderByDescending(x => Rank(x.r))
                    .ThenBy(x => x.r.Ts)
                    .First();
                if (Rank(candidate) >= Rank(victim.r))
                {
                    break;
                }

                pending.RemoveAt(0);
                pending.Add(victim.r);
                this._assigned[victim.i] = candidate.Key;
                pending = ByUrgency(pending).ToList();
            }

            this._hidden = pending;

            if (!overflow || (this._page > 0 && now - this._pageSetAt > PageTimeout.TotalSeconds))
            {
                this._page = 0;
            }

            var pageCount = 1 + ((this._hidden.Count + capacity - 1) / capacity);
            if (this._page >= pageCount)
            {
                this._page = 0;
            }

            var tiles = new Tile[Keys];
            if (this._page == 0)
            {
                for (var i = 0; i < capacity; i++)
                {
                    tiles[i] = this._assigned[i] == null
                        ? Tile.Empty
                        : new Tile { Kind = TileKind.Agent, Agent = byKey[this._assigned[i]], Selected = i == selectedIndex };
                }
            }
            else
            {
                var slice = this._hidden.Skip((this._page - 1) * capacity).Take(capacity).ToList();
                for (var i = 0; i < capacity; i++)
                {
                    tiles[i] = i < slice.Count
                        ? new Tile { Kind = TileKind.Agent, Agent = slice[i], Selected = i == selectedIndex }
                        : Tile.Empty;
                }
            }

            if (overflow)
            {
                tiles[Keys - 1] = new Tile { Kind = TileKind.Overflow, Hidden = this._hidden, OnLaterPage = this._page > 0 };
            }

            if (expiredNotice != null)
            {
                var emptySlot = Array.FindIndex(tiles, t => t == null || t.Kind == TileKind.Empty);
                var targetSlot = emptySlot >= 0 ? emptySlot : 0;
                tiles[targetSlot] = new Tile { Kind = TileKind.ExpiredNotice, ExpiredNotice = expiredNotice };
            }

            this._tiles = tiles;
        }

        private Tile[] BuildSubagentViewTiles(AgentRecord parent, List<AgentRecord> children, Int64 now, Int32 selectedIndex)
        {
            const Int32 ChildSlots = Keys - 1; // Key 0 is the parent; Keys 1..8 are child sub-views.
            var byKey = children.ToDictionary(c => c.Key, c => c, StringComparer.Ordinal);
            var overflow = children.Count > ChildSlots;
            var capacity = overflow ? ChildSlots - 1 : ChildSlots;

            for (var i = 0; i < ChildSlots; i++)
            {
                if (this._subAssigned[i] != null && (!byKey.ContainsKey(this._subAssigned[i]) || i >= capacity))
                {
                    this._subAssigned[i] = null;
                }
            }

            var shown = new HashSet<String>(this._subAssigned.Where(k => k != null), StringComparer.Ordinal);
            var pending = ByUrgency(children.Where(c => !shown.Contains(c.Key))).ToList();

            for (var i = 0; i < capacity && pending.Count > 0; i++)
            {
                if (this._subAssigned[i] == null)
                {
                    this._subAssigned[i] = pending[0].Key;
                    pending.RemoveAt(0);
                }
            }

            while (pending.Count > 0)
            {
                var candidate = pending[0];
                var victim = Enumerable.Range(0, capacity)
                    .Select(i => (i, r: byKey[this._subAssigned[i]]))
                    .OrderByDescending(x => Rank(x.r))
                    .ThenBy(x => x.r.Ts)
                    .First();
                if (Rank(candidate) >= Rank(victim.r))
                {
                    break;
                }

                pending.RemoveAt(0);
                pending.Add(victim.r);
                this._subAssigned[victim.i] = candidate.Key;
                pending = ByUrgency(pending).ToList();
            }

            this._subHidden = pending;

            if (!overflow || (this._subPage > 0 && now - this._subPageSetAt > PageTimeout.TotalSeconds))
            {
                this._subPage = 0;
            }

            var pageCount = 1 + ((this._subHidden.Count + capacity - 1) / capacity);
            if (this._subPage >= pageCount)
            {
                this._subPage = 0;
            }

            var tiles = new Tile[Keys];
            tiles[0] = new Tile
            {
                Kind = TileKind.Agent,
                Agent = parent,
                IsSubagentViewParent = true,
                Selected = selectedIndex == 0,
            };

            if (this._subPage == 0)
            {
                for (var i = 0; i < capacity; i++)
                {
                    var keyIdx = i + 1;
                    tiles[keyIdx] = this._subAssigned[i] == null
                        ? Tile.Empty
                        : new Tile { Kind = TileKind.Agent, Agent = byKey[this._subAssigned[i]], Selected = keyIdx == selectedIndex };
                }
            }
            else
            {
                var slice = this._subHidden.Skip((this._subPage - 1) * capacity).Take(capacity).ToList();
                for (var i = 0; i < capacity; i++)
                {
                    var keyIdx = i + 1;
                    tiles[keyIdx] = i < slice.Count
                        ? new Tile { Kind = TileKind.Agent, Agent = slice[i], Selected = keyIdx == selectedIndex }
                        : Tile.Empty;
                }
            }

            if (overflow)
            {
                tiles[Keys - 1] = new Tile { Kind = TileKind.Overflow, Hidden = this._subHidden, OnLaterPage = this._subPage > 0 };
            }
            else
            {
                for (var k = 1 + capacity; k < Keys; k++)
                {
                    tiles[k] ??= Tile.Empty;
                }
            }

            for (var k = 0; k < Keys; k++)
            {
                tiles[k] ??= Tile.Empty;
            }

            return tiles;
        }

        /// <summary>Overflow key pressed: show the next page of hidden agents (wraps back to page 1).</summary>
        public void NextPage(Int64 now)
        {
            if (this._focusedParentKey != null)
            {
                this._subPage++;
                this._subPageSetAt = now;
                return;
            }

            this._page++;
            this._pageSetAt = now;
        }
    }
}
