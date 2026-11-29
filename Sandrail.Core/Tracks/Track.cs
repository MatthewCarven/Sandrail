using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sandrail.Core.Tracks;

/// <summary>
/// One placement as a track file writes it: the piece, the tile its first tile goes on, its level, the way
/// it's driven and whether it's mirrored (M2-PLAN, "The model").
/// </summary>
/// <remarks>
/// <b>The file says which way a piece faces, not how many quarter turns it's turned.</b> The two are the
/// same thing (a piece facing east is turned one quarter clockwise from north), and "east" is what a person
/// editing the file by hand can check against the grid.
/// </remarks>
public sealed record TrackPiece
{
    public required string Piece { get; init; }

    /// <summary>[column, row]: column runs east, row runs south, so north is a smaller row.</summary>
    public required int[] At { get; init; }

    public int Level { get; init; }

    /// <summary>The way the piece is driven on the grid; north unless the file says.</summary>
    public Compass Facing { get; init; } = Compass.North;

    public bool Mirrored { get; init; }

    /// <summary>
    /// Whether it stands on legs, a thin deck, rather than on land raised to meet it (PIECES-PLAN, "Elevated or on
    /// raised land"): chosen in the editor when it's laid, written only when true, and format 4's. Absent is a piece as
    /// every piece was before, on earthworks or its bed, so no older track changes.
    /// </summary>
    public bool Elevated { get; init; }

    public Placement ToPlacement() => new(Piece, new Tile(At[0], At[1]), Level, (int)Facing, Mirrored);

    public static TrackPiece Of(Placement p) => new()
    {
        Piece = p.Piece,
        At = [p.At.Column, p.At.Row],
        Level = p.Level,
        Facing = TrackGrid.Turned(Compass.North, p.Rotation),
        Mirrored = p.Mirrored,
    };
}

/// <summary>
/// A track as its file holds it (M2-PLAN, "The model" and M2c): a format number, an ID and a name, the
/// grid's size and the placements. <see cref="Lay"/> puts it on the grid against a catalogue, says every
/// way it's unsound, and finds its route.
/// </summary>
/// <remarks>
/// <para>
/// <b>A track names its pieces and the catalogue says what they are</b> (M2-PLAN fact 7), so changing a
/// piece's shape changes every track that uses it, and a name the catalogue doesn't know is refused by
/// name, never dropped.
/// </para>
/// <para>
/// <b>The file is written to be read and edited by hand</b>, as the car's is: one placement a line,
/// unknown fields refused, and <see cref="Save"/> writes the same layout a person would, so a file written
/// by hand in that layout survives a load and a save unchanged, which is what the editor will do to it.
/// </para>
/// </remarks>
public sealed record Track
{
    /// <summary>
    /// The newest format this build reads. A file says which it's written in: 1 for a track on the plain,
    /// 2 for one that carries its own ground (M3-PLAN fact 8), 3 for a circuit (M3g), 4 for one with an elevated
    /// piece (PIECES-PLAN, "Elevated or on raised land"). <see cref="Save"/> writes the oldest it can, so a track on
    /// the plain reads in any build that reads tracks at all, and a build that has never heard of laps refuses a
    /// circuit rather than laying it wrongly, as one that has never heard of legs refuses an elevated road.
    /// </summary>
    public const int CurrentFormat = 4;

    /// <summary>The most laps a circuit may be run over.</summary>
    public const int MaxLaps = 99;

    /// <summary>How high a piece may be placed, in levels: 50 m, far above anything the plain needs.</summary>
    public const int MaxLevel = 20;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static readonly JsonSerializerOptions TextOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public int Format { get; init; } = CurrentFormat;

    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>Tiles a side. Only the one grid exists until the editor (M2-PLAN decision 6), and a file says so in case that changes.</summary>
    public int Size { get; init; } = TrackGrid.Size;

    public TrackPiece[] Pieces { get; init; } = [];

    /// <summary>
    /// The ground it's laid on, a seed and the terrain's dials, which make the same ground anywhere (M3-PLAN
    /// fact 8); null for the flat plain. With ground, pieces may sit below the plain's level.
    /// </summary>
    public TrackGround? Ground { get; init; }

    /// <summary>
    /// How many laps a run is: 0 for a sprint, start gate to finish; more for a circuit (M3g, decision 8),
    /// whose route comes back round to its start-finish line.
    /// </summary>
    public int Laps { get; init; }

    /// <summary>Whether it's a circuit: run in laps, round to where it started.</summary>
    public bool Circuit => Laps > 0;

    /// <summary>Whether any of its pieces is elevated, which only format 4 holds.</summary>
    public bool HasElevated => (Pieces ?? []).Any(p => p is { Elevated: true });

    /// <summary>The format a file of this track is written in: 4 with an elevated piece, 3 for a circuit, 2 if it carries ground, 1 if none of those.</summary>
    public int FormatNeeded => HasElevated ? 4 : Circuit ? 3 : Ground is null ? 1 : 2;

    /// <summary>Reads a track file, refusing what isn't one: not JSON, another format, or an unknown field or value.</summary>
    /// <remarks>Whether its pieces fit together is <see cref="Lay"/>'s question, which needs the catalogue.</remarks>
    /// <exception cref="InvalidDataException">Not a track file this build reads.</exception>
    public static Track Parse(string json)
    {
        // The format first, before the fields: a newer file may have fields this build has never heard of,
        // and "written by a newer Sandrail" is the useful thing to say about it.
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Not a track: the file isn't a JSON object.");
            }

            if (!document.RootElement.TryGetProperty("format", out JsonElement format))
            {
                throw new InvalidDataException($"Not a track: it has no format number (this build reads format {CurrentFormat}).");
            }

            if (format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out int number) || number < 1 || number > CurrentFormat)
            {
                string said = format.ToString();
                throw new InvalidDataException(format.ValueKind == JsonValueKind.Number && format.TryGetInt32(out int n) && n > CurrentFormat
                    ? $"The track is in format {n}, written by a newer Sandrail; this one reads format {CurrentFormat}."
                    : $"The track is in format {said}, and this build reads format {CurrentFormat}.");
            }
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Not a track: {e.Message}", e);
        }

        Track? track;
        try
        {
            track = JsonSerializer.Deserialize<Track>(json, Options);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Not a track: {e.Message}", e);
        }

        return track ?? throw new InvalidDataException("Not a track: the file is JSON null.");
    }

    /// <summary>Reads a track file and lays it, refusing it if it's unsound in any way and saying every way.</summary>
    /// <exception cref="InvalidDataException">Not a track file, or <see cref="LaidTrack.Problems"/>.</exception>
    public static LaidTrack Load(string json, PieceCatalogue catalogue)
    {
        LaidTrack laid = Parse(json).Lay(catalogue);
        if (laid.Problems.Count > 0)
        {
            string name = laid.Track.Id.Length > 0 ? laid.Track.Id : "without an id";
            throw new InvalidDataException($"Track {name} refused: " + string.Join("; ", laid.Problems));
        }

        return laid;
    }

    /// <summary>
    /// The track as a file: two-space indents and one placement a line, a level only when it isn't 0, and
    /// mirrored and elevated only when they are, which is how the game's own tracks are written by hand.
    /// </summary>
    public string Save()
    {
        var text = new StringBuilder();
        text.Append("{\n");
        text.Append(CultureInfo.InvariantCulture, $"  \"format\": {FormatNeeded},\n");
        text.Append(CultureInfo.InvariantCulture, $"  \"id\": {Quote(Id)},\n");
        text.Append(CultureInfo.InvariantCulture, $"  \"name\": {Quote(Name)},\n");
        text.Append(CultureInfo.InvariantCulture, $"  \"size\": {Size},\n");
        if (Ground is TrackGround ground)
        {
            text.Append(CultureInfo.InvariantCulture, $"  \"ground\": {JsonSerializer.Serialize(ground, GroundOptions)},\n");
        }

        if (Circuit)
        {
            text.Append(CultureInfo.InvariantCulture, $"  \"laps\": {Laps},\n");
        }

        if (Pieces.Length == 0)
        {
            text.Append("  \"pieces\": []\n");
        }
        else
        {
            text.Append("  \"pieces\": [\n");
            for (int i = 0; i < Pieces.Length; i++)
            {
                TrackPiece p = Pieces[i];
                text.Append(CultureInfo.InvariantCulture, $"    {{ \"piece\": {Quote(p.Piece)}, \"at\": [{string.Join(", ", p.At)}]");
                if (p.Level != 0)
                {
                    text.Append(CultureInfo.InvariantCulture, $", \"level\": {p.Level}");
                }

                text.Append(CultureInfo.InvariantCulture, $", \"facing\": \"{p.Facing.ToString().ToLowerInvariant()}\"");
                if (p.Mirrored)
                {
                    text.Append(", \"mirrored\": true");
                }

                if (p.Elevated)
                {
                    text.Append(", \"elevated\": true");
                }

                text.Append(i + 1 < Pieces.Length ? " },\n" : " }\n");
            }

            text.Append("  ]\n");
        }

        text.Append("}\n");
        return text.ToString();
    }

    /// <summary>
    /// Puts the track on the grid against a catalogue: every placement whose piece exists, every way the
    /// track is unsound, in words, and its route from the start to the finish.
    /// </summary>
    /// <param name="catalogue">What its pieces are.</param>
    /// <param name="holdBanks">
    /// Whether banked corners joined turning the same way keep their bank through the joint (BANKS-PLAN), as every track
    /// is driven. Only the generator asks for them flat, so its stunts are chosen on the road they always were (fact 8).
    /// </param>
    public LaidTrack Lay(PieceCatalogue catalogue, bool holdBanks = true) => new TrackLayer(this, catalogue, holdBanks).Lay();

    /// <summary>
    /// Which placements hold their bank at a joint, by their index in the file, and at which end (BANKS-PLAN): what
    /// <see cref="Lay"/> works out, without the rest of laying it. Empty on a track with no such joint.
    /// </summary>
    public IReadOnlyList<(int Piece, bool In, bool Out)> HeldBanks(PieceCatalogue catalogue) => new TrackLayer(this, catalogue, true).Held();

    private static string Quote(string text) => JsonSerializer.Serialize(text, TextOptions);

    /// <summary>The ground block on one line, camel-cased as the rest of the file is.</summary>
    private static readonly JsonSerializerOptions GroundOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}

/// <summary>
/// The ground a track is laid on (M3-PLAN fact 8): the seed and the terrain's dials, from which
/// <see cref="Generation.Terrain"/> makes the same heights on any machine, so a file needn't hold them.
/// </summary>
public sealed record TrackGround
{
    public ulong Seed { get; init; }

    public Generation.TerrainSettings Terrain { get; init; } = new();
}

/// <summary>
/// A track put on the grid: its pieces, what's wrong with it, and its route, the chain of pieces from the
/// start's way out to the finish's way in, which the racing line, the timer and the autodriver read
/// (M2-PLAN, "The model").
/// </summary>
public sealed class LaidTrack(Track track, IReadOnlyList<PlacedPiece> placed, IReadOnlyList<string> problems, IReadOnlyList<PlacedPiece> route)
{
    public Track Track { get; } = track;

    /// <summary>Every placement whose piece the catalogue has, in the file's order.</summary>
    public IReadOnlyList<PlacedPiece> Placed { get; } = placed;

    /// <summary>Every way the track is unsound, in words. Empty means it can be raced.</summary>
    public IReadOnlyList<string> Problems { get; } = problems;

    /// <summary>The pieces from the start to the finish in the order they're driven; empty unless the route is whole.</summary>
    public IReadOnlyList<PlacedPiece> Route { get; } = route;

    /// <summary>How far the route's road runs, start gate to finish, metres; a jump's gap isn't road.</summary>
    public float LengthM => Route.Sum(p => p.Road().Pieces.Sum(c => c.Length));

    private IReadOnlyList<Leg>? _legs;

    /// <summary>
    /// The legs under every piece on pillars (PIECES-PLAN, the model), each left out where it would stand on a
    /// road below, and one where two pieces' legs meet at a seam. Empty on a track that never crosses itself.
    /// </summary>
    public IReadOnlyList<Leg> Legs => _legs ??= FindLegs();

    private List<Leg> FindLegs()
    {
        var legs = new List<Leg>();
        foreach (PlacedPiece deck in Placed.Where(p => p.Pillars))
        {
            foreach (Leg leg in Stacking.Legs(deck, Placed))
            {
                if (!legs.Any(l => Vector3.DistanceSquared(l.Top, leg.Top) < 0.25f))
                {
                    legs.Add(leg);
                }
            }
        }

        return legs;
    }
}

/// <summary>The validation, written out one rule at a time (M2-PLAN, "The model": a track's refusals).</summary>
internal sealed class TrackLayer(Track track, PieceCatalogue catalogue, bool holdBanks)
{
    private readonly List<string> _problems = new();
    private readonly List<PlacedPiece> _placed = new();
    private readonly List<int> _index = new();
    private readonly Dictionary<Tile, List<int>> _owners = new();
    private readonly Dictionary<int, int> _next = new();

    /// <summary>The pieces with road under them, which go up on pillars.</summary>
    private readonly HashSet<int> _raised = new();

    public LaidTrack Lay()
    {
        Header();
        Place();
        Hold();
        Cover();
        Raise();
        Connect();
        List<PlacedPiece> route = Route();
        return new LaidTrack(track, _placed, _problems, route);
    }

    /// <summary>The placements that hold their bank at a joint, by index in the file: <see cref="Track.HeldBanks"/>.</summary>
    public List<(int Piece, bool In, bool Out)> Held()
    {
        Place();
        Hold();
        return Enumerable.Range(0, _placed.Count)
            .Where(k => _placed[k].HoldsBankIn || _placed[k].HoldsBankOut)
            .Select(k => (_index[k], _placed[k].HoldsBankIn, _placed[k].HoldsBankOut))
            .ToList();
    }

    /// <summary>How a message names a placement: its index in the file, its piece and its tile.</summary>
    private string Label(int k) => $"pieces[{_index[k]}] ({_placed[k].Def.Id} at {_placed[k].Placement.At})";

    private void Header()
    {
        if (track.Format is < 1 or > Track.CurrentFormat)
        {
            _problems.Add($"format is {track.Format}, and this build reads formats 1 to {Track.CurrentFormat}");
        }
        else if (track.Format == 1 && track.Ground is not null)
        {
            _problems.Add("a format 1 track has no ground; ground came with format 2");
        }
        else if (track.Format < 3 && track.Laps != 0)
        {
            _problems.Add($"a format {track.Format} track has no laps; laps came with format 3");
        }
        else if (track.Format < 4 && track.HasElevated)
        {
            _problems.Add($"a format {track.Format} track has no elevated pieces; they came with format 4");
        }

        if (track.Laps is < 0 or > Track.MaxLaps)
        {
            _problems.Add($"laps is {track.Laps}, and must be 0 for a sprint or 1 to {Track.MaxLaps} for a circuit");
        }

        if (track.Ground is TrackGround ground)
        {
            foreach (string problem in ground.Terrain.Problems())
            {
                _problems.Add($"ground.terrain: {problem}");
            }
        }

        int colon = track.Id.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || colon == track.Id.Length - 1)
        {
            _problems.Add($"id is \"{track.Id}\", and must be namespaced, like base:shakedown");
        }

        if (string.IsNullOrWhiteSpace(track.Name))
        {
            _problems.Add("name is empty");
        }

        if (track.Size != TrackGrid.Size)
        {
            _problems.Add($"size is {track.Size}, and the only grid there is is {TrackGrid.Size} tiles a side");
        }

        if (track.Pieces is null || track.Pieces.Length == 0)
        {
            _problems.Add("pieces is empty");
        }
    }

    /// <summary>Each placement against the catalogue: an unknown piece is refused by name.</summary>
    private void Place()
    {
        TrackPiece[] pieces = track.Pieces ?? [];
        for (int i = 0; i < pieces.Length; i++)
        {
            TrackPiece entry = pieces[i];
            if (entry is null || entry.At is null || entry.At.Length != 2)
            {
                _problems.Add($"pieces[{i}]: at must be [column, row]");
                continue;
            }

            // On the plain nothing goes below it; on ground of its own, a road follows the ground down.
            int lowest = track.Ground is null ? 0 : -Track.MaxLevel;
            if (entry.Level < lowest || entry.Level > Track.MaxLevel)
            {
                _problems.Add(track.Ground is null
                    ? $"pieces[{i}] ({entry.Piece} at ({entry.At[0]}, {entry.At[1]})): level is {entry.Level}, and must be from 0 (the plain) to {Track.MaxLevel}"
                    : $"pieces[{i}] ({entry.Piece} at ({entry.At[0]}, {entry.At[1]})): level is {entry.Level}, and must be from {lowest} to {Track.MaxLevel}");
            }

            PieceDef? def = catalogue.Find(entry.Piece);
            if (def is null)
            {
                _problems.Add($"pieces[{i}]: there's no piece called \"{entry.Piece}\"");
                continue;
            }

            // A loop or a corkscrew stands on a pad of its own (M3c), and legs under a road that turns over would stand on it.
            bool loops = Stacking.Loops(def);
            if (entry.Elevated && loops)
            {
                _problems.Add($"pieces[{i}] ({entry.Piece} at ({entry.At[0]}, {entry.At[1]})): is elevated, and a road that turns over stands on a pad of its own, never on legs");
            }

            _placed.Add(new PlacedPiece(def, entry.ToPlacement()) { Elevated = entry.Elevated && !loops });
            _index.Add(i);
        }
    }

    /// <summary>
    /// Every tile on the grid, and covered once at each height: two pieces may share a tile only one above the
    /// other, two levels clear (PIECES-PLAN, the model). One at the same height as another is refused as M2
    /// refused any two on a tile, and isn't counted as covering it.
    /// </summary>
    private void Cover()
    {
        for (int k = 0; k < _placed.Count; k++)
        {
            Tile? off = null;
            foreach (Tile tile in _placed[k].Tiles)
            {
                if (!TrackGrid.Contains(tile, track.Size))
                {
                    off ??= tile;
                }

                if (!_owners.TryGetValue(tile, out List<int>? owners))
                {
                    _owners[tile] = [k];
                    continue;
                }

                string? clash = null;
                bool overlap = false;
                foreach (int other in owners)
                {
                    Stack stack = Stacking.Of(_placed[other], _placed[k], tile);
                    if (!stack.Overlap)
                    {
                        _raised.Add(ReferenceEquals(stack.Upper, _placed[k]) ? k : other);
                    }

                    if (stack.Clear)
                    {
                        continue;
                    }

                    overlap = stack.Overlap;
                    clash = stack.Overlap
                        ? $"{Label(other)} and {Label(k)} both cover {tile}"
                        : Short(stack, ReferenceEquals(stack.Upper, _placed[k]) ? k : other, ReferenceEquals(stack.Upper, _placed[k]) ? other : k, tile);
                    break;
                }

                if (clash is not null)
                {
                    _problems.Add(clash);
                }

                if (!overlap)
                {
                    owners.Add(k);
                }
            }

            if (off is Tile t)
            {
                _problems.Add($"{Label(k)} covers {t}, off the {track.Size} × {track.Size} grid");
            }
        }
    }

    /// <summary>Why a road over another isn't high enough, in metres and levels.</summary>
    private string Short(Stack stack, int upper, int lower, Tile tile)
    {
        int levels = (int)MathF.Ceiling((Stacking.ClearanceM - stack.GapM) / TrackGrid.LevelM - 1e-3f);
        return $"{Label(upper)} crosses over {Label(lower)} at {tile} with {stack.GapM:0.0} m under it, and a crossing needs "
            + $"{Stacking.ClearanceM:0} m: {levels} level{(levels == 1 ? string.Empty : "s")} more between them";
    }

    /// <summary>
    /// Every piece with road under it goes up on pillars (PIECES-PLAN, the model), and every piece elevated in the file
    /// ("Elevated or on raised land"): a thin deck on legs.
    /// </summary>
    private void Raise()
    {
        for (int k = 0; k < _placed.Count; k++)
        {
            if (_raised.Contains(k) || _placed[k].Elevated)
            {
                _placed[k] = _placed[k].With(pillars: true);
            }
        }
    }

    /// <summary>
    /// The bank carried through every joint between two banked corners turning the same way (BANKS-PLAN, the model).
    /// A joint is found by connection, a road way out and the way in across its edge at its level, so it's found on a
    /// track still being built too, and a circuit's last piece into its first is one like any other. Done before the
    /// tiles are covered, so a crossing over a joint is measured with the bank it's driven with (fact 10).
    /// </summary>
    private void Hold()
    {
        if (!holdBanks)
        {
            return;
        }

        // Each way in, by its tile, the way into the piece across its edge, and its level; the first where two clash.
        var entered = new Dictionary<(Tile, Compass, int), int>();
        for (int k = 0; k < _placed.Count; k++)
        {
            WorldConnector into = _placed[k].In;
            if (into.Kind == ConnectorKind.Road)
            {
                entered.TryAdd((into.Tile, TrackGrid.Opposite(into.Facing), into.Level), k);
            }
        }

        var holdIn = new bool[_placed.Count];
        var holdOut = new bool[_placed.Count];
        for (int k = 0; k < _placed.Count; k++)
        {
            WorldConnector o = _placed[k].Out;
            if (o.Kind == ConnectorKind.Road
                && entered.TryGetValue((o.Beyond, o.Facing, o.Level), out int m)
                && m != k
                && _placed[k].CarriesBankInto(_placed[m]))
            {
                holdOut[k] = true;
                holdIn[m] = true;
            }
        }

        for (int k = 0; k < _placed.Count; k++)
        {
            if (holdIn[k] || holdOut[k])
            {
                _placed[k] = _placed[k].With(holdsBankIn: holdIn[k], holdsBankOut: holdOut[k]);
            }
        }
    }

    /// <summary>
    /// Of the pieces on a tile, the one entered across its edge from a way, at a level if one is; failing that, as
    /// on a tile of one piece, the first entered from there. Null if none is.
    /// </summary>
    private static int? Entered(Dictionary<(Tile, Compass), List<int>> entries, Tile tile, Compass way, int level, Func<int, int> levelOf)
    {
        if (!entries.TryGetValue((tile, way), out List<int>? found))
        {
            return null;
        }

        foreach (int e in found)
        {
            if (levelOf(e) == level)
            {
                return e;
            }
        }

        return found[0];
    }

    /// <summary>The piece covering a tile nearest a level: on a tile of one piece, that piece.</summary>
    private int Nearest(List<int> owners, int level)
    {
        int best = owners[0];
        foreach (int o in owners)
        {
            if (Math.Abs(_placed[o].In.Level - level) < Math.Abs(_placed[best].In.Level - level))
            {
                best = o;
            }
        }

        return best;
    }

    /// <summary>
    /// Every way out meets a way in, and every way in is met (M2-PLAN fact 6): road to road on the next
    /// tile at the same level, a lip to a landing straight ahead across empty tiles. A mismatch is said once,
    /// from the way out.
    /// </summary>
    private void Connect()
    {
        // Each piece's way in, by its tile and the way into the piece across that edge: more than one only where
        // pieces are stacked on a tile, each then found by its level (PIECES-PLAN fact 6).
        var entries = new Dictionary<(Tile, Compass), List<int>>();
        for (int k = 0; k < _placed.Count; k++)
        {
            WorldConnector into = _placed[k].In;
            (Tile, Compass) key = (into.Tile, TrackGrid.Opposite(into.Facing));
            if (entries.TryGetValue(key, out List<int>? list))
            {
                list.Add(k);
            }
            else
            {
                entries[key] = [k];
            }
        }

        // What each way out points at, and at what level: the next tile for road, the landing's tile for a lip.
        var arrivals = new Dictionary<(Tile, Compass), List<int>>();
        for (int k = 0; k < _placed.Count; k++)
        {
            WorldConnector o = _placed[k].Out;
            switch (o.Kind)
            {
                case ConnectorKind.Road:
                    Arrive(arrivals, (o.Beyond, o.Facing), o.Level);
                    MeetRoad(k, o, entries);
                    break;
                case ConnectorKind.Lip:
                    Arrive(arrivals, (o.Landing, o.Facing), o.Level);
                    MeetLanding(k, o, entries);
                    break;
            }
        }

        for (int m = 0; m < _placed.Count; m++)
        {
            WorldConnector into = _placed[m].In;
            (Tile, Compass) key = (into.Tile, TrackGrid.Opposite(into.Facing));

            // Something arrives where it's entered: at its level, where another piece is entered there too.
            if (into.Kind is ConnectorKind.Closed
                || (arrivals.TryGetValue(key, out List<int>? levels) && (entries[key].Count == 1 || levels.Contains(into.Level))))
            {
                continue;
            }

            if (into.Kind == ConnectorKind.Landing)
            {
                _problems.Add($"{Label(m)} is a landing that no jump comes down on");
                continue;
            }

            Tile behind = into.Tile.Step(into.Facing);
            _problems.Add(_owners.TryGetValue(behind, out List<int>? there)
                ? $"nothing leads into {Label(m)}: {Label(Nearest(there, into.Level))}, behind it, doesn't lead there"
                : $"nothing leads into {Label(m)}: the tile behind it, {behind}, is empty");
        }
    }

    private static void Arrive(Dictionary<(Tile, Compass), List<int>> arrivals, (Tile, Compass) key, int level)
    {
        if (arrivals.TryGetValue(key, out List<int>? levels))
        {
            levels.Add(level);
        }
        else
        {
            arrivals[key] = [level];
        }
    }

    private void MeetRoad(int k, WorldConnector o, Dictionary<(Tile, Compass), List<int>> entries)
    {
        Tile t = o.Beyond;
        if (!_owners.TryGetValue(t, out List<int>? owners))
        {
            _problems.Add(TrackGrid.Contains(t, track.Size)
                ? $"{Label(k)} leads onto empty ground at {t}"
                : $"{Label(k)} leads off the grid at {t}");
            return;
        }

        // On a tile of one piece, that piece; where pieces are stacked, the one entered from here at this level, or
        // failing that the one nearest its level.
        int? entered = Entered(entries, t, o.Facing, o.Level, e => _placed[e].In.Level);
        int m = entered is int e && owners.Contains(e) && _placed[e].In.Level == o.Level ? e : Nearest(owners, o.Level);
        if (entered != m)
        {
            _problems.Add($"{Label(k)} runs into {Label(m)} at {t}, which isn't entered from there");
            return;
        }

        WorldConnector into = _placed[m].In;
        if (into.Level != o.Level)
        {
            _problems.Add($"{Label(k)} leaves at level {o.Level}, and {Label(m)} is entered at level {into.Level}");
        }
        else if (into.Kind == ConnectorKind.Landing)
        {
            _problems.Add($"{Label(k)} runs onto {Label(m)}, a landing, which only a jump comes down on");
        }
        else if (into.Kind == ConnectorKind.Closed)
        {
            _problems.Add($"{Label(k)} runs into the back of {Label(m)}, which nothing leads into");
        }
        else
        {
            _next[k] = m;
        }
    }

    private void MeetLanding(int k, WorldConnector o, Dictionary<(Tile, Compass), List<int>> entries)
    {
        bool clear = true;
        for (int g = 1; g <= o.Gap; g++)
        {
            Tile t = o.Tile.Step(o.Facing, g);
            if (_owners.TryGetValue(t, out List<int>? inGap))
            {
                _problems.Add($"{Label(inGap[0])} is in the gap {Label(k)} jumps, at {t}");
                clear = false;
            }
        }

        Tile at = o.Landing;
        if (!_owners.TryGetValue(at, out List<int>? owners))
        {
            _problems.Add($"{Label(k)} jumps {o.Gap} tile{(o.Gap == 1 ? string.Empty : "s")} toward {at}, and there's no landing there");
            return;
        }

        int? entered = Entered(entries, at, o.Facing, o.Level, e => _placed[e].In.Level);
        int landing = entered is int e && owners.Contains(e) && _placed[e].In.Level == o.Level ? e : Nearest(owners, o.Level);
        WorldConnector into = _placed[landing].In;
        if (entered != landing || into.Kind != ConnectorKind.Landing)
        {
            _problems.Add($"{Label(k)} jumps toward {at}, and {Label(landing)} there isn't a landing facing it");
        }
        else if (into.Level != o.Level)
        {
            _problems.Add($"{Label(k)} lands at level {o.Level}, and {Label(landing)} is at level {into.Level}");
        }
        else if (clear)
        {
            _next[k] = landing;
        }
    }

    /// <summary>
    /// One start and one finish, and the chain of pieces from one to the other, which must be every piece:
    /// a checkpoint off it could never be passed in order, and anything else off it is road nobody drives.
    /// </summary>
    private List<PlacedPiece> Route()
    {
        if (track.Circuit)
        {
            return Lap();
        }

        List<int> lines = Gates(GateKind.StartFinish);
        if (lines.Count > 0)
        {
            _problems.Add($"{Label(lines[0])} is a start-finish line, which is for a circuit: a track with laps");
        }

        List<int> starts = Gates(GateKind.Start);
        List<int> finishes = Gates(GateKind.Finish);
        GateCount(starts, "start gate");
        GateCount(finishes, "finish gate");
        if (starts.Count != 1 || finishes.Count != 1)
        {
            return [];
        }

        var route = new List<int>();
        var seen = new HashSet<int>();
        int at = starts[0];
        while (true)
        {
            route.Add(at);
            seen.Add(at);
            if (_placed[at].Def.Out.Kind == ConnectorKind.Closed)
            {
                break;
            }

            if (!_next.TryGetValue(at, out int next))
            {
                _problems.Add($"there's no route from the start to the finish: it stops after {Label(at)}");
                return [];
            }

            if (seen.Contains(next))
            {
                _problems.Add($"the route from the start comes back round to {Label(next)} and never reaches the finish");
                return [];
            }

            at = next;
        }

        if (at != finishes[0])
        {
            _problems.Add($"the route from the start ends at {Label(at)}, not at the finish");
            return [];
        }

        return Whole(route, seen, "from the start to the finish");
    }

    /// <summary>
    /// A circuit's route (M3g): one start-finish line, no start or finish gate, and the chain of pieces from
    /// the line round and back into it, which must be every piece. The route begins at the line and ends at
    /// the piece that leads back into it.
    /// </summary>
    private List<PlacedPiece> Lap()
    {
        foreach ((GateKind gate, string what) in new[] { (GateKind.Start, "start gate"), (GateKind.Finish, "finish gate") })
        {
            List<int> found = Gates(gate);
            if (found.Count > 0)
            {
                _problems.Add($"{Label(found[0])} is a {what}, and a circuit starts and finishes at its start-finish line");
            }
        }

        List<int> lines = Gates(GateKind.StartFinish);
        GateCount(lines, "start-finish line");
        if (lines.Count != 1)
        {
            return [];
        }

        var route = new List<int>();
        var seen = new HashSet<int>();
        int at = lines[0];
        while (true)
        {
            route.Add(at);
            seen.Add(at);
            if (!_next.TryGetValue(at, out int next))
            {
                _problems.Add($"the circuit doesn't come back round to its start-finish line: it stops after {Label(at)}");
                return [];
            }

            if (next == lines[0])
            {
                break;
            }

            if (seen.Contains(next))
            {
                _problems.Add($"the circuit comes back round to {Label(next)} and never reaches its start-finish line");
                return [];
            }

            at = next;
        }

        return Whole(route, seen, "round the circuit");
    }

    /// <summary>The route if it's every piece and nothing else is wrong; what's off it said either way.</summary>
    private List<PlacedPiece> Whole(List<int> route, HashSet<int> seen, string where)
    {
        var off = Enumerable.Range(0, _placed.Count).Where(k => !seen.Contains(k)).ToList();
        foreach (int k in off.Where(k => _placed[k].Def.Gate == GateKind.Checkpoint))
        {
            _problems.Add($"{Label(k)} is a checkpoint off the route, which could never be passed in order");
        }

        var others = off.Where(k => _placed[k].Def.Gate != GateKind.Checkpoint).ToList();
        if (others.Count > 0)
        {
            string listed = string.Join(", ", others.Take(5).Select(Label)) + (others.Count > 5 ? $" and {others.Count - 5} more" : string.Empty);
            _problems.Add($"{others.Count} piece{(others.Count == 1 ? " isn't" : "s aren't")} on the route {where}: {listed}");
        }

        return _problems.Count == 0 ? route.Select(k => _placed[k]).ToList() : [];
    }

    private List<int> Gates(GateKind gate) => Enumerable.Range(0, _placed.Count).Where(k => _placed[k].Def.Gate == gate).ToList();

    private void GateCount(List<int> gates, string what)
    {
        if (gates.Count == 0)
        {
            _problems.Add($"there's no {what}");
        }
        else if (gates.Count > 1)
        {
            _problems.Add($"there are {gates.Count} {what}s ({string.Join(", ", gates.Select(Label))}), and a track has one");
        }
    }
}
