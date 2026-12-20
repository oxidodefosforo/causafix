using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Conduits.Execution;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Matching;
using CausaFix.Conduits.Model;
using CausaFix.Conduits.Routing;
using CausaFix.Conduits.ViewModels;

namespace CausaFix.Core.Tests
{
    /// <summary>Builders of conduit ends for the scenarios (lengths in feet).</summary>
    public static class Racks
    {
        public const double Mm = 1 / 304.8;
        private static long _id = 5000;

        public static ConduitEnd End(Vec3 origin, Vec3 dir, double length = 10, double dia = 50 * Mm, long typeId = 1)
        {
            dir = dir.Normalized();
            return new ConduitEnd
            {
                ElementId = _id++, EndIndex = 1, Origin = origin, Direction = dir, FarEnd = origin - dir * length,
                Diameter = dia, OuterDiameter = dia * 1.15, TypeId = typeId, TypeName = "EMT", LevelId = 1
            };
        }

        /// <summary>A rack of rows × cols ends at <paramref name="origin"/>, travelling along <paramref name="dir"/>; spacing across and up.</summary>
        public static List<ConduitEnd> Rack(Vec3 origin, Vec3 dir, int rows, int cols, double spacing, double rotateDeg = 0, double length = 10)
        {
            dir = dir.Normalized();
            Vec3 up = Math.Abs(dir.Z) < 0.95 ? Vec3.UnitZ.Reject(dir).Normalized() : Vec3.UnitY.Reject(dir).Normalized();
            Vec3 right = dir.Cross(up).Normalized();
            var list = new List<ConduitEnd>();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    list.Add(End(origin + right * (c * spacing) + up * (r * spacing), dir, length));
            if (rotateDeg != 0) foreach (var e in list) { }
            return list;
        }

        /// <summary>Target ends facing back toward the source (Direction = −travel).</summary>
        public static List<ConduitEnd> FacingRack(Vec3 origin, Vec3 travel, int rows, int cols, double spacing, double length = 10)
        {
            var travelRack = Rack(origin, travel, rows, cols, spacing, 0, length);
            foreach (var e in travelRack) { e.Direction = -travel.Normalized(); e.FarEnd = e.Origin + travel.Normalized() * length; }
            return travelRack;
        }

        public static Vec3 RotZ(Vec3 v, double deg) => Vec3.Rotate(v, Vec3.UnitZ, deg * Math.PI / 180);
    }

    public static class ConduitMatchingTests
    {
        private static MatchResult Seeded(List<ConduitEnd> s, List<ConduitEnd> t, int si, int ti, GridOrientation? forced = null, params (int, int)[] more)
        {
            var sp = ClusterProfile.Build(s, false);
            var tp = ClusterProfile.Build(t, true);
            var fixedPairs = new List<ConduitPair> { new ConduitPair { Source = s[si], Target = t[ti], State = PairState.Fixed } };
            foreach (var (a, b) in more) fixedPairs.Add(new ConduitPair { Source = s[a], Target = t[b], State = PairState.Fixed });
            return Matcher.Match(sp, tp, fixedPairs, forced);
        }

        private static int TargetIndexOf(MatchResult m, List<ConduitEnd> s, List<ConduitEnd> t, int si) => t.IndexOf(m.Pairs.First(p => ReferenceEquals(p.Source, s[si])).Target);

        [Test]
        public static void HungarianFindsTheMinimumAssignment()
        {
            var c = new double[,] { { 4, 1, 3 }, { 2, 0, 5 }, { 3, 2, 2 } };
            var a = Matcher.Hungarian(c, 3, 3);
            Assert.Equal(1 + 2 + 2, a.Select((j, i) => c[i, j]).Sum(), "optimal cost 5");
            var rect = Matcher.Hungarian(new double[,] { { 1, 9 }, { 9, 1 }, { 5, 5 } }, 3, 2);
            Assert.Equal(1, rect.Count(x => x < 0), "one row left unassigned");
            Assert.True(rect.Where(x => x >= 0).Distinct().Count() == 2, "each column used once");
        }

        [Test]
        public static void TwoTierRackMatchesByLayoutNotByIdOrSelectionOrder()
        {
            var s = Racks.Rack(new Vec3(0, 0, 10), Vec3.UnitX, 2, 3, 0.5);
            var t = Racks.FacingRack(new Vec3(12, 3, 11.5), Vec3.UnitX, 2, 3, 0.5);
            var shuffled = t.OrderBy(e => e.ElementId % 7).ThenByDescending(e => e.ElementId).ToList();   // selection order is irrelevant
            var m = Seeded(s, shuffled, 0, shuffled.IndexOf(t[0]));
            Assert.Equal(6, m.Pairs.Count);
            for (int i = 0; i < 6; i++) Assert.True(ReferenceEquals(m.Pairs.First(p => ReferenceEquals(p.Source, s[i])).Target, t[i]), "lane " + i);
            Assert.False(m.Ambiguous);
            Assert.True(m.Pairs.All(p => p.State != PairState.Ambiguous));
            Assert.Equal(m.Pairs.Select(p => p.Target).Distinct().Count(), 6, "each end used once");
        }

        [Test]
        public static void RotatedThirtyPairBankMatches()
        {
            Vec3 dir = Racks.RotZ(Vec3.UnitX, 30);
            var s = Racks.Rack(new Vec3(5, 5, -3), dir, 5, 6, 0.6);
            var t = Racks.FacingRack(new Vec3(5, 5, -3) + dir * 25 + Racks.RotZ(Vec3.UnitY, 30) * 2 + Vec3.UnitZ * -1, dir, 5, 6, 0.6);
            var m = Seeded(s, t, 7, 7);
            Assert.Equal(30, m.Pairs.Count);
            for (int i = 0; i < 30; i++) Assert.Equal(i, TargetIndexOf(m, s, t, i), "lane " + i);
            var sp = ClusterProfile.Build(s, false);
            Assert.Equal(5, sp.Rows); Assert.Equal(6, sp.Columns);
        }

        [Test]
        public static void ReversedOrderAndManualOverridesAreKept()
        {
            var s = Racks.Rack(Vec3.Zero, Vec3.UnitX, 1, 4, 0.5);
            var t = Racks.FacingRack(new Vec3(10, 0, 0), Vec3.UnitX, 1, 4, 0.5);
            var m = Seeded(s, t, 0, 3);                         // the user says the first source goes to the last target
            Assert.Equal(3, TargetIndexOf(m, s, t, 0));
            Assert.Equal(0, TargetIndexOf(m, s, t, 3), "reversed order predicted");
            var m2 = Seeded(s, t, 0, 3, null, (1, 1));          // and a manual pair that contradicts the pattern
            Assert.Equal(1, TargetIndexOf(m2, s, t, 1), "manual pair kept");
            Assert.Equal(3, TargetIndexOf(m2, s, t, 0), "seed kept");
            Assert.Equal(4, m2.Pairs.Select(p => p.Target).Distinct().Count(), "each end once");
            Assert.Equal(2, m2.Pairs.Count(p => p.State == PairState.Fixed));
        }

        [Test]
        public static void UnequalCountsLeaveUnmatchedEndsVisible()
        {
            var s = Racks.Rack(Vec3.Zero, Vec3.UnitX, 1, 5, 0.5);
            var t = Racks.FacingRack(new Vec3(10, 0, 0), Vec3.UnitX, 1, 4, 0.5);
            var m = Seeded(s, t, 0, 0);
            Assert.Equal(4, m.Pairs.Count);
            Assert.Equal(1, m.UnmatchedSources.Count);
            Assert.True(ReferenceEquals(m.UnmatchedSources[0], s[4]), "the extra end at the far side stays unmatched");
            Assert.True(m.Notes.Any(n => n.Contains("unmatched")));
        }

        [Test]
        public static void IrregularLayoutIsFlaggedAmbiguous()
        {
            var s = Racks.Rack(Vec3.Zero, Vec3.UnitX, 1, 4, 0.5);
            var t = Racks.FacingRack(new Vec3(10, 0, 0), Vec3.UnitX, 1, 3, 0.5);
            t.Add(Racks.End(new Vec3(10, 0.5, 2), -Vec3.UnitX));   // a fourth target far above the row
            var m = Seeded(s, t, 0, 0);
            Assert.True(m.Pairs.Any(p => p.State == PairState.Ambiguous), "the odd one is not silently trusted");
        }

        [Test]
        public static void ProfileUsesTheRunFrameAndFindsTiltedRows()
        {
            var s = Racks.Rack(Vec3.Zero, Racks.RotZ(Vec3.UnitX, 45), 3, 4, 0.4);
            var p = ClusterProfile.Build(s, false);
            Assert.Equal(3, p.Rows); Assert.Equal(4, p.Columns);
            Assert.Near(0, Vec3.Angle(p.Forward, Racks.RotZ(Vec3.UnitX, 45)), 1e-9);
            // A single row tilted 20° in its cross-section is still one row.
            var tilted = new List<ConduitEnd>();
            for (int i = 0; i < 5; i++) tilted.Add(Racks.End(new Vec3(0, i * 0.5 * Math.Cos(20 * Math.PI / 180), i * 0.5 * Math.Sin(20 * Math.PI / 180)), Vec3.UnitX));
            var tp = ClusterProfile.Build(tilted, false);
            Assert.Equal(1, Math.Min(tp.Rows, tp.Columns), "tilted row recognised");
        }
    }

    public static class ConduitRoutingTests
    {
        private const double Mm = Racks.Mm;

        private static List<ConduitPair> Pairs(List<ConduitEnd> s, List<ConduitEnd> t) => s.Select((e, i) => new ConduitPair { Number = i + 1, Source = e, Target = t[i] }).ToList();

        private static void PlanAll(List<ConduitPair> pairs, RouteSettings st)
        {
            var sp = ClusterProfile.Build(pairs.Select(p => p.Source).ToList(), false);
            RoutePlanner.PlanAll(pairs, st, sp.Forward, sp.Centroid);
        }

        private static void OnLine(Vec3 p, ConduitEnd e) => Assert.Near(0, (p - e.Origin).Reject(e.Direction).Length, 1e-6, "point on the run of " + e.ElementId);

        [Test]
        public static void SingleParallelPairOffset()
        {
            var s = Racks.End(new Vec3(0, 0, 0), Vec3.UnitX);
            var t = Racks.End(new Vec3(10, 0, 2), -Vec3.UnitX);
            var pairs = new List<ConduitPair> { new ConduitPair { Number = 1, Source = s, Target = t } };
            PlanAll(pairs, new RouteSettings { Mode = RouteMode.Offset, AngleDeg = 45 });
            var p = pairs[0];
            Assert.Equal(RouteStatus.Valid, p.Status, p.Message);
            Assert.Equal(2, p.Path.Pis.Count);
            Assert.True(p.Path.BendDeg.All(d => Math.Abs(d - 45) < 1e-9));
            OnLine(p.Path.Pis[0], s); OnLine(p.Path.Pis[1], t);
            Assert.Near(45, Vec3.Angle(Vec3.UnitX, p.Path.Pis[1] - p.Path.Pis[0]) * 180 / Math.PI, 1e-9, "true 45° leg");
            Assert.Contains("up", p.Message);
        }

        [Test]
        public static void TwoTierRackRollingOffsetKeepsSpacing()
        {
            var s = Racks.Rack(new Vec3(0, 0, 10), Vec3.UnitX, 2, 3, 0.5);
            var t = Racks.FacingRack(new Vec3(14, 2, 11.5), Vec3.UnitX, 2, 3, 0.5);
            var pairs = Pairs(s, t);
            PlanAll(pairs, new RouteSettings { Mode = RouteMode.Offset, AngleDeg = 30 });
            Assert.True(pairs.All(p => p.Status == RouteStatus.Valid), string.Join(" | ", pairs.Select(p => p.Message)));
            // Same offset for every lane: the bend points form the same rack, translated.
            for (int i = 1; i < 6; i++)
            {
                Assert.Near((s[i].Origin - s[0].Origin).Length, (pairs[i].Path.Pis[0] - pairs[0].Path.Pis[0]).Length, 1e-9, "spacing kept at bend 1");
                Assert.Near((s[i].Origin - s[0].Origin).Length, (pairs[i].Path.Pis[1] - pairs[0].Path.Pis[1]).Length, 1e-9, "spacing kept at bend 2");
            }
            Assert.Contains("rolling", pairs[0].Message);
        }

        [Test]
        public static void ThirtyPairRotatedBankRoutesWithoutCollisions()
        {
            Vec3 dir = Racks.RotZ(Vec3.UnitX, 30);
            var s = Racks.Rack(new Vec3(0, 0, -3), dir, 5, 6, 0.6);
            var t = Racks.FacingRack(new Vec3(0, 0, -3) + dir * 30 + Racks.RotZ(Vec3.UnitY, 30) * 3, dir, 5, 6, 0.6);
            var pairs = Pairs(s, t);
            PlanAll(pairs, new RouteSettings { Mode = RouteMode.Offset, AngleDeg = 22.5 });
            Assert.Equal(30, pairs.Count(p => p.Status == RouteStatus.Valid), string.Join(" | ", pairs.Where(p => p.Status != RouteStatus.Valid).Select(p => p.Message)));
        }

        [Test]
        public static void CrossedMappingIsBlockedNotSilentlyFixed()
        {
            var s = Racks.Rack(Vec3.Zero, Vec3.UnitX, 1, 2, 1.0);
            var t = Racks.FacingRack(new Vec3(10, 0, 0), Vec3.UnitX, 1, 2, 1.0);
            var pairs = new List<ConduitPair> { new ConduitPair { Number = 1, Source = s[0], Target = t[1] }, new ConduitPair { Number = 2, Source = s[1], Target = t[0] } };
            PlanAll(pairs, new RouteSettings { Mode = RouteMode.Offset, AngleDeg = 45 });
            Assert.True(pairs.All(p => p.Status == RouteStatus.Blocked), "crossing routes collide");
            Assert.Contains("Collision with pair #2", pairs[0].Message);
            Assert.True(ReferenceEquals(pairs[0].Target, t[1]), "the mapping is not changed");
        }

        [Test]
        public static void KickNinetyRackToPanelStubsWithSwappableSide()
        {
            var s = Racks.Rack(new Vec3(0, 0, 3), Vec3.UnitX, 1, 4, 0.5);
            var t = new List<ConduitEnd>();
            for (int i = 0; i < 4; i++) t.Add(Racks.End(new Vec3(10, -i * 0.5 - 1.0, 0.5), Vec3.UnitZ, 1));   // stubs up out of a panel, 1 ft out of the rack's plane
            var st = new RouteSettings { Mode = RouteMode.Kick90, AngleDeg = 30, BendRadiusFactor = 4 };
            var pairs = Pairs(s, t);
            PlanAll(pairs, st);
            Assert.True(pairs.All(p => p.Status == RouteStatus.Valid), string.Join(" | ", pairs.Select(p => p.Message)));
            var path = pairs[0].Path;
            Assert.Near(30, path.BendDeg[0], 1e-6, "kick at the source");
            Assert.Near(90, path.BendDeg[1], 1e-6, "90 at the target");
            OnLine(path.Pis[0], s[0]); OnLine(path.Pis[1], t[0]);

            st.KickSide = KickSide.NinetyAtSource;
            var swapped = Pairs(s, t);
            PlanAll(swapped, st);
            Assert.True(swapped.All(p => p.Status == RouteStatus.Valid), string.Join(" | ", swapped.Select(p => p.Message)));
            Assert.Near(90, swapped[0].Path.BendDeg[0], 1e-6, "90 at the source after the swap");
            Assert.Near(30, swapped[0].Path.BendDeg[1], 1e-6);

            // Coplanar stubs: a single normal 90.
            var t2 = Enumerable.Range(0, 4).Select(i => Racks.End(new Vec3(10, -i * 0.5, 0.5), Vec3.UnitZ, 1)).ToList();
            var cop = Pairs(s, t2);
            PlanAll(cop, st);
            Assert.Equal(1, cop[0].Path.Pis.Count);
            Assert.Near(90, cop[0].Path.BendDeg[0], 1e-6);
        }

        [Test]
        public static void ThreePointSaddleUsesCenterAngleAndRoll()
        {
            var s = Racks.Rack(Vec3.Zero, Vec3.UnitX, 1, 3, 0.4);
            var t = Racks.FacingRack(new Vec3(12, 0, 0), Vec3.UnitX, 1, 3, 0.4);
            var st = new RouteSettings { Mode = RouteMode.Saddle3, AngleDeg = 45, SaddleDepth = 0.5, BendRadiusFactor = 4 };
            var pairs = Pairs(s, t);
            PlanAll(pairs, st);
            Assert.True(pairs.All(p => p.Status == RouteStatus.Valid), string.Join(" | ", pairs.Select(p => p.Message)));
            var path = pairs[0].Path;
            Assert.Equal(3, path.Pis.Count);
            Assert.Near(22.5, path.BendDeg[0], 1e-9); Assert.Near(45, path.BendDeg[1], 1e-9); Assert.Near(22.5, path.BendDeg[2], 1e-9);
            Assert.Near(0.5, path.Pis[1].Z, 1e-9, "rise up (roll 0°)");
            Assert.Near(6, path.Pis[1].X, 1e-9, "center in the middle of the gap");

            st.RollDeg = 90;   // to the right when looking along +X → −Y
            var right = Pairs(s, t);
            PlanAll(right, st);
            Assert.Near(-0.5, right[0].Path.Pis[1].Y - s[0].Origin.Y, 1e-9, "lateral roll to the right");
            Assert.Near(0, right[0].Path.Pis[1].Z, 1e-9);
            Assert.True(right.All(p => p.Status == RouteStatus.Valid), "side-by-side lanes rolled the same way stay parallel: " + string.Join(" | ", right.Select(p => p.Message)));
        }

        [Test]
        public static void FourPointSaddleHasFourBendsAndARaisedSpan()
        {
            var s = Racks.Rack(Vec3.Zero, Vec3.UnitX, 1, 2, 0.4);
            var t = Racks.FacingRack(new Vec3(16, 0, 0), Vec3.UnitX, 1, 2, 0.4);
            foreach (double width in new[] { 2.0, 4.0 })
            {
                var st = new RouteSettings { Mode = RouteMode.Saddle4, AngleDeg = 30, SaddleDepth = 0.75, SaddleWidth = width, BendRadiusFactor = 4, RollDeg = 180 };
                var pairs = Pairs(s, t);
                PlanAll(pairs, st);
                Assert.True(pairs.All(p => p.Status == RouteStatus.Valid), string.Join(" | ", pairs.Select(p => p.Message)));
                var path = pairs[0].Path;
                Assert.Equal(4, path.Pis.Count, "a true four-bend saddle, not an offset");
                Assert.True(path.BendDeg.All(d => Math.Abs(d - 30) < 1e-9));
                Assert.Near(width, path.Pis[1].DistanceTo(path.Pis[2]), 1e-9, "top span = width");
                Assert.Near(-0.75, path.Pis[1].Z, 1e-9, "roll 180° = down");
            }
        }

        [Test]
        public static void ImpossibleRoutesAreBlockedWithTheReason()
        {
            // Not enough run length for a shallow offset.
            var s = Racks.End(Vec3.Zero, Vec3.UnitX);
            var t = Racks.End(new Vec3(1, 0, 2), -Vec3.UnitX);
            var p = new List<ConduitPair> { new ConduitPair { Number = 1, Source = s, Target = t } };
            PlanAll(p, new RouteSettings { Mode = RouteMode.Offset, AngleDeg = 15 });
            Assert.Equal(RouteStatus.Blocked, p[0].Status);
            Assert.Contains("Not enough run length", p[0].Message);

            // Bends too close for the radius.
            var t2 = Racks.End(new Vec3(3, 0, 0.3), -Vec3.UnitX);
            var p2 = new List<ConduitPair> { new ConduitPair { Number = 1, Source = Racks.End(Vec3.Zero, Vec3.UnitX), Target = t2 } };
            PlanAll(p2, new RouteSettings { Mode = RouteMode.Offset, AngleDeg = 45, BendRadiusFactor = 20 });
            Assert.Equal(RouteStatus.Blocked, p2[0].Status);
            Assert.Contains("Not enough", p2[0].Message);

            // Different diameters: no transition.
            var big = Racks.End(new Vec3(10, 0, 2), -Vec3.UnitX, 10, 75 * Mm);
            var p3 = new List<ConduitPair> { new ConduitPair { Number = 1, Source = Racks.End(Vec3.Zero, Vec3.UnitX), Target = big } };
            PlanAll(p3, new RouteSettings());
            Assert.Contains("transition", p3[0].Message);

            // Type with fittings but no elbow family; locked (pinned) segment.
            var noElbow = Racks.End(Vec3.Zero, Vec3.UnitX); noElbow.HasElbow = false;
            var p4 = new List<ConduitPair> { new ConduitPair { Number = 1, Source = noElbow, Target = Racks.End(new Vec3(10, 0, 2), -Vec3.UnitX) } };
            PlanAll(p4, new RouteSettings());
            Assert.Contains("no elbow family", p4[0].Message);
            var pinned = Racks.End(Vec3.Zero, Vec3.UnitX); pinned.Blocker = "pinned";
            var p5 = new List<ConduitPair> { new ConduitPair { Number = 1, Source = pinned, Target = Racks.End(new Vec3(10, 0, 2), -Vec3.UnitX) } };
            PlanAll(p5, new RouteSettings());
            Assert.Contains("pinned", p5[0].Message);

            // A type without fittings does not need an elbow family.
            var bare = Racks.End(Vec3.Zero, Vec3.UnitX); bare.TypeWithFittings = false; bare.HasElbow = false;
            var p6 = new List<ConduitPair> { new ConduitPair { Number = 1, Source = bare, Target = Racks.End(new Vec3(10, 0, 2), -Vec3.UnitX) } };
            PlanAll(p6, new RouteSettings());
            Assert.Equal(RouteStatus.Valid, p6[0].Status, p6[0].Message);

            // Trimming past the far end of a short source conduit.
            var shortSrc = Racks.End(new Vec3(5, 0, 0), Vec3.UnitX, 0.2);
            var p7 = new List<ConduitPair> { new ConduitPair { Number = 1, Source = shortSrc, Target = Racks.End(new Vec3(5.4, 0, 0.3), -Vec3.UnitX, 0.2) } };
            PlanAll(p7, new RouteSettings { AngleDeg = 60 });
            Assert.Equal(RouteStatus.Blocked, p7[0].Status);
        }

        [Test]
        public static void AnglePresetsAreValidatedPerMode()
        {
            Assert.False(RouteSettings.AngleValidFor(RouteMode.Offset, 90), "90° is not an offset");
            Assert.True(RouteSettings.AngleValidFor(RouteMode.Kick90, 90));
            Assert.True(RouteSettings.AngleValidFor(RouteMode.Saddle3, 60));
            Assert.False(RouteSettings.AngleValidFor(RouteMode.Saddle4, 90));
            Assert.True(RouteSettings.AngleValidFor(RouteMode.Offset, 7.5));
            Assert.False(RouteSettings.AngleValidFor(RouteMode.Offset, 0));
            var pairs = new List<ConduitPair> { new ConduitPair { Number = 1, Source = Racks.End(Vec3.Zero, Vec3.UnitX), Target = Racks.End(new Vec3(10, 0, 2), -Vec3.UnitX) } };
            PlanAll(pairs, new RouteSettings { Mode = RouteMode.Offset, AngleDeg = 90 });
            Assert.Contains("below 90", pairs[0].Message);
        }

        [Test]
        public static void LengthInputAcceptsMetricAndFeetInches()
        {
            bool P(string s, ProjectLengthUnit u, double expectFt) => LengthText.TryParse(s, u, out double v, out _) && Math.Abs(v - expectFt) < 1e-9;
            Assert.True(P("450", ProjectLengthUnit.Millimeters, 450 * Mm), "bare number in project mm");
            Assert.True(P("450 mm", ProjectLengthUnit.FeetInches, 450 * Mm), "explicit mm in an imperial project");
            Assert.True(P("0.45m", ProjectLengthUnit.Millimeters, 450 * Mm));
            Assert.True(P("45 cm", ProjectLengthUnit.Millimeters, 450 * Mm));
            Assert.True(P("1'-6\"", ProjectLengthUnit.Millimeters, 1.5), "feet-inches in a metric project");
            Assert.True(P("1' 6 1/2\"", ProjectLengthUnit.Millimeters, 1 + 6.5 / 12));
            Assert.True(P("18\"", ProjectLengthUnit.Millimeters, 1.5));
            Assert.True(P("18", ProjectLengthUnit.Inches, 1.5));
            Assert.True(P("2", ProjectLengthUnit.FeetInches, 2));
            Assert.True(P("1,5 m", ProjectLengthUnit.Millimeters, 1500 * Mm), "decimal comma");
            Assert.False(LengthText.TryParse("abc", ProjectLengthUnit.Millimeters, out _, out string err));
            Assert.True(err.Length > 0);
            Assert.False(LengthText.TryParse("1'-x\"", ProjectLengthUnit.Millimeters, out _, out _));
            Assert.Equal("1'-6\"", LengthText.Format(1.5, ProjectLengthUnit.FeetInches));
            Assert.Equal("450 mm", LengthText.Format(450 * Mm, ProjectLengthUnit.Millimeters));
        }

        [Test]
        public static void PreviewMeshesAreBuiltForRoutes()
        {
            var m = TubeMesh.Tube(new[] { Vec3.Zero, new Vec3(1, 0, 0), new Vec3(1, 1, 0) }, 0.1, 8);
            Assert.Equal(3 * 8, m.Positions.Count);
            Assert.Equal(2 * 8 * 2, m.Triangles);
            Assert.True(m.Positions.All(p => p.IsFinite));
            Assert.Equal(8, TubeMesh.Marker(Vec3.Zero, 1).Triangles);
        }

        [Test]
        public static void SegmentDistanceIsExact()
        {
            Assert.Near(1, Segments.Distance(Vec3.Zero, Vec3.UnitX, new Vec3(0.5, 1, 0), new Vec3(0.5, 2, 0)), 1e-12);
            Assert.Near(0, Segments.Distance(new Vec3(-1, 0, 0), Vec3.UnitX, new Vec3(0, -1, 0), Vec3.UnitY), 1e-12);
            Assert.Near(Math.Sqrt(2), Segments.Distance(Vec3.Zero, Vec3.Zero, Vec3.UnitX + Vec3.UnitY, Vec3.UnitX * 2 + Vec3.UnitY * 2), 1e-12);
        }
    }

    // ---------------------------------------------------------------------- window flow

    public sealed class FakeConduitGateway : IConduitGateway
    {
        public List<ConduitEnd> Sources = new List<ConduitEnd>(), Targets = new List<ConduitEnd>();
        public List<string> Calls = new List<string>();
        public ApplyRequest LastRequest;
        public bool FailApply;
        public event EventHandler<ModelChangedEventArgs> ModelChanged;
        public HashSet<long> Watched = new HashSet<long>();
        private long _next = 90000;

        public Task<ConduitContext> GetContext() => Task.FromResult(new ConduitContext { HasDocument = true, DocumentTitle = "Plant", DocumentKey = "k", LengthUnit = ProjectLengthUnit.Millimeters, ActiveViewName = "3D" });

        public Task<PickResult> Pick(bool source, bool useSelection)
        {
            Calls.Add("Pick " + (source ? "source" : "target"));
            var r = new PickResult();
            foreach (var e in source ? Sources : Targets) { var c = new ConduitCandidate { ElementId = e.ElementId }; c.OpenEnds.Add(e); r.Conduits.Add(c); }
            return Task.FromResult(r);
        }

        public Task<PickResult> Reread(IList<long> ids)
        {
            Calls.Add("Reread");
            var r = new PickResult();
            foreach (var e in Sources.Concat(Targets).Where(e => ids.Contains(e.ElementId))) { var c = new ConduitCandidate { ElementId = e.ElementId }; c.OpenEnds.Add(e); r.Conduits.Add(c); }
            return Task.FromResult(r);
        }

        public Task Highlight(IList<long> ids) { Calls.Add("Highlight " + string.Join(",", ids)); return Task.CompletedTask; }

        public Task<ApplyResult> Apply(ApplyRequest request)
        {
            Calls.Add("Apply " + request.Routes.Count + (request.Replace != null ? " replacing " + request.Replace.CreatedIds.Count : ""));
            LastRequest = request;
            var res = new ApplyResult();
            if (FailApply)
            {
                foreach (var r in request.Routes) res.Routes.Add(new RouteOutcome { Number = r.Number, Error = "Simulated: the elbow could not be placed." });
                res.Messages.Add("Rolled back.");
                return Task.FromResult(res);
            }
            res.Committed = true;
            res.Record = new ApplyRecord { DocumentKey = "k", AppliedUtc = DateTime.UtcNow };
            foreach (var r in request.Routes)
            {
                var o = new RouteOutcome { Number = r.Number, Created = true, Conduits = Math.Max(0, r.Pis.Count - 1), Elbows = r.Pis.Count };
                for (int i = 0; i < o.Conduits + o.Elbows; i++) o.CreatedIds.Add(_next++);
                o.ModifiedIds.Add(r.SourceId); o.ModifiedIds.Add(r.TargetId);
                res.Record.CreatedIds.AddRange(o.CreatedIds);
                res.Routes.Add(o);
            }
            return Task.FromResult(res);
        }

        public Task<ApplyResult> Revert(ApplyRecord record) { Calls.Add("Revert " + record.CreatedIds.Count); return Task.FromResult(new ApplyResult { Committed = true }); }
        public void Watch(IEnumerable<long> ids) { Watched = new HashSet<long>(ids); }
        public void Change(long id) { var e = new ModelChangedEventArgs(); e.Changed.Add(id); ModelChanged?.Invoke(this, e); }
        public int Subscribers => ModelChanged?.GetInvocationList().Length ?? 0;
    }

    public sealed class FakeConduitDialogs : IConduitDialogs
    {
        public Queue<bool> Answers = new Queue<bool>();
        public List<string> Log = new List<string>();
        public bool Confirm(string title, string message) { Log.Add("confirm " + title); return Answers.Count == 0 || Answers.Dequeue(); }
        public void Info(string title, string message) => Log.Add("info " + message);
        public void Error(string title, string message) => Log.Add("error " + message);
        public bool Review(string title, string intro, IList<string> lines, string okText) { Log.Add("review " + title + ": " + intro + " | " + string.Join(" / ", lines)); return Answers.Count == 0 || Answers.Dequeue(); }
    }

    public static class ConduitFlowTests
    {
        private static void Run(Task t) => t.GetAwaiter().GetResult();

        private static (ConduitLoomViewModel vm, FakeConduitGateway gw, FakeConduitDialogs dlg) Setup(int cols, RouteMode mode = RouteMode.Offset)
        {
            var gw = new FakeConduitGateway
            {
                Sources = Racks.Rack(new Vec3(0, 0, 3), Vec3.UnitX, 2, cols, 0.5),
                Targets = Racks.FacingRack(new Vec3(14, 1, 4), Vec3.UnitX, 2, cols, 0.5)
            };
            var dlg = new FakeConduitDialogs();
            var vm = new ConduitLoomViewModel(gw, dlg, mode);
            Run(vm.InitializeAsync());
            Run(vm.PickSourcesCommand.ExecuteAsync());
            Run(vm.PickTargetsCommand.ExecuteAsync());
            return (vm, gw, dlg);
        }

        [Test]
        public static void SeedByClickingPreviewApplyAndRevise()
        {
            var (vm, gw, dlg) = Setup(3);
            Assert.Equal(12, vm.Markers.Count, "every end is drawn in the profile");
            Assert.True(vm.Markers.All(m => m.Unmatched && m.Label == "?"), "nothing paired before the seed");
            Assert.False(vm.ApplyCommand.CanExecute(null));

            vm.ClickEnd(gw.Sources[0], true);
            Assert.True(vm.Markers.Single(m => ReferenceEquals(m.End, gw.Sources[0])).Pending);
            vm.ClickEnd(gw.Targets[0], false);
            Assert.Equal(6, vm.MatchedCount);
            Assert.Equal(6, vm.Lines.Count, "pairing lines drawn");
            Assert.Contains("planned", vm.SummaryText);
            Assert.Equal(6, vm.ValidCount, vm.SummaryText + " " + string.Join(" | ", vm.Rows.Select(r => r.Message)));
            Assert.True(vm.Preview.Count(p => p.Kind == PreviewKind.Route || p.Kind == PreviewKind.SelectedRoute) == 6, "six planned routes in the 3D preview");

            vm.SelectedRow = vm.Rows[2];
            Assert.True(vm.Preview.Any(p => p.Kind == PreviewKind.SelectedRoute && p.PairNumber == vm.Rows[2].Number), "selection highlights the route");
            Assert.True(gw.Calls.Any(c => c.StartsWith("Highlight", StringComparison.Ordinal)), "and the conduits in Revit");
            Assert.True(vm.Lines.Single(l => l.Number == vm.Rows[2].Number).Selected);

            Run(vm.ApplyCommand.ExecuteAsync());
            Assert.Equal("Apply 6", gw.Calls.Last());
            Assert.True(vm.LastRecord != null && vm.LastRecord.CreatedIds.Count > 0);
            Assert.False(vm.ApplyCommand.CanExecute(null), "no second Apply stacked on top of the first");
            Assert.True(vm.ReviseCommand.CanExecute(null), "Revise replaces it");
            vm.AngleText = "30";
            Run(vm.ReviseCommand.ExecuteAsync());
            Assert.True(gw.Calls.Last().StartsWith("Apply 6 replacing", StringComparison.Ordinal), "Revise replaces the previous attempt in the same request");
            Run(vm.RevertLastCommand.ExecuteAsync());
            Assert.True(gw.Calls.Last().StartsWith("Revert", StringComparison.Ordinal));
            Assert.True(vm.ApplyCommand.CanExecute(null), "after removing the attempt the pairs can be applied again");
        }

        [Test]
        public static void AllOrNothingRefusesBlockedPairsAndValidOnlyListsThem()
        {
            var (vm, gw, dlg) = Setup(3);
            gw.Targets[5].Diameter = 75 * Racks.Mm;          // one pair needs a transition
            vm.ClickEnd(gw.Sources[0], true); vm.ClickEnd(gw.Targets[0], false);
            Assert.Equal(1, vm.BlockedCount, string.Join(" | ", vm.Rows.Select(r => r.Message)));
            Run(vm.ApplyCommand.ExecuteAsync());
            Assert.False(gw.Calls.Any(c => c.StartsWith("Apply", StringComparison.Ordinal)), "all-or-nothing: nothing sent");
            Assert.True(dlg.Log.Any(l => l.Contains("transition")), "the blocked pair is named");
            vm.ValidPairsOnly = true;
            Run(vm.ApplyCommand.ExecuteAsync());
            Assert.Equal("Apply 5", gw.Calls.Last());
            Assert.True(dlg.Log.Any(l => l.Contains("SKIPPED")), "skipped pairs listed before Apply");
            Assert.True(gw.LastRequest.ValidPairsOnly);
        }

        [Test]
        public static void FailedApplyReportsRollbackAndKeepsState()
        {
            var (vm, gw, dlg) = Setup(3);
            vm.ClickEnd(gw.Sources[0], true); vm.ClickEnd(gw.Targets[0], false);
            gw.FailApply = true;
            Assert.Equal(6, vm.ValidCount, string.Join(" | ", vm.Rows.Select(r => r.Message)));
            Run(vm.ApplyCommand.ExecuteAsync());
            Assert.Contains("Nothing was changed", vm.Status);
            Assert.True(dlg.Log.Any(l => l.Contains("elbow could not be placed")), "the specific error is shown");
            Assert.True(vm.LastRecord == null, "no record of a rolled-back attempt");
            Assert.Equal(6, vm.MatchedCount, "pairs kept for a retry");
        }

        [Test]
        public static void SymmetricSquareRackAsksForConfirmation()
        {
            var (vm, gw, dlg) = Setup(2);
            vm.ClickEnd(gw.Sources[0], true); vm.ClickEnd(gw.Targets[0], false);
            Assert.True(vm.AmbiguousCount > 0, "a square rack with a diagonal offset fits two mappings");
            Assert.Contains("symmetric", vm.MatchNotes);
            Run(vm.ApplyCommand.ExecuteAsync());
            Assert.False(gw.Calls.Any(c => c.StartsWith("Apply", StringComparison.Ordinal)), "not applied while ambiguous (all-or-nothing)");
            vm.ClickEnd(gw.Sources[1], true); vm.ClickEnd(gw.Targets[1], false);   // a second pair resolves it
            Assert.Equal(0, vm.AmbiguousCount, vm.MatchNotes);
        }

        [Test]
        public static void ManualOverrideUndoAndClear()
        {
            var (vm, gw, dlg) = Setup(3);
            vm.ClickEnd(gw.Sources[0], true); vm.ClickEnd(gw.Targets[0], false);
            vm.ClickEnd(gw.Sources[1], true); vm.ClickEnd(gw.Targets[2], false);
            var p1 = vm.Match.Pairs.First(p => ReferenceEquals(p.Source, gw.Sources[1]));
            Assert.True(ReferenceEquals(p1.Target, gw.Targets[2]) && p1.State == PairState.Fixed, "manual pair kept");
            Assert.Equal(6, vm.Match.Pairs.Select(p => p.Target).Distinct().Count(), "each end once");
            vm.UndoPairingCommand.Execute(null);
            Assert.True(ReferenceEquals(vm.Match.Pairs.First(p => ReferenceEquals(p.Source, gw.Sources[1])).Target, gw.Targets[1]), "undo restores the prediction");
            vm.ClearPairsCommand.Execute(null);
            Assert.Equal(0, vm.MatchedCount);
        }

        [Test]
        public static void ModelChangeMakesThePreviewStale()
        {
            var (vm, gw, dlg) = Setup(2);
            vm.ClickEnd(gw.Sources[0], true); vm.ClickEnd(gw.Targets[0], false);
            Assert.True(vm.ApplyCommand.CanExecute(null));
            Assert.True(gw.Watched.Contains(gw.Sources[0].ElementId), "selected conduits watched");
            gw.Change(gw.Sources[1].ElementId);
            Assert.True(vm.IsStale);
            Assert.False(vm.ApplyCommand.CanExecute(null));
            Run(vm.RereadCommand.ExecuteAsync());
            Assert.False(vm.IsStale);
            vm.Detach();
            Assert.Equal(0, gw.Subscribers, "no handler after closing");
        }

        [Test]
        public static void SettingsAreParsedAndValidatedPerMode()
        {
            var (vm, gw, dlg) = Setup(2, RouteMode.Saddle4);
            Assert.True(vm.IsSaddle4);
            Assert.False(vm.ValidPresets.Contains("90"), "90° is not offered for a 4-point saddle");
            vm.DepthText = "1'-0\"";
            Assert.Near(1, vm.Settings.SaddleDepth, 1e-9);
            Assert.Contains("304.8 mm", vm.SettingsEcho, "echo in both unit systems");
            vm.WidthText = "nonsense";
            Assert.Contains("Saddle width", vm.SettingsError);
            vm.WidthText = "800";
            Assert.Near(800 * Racks.Mm, vm.Settings.SaddleWidth, 1e-9);
            vm.Mode = RouteMode.Saddle3;
            Assert.Contains("CENTER", vm.AngleMeaning);
            vm.AngleText = "120";
            Assert.Contains("cannot exceed 90", vm.SettingsError);
        }
    }
}

namespace CausaFix.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using CausaFix.Conduits.Execution;
    using CausaFix.Conduits.Geometry;
    using CausaFix.Conduits.Model;
    using CausaFix.Conduits.Routing;
    using CausaFix.Conduits.ViewModels;

    public sealed class FakeConnectGateway : IConnectGateway
    {
        public FakeConduitGateway Inner = new FakeConduitGateway();
        public Queue<PickedEnd> Picks = new Queue<PickedEnd>();
        public List<PickedEnd> Selection = new List<PickedEnd>();
        public List<RoutePreview> Previews = new List<RoutePreview>();
        public event EventHandler<ModelChangedEventArgs> ModelChanged { add => Inner.ModelChanged += value; remove => Inner.ModelChanged -= value; }
        public Task<ConduitContext> GetContext() { var c = Inner.GetContext().Result; c.PreselectedConduits = Selection.Count; return Task.FromResult(c); }
        public Task<PickResult> Pick(bool s, bool u) => Inner.Pick(s, u);
        public Task<PickResult> Reread(IList<long> ids) => Inner.Reread(ids);
        public Task Highlight(IList<long> ids) => Inner.Highlight(ids);
        public Task<ApplyResult> Apply(ApplyRequest r) => Inner.Apply(r);
        public Task<ApplyResult> Revert(ApplyRecord r) => Inner.Revert(r);
        public void Watch(IEnumerable<long> ids) => Inner.Watch(ids);
        public Task<PickedEnd> PickOne(string prompt) => Task.FromResult(Picks.Count > 0 ? Picks.Dequeue() : new PickedEnd { Cancelled = true });
        public Task<List<PickedEnd>> FromSelection() => Task.FromResult(Selection);
        public Task SetPreview(RoutePreview p) { Previews.Add(p); return Task.CompletedTask; }

        public static PickedEnd P(ConduitEnd e) { var c = new ConduitCandidate { ElementId = e.ElementId }; c.OpenEnds.Add(e); return new PickedEnd { Conduit = c, End = e }; }
    }

    public static class ConnectConduitsTests
    {
        private static void Run(Task t) => t.GetAwaiter().GetResult();

        [Test]
        public static void AutoChoosesTheRouteFromTheEnds()
        {
            var s = Racks.End(Vec3.Zero, Vec3.UnitX);
            Assert.Equal(SimpleRouteKind.Straight, SimpleRoute.Auto(s, Racks.End(new Vec3(5, 0, 0), -Vec3.UnitX), out _));
            Assert.Equal(SimpleRouteKind.Offset, SimpleRoute.Auto(s, Racks.End(new Vec3(8, 0, 1.5), -Vec3.UnitX), out _), "vertical offset");
            Assert.Equal(SimpleRouteKind.Offset, SimpleRoute.Auto(s, Racks.End(new Vec3(8, 1.5, 0), -Vec3.UnitX), out _), "horizontal offset");
            Assert.Equal(SimpleRouteKind.RollingOffset, SimpleRoute.Auto(s, Racks.End(new Vec3(8, 1, 1), -Vec3.UnitX), out _));
            Assert.Equal(SimpleRouteKind.Elbow90, SimpleRoute.Auto(s, Racks.End(new Vec3(6, 0, -4), Vec3.UnitZ), out _), "runs that meet");
            Assert.Equal(SimpleRouteKind.Kick90, SimpleRoute.Auto(s, Racks.End(new Vec3(6, 1.5, -4), Vec3.UnitZ), out _), "runs that miss each other");
            Assert.True(SimpleRoute.Auto(s, Racks.End(new Vec3(6, 3, 0), Racks.RotZ(-Vec3.UnitX, 45)), out string why) == null && why.Contains("45"), "45° runs: no implemented pattern");
            Assert.True(SimpleRoute.Auto(s, Racks.End(new Vec3(-5, 0, 0), Vec3.UnitX), out _) == null, "pointing away");
        }

        [Test]
        public static void EachRoutePlansItsOwnGeometryOrExplainsWhyNot()
        {
            var s = Racks.End(Vec3.Zero, Vec3.UnitX);
            var st = new RouteSettings { AngleDeg = 45, BendRadiusFactor = 4 };
            var straight = SimpleRoute.Plan(s, Racks.End(new Vec3(5, 0, 0), -Vec3.UnitX), SimpleRouteKind.Straight, st, out _);
            Assert.Equal(RouteStatus.Valid, straight.Status, straight.Message);
            Assert.True(straight.Path.IsStraight);
            var elbow = SimpleRoute.Plan(s, Racks.End(new Vec3(6, 0, -4), Vec3.UnitZ), SimpleRouteKind.Elbow90, st, out _);
            Assert.Equal(RouteStatus.Valid, elbow.Status, elbow.Message);
            Assert.Equal(1, elbow.Path.Pis.Count);
            var notMeeting = SimpleRoute.Plan(s, Racks.End(new Vec3(6, 1.5, -4), Vec3.UnitZ), SimpleRouteKind.Elbow90, st, out _);
            Assert.Contains("Kick 90", notMeeting.Message, "plain-language reason");
            var rolled = SimpleRoute.Plan(s, Racks.End(new Vec3(8, 1, 1), -Vec3.UnitX), SimpleRouteKind.Offset, st, out _);
            Assert.Contains("Rolling Offset", rolled.Message, "Offset is planar only");
            var rolling = SimpleRoute.Plan(s, Racks.End(new Vec3(8, 1, 1), -Vec3.UnitX), SimpleRouteKind.RollingOffset, st, out _);
            Assert.Equal(RouteStatus.Valid, rolling.Status, rolling.Message);
            var auto = SimpleRoute.Plan(s, Racks.End(new Vec3(6, 1.5, -4), Vec3.UnitZ), SimpleRouteKind.Auto, st, out var used);
            Assert.Equal(SimpleRouteKind.Kick90, used);
            Assert.Equal(2, auto.Path.Pis.Count);
            var sad = SimpleRoute.Plan(s, Racks.End(new Vec3(10, 0, 0), -Vec3.UnitX), SimpleRouteKind.Saddle4, new RouteSettings { AngleDeg = 30, SaddleDepth = 0.5, SaddleWidth = 2, BendRadiusFactor = 4 }, out _);
            Assert.Equal(4, sad.Path.Pis.Count, sad.Message);
            var affected = SimpleRoute.Affected(rolling);
            Assert.True(affected.Any(a => a.Contains("extended") || a.Contains("trimmed") || a.Contains("stays")), "segments affected are listed");
            Assert.True(affected.Any(a => a.Contains("Its other end is not touched")));
        }

        [Test]
        public static void PanelFlowPickRouteConnectNext()
        {
            var gw = new FakeConnectGateway();
            var a = Racks.End(Vec3.Zero, Vec3.UnitX); var b = Racks.End(new Vec3(8, 0, 1.5), -Vec3.UnitX);
            var vm = new ConnectConduitsViewModel(gw, new FakeConduitDialogs());
            Run(vm.InitializeAsync());
            Assert.False(vm.ConnectCommand.CanExecute(null));
            gw.Picks.Enqueue(FakeConnectGateway.P(a)); Run(vm.PickStartCommand.ExecuteAsync());
            gw.Picks.Enqueue(FakeConnectGateway.P(b)); Run(vm.PickEndCommand.ExecuteAsync());
            Assert.True(vm.RouteValid, vm.RouteResult);
            Assert.Contains("Auto → Offset", vm.RouteResult);
            Assert.True(vm.ShowAngle && vm.IsOffset && !vm.IsSaddle, "only the offset controls");
            Assert.True(gw.Previews.Last() != null && !gw.Previews.Last().Blocked, "preview drawn in Revit");
            vm.Route = SimpleRouteKind.Saddle3;
            Assert.False(vm.RouteValid, "a saddle needs aligned ends");
            Assert.True(gw.Previews.Last() == null || gw.Previews.Last().Blocked, "the preview follows the settings");
            Assert.True(vm.IsSaddle && !vm.IsSaddle4);
            vm.Route = SimpleRouteKind.Auto;
            Run(vm.ConnectCommand.ExecuteAsync());
            Assert.Equal("Apply 1", gw.Inner.Calls.Last());
            Assert.Contains("Pick the next Start", vm.Status);
            Assert.True(vm.Start == null && vm.End == null, "ready for the next pair");
            Assert.True(gw.Previews.Last() == null, "preview cleared");
        }

        [Test]
        public static void PanelHandlesCancelSwapFailureAndModelChanges()
        {
            var gw = new FakeConnectGateway();
            var a = Racks.End(Vec3.Zero, Vec3.UnitX); var b = Racks.End(new Vec3(6, 1.5, -4), Vec3.UnitZ);
            gw.Inner.Sources.Add(a); gw.Inner.Targets.Add(b);
            gw.Selection.Add(FakeConnectGateway.P(a)); gw.Selection.Add(FakeConnectGateway.P(b));
            var dlg = new FakeConduitDialogs();
            var vm = new ConnectConduitsViewModel(gw, dlg);
            Run(vm.InitializeAsync());
            Assert.True(vm.Start != null && vm.End != null, "preselection used");
            Assert.True(vm.IsKick && vm.CanFlip, vm.RouteResult);
            string before = vm.KickSideText;
            vm.FlipCommand.Execute(null);
            Assert.True(vm.KickSideText != before, "Flip swaps the kick side");
            Run(vm.PickStartCommand.ExecuteAsync());   // Esc
            Assert.Contains("cancelled", vm.Status);
            Assert.True(vm.Start != null, "cancel keeps the previous pick");
            vm.SwapCommand.Execute(null);
            Assert.Equal(b.ElementId, vm.Start.ElementId);
            gw.Inner.FailApply = true;
            vm.SwapCommand.Execute(null);
            Run(vm.ConnectCommand.ExecuteAsync());
            Assert.Contains("nothing was changed", vm.Status);
            Assert.True(dlg.Log.Any(l => l.Contains("elbow could not be placed")), "specific reason");
            Assert.True(vm.Start != null, "picks kept for a retry");
            a.Origin = new Vec3(0, 0, 0.5); a.FarEnd = a.Origin - Vec3.UnitX * 10;
            gw.Inner.Change(a.ElementId);
            System.Threading.Thread.Sleep(10);
            Assert.Contains("planned again", vm.Status);
        }
    }
}
