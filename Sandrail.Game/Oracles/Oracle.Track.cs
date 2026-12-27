using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sandrail.Core.Driving;
using Sandrail.Core.Pieces;
using Sandrail.Core.Profiles;
using Sandrail.Core.Tracks;
using Sandrail.Game.Cars;
using Sandrail.Game.World;

namespace Sandrail.Game.Oracles;

/// <summary>
/// M2d's oracle: the autodriver drives a track from its start gate to its finish, timed as the game times
/// him (M2-PLAN, M2d): the first "proof that a track can be finished" (PLAN suggestion 4), which M3 will
/// need for every track it generates.
/// </summary>
/// <remarks>
/// It prints the time and the splits, each jump's speed at the lip and where it came down, the loop, and
/// where the wheels left the road; or, if it doesn't finish, exactly where and why it stopped. There's no
/// auto-respawn here: a crash is reported as a crash.
/// </remarks>
public partial class Oracle
{
    /// <summary>
    /// How long a drive may take, game seconds. Two laps of 3 km at 70% take about four and a half minutes, and three of his
    /// longest, 4 km, about nine (it was 300 until generator version 2).
    /// </summary>
    private const float TrackLimitS = 600.0f;

    public const string TrackDrive = "track";

    /// <summary>The track the track oracle drives; null elsewhere.</summary>
    public LaidTrack? Course { get; init; }

    public static bool NeedsTrack(string kind) => kind is TrackDrive or GhostDrive;

    /// <summary>How long the car may go without getting a metre further before it's called stuck.</summary>
    private const float StuckSeconds = 8.0f;

    private RacingLine? _courseLine;
    private Autodriver? _courseDriver;
    private RaceTimer? _courseTimer;
    private IReadOnlyList<int> _courseOwner = [];

    /// <summary>The profile's meter (PROFILE-PLAN, P1): top speed, the worst slide, time off the road piece by piece.</summary>
    private RunMeter? _courseMeter;
    private float _courseFurthest;
    private float _courseFurthestAt;
    private float _courseTippedFor;
    private readonly List<string> _courseNotes = new();
    private readonly HashSet<int> _courseMissed = new();

    // The jump in flight: its lip's piece, the lip speed, and whether the car has left the ground yet.
    private int? _jumpFrom;
    private float _jumpLipSpeed;
    private bool _jumpUp;

    // The loop being driven: its piece, the speed in, the slowest upside down.
    private int? _loopAt;
    private float _loopIn;
    private float _loopSlowest;
    private bool _loopOver;

    private float? _lowestGround;

    // Round a circuit: the laps the line's distance has started again, and where it was last tick.
    private int _courseRounds;
    private float _courseLastAlong;

    /// <summary>
    /// The lowest the ground goes: 0 on the plain, the deepest hollow on generated ground. "Fell off the
    /// world" is measured from here; from the plain, seed 6's road through a hollow 6 m down read as a fall
    /// (2026-11-23).
    /// </summary>
    private float LowestGround => _lowestGround ??= MathF.Min(0.0f, Ground?.Heights.Min() ?? 0.0f);

    private void RunTrack()
    {
        LaidTrack track = Course!;
        if (_courseDriver is null)
        {
            _courseLine = track.RouteLine(Car.Spec);
            _courseDriver = new Autodriver(_courseLine, Car.Spec, Caution);
            _courseTimer = new RaceTimer(track.Gates());
            _courseTimer.Arm();
            _courseOwner = track.RouteRoad().Owner;
            _courseMeter = new RunMeter(track.Route.Count, GameClock.TicksPerSecond);
        }

        // Settled on its springs first, as the other oracles start.
        if (Time < 0.5f)
        {
            Car.Driver = default;
            return;
        }

        RacingLine line = _courseLine!;
        Basis basis = Car.GlobalBasis;
        Vector3 forward = (-basis.Z).Normalized();
        Vector3 up = basis.Y.Normalized();
        bool airborne = Car.GroundedCount == 0;
        DriveCommand cmd = _courseDriver.Drive(
            Car.GlobalPosition.ToCore(), forward.ToCore(), up.ToCore(), Car.LinearVelocity.ToCore(), -Car.AngularVelocity.Dot(up), airborne);
        Car.Driver = new DriverInput { Throttle = cmd.Throttle, Brake = cmd.Brake, Steer = cmd.Steer };
        TraceTick(_courseDriver, line, cmd);

        RaceTimer timer = _courseTimer!;
        if (timer.Armed && cmd.Throttle > 0.0f)
        {
            timer.Go(Time);
            if (Kind == GhostDrive)
            {
                StartGhost();
            }
        }

        RaceEvent passed = timer.Update(Car.GlobalPosition.ToCore(), Time);
        if (passed.Kind == RaceEventKind.OutOfOrder)
        {
            _courseMissed.Add(passed.Gate);
        }

        int index = _courseDriver.Index;
        int piece = _courseOwner[line.PieceAt(index)];
        PlacedPiece here = track.Route[piece];
        float speed = Car.LinearVelocity.Length();

        // Progress, for calling it stuck: a metre further along the route within the time allowed. Round a
        // circuit (M3g) the line's distance starts again at the line each lap, so the laps gone round count too.
        float raw = line.DistanceAt(index);
        if (line.Closed && raw < _courseLastAlong - (line.Length / 2.0f))
        {
            _courseRounds++;
        }
        else if (line.Closed && raw > _courseLastAlong + (line.Length / 2.0f))
        {
            _courseRounds--;
        }

        _courseLastAlong = raw;
        float along = (_courseRounds * line.Length) + raw;
        if (along > _courseFurthest + 1.0f)
        {
            _courseFurthest = along;
            _courseFurthestAt = Time;
        }

        // Measured from the clock's start, as a run of his or a profile is.
        if (!timer.Armed)
        {
            int lap = track.Track.Circuit ? timer.Passed / Math.Max(1, track.GatesPerLap()) : 0;
            _courseMeter!.Tick(MeterRead.Of(Car, line, index, here, piece, lap, along));
        }

        WatchJumps(track, piece, airborne);
        WatchLoop(track, piece, speed, up);

        bool tipped = up.Y < 0.342f && _loopAt is null;
        _courseTippedFor = tipped ? _courseTippedFor + (1.0f / GameClock.TicksPerSecond) : 0.0f;

        // The ghost oracle records the run, and keeps going past the finish to the snapshot after it.
        if (Kind == GhostDrive)
        {
            WatchGhost(here, piece, airborne, timer.Finished);
            if (timer.Finished && !GhostDone)
            {
                return;
            }
        }

        if (timer.Finished)
        {
            FinishTrack(track, $"FINISHED in {Clock(timer.Elapsed(Time))}", timer);
        }
        else if (Car.GlobalPosition.Y < LowestGround - 5.0f)
        {
            FinishTrack(track, $"DIDN'T FINISH: fell off the world {Where(track, piece, along)}", timer);
        }
        else if (_courseTippedFor > 3.0f)
        {
            FinishTrack(track, $"DIDN'T FINISH: tipped over {Where(track, piece, along)}", timer);
        }
        else if (Time - _courseFurthestAt > StuckSeconds)
        {
            FinishTrack(track, $"DIDN'T FINISH: stuck for {StuckSeconds:F0} s {Where(track, piece, along)}", timer);
        }
        else if (Time > TrackLimitS)
        {
            FinishTrack(track, $"DIDN'T FINISH in {TrackLimitS:F0} s: {Where(track, piece, along)}", timer);
        }
    }

    /// <summary>Each jump: the speed as the car leaves the lip, and where on the landing it comes down.</summary>
    private void WatchJumps(LaidTrack track, int piece, bool airborne)
    {
        PlacedPiece here = track.Route[piece];
        if (_jumpFrom is null && here.Out.Kind == ConnectorKind.Lip)
        {
            Frame lip = here.Out.Frame;
            if (Past(lip.Position, lip.Forward) >= 0.0f)
            {
                _jumpFrom = piece;
                _jumpLipSpeed = Car.LinearVelocity.Length();
                _jumpUp = false;
            }

            return;
        }

        if (_jumpFrom is not int from)
        {
            return;
        }

        _jumpUp |= airborne;
        if (_jumpUp && Car.GroundedCount >= 2)
        {
            PlacedPiece launch = track.Route[from];
            Frame landing = track.Route[from + 1].Start;
            float into = Past(landing.Position, landing.Forward);
            float pastLip = into + (launch.Out.Gap * TrackGrid.TileM);
            _courseNotes.Add($"{launch.Def.Name.ToLowerInvariant()}: lip {_jumpLipSpeed * 3.6f:F0} km/h, landed {pastLip:F1} m past it, "
                + $"{LandingSpot(into)}, pitch {CarReadout.Of(Car).PitchDeg:F0}°");
            _jumpFrom = null;
        }
    }

    /// <summary>The loop, or a corkscrew: the speed in, whether it went over the top, the slowest there, and whether it came out.</summary>
    private void WatchLoop(LaidTrack track, int piece, float speed, Vector3 up)
    {
        bool inLoop = _courseDriver!.Index >= 0 && _courseLine!.StraightAt(_courseDriver.Index);
        if (_loopAt is null && inLoop)
        {
            _loopAt = piece;
            _loopIn = speed;
            _loopSlowest = float.MaxValue;
            _loopOver = false;
            _loopWorst = 0.0f;
        }

        if (_loopAt is not int at)
        {
            return;
        }

        if (up.Y < -0.5f)
        {
            _loopOver = true;
            _loopSlowest = MathF.Min(_loopSlowest, speed);
        }

        // How far off its line it got going round: the first version of this oracle called a car that slid
        // off the loop's side at the bottom and drove back onto the road "through" (2026-11-23).
        if (inLoop)
        {
            _loopWorst = MathF.Max(_loopWorst, MathF.Abs(_courseDriver.Lateral));
        }

        if (piece != at)
        {
            float room = (track.Route[at].Def.WidthM / 2.0f) - 0.15f - ((Car.Spec.TrackM / 2.0f) + 0.15f);
            string how = !_loopOver ? "NEVER WENT OVER THE TOP"
                : _loopWorst > room ? $"over the top but CAME OFF ITS SIDE, {_loopWorst:F1} m off its line"
                : $"through, at most {_loopWorst:F1} m off its line";
            string name = track.Route[at].Def.Path.Any(s => s.Corkscrew is not null) ? "corkscrew" : "loop";
            _courseNotes.Add($"{name}: in at {_loopIn * 3.6f:F0} km/h, {how}{(_loopOver ? $", slowest over the top {_loopSlowest * 3.6f:F0} km/h" : string.Empty)}");
            _loopAt = null;
        }
    }

    private float _loopWorst;

    private void FinishTrack(LaidTrack track, string verdict, RaceTimer timer)
    {
        if (Kind == GhostDrive)
        {
            Finish(GhostLine(track, timer, verdict));
            return;
        }

        string splits = timer.Splits.Count == 0 ? "none"
            : string.Join(", ", timer.Splits.Take(Math.Min(timer.Splits.Count, timer.Checkpoints)).Select(s => Clock(s)));
        string splitWord = timer.Checkpoints == 0 ? "no checkpoints" : $"splits {splits} of {timer.Checkpoints}";

        // A circuit's laps (M3g): the time at each line less the one before.
        if (track.Track.Circuit)
        {
            int perLap = track.GatesPerLap();
            var laps = new List<string>();
            double before = 0.0;
            for (int g = perLap; g <= timer.Splits.Count; g += perLap)
            {
                laps.Add(Clock(timer.Splits[g - 1] - before));
                before = timer.Splits[g - 1];
            }

            splitWord = $"laps {(laps.Count == 0 ? "none" : string.Join(", ", laps))} of {track.Track.Laps}, {perLap - 1} checkpoints a lap";
        }
        RunMeter meter = _courseMeter!;
        string off = string.Join(", ", Enumerable.Range(0, track.Route.Count)
            .Where(k => meter.OffRoadOn(k) > 0.0f)
            .Select(k => $"{Label(track, k)} {meter.OffRoadOn(k):F2} s"));
        float offTotal = meter.OffRoadTotal;
        string missed = _courseMissed.Count == 0 ? string.Empty : $" | MISSED checkpoint {string.Join(", ", _courseMissed)} at first";
        string notes = _courseNotes.Count == 0 ? string.Empty : " | " + string.Join(" | ", _courseNotes);
        Finish($"{track.Track.Id} at caution {Caution:F2}: {verdict} | {splitWord} | top {meter.TopMps * 3.6f:F0} km/h"
            + $"{notes} | wheels off the road {offTotal:F2} s{(off.Length > 0 ? $" ({off})" : string.Empty)}, worst slide {meter.WorstSlideDeg:F0}°{missed}");
    }

    private string Where(LaidTrack track, int piece, float along) =>
        $"on {Label(track, piece)}, {along:F0} m along, {_courseTimer!.Passed} of {_courseTimer.Checkpoints} checkpoints passed, {Clock(_courseTimer.Elapsed(Time))} in";

    /// <summary>A piece of the route in words: what it is and its tile, as the track file says it.</summary>
    private static string Label(LaidTrack track, int piece)
    {
        PlacedPiece p = track.Route[piece];
        string id = p.Def.Id.StartsWith("base:", StringComparison.Ordinal) ? p.Def.Id[5..] : p.Def.Id;
        return $"{id}{(p.Placement.Mirrored ? " (left)" : string.Empty)} at {p.Placement.At}";
    }

    private static string Clock(double seconds) =>
        seconds < 60.0
            ? seconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
            : $"{(int)(seconds / 60.0)}:{(seconds % 60.0).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture)}";
}
