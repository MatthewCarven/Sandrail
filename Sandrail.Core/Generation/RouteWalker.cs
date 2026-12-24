using System.Numerics;
using Sandrail.Core.Tracks;

namespace Sandrail.Core.Generation;

/// <summary>
/// A route as walked: its pieces in order at level 0, and how many levels apart its roads were drawn to be wherever it
/// crosses itself, in the order the crossings are made.
/// </summary>
internal sealed record Walk(List<Placement> Plan, IReadOnlyList<int> LevelsApart);

/// <summary>
/// Where a plan crosses itself (GENERATOR-2-PLAN fact 3): the piece that has the tile first and the one that comes back over
/// or under it, by their places in the plan. Worked out from the plan's tiles whenever it's wanted, since the levels turn
/// pairs of straights into slopes and every place after one moves up.
/// </summary>
internal readonly record struct Crossing(int First, int Second)
{
    /// <summary>The fewest levels between two level roads, one over the other: 5 m, less the deck's thickness, clears the 4 m a crossing needs.</summary>
    public const int LeastLevels = 2;

    public static List<Crossing> Of(List<Placement> plan, PieceCatalogue catalogue)
    {
        var owner = new Dictionary<Tile, int>();
        var crossings = new List<Crossing>();
        for (int k = 0; k < plan.Count; k++)
        {
            foreach (Tile tile in new PlacedPiece(catalogue.Find(plan[k].Piece)!, plan[k]).Tiles)
            {
                if (!owner.TryAdd(tile, k))
                {
                    crossings.Add(new Crossing(owner[tile], k));
                }
            }
        }

        return crossings;
    }

    /// <summary>Every piece that crosses another, over or under.</summary>
    public static HashSet<int> Pieces(IEnumerable<Crossing> crossings) => crossings.SelectMany(c => new[] { c.First, c.Second }).ToHashSet();
}

/// <summary>
/// The walk (see <see cref="TrackGenerator"/>), with backtracking. Each call of <see cref="Next"/> walks another route from
/// the same seed, so a route a later stage has no use for is thrown away and the next one asked for.
/// </summary>
/// <remarks>
/// <para>
/// <b>Version 2</b> (GENERATOR-2-PLAN, "The walk"): a straight may run over a tile that holds one plain straight going the
/// other way across, up to <see cref="RouteSettings.MostCrossings"/> times, on the seeds drawn to cross themselves; the 70 m corner, the U-turn and the wide S-bend
/// are moves too; every walk aims for a length of its own; and <b>the loop's place is a move</b>, two straights, an S-bend
/// and two straights, laid once a track (fact 11), since an S-bend met by luck mostly has a corner too soon after it.
/// </para>
/// <para>
/// <b>Each move is worked out once for each heading</b>, its tiles, its way out and its length, and the grid is kept as a
/// bit a tile, so asking whether home can still be reached, which was three quarters of the walk's time, is a flood fill a
/// row at a time.
/// </para>
/// </remarks>
internal sealed class RouteWalker
{
    private const int Size = TrackGrid.Size;

    /// <summary>Moves tried in one attempt before it's begun again from another start.</summary>
    private const int PlacementsPerAttempt = 800;

    /// <summary>The most attempts in all, over every route asked for.</summary>
    private const int MostAttempts = 400;

    private enum Move
    {
        Straight1,
        Straight2,
        Straight3,
        Straight5,
        Corner30Left,
        Corner30Right,
        Corner50Left,
        Corner50Right,
        Corner70Left,
        Corner70Right,
        UTurnLeft,
        UTurnRight,
        SBendLeft,
        SBendRight,
        WideSBendLeft,
        WideSBendRight,
        Chicane,

        // Laid once a track, and never on the way home: a run-up, the plain road a stunt can take the place of, and road after it.
        LoopRunLeft,
        LoopRunRight,
        CorkscrewRunLeft,
        CorkscrewRunRight,
    }

    private static readonly Move[] Moves = Enum.GetValues<Move>();

    /// <summary>Starting weights, there to be tuned: straights most, corners next, the rest for variety.</summary>
    private static float BaseWeight(Move move) => move switch
    {
        Move.Straight1 => 0.8f,
        Move.Straight2 => 1.0f,
        Move.Straight3 => 0.6f,

        // Room for a jump, which five straights in a line rarely were by luck once there were more kinds of corner.
        Move.Straight5 => 0.3f,
        Move.Corner30Left or Move.Corner30Right => 0.5f,
        Move.Corner50Left or Move.Corner50Right => 0.45f,
        Move.Corner70Left or Move.Corner70Right => 0.35f,
        Move.UTurnLeft or Move.UTurnRight => 0.15f,
        Move.SBendLeft or Move.SBendRight => 0.2f,
        Move.WideSBendLeft or Move.WideSBendRight => 0.08f,
        Move.Chicane => 0.12f,
        _ => 1.0f,
    };

    private static bool IsRun(Move move) => move >= Move.LoopRunLeft;

    private static bool Turns(Move move) => move > Move.Straight5 && !IsRun(move);

    /// <summary>Straights either side of the loop's S-bend, and of the corkscrew's.</summary>
    private const int RunStraights = 2;

    /// <summary>How much a move's own road could climb over it, metres, before the ground across it counts against it.</summary>
    private static float Climbs(Move move) => move switch
    {
        Move.Straight1 => TrackGrid.LevelM / 2.0f,
        Move.Straight2 => TrackGrid.LevelM,
        Move.Straight3 or Move.Straight5 => TrackGrid.LevelM * 2.0f,
        Move.Corner30Left or Move.Corner30Right => TrackGrid.LevelM,
        Move.Corner50Left or Move.Corner50Right => TrackGrid.LevelM * 2.0f,
        _ when IsRun(move) => TrackGrid.LevelM,
        _ => 0.0f,
    };

    /// <summary>A move facing one way: its pieces and tiles from the cursor's tile, and where it leaves the road.</summary>
    private sealed class Shape
    {
        public required (string Piece, int Columns, int Rows, bool Mirrored)[] Pieces { get; init; }

        /// <summary>Each tile it covers, and whether it's a plain straight's, which may run over another road.</summary>
        public required (int Columns, int Rows, bool Straight)[] Tiles { get; init; }

        public required int OutColumns { get; init; }

        public required int OutRows { get; init; }

        public required Compass Facing { get; init; }

        public required float LengthM { get; init; }
    }

    private sealed class Step
    {
        public required Tile Cursor { get; init; }

        public required Compass Heading { get; init; }

        public required float Length { get; init; }

        /// <summary>The move that arrives here, and where it was laid from: undone when this is. Null at the start.</summary>
        public Shape? Laid { get; init; }

        public Tile From { get; init; }

        public Compass FromHeading { get; init; }

        public int Crossings { get; init; }

        public bool HasLoopRun { get; init; }

        public bool HasCorkscrewRun { get; init; }

        public List<Move> Order { get; set; } = [];

        public int Next { get; set; }

        /// <summary>On a circuit, whether the search for the way home has been tried from here.</summary>
        public bool CloseTried { get; set; }
    }

    /// <summary>A circuit's line stands at least this many tiles in from every edge, so the lap has room all round.</summary>
    private const int Inset = 8;

    /// <summary>The most moves the search for the way home tries (M3g, "the close").</summary>
    private const int CloseDepth = 4;

    /// <summary>About how far one move takes the cursor toward home, tiles: what lets the search give up early.</summary>
    private const int MoveReach = 4;

    /// <summary>How long a window each walk's own length is given, metres above the least it aims for.</summary>
    private const float WindowM = 500.0f;

    private readonly RouteSettings _settings;
    private readonly bool _circuit;
    private readonly int _mostCrossings;
    private readonly Shape[,] _shapes = new Shape[Enum.GetValues<Move>().Length, 4];

    /// <summary>The ground's height at the middle of every tile.</summary>
    private readonly float[] _ground = new float[Size * Size];

    // The grid: how many roads a tile holds, and whether the one there is a plain straight alone, by the way it runs. As
    // bits too, a row a word, for the flood fill.
    private readonly byte[] _roads = new byte[Size * Size];
    private readonly byte[] _along = new byte[Size * Size];
    private readonly uint[] _taken = new uint[Size];
    private readonly uint[] _northSouth = new uint[Size];
    private readonly uint[] _eastWest = new uint[Size];

    private const byte NorthSouth = 1;
    private const byte EastWest = 2;

    private ulong _state;
    private Tile _line;
    private Tile _home;
    private Compass _lineHeading;
    private Compass _finish;
    private float _minM;
    private float _maxM;
    private bool _wantsCorkscrew;

    public RouteWalker(ulong seed, RouteSettings settings, Terrain terrain, PieceCatalogue catalogue, bool circuit)
    {
        _state = seed;
        _settings = settings;
        _circuit = circuit;

        // Whether this track crosses itself at all, drawn once for the seed (GENERATOR-2-PLAN decision 2): however much a
        // crossing weighed, the chance of one came up on only 58% of tracks, so a walk that should have one and hasn't isn't kept.
        _mostCrossings = Hash64.ToUnitFloat(Draw()) < settings.CrossingShare ? settings.MostCrossings : 0;
        foreach (Move move in Moves)
        {
            for (int h = 0; h < 4; h++)
            {
                _shapes[(int)move, h] = Lay(move, (Compass)h, catalogue);
            }
        }

        for (int row = 0; row < Size; row++)
        {
            for (int column = 0; column < Size; column++)
            {
                Vector3 m = TrackGrid.Middle(new Tile(column, row), 0);
                _ground[(row * Size) + column] = terrain.HeightAt(m.X, m.Z);
            }
        }
    }

    public int Attempts { get; private set; }

    public int Backtracks { get; private set; }

    public int Placements { get; private set; }

    /// <summary>The next route from the seed; null when the attempts have run out.</summary>
    public Walk? Next()
    {
        while (Attempts < MostAttempts)
        {
            Attempts++;
            if (Attempt() is (List<Placement> plan, int crossings) && (crossings > 0 || _mostCrossings == 0))
            {
                // How far apart the roads are at each crossing (his go 2 to 8 levels, usually 4 or more): two at least, some taller.
                var apart = new int[_mostCrossings];
                for (int k = 0; k < apart.Length; k++)
                {
                    float u = Hash64.ToUnitFloat(Draw());
                    apart[k] = u < 1.0f - _settings.TallShare ? 2 : u < 1.0f - (_settings.TallShare * 0.4f) ? 3 : 4;
                }

                return new Walk(plan, apart);
            }
        }

        return null;
    }

    /// <summary>
    /// One attempt. <b>A sprint</b> starts at a gate on one edge and is done when it reaches the opposite edge heading out of
    /// the grid, long enough. <b>A circuit</b> (M3g) starts at a line well inside the grid, turns for home about halfway
    /// round its lap, and from every place it reaches near home searches the last few moves for a run that comes in behind
    /// the line facing along it.
    /// </summary>
    private (List<Placement> Plan, int Crossings)? Attempt()
    {
        Array.Clear(_roads);
        Array.Clear(_along);
        Array.Clear(_taken);
        Array.Clear(_northSouth);
        Array.Clear(_eastWest);

        // A length of its own (GENERATOR-2-PLAN fact 4): left to the whole range, a lap closes as soon as it's allowed to.
        (float low, float high) = _circuit ? (_settings.MinLapM, _settings.MaxLapM) : (_settings.MinLengthM, _settings.MaxLengthM);
        _minM = low + (MathF.Max(0.0f, high - low - (WindowM * 0.5f)) * Hash64.ToUnitFloat(Draw()));
        _maxM = MathF.Min(high, _minM + WindowM);
        _wantsCorkscrew = Hash64.ToUnitFloat(Draw()) < _settings.CorkscrewShare;

        Tile first;
        Compass heading;
        string gate;
        if (_circuit)
        {
            _lineHeading = heading = (Compass)(Draw() % 4);
            _line = first = new Tile(Inset + (int)(Draw() % (Size - (2 * Inset))), Inset + (int)(Draw() % (Size - (2 * Inset))));
            _home = _line.Step(TrackGrid.Opposite(_lineHeading));
            gate = "base:start-finish";
        }
        else
        {
            _finish = heading = (Compass)(Draw() % 4);
            first = EdgeTile(TrackGrid.Opposite(_finish), 3 + (int)(Draw() % (Size - 6)));
            gate = "base:start";
        }

        // The gate, and a straight to pull away on, which nothing crosses.
        var opening = new List<Placement>
        {
            new(gate, first, 0, (int)heading, false),
            new("base:straight", first.Step(heading), 0, (int)heading, false),
        };
        Hold(first);
        Hold(first.Step(heading));
        if (_circuit)
        {
            // The tile behind the line is held for the way home: only the close may lay road on it.
            Hold(_home);
        }

        var stack = new List<Step> { new() { Cursor = first.Step(heading, 2), Heading = heading, Length = 2.0f * TrackGrid.TileM } };
        stack[0].Order = Options(stack[0]);
        int tried = 0;
        while (stack.Count > 0 && tried < PlacementsPerAttempt)
        {
            Step here = stack[^1];
            if (!_circuit && Distance(here.Cursor) == 0 && here.Heading == _finish && here.Length >= _minM && Free(here.Cursor))
            {
                return ([.. opening, .. stack.SelectMany(Laid), new Placement("base:finish", here.Cursor, 0, (int)here.Heading, false)], here.Crossings);
            }

            if (_circuit && !here.CloseTried)
            {
                here.CloseTried = true;
                if (Close(here) is List<Placement> closing)
                {
                    return ([.. opening, .. stack.SelectMany(Laid), .. closing], here.Crossings);
                }
            }

            if (here.Next >= here.Order.Count)
            {
                if (here.Laid is not null)
                {
                    Take(here.Laid, here.From, here.FromHeading, false);
                }

                stack.RemoveAt(stack.Count - 1);
                Backtracks++;
                continue;
            }

            Move move = here.Order[here.Next++];
            Shape shape = _shapes[(int)move, (int)here.Heading];
            Fits(shape, here.Cursor, here.Heading, null, false, out int crossings);
            Take(shape, here.Cursor, here.Heading, true);
            var next = new Step
            {
                Cursor = Out(shape, here.Cursor),
                Heading = shape.Facing,
                Length = here.Length + shape.LengthM,
                Laid = shape,
                From = here.Cursor,
                FromHeading = here.Heading,
                Crossings = here.Crossings + crossings,
                HasLoopRun = here.HasLoopRun || move is Move.LoopRunLeft or Move.LoopRunRight,
                HasCorkscrewRun = here.HasCorkscrewRun || move is Move.CorkscrewRunLeft or Move.CorkscrewRunRight,
            };
            next.Order = Options(next);
            stack.Add(next);
            tried++;
            Placements++;
        }

        return null;
    }

    private static IEnumerable<Placement> Laid(Step step) => step.Laid is null ? [] : Placed(step.Laid, step.From, step.FromHeading);

    private static IEnumerable<Placement> Placed(Shape shape, Tile at, Compass heading) =>
        shape.Pieces.Select(p => new Placement(p.Piece, new Tile(at.Column + p.Columns, at.Row + p.Rows), 0, (int)heading, p.Mirrored));

    private static Tile Out(Shape shape, Tile at) => new(at.Column + shape.OutColumns, at.Row + shape.OutRows);

    /// <summary>
    /// The way home from a place on a circuit's walk: up to <see cref="CloseDepth"/> moves on free tiles (the one behind the
    /// line included) that come in behind the line facing along it, the lap's length in its window. Moves are tried in a
    /// fixed order, straights first; null if none fits.
    /// </summary>
    private List<Placement>? Close(Step from)
    {
        int reach = Manhattan(from.Cursor, _line);
        if (reach > MoveReach * CloseDepth || from.Length + (reach * TrackGrid.TileM) > _maxM || from.Length + (CloseDepth * 110.0f) < _minM)
        {
            return null;
        }

        var path = new List<(Shape Shape, Tile At, Compass Heading)>();
        uint[] tiles = new uint[Size];
        return Search(from.Cursor, from.Heading, from.Length, 0)
            ? path.SelectMany(p => Placed(p.Shape, p.At, p.Heading)).ToList()
            : null;

        bool Search(Tile cursor, Compass heading, float length, int depth)
        {
            if (cursor == _line && heading == _lineHeading)
            {
                return length >= _minM && length <= _maxM;
            }

            if (depth == CloseDepth || Manhattan(cursor, _line) > MoveReach * (CloseDepth - depth))
            {
                return false;
            }

            foreach (Move move in Moves)
            {
                if (IsRun(move))
                {
                    continue;
                }

                Shape shape = _shapes[(int)move, (int)heading];
                if (length + shape.LengthM > _maxM || !Fits(shape, cursor, heading, tiles, true, out int crossings) || crossings > 0)
                {
                    continue;
                }

                path.Add((shape, cursor, heading));
                Mark(tiles, shape, cursor, true);
                if (Search(Out(shape, cursor), shape.Facing, length + shape.LengthM, depth + 1))
                {
                    return true;
                }

                path.RemoveAt(path.Count - 1);
                Mark(tiles, shape, cursor, false);
            }

            return false;
        }
    }

    private static int Manhattan(Tile a, Tile b) => Math.Abs(a.Column - b.Column) + Math.Abs(a.Row - b.Row);

    /// <summary>The moves that fit from here, in the order to try them: drawn by weight, without putting any back.</summary>
    private List<Move> Options(Step step)
    {
        if (step.Length > _maxM || !TrackGrid.Contains(step.Cursor))
        {
            return [];
        }

        var weighted = new List<(Move Move, float Weight)>();
        uint[] taking = new uint[Size];
        foreach (Move move in Moves)
        {
            if ((move is Move.LoopRunLeft or Move.LoopRunRight && step.HasLoopRun)
                || (move is Move.CorkscrewRunLeft or Move.CorkscrewRunRight && (step.HasCorkscrewRun || !_wantsCorkscrew)))
            {
                continue;
            }

            Shape shape = _shapes[(int)move, (int)step.Heading];
            if (!Fits(shape, step.Cursor, step.Heading, null, false, out int crossings) || step.Crossings + crossings > _mostCrossings)
            {
                continue;
            }

            // Where it comes out must be free, or a road the next move can run over.
            Tile cursor = Out(shape, step.Cursor);
            bool more = step.Crossings + crossings < _mostCrossings;
            if (!TrackGrid.Contains(cursor) || !(Free(cursor) || (more && Over(cursor, shape.Facing))))
            {
                continue;
            }

            Array.Clear(taking);
            Mark(taking, shape, step.Cursor, true);
            if ((taking[cursor.Row] & (1u << cursor.Column)) != 0 || !Reachable(cursor, taking, more))
            {
                continue;
            }

            float weight = BaseWeight(move) * (Turns(move) ? _settings.Turniness : 1.0f);
            weight *= MathF.Exp(Pull(step) * (Distance(step.Cursor) - Distance(cursor)));
            weight *= GroundFactor(move, shape, step.Cursor);
            if (crossings > 0)
            {
                weight *= _settings.CrossingWeight;
            }

            weighted.Add((move, weight));
        }

        var order = new List<Move>();
        while (weighted.Count > 0)
        {
            float pick = Hash64.ToUnitFloat(Draw()) * weighted.Sum(w => w.Weight);
            int k = 0;
            while (k < weighted.Count - 1 && pick >= weighted[k].Weight)
            {
                pick -= weighted[k].Weight;
                k++;
            }

            order.Add(weighted[k].Move);
            weighted.RemoveAt(k);
        }

        return order;
    }

    /// <summary>
    /// How hard a step toward the finish is favoured, per tile of progress: away from it while the straight
    /// line home is shorter than the road still owed, gently toward it in between, and hard toward it once the
    /// road is running long. A circuit goes out from its line with a gentle push away for the first half of its lap.
    /// </summary>
    private float Pull(Step step)
    {
        float home = (Distance(step.Cursor) + 1) * TrackGrid.TileM;
        bool owed = home < (_minM - step.Length) * 0.8f;
        bool late = step.Length + (home * 1.6f) > _maxM;
        return _circuit
            ? step.Length < _minM * 0.45f ? -0.15f : owed ? -0.05f : late ? 0.8f : 0.3f
            : owed ? -0.2f : late ? 0.8f : 0.25f;
    }

    /// <summary>
    /// Favour ground the road can follow (M3-PLAN fact 2): how far the ground rises and falls across the middles of the
    /// tiles a step covers, beyond what its own road could climb over them, costs it weight.
    /// </summary>
    private float GroundFactor(Move move, Shape shape, Tile at)
    {
        float low = float.PositiveInfinity;
        float high = float.NegativeInfinity;
        foreach ((int columns, int rows, _) in shape.Tiles)
        {
            float h = _ground[((at.Row + rows) * Size) + at.Column + columns];
            low = MathF.Min(low, h);
            high = MathF.Max(high, h);
        }

        return MathF.Exp(-MathF.Max(0.0f, high - low - Climbs(move) - 1.0f) / _settings.GroundSoftM);
    }

    /// <summary>A move facing a way, from its pieces in the catalogue.</summary>
    private static Shape Lay(Move move, Compass heading, PieceCatalogue catalogue)
    {
        // Laid in the middle of a grid big enough not to matter: only the steps from its first tile are kept.
        var at = new Tile(0, 0);
        var pieces = new List<Placement>();
        Compass facing = heading;
        void Add(string piece, bool mirrored = false)
        {
            var p = new Placement(piece, at, 0, (int)facing, mirrored);
            pieces.Add(p);
            WorldConnector o = new PlacedPiece(catalogue.Find(piece)!, p).Out;
            at = o.Beyond;
            facing = o.Facing;
        }

        void Run(string bend, bool mirrored)
        {
            for (int k = 0; k < RunStraights; k++)
            {
                Add("base:straight");
            }

            Add(bend, mirrored);
            for (int k = 0; k < RunStraights; k++)
            {
                Add("base:straight");
            }
        }

        switch (move)
        {
            case Move.Straight1 or Move.Straight2 or Move.Straight3 or Move.Straight5:
                for (int k = 0; k < (move == Move.Straight5 ? 5 : 1 + (move - Move.Straight1)); k++)
                {
                    Add("base:straight");
                }

                break;
            case Move.Corner30Left or Move.Corner30Right:
                Add("base:corner-30", move == Move.Corner30Left);
                break;
            case Move.Corner50Left or Move.Corner50Right:
                Add("base:corner-50", move == Move.Corner50Left);
                break;
            case Move.Corner70Left or Move.Corner70Right:
                Add("base:corner-70", move == Move.Corner70Left);
                break;
            case Move.UTurnLeft or Move.UTurnRight:
                Add("base:u-turn", move == Move.UTurnLeft);
                break;
            case Move.SBendLeft or Move.SBendRight:
                Add("base:s-bend", move == Move.SBendLeft);
                break;
            case Move.WideSBendLeft or Move.WideSBendRight:
                Add("base:s-bend-wide", move == Move.WideSBendLeft);
                break;
            case Move.LoopRunLeft or Move.LoopRunRight:
                Run("base:s-bend", move == Move.LoopRunLeft);
                break;
            case Move.CorkscrewRunLeft or Move.CorkscrewRunRight:
                Run("base:s-bend-wide", move == Move.CorkscrewRunLeft);
                break;
            default:
                Add("base:chicane");
                break;
        }

        return new Shape
        {
            Pieces = pieces.Select(p => (p.Piece, p.At.Column, p.At.Row, p.Mirrored)).ToArray(),
            Tiles = pieces.SelectMany(p => new PlacedPiece(catalogue.Find(p.Piece)!, p).Tiles.Select(t => (t.Column, t.Row, p.Piece == "base:straight"))).ToArray(),
            OutColumns = at.Column,
            OutRows = at.Row,
            Facing = facing,
            LengthM = pieces.Sum(p => TrackGenerator.RoadLength(catalogue, p)),
        };
    }

    /// <summary>
    /// Whether a move's tiles are free, or, for a straight's, hold one plain straight it can run over; counting those. On
    /// the way home the tile behind the line is free too, and <paramref name="also"/> is what the search has laid so far.
    /// </summary>
    private bool Fits(Shape shape, Tile at, Compass heading, uint[]? also, bool home, out int crossings)
    {
        crossings = 0;
        foreach ((int columns, int rows, bool straight) in shape.Tiles)
        {
            var t = new Tile(at.Column + columns, at.Row + rows);
            if (!TrackGrid.Contains(t) || (also is not null && (also[t.Row] & (1u << t.Column)) != 0))
            {
                return false;
            }

            if (Free(t) || (home && t == _home))
            {
                continue;
            }

            if (!straight || !Over(t, heading))
            {
                return false;
            }

            crossings++;
        }

        return true;
    }

    /// <summary>
    /// Whether the finish edge, or a circuit's way home, can be reached over free tiles from a cursor with some tiles about
    /// to be taken, hopping one road that runs across the way where another crossing is still allowed.
    /// </summary>
    private bool Reachable(Tile from, uint[] taking, bool crossings)
    {
        Span<uint> free = stackalloc uint[Size];
        Span<uint> goal = stackalloc uint[Size];
        Span<uint> seen = stackalloc uint[Size];
        seen.Clear();
        goal.Clear();
        for (int r = 0; r < Size; r++)
        {
            free[r] = ~(_taken[r] | taking[r]);
        }

        if (_circuit)
        {
            goal[_home.Row] = 1u << _home.Column;
            foreach (Compass way in Ways)
            {
                Tile t = _home.Step(way);
                if (TrackGrid.Contains(t))
                {
                    goal[t.Row] |= 1u << t.Column;
                }
            }
        }
        else
        {
            for (int r = 0; r < Size; r++)
            {
                goal[r] = _finish switch
                {
                    Compass.North => r == 0 ? uint.MaxValue : 0u,
                    Compass.South => r == Size - 1 ? uint.MaxValue : 0u,
                    Compass.East => 1u << (Size - 1),
                    _ => 1u,
                };
            }
        }

        // A bit a column: a step east is a shift up. Down the rows and back up them until nothing more is reached.
        seen[from.Row] = 1u << from.Column;
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int pass = 0; pass < 2 * Size; pass++)
            {
                int r = pass < Size ? pass : (2 * Size) - 1 - pass;
                uint now = seen[r];
                uint reached = now | (free[r] & ((r > 0 ? seen[r - 1] : 0u) | (r < Size - 1 ? seen[r + 1] : 0u)));
                if (crossings)
                {
                    // North or south over a road running east and west.
                    reached |= free[r] & ((r > 1 ? seen[r - 2] & _eastWest[r - 1] : 0u) | (r < Size - 2 ? seen[r + 2] & _eastWest[r + 1] : 0u));
                }

                while (true)
                {
                    uint wider = reached | (free[r] & ((reached << 1) | (reached >> 1)));
                    if (crossings)
                    {
                        wider |= free[r] & ((((reached << 1) & _northSouth[r]) << 1) | (((reached >> 1) & _northSouth[r]) >> 1));
                    }

                    if (wider == reached)
                    {
                        break;
                    }

                    reached = wider;
                }

                if ((reached & goal[r]) != 0)
                {
                    return true;
                }

                if (reached != now)
                {
                    seen[r] = reached;
                    changed = true;
                }
            }
        }

        return false;
    }

    private static readonly Compass[] Ways = [Compass.North, Compass.East, Compass.South, Compass.West];

    private static void Mark(uint[] tiles, Shape shape, Tile at, bool on)
    {
        foreach ((int columns, int rows, _) in shape.Tiles)
        {
            uint bit = 1u << (at.Column + columns);
            tiles[at.Row + rows] = on ? tiles[at.Row + rows] | bit : tiles[at.Row + rows] & ~bit;
        }
    }

    /// <summary>A tile nothing may be laid on or over.</summary>
    private void Hold(Tile t)
    {
        _roads[Index(t)] = 1;
        _taken[t.Row] |= 1u << t.Column;
    }

    private void Take(Shape shape, Tile at, Compass heading, bool on)
    {
        foreach ((int columns, int rows, bool straight) in shape.Tiles)
        {
            var t = new Tile(at.Column + columns, at.Row + rows);
            int i = Index(t);
            if (on)
            {
                // The way the first road there runs is remembered while a second is over it, for when that's taken up again.
                if (_roads[i]++ == 0)
                {
                    _along[i] = straight ? Along(heading) : (byte)0;
                }
            }
            else if (--_roads[i] == 0)
            {
                _along[i] = 0;
            }

            uint bit = 1u << t.Column;
            _taken[t.Row] = _roads[i] > 0 ? _taken[t.Row] | bit : _taken[t.Row] & ~bit;
            bool alone = _roads[i] == 1;
            _northSouth[t.Row] = alone && _along[i] == NorthSouth ? _northSouth[t.Row] | bit : _northSouth[t.Row] & ~bit;
            _eastWest[t.Row] = alone && _along[i] == EastWest ? _eastWest[t.Row] | bit : _eastWest[t.Row] & ~bit;
        }
    }

    private static byte Along(Compass heading) => heading is Compass.North or Compass.South ? NorthSouth : EastWest;

    private bool Free(Tile t) => TrackGrid.Contains(t) && _roads[Index(t)] == 0;

    /// <summary>A tile a straight going a way may run over: one road on it, a plain straight, running across.</summary>
    private bool Over(Tile t, Compass heading) =>
        TrackGrid.Contains(t) && _roads[Index(t)] == 1 && _along[Index(t)] != 0 && _along[Index(t)] != Along(heading);

    private static int Index(Tile t) => (t.Row * Size) + t.Column;

    /// <summary>Tiles from here to the finish edge, along the way out; on a circuit, to the tile behind its line.</summary>
    private int Distance(Tile t) => _circuit ? Manhattan(t, _home) : _finish switch
    {
        Compass.North => t.Row,
        Compass.South => Size - 1 - t.Row,
        Compass.East => Size - 1 - t.Column,
        _ => t.Column,
    };

    /// <summary>A tile on one edge of the grid, some way along it.</summary>
    private static Tile EdgeTile(Compass edge, int along) => edge switch
    {
        Compass.North => new Tile(along, 0),
        Compass.South => new Tile(along, Size - 1),
        Compass.East => new Tile(Size - 1, along),
        _ => new Tile(0, along),
    };

    /// <summary>The next number from the route's seed: splitmix64's step and <see cref="Hash64.Mix"/>.</summary>
    private ulong Draw()
    {
        _state += 0x9E3779B97F4A7C15UL;
        return Hash64.Mix(_state);
    }
}
