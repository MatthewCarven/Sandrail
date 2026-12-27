using Sandrail.Core.Cars;
using Sandrail.Core.Driving;
using Sandrail.Core.Tracks;

namespace Sandrail.Core.Generation;

/// <summary>The stunt stage's dials (M3-PLAN, stage 3): how many stunts, which kinds, and how far apart the checkpoints are.</summary>
public sealed record StuntSettings
{
    /// <summary>
    /// Of the places along the route a stunt fits, the share offered one, before the speed estimate turns
    /// any down. 0 is none, the loop included: the route as it was walked. The loop is offered whatever it is above that.
    /// </summary>
    public float Density { get; init; } = 0.6f;

    /// <summary>The short jump's weight, where it and another stunt both fit.</summary>
    public float ShortJump { get; init; } = 3.0f;

    public float LongJump { get; init; } = 3.0f;

    /// <summary>The loop, one on every track (GENERATOR-2-PLAN decision 3, his): 0 leaves it out, and more is no more of them.</summary>
    public float Loop { get; init; } = 1.0f;

    public float Hump { get; init; } = 1.0f;

    public float Tabletop { get; init; } = 1.0f;

    /// <summary>The corkscrew's weight on a wide S-bend, against leaving the bend as it is: 1 always takes the offer.</summary>
    public float Corkscrew { get; init; } = 1.0f;

    /// <summary>Metres of road from one gate to the next checkpoint; 0 for none.</summary>
    public float CheckpointEveryM { get; init; } = 400.0f;

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (!(Density >= 0.0f && Density <= 1.0f))
        {
            problems.Add($"stunt density is {Density}, and must be 0 to 1");
        }

        float[] weights = [ShortJump, LongJump, Loop, Hump, Tabletop, Corkscrew];
        if (!(weights.All(w => w >= 0.0f) && weights.Sum() <= 1000.0f))
        {
            problems.Add($"stunt weights are {string.Join(", ", weights)}, and must be 0 or more");
        }

        if (!(CheckpointEveryM == 0.0f || (CheckpointEveryM >= 100.0f && CheckpointEveryM <= 5000.0f)))
        {
            problems.Add($"checkpoints every {CheckpointEveryM} m: 0 for none, or 100 m to 5 km");
        }

        return problems;
    }
}

public enum StuntKind
{
    ShortJump,
    LongJump,
    Loop,
    Hump,
    Tabletop,
    Corkscrew,
}

/// <summary>What the stunt stage did: the stunts placed by kind, the ones the speed estimate turned down and why, the checkpoints.</summary>
public sealed record StuntStats
{
    public static readonly StuntStats None = new();

    public int ShortJumps { get; init; }

    public int LongJumps { get; init; }

    public int Loops { get; init; }

    public int Humps { get; init; }

    public int Tabletops { get; init; }

    public int Corkscrews { get; init; }

    /// <summary>Stunts the car would have come to too slowly.</summary>
    public int TooSlow { get; init; }

    /// <summary>Stunts it would have had to brake through, for what comes after.</summary>
    public int MustBrake { get; init; }

    public int Checkpoints { get; init; }

    public int Placed => ShortJumps + LongJumps + Loops + Humps + Tabletops + Corkscrews;
}

/// <summary>
/// How fast the stock car can be along a route as it's laid (PLAN suggestion 4): the plan the autodriver would drive, at its
/// own caution, met by full throttle from the start. What the generator judges a stunt, and a steep bank, by.
/// </summary>
/// <remarks>
/// <b>The estimate's car is pinned here</b>, the stock car's numbers, not read from a file: a tune of his
/// mustn't change the tracks a seed makes. <b>It drives the autodriver's own plan</b> since version 2
/// (<see cref="RacingLine.DrivingProfile"/>, joints between banked corners held), where version 1 kept the older, slower
/// one so its seeds wouldn't move.
/// </remarks>
internal sealed class RouteEstimate
{
    /// <summary>The share of grip the estimate plans for: the autodriver's default.</summary>
    private const float Caution = 0.8f;

    /// <summary>A jump's landing may need no harder braking than down to this share of the hint's bottom.</summary>
    private const float LandingShare = 0.9f;

    /// <summary>The stock car's numbers that make its speed (buggy.json, 2026-11-24).</summary>
    internal static readonly CarSpec Reference = new()
    {
        MassKg = 650.0f,
        Grip = 1.1f,
        DriveForceN = 4_500.0f,
        PowerW = 110_000.0f,
        DragNPerMps2 = 0.86f,
        BrakeForceN = 9_000.0f,
    };

    private readonly LaidTrack _laid;
    private readonly float[] _arrives;
    private readonly float[] _slowest;
    private readonly float[] _entry;

    public RouteEstimate(LaidTrack laid)
    {
        if (laid.Problems.Count > 0)
        {
            throw new InvalidOperationException($"{laid.Track.Id} doesn't lay: " + string.Join("; ", laid.Problems.Take(3)));
        }

        _laid = laid;
        RacingLine line = laid.CentreLine(Reference);
        float[] plan = line.DrivingProfile(Reference, Caution);
        float[] can = SpeedEstimate.Achievable(line, plan, Reference);
        (_, IReadOnlyList<int> owner) = laid.RouteRoad();

        int n = laid.Route.Count;
        _arrives = new float[n];
        _entry = new float[n];
        _slowest = new float[n];
        Array.Fill(_slowest, float.PositiveInfinity);
        for (int i = line.Count - 1; i >= 0; i--)
        {
            int piece = owner[line.PieceAt(i)];
            _arrives[piece] = can[i];
            _entry[piece] = plan[i];
            _slowest[piece] = MathF.Min(_slowest[piece], plan[i]);
        }
    }

    /// <summary>How fast the car can come to a place on the route, m/s.</summary>
    public float ArrivesAt(int piece) => _arrives[piece];

    /// <summary>The slowest the plan goes anywhere along it, braking for what's after it included, m/s.</summary>
    public float SlowestOver(int piece) => _slowest[piece];

    /// <summary>
    /// Whether a stunt can be done at the bottom of its speed hint or more: whether the car can come to it that fast, and
    /// whether the plan needn't brake below it on the way through (a jump comes down at about the speed it left, so its
    /// landing counts too).
    /// </summary>
    public (bool Approved, bool TooSlow) Judge(int piece)
    {
        PlacedPiece stunt = _laid.Route[piece];
        float bottom = stunt.Def.SpeedKmh![0] / 3.6f;
        float slowest = _slowest[piece];
        if (stunt.Out.Kind == ConnectorKind.Lip && piece + 1 < _entry.Length)
        {
            slowest = MathF.Min(slowest, _entry[piece + 1] / LandingShare);
        }

        return slowest < bottom ? (false, false) : _arrives[piece] < bottom ? (false, true) : (true, false);
    }
}

/// <summary>
/// Stunts swapped into the route (M3-PLAN, stage 3, M3c; GENERATOR-2-PLAN, "Stunts"), each only where its footprint and way
/// out are already road (fact 5), so the stunt dial can't move the route: an S-bend becomes the loop, a wide one the
/// corkscrew, two level straights a hump, three a tabletop, five tiles in a line at one level the short jump (a launch ramp,
/// a tile of gap, a landing), and seven that climb a level the long one.
/// </summary>
/// <remarks>
/// <para>
/// <b>The loop comes first</b>, one on every track (his word, 2026-12-23: <i>"the loop de loop is essential driving
/// experience"</i>): the route was only kept because it had a place for one, and the rest go round it.
/// </para>
/// <para>
/// <b>Where the others go</b>: walking the route, each place a stunt fits is offered one at <see cref="StuntSettings.Density"/>,
/// the kind drawn by weight where more than one fits, from the stunt stage's own seed. A stunt keeps
/// <see cref="RoadBetweenM"/> of ordinary road from the next, for the car to settle, and never goes on a crossing, over or
/// under, nor on the last straight a crossing's checkpoint could stand on.
/// </para>
/// <para>
/// <b>The speed estimate approves each one</b> (<see cref="RouteEstimate.Judge"/>): a stunt the car can't arrive at the
/// bottom of its speed hint for is <i>too slow</i>; one the plan has to brake through, for a corner or a crest after it,
/// <i>must brake</i>. The first refused, in route order, comes out and the rest are judged again without it, until every
/// one left is approved. If it's the loop that's refused, the stunt beside it that spoilt it comes out instead.
/// </para>
/// </remarks>
internal static class StuntPlanner
{
    /// <summary>Ordinary road kept between one stunt's end and the next one's start: three tiles.</summary>
    private const float RoadBetweenM = 60.0f;

    /// <summary>
    /// A 50 m corner taken at this or more gets the steep bank, m/s: about what its 20° bank holds (89 km/h, `pieces2`).
    /// </summary>
    private const float SteepFrom = 90.0f / 3.6f;

    private const string Straight = "base:straight";

    /// <summary>
    /// The banked 50 m corners the car would take faster than their 20° bank holds, steep-banked instead: judged with every
    /// one of them steep, then with those it was too slow for as they were, until the rest stand. <b>Only between straight
    /// road</b>, a straight or a slope either side: the first 28 tracks had three with steep corners back to back, and the
    /// autodriver left the road on all three where one bank rolled into the next.
    /// </summary>
    public static (List<Placement> Plan, int Steep) SteepBanks(List<Placement> plan, Func<List<Placement>, RouteEstimate> estimate)
    {
        List<int> steep = Enumerable.Range(0, plan.Count).Where(k => plan[k].Piece == "base:corner-50-banked"
            && k > 0 && TilesOf(plan[k - 1].Piece) > 0 && k + 1 < plan.Count && TilesOf(plan[k + 1].Piece) > 0).ToList();
        while (steep.Count > 0)
        {
            var trial = new List<Placement>(plan);
            foreach (int k in steep)
            {
                trial[k] = trial[k] with { Piece = "base:corner-50-steep" };
            }

            RouteEstimate speeds = estimate(trial);
            if (steep.RemoveAll(k => speeds.ArrivesAt(k) < SteepFrom || speeds.SlowestOver(k) < SteepFrom) == 0)
            {
                return (trial, steep.Count);
            }
        }

        return (plan, 0);
    }

    /// <summary>The S-bends the speed estimate would let the loop take the place of, each on its own.</summary>
    public static List<int> LoopPlaces(List<Placement> plan, Func<List<Placement>, RouteEstimate> estimate) =>
        Enumerable.Range(0, plan.Count)
            .Where(k => plan[k].Piece == "base:s-bend")
            .Where(k => estimate([.. plan.Take(k), plan[k] with { Piece = "base:loop" }, .. plan.Skip(k + 1)]).Judge(k).Approved)
            .ToList();

    /// <summary>
    /// The plain straights a checkpoint could stand on between a crossing's two roads (GENERATOR-2-PLAN facts 6 and 7): never
    /// one that crosses, since a deck stands in the arch and a car on it would pass the gate of the road below.
    /// </summary>
    public static IEnumerable<int> GatePlaces(List<Placement> plan, Crossing crossing, HashSet<int> crosses) =>
        Enumerable.Range(crossing.First + 1, crossing.Second - crossing.First - 1).Where(k => k >= 2 && plan[k].Piece == Straight && !crosses.Contains(k));

    public static (List<Placement> Plan, StuntStats Stats) Choose(
        ulong seed, StuntSettings settings, List<Placement> plan, List<int> loopPlaces, PieceCatalogue catalogue, Func<List<Placement>, RouteEstimate> estimate)
    {
        List<Stunt> chosen = Offer(seed, settings, plan, loopPlaces, catalogue);
        int tooSlow = 0;
        int mustBrake = 0;
        while (chosen.Count > 0)
        {
            (List<Placement> stunted, List<int> at) = Swap(plan, chosen);
            RouteEstimate speeds = estimate(stunted);
            int refused = -1;
            bool slow = false;
            for (int s = 0; s < chosen.Count && refused < 0; s++)
            {
                (bool approved, slow) = speeds.Judge(at[s]);
                refused = approved ? -1 : s;
            }

            if (refused < 0)
            {
                int Of(StuntKind kind) => chosen.Count(c => c.Kind == kind);
                return (stunted, new StuntStats
                {
                    ShortJumps = Of(StuntKind.ShortJump),
                    LongJumps = Of(StuntKind.LongJump),
                    Loops = Of(StuntKind.Loop),
                    Humps = Of(StuntKind.Hump),
                    Tabletops = Of(StuntKind.Tabletop),
                    Corkscrews = Of(StuntKind.Corkscrew),
                    TooSlow = tooSlow,
                    MustBrake = mustBrake,
                });
            }

            // The loop was approved alone, so a stunt beside it slowed the car for it: that one comes out, not the loop.
            if (chosen[refused].Kind == StuntKind.Loop && chosen.Count > 1)
            {
                int spoilt = slow ? refused - 1 : refused + 1;
                refused = spoilt >= 0 && spoilt < chosen.Count ? spoilt : slow ? refused + 1 : refused - 1;
            }

            tooSlow += slow ? 1 : 0;
            mustBrake += slow ? 0 : 1;
            chosen.RemoveAt(refused);
        }

        return (plan, new StuntStats { TooSlow = tooSlow, MustBrake = mustBrake });
    }

    /// <summary>The loop, and every other place a stunt fits, walked in route order, offered one by chance: the stunts before the estimate's say.</summary>
    private static List<Stunt> Offer(ulong seed, StuntSettings settings, List<Placement> plan, List<int> loopPlaces, PieceCatalogue catalogue)
    {
        var chosen = new List<Stunt>();
        if (settings.Density <= 0.0f)
        {
            return chosen;
        }

        var startM = new float[plan.Count + 1];
        for (int k = 0; k < plan.Count; k++)
        {
            startM[k + 1] = startM[k] + TrackGenerator.RoadLength(catalogue, plan[k]);
        }

        List<Crossing> crossings = Crossing.Of(plan, catalogue);
        HashSet<int> crosses = Crossing.Pieces(crossings);
        ulong state = seed;
        int loop = -1;
        if (settings.Loop > 0.0f && loopPlaces.Count > 0)
        {
            loop = loopPlaces[(int)(Next() % (ulong)loopPlaces.Count)];
        }

        float clearFromM = 0.0f;
        var used = new HashSet<int>();

        // Not on the start gate or the straight after it. A stunt on straight road goes in a run of road in a line (straights
        // and slopes), as late in it as it fits, so the rest of the run is its run-up: on the first five straights
        // of a run, nearly every jump came after a corner too slowly to fly, and runs of flat straights alone
        // were rare, the levels having made slopes of them (the bench, 2026-11-24).
        for (int k = 2; k < plan.Count;)
        {
            if (k == loop)
            {
                chosen.Add(new Stunt(k, 1, StuntKind.Loop));
                clearFromM = startM[k + 1] + RoadBetweenM;
                k++;
                continue;
            }

            var fits = new List<(StuntKind Kind, float Weight, int At, int Count)>();
            int next = k + 1;
            if (InLine(k))
            {
                int end = k;
                while (end < plan.Count && InLine(end))
                {
                    end++;
                }

                next = end;
                Fit(StuntKind.ShortJump, settings.ShortJump, Latest(k, end, 5, 0, false));
                Fit(StuntKind.LongJump, settings.LongJump, Latest(k, end, 7, 1, false));

                // Off a hump or a tabletop the car comes down at its foot or just past it, so more road in a line follows it.
                Fit(StuntKind.Hump, settings.Hump, Latest(k, end - 1, 2, 0, true));
                Fit(StuntKind.Tabletop, settings.Tabletop, Latest(k, end - 1, 3, 0, true));
            }
            else if (plan[k].Piece == "base:s-bend-wide" && Allowed(k, 1))
            {
                Fit(StuntKind.Corkscrew, settings.Corkscrew, (k, 1));
            }

            if (fits.Count == 0 || Hash64.ToUnitFloat(Next()) >= (fits[0].Kind == StuntKind.Corkscrew ? MathF.Min(1.0f, settings.Corkscrew) : settings.Density))
            {
                k = next;
                continue;
            }

            float pick = Hash64.ToUnitFloat(Next()) * fits.Sum(f => f.Weight);
            int which = 0;
            while (which < fits.Count - 1 && pick >= fits[which].Weight)
            {
                pick -= fits[which].Weight;
                which++;
            }

            (StuntKind kind, _, int at, int count) = fits[which];
            chosen.Add(new Stunt(at, count, kind));
            used.UnionWith(Enumerable.Range(at, count));
            k = at + count;
            clearFromM = startM[k] + RoadBetweenM;

            void Fit(StuntKind what, float weight, (int At, int Count)? where)
            {
                if (weight > 0.0f && where is (int a, int c))
                {
                    fits.Add((what, weight, a, c));
                }
            }
        }

        return chosen;

        // Road in a line that a jump can replace: a straight or a slope, each running straight on, and crossing nothing.
        bool InLine(int k) => !crosses.Contains(k) && TilesOf(plan[k].Piece) > 0;

        // Clear of the last stunt and the loop, and leaving every crossing it's inside a straight for its checkpoint.
        bool Allowed(int at, int count) =>
            startM[at] >= clearFromM
            && (loop < 0 || at > loop || startM[at + count] + RoadBetweenM <= startM[loop])
            && crossings.All(c => GatePlaces(plan, c, crosses).Any(g => !used.Contains(g) && (g < at || g >= at + count)));

        // The latest stretch of a run in a line, [from, to), that is so many tiles long and comes out so many levels above
        // where it went in, where a stunt can go, the rest of the run before it its run-up. Null if none.
        (int At, int Count)? Latest(int from, int to, int tiles, int rise, bool level)
        {
            for (int end = to; end > from; end--)
            {
                int count = 0;
                int length = 0;
                bool flat = true;
                for (int s = end - 1; s >= from && length < tiles; s--)
                {
                    length += TilesOf(plan[s].Piece);
                    flat &= plan[s].Piece == Straight;
                    count++;
                }

                int at = end - count;
                if (length == tiles && (flat || !level) && plan[end - 1].Level + RiseOf(plan[end - 1].Piece) == plan[at].Level + rise
                    && Allowed(at, count) && plan[at].Level + rise + 1 <= Track.MaxLevel)
                {
                    return (at, count);
                }
            }

            return null;
        }

        ulong Next()
        {
            state += 0x9E3779B97F4A7C15UL;
            return Hash64.Mix(state);
        }
    }

    /// <summary>A stunt chosen: where in the route it starts, how many of the route's placements it replaces, and what it is.</summary>
    private sealed record Stunt(int At, int Count, StuntKind Kind);

    /// <summary>How many tiles a straight or a slope takes; 0 for anything else.</summary>
    private static int TilesOf(string piece) => piece switch
    {
        Straight => 1,
        "base:slope-up" or "base:slope-down" => 2,
        "base:slope-up-steep" or "base:slope-down-steep" => 3,
        _ => 0,
    };

    private static int RiseOf(string piece) => piece switch
    {
        "base:slope-up" => 1,
        "base:slope-down" => -1,
        "base:slope-up-steep" => 2,
        "base:slope-down-steep" => -2,
        _ => 0,
    };

    /// <summary>The route with the stunts in place of what they replace, and where in it each one starts.</summary>
    private static (List<Placement> Plan, List<int> At) Swap(List<Placement> plan, List<Stunt> chosen)
    {
        var result = new List<Placement>();
        var starts = new List<int>();
        int k = 0;
        foreach (Stunt stunt in chosen)
        {
            result.AddRange(plan.Skip(k).Take(stunt.At - k));
            starts.Add(result.Count);
            result.AddRange(Swapped(plan[stunt.At], stunt.Kind));
            k = stunt.At + stunt.Count;
        }

        result.AddRange(plan.Skip(k));
        return (result, starts);
    }

    /// <summary>
    /// The pieces one stunt is: a launch ramp at the stretch's start and its landing across the gap a level
    /// or two up (as the shakedown has them), two or four tiles on; or one piece where the road's first was, turned as it was,
    /// and the loop and the corkscrew mirrored as it was too.
    /// </summary>
    private static List<Placement> Swapped(Placement first, StuntKind kind)
    {
        var heading = (Compass)first.Rotation;
        return kind switch
        {
            StuntKind.ShortJump =>
            [
                first with { Piece = "base:launch-short", Mirrored = false },
                first with { Piece = "base:landing", At = first.At.Step(heading, 2), Level = first.Level + 1, Mirrored = false },
            ],
            StuntKind.LongJump =>
            [
                first with { Piece = "base:launch-long", Mirrored = false },
                first with { Piece = "base:landing", At = first.At.Step(heading, 4), Level = first.Level + 2, Mirrored = false },
            ],
            StuntKind.Hump => [first with { Piece = "base:hump" }],
            StuntKind.Tabletop => [first with { Piece = "base:tabletop" }],
            StuntKind.Corkscrew => [first with { Piece = "base:corkscrew" }],
            _ => [first with { Piece = "base:loop" }],
        };
    }

    /// <summary>
    /// Straights become checkpoints. <b>First one between every crossing's two roads</b> that hasn't one yet, as near the
    /// middle as a straight allows (GENERATOR-2-PLAN fact 6): a car that drops off the deck lands on the road below, and
    /// without a gate it would have skipped everything between. <b>Then by distance</b> (M3c): the first plain straight once
    /// <see cref="StuntSettings.CheckpointEveryM"/> of road has gone by since the last gate, but none within half of that of
    /// the next gate or the finish.
    /// </summary>
    public static (List<Placement> Plan, int Checkpoints) Checkpoints(List<Placement> plan, float everyM, PieceCatalogue catalogue)
    {
        if (everyM <= 0.0f)
        {
            return (plan, 0);
        }

        var startM = new float[plan.Count + 1];
        for (int k = 0; k < plan.Count; k++)
        {
            startM[k + 1] = startM[k] + TrackGenerator.RoadLength(catalogue, plan[k]);
        }

        List<Crossing> crossings = Crossing.Of(plan, catalogue);
        HashSet<int> crosses = Crossing.Pieces(crossings);
        var gates = new SortedSet<int>();
        foreach (Crossing c in crossings.OrderBy(c => startM[c.Second] - startM[c.First]).ThenBy(c => c.First))
        {
            if (gates.Any(g => g > c.First && g < c.Second))
            {
                continue;
            }

            float middle = (startM[c.First + 1] + startM[c.Second]) / 2.0f;
            int best = GatePlaces(plan, c, crosses).DefaultIfEmpty(-1).MinBy(k => k < 0 ? float.MaxValue : MathF.Abs(startM[k] + (TrackGrid.TileM / 2.0f) - middle));
            if (best < 0)
            {
                throw new InvalidOperationException($"No straight for a checkpoint between the two roads of the crossing at {plan[c.First].At}.");
            }

            gates.Add(best);
        }

        float last = 0.0f;
        for (int k = 2; k < plan.Count; k++)
        {
            if (gates.Contains(k))
            {
                last = startM[k];
                continue;
            }

            int ahead = gates.FirstOrDefault(g => g > k, plan.Count);
            if (plan[k].Piece == Straight && !crosses.Contains(k) && startM[k] - last >= everyM && startM[ahead] - startM[k] >= everyM * 0.5f)
            {
                gates.Add(k);
                last = startM[k];
            }
        }

        return (plan.Select((p, k) => gates.Contains(k) ? p with { Piece = "base:checkpoint" } : p).ToList(), gates.Count);
    }
}
