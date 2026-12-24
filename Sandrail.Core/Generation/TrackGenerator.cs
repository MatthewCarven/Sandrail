using Sandrail.Core.Tracks;

namespace Sandrail.Core.Generation;

/// <summary>The route's dials (M3-PLAN, stage 2; GENERATOR-2-PLAN): how long a track is, how often it turns and how often it crosses itself.</summary>
public sealed record RouteSettings
{
    /// <summary>The shortest a sprint may be, metres of road (GENERATOR-2-PLAN decision 1: 1 to 2.5 km).</summary>
    public float MinLengthM { get; init; } = 1000.0f;

    public float MaxLengthM { get; init; } = 2500.0f;

    /// <summary>How much more often than the shipped weights it turns: 1 is as shipped, 2 twice as twisty.</summary>
    public float Turniness { get; init; } = 1.0f;

    /// <summary>
    /// The share of seeds that are circuits (M3g, decision 10): a seed is one when its own draw is at least
    /// 1 less this, which keeps seed 5 a sprint. 0 makes every seed a sprint, 1 every seed a circuit.
    /// </summary>
    public float CircuitShare { get; init; } = 0.5f;

    /// <summary>A circuit's lap, metres of road (GENERATOR-2-PLAN decision 1: 1 to 3 km).</summary>
    public float MinLapM { get; init; } = 1000.0f;

    public float MaxLapM { get; init; } = 3000.0f;

    /// <summary>The laps in a run on a circuit (M3-PLAN decision 8), where a lap is shorter than <see cref="LongLapM"/>.</summary>
    public int Laps { get; init; } = 3;

    /// <summary>A lap this long or longer is run <see cref="LongLaps"/> times, so a run is two to four and a half minutes either way.</summary>
    public float LongLapM { get; init; } = 1500.0f;

    public int LongLaps { get; init; } = 2;

    /// <summary>The share of tracks that cross over themselves (GENERATOR-2-PLAN decision 2: about two in three).</summary>
    public float CrossingShare { get; init; } = 0.67f;

    /// <summary>The most times one may; 0 for never.</summary>
    public int MostCrossings { get; init; } = 3;

    /// <summary>How much more a step that runs over a road weighs than one that doesn't, for each it runs over.</summary>
    public float CrossingWeight { get; init; } = 5.0f;

    /// <summary>The share of crossings drawn taller than two levels, three or four, where there's room to climb to it.</summary>
    public float TallShare { get; init; } = 0.5f;

    /// <summary>
    /// How soft the walk is about ground its road can't follow: metres of it that cost a step all but about a third of its
    /// weight. 0.75 before version 2, which climbs more steeply and goes on legs.
    /// </summary>
    public float GroundSoftM { get; init; } = 2.0f;

    /// <summary>The share of walks that look for a place for the corkscrew's wide S-bend, with a run-up.</summary>
    public float CorkscrewShare { get; init; } = 0.75f;

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (!(MinLengthM >= 200.0f && MaxLengthM >= MinLengthM + 200.0f && MaxLengthM <= 10_000.0f))
        {
            problems.Add($"lengths are {MinLengthM} to {MaxLengthM} m, and need 200 m at least, a 200 m window and at most 10 km");
        }

        if (!(CircuitShare >= 0.0f && CircuitShare <= 1.0f))
        {
            problems.Add($"the circuit share is {CircuitShare}, and must be 0 to 1");
        }

        if (!(MinLapM >= 400.0f && MaxLapM >= MinLapM + 200.0f && MaxLapM <= 5000.0f))
        {
            problems.Add($"laps are {MinLapM} to {MaxLapM} m, and need 400 m at least, a 200 m window and at most 5 km, which the grid has room for");
        }

        if (Laps is < 1 or > Track.MaxLaps)
        {
            problems.Add($"a circuit is {Laps} laps, and must be 1 to {Track.MaxLaps}");
        }

        if (LongLaps is < 1 or > Track.MaxLaps)
        {
            problems.Add($"a circuit of long laps is {LongLaps}, and must be 1 to {Track.MaxLaps}");
        }

        if (MostCrossings is < 0 or > 6 || !(CrossingWeight > 0.0f && CrossingWeight <= 100.0f))
        {
            problems.Add($"crossings are up to {MostCrossings}, weighing {CrossingWeight}, and must be up to 0 to 6, weighing above 0 and at most 100");
        }

        if (!(CrossingShare >= 0.0f && CrossingShare <= 1.0f && TallShare >= 0.0f && TallShare <= 1.0f && CorkscrewShare >= 0.0f && CorkscrewShare <= 1.0f))
        {
            problems.Add($"the shares of crossings, tall ones and corkscrews are {CrossingShare}, {TallShare} and {CorkscrewShare}, and must be 0 to 1");
        }

        if (!(GroundSoftM >= 0.1f && GroundSoftM <= 100.0f))
        {
            problems.Add($"the ground's softness is {GroundSoftM} m, and must be 0.1 to 100");
        }

        if (!(Turniness > 0.0f && Turniness <= 10.0f))
        {
            problems.Add($"turniness is {Turniness}, and must be above 0 and at most 10");
        }

        return problems;
    }
}

/// <summary>Every dial the generator has, stage by stage (M3-PLAN, "The model").</summary>
public sealed record GenSettings
{
    public TerrainSettings Terrain { get; init; } = new();

    public RouteSettings Route { get; init; } = new();

    public StuntSettings Stunts { get; init; } = new();

    public SurfaceSettings Surfaces { get; init; } = new();

    public RockSettings Rocks { get; init; } = new();
}

/// <summary>
/// What making a track took, for the bench: tries, how often it backed out, how long it came out (a lap, on
/// a circuit), how the road met the ground, where it crosses itself, its stunts, and whether it's a circuit.
/// </summary>
public sealed record GenStats
{
    public int Attempts { get; init; }

    public int Backtracks { get; init; }

    public int Placements { get; init; }

    /// <summary>Whole routes thrown away because a crossing couldn't be climbed to, the loop had no place, or a crossing's loop no straight for a gate.</summary>
    public int NoRoomToClimb { get; init; }

    public int NoGate { get; init; }

    public int NoLoop { get; init; }

    public float LengthM { get; init; }

    public int Slopes { get; init; }

    public int SteepSlopes { get; init; }

    /// <summary>Corners that climb or fall.</summary>
    public int Climbs { get; init; }

    public int Banked { get; init; }

    /// <summary>Of the banked corners, the ones with the steep bank.</summary>
    public int SteepBanks { get; init; }

    /// <summary>How many levels apart the roads are at each place it crosses itself.</summary>
    public IReadOnlyList<int> Crossings { get; init; } = [];

    /// <summary>Pieces on legs.</summary>
    public int OnLegs { get; init; }

    /// <summary>Straights of dirt or sand.</summary>
    public int Loose { get; init; }

    public float WorstFillM { get; init; }

    public float WorstCutM { get; init; }

    public StuntStats Stunts { get; init; } = StuntStats.None;

    public bool Circuit { get; init; }
}

/// <summary>A generated track, the ground under it, and what making it took.</summary>
public sealed record Generated(Track Track, Terrain Terrain, GenStats Stats)
{
    /// <summary>The rocks off its road (M3d): not in the track file, since the seed and the track make them again.</summary>
    public IReadOnlyList<Rock> Rocks { get; init; } = [];
}

/// <summary>
/// Makes a track from a seed (M3-PLAN; GENERATOR-2-PLAN for version 2): terrain, the route, its levels and banks, stunts
/// and checkpoints (<see cref="StuntPlanner"/>), dirt and sand (<see cref="SurfaceStage"/>), and the road's bed.
/// </summary>
/// <remarks>
/// <para>
/// <b>The route is walked in pieces, not tiles</b> (M3-PLAN fact 4, <see cref="RouteWalker"/>): from a start gate on one
/// edge, each step lays a run of straights, a corner, an S-bend or the odd chicane, on free tiles of the grid or straight
/// over a road that runs across it, until it reaches the opposite edge heading out of the grid, where the finish
/// gate goes. <b>Which step</b> is chosen by chance from the route's seed, weighted: toward the finish
/// harder as the road nears its length; toward ground the road can follow (fact 2); never into a place the
/// finish can't be reached from. A step with nowhere to go is undone and the next choice tried; a walk that
/// takes too long is begun again from another start.
/// </para>
/// <para>
/// <b>Then levels</b> (<see cref="Levels"/>): every piece's level, chosen all at once so the road keeps to the ground, or
/// goes over it on legs, with straights becoming slopes and corners climbing where it should rise or fall, and two levels or
/// more between the roads wherever it crosses itself. <b>Then banks</b>: a corner the car arrives at well over its flat
/// speed becomes its banked twin.
/// </para>
/// <para>
/// <b>A route is kept only if it can be a whole track</b>: its crossings can be climbed to, there's a straight between each
/// one's two roads for a checkpoint, and somewhere the loop can stand (his word, a loop on every track). One that can't is
/// thrown away and the seed's next walk tried. None of that looks at a later stage's dials, so they can't move the route.
/// </para>
/// <para>
/// <b>Everything is a pure function of the seed and the dials</b>; the only chance is <see cref="Hash64"/>,
/// counted out from each stage's own seed (CLAUDE.md non-negotiables 2 and 4).
/// </para>
/// </remarks>
public static class TrackGenerator
{
    /// <summary>
    /// The generator's version (M4-PLAN, M4a): it goes up whenever a seed's track changes, so a code says
    /// exactly which track it means. <c>TheGeneratorVersionPinsItsTracks</c> holds it to that: it pins seeds 1
    /// to 10 under each version, and fails when the output changes and this doesn't.
    /// </summary>
    /// <remarks>
    /// Version 1 was the generator as M3 passed, 2026-11-24. Version 2 (GENERATOR-2-PLAN, 2026-12-24) crosses over itself,
    /// goes on legs, climbs in steep slopes and corners, uses the pieces added since, and has a loop on every track.
    /// </remarks>
    public const int Version = 2;

    /// <summary>What a generated track's ID ends with when it was made with other dials, and so has no code.</summary>
    public const string OwnDialsSuffix = "-dials";

    public static Generated Generate(ulong seed, GenSettings settings, PieceCatalogue catalogue, Terrain? terrain = null)
    {
        IReadOnlyList<string> problems =
            [.. settings.Route.Problems(), .. settings.Stunts.Problems(), .. settings.Surfaces.Problems(), .. settings.Rocks.Problems()];
        if (problems.Count > 0)
        {
            throw new ArgumentException("Generator settings refused: " + string.Join("; ", problems), nameof(settings));
        }

        terrain ??= new Terrain(seed, settings.Terrain);

        // Sprint or circuit (M3g), from a stage seed of its own.
        bool circuit = IsCircuit(seed, settings.Route);

        // Its code (M4a): gen:5v2. A track made with other dials has no code, so its ID says so.
        bool ownDials = settings != new GenSettings();
        string id = TrackCode.Of(seed).TrackId + (ownDials ? OwnDialsSuffix : string.Empty);
        var ground = new TrackGround { Seed = seed, Terrain = settings.Terrain };
        Track Build(List<Placement> pieces, float lengthM, Func<Placement, bool>? onLegs = null) => new()
        {
            Id = id,
            Name = $"Seed {seed}" + (ownDials ? " (own dials)" : string.Empty),
            Ground = ground,
            Laps = !circuit ? 0 : lengthM < settings.Route.LongLapM ? settings.Route.Laps : settings.Route.LongLaps,
            Pieces = pieces.Select(p => TrackPiece.Of(p) with { Elevated = onLegs?.Invoke(p) ?? false }).ToArray(),
        };
        RouteEstimate Estimate(List<Placement> pieces) => new(Build(pieces, 0.0f).Lay(catalogue));

        // The route: walks from its seed until one can be a whole track.
        var walker = new RouteWalker(GenStage.Seed(seed, GenStage.Route), settings.Route, terrain, catalogue, circuit);
        int noRoom = 0;
        int noGate = 0;
        int noLoop = 0;
        Levelled levelled;
        List<Placement> route;
        List<int> loopPlaces;
        int banks;
        int steepBanks;
        while (true)
        {
            if (walker.Next() is not Walk walk)
            {
                throw new InvalidOperationException(
                    $"No {(circuit ? "circuit" : "route")} found in {walker.Attempts} attempts ({walker.Placements} placements, {walker.Backtracks} backtracks; "
                    + $"{noRoom} with no room to climb to a crossing, {noGate} with none for its checkpoint, {noLoop} with none for the loop).");
            }

            // Its levels, each crossing as tall as it was drawn; or, where that can't be climbed to, two levels.
            if ((Levels.Choose(walk.Plan, c => walk.LevelsApart[c], terrain, catalogue, circuit)
                ?? Levels.Choose(walk.Plan, _ => Crossing.LeastLevels, terrain, catalogue, circuit)) is not Levelled chosen)
            {
                noRoom++;
                continue;
            }

            levelled = chosen;
            List<Crossing> crossings = Crossing.Of(levelled.Plan, catalogue);
            HashSet<int> crosses = Crossing.Pieces(crossings);
            if (crossings.Any(c => !StuntPlanner.GatePlaces(levelled.Plan, c, crosses).Any()))
            {
                noGate++;
                continue;
            }

            (List<Placement> banked, banks) = Banks.Choose(levelled.Plan, catalogue, circuit);
            (route, steepBanks) = StuntPlanner.SteepBanks(banked, Estimate);
            loopPlaces = StuntPlanner.LoopPlaces(route, Estimate);
            if (loopPlaces.Count > 0)
            {
                break;
            }

            noLoop++;
        }

        // The route's length as walked (a lap, on a circuit): a jump's gap is distance driven too, through the air.
        float length = route.Sum(p => RoadLength(catalogue, p));

        // A circuit has checkpoints a fifth of a lap apart at most, three or more a lap where its straights allow
        // (M3g fact 6): its middle invites a shortcut. A quarter apart gave a median of two.
        float every = settings.Stunts.CheckpointEveryM;
        if (circuit && every > 0.0f)
        {
            every = MathF.Min(every, length / 5.0f);
        }

        // Stunts and checkpoints (M3c), swapped in where the route already has their footprint, from their own seed.
        (List<Placement> stunted, StuntStats stunts) = StuntPlanner.Choose(
            GenStage.Seed(seed, GenStage.Stunts), settings.Stunts, route, loopPlaces, catalogue, Estimate);
        (List<Placement> gated, int checkpoints) = StuntPlanner.Checkpoints(stunted, every, catalogue);

        // On legs wherever it stands clear of the ground, the editor's own rule (decision 4); then dirt or sand.
        bool OnLegs(Placement p) => Stacking.StandsClear(new PlacedPiece(catalogue.Find(p.Piece)!, p), terrain);
        List<Placement> surfaced = SurfaceStage.Choose(GenStage.Seed(seed, GenStage.Surfaces), settings.Surfaces, gated, OnLegs, catalogue);
        Track track = Build(surfaced, length, OnLegs);

        // The road's bed (M3d): the ground set under it, with 25° banks and cuttings either side.
        LaidTrack laid = track.Lay(catalogue);
        Terrain bedded = laid.Problems.Count == 0 ? Bed.Lay(terrain, laid) : terrain;

        var stats = new GenStats
        {
            Attempts = walker.Attempts,
            Backtracks = walker.Backtracks,
            Placements = walker.Placements,
            NoRoomToClimb = noRoom,
            NoGate = noGate,
            NoLoop = noLoop,
            LengthM = length,
            Slopes = levelled.Slopes,
            SteepSlopes = levelled.Steeps,
            Climbs = levelled.Climbs,
            Banked = banks,
            SteepBanks = steepBanks,
            Crossings = Crossing.Of(route, catalogue).Select(c => Math.Abs(route[c.First].Level - route[c.Second].Level)).ToArray(),
            OnLegs = track.Pieces.Count(p => p.Elevated),
            Loose = surfaced.Count(p => p.Piece is "base:straight-dirt" or "base:straight-sand"),
            WorstFillM = levelled.WorstFillM,
            WorstCutM = levelled.WorstCutM,
            Stunts = stunts with { Checkpoints = checkpoints },
            Circuit = circuit,
        };
        return new Generated(track, bedded, stats)
        {
            // Rocks off the road (the rest of M3d), from the ground's own seed, on the bedded ground.
            Rocks = laid.Problems.Count == 0 ? Generation.Rocks.Scatter(seed, settings.Rocks, laid, bedded) : [],
        };
    }

    /// <summary>
    /// Whether a seed makes a circuit (M3g, decision 10): its draw from <see cref="GenStage.Kind"/> at least 1
    /// less the share. Of the two halves at 0.5, this one keeps seed 5 a sprint (fact 7).
    /// </summary>
    public static bool IsCircuit(ulong seed, RouteSettings route) =>
        route.CircuitShare > 0.0f && Hash64.ToUnitFloat(GenStage.Seed(seed, GenStage.Kind)) >= 1.0f - route.CircuitShare;

    internal static float RoadLength(PieceCatalogue catalogue, Placement p) =>
        new PlacedPiece(catalogue.Find(p.Piece)!, p).Road().Pieces.Sum(c => c.Length);
}
