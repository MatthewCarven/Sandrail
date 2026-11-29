using System.Numerics;
using Sandrail.Core.Generation;
using Sandrail.Core.Pieces;
using Sandrail.Core.Tracks;

namespace Sandrail.Core.Tests;

/// <summary>
/// Elevated or on raised land (PIECES-PLAN, his ask of 2026-11-30): a piece on legs or with the land raised to meet it,
/// chosen when it's laid and kept in the track file, format 4; and nothing else moved.
/// </summary>
public class ElevatedTests
{
    private static readonly Lazy<PieceCatalogue> Catalogue = new(() => PieceCatalogue.Parse(
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "content", "base", "pieces"), "*.json")
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)))));

    /// <summary>Seed 1's ground, bare, as the editor measures standing clear on it.</summary>
    private static readonly Lazy<Terrain> One = new(() => new Terrain(1UL, new TerrainSettings()));

    private static TrackPiece P(string piece, int column, int row, Compass facing = Compass.North, int level = 0, bool elevated = false) =>
        new() { Piece = $"base:{piece}", At = [column, row], Facing = facing, Level = level, Elevated = elevated };

    private static Track Of(params TrackPiece[] pieces) => new() { Id = "test:legs", Name = "On legs", Pieces = pieces };

    private static Track OnOne(params TrackPiece[] pieces) => Of(pieces) with { Ground = new TrackGround { Seed = 1UL } };

    private static Placement At(string piece, int column, int row, int level, Compass facing = Compass.North) =>
        new($"base:{piece}", new Tile(column, row), level, (int)facing, false);

    private static string Game(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content", "base", "tracks", file));

    /// <summary>A piece's road, its middle and both edges, every half metre.</summary>
    private static IEnumerable<(Vector3 Middle, Vector3 Left, Vector3 Right)> Along(PlacedPiece piece)
    {
        float half = piece.Def.WidthM / 2.0f;
        foreach (ICentreline line in piece.Road().Pieces)
        {
            int steps = (int)MathF.Ceiling(line.Length * 2.0f);
            for (int k = 0; k <= steps; k++)
            {
                Frame f = line.FrameAt(line.Length * k / steps);
                yield return (f.Position, f.Across(-half, 0.0f), f.Across(half, 0.0f));
            }
        }
    }

    /// <summary>The level at which a north-facing straight on a tile of seed 1's ground has its road all a height above or below the ground.</summary>
    private static int LevelClear(Tile tile, float metres)
    {
        var probe = new PlacedPiece(Catalogue.Value.Find("base:straight")!, At("straight", tile.Column, tile.Row, 0));
        float[] ground = Along(probe).SelectMany(s => new[] { s.Middle, s.Left, s.Right }).Select(p => One.Value.HeightAt(p.X, p.Z)).ToArray();
        return metres > 0.0f
            ? (int)MathF.Ceiling((ground.Max() + metres - TrackGrid.Origin.Y) / TrackGrid.LevelM)
            : (int)MathF.Floor((ground.Min() + metres - TrackGrid.Origin.Y) / TrackGrid.LevelM);
    }

    // ---- The file ------------------------------------------------------------------------------------------------

    [Fact]
    public void ElevatedIsWrittenOnlyWhereItsTrueAndFormatFourRoundTrips()
    {
        Track track = Of(P("start", 10, 12), P("straight", 10, 11, level: 2, elevated: true), P("finish", 10, 10));
        Assert.Equal(4, track.FormatNeeded);
        string saved = track.Save();
        Assert.Contains("\"format\": 4,", saved, StringComparison.Ordinal);
        Assert.Contains("{ \"piece\": \"base:straight\", \"at\": [10, 11], \"level\": 2, \"facing\": \"north\", \"elevated\": true },", saved, StringComparison.Ordinal);
        Assert.Single(saved.Split('\n'), l => l.Contains("elevated", StringComparison.Ordinal));

        Track back = Track.Parse(saved);
        Assert.Equal(4, back.Format);
        Assert.Equal(track.Pieces.Select(p => (p.ToPlacement(), p.Elevated)), back.Pieces.Select(p => (p.ToPlacement(), p.Elevated)));
        Assert.Equal(saved, back.Save());

        // Laid, it's on pillars and says it was asked for; the others aren't.
        LaidTrack laid = back.Lay(Catalogue.Value);
        Assert.DoesNotContain(laid.Problems, p => p.Contains("format", StringComparison.Ordinal));
        Assert.Equal([1], laid.Placed.Select((p, i) => (p, i)).Where(x => x.p.Pillars && x.p.Elevated).Select(x => x.i));
        Assert.Equal(Stacking.DeckM, laid.Placed[1].DepthM);

        // Without it, the track is format 1 again and saved without a word of it.
        Track plain = track with { Pieces = [.. track.Pieces.Select(p => p with { Elevated = false })] };
        Assert.Equal(1, plain.FormatNeeded);
        Assert.DoesNotContain("elevated", plain.Save(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOlderFormatWithAnElevatedPieceIsRefusedAndANewerOneIsnt()
    {
        string saved = Of(P("start", 10, 12), P("straight", 10, 11, level: 2, elevated: true), P("finish", 10, 10)).Save();
        IReadOnlyList<string> problems = Track.Parse(saved.Replace("\"format\": 4", "\"format\": 3", StringComparison.Ordinal)).Lay(Catalogue.Value).Problems;
        Assert.Contains("a format 3 track has no elevated pieces; they came with format 4", problems);

        InvalidDataException newer = Assert.Throws<InvalidDataException>(() => Track.Parse(saved.Replace("\"format\": 4", "\"format\": 5", StringComparison.Ordinal)));
        Assert.Contains("format 5, written by a newer Sandrail; this one reads format 4", newer.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What's pinned: the game's own tracks are the same files, laid the same and fingerprinted the same, his ghosts and
    /// sheets with them (seed 5's ground and rocks are pinned in <see cref="TrackCodeTests"/>; the bench's
    /// <c>--fingerprints</c> checks his saved ones).
    /// </summary>
    [Theory]
    [InlineData("shakedown.json", "8a6323aa")]
    [InlineData("crossover.json", "8eb50230")]
    public void TheGamesTracksKeepTheirFingerprints(string file, string print)
    {
        LaidTrack laid = Track.Load(Game(file), Catalogue.Value);
        Assert.Equal(print, TrackFingerprint.Of(laid.Track, Catalogue.Value));
        Assert.DoesNotContain(laid.Placed, p => p.Elevated);
        Assert.True(laid.Track.FormatNeeded <= 3);
        Assert.DoesNotContain("elevated", laid.Track.Save(), StringComparison.Ordinal);
    }

    [Fact]
    public void ALoopIsNeverElevated()
    {
        IReadOnlyList<string> problems = Of(P("start", 10, 12), P("loop", 10, 11, elevated: true)).Lay(Catalogue.Value).Problems;
        Assert.Contains(problems, p => p.StartsWith("pieces[1] (base:loop at (10, 11)): is elevated", StringComparison.Ordinal));

        var editor = new TrackEditor(TrackEditor.Empty(), Catalogue.Value);
        Assert.Contains("can't go up on legs", editor.Place(At("loop", 10, 11, 3), elevated: true), StringComparison.Ordinal);
        Assert.False(editor.StandsClear(At("loop", 10, 11, 3)));
        Assert.Null(editor.Place(At("loop", 10, 11, 3)));
        Assert.Contains("stands on a pad of its own", editor.Switch(new Tile(10, 11)), StringComparison.Ordinal);
    }

    // ---- The ground ------------------------------------------------------------------------------------------------

    /// <summary>Over a valley, an elevated straight is a deck on legs: no fill under it or beside it, and its legs reach the ground as it was.</summary>
    [Fact]
    public void OverAValleyAnElevatedPieceStandsOnLegsWithNoFill()
    {
        var tile = new Tile(16, 16);
        int level = LevelClear(tile, 6.0f);
        LaidTrack elevated = OnOne(P("straight", tile.Column, tile.Row, level: level, elevated: true)).Lay(Catalogue.Value);
        LaidTrack raised = OnOne(P("straight", tile.Column, tile.Row, level: level)).Lay(Catalogue.Value);
        PlacedPiece deck = elevated.Placed.Single();
        Assert.True(deck.Pillars);
        Assert.False(raised.Placed.Single().Pillars);
        Assert.Equal(Stacking.DeckM, deck.DepthTo(One.Value.HeightAt));

        Terrain onLegs = Bed.Lay(One.Value, elevated.Placed);
        Terrain onLand = Bed.Lay(One.Value, raised.Placed);
        Vector3 middle = TrackGrid.Middle(tile, level);
        foreach (float across in new[] { 0.0f, 4.0f, 9.0f, 14.0f, 25.0f })
        {
            float x = middle.X + across;
            Assert.Equal(One.Value.HeightAt(x, middle.Z), onLegs.HeightAt(x, middle.Z), 3);
        }

        // Raised land fills it to the road, and banks it beside.
        Assert.Equal(middle.Y - Bed.UnderRoadM, onLand.HeightAt(middle.X, middle.Z), 2);
        Assert.True(onLand.HeightAt(middle.X + 9.0f, middle.Z) > One.Value.HeightAt(middle.X + 9.0f, middle.Z) + 1.0f);

        // A leg under each edge at each end, from the deck's underside down to the ground, at least 5 m of it.
        IReadOnlyList<Leg> legs = elevated.Legs;
        Assert.Equal(4, legs.Count);
        Assert.All(legs, l => Assert.Equal(middle.Y - Stacking.DeckM, l.Top.Y, 3));
        Assert.All(legs, l => Assert.True(l.Top.Y - onLegs.HeightAt(l.Top.X, l.Top.Z) > 5.0f, $"a leg {l.Top.Y - onLegs.HeightAt(l.Top.X, l.Top.Z):0.0} m tall"));
        Assert.Empty(raised.Legs);
    }

    /// <summary>Through a hill, an elevated straight is cut through it as the bed cuts any road: never buried.</summary>
    [Fact]
    public void ThroughAHillAnElevatedPieceHasTheHillCut()
    {
        var tile = new Tile(16, 16);
        int level = LevelClear(tile, -4.0f);
        LaidTrack elevated = OnOne(P("straight", tile.Column, tile.Row, level: level, elevated: true)).Lay(Catalogue.Value);
        LaidTrack raised = OnOne(P("straight", tile.Column, tile.Row, level: level)).Lay(Catalogue.Value);
        Terrain cut = Bed.Lay(One.Value, elevated.Placed);
        Vector3 middle = TrackGrid.Middle(tile, level);

        // Under the road, the bed's height, metres under the hill as it was; beside it a cutting.
        Assert.True(One.Value.HeightAt(middle.X, middle.Z) > middle.Y + 3.0f);
        Assert.Equal(middle.Y - Bed.UnderRoadM, cut.HeightAt(middle.X, middle.Z), 2);
        float tan = MathF.Tan(Bed.BankDeg * MathF.PI / 180.0f);
        Assert.True(cut.HeightAt(middle.X + 9.0f, middle.Z) <= middle.Y - Bed.UnderRoadM + (4.0f * tan) + 0.05f);

        // Wholly in the hill, there's nothing to fill: the cutting is exactly the bed's.
        Assert.Equal(Bed.Lay(One.Value, raised.Placed).Heights, cut.Heights);
    }

    /// <summary>A crossing's deck that isn't elevated is skipped by the bed exactly as before; one that is only cuts.</summary>
    [Fact]
    public void ACrossingsDeckKeepsTodaysBed()
    {
        var tile = new Tile(16, 16);
        int level = LevelClear(tile, 0.5f);
        TrackPiece below = P("straight", tile.Column, tile.Row, level: level);
        TrackPiece over = P("straight", tile.Column, tile.Row, Compass.East, level + 2);
        Terrain alone = Bed.Lay(One.Value, OnOne(below).Lay(Catalogue.Value).Placed);
        LaidTrack crossing = OnOne(below, over).Lay(Catalogue.Value);
        Assert.True(crossing.Placed[1].Pillars);
        Assert.False(crossing.Placed[1].Elevated);
        Assert.Equal(alone.Heights, Bed.Lay(One.Value, crossing.Placed).Heights);
    }

    // ---- The click rule --------------------------------------------------------------------------------------------

    [Fact]
    public void OnThePlainAPlainClickLaysElevatedWhatStandsClearOfIt()
    {
        var editor = new TrackEditor(TrackEditor.Empty(), Catalogue.Value);
        Assert.False(editor.StandsClear(At("straight", 10, 10, 0)));
        Assert.True(editor.StandsClear(At("straight", 10, 10, 1)));
        Assert.True(editor.StandsClear(At("corner-30-banked", 10, 10, 1)));
        Assert.True(editor.StandsClear(At("slope-up", 10, 10, 1)));

        // A piece that meets the plain stands on it: a hump 2 m tall, a jump, a slope up from it or down to it.
        Assert.False(editor.StandsClear(At("hump", 10, 10, 0)));
        Assert.False(editor.StandsClear(At("tabletop", 10, 10, 0)));
        Assert.False(editor.StandsClear(At("launch-long", 10, 10, 0)));
        Assert.False(editor.StandsClear(At("slope-up", 10, 10, 0)));
        Assert.False(editor.StandsClear(At("slope-down", 10, 10, 1)));
        Assert.True(editor.StandsClear(At("slope-down", 10, 10, 2)));

        // Shift raises the land instead.
        Assert.True(editor.ElevatedWhenLaid(At("straight", 10, 10, 1), raiseLand: false));
        Assert.False(editor.ElevatedWhenLaid(At("straight", 10, 10, 1), raiseLand: true));
        Assert.False(editor.ElevatedWhenLaid(At("straight", 10, 10, 0), raiseLand: false));
    }

    /// <summary>
    /// On a seed's ground the line is 1.5 m over the bare ground, before any bed: a piece stands clear where neither end
    /// meets the ground (each more than that above it at its edge's middle) and its road, the lowest of its middle and
    /// edges, is more than that above it somewhere along it.
    /// </summary>
    [Fact]
    public void OnASeedsGroundTheLineIsOneAndAHalfMetresOverTheBareGround()
    {
        var editor = new TrackEditor(OnOne(), Catalogue.Value);
        Assert.Same(editor.BareGround, editor.BareGround);
        int clear = 0, not = 0;
        foreach (Tile tile in new[] { new Tile(16, 16), new Tile(5, 9), new Tile(27, 22), new Tile(9, 25) })
        {
            foreach (string piece in new[] { "straight", "corner-50-banked", "slope-up" })
            {
                for (int level = LevelClear(tile, -6.0f); level <= LevelClear(tile, 8.0f); level++)
                {
                    Placement p = At(piece, tile.Column, tile.Row, level);
                    var placed = new PlacedPiece(Catalogue.Value.Find(p.Piece)!, p);
                    float ends = MathF.Min(Above(placed.In), Above(placed.Out));
                    float road = Clearance(placed);
                    if (MathF.Abs(ends - TrackEditor.ElevatedAboveM) < 0.3f || MathF.Abs(road - TrackEditor.ElevatedAboveM) < 0.3f)
                    {
                        continue;
                    }

                    bool expected = ends > TrackEditor.ElevatedAboveM && road > TrackEditor.ElevatedAboveM;
                    Assert.True(expected == editor.StandsClear(p), $"{piece} at {tile}, level {level}: ends {ends:0.00} m up, road {road:0.00} m");
                    _ = expected ? clear++ : not++;
                }
            }
        }

        Assert.True(clear > 10 && not > 10, $"{clear} clear, {not} not");

        // A way in or out over the bare ground at its edge's middle.
        static float Above(WorldConnector end)
        {
            Vector3 at = TrackGrid.EdgeMiddle(end.Tile, end.Facing, end.Level);
            return at.Y - One.Value.HeightAt(at.X, at.Z);
        }

        // Over the road, at each half metre: the lowest of its middle and edges above the bare ground; the most of that.
        static float Clearance(PlacedPiece placed) =>
            Along(placed).Max(s => new[] { s.Middle, s.Left, s.Right }.Min(p => p.Y - One.Value.HeightAt(p.X, p.Z)));
    }

    /// <summary>A jump laid on a seed's ground stands on it, its lip 3 m up or not, as one on the plain does; up on a hill's shoulder over a valley it doesn't.</summary>
    [Fact]
    public void APieceThatMeetsTheGroundStandsOnIt()
    {
        var editor = new TrackEditor(OnOne(), Catalogue.Value);
        var tile = new Tile(16, 16);
        int onIt = LevelClear(tile, 0.0f);
        Assert.False(editor.StandsClear(At("launch-short", tile.Column, tile.Row, onIt)));
        Assert.False(editor.StandsClear(At("hump", tile.Column, tile.Row, onIt)));
        Assert.True(editor.StandsClear(At("hump", tile.Column, tile.Row, LevelClear(tile, 4.0f))));
    }

    /// <summary>Shift and a click on a laid piece switches it, a change undone like any other; and says why where it can't.</summary>
    [Fact]
    public void ShiftClickOnALaidPieceSwitchesIt()
    {
        var editor = new TrackEditor(TrackEditor.Empty(), Catalogue.Value);
        Placement high = At("straight", 10, 10, 2);
        Assert.Null(editor.Place(high, editor.ElevatedWhenLaid(high, raiseLand: false)));
        Assert.True(editor.Laid.Placed.Single().Elevated);
        Assert.True(editor.Laid.Placed.Single().Pillars);
        Assert.Equal(4, editor.Track.Format);
        Assert.NotEmpty(editor.Laid.Legs);

        Assert.Null(editor.Switch(new Tile(10, 10)));
        Assert.False(editor.Laid.Placed.Single().Elevated);
        Assert.False(editor.Laid.Placed.Single().Pillars);
        Assert.Equal(1, editor.Track.Format);
        Assert.Empty(editor.Laid.Legs);

        Assert.True(editor.Undo());
        Assert.True(editor.Laid.Placed.Single().Elevated);
        Assert.Null(editor.Switch(high));
        Assert.Null(editor.Switch(high));
        Assert.True(editor.Laid.Placed.Single().Elevated);

        // On the ground there's nothing for legs to stand on; over a road it's on legs either way.
        Assert.Null(editor.Place(At("straight", 12, 10, 0)));
        Assert.Contains("stands on the ground", editor.Switch(new Tile(12, 10)), StringComparison.Ordinal);
        Placement over = At("straight", 12, 10, 2, Compass.East);
        Assert.True(editor.Crosses(over));
        Assert.False(editor.Crosses(high));
        Assert.Null(editor.Place(over, editor.ElevatedWhenLaid(over, raiseLand: true)));
        Assert.True(editor.PieceAt(new Tile(12, 10))!.Pillars);
        Assert.Contains("crosses over a road, so it stands on legs either way", editor.Switch(over), StringComparison.Ordinal);
        Assert.Contains("nothing at (20, 20)", editor.Switch(new Tile(20, 20)), StringComparison.Ordinal);
    }
}
