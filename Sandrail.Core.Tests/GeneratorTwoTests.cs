using Sandrail.Core.Generation;
using Sandrail.Core.Tracks;
using Xunit;

namespace Sandrail.Core.Tests;

/// <summary>
/// What version 2 of the generator brought (GENERATOR-2-PLAN): a loop on every track, roads that cross over themselves with
/// a checkpoint between, roads on legs, and a stretch of dirt or sand.
/// </summary>
public class GeneratorTwoTests
{
    private static readonly Lazy<PieceCatalogue> Catalogue = new(() => PieceCatalogue.Parse(
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "content", "base", "pieces"), "*.json")
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)))));

    private static readonly Lazy<(Generated Made, LaidTrack Laid)[]> Sweep = new(() =>
        Enumerable.Range(1, 60).AsParallel().AsOrdered().Select(s =>
        {
            Generated g = TrackGenerator.Generate((ulong)s, new GenSettings(), Catalogue.Value);
            return (g, g.Track.Lay(Catalogue.Value));
        }).ToArray());

    /// <summary>The route's crossings, as places along it: the first road over a tile and the second.</summary>
    private static List<(int First, int Second)> CrossingsOf(LaidTrack laid)
    {
        var owner = new Dictionary<Tile, int>();
        var crossings = new List<(int, int)>();
        for (int k = 0; k < laid.Route.Count; k++)
        {
            foreach (Tile tile in laid.Route[k].Tiles)
            {
                if (!owner.TryAdd(tile, k))
                {
                    crossings.Add((owner[tile], k));
                }
            }
        }

        return crossings;
    }

    /// <summary>His word, 2026-12-23: "the loop de loop is essential driving experience". One on every track, and one only.</summary>
    [Fact]
    public void EveryTrackHasALoop()
    {
        Assert.All(Sweep.Value, t => Assert.Single(t.Laid.Route, p => p.Def.Id == "base:loop"));
        Assert.All(Sweep.Value, t => Assert.Equal(1, t.Made.Stats.Stunts.Loops));
    }

    /// <summary>
    /// Decision 2: about two tracks in three cross themselves, up to three times, one plain level straight over another, two
    /// levels apart or more, and some of them taller.
    /// </summary>
    [Fact]
    public void AboutTwoTracksInThreeCrossThemselves()
    {
        var apart = new List<int>();
        foreach ((Generated made, LaidTrack laid) in Sweep.Value)
        {
            List<(int First, int Second)> crossings = CrossingsOf(laid);
            Assert.Equal(made.Stats.Crossings.Count, crossings.Count);
            Assert.InRange(crossings.Count, 0, 3);
            foreach ((int first, int second) in crossings)
            {
                Assert.Equal("base:straight", laid.Route[first].Def.Id);
                Assert.Equal("base:straight", laid.Route[second].Def.Id);
                int levels = Math.Abs(laid.Route[first].Placement.Level - laid.Route[second].Placement.Level);
                Assert.True(levels >= 2, $"{laid.Track.Id}: {levels} levels apart");
                apart.Add(levels);
            }
        }

        Assert.InRange(Sweep.Value.Count(t => t.Made.Stats.Crossings.Count > 0), 30, 50);
        Assert.Contains(apart, l => l >= 4);
        Assert.Contains(apart, l => l == 2);
    }

    /// <summary>
    /// Facts 6 and 7: a car that drops off a deck lands on the road below, so there's a checkpoint between the two roads of
    /// every crossing, and none on a crossing, where the deck would stand in its arch.
    /// </summary>
    [Fact]
    public void EveryCrossingHasACheckpointBetweenItsRoads()
    {
        foreach ((_, LaidTrack laid) in Sweep.Value)
        {
            List<(int First, int Second)> crossings = CrossingsOf(laid);
            foreach ((int first, int second) in crossings)
            {
                Assert.Contains(Enumerable.Range(first + 1, second - first - 1), k => laid.Route[k].Def.Gate == GateKind.Checkpoint);
            }
        }
    }

    /// <summary>Decision 4: on legs exactly where a plain click in the editor would put it, and on land everywhere else.</summary>
    [Fact]
    public void ARoadGoesOnLegsWhereAPlainClickWouldPutIt()
    {
        foreach ((Generated made, _) in Sweep.Value.Take(20))
        {
            var editor = new TrackEditor(made.Track, Catalogue.Value);
            Assert.All(made.Track.Pieces, p => Assert.Equal(editor.StandsClear(p.ToPlacement()), p.Elevated));
        }

        Assert.Contains(Sweep.Value, t => t.Made.Stats.OnLegs >= 5);
        Assert.DoesNotContain(Sweep.Value.SelectMany(t => t.Made.Track.Pieces), p => p.Elevated && p.Piece is "base:loop" or "base:corkscrew" && p.Elevated);
    }

    /// <summary>
    /// Decision 5: some tracks have a stretch of dirt or sand, two to four level straights in a line, never on legs, with more
    /// road in a line after it and no stunt for a while.
    /// </summary>
    [Fact]
    public void AStretchOfDirtOrSandIsSomewhereSafe()
    {
        int tracks = 0;
        foreach ((_, LaidTrack laid) in Sweep.Value)
        {
            int[] loose = Enumerable.Range(0, laid.Route.Count).Where(k => laid.Route[k].Def.Id is "base:straight-dirt" or "base:straight-sand").ToArray();
            if (loose.Length == 0)
            {
                continue;
            }

            tracks++;
            Assert.InRange(loose.Length, 2, 4);
            Assert.Equal(loose.Length - 1, loose[^1] - loose[0]);
            Assert.Single(loose.Select(k => laid.Route[k].Def.Id).Distinct());
            Assert.DoesNotContain(loose, k => laid.Route[k].Pillars);
            Assert.True(TurnsNowhere(laid.Route[(loose[^1] + 1) % laid.Route.Count].Def), $"{laid.Track.Id}: a corner right after the {laid.Route[loose[0]].Def.Name}");
            Assert.DoesNotContain(Enumerable.Range(loose[^1] + 1, 4), k => k < laid.Route.Count && TrackRacing.IsStunt(laid.Route[k].Def));
        }

        Assert.InRange(tracks, 6, 30);

        static bool TurnsNowhere(PieceDef def) => def.Path.All(s => s.Turn is null && !s.TurnsOver());
    }

    /// <summary>Non-negotiable 4: the surface dial changes what the road is made of and nothing else.</summary>
    [Fact]
    public void TheSurfaceDialMovesNothingElse()
    {
        for (ulong seed = 1; seed <= 12; seed++)
        {
            Track none = Made(0.0f, seed);
            Track all = Made(1.0f, seed);
            Assert.Equal(none.Pieces.Select(Tarmac), all.Pieces.Select(Tarmac));
            Assert.DoesNotContain(none.Pieces, p => p.Piece is "base:straight-dirt" or "base:straight-sand");
        }

        static Track Made(float share, ulong seed) =>
            TrackGenerator.Generate(seed, new GenSettings { Surfaces = new SurfaceSettings { Share = share } }, Catalogue.Value).Track;

        static string Tarmac(TrackPiece p) =>
            $"{(p.Piece is "base:straight-dirt" or "base:straight-sand" ? "base:straight" : p.Piece)} {p.At[0]},{p.At[1]} {p.Level} {p.Facing} {p.Mirrored} {p.Elevated}";
    }

    /// <summary>
    /// The levels are the cheapest there are (fact 3), against every way of laying two small routes that cross themselves, on
    /// four seeds' ground: a sprint that comes back over its own start, and a figure of eight, whose levels come round.
    /// </summary>
    [Theory]
    [InlineData(1UL, 2)]
    [InlineData(2UL, 2)]
    [InlineData(3UL, 3)]
    [InlineData(11UL, 2)]
    public void TheLevelsAreTheCheapestThereAre(ulong seed, int apart)
    {
        var terrain = new Terrain(seed, new TerrainSettings());
        List<Placement> sprint = Chain(new Tile(10, 28), "start", "straight", "straight", "straight", "straight", "straight", "straight",
            "corner-30", "corner-30", "corner-30", "straight", "straight", "straight", "finish");
        List<Placement> eight = Chain(new Tile(10, 23), "start-finish", "straight", "straight", "corner-30", "corner-30", "corner-30",
            "straight", "straight", "straight", "corner-30 left", "corner-30 left", "corner-30 left");
        foreach ((List<Placement> plan, bool circuit) in new[] { (sprint, false), (eight, true) })
        {
            Crossing crossing = Assert.Single(Crossing.Of(plan, Catalogue.Value));
            Levelled? levelled = Levels.Choose(plan, _ => apart, terrain, Catalogue.Value, circuit);
            float best = Cheapest(plan, crossing, apart, terrain, circuit);
            Assert.NotNull(levelled);
            Assert.Equal(best, levelled.Cost, best * 1e-4f);

            var track = new Track
            {
                Id = "test:levels",
                Name = "Levels",
                Laps = circuit ? 2 : 0,
                Ground = new TrackGround { Seed = seed },
                Pieces = levelled.Plan.Select(TrackPiece.Of).ToArray(),
            };
            Assert.Empty(track.Lay(Catalogue.Value).Problems);
            Crossing after = Assert.Single(Crossing.Of(levelled.Plan, Catalogue.Value));
            Assert.True(Math.Abs(levelled.Plan[after.First].Level - levelled.Plan[after.Second].Level) >= apart);
        }
    }

    /// <summary>Pieces one after another from a tile, going north, all at level 0.</summary>
    private static List<Placement> Chain(Tile from, params string[] pieces)
    {
        var plan = new List<Placement>();
        Tile at = from;
        var facing = Compass.North;
        foreach (string piece in pieces)
        {
            var p = new Placement("base:" + piece.Split(' ')[0], at, 0, (int)facing, piece.EndsWith(" left", StringComparison.Ordinal));
            plan.Add(p);
            WorldConnector o = new PlacedPiece(Catalogue.Value.Find(p.Piece)!, p).Out;
            (at, facing) = (o.Beyond, o.Facing);
        }

        return plan;
    }

    /// <summary>Every way of laying a plan at every level it could be at, tried one by one: the least earth.</summary>
    private static float Cheapest(List<Placement> plan, Crossing crossing, int apart, Terrain terrain, bool circuit)
    {
        const int Low = -Track.MaxLevel;
        const int Count = (2 * Track.MaxLevel) + 1;
        Levels.Way[][] ways = Levels.Ways(plan, [crossing.First, crossing.Second]);
        float[][][] earth = ways.Select((w, k) => w.Select(way => Levels.Earth(
            new PlacedPiece(Catalogue.Value.Find(way.Piece)!, plan[k] with { Piece = way.Piece }), Low, Count, way.Extra, terrain)).ToArray()).ToArray();
        float best = float.PositiveInfinity;
        for (int start = 0; start < Count; start++)
        {
            Try(0, start, start, 0, 0.0f);
        }

        return best;

        void Try(int k, int level, int start, int first, float cost)
        {
            if (cost >= best || level < 0 || level >= Count || (k == crossing.Second && Math.Abs(level - first) < apart))
            {
                return;
            }

            if (k == plan.Count)
            {
                best = !circuit || level == start ? cost : best;
                return;
            }

            for (int w = 0; w < ways[k].Length; w++)
            {
                Try(k + ways[k][w].Takes, level + ways[k][w].Rise, start, k == crossing.First ? level : first, cost + earth[k][w][level]);
            }
        }
    }

    [Fact]
    public void UnsoundVersionTwoSettingsAreRefused()
    {
        Assert.NotEmpty(new RouteSettings { MostCrossings = 9 }.Problems());
        Assert.NotEmpty(new RouteSettings { CrossingShare = 1.5f }.Problems());
        Assert.NotEmpty(new RouteSettings { GroundSoftM = 0.0f }.Problems());
        Assert.NotEmpty(new RouteSettings { LongLaps = 0 }.Problems());
        Assert.NotEmpty(new SurfaceSettings { Share = -1.0f }.Problems());
        Assert.Throws<ArgumentException>(() => TrackGenerator.Generate(1UL, new GenSettings { Surfaces = new SurfaceSettings { Share = 2.0f } }, Catalogue.Value));
    }
}
