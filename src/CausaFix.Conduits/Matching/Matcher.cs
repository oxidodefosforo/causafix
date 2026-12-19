using System;
using System.Collections.Generic;
using System.Linq;
using CausaFix.Conduits.Model;

namespace CausaFix.Conduits.Matching
{
    /// <summary>How the source grid maps onto the target grid: a rotation by quarter turns, optionally mirrored.</summary>
    public struct GridOrientation : IEquatable<GridOrientation>
    {
        public GridOrientation(int quarterTurns, bool mirror) { QuarterTurns = ((quarterTurns % 4) + 4) % 4; Mirror = mirror; }
        public readonly int QuarterTurns;
        public readonly bool Mirror;

        public static IEnumerable<GridOrientation> All()
        {
            foreach (bool m in new[] { false, true })
                for (int q = 0; q < 4; q++) yield return new GridOrientation(q, m);
        }

        public (double c, double r) Apply(double dc, double dr)
        {
            if (Mirror) dc = -dc;
            for (int i = 0; i < QuarterTurns; i++) { double t = dc; dc = -dr; dr = t; }
            return (dc, dr);
        }

        public GridOrientation Mirrored() => new GridOrientation(QuarterTurns, !Mirror);
        public GridOrientation Rotated() => new GridOrientation(QuarterTurns + 1, Mirror);
        public bool Equals(GridOrientation o) => o.QuarterTurns == QuarterTurns && o.Mirror == Mirror;
        public override bool Equals(object obj) => obj is GridOrientation g && Equals(g);
        public override int GetHashCode() => QuarterTurns * 2 + (Mirror ? 1 : 0);
        public override string ToString() => (Mirror ? "mirrored, " : "") + (QuarterTurns * 90) + "°";
    }

    public sealed class MatchResult
    {
        public List<ConduitPair> Pairs { get; } = new List<ConduitPair>();
        public List<ConduitEnd> UnmatchedSources { get; } = new List<ConduitEnd>();
        public List<ConduitEnd> UnmatchedTargets { get; } = new List<ConduitEnd>();
        public GridOrientation Orientation { get; set; }
        /// <summary>Another orientation fits equally well: the user should confirm (second pair, mirror or rotate).</summary>
        public bool Ambiguous { get; set; }
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>
    /// Predicts one-to-one pairs from the user's reference pair(s). Each end is used once. Fixed pairs (the seed and
    /// manual pairings) are never changed. The remaining ends are assigned by minimum total cost (Hungarian method)
    /// for every grid orientation; the orientation with the lowest cost wins, ties broken by the shortest total
    /// distance between paired ends. Cost = distance between the predicted and the actual target grid cell, plus
    /// penalties for a different diameter or type.
    /// </summary>
    public static class Matcher
    {
        public const double AmbiguousCost = 0.5;

        public static MatchResult Match(ClusterProfile source, ClusterProfile target, IList<ConduitPair> fixedPairs, GridOrientation? forced = null)
        {
            var res = new MatchResult();
            var fixedList = (fixedPairs ?? new List<ConduitPair>()).Where(p => p.Source != null && p.Target != null).ToList();
            var usedS = new HashSet<ConduitEnd>(fixedList.Select(p => p.Source));
            var usedT = new HashSet<ConduitEnd>(fixedList.Select(p => p.Target));
            var freeS = source.Points.Where(p => !usedS.Contains(p.End)).ToList();
            var freeT = target.Points.Where(p => !usedT.Contains(p.End)).ToList();

            foreach (var f in fixedList) res.Pairs.Add(new ConduitPair { Source = f.Source, Target = f.Target, State = PairState.Fixed });
            if (fixedList.Count == 0)
            {
                res.UnmatchedSources.AddRange(freeS.Select(p => p.End));
                res.UnmatchedTargets.AddRange(freeT.Select(p => p.End));
                res.Notes.Add("Choose a first pair (a source end and its target) to predict the rest.");
                return Number(res, source);
            }

            var anchors = fixedList.Select(f => (s: source.Of(f.Source), t: target.Of(f.Target))).Where(a => a.s != null && a.t != null).ToList();
            var orientations = forced.HasValue ? new[] { forced.Value } : GridOrientation.All().ToArray();
            var scored = new List<(GridOrientation o, double cost, double dist, int[] assign, double[] costs)>();
            foreach (var o in orientations)
            {
                // Fixed pairs must agree with the orientation (else it is penalised strongly).
                double anchorCost = 0;
                var a0 = anchors[0];
                foreach (var a in anchors.Skip(1))
                {
                    var (pc, pr) = o.Apply(a.s.Column - a0.s.Column, a.s.Row - a0.s.Row);
                    anchorCost += Dist(a0.t.Column + pc, a0.t.Row + pr, a.t.Column, a.t.Row) * 4;
                }
                var cost = new double[freeS.Count, freeT.Count];
                for (int i = 0; i < freeS.Count; i++)
                {
                    var (pc, pr) = o.Apply(freeS[i].Column - a0.s.Column, freeS[i].Row - a0.s.Row);
                    for (int j = 0; j < freeT.Count; j++)
                        cost[i, j] = Dist(a0.t.Column + pc, a0.t.Row + pr, freeT[j].Column, freeT[j].Row) + Penalty(freeS[i].End, freeT[j].End);
                }
                int[] assign = Hungarian(cost, freeS.Count, freeT.Count);
                double total = anchorCost, dist = 0;
                var costs = new double[freeS.Count];
                for (int i = 0; i < freeS.Count; i++)
                {
                    if (assign[i] < 0) continue;
                    costs[i] = cost[i, assign[i]];
                    total += costs[i];
                    dist += freeS[i].End.Origin.DistanceTo(freeT[assign[i]].End.Origin);
                }
                scored.Add((o, total, dist, assign, costs));
            }
            var ordered = scored.OrderBy(x => Math.Round(x.cost, 6)).ThenBy(x => x.dist).ToList();
            var best = ordered[0];
            res.Orientation = best.o;
            if (!forced.HasValue && ordered.Count > 1 && freeS.Count > 0)
            {
                var second = ordered[1];
                bool sameCost = Math.Abs(second.cost - best.cost) < 1e-6;
                bool sameAssign = second.assign.SequenceEqual(best.assign);
                if (sameCost && !sameAssign && Math.Abs(second.dist - best.dist) <= 0.01 * Math.Max(best.dist, 1e-6))
                {
                    res.Ambiguous = true;
                    res.Notes.Add("The layout is symmetric: more than one pairing fits. Confirm a second pair, or use Mirror / Rotate.");
                }
            }
            for (int i = 0; i < freeS.Count; i++)
            {
                int j = best.assign[i];
                if (j < 0) { res.UnmatchedSources.Add(freeS[i].End); continue; }
                var state = res.Ambiguous || best.costs[i] > AmbiguousCost ? PairState.Ambiguous : PairState.Proposed;
                res.Pairs.Add(new ConduitPair { Source = freeS[i].End, Target = freeT[j].End, State = state });
            }
            var taken = new HashSet<int>(best.assign.Where(j => j >= 0));
            for (int j = 0; j < freeT.Count; j++) if (!taken.Contains(j)) res.UnmatchedTargets.Add(freeT[j].End);
            if (res.UnmatchedSources.Count + res.UnmatchedTargets.Count > 0)
                res.Notes.Add(res.UnmatchedSources.Count + " source and " + res.UnmatchedTargets.Count + " target end(s) are unmatched (different counts or no fitting position).");
            return Number(res, source);
        }

        private static MatchResult Number(MatchResult r, ClusterProfile source)
        {
            // Pair numbers follow the source profile (top row first, then left to right) so they are stable and readable.
            var ordered = r.Pairs.OrderByDescending(p => source.Of(p.Source)?.Row ?? 0).ThenBy(p => source.Of(p.Source)?.Column ?? 0).ToList();
            r.Pairs.Clear();
            r.Pairs.AddRange(ordered);
            int n = 1;
            foreach (var p in r.Pairs) p.Number = n++;
            return r;
        }

        private static double Dist(double c1, double r1, double c2, double r2) => Math.Sqrt((c1 - c2) * (c1 - c2) + (r1 - r2) * (r1 - r2));

        public static double Penalty(ConduitEnd s, ConduitEnd t)
        {
            double p = 0;
            if (Math.Abs(s.Diameter - t.Diameter) > 1e-6) p += 2;
            if (s.TypeId != t.TypeId) p += 0.25;
            return p;
        }

        /// <summary>Minimum-cost assignment of rows to columns (rectangular; -1 = unassigned). O(n³).</summary>
        public static int[] Hungarian(double[,] cost, int rows, int cols)
        {
            var result = Enumerable.Repeat(-1, rows).ToArray();
            if (rows == 0 || cols == 0) return result;
            int n = Math.Max(rows, cols);
            const double Big = 1e6;
            var a = new double[n + 1, n + 1];
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= n; j++)
                    a[i, j] = i <= rows && j <= cols ? cost[i - 1, j - 1] : Big;
            var u = new double[n + 1]; var v = new double[n + 1];
            var p = new int[n + 1]; var way = new int[n + 1];
            for (int i = 1; i <= n; i++)
            {
                p[0] = i;
                int j0 = 0;
                var minv = Enumerable.Repeat(double.MaxValue, n + 1).ToArray();
                var used = new bool[n + 1];
                do
                {
                    used[j0] = true;
                    int i0 = p[j0], j1 = 0;
                    double delta = double.MaxValue;
                    for (int j = 1; j <= n; j++)
                    {
                        if (used[j]) continue;
                        double cur = a[i0, j] - u[i0] - v[j];
                        if (cur < minv[j]) { minv[j] = cur; way[j] = j0; }
                        if (minv[j] < delta) { delta = minv[j]; j1 = j; }
                    }
                    for (int j = 0; j <= n; j++)
                    {
                        if (used[j]) { u[p[j]] += delta; v[j] -= delta; }
                        else minv[j] -= delta;
                    }
                    j0 = j1;
                } while (p[j0] != 0);
                do { int j1 = way[j0]; p[j0] = p[j1]; j0 = j1; } while (j0 != 0);
            }
            for (int j = 1; j <= n; j++)
                if (p[j] >= 1 && p[j] <= rows && j <= cols) result[p[j] - 1] = j - 1;
            return result;
        }
    }
}
