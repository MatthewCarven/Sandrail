using System.Numerics;
using Sandrail.Core.Generation;
using Sandrail.Core.Pieces;
using Sandrail.Core.Tracks;

namespace Sandrail.Core.Tests;

/// <summary>
/// Banks through a joint (BANKS-PLAN, B1): two banked corners joined turning the same way keep their bank where they
/// meet, worked out by Lay, read by the fingerprint, and read flat by the generator's own choice of stunts.
/// </summary>
public class BanksTests
{
    private static readonly Lazy<PieceCatalogue> Catalogue = new(() => PieceCatalogue.Parse(
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "content", "base", "pieces"), "*.json")
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)))));

    private static TrackPiece P(string piece, int column, int row, Compass facing = Compass.North, int level = 0, bool mirrored = false) =>
        new() { Piece = $"base:{piece}", At = [column, row], Facing = facing, Level = level, Mirrored = mirrored };

    private static Track Of(params TrackPiece[] pieces) => new() { Id = "test:banks", Name = "Banks", Pieces = pieces };

    private static PlacedPiece Placed(TrackPiece p) => new(Catalogue.Value.Find(p.Piece)!, p.ToPlacement());

    /// <summary>The piece that goes on after one, entered across its way out, at its level.</summary>
    private static TrackPiece After(TrackPiece before, string piece, bool mirrored = false)
    {
        WorldConnector o = Placed(before).Out;
        return P(piece, o.Beyond.Column, o.Beyond.Row, o.Facing, o.Level, mirrored);
    }

    /// <summary>A right-hand banked 30 m corner going north from (10, 20), and the piece joined after it.</summary>
    private static LaidTrack Pair(string second, bool mirrored = false)
    {
        TrackPiece first = P("corner-30-banked", 10, 20);
        return Of(first, After(first, second, mirrored)).Lay(Catalogue.Value);
    }

    private static Frame End(PlacedPiece p) => p.Road().End;

    private static Frame Begin(PlacedPiece p) => p.Road().Pieces[0].FrameAt(0.0f);

    [Fact]
    public void TwoBankedCornersJoinedTheSameWayHoldTheirBankThere()
    {
        LaidTrack laid = Pair("corner-30-banked");
        Assert.False(laid.Placed[0].HoldsBankIn);
        Assert.True(laid.Placed[0].HoldsBankOut);
        Assert.True(laid.Placed[1].HoldsBankIn);
        Assert.False(laid.Placed[1].HoldsBankOut);
        Assert.Equal([(0, false, true), (1, true, false)], laid.Track.HeldBanks(Catalogue.Value));
    }

    /// <summary>
    /// The pair is one 180° turn whose bank eases over its outer quarters only (fact 4's "bank through"), frame for frame,
    /// to a millimetre: what was measured is what's built.
    /// </summary>
    [Fact]
    public void AHeldPairIsOneTurnBankedThrough()
    {
        LaidTrack laid = Pair("corner-30-banked");
        ICentreline a = laid.Placed[0].Road().Pieces.Single();
        ICentreline b = laid.Placed[1].Road().Pieces.Single();
        var whole = new TurnCentreline(laid.Placed[0].Start, 180.0f, 30.0f, 20.0f, 5.0f, 0.25f);
        Assert.Equal(whole.Length, a.Length + b.Length, 3);

        for (int k = 0; k <= 200; k++)
        {
            float d = whole.Length * k / 200;
            Frame f = d <= a.Length ? a.FrameAt(d) : b.FrameAt(d - a.Length);
            Frame w = whole.FrameAt(d);
            Assert.True(Vector3.Distance(f.Position, w.Position) < 1e-3f, $"{d:0.0} m: {Vector3.Distance(f.Position, w.Position) * 1000.0f:0.00} mm apart");
            Assert.True(Vector3.Distance(f.Up, w.Up) < 1e-3f, $"{d:0.0} m: up apart by {Vector3.Distance(f.Up, w.Up):0.0000}");
        }
    }

    /// <summary>Held joints meet position for position and up for up (fact 3): 30 into 30, and 30 into 50.</summary>
    [Theory]
    [InlineData("corner-30-banked")]
    [InlineData("corner-50-banked")]
    [InlineData("corner-70-banked")]
    [InlineData("u-turn-banked")]
    public void HeldJointsMeetEdgeToEdge(string second)
    {
        LaidTrack laid = Pair(second);
        Assert.True(laid.Placed[1].HoldsBankIn, second);
        Frame end = End(laid.Placed[0]);
        Frame begin = Begin(laid.Placed[1]);
        foreach (float across in (ReadOnlySpan<float>)[-5.0f, 0.0f, 5.0f])
        {
            Assert.True(Vector3.Distance(end.Across(across, 0.0f), begin.Across(across, 0.0f)) < 1e-3f, $"{second}, {across} m across");
        }

        Assert.True(Vector3.Distance(end.Up, begin.Up) < 1e-4f);

        // Banked, not flat: the outer edge stands 3.4 m up where today it's level.
        Assert.InRange(end.Across(-5.0f, 0.0f).Y - end.Across(5.0f, 0.0f).Y, 3.3f, 3.5f);
    }

    /// <summary>A left-hand pair holds as a right-hand one does: the way it turns on the grid counts, not the file's angle.</summary>
    [Fact]
    public void AMirroredPairHoldsToo()
    {
        TrackPiece first = P("corner-30-banked", 10, 20, mirrored: true);
        LaidTrack laid = Of(first, After(first, "corner-30-banked", mirrored: true)).Lay(Catalogue.Value);
        Assert.True(laid.Placed[0].HoldsBankOut);
        Assert.True(laid.Placed[1].HoldsBankIn);
    }

    /// <summary>
    /// Fact 2 and decision 2: an S passes flat, a banked corner into a flat one goes flat, the steep corner's gradual ends
    /// and a climbing corner are left as they are, and a corner into a straight is a corner into a straight.
    /// </summary>
    [Theory]
    [InlineData("corner-30-banked", true)]
    [InlineData("corner-30", false)]
    [InlineData("corner-50-steep", false)]
    [InlineData("straight", false)]
    public void OtherJointsStayFlat(string second, bool mirrored)
    {
        LaidTrack laid = Pair(second, mirrored);
        Assert.All(laid.Placed, p => Assert.False(p.HoldsBankIn || p.HoldsBankOut, $"{p.Def.Id}"));
        Assert.Empty(laid.Track.HeldBanks(Catalogue.Value));
    }

    /// <summary>
    /// Four banked corners in a ring: every one held at both ends, the last into the first among them, so the ring is
    /// banked the whole way round, and a corner between two joints is banked end to end.
    /// </summary>
    [Fact]
    public void ARingOfBankedCornersIsBankedAllTheWayRound()
    {
        TrackPiece a = P("corner-30-banked", 10, 20);
        TrackPiece b = After(a, "corner-30-banked");
        TrackPiece c = After(b, "corner-30-banked");
        TrackPiece d = After(c, "corner-30-banked");
        Assert.Equal(a.At, After(d, "corner-30-banked").At);

        LaidTrack laid = Of(a, b, c, d).Lay(Catalogue.Value);
        Assert.All(laid.Placed, p => Assert.True(p.HoldsBankIn && p.HoldsBankOut, $"{p.Placement.At}"));
        foreach (PlacedPiece p in laid.Placed)
        {
            ICentreline line = p.Road().Pieces.Single();
            for (int k = 0; k <= 10; k++)
            {
                Frame f = line.FrameAt(line.Length * k / 10);
                Assert.InRange(f.Across(-5.0f, 0.0f).Y - f.Across(5.0f, 0.0f).Y, 3.40f, 3.44f);
            }
        }
    }

    /// <summary>
    /// A deck over a held joint is measured with the bank it's driven with (fact 10): three levels clear a joint eased
    /// flat by a centimetre, and not the same joint held, whose outer edge stands 3.4 m up.
    /// </summary>
    [Fact]
    public void ADeckOverAHeldJointIsMeasuredWithItsRaisedEdge()
    {
        TrackPiece first = P("corner-30-banked", 10, 20);
        Tile joint = Placed(first).Out.Tile;
        Track track = Of(first, After(first, "corner-30-banked"), P("straight", joint.Column, joint.Row, level: 3));

        Track eased = Of(first, After(first, "corner-30-banked", mirrored: true), P("straight", joint.Column, joint.Row, level: 3));
        Assert.DoesNotContain(eased.Lay(Catalogue.Value).Problems, p => p.Contains("crosses over", StringComparison.Ordinal));
        Assert.Contains(track.Lay(Catalogue.Value).Problems, p => p.Contains("crosses over", StringComparison.Ordinal));
    }

    /// <summary>The editor sees a joint as a piece is laid onto a corner, and loses it when that piece is erased.</summary>
    [Fact]
    public void TheEditorHoldsABankAsTheSecondCornerGoesDown()
    {
        var editor = new TrackEditor(TrackEditor.Empty(), Catalogue.Value);
        TrackPiece first = P("corner-30-banked", 10, 20);
        TrackPiece second = After(first, "corner-30-banked");
        Assert.Null(editor.Place(first.ToPlacement()));
        Assert.False(editor.Laid.Placed[0].HoldsBankOut);

        Assert.Null(editor.Place(second.ToPlacement()));
        Assert.True(editor.Laid.Placed[0].HoldsBankOut);
        Assert.True(editor.Laid.Placed[1].HoldsBankIn);

        Assert.Null(editor.Erase(new Tile(second.At[0], second.At[1])));
        Assert.False(editor.Laid.Placed.Single().HoldsBankOut);
    }

    /// <summary>
    /// A generated track holds its joints as any other does: the first of seeds 1 to 30 to have one says so both ways.
    /// </summary>
    [Fact]
    public void AGeneratedTrackHoldsItsJoints()
    {
        Track held = Enumerable.Range(1, 30)
            .Select(s => TrackGenerator.Generate((ulong)s, new GenSettings(), Catalogue.Value).Track)
            .First(t => t.HeldBanks(Catalogue.Value).Count > 0);
        Assert.Contains(held.Lay(Catalogue.Value).Placed, p => p.HoldsBankIn);
        Assert.Contains(held.Lay(Catalogue.Value).Placed, p => p.HoldsBankOut);
    }

    /// <summary>A track with no such joint is hashed as it always was: the shakedown's pinned fingerprint, and nothing held.</summary>
    [Fact]
    public void ATrackWithoutHeldJointsKeepsItsFingerprint()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "content", "base", "tracks", "shakedown.json");
        Track shakedown = Track.Parse(File.ReadAllText(path));
        Assert.Empty(shakedown.HeldBanks(Catalogue.Value));
        Assert.Equal("8a6323aa", TrackFingerprint.Of(shakedown, Catalogue.Value));
    }
}
