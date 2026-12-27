using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using Sandrail.Core.Tracks;
using Sandrail.Game.World;

namespace Sandrail.Game.Editor;

/// <summary>
/// The track editor (M5-PLAN, M5a and M5b): a camera above the grid, a cursor, the piece in hand shown where it
/// would go (see-through, green where it fits and red where it doesn't), the palette down the left, and the
/// track's problems listed as they stand, the pieces at fault tinted red. Every change goes through Core's
/// <see cref="TrackEditor"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Laying track onto the road's end</b> (decision 2, M5b): whenever the road has an open end, the cursor
/// waits there and the piece in hand snaps onto it, facing along the road, by <see cref="TrackEditor.Next"/>.
/// Enter lays it and the cursor moves on to the new end, like model railway track. After a jump's lip the
/// landing comes into hand by itself, and after the landing a straight. Backspace takes back the
/// road's last piece.
/// </para>
/// <para>
/// <b>The free cursor</b> does everything else: the arrows or the mouse move it, Q and E turn the piece, Page Up
/// and Page Down change its level. F goes back to the road's end; laying a piece anywhere goes to its end.
/// </para>
/// <para>
/// <b>The mouse</b> (decision 3): pointing moves the free cursor, a click places, a right click takes away, the
/// wheel picks the piece (Ctrl and the wheel zoom), and the palette's names are buttons.
/// </para>
/// <para>
/// <b>Elevated or on raised land</b> (PIECES-PLAN, his ask of 2026-11-30): a click, Enter or Space lays a piece
/// that stands clear of the ground on legs, and with Shift held raises the land to meet it instead; Shift and a click
/// on a laid road switches it. The status line says which the piece in hand will be, and it's drawn that way.
/// </para>
/// <para>
/// <b>Only what changed is built</b> (fact 3): a placed piece is built alone, in about a millisecond and a
/// half, and one taken away is freed; nothing else is touched.
/// </para>
/// </remarks>
public partial class EditorView : Node3D
{
    /// <summary>The pieces in the order the palette offers them: road first, then the stunts, then the gates.</summary>
    private static readonly string[] PaletteOrder =
    [
        "base:straight", "base:corner-30", "base:corner-50", "base:corner-30-banked", "base:corner-50-banked",
        "base:slope-up", "base:slope-down", "base:s-bend", "base:chicane",
        "base:launch-short", "base:launch-long", "base:landing", "base:loop",
        "base:start", "base:checkpoint", "base:finish", "base:start-finish",

        // Added since (PIECES-PLAN), after the starter set so its keys stay where they were.
        "base:slope-up-steep", "base:slope-down-steep", "base:corner-70", "base:corner-70-banked", "base:u-turn", "base:u-turn-banked",
        "base:hump", "base:tabletop", "base:straight-dirt", "base:straight-sand", "base:corner-50-steep",
        "base:corner-30-up", "base:corner-30-down", "base:corner-50-up", "base:corner-50-down", "base:corkscrew",
        "base:s-bend-wide",
    ];

    private static readonly Regex PieceIndex = new(@"pieces\[(\d+)\]", RegexOptions.Compiled);

    /// <summary>A piece as <see cref="Track.Lay"/> names it, "pieces[3] (base:corner-30 at (14, 13))".</summary>
    private static readonly Regex PieceLabel = new(@"pieces\[\d+\] \((?:base:)?([^ ]+) at (\(\d+, \d+\))\)", RegexOptions.Compiled);

    private readonly Dictionary<Placement, Node3D> _built = new();

    /// <summary>
    /// What each built piece was built as, of what Lay works out from its neighbours: on pillars, and holding its bank at
    /// either end (BANKS-PLAN). One is built again when that changes: a road laid under it or taken away, a banked corner
    /// joined to it or erased.
    /// </summary>
    private readonly Dictionary<Placement, (bool Pillars, bool HoldsIn, bool HoldsOut)> _builtAs = new();

    private static (bool, bool, bool) BuiltAs(PlacedPiece p) => (p.Pillars, p.HoldsBankIn, p.HoldsBankOut);

    /// <summary>The legs under the pieces on pillars, built again with every change: a handful of boxes.</summary>
    private Node3D? _legs;

    private readonly List<Button> _paletteButtons = new();
    private List<PieceDef> _palette = new();
    private Camera3D _camera = null!;
    private MeshInstance3D _cursorMark = null!;
    private Node3D? _hand;
    private Placement? _handShown;
    private bool _handShownFits;
    private bool _handShownLegs;

    /// <summary>How the piece in hand stands, kept for the placement, Shift and the track it was worked out on.</summary>
    private (Placement Hand, bool Shift, LaidTrack Laid, (bool Legs, string Words) Footing)? _footingOf;
    private Label _status = null!;
    private Label _problems = null!;
    private Label _note = null!;
    private double _noteLeft;
    private Tile _cursor = new(16, 16);
    private int _level;
    private int _turn;
    private bool _mirrored;
    private int _piece;

    private int _yaw;
    private float _zoom = 110.0f;
    private Vector3 _cameraAt;
    private bool _cameraPlaced;

    // The ground, on a seed's (M5d): the terrain before any bed, its looks with the bed, and the next bed being
    // worked out off the main thread, due a moment after the last change.
    private Sandrail.Core.Generation.Terrain? _bare;
    private Sandrail.Core.Generation.Terrain? _bedded;
    private readonly MeshInstance3D?[,] _squares = new MeshInstance3D?[Squares, Squares];
    private System.Threading.Tasks.Task<(Sandrail.Core.Generation.Terrain Bed, List<(int I, int J, TerrainView.MeshArrays Arrays)> Changed)>? _groundTask;

    /// <summary>The ground's looks are this many squares a side, each rebuilt only when its ground moves.</summary>
    private const int Squares = 8;

    /// <summary>Samples a square spans: 128 m.</summary>
    private const int SquareSamples = (Sandrail.Core.Generation.Terrain.Samples - 1) / Squares;
    private System.Diagnostics.Stopwatch? _groundClock;
    private bool _groundDirty;
    private double _groundDueIn;

    /// <summary>How long after the last change the ground starts to catch up, seconds.</summary>
    private const double GroundAfter = 0.5;

    /// <summary>On a seed's ground, how many levels above the ground under it the free cursor rides.</summary>
    private int _lift;

    // Saving (decision 6): the name being typed, and the frame typing ended, so the Esc that ends it isn't the menu's too.
    private PanelContainer _saveBox = null!;
    private LineEdit _saveName = null!;
    private ulong _typingEndedFrame = ulong.MaxValue;

    /// <summary>Whether a name is being typed, so Esc is the editor's (it cancels) and not the menu's.</summary>
    public bool Typing => _saveBox.Visible || _typingEndedFrame == Engine.GetProcessFrames();

    /// <summary>The point the view looks at; it follows the cursor only while <see cref="_followCursor"/>.</summary>
    private Vector3 _focus;

    /// <summary>Whether the view follows the cursor: after the keys move it, not after the mouse does.</summary>
    private bool _followCursor = true;

    /// <summary>Whether the middle button is held, dragging the view.</summary>
    private bool _dragging;

    /// <summary>Whether the cursor waits at the road's end (chain mode) rather than going where it's moved.</summary>
    private bool _atEnd;

    /// <summary>Which open end, of <see cref="TrackEditor.OpenEnds"/>, the cursor waits at.</summary>
    private int _endIndex = -1;

    private readonly StandardMaterial3D _fits = Glass(new Color(0.3f, 0.95f, 0.4f, 0.45f));
    private readonly StandardMaterial3D _blocked = Glass(new Color(1.0f, 0.25f, 0.2f, 0.45f));
    private readonly StandardMaterial3D _fault = Glass(new Color(1.0f, 0.15f, 0.1f, 0.35f));

    /// <summary>The track being edited and its history.</summary>
    public required TrackEditor Editor { get; init; }

    public required PieceCatalogue Catalogue { get; init; }

    /// <summary>Tab (M5c): a test drive from the piece on a tile; the view is kept in <see cref="EditorSession"/> for coming back.</summary>
    public System.Action<Tile, int>? TestDrive { get; init; }

    /// <summary>Where the view is now, for <see cref="EditorSession.State"/>.</summary>
    public EditorState Capture() => new(_cursor, _level, _turn, _mirrored, _piece, _yaw, _zoom, _atEnd, _endIndex, _cameraAt, _focus, _followCursor);

    /// <summary>
    /// Tab: a test drive from the piece the cursor is on; at the road's end, from the road's last piece; on empty
    /// ground, from the track's start (its start gate once it has one), so Tab always drives.
    /// </summary>
    private void Drive()
    {
        // Where roads cross, the piece nearest the cursor's level: Page Up and Down choose over or under.
        PlacedPiece? from = _atEnd && CurrentEnd is WorldConnector end ? Editor.PieceAt(end.Tile, end.Level)
            : Editor.PieceAt(_cursor, _level) is PlacedPiece under ? under
            : Editor.Laid.Route.Count > 0 ? Editor.Laid.Route[0]
            : Editor.Laid.Placed.Count > 0 ? Editor.Laid.Placed[0]
            : null;
        if (from is null || TestDrive is null)
        {
            Say("Lay a piece first: there's nothing to drive.", 3.0);
            return;
        }

        EditorSession.State = Capture();
        TestDrive(_atEnd || Editor.PieceAt(_cursor) is null ? from.Placement.At : _cursor, from.Placement.Level);
    }

    public override void _Ready()
    {
        _palette = PaletteOrder.Select(Catalogue.Find).OfType<PieceDef>()
            .Concat(Catalogue.All.Where(d => !PaletteOrder.Contains(d.Id))).ToList();

        _camera = new Camera3D { Current = true, Far = 3000.0f, Fov = 50.0f, PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off };
        AddChild(_camera);

        var tile = new PlaneMesh { Size = new Vector2(TrackGrid.TileM, TrackGrid.TileM) };
        _cursorMark = new MeshInstance3D { Mesh = tile, MaterialOverride = Glass(new Color(1.0f, 0.85f, 0.2f, 0.35f)) };
        AddChild(_cursorMark);

        BuildPanels();

        // On a seed's ground (M5d): the terrain as it is, and its bed under the pieces, built now, then caught up in
        // the background a moment after each change. Only its looks: the editor drives nothing, so no collider.
        if (Editor.BareGround is Sandrail.Core.Generation.Terrain bare)
        {
            // The editor's own, which it measures standing clear on (PIECES-PLAN, "Elevated or on raised land").
            _bare = bare;
            _bedded = Sandrail.Core.Generation.Bed.Lay(_bare, Editor.Laid.Placed);
            for (int i = 0; i < Squares; i++)
            {
                for (int j = 0; j < Squares; j++)
                {
                    ShowSquare(i, j, TerrainView.Arrays(_bedded, i * SquareSamples, j * SquareSamples, SquareSamples + 1));
                }
            }
        }

        // Start where the work is: the road's newest open end; on an empty grid, with a start gate in hand.
        if (Editor.OpenEnds().Count > 0)
        {
            GoToEnd(Editor.OpenEnds().Count - 1);
        }
        else if (Editor.Laid.Placed.Count > 0)
        {
            _cursor = Editor.Laid.Placed[0].Placement.At;
            _level = Editor.Laid.Placed[0].Placement.Level;
        }
        else
        {
            Pick(_palette.FindIndex(d => d.Id == "base:start"));
            _level = GroundLevel(_cursor);
        }

        // Back from a test drive: the view as it was left.
        if (EditorSession.State is EditorState was)
        {
            (_cursor, _level, _turn, _mirrored, _yaw, _zoom, _atEnd, _endIndex) = (was.Cursor, was.Level, was.Turn, was.Mirrored, was.Yaw, was.Zoom, was.AtEnd, was.EndIndex);
            Pick(was.Piece);
            _cameraAt = was.CameraAt;
            _focus = was.Focus;
            _followCursor = was.Follow;
            _cameraPlaced = true;
            EditorSession.State = null;
            Rebuild();
            Say("Back in the editor, as you left it.", 3.0);
            return;
        }

        _cursor = Clamped(_cursor);
        Rebuild();
        Say(Editor.Laid.Placed.Count == 0
            ? "An empty grid, a start gate in hand: Enter puts it down, then each piece goes onto the road's end."
            : "Enter lays the piece in hand onto the road's end. Arrows or the mouse move a free cursor; F comes back.", 7.0);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseMotion drag when _dragging:
                // The ground under the pointer follows it, as a map dragged by hand does.
                if (OnGround(drag.Position - drag.Relative) is Vector3 was && OnGround(drag.Position) is Vector3 now)
                {
                    _focus -= now - was;
                    _cameraAt -= now - was;
                }

                return;
            case InputEventMouseMotion motion when motion.Relative.Length() > 2.0f:
                // Over the piece in hand at the road's end, it stays there; anywhere else is the free cursor. The
                // view holds still under the mouse.
                if (Pointed(motion.Position) is Tile pointed && !(_atEnd && HandTiles().Contains(pointed)) && (pointed != _cursor || _atEnd))
                {
                    _followCursor = false;
                    GoFree();
                    _cursor = pointed;
                    FollowGround();
                }

                return;
            case InputEventMouseButton { ButtonIndex: MouseButton.Middle } middle:
                // The scroll button held and dragged moves the view (his ask, 2026-11-24).
                _dragging = middle.Pressed;
                _followCursor = false;
                GetViewport().SetInputAsHandled();
                return;
            case InputEventMouseButton { Pressed: true } click:
                _followCursor = false;
                Clicked(click);
                return;
            case InputEventKey { Pressed: true } key:
                // Tab may have started the scene again, taking this out of the tree: then there's no viewport to tell.
                if (Pressed(key) && IsInsideTree())
                {
                    GetViewport().SetInputAsHandled();
                }

                return;
        }
    }

    private void Clicked(InputEventMouseButton click)
    {
        bool zoom = click.CtrlPressed;
        switch (click.ButtonIndex)
        {
            case MouseButton.Left when Pointed(click.Position, out PlacedPiece? hit) is Tile at:
                // Shift and a click on a road that's laid switches it, elevated or on raised land (his ask, 2026-11-30).
                if (click.ShiftPressed && hit is not null)
                {
                    SwitchPiece(hit);
                    break;
                }

                // A click on the piece in hand at the road's end lays it there; anywhere else puts the free cursor
                // there first, where the tile just past an open end snaps the piece onto that end.
                if (!(_atEnd && HandTiles().Contains(at)))
                {
                    GoFree();
                    _cursor = at;
                    FollowGround();
                }

                PlaceHand(raiseLand: click.ShiftPressed);
                break;
            case MouseButton.Right when Pointed(click.Position) is Tile at:
                Act(Editor.Erase(at), "Taken away.");
                break;
            case MouseButton.WheelUp when zoom:
                _zoom = Math.Max(30.0f, _zoom / 1.15f);
                break;
            case MouseButton.WheelDown when zoom:
                _zoom = Math.Min(400.0f, _zoom * 1.15f);
                break;
            case MouseButton.WheelUp:
                Pick((_piece + _palette.Count - 1) % _palette.Count);
                break;
            case MouseButton.WheelDown:
                Pick((_piece + 1) % _palette.Count);
                break;
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    /// <summary>A key: true if the editor used it.</summary>
    private bool Pressed(InputEventKey key)
    {
        // The keys that move the cursor bring the view back to following it.
        if (key.Keycode is Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter or Key.KpEnter or Key.Space or Key.F or Key.N or Key.Backspace)
        {
            _followCursor = true;
        }

        Compass ahead = TrackGrid.Turned(Compass.North, _yaw);
        switch (key.Keycode)
        {
            case Key.Up:
                Move(ahead);
                break;
            case Key.Down:
                Move(TrackGrid.Opposite(ahead));
                break;
            case Key.Right:
                Move(TrackGrid.Turned(ahead, 1));
                break;
            case Key.Left:
                Move(TrackGrid.Turned(ahead, -1));
                break;
            case Key.F:
                if (Editor.OpenEnds().Count == 0)
                {
                    Say("The road has no open end to go back to.", 3.0);
                }
                else
                {
                    GoToEnd(Editor.OpenEnds().Count - 1);
                }

                break;
            case Key.N:
                int ends = Editor.OpenEnds().Count;
                if (ends > 1)
                {
                    GoToEnd(((_atEnd ? _endIndex : ends - 1) + 1) % ends);
                    Say($"Open end {_endIndex + 1} of {ends}.", 2.0);
                }

                break;
            case Key.Bracketleft:
                Pick((_piece + _palette.Count - 1) % _palette.Count);
                break;
            case Key.Bracketright:
                Pick((_piece + 1) % _palette.Count);
                break;
            case >= Key.Key1 and <= Key.Key9:
                Pick((int)(key.Keycode - Key.Key1));
                break;
            case Key.Q:
                Turn(-1);
                break;
            case Key.E:
                Turn(1);
                break;
            case Key.M:
                Mirror();
                break;
            case Key.Pageup:
                _level = Math.Min(Track.MaxLevel, _level + 1);
                _lift++;
                break;
            case Key.Pagedown:
                _level = Math.Max(Editor.Track.Ground is null ? 0 : -Track.MaxLevel, _level - 1);
                _lift--;
                break;
            case Key.S when key.CtrlPressed:
                StartSaving();
                break;
            case Key.L:
                NextLaps();
                break;
            case Key.Enter or Key.KpEnter or Key.Space:
                // Shift raises the land to meet the piece; with the free cursor on a laid road it can't go on, Shift
                // switches that road instead, as Shift and a click does.
                if (key.ShiftPressed && !Snapped && Hand().Why is not null && Editor.PieceAt(_cursor, _level) is PlacedPiece laid)
                {
                    SwitchPiece(laid);
                }
                else
                {
                    PlaceHand(raiseLand: key.ShiftPressed);
                }

                break;
            case Key.Backspace when _atEnd && CurrentEnd is WorldConnector end:
                // At the road's end, Backspace takes back the piece the road ends on.
                Act(Editor.Erase(end.Tile, end.Level), "Taken back.");
                break;
            case Key.Delete or Key.Backspace:
                // Where roads cross, the one nearest the cursor's level: Page Up and Down choose.
                Act(Editor.Erase(_cursor, _level), "Taken away.");
                break;
            case Key.Z when key.CtrlPressed:
                Act(Editor.Undo() ? null : "Nothing to undo.", "Undone.");
                break;
            case Key.Y when key.CtrlPressed:
                Act(Editor.Redo() ? null : "Nothing to redo.", "Redone.");
                break;
            case Key.C:
                _yaw = (_yaw + 1) % 4;
                break;
            case Key.Tab:
                Drive();
                break;
            case Key.Minus or Key.KpSubtract:
                _zoom = Math.Min(400.0f, _zoom * 1.25f);
                break;
            case Key.Equal or Key.KpAdd:
                _zoom = Math.Max(30.0f, _zoom / 1.25f);
                break;
            default:
                return false;
        }

        return true;
    }

    public override void _Process(double delta)
    {
        if (_noteLeft > 0.0)
        {
            _noteLeft -= delta;
            _note.Visible = _noteLeft > 0.0;
        }

        // At the road's end the cursor is where the piece in hand would go, so a free cursor starts from there.
        (Placement hand, string? why) = Hand();
        if (_atEnd)
        {
            _cursor = Clamped(hand.At);
            _level = hand.Level;
            _turn = hand.Rotation;
        }

        (bool legs, string stands) = Footing(hand, Input.IsKeyPressed(Key.Shift));
        ShowHand(hand, why is null, legs);
        CatchUpGround(delta);

        if (_saveBox.Visible && Input.IsActionJustPressed(Controls.Menu))
        {
            EndTyping("Not saved.");
        }
        Vector3 middle = TrackGrid.Middle(_cursor, _level).ToGodot();
        _cursorMark.Position = middle + new Vector3(0.0f, 0.05f, 0.0f);

        // The camera behind and above the point it looks at, gliding there. That point follows the cursor only when
        // the keys move it (the arrows, laying track by Enter): under the mouse the view holds still, so the ground
        // doesn't slide away from the pointer, and the middle button drags it (his ask, 2026-11-24).
        if (_followCursor)
        {
            _focus = middle;
        }

        Vector3 wanted = _focus + Behind();
        _cameraAt = _cameraPlaced ? _cameraAt.Lerp(wanted, 1.0f - MathF.Exp(-8.0f * (float)delta)) : wanted;
        _cameraPlaced = true;
        _camera.GlobalPosition = _cameraAt;
        _camera.LookAt(_cameraAt - Behind(), Vector3.Up);

        PieceDef def = _palette[_piece];
        string facing = TrackGrid.Turned(Compass.North, _turn).ToString().ToLowerInvariant();
        string where = _atEnd
            ? $"the road's end, {_cursor}, going {facing}, level {_level}{(Editor.OpenEnds().Count > 1 ? $" ({_endIndex + 1} of {Editor.OpenEnds().Count} ends)" : string.Empty)}"
            : $"{_cursor}, facing {facing}, level {_level}{Under(_cursor)}";
        _status.Text = $"EDITOR   {Editor.Track.Name}\n"
            + (Editor.Track.Circuit ? $"       A circuit of {Editor.Track.Laps} laps (L for more)" : "       A sprint")
            + (Editor.Track.Ground is TrackGround g ? $", on seed {g.Seed}'s ground{(_groundTask is not null || _groundDirty ? ", catching up" : string.Empty)}\n" : "\n")
            + $"PIECE  {def.Name}{Side(def)}\n"
            + (stands.Length > 0 ? $"STANDS {stands}\n" : string.Empty)
            + $"AT     {where}"
            + (why is null ? string.Empty : $"\n       {char.ToUpperInvariant(why[0])}{why[1..]}");
    }

    /// <summary>
    /// The piece in hand, where it would go, and why it can't if it can't: at the road's end, onto it; with the
    /// free cursor, on the cursor as turned. At an end a piece can't follow, it's shown there anyway, refused.
    /// </summary>
    private (Placement Placement, string? Why) Hand()
    {
        // At the road's end, or with the free cursor on the tile just past one (where a click lays the next piece,
        // 2026-11-24), the piece snaps onto that end.
        if ((_atEnd ? CurrentEnd : EndBefore(_cursor)) is WorldConnector end)
        {
            return Onto(end);
        }

        // Over the grid's edge it's moved back on, against the edge, rather than shown red (his report, 2026-11-30).
        Placement free = Editor.OntoTheGrid(new Placement(_palette[_piece].Id, _cursor, _level, _turn, _mirrored));
        return (free, Editor.Fits(free));
    }

    /// <summary>
    /// The piece in hand laid onto an open end; one that can't follow it is shown there anyway, refused. Against the grid's
    /// edge, a piece that would run off it going the way asked goes the other way if that fits (2026-11-30).
    /// </summary>
    private (Placement Placement, string? Why) Onto(WorldConnector end)
    {
        PieceDef def = _palette[_piece];
        if (Editor.NextOnTheGrid(end, def.Id, _mirrored, out string? cannot) is Placement next)
        {
            return (next, Editor.Fits(next));
        }

        return (new Placement(def.Id, First(end), end.Level, (int)end.Facing, _mirrored), cannot);
    }

    /// <summary>
    /// How the piece in hand will stand, and what the status line says of it (PIECES-PLAN, "Elevated or on raised land"):
    /// on legs over a road whatever's asked; where it stands clear of the ground, elevated on legs, or with Shift held on
    /// raised land; otherwise on the ground. Nothing to say of a loop, which stands on its own pad.
    /// </summary>
    private (bool Legs, string Words) Footing(Placement hand, bool shift)
    {
        if (_footingOf is { } kept && kept.Hand == hand && kept.Shift == shift && ReferenceEquals(kept.Laid, Editor.Laid))
        {
            return kept.Footing;
        }

        PieceDef def = Catalogue.Find(hand.Piece) ?? _palette[_piece];
        bool elevated = Editor.ElevatedWhenLaid(hand, raiseLand: shift);
        bool crosses = Editor.Crosses(hand);
        string words = Stacking.Loops(def) ? string.Empty
            : crosses ? "on legs, over the road below"
            : elevated ? "elevated, on legs  ·  hold Shift: on raised land"
            : Editor.StandsClear(hand) ? "on raised land  ·  let go of Shift: elevated, on legs"
            : "on the ground";
        (bool, string) footing = (crosses || elevated, words);
        _footingOf = (hand, shift, Editor.Laid, footing);
        return footing;
    }

    /// <summary>Shift and a click on a laid road (his ask, 2026-11-30): elevated to raised land or back, or why it can't be.</summary>
    private void SwitchPiece(PlacedPiece piece)
    {
        string? refused = Editor.Switch(piece.Placement);
        bool elevated = Editor.Laid.Placed.FirstOrDefault(p => p.Placement == piece.Placement)?.Elevated == true;
        string which = $"The {Short(piece.Def)} at {piece.Placement.At}";
        Act(refused, elevated ? $"{which} is elevated now, on legs." : $"{which} is on raised land now.");
    }

    /// <summary>The tile a piece laid onto an open end begins on: across the edge, or across a jump's gap.</summary>
    private static Tile First(WorldConnector end) => end.Kind == ConnectorKind.Lip ? end.Landing : end.Beyond;

    /// <summary>The open end whose next piece would begin on a tile, if there's one.</summary>
    private WorldConnector? EndBefore(Tile tile) => Editor.OpenEnds().Where(e => First(e) == tile).Cast<WorldConnector?>().FirstOrDefault();

    /// <summary>Whether the piece in hand is snapped onto an end (so Q and E turn it left and right) rather than free.</summary>
    private bool Snapped => _atEnd ? CurrentEnd is not null : EndBefore(_cursor) is not null;

    /// <summary>Which way the piece in hand goes, for one mirroring changes: ", turning right (Q: left)" for a corner snapped to the road.</summary>
    private string Side(PieceDef def)
    {
        if (!Mirrors(def))
        {
            return string.Empty;
        }

        // Snapped, the way it really goes: against the grid's edge that can be the other way from the one asked.
        bool mirrored = Snapped ? Hand().Placement.Mirrored : _mirrored;
        string way = IsCorner(def) ? (mirrored ? "turning left" : "turning right") : (mirrored ? "to the left" : "to the right");
        string only = Snapped && mirrored != _mirrored ? ", the only way on the grid" : string.Empty;
        return Snapped ? $", {way}{only} ({(mirrored ? "E: right" : "Q: left")})" : $", {way} (M: the other way)";
    }

    /// <summary>The tiles the piece in hand would cover.</summary>
    private IEnumerable<Tile> HandTiles() => new PlacedPiece(_palette[_piece], Hand().Placement).Tiles;

    /// <summary>
    /// Q and E (his report, 2026-11-24: corners were hard to turn the other way, "like there is no middle"). Snapped
    /// onto the road, the road sets the facing, so they choose the side: Q to the left, E to the right, for a piece
    /// mirroring changes. With the free cursor they turn the piece a quarter about its middle, so it spins in place
    /// rather than swinging round the tile it's entered from.
    /// </summary>
    private void Turn(int way)
    {
        PieceDef def = _palette[_piece];
        if (Snapped)
        {
            if (Mirrors(def))
            {
                _mirrored = way < 0;
                string asked = IsCorner(def) ? (way < 0 ? "Turning left" : "Turning right") : (way < 0 ? "To the left" : "To the right");
                Say(Hand().Placement.Mirrored == _mirrored ? $"{asked}." : $"{asked} would run off the grid: it goes the other way here.", 2.5);
            }
            else
            {
                Say($"The {Short(def)} goes the road's way; Q and E turn corners left and right.", 3.0);
            }

            return;
        }

        Keep(() => _turn = (_turn + way + 4) % 4);
    }

    /// <summary>M: the other way round; with the free cursor, about the piece's middle too.</summary>
    private void Mirror()
    {
        if (Snapped)
        {
            _mirrored = !_mirrored;
            return;
        }

        Keep(() => _mirrored = !_mirrored);
    }

    /// <summary>A change to the free piece in hand that keeps its middle where it was, moving the cursor to make up.</summary>
    private void Keep(System.Action change)
    {
        (float c0, float r0) = Middle(Hand().Placement);
        change();
        (float c1, float r1) = Middle(Hand().Placement);
        _cursor = Clamped(new Tile(_cursor.Column + (int)MathF.Round(c0 - c1), _cursor.Row + (int)MathF.Round(r0 - r1)));
    }

    /// <summary>The middle of a placement's tiles, in columns and rows.</summary>
    private (float Column, float Row) Middle(Placement p)
    {
        Tile[] tiles = new PlacedPiece(_palette[_piece], p).Tiles.ToArray();
        return ((float)tiles.Average(t => t.Column), (float)tiles.Average(t => t.Row));
    }

    /// <summary>The open end the cursor waits at, if it waits at one that's still open.</summary>
    private WorldConnector? CurrentEnd
    {
        get
        {
            IReadOnlyList<WorldConnector> ends = Editor.OpenEnds();
            if (ends.Count == 0)
            {
                return null;
            }

            _endIndex = Math.Clamp(_endIndex, 0, ends.Count - 1);
            return ends[_endIndex];
        }
    }

    private void GoToEnd(int index)
    {
        _atEnd = true;
        _endIndex = index;
    }

    /// <summary>
    /// Places the piece in hand, elevated if it stands clear of the ground, or with <paramref name="raiseLand"/> (Shift)
    /// on land raised to meet it; laid, the cursor goes on to its end if it has an open one.
    /// </summary>
    private void PlaceHand(bool raiseLand = false)
    {
        (Placement hand, string? why) = Hand();
        if (why is not null)
        {
            Say($"{char.ToUpperInvariant(why[0])}{why[1..]}.", 4.0);
            return;
        }

        bool elevated = Editor.ElevatedWhenLaid(hand, raiseLand);
        string how = elevated ? ", elevated" : raiseLand && Editor.StandsClear(hand) ? ", on raised land" : string.Empty;
        string? refused = Editor.Place(hand, elevated);
        if (refused is not null)
        {
            Act(refused, string.Empty);
            return;
        }

        // On to the end of what was just laid, if it leaves one open; after a lip, the landing in hand.
        PlacedPiece? laid = Editor.Laid.Placed.FirstOrDefault(p => p.Placement == hand);
        IReadOnlyList<WorldConnector> ends = Editor.OpenEnds();
        int index = laid is null ? -1 : ends.ToList().IndexOf(laid.Out);
        if (index >= 0)
        {
            GoToEnd(index);
        }
        else if (ends.Count > 0)
        {
            GoToEnd(ends.Count - 1);
        }
        else
        {
            _atEnd = false;
        }

        // After a lip, the landing in hand; after the landing, or the start gate, a straight.
        if (laid?.Out.Kind == ConnectorKind.Lip && _palette.FindIndex(d => d.Id == "base:landing") is int landing and >= 0)
        {
            Pick(landing);
        }
        else if (laid?.Def.In == ConnectorKind.Landing || laid?.Def.Id == "base:start")
        {
            Pick(0);
        }

        Rebuild();
        Changed();
        Say($"Laid the {Short(laid?.Def ?? _palette[_piece])}{how}.", 2.0);
    }

    private void Pick(int index)
    {
        if (index < 0 || index >= _palette.Count)
        {
            return;
        }

        _piece = index;
        for (int i = 0; i < _paletteButtons.Count; i++)
        {
            _paletteButtons[i].Modulate = i == _piece ? new Color(1.0f, 0.9f, 0.3f) : Colors.White;
        }
    }

    /// <summary>
    /// Once a frame on a seed's ground: a bed finished in the background shown, and a new one begun once the
    /// track has stood still for a moment. The bed and the mesh's arrays are worked out off the main thread;
    /// only handing them to Godot happens on it (fact 4).
    /// </summary>
    private void CatchUpGround(double delta)
    {
        if (_bare is null)
        {
            return;
        }

        if (_groundTask is { IsCompleted: true } done)
        {
            _groundTask = null;
            if (done.IsFaulted)
            {
                GD.PrintErr($"The ground couldn't catch up: {done.Exception?.GetBaseException().Message}");
            }
            else
            {
                double behind = _groundClock!.Elapsed.TotalMilliseconds;
                var swap = System.Diagnostics.Stopwatch.StartNew();
                foreach ((int i, int j, TerrainView.MeshArrays arrays) in done.Result.Changed)
                {
                    ShowSquare(i, j, arrays);
                }

                _bedded = done.Result.Bed;
                if (Editor.Laid.Legs.Count > 0)
                {
                    RefreshLegs();
                }

                GD.Print($"The editor's ground caught up: {behind:F0} ms in the background, {done.Result.Changed.Count} of {Squares * Squares} squares shown again in {swap.Elapsed.TotalMilliseconds:F1} ms");
            }
        }

        if (_groundDirty && _groundTask is null && (_groundDueIn -= delta) <= 0.0)
        {
            _groundDirty = false;
            IReadOnlyList<PlacedPiece> pieces = Editor.Laid.Placed;
            Sandrail.Core.Generation.Terrain bare = _bare;
            Sandrail.Core.Generation.Terrain before = _bedded!;
            _groundClock = System.Diagnostics.Stopwatch.StartNew();
            _groundTask = System.Threading.Tasks.Task.Run(() =>
            {
                Sandrail.Core.Generation.Terrain bed = Sandrail.Core.Generation.Bed.Lay(bare, pieces);
                var changed = new List<(int, int, TerrainView.MeshArrays)>();
                for (int i = 0; i < Squares; i++)
                {
                    for (int j = 0; j < Squares; j++)
                    {
                        if (SquareMoved(before, bed, i, j))
                        {
                            changed.Add((i, j, TerrainView.Arrays(bed, i * SquareSamples, j * SquareSamples, SquareSamples + 1)));
                        }
                    }
                }

                return (bed, changed);
            });
        }
    }

    /// <summary>Whether any of a square's ground (and the sample round it, which its edge's slope reads) moved.</summary>
    private static bool SquareMoved(Sandrail.Core.Generation.Terrain before, Sandrail.Core.Generation.Terrain after, int square, int squareJ)
    {
        for (int j = (squareJ * SquareSamples) - 1; j <= ((squareJ + 1) * SquareSamples) + 1; j++)
        {
            for (int i = (square * SquareSamples) - 1; i <= ((square + 1) * SquareSamples) + 1; i++)
            {
                if (before.At(i, j) != after.At(i, j))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>A square of the ground's looks, put in the place of the one before.</summary>
    private void ShowSquare(int i, int j, TerrainView.MeshArrays arrays)
    {
        MeshInstance3D square = TerrainView.Looks(arrays);
        AddChild(square);
        _squares[i, j]?.QueueFree();
        _squares[i, j] = square;
    }

    /// <summary>A change was made: the ground to catch up a moment from now, and a generated track renamed as edited (decision 6).</summary>
    private void Changed()
    {
        _groundDirty = _bare is not null;
        _groundDueIn = GroundAfter;
        if (Sandrail.Core.Generation.TrackCode.FromId(Editor.Track.Id) is Sandrail.Core.Generation.TrackCode code)
        {
            Editor.Rename($"user:seed-{code.Seed}-edited", $"Seed {code.Seed}, edited");
        }
    }

    /// <summary>The level of the ground under a tile's middle, on a seed's ground; 0 on the plain.</summary>
    private int GroundLevel(Tile tile)
    {
        if (_bare is null)
        {
            return 0;
        }

        System.Numerics.Vector3 middle = TrackGrid.Middle(tile, 0);
        return (int)MathF.Round((_bare.HeightAt(middle.X, middle.Z) - TrackGrid.Origin.Y) / TrackGrid.LevelM);
    }

    /// <summary>The free cursor, from the road's end if it was there: on a seed's ground, riding as far above the ground as it was.</summary>
    private void GoFree()
    {
        if (_atEnd && _bare is not null)
        {
            _lift = _level - GroundLevel(_cursor);
        }

        _atEnd = false;
    }

    /// <summary>The free cursor's level after a move: on a seed's ground, the ground's under it and the lift; on the plain, as it was.</summary>
    private void FollowGround()
    {
        if (_bare is not null)
        {
            _level = Math.Clamp(GroundLevel(_cursor) + _lift, -Track.MaxLevel, Track.MaxLevel);
        }
    }

    /// <summary>L: a circuit's laps, 1 to 9 and round again.</summary>
    private void NextLaps()
    {
        int laps = Editor.Track.Laps;
        Act(Editor.SetLaps(laps == 0 ? 1 : (laps % 9) + 1), $"{(laps % 9) + 1} laps.");
    }

    /// <summary>Ctrl+S: the name box, with a name in it to keep or type over.</summary>
    private void StartSaving()
    {
        _saveBox.Visible = true;
        _saveName.Text = DefaultName();
        _saveName.GrabFocus();
        _saveName.SelectAll();
    }

    /// <summary>The name a track is offered to be saved as: its own, unless it's still untitled.</summary>
    private string DefaultName()
    {
        if (Editor.Track.Name is { Length: > 0 } name && name != TrackEditor.Empty().Name)
        {
            return name;
        }

        for (int n = 1; ; n++)
        {
            string offered = n == 1 ? "My track" : $"My track {n}";
            if (!FileAccess.FileExists($"{TrackView.SavedPath}/{Slug(offered)}.json"))
            {
                return offered;
            }
        }
    }

    /// <summary>
    /// Saves the track under a name (decision 6): <c>user://tracks/&lt;name&gt;.json</c>, its ID <c>user:&lt;name&gt;</c>.
    /// An unfinished one saves too, and opens in the editor from the Load list.
    /// </summary>
    private void SaveAs(string typed)
    {
        string name = typed.Trim();
        if (name.Length == 0)
        {
            Say("A track needs a name to be saved under.", 3.0);
            return;
        }

        string slug = Slug(name);
        Editor.Rename($"user:{slug}", name);
        string path = $"{TrackView.SavedPath}/{slug}.json";
        DirAccess.MakeDirRecursiveAbsolute(TrackView.SavedPath);
        using (FileAccess? file = FileAccess.Open(path, FileAccess.ModeFlags.Write))
        {
            if (file is null)
            {
                EndTyping($"Couldn't save it: {FileAccess.GetOpenError()}.");
                return;
            }

            file.StoreString(Editor.Track.Save());
        }

        GD.Print($"Saved {Editor.Track.Id} to {ProjectSettings.GlobalizePath(path)}");
        EndTyping($"Saved as \"{name}\"{(Editor.Laid.Problems.Count > 0 ? ", unfinished: it opens in the editor from Load a track" : ": Load a track drives it")}.");
    }

    private void EndTyping(string said)
    {
        _saveBox.Visible = false;
        _saveName.ReleaseFocus();
        _typingEndedFrame = Engine.GetProcessFrames();
        Say(said, 5.0);
    }

    /// <summary>A name as a file and an ID: lower case, letters and digits, a dash for the rest.</summary>
    private static string Slug(string name)
    {
        string slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "track" : slug;
    }

    private void Move(Compass way)
    {
        GoFree();
        _cursor = Clamped(_cursor.Step(way));
        FollowGround();
    }

    /// <summary>Where the camera sits from the point it looks at: behind it the way the view faces, and above, by the zoom.</summary>
    private Vector3 Behind()
    {
        (int dc, int dr) = TrackGrid.Delta(TrackGrid.Turned(Compass.North, _yaw));
        return new Vector3(-dc * _zoom * 0.8f, _zoom * 0.9f, -dr * _zoom * 0.8f);
    }

    /// <summary>Where a point on the screen meets the level plane the view looks at, for dragging the view.</summary>
    private Vector3? OnGround(Vector2 screen)
    {
        Vector3 from = _camera.ProjectRayOrigin(screen);
        Vector3 ray = _camera.ProjectRayNormal(screen);
        return ray.Y < -1e-4f ? from + (ray * ((_focus.Y - from.Y) / ray.Y)) : null;
    }

    /// <summary>
    /// The tile the mouse points at: the first thing drawn along the pointer's line of sight, walked a metre at a time from
    /// the camera. That's the piece in hand where it's drawn, a road that's laid, or else the ground: on a seed's ground the
    /// ground as drawn (lifted with the free cursor's lift), on the plain the plane of the cursor's level, where a raised
    /// piece in hand is drawn. Past the grid's edge, the nearest tile on it, so the piece runs along the edge after the pointer.
    /// </summary>
    /// <remarks>
    /// His reports, 2026-11-30. Near the edge the piece wouldn't go to the pointer: on a seed's ground this read the plane
    /// of the cursor's level, metres above or below the ground there, a tile or two out, and nothing past the edge, where
    /// the ground drawn runs on 190 m. Read off the ground alone, the pointer then looked straight past the piece in hand
    /// at the road's end when it stood above the ground, so moving over it freed the cursor and the piece dropped off the
    /// road's end (*"I want this to happen but this happens, how do we get both?"*). Both are things drawn, so both count.
    /// </remarks>
    private Tile? Pointed(Vector2 screen) => Pointed(screen, out _);

    /// <summary><see cref="Pointed(Vector2)"/>, and the laid road the pointer's on, if it's on one rather than the piece in hand or the ground.</summary>
    private Tile? Pointed(Vector2 screen, out PlacedPiece? hit)
    {
        hit = null;
        Vector3 from = _camera.ProjectRayOrigin(screen);
        Vector3 ray = _camera.ProjectRayNormal(screen);
        if (ray.Y > -1e-4f)
        {
            return null;
        }

        Sandrail.Core.Generation.Terrain? ground = _bedded ?? _bare;
        float plane = TrackGrid.Middle(_cursor, _level).Y;
        float lift = !_atEnd && ground is not null ? _lift * TrackGrid.LevelM : 0.0f;
        Placement hand = Hand().Placement;
        var held = new PlacedPiece(_palette[_piece], hand);
        HashSet<Tile> handTiles = held.Tiles.ToHashSet();

        // Start the walk just above the highest anything stands: the camera is far above most of it.
        float top = TrackGrid.Origin.Y + ((Track.MaxLevel + 2) * TrackGrid.LevelM) + 60.0f;
        float t = from.Y > top ? (from.Y - top) / -ray.Y : 0.0f;
        for (float end = t + 3000.0f; t <= end; t += 1.0f)
        {
            Vector3 p = from + (ray * t);
            Tile tile = TileAt(p);
            if (TrackGrid.Contains(tile))
            {
                if (handTiles.Contains(tile) && OnRoad(SpanOf(held, hand, tile), p.Y))
                {
                    return tile;
                }

                foreach (PlacedPiece piece in Editor.PiecesAt(tile))
                {
                    if (OnRoad(SpanOf(piece, piece, tile), p.Y))
                    {
                        hit = piece;
                        return tile;
                    }
                }
            }

            if (p.Y <= (ground is null ? plane : ground.HeightAt(p.X, p.Z) + lift))
            {
                return Clamped(tile);
            }
        }

        return null;
    }

    /// <summary>The tile a point is over, on the grid or off it.</summary>
    private static Tile TileAt(Vector3 p)
    {
        System.Numerics.Vector3 o = TrackGrid.Origin;
        return new Tile((int)MathF.Floor((p.X - o.X) / TrackGrid.TileM), (int)MathF.Floor((p.Z - o.Z) / TrackGrid.TileM));
    }

    /// <summary>Whether a height over a tile is on a piece's road there: no higher than its top, nor below its slab.</summary>
    private static bool OnRoad(TileSpan span, float y) => span.Road && y <= span.HighM + 0.3f && y >= span.LowM - 1.5f;

    /// <summary>
    /// How high a piece's road runs over a tile, kept until the track changes: the pointer asks for each tile it crosses,
    /// every time it moves, and a long piece takes a few hundred samples to measure.
    /// </summary>
    private TileSpan SpanOf(PlacedPiece piece, object key, Tile tile)
    {
        if (!ReferenceEquals(_spansOf, Editor.Laid) || _spans.Count > 20_000)
        {
            _spans.Clear();
            _spansOf = Editor.Laid;
        }

        if (!_spans.TryGetValue((key, tile), out TileSpan span))
        {
            span = Stacking.Span(piece, tile);
            _spans[(key, tile)] = span;
        }

        return span;
    }

    private readonly Dictionary<(object Key, Tile Tile), TileSpan> _spans = new();
    private LaidTrack? _spansOf;

    private static Tile Clamped(Tile t) => new(Math.Clamp(t.Column, 0, TrackGrid.Size - 1), Math.Clamp(t.Row, 0, TrackGrid.Size - 1));

    private static bool IsCorner(PieceDef def) => def.Path.Any(s => s.Turn is not null);

    /// <summary>Whether mirroring a piece changes it: one that turns, loops, rolls or reaches to a side; a straight or a slope doesn't.</summary>
    private static bool Mirrors(PieceDef def) =>
        IsCorner(def) || def.Path.Any(s => s.TurnsOver()) || def.Tiles.Any(t => t[0] != 0) || def.Out.Tile[0] != 0;

    /// <summary>A piece's short name, its ID without the namespace: "corner-30".</summary>
    private static string Short(PieceDef def) => def.Id.StartsWith("base:", StringComparison.Ordinal) ? def.Id[5..] : def.Id;

    /// <summary>
    /// What the cursor's tile has on it, for the status line: the piece, or where roads cross, each with its level,
    /// top first, the one Delete would take marked.
    /// </summary>
    private string Under(Tile tile)
    {
        IReadOnlyList<PlacedPiece> there = Editor.PiecesAt(tile);
        if (there.Count == 0)
        {
            return string.Empty;
        }

        if (there.Count == 1)
        {
            return $", on the {Short(there[0].Def)}{(there[0].Elevated ? " (elevated)" : string.Empty)}";
        }

        PlacedPiece? nearest = Editor.PieceAt(tile, _level);
        return ", on " + string.Join(" over ", there.Reverse().Select(p =>
            $"the {Short(p.Def)} (level {p.Placement.Level}{(p.Elevated ? ", elevated" : string.Empty)}{(ReferenceEquals(p, nearest) ? ", Delete takes it" : string.Empty)})"));
    }

    /// <summary>A problem in the editor's words: "the corner-30 at (14, 13)" for the file's "pieces[3] (base:corner-30 at (14, 13))".</summary>
    private static string Plain(string problem)
    {
        string said = PieceLabel.Replace(problem, "the $1 at $2");
        return char.ToUpperInvariant(said[0]) + said[1..];
    }

    /// <summary>A change made, or refused: the track rebuilt where it changed, and a word on the result.</summary>
    private void Act(string? refused, string done)
    {
        if (refused is not null)
        {
            Say(char.ToUpperInvariant(refused[0]) + refused[1..] + ".", 4.0);
            return;
        }

        Rebuild();
        Changed();
        Say(done, 2.0);
    }

    /// <summary>The pieces as the track now has them: the gone freed, the new built, the faulty tinted; and the problems.</summary>
    private void Rebuild()
    {
        var now = Editor.Laid.Placed.ToDictionary(p => p.Placement);

        // Gone, or changed by its neighbours since it was built: up onto pillars or down off them (a road laid under it,
        // or taken away), or holding its bank at an end or no longer (a banked corner joined to it, or erased).
        foreach (Placement gone in _built.Keys.Where(k => !now.TryGetValue(k, out PlacedPiece? p) || BuiltAs(p) != _builtAs[k]).ToList())
        {
            _built[gone].QueueFree();
            _built.Remove(gone);
            _builtAs.Remove(gone);
        }

        foreach ((Placement p, PlacedPiece piece) in now)
        {
            if (!_built.ContainsKey(p))
            {
                Node3D node = TrackView.BuildOne(piece, _bare);
                AddChild(node);
                _built[p] = node;
                _builtAs[p] = BuiltAs(piece);
            }
        }

        RefreshLegs();

        // The pieces the problems name, by their place in the file, tinted red.
        var faulty = new HashSet<Placement>();
        foreach (string problem in Editor.Laid.Problems)
        {
            foreach (Match m in PieceIndex.Matches(problem))
            {
                int i = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (i < Editor.Track.Pieces.Length)
                {
                    faulty.Add(Editor.Track.Pieces[i].ToPlacement());
                }
            }
        }

        foreach ((Placement p, Node3D node) in _built)
        {
            foreach (MeshInstance3D mesh in node.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
            {
                mesh.MaterialOverlay = faulty.Contains(p) ? _fault : null;
            }
        }

        // An end taken away (by undo, or Backspace) moves the cursor to the end that's newest now.
        if (_atEnd && Editor.OpenEnds().Count > 0 && _endIndex >= Editor.OpenEnds().Count)
        {
            _endIndex = Editor.OpenEnds().Count - 1;
        }

        IReadOnlyList<string> problems = Editor.Laid.Problems;
        _problems.Text = problems.Count == 0
            ? "SOUND: it can be raced."
            : $"TO DO ({problems.Count})\n" + string.Join("\n", problems.Take(8).Select(p => "· " + Plain(p))) + (problems.Count > 8 ? $"\n· and {problems.Count - 8} more" : string.Empty);
        _problems.Modulate = problems.Count == 0 ? new Color(0.6f, 1.0f, 0.6f) : Colors.White;
        _handShown = null;
    }

    /// <summary>The legs under the decks, on the ground as it stands: the bed once it's caught up, else the bare ground or the plain.</summary>
    private void RefreshLegs()
    {
        _legs?.QueueFree();
        _legs = new Node3D { Name = "Legs under decks" };
        Sandrail.Core.Generation.Terrain? ground = _bedded ?? _bare;
        TrackView.BuildLegs(_legs, Editor.Laid.Legs, ground is null ? null : ground.HeightAt);
        AddChild(_legs);
    }

    /// <summary>The piece in hand where it would go, on legs if it would be, built again only when it moves or changes.</summary>
    private void ShowHand(Placement hand, bool fits, bool legs)
    {
        if (hand == _handShown && fits == _handShownFits && legs == _handShownLegs)
        {
            return;
        }

        _handShown = hand;
        _handShownFits = fits;
        _handShownLegs = legs;
        _hand?.QueueFree();
        var held = new PlacedPiece(_palette[_piece], hand) { Pillars = legs };
        _hand = TrackView.BuildOne(held, _bare);
        if (legs)
        {
            Sandrail.Core.Generation.Terrain? ground = _bedded ?? _bare;
            TrackView.BuildLegs(_hand, Stacking.Legs(held, Editor.Laid.Placed), ground is null ? null : ground.HeightAt);
        }
        foreach (CollisionObject3D body in _hand.FindChildren("*", "CollisionObject3D", true, false).OfType<CollisionObject3D>())
        {
            body.CollisionLayer = 0;
            body.CollisionMask = 0;
        }

        foreach (MeshInstance3D mesh in _hand.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            mesh.MaterialOverride = fits ? _fits : _blocked;
            mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        AddChild(_hand);
    }

    private void Say(string words, double seconds)
    {
        _note.Text = words;
        _note.Visible = true;
        _noteLeft = seconds;
    }

    private void BuildPanels()
    {
        var layer = new CanvasLayer { Layer = 5 };
        AddChild(layer);

        _status = Panel(layer, 18, new Vector2(24.0f, 20.0f));
        _problems = Panel(layer, 15, new Vector2(-24.0f, 20.0f), right: true);
        _problems.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _problems.CustomMinimumSize = new Vector2(520.0f, 0.0f);
        _note = Panel(layer, 18, new Vector2(24.0f, -114.0f), bottom: true);
        Label keys = Panel(layer, 15, new Vector2(24.0f, -20.0f), bottom: true);
        keys.Text = "Tab: drive it  ·  Ctrl+S: save  ·  Enter/click: lay, on legs where it stands clear of the ground  ·  Backspace: take back\n"
            + "Shift+Enter/click: lay on raised land  ·  Shift+click on a laid road: switch it, on legs or on raised land\n"
            + "wheel, [ ], 1-9: piece  ·  Q/E: left/right (free: turn)  ·  M: mirror  ·  F: road's end  ·  N: next end  ·  arrows/mouse: free cursor  ·  PgUp/PgDn: level\n"
            + "Del/right click: take away  ·  Ctrl+Z/Y: undo/redo  ·  L: laps  ·  scroll button held: drag the view  ·  Ctrl+wheel or -/+: zoom  ·  C: turn the view  ·  Esc: menu";

        // The name box for saving (decision 6), in the middle, hidden until Ctrl+S.
        _saveBox = new PanelContainer { Visible = false };
        _saveBox.SetAnchorsPreset(Control.LayoutPreset.Center);
        _saveBox.GrowHorizontal = Control.GrowDirection.Both;
        _saveBox.GrowVertical = Control.GrowDirection.Both;
        _saveBox.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.08f, 0.1f, 0.92f),
            ContentMarginLeft = 20.0f,
            ContentMarginRight = 20.0f,
            ContentMarginTop = 16.0f,
            ContentMarginBottom = 16.0f,
        });
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        var prompt = new Label { Text = "Save as" };
        prompt.AddThemeFontSizeOverride("font_size", 18);
        row.AddChild(prompt);
        _saveName = new LineEdit { CustomMinimumSize = new Vector2(320.0f, 0.0f), PlaceholderText = "a name for the track" };
        _saveName.AddThemeFontSizeOverride("font_size", 18);
        _saveName.TextSubmitted += SaveAs;
        row.AddChild(_saveName);
        var hint = new Label { Text = "Enter saves, Esc doesn't", Modulate = new Color(1.0f, 1.0f, 1.0f, 0.6f) };
        row.AddChild(hint);
        _saveBox.AddChild(row);
        layer.AddChild(_saveBox);

        // The palette down the left in two columns, a button a piece, the one in hand lit.
        var backing = new PanelContainer { OffsetLeft = 16.0f, OffsetTop = 162.0f };
        backing.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.06f, 0.08f, 0.6f),
            ContentMarginLeft = 6.0f,
            ContentMarginRight = 6.0f,
            ContentMarginTop = 4.0f,
            ContentMarginBottom = 4.0f,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
        });
        layer.AddChild(backing);
        var list = new GridContainer { Columns = 2 };
        list.AddThemeConstantOverride("v_separation", 0);
        list.AddThemeConstantOverride("h_separation", 6);
        backing.AddChild(list);
        for (int i = 0; i < _palette.Count; i++)
        {
            int index = i;
            var button = new Button
            {
                Text = $"{(i < 9 ? $"{i + 1} " : "   ")}{_palette[i].Name}",
                Flat = true,
                Alignment = HorizontalAlignment.Left,
                FocusMode = Control.FocusModeEnum.None,
            };
            button.AddThemeFontSizeOverride("font_size", 14);
            button.Pressed += () => Pick(index);
            list.AddChild(button);
            _paletteButtons.Add(button);
        }

        Pick(_piece);
    }

    private static Label Panel(CanvasLayer layer, int size, Vector2 offset, bool right = false, bool bottom = false)
    {
        var label = new Label
        {
            LabelSettings = new LabelSettings { FontSize = size, OutlineSize = 4, OutlineColor = new Color(0.0f, 0.0f, 0.0f, 0.85f) },
        };
        label.AnchorLeft = label.AnchorRight = right ? 1.0f : 0.0f;
        label.AnchorTop = label.AnchorBottom = bottom ? 1.0f : 0.0f;
        label.GrowHorizontal = right ? Control.GrowDirection.Begin : Control.GrowDirection.End;
        label.GrowVertical = bottom ? Control.GrowDirection.Begin : Control.GrowDirection.End;
        label.OffsetLeft = offset.X;
        label.OffsetRight = offset.X;
        label.OffsetTop = offset.Y;
        label.OffsetBottom = offset.Y;
        layer.AddChild(label);
        return label;
    }

    private static StandardMaterial3D Glass(Color colour) => new()
    {
        AlbedoColor = colour,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };
}
