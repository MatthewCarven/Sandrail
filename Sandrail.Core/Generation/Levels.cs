using System.Numerics;
using Sandrail.Core.Pieces;
using Sandrail.Core.Tracks;

namespace Sandrail.Core.Generation;

/// <summary>A plan with its levels: the pieces that climb in place of the ones that didn't, and how the road meets the ground.</summary>
/// <param name="Plan">The pieces, each at its level.</param>
/// <param name="Cost">The earth it moves, as the search counts it.</param>
/// <param name="Slopes">One-level slopes.</param>
/// <param name="Steeps">Two-level ones.</param>
/// <param name="Climbs">Corners that climb or fall.</param>
/// <param name="WorstFillM">The highest the road is over the ground.</param>
/// <param name="WorstCutM">The deepest it is under it.</param>
internal sealed record Levelled(List<Placement> Plan, float Cost, int Slopes, int Steeps, int Climbs, float WorstFillM, float WorstCutM);

/// <summary>
/// Every piece's level at once (see <see cref="TrackGenerator"/>): the cheapest way, in earth moved, to
/// keep the road on the ground, where a level changes only on a slope or a corner that climbs, and roads that cross are
/// held apart.
/// </summary>
/// <remarks>
/// <para>
/// <b>Along the route, a level at a time</b>, as version 1 had it: the cheapest way to every piece at every level, from the
/// cheapest ways to the pieces before it. A circuit must come back round to the level its line is at, so the level it
/// started from is carried along with it.
/// </para>
/// <para>
/// <b>A crossing ties two distant places together</b> (GENERATOR-2-PLAN fact 3), so from the first time over its tile to
/// the second the level it was at there is carried along too, and the second time is refused unless it's far enough above or
/// below. Two crossings may be open at once; with three the search would be too big, and the walk is thrown away. Both roads
/// are level where they cross: their straights can't become slopes. The answer stays exact.
/// </para>
/// </remarks>
internal static class Levels
{
    /// <summary>
    /// A metre of road below the ground costs this many metres above it: the bed carves a cutting with 25° sides, so a
    /// road may go into a hill, a little dearer than building one up.
    /// </summary>
    private const float CutWeight = 1.5f;

    /// <summary>Above this, metres, a road is on legs, and each metre more costs only <see cref="LegsShare"/> of what earth would.</summary>
    private const float LegsFromM = 3.0f;

    private const float LegsShare = 0.4f;

    /// <summary>What a corner that climbs costs over its level twin, metres of earth: it can't be banked.</summary>
    private const float ClimbCost = 10.0f;

    /// <summary>
    /// What a way down costs for each bend close to it, metres of earth for each level it falls: one right before it, right
    /// after it, or a tile after it. The car is light over the crest, and has to brake downhill for what comes next.
    /// </summary>
    /// <remarks>
    /// Over 112 seeds driven at 70% (2026-12-24), a way down with two pieces of straight road after it was near a failure 0.6
    /// times in 100, as an ordinary corner is, and one with a bend in any of the three places 3 to 5 times.
    /// </remarks>
    private const float DownByBendCost = 30.0f;

    /// <summary>The most crossings whose first level is carried at once.</summary>
    private const int MostOpen = 2;

    /// <summary>How far below the lowest ground on the route a road may go, and how far above the highest, levels.</summary>
    private const int Under = 2;

    private const int Over = 4;

    private const float SampleM = 4.0f;

    /// <summary>A way to lay a place on the route: the piece, how many levels it climbs and how many places it takes.</summary>
    internal readonly record struct Way(string Piece, int Rise, int Takes, float Extra);

    /// <summary>The plan with its levels, or null if its crossings can't be held apart.</summary>
    /// <param name="plan">The route, every piece at level 0.</param>
    /// <param name="apart">The least levels between the roads at each crossing, in the order the plan makes them.</param>
    /// <param name="terrain">The ground.</param>
    /// <param name="catalogue">The pieces.</param>
    /// <param name="circuit">Whether it comes back round to its first piece.</param>
    public static Levelled? Choose(List<Placement> plan, Func<int, int> apart, Terrain terrain, PieceCatalogue catalogue, bool circuit)
    {
        int n = plan.Count;
        List<Crossing> crossings = Crossing.Of(plan, catalogue);
        HashSet<int> crosses = Crossing.Pieces(crossings);

        // Each crossing's level is carried in one of the slots from its first time over the tile to its second.
        int[] slot = new int[crossings.Count];
        int[] until = new int[MostOpen];
        foreach (int c in Enumerable.Range(0, crossings.Count).OrderBy(c => crossings[c].First))
        {
            int s = Array.FindIndex(until, u => u < crossings[c].First);
            if (s < 0)
            {
                return null;
            }

            until[s] = crossings[c].Second;
            slot[c] = s;
        }

        // Which slots are carrying a level before each place.
        var carries = new bool[MostOpen][];
        for (int s = 0; s < MostOpen; s++)
        {
            carries[s] = new bool[n + 1];
            for (int c = 0; c < crossings.Count; c++)
            {
                for (int k = crossings[c].First + 1; slot[c] == s && k <= crossings[c].Second; k++)
                {
                    carries[s][k] = true;
                }
            }
        }

        Way[][] ways = Ways(plan, crosses);

        // The levels worth looking at: the ground's along the route and a little either side.
        float lowest = float.PositiveInfinity;
        float highest = float.NegativeInfinity;
        foreach (Placement p in plan)
        {
            Vector3 m = TrackGrid.Middle(p.At, 0);
            float h = terrain.HeightAt(m.X, m.Z);
            lowest = MathF.Min(lowest, h);
            highest = MathF.Max(highest, h);
        }

        int low = Math.Max(-Track.MaxLevel, (int)MathF.Floor(lowest / TrackGrid.LevelM) - Under);
        int high = Math.Min(Track.MaxLevel, (int)MathF.Ceiling(highest / TrackGrid.LevelM) + Over);
        int count = high - low + 1;

        // The earth each way of laying each place moves at each level, worked out once.
        var earth = new float[n][][];
        for (int k = 0; k < n; k++)
        {
            earth[k] = ways[k].Select(w => Earth(new PlacedPiece(catalogue.Find(w.Piece)!, plan[k] with { Piece = w.Piece }), low, count, w.Extra, terrain)).ToArray();
        }

        // The state before a place: the level it's entered at, the level the line is at (on a circuit), and the levels carried.
        int starts = circuit ? count : 1;
        int First(int k) => carries[0][k] ? count : 1;
        int Second(int k) => carries[1][k] ? count : 1;
        var cost = new float[n + 1][];
        var from = new int[n + 1][];
        var how = new byte[n + 1][];
        for (int k = 0; k <= n; k++)
        {
            int size = count * starts * First(k) * Second(k);
            cost[k] = new float[size];
            Array.Fill(cost[k], float.PositiveInfinity);
            from[k] = new int[size];
            how[k] = new byte[size];
        }

        for (int l = 0; l < count; l++)
        {
            cost[0][(l * starts) + (circuit ? l : 0)] = 0.0f;
        }

        for (int k = 0; k < n; k++)
        {
            var opens = Enumerable.Range(0, crossings.Count).Where(c => crossings[c].First == k).Select(c => slot[c]).ToArray();
            var closes = Enumerable.Range(0, crossings.Count).Where(c => crossings[c].Second == k).Select(c => (Slot: slot[c], Apart: apart(c))).ToArray();
            int firsts = First(k);
            int seconds = Second(k);
            int id = -1;
            for (int l = 0; l < count; l++)
            {
                for (int s = 0; s < starts; s++)
                {
                    for (int a = 0; a < firsts; a++)
                    {
                        for (int b = 0; b < seconds; b++)
                        {
                            id++;
                            float here = cost[k][id];
                            if (float.IsPositiveInfinity(here))
                            {
                                continue;
                            }

                            int na = a;
                            int nb = b;
                            bool clear = true;
                            foreach ((int which, int least) in closes)
                            {
                                clear &= Math.Abs(l - (which == 0 ? a : b)) >= least;
                                (na, nb) = which == 0 ? (0, nb) : (na, 0);
                            }

                            if (!clear)
                            {
                                continue;
                            }

                            foreach (int which in opens)
                            {
                                (na, nb) = which == 0 ? (l, nb) : (na, l);
                            }

                            for (int w = 0; w < ways[k].Length; w++)
                            {
                                Way way = ways[k][w];
                                int nl = l + way.Rise;
                                if (nl < 0 || nl >= count)
                                {
                                    continue;
                                }

                                int nk = k + way.Takes;
                                int nid = (((((nl * starts) + s) * First(nk)) + na) * Second(nk)) + nb;
                                float total = here + earth[k][w][l];
                                if (total < cost[nk][nid])
                                {
                                    cost[nk][nid] = total;
                                    from[nk][nid] = id;
                                    how[nk][nid] = (byte)((way.Takes << 4) | w);
                                }
                            }
                        }
                    }
                }
            }
        }

        // The cheapest end: any level for a sprint, the line's own for a circuit. Then back from it.
        int best = -1;
        for (int l = 0; l < count; l++)
        {
            int end = (l * starts) + (circuit ? l : 0);
            if (!float.IsPositiveInfinity(cost[n][end]) && (best < 0 || cost[n][end] < cost[n][best]))
            {
                best = end;
            }
        }

        if (best < 0)
        {
            return null;
        }

        var steps = new List<(int K, int Level, int Way)>();
        for (int k = n, at = best; k > 0;)
        {
            int before = k - (how[k][at] >> 4);
            int pid = from[k][at];
            steps.Add((before, (pid / (starts * First(before) * Second(before))) + low, how[k][at] & 15));
            (k, at) = (before, pid);
        }

        steps.Reverse();
        var result = new List<Placement>();
        int slopes = 0;
        int steeps = 0;
        int climbs = 0;
        float worstFill = 0.0f;
        float worstCut = 0.0f;
        foreach ((int k, int level, int w) in steps)
        {
            Way way = ways[k][w];
            Placement placed = plan[k] with { Piece = way.Piece, Level = level };
            result.Add(placed);
            slopes += way.Takes == 2 ? 1 : 0;
            steeps += way.Takes == 3 ? 1 : 0;
            climbs += way.Takes == 1 && way.Rise != 0 ? 1 : 0;
            foreach ((float gap, _) in Gaps(new PlacedPiece(catalogue.Find(placed.Piece)!, placed), terrain))
            {
                worstFill = MathF.Max(worstFill, gap);
                worstCut = MathF.Max(worstCut, -gap);
            }
        }

        return new Levelled(result, cost[n][best], slopes, steeps, climbs, worstFill, worstCut);
    }

    /// <summary>
    /// The ways to lay each place: as it stands; two straights as a slope, three as a steep one; a 30 m corner a level up or
    /// down, a 50 m one two. A straight that crosses another road stays as it is.
    /// </summary>
    internal static Way[][] Ways(List<Placement> plan, HashSet<int> crosses)
    {
        bool Plain(int k) => k < plan.Count && plan[k].Piece == "base:straight" && !crosses.Contains(k);
        bool Bend(int k) => k >= 0 && k < plan.Count && plan[k].Piece is not ("base:straight" or "base:start" or "base:start-finish" or "base:finish");
        var ways = new Way[plan.Count][];
        for (int k = 0; k < plan.Count; k++)
        {
            var here = new List<Way> { new(plan[k].Piece, 0, 1, 0.0f) };
            float Down(int after, int levels) => DownByBendCost * levels * ((Bend(k - 1) ? 1 : 0) + (Bend(after) ? 1 : 0) + (!Bend(after) && Bend(after + 1) ? 1 : 0));
            if (Plain(k) && Plain(k + 1))
            {
                here.Add(new Way("base:slope-up", 1, 2, 0.0f));
                here.Add(new Way("base:slope-down", -1, 2, Down(k + 2, 1)));
                if (Plain(k + 2))
                {
                    here.Add(new Way("base:slope-up-steep", 2, 3, 0.0f));
                    here.Add(new Way("base:slope-down-steep", -2, 3, Down(k + 3, 2)));
                }
            }

            if (plan[k].Piece is "base:corner-30" or "base:corner-50")
            {
                int rise = plan[k].Piece == "base:corner-30" ? 1 : 2;
                here.Add(new Way(plan[k].Piece + "-up", rise, 1, ClimbCost));
                here.Add(new Way(plan[k].Piece + "-down", -rise, 1, ClimbCost));
            }

            ways[k] = [.. here];
        }

        return ways;
    }

    /// <summary>
    /// How far a piece's road is above the ground, its middle and both edges every few metres, each with the length of
    /// road it stands for.
    /// </summary>
    private static List<(float GapM, float Weight)> Gaps(PlacedPiece piece, Terrain terrain)
    {
        var gaps = new List<(float, float)>();
        float half = (piece.Def.WidthM / 2.0f) - 0.5f;
        foreach (ICentreline c in piece.Road().Pieces)
        {
            int steps = Math.Max(1, (int)MathF.Ceiling(c.Length / SampleM));
            for (int s = 0; s < steps; s++)
            {
                Frame f = c.FrameAt(c.Length * (s + 0.5f) / steps);
                float w = c.Length / steps / 3.0f;
                foreach (Vector3 at in (ReadOnlySpan<Vector3>)[f.Position, f.Across(-half, 0.0f), f.Across(half, 0.0f)])
                {
                    gaps.Add((at.Y - terrain.HeightAt(at.X, at.Z), w));
                }
            }
        }

        return gaps;
    }

    /// <summary>
    /// The earth a piece moves at each level: metres of fill along its road, less for each above <see cref="LegsFromM"/>
    /// where legs carry it, and of cut, weighted heavier. An S-bend may become the loop or the corkscrew, which stand on a
    /// pad of earth however high they are, so theirs is all earth.
    /// </summary>
    internal static float[] Earth(PlacedPiece piece, int low, int count, float extra, Terrain terrain)
    {
        List<(float GapM, float Weight)> gaps = Gaps(piece, terrain);
        float share = piece.Def.Id is "base:s-bend" or "base:s-bend-wide" ? 1.0f : LegsShare;
        var earth = new float[count];
        for (int l = 0; l < count; l++)
        {
            float lift = (l + low) * TrackGrid.LevelM;
            float total = extra;
            foreach ((float at, float w) in gaps)
            {
                float gap = at + lift;
                total += w * (gap < 0.0f ? -gap * CutWeight : gap <= LegsFromM ? gap : LegsFromM + ((gap - LegsFromM) * share));
            }

            earth[l] = total;
        }

        return earth;
    }
}

/// <summary>
/// Banks (see <see cref="TrackGenerator"/>): a corner the car arrives at well over its flat speed becomes
/// its banked twin. The speed is a cheap estimate, a car accelerating at a steady rate from each corner's
/// exit, up to its top speed, with the grip the autodriver plans for; the full one comes with the stunts.
/// </summary>
internal static class Banks
{
    private const float Accel = 3.5f;
    private const float Top = 49.0f;
    private const float Grip = 1.1f * 0.8f;
    private const float BankDeg = 20.0f;

    /// <summary>Over its flat speed by this much, a corner is banked.</summary>
    private const float Margin = 1.3f;

    public static (List<Placement> Plan, int Banked) Choose(List<Placement> plan, PieceCatalogue catalogue, bool circuit = false)
    {
        // A circuit's corners are judged on a flying lap (M3g): the speed it comes round to the line with.
        float flying = circuit ? Pass(plan, catalogue, 0.0f).Speed : 0.0f;
        (List<Placement> result, int banked, _) = Pass(plan, catalogue, flying);
        return (result, banked);
    }

    /// <summary>Once along the plan from a speed: each corner banked or not, and the speed at the end.</summary>
    private static (List<Placement> Plan, int Banked, float Speed) Pass(List<Placement> plan, PieceCatalogue catalogue, float start)
    {
        var result = new List<Placement>();
        int banked = 0;
        float v = start;
        foreach (Placement p in plan)
        {
            // The corners that have a banked twin; one that climbs hasn't.
            float? radius = p.Piece switch
            {
                "base:u-turn" => 20.0f,
                "base:corner-30" => 30.0f,
                "base:corner-50" => 50.0f,
                "base:corner-70" => 70.0f,
                _ => null,
            };

            if (radius is float r)
            {
                float flat = Limit(r, 0.0f);
                if (v > flat * Margin)
                {
                    result.Add(p with { Piece = p.Piece + "-banked" });
                    banked++;
                    v = MathF.Min(v, Limit(r, BankDeg));
                }
                else
                {
                    result.Add(p);
                    v = MathF.Min(v, flat);
                }

                continue;
            }

            result.Add(p);
            float limit = p.Piece switch
            {
                "base:chicane" => Limit(26.0f, 0.0f),
                "base:s-bend" => Limit(130.0f, 0.0f),
                "base:s-bend-wide" => Limit(72.5f, 0.0f),
                "base:corner-30-up" or "base:corner-30-down" => Limit(30.0f, 0.0f),
                "base:corner-50-up" or "base:corner-50-down" => Limit(50.0f, 0.0f),
                _ => Top,
            };
            v = MathF.Min(MathF.Min(Top, MathF.Sqrt((v * v) + (2.0f * Accel * TrackGenerator.RoadLength(catalogue, p)))), limit);
        }

        return (result, banked, v);
    }

    /// <summary>The banked-curve formula, at the autodriver's share of the stock car's grip.</summary>
    private static float Limit(float radius, float bankDeg)
    {
        float tan = MathF.Tan(bankDeg * (MathF.PI / 180.0f));
        return MathF.Sqrt(9.81f * radius * (tan + Grip) / (1.0f - (Grip * tan)));
    }
}
