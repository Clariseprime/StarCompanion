using System.Numerics;

namespace StarCitizenFleetManager.Games.Minesweeper;

internal enum MinePhase { Ready, Playing, Won, Lost }
internal enum MineMarker { None, Flag, Question }
internal enum MineAction { Reveal, Mark, Chord }
internal sealed class MineCell(int index, int columns)
{
    public int Index { get; } = index;
    public int Row { get; } = index / columns;
    public int Column { get; } = index % columns;
    public bool Mine { get; set; }
    public int Value { get; set; }
    public bool Revealed { get; set; }
    public MineMarker Marker { get; set; }
    public bool Exploded { get; set; }
}
internal sealed record MineCellView(int Row, int Column, bool Revealed, MineMarker Marker, int Value, bool Mine, bool Exploded, bool WrongFlag);
internal sealed record MineGameView(int Rows, int Columns, int Mines, int Flags, int Remaining, int RevealedSafe, int Moves, MinePhase Phase, IReadOnlyList<MineCellView> Cells);
internal sealed record MinePlayerView(int Rows, int Columns, int Mines, int Remaining, MinePhase Phase, IReadOnlyList<MineCellView> Cells);
internal sealed record MineMoveResult(bool Changed, MineAction Action, string? Outcome, MineGameView State, IReadOnlyList<int> ChangedCells);
internal sealed record MineCandidate(int Index, int Row, int Column, int Distance);

/// <summary>Pure rules core. Public snapshots never expose hidden mines during a live game.</summary>
internal sealed class MinesweeperEngine
{
    private readonly Random _random = new();
    private List<MineCell> _cells = [];
    public int Rows { get; private set; }
    public int Columns { get; private set; }
    public int Mines { get; private set; }
    public int Flags { get; private set; }
    public int RevealedSafe { get; private set; }
    public int Moves { get; private set; }
    public MinePhase Phase { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public bool Generated { get; private set; }
    public IReadOnlyList<MineCell> Cells => _cells;

    public MineGameView Reset(int rows, int columns, int mines)
    {
        Rows = Math.Clamp(rows, 5, 30); Columns = Math.Clamp(columns, 5, 40);
        Mines = Math.Clamp(mines, 1, Math.Max(1, Rows * Columns - Math.Min(9, Rows * Columns)));
        _cells = Enumerable.Range(0, Rows * Columns).Select(i => new MineCell(i, Columns)).ToList();
        Flags = RevealedSafe = Moves = 0; Phase = MinePhase.Ready; StartedAt = FinishedAt = null; Generated = false;
        return Snapshot();
    }
    public List<MineCandidate>? ClickableNear(int row, int column, int radius = 1)
    {
        if (!Generated || Phase != MinePhase.Playing) return null;
        var result = new List<MineCandidate>();
        for (var r = Math.Max(0, row - radius); r <= Math.Min(Rows - 1, row + radius); r++)
        for (var c = Math.Max(0, column - radius); c <= Math.Min(Columns - 1, column + radius); c++)
        {
            var cell = _cells[r * Columns + c];
            if (!cell.Revealed && cell.Marker != MineMarker.Flag) result.Add(new(cell.Index, r, c, Math.Abs(r - row) + Math.Abs(c - column)));
        }
        return result;
    }
    public MineCell? BestSafe(IEnumerable<int> indices, int row, int column) => indices.Where(i => i >= 0 && i < _cells.Count).Select(i => _cells[i])
        .Where(c => !c.Revealed && c.Marker != MineMarker.Flag && !c.Mine).OrderBy(c => c.Value > 0).ThenBy(c => c.Value)
        .ThenBy(c => Math.Abs(c.Row - row) + Math.Abs(c.Column - column)).FirstOrDefault();
    private int Index(int row, int column) => row * Columns + column;
    private MineCell? At(int row, int column) => row < 0 || column < 0 || row >= Rows || column >= Columns ? null : _cells[Index(row, column)];
    public IReadOnlyList<MineCell> Neighbors(int row, int column)
    {
        var list = new List<MineCell>(8);
        for (var r = row - 1; r <= row + 1; r++) for (var c = column - 1; c <= column + 1; c++)
            if ((r != row || c != column) && At(r, c) is { } cell) list.Add(cell);
        return list;
    }
    private void Generate(int firstRow, int firstColumn)
    {
        var safe = new HashSet<int>();
        for (var r = Math.Max(0, firstRow - 1); r <= Math.Min(Rows - 1, firstRow + 1); r++)
        for (var c = Math.Max(0, firstColumn - 1); c <= Math.Min(Columns - 1, firstColumn + 1); c++) safe.Add(Index(r, c));
        var candidates = _cells.Where(c => !safe.Contains(c.Index)).Select(c =>
        {
            var corner = (c.Row == 0 || c.Row == Rows - 1) && (c.Column == 0 || c.Column == Columns - 1);
            return (Cell: c, Rank: -Math.Log(Math.Max(double.Epsilon, _random.NextDouble())) / (corner ? .25 : 1));
        }).OrderBy(x => x.Rank).ToArray();
        foreach (var item in candidates.Take(Mines)) item.Cell.Mine = true;
        foreach (var cell in _cells) if (!cell.Mine) cell.Value = Neighbors(cell.Row, cell.Column).Count(n => n.Mine);
        Generated = true;
    }
    public MineMoveResult Reveal(int row, int column) => Move(MineAction.Reveal, row, column);
    public MineMoveResult Mark(int row, int column) => Move(MineAction.Mark, row, column);
    public MineMoveResult Chord(int row, int column) => Move(MineAction.Chord, row, column);
    private MineMoveResult Move(MineAction action, int row, int column)
    {
        var changed = new HashSet<int>(); var target = At(row, column);
        if (target is null || Phase is MinePhase.Won or MinePhase.Lost) return new(false, action, null, Snapshot(), []);
        if (action == MineAction.Mark)
        {
            if (target.Revealed) return new(false, action, null, Snapshot(), []);
            if (Phase == MinePhase.Ready) { Phase = MinePhase.Playing; StartedAt = DateTimeOffset.Now; }
            if (target.Marker == MineMarker.None) { target.Marker = MineMarker.Flag; Flags++; }
            else if (target.Marker == MineMarker.Flag) { target.Marker = MineMarker.Question; Flags--; }
            else target.Marker = MineMarker.None;
            Moves++; changed.Add(target.Index); return new(true, action, null, Snapshot(), changed.ToArray());
        }
        if (action == MineAction.Chord)
        {
            if (Phase != MinePhase.Playing || !target.Revealed || target.Value == 0) return new(false, action, null, Snapshot(), []);
            var adjacent = Neighbors(row, column);
            if (adjacent.Count(c => c.Marker == MineMarker.Flag) != target.Value) return new(false, action, null, Snapshot(), []);
            var hidden = adjacent.Where(c => !c.Revealed && c.Marker != MineMarker.Flag).ToArray();
            if (hidden.Length == 0) return new(false, action, null, Snapshot(), []);
            Moves++;
            var mine = hidden.FirstOrDefault(c => c.Mine);
            if (mine is not null) { mine.Revealed = mine.Exploded = true; changed.Add(mine.Index); End(false); return new(true, action, "lost", Snapshot(), changed.ToArray()); }
            foreach (var cell in hidden) RevealSafe(cell, changed);
            return new(true, action, CheckWin(), Snapshot(), changed.ToArray());
        }
        if (target.Revealed || target.Marker == MineMarker.Flag) return new(false, action, null, Snapshot(), []);
        if (!Generated) { Generate(row, column); Phase = MinePhase.Playing; StartedAt = DateTimeOffset.Now; }
        Moves++;
        if (target.Mine) { target.Revealed = target.Exploded = true; changed.Add(target.Index); End(false); return new(true, action, "lost", Snapshot(), changed.ToArray()); }
        RevealSafe(target, changed);
        return new(true, action, CheckWin(), Snapshot(), changed.ToArray());
    }
    private void RevealSafe(MineCell start, HashSet<int> changed)
    {
        var queue = new Queue<MineCell>(); var seen = new HashSet<int>(); queue.Enqueue(start); seen.Add(start.Index);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue(); if (cell.Revealed || cell.Marker == MineMarker.Flag || cell.Mine) continue;
            cell.Revealed = true; RevealedSafe++; changed.Add(cell.Index);
            if (cell.Value == 0) foreach (var next in Neighbors(cell.Row, cell.Column)) if (!next.Revealed && next.Marker != MineMarker.Flag && seen.Add(next.Index)) queue.Enqueue(next);
        }
    }
    private string? CheckWin() { if (RevealedSafe != _cells.Count - Mines) return null; End(true); return "won"; }
    private void End(bool won) { Phase = won ? MinePhase.Won : MinePhase.Lost; FinishedAt = DateTimeOffset.Now; }
    public MineGameView Snapshot()
    {
        var showMines = Phase is MinePhase.Won or MinePhase.Lost;
        return new(Rows, Columns, Mines, Flags, Mines - Flags, RevealedSafe, Moves, Phase, _cells.Select(c => new MineCellView(c.Row, c.Column,
            c.Revealed, c.Marker, c.Revealed && !c.Mine ? c.Value : 0, showMines && c.Mine, c.Exploded, showMines && c.Marker == MineMarker.Flag && !c.Mine)).ToArray());
    }
    public MinePlayerView PlayerView() => new(Rows, Columns, Mines, Mines - Flags, Phase, _cells.Select(c => new MineCellView(c.Row, c.Column,
        c.Revealed, c.Marker, c.Revealed ? c.Value : 0, false, false, false)).ToArray());
}

internal sealed record TeachingEstimate(bool Contradiction, bool Approximate, IReadOnlyDictionary<int, double> Probabilities,
    IReadOnlyDictionary<int, (BigInteger Mine, BigInteger Total)> LayoutCounts, string Note);

/// <summary>Exact visible-state solver. The only input is the player's public view.</summary>
internal static class MinesweeperTeachingSolver
{
    private sealed record Constraint(int[] Vars, int Need);
    private sealed record Component(int[] Vars, BigInteger[] Ways, Dictionary<int, BigInteger[]> CellWays);
    private const int NodeBudget = 80_000, VariableBudget = 28;
    public static TeachingEstimate Estimate(MinePlayerView view, IReadOnlyCollection<int> targets,
        IReadOnlyDictionary<int, bool>? forced = null, IReadOnlySet<int>? excludedClues = null)
    {
        var unknown = view.Cells.Where(c => !c.Revealed && c.Marker != MineMarker.Flag).Select(c => c.Row * view.Columns + c.Column).ToHashSet();
        var remaining = view.Mines - view.Cells.Count(c => c.Marker == MineMarker.Flag);
        if (remaining < 0 || remaining > unknown.Count) return new(true, false, new Dictionary<int, double>(), new Dictionary<int, (BigInteger, BigInteger)>(), "旗帜与剩余雷数矛盾。");
        var constraints = new List<Constraint>();
        foreach (var clue in view.Cells.Where(c => c.Revealed && excludedClues?.Contains(c.Row * view.Columns + c.Column) != true))
        {
            var vars = new List<int>(); var flags = 0;
            for (var r = Math.Max(0, clue.Row - 1); r <= Math.Min(view.Rows - 1, clue.Row + 1); r++)
            for (var c = Math.Max(0, clue.Column - 1); c <= Math.Min(view.Columns - 1, clue.Column + 1); c++)
            {
                if (r == clue.Row && c == clue.Column) continue;
                var index = r * view.Columns + c; var cell = view.Cells[index];
                if (cell.Marker == MineMarker.Flag) flags++; else if (!cell.Revealed) vars.Add(index);
            }
            var need = clue.Value - flags;
            if (need < 0 || need > vars.Count) return new(true, false, new Dictionary<int, double>(), new Dictionary<int, (BigInteger, BigInteger)>(), "数字线索与旗帜不一致。");
            if (vars.Count > 0) constraints.Add(new(vars.ToArray(), need));
        }
        if (forced is not null)
        {
            foreach (var (index, mine) in forced)
            {
                if (!unknown.Contains(index)) return new(true, false, new Dictionary<int, double>(), new Dictionary<int, (BigInteger, BigInteger)>(), "假设目标不是未知格。");
                constraints.Add(new([index], mine ? 1 : 0));
            }
        }
        var frontier = constraints.SelectMany(c => c.Vars).Distinct().ToHashSet(); var incidence = new Dictionary<int, List<int>>();
        for (var i = 0; i < constraints.Count; i++) foreach (var v in constraints[i].Vars) { if (!incidence.TryGetValue(v, out var list)) incidence[v] = list = []; list.Add(i); }
        var groups = new List<int[]>(); var visited = new HashSet<int>();
        foreach (var seed in frontier) if (visited.Add(seed))
        {
            var group = new HashSet<int>(); var stack = new Stack<int>(); stack.Push(seed);
            while (stack.Count > 0) { var v = stack.Pop(); group.Add(v); foreach (var ci in incidence[v]) foreach (var linked in constraints[ci].Vars) if (visited.Add(linked)) stack.Push(linked); }
            groups.Add(group.ToArray());
        }
        var comps = new List<Component>(); var nodes = 0; var tooComplex = false;
        foreach (var vars in groups)
        {
            if (vars.Length > VariableBudget) { tooComplex = true; break; }
            var local = vars.Select((v, i) => (v, i)).ToDictionary(x => x.v, x => x.i);
            var rules = constraints.Where(c => c.Vars.Any(local.ContainsKey)).Select(c => (Vars: c.Vars.Select(v => local[v]).ToArray(), c.Need)).ToArray();
            var ways = Enumerable.Repeat(BigInteger.Zero, vars.Length + 1).ToArray();
            var perCell = vars.ToDictionary(v => v, _ => Enumerable.Repeat(BigInteger.Zero, vars.Length + 1).ToArray());
            var assigned = Enumerable.Repeat((sbyte)-1, vars.Length).ToArray();
            void Enumerate()
            {
                if (++nodes > NodeBudget) { tooComplex = true; return; }
                foreach (var rule in rules)
                {
                    var have = 0; var pending = new List<int>(); foreach (var i in rule.Vars) { if (assigned[i] == 1) have++; else if (assigned[i] < 0) pending.Add(i); }
                    if (have > rule.Need || have + pending.Count < rule.Need) return;
                    var required = have == rule.Need ? (sbyte)0 : have + pending.Count == rule.Need ? (sbyte)1 : (sbyte)-1;
                    if (required >= 0) foreach (var i in pending) assigned[i] = required;
                }
                var pick = -1; var degree = -1;
                for (var i = 0; i < assigned.Length; i++) if (assigned[i] < 0) { var d = rules.Count(r => r.Vars.Contains(i)); if (d > degree) { degree = d; pick = i; } }
                if (pick >= 0)
                {
                    var backup = (sbyte[])assigned.Clone(); assigned[pick] = 0; Enumerate(); Array.Copy(backup, assigned, assigned.Length);
                    assigned[pick] = 1; Enumerate(); Array.Copy(backup, assigned, assigned.Length); return;
                }
                var mines = assigned.Count(x => x == 1); ways[mines]++;
                for (var i = 0; i < vars.Length; i++) if (assigned[i] == 1) perCell[vars[i]][mines]++;
            }
            Enumerate(); if (tooComplex) break; comps.Add(new(vars, ways, perCell));
        }
        if (tooComplex)
        {
            var p = unknown.Count == 0 ? 0 : Math.Clamp((double)remaining / unknown.Count, 0, 1);
            return new(false, true, targets.Where(unknown.Contains).ToDictionary(i => i, _ => p), new Dictionary<int, (BigInteger, BigInteger)>(), $"≈ 整体参考：剩余 {remaining} 雷 ÷ {unknown.Count} 个未知格；未完整纳入附近线索。");
        }
        BigInteger[] Conv(BigInteger[] a, BigInteger[] b)
        {
            var z = Enumerable.Repeat(BigInteger.Zero, a.Length + b.Length - 1).ToArray();
            for (var i = 0; i < a.Length; i++) for (var j = 0; j < b.Length; j++) z[i + j] += a[i] * b[j]; return z;
        }
        BigInteger Choose(int n, int k)
        {
            if (k < 0 || k > n) return 0; k = Math.Min(k, n - k); var value = BigInteger.One;
            for (var i = 1; i <= k; i++) value = value * (n - k + i) / i; return value;
        }
        var prefix = new List<BigInteger[]> { new[] { BigInteger.One } }; foreach (var comp in comps) prefix.Add(Conv(prefix[^1], comp.Ways));
        var suffix = new BigInteger[comps.Count + 1][]; suffix[^1] = new[] { BigInteger.One }; for (var i = comps.Count - 1; i >= 0; i--) suffix[i] = Conv(comps[i].Ways, suffix[i + 1]);
        var free = unknown.Except(frontier).ToArray(); var denominator = BigInteger.Zero;
        for (var m = 0; m < prefix[^1].Length; m++) denominator += prefix[^1][m] * Choose(free.Length, remaining - m);
        if (denominator.IsZero) return new(true, false, new Dictionary<int, double>(), new Dictionary<int, (BigInteger, BigInteger)>(), "可见线索没有一致的棋盘布局。");
        var result = new Dictionary<int, double>(); var layoutCounts = new Dictionary<int, (BigInteger, BigInteger)>();
        foreach (var target in targets)
        {
            if (!unknown.Contains(target)) continue; BigInteger numerator = 0;
            var ci = comps.FindIndex(c => c.Vars.Contains(target));
            if (ci < 0)
            {
                for (var m = 0; m < prefix[^1].Length; m++) numerator += prefix[^1][m] * Choose(free.Length - 1, remaining - m - 1);
            }
            else
            {
                var other = Conv(prefix[ci], suffix[ci + 1]); var cellWays = comps[ci].CellWays[target];
                for (var m = 0; m < cellWays.Length; m++) for (var o = 0; o < other.Length; o++)
                    numerator += cellWays[m] * other[o] * Choose(free.Length, remaining - m - o);
            }
            result[target] = (double)numerator / (double)denominator; layoutCounts[target] = (numerator, denominator);
        }
        return new(false, false, result, layoutCounts, "精确计算：使用已揭开的数字约束，并按全局剩余雷数加权。");
    }
}
