using System.Numerics;
using Sandrail.Core.Cars;
using Sandrail.Core.Driving;
using Sandrail.Core.Pieces;

namespace Sandrail.Core.Tests;

/// <summary>
/// The autodriver brakes later (2026-11-29, his ask): its plan brakes from what the car can really stop with, handed over
/// to turning as the line turns in, and it brakes as hard as the plan does; and its slip guards are warier.
/// </summary>
public class DrivingPlanTests
{
    private static readonly CarSpec Spec = new();

    private static readonly TestGroundLayout Layout = new();

    private static readonly Lazy<RacingLine> TheFastLine = new(() =>
        new RacingLine(Layout.Runs.Single(r => r.Name == "corners").Pieces, closed: true)
            .MinimumCurvature(4.85f, (Spec.TrackM / 2.0f) + 0.15f));

    /// <summary>A straight of 150 m pitched by an angle, its last 10 m held to 10 m/s, as a stunt's hint would.</summary>
    private static RacingLine CappedStraight(float pitchDeg) =>
        new RacingLine([new LineCentreline(Frame.Pitched(Vector3.Zero, 0.0f, pitchDeg), 150.0f)], closed: false)
            .WithStunts(_ => float.NaN, _ => false, capMps: i => i >= 140 ? 10.0f : float.PositiveInfinity);

    private static float Decel(RacingLine line, float[] speeds, int i)
    {
        float ds = line.DistanceAt(i + 1) - line.DistanceAt(i);
        return ((speeds[i] * speeds[i]) - (speeds[i + 1] * speeds[i + 1])) / (2.0f * ds);
    }

    [Fact]
    public void ItTakesEveryCornerAtTheSameSpeedAsTheOldPlan()
    {
        // His word: corners are as pessimistic as they need to be. Only the braking for them changes.
        RacingLine line = TheFastLine.Value;
        foreach (float caution in new[] { 0.6f, 0.8f, 1.0f })
        {
            float[] old = line.SpeedProfile(Spec, caution);
            float[] now = line.DrivingProfile(Spec, caution);
            for (int piece = 1; piece < 12; piece += 2)
            {
                int[] corner = Enumerable.Range(0, line.Count).Where(i => line.PieceAt(i) == piece).ToArray();
                Assert.Equal(corner.Min(i => old[i]), corner.Min(i => now[i]));
            }
        }
    }

    [Fact]
    public void OnTheStraightItBrakesHarderThanTheOldPlanAndAsItTurnsInMoreGently()
    {
        // Into corner 1 of the corner lap: on the straight part it sheds speed faster than the old plan's 0.9 of 80% of the
        // grip; in the last metres, turning in, slower. So it's no faster at the straight's start (2026-11-29: 29.35 m/s
        // against the old 30.20), and arrives at the same corner speed.
        RacingLine line = TheFastLine.Value;
        float[] old = line.SpeedProfile(Spec, 0.8f);
        float[] now = line.DrivingProfile(Spec, 0.8f);
        float oldBraking = 0.9f * 0.8f * Spec.Grip * WheelModel.Gravity;
        int[] zone = Enumerable.Range(0, line.Count - 1).Where(i => line.PieceAt(i) <= 1 && now[i] > now[i + 1] + 1e-3f).ToArray();
        int[] straightPart = zone.Where(i => MathF.Abs(line.CurvatureAt(i)) < 1e-4f).ToArray();
        int[] turningIn = zone.Where(i => MathF.Abs(line.CurvatureAt(i)) > 0.01f).ToArray();
        Assert.NotEmpty(straightPart);
        Assert.NotEmpty(turningIn);
        Assert.All(straightPart, i => Assert.True(Decel(line, now, i) > oldBraking + 2.0f, $"sample {i}: {Decel(line, now, i):F2} m/s²"));
        Assert.True(turningIn.Average(i => Decel(line, now, i)) < oldBraking, $"{turningIn.Average(i => Decel(line, now, i)):F2} m/s² turning in");
        Assert.Equal(Enumerable.Range(0, line.Count).Where(i => line.PieceAt(i) == 1).Min(i => old[i]),
            Enumerable.Range(0, line.Count).Where(i => line.PieceAt(i) == 1).Min(i => now[i]));
    }

    [Fact]
    public void OnAStraightItBrakesWithNineTenthsOfTheTyresAndTheAirWhateverTheCaution()
    {
        // The stock car's brakes (9000 N on 650 kg) outdo its tyres (1.1 of its weight), so the tyres say.
        RacingLine line = CappedStraight(0.0f);
        float tyres = Spec.Grip * WheelModel.Gravity;
        Assert.True(Spec.BrakeForceN / Spec.MassKg > tyres);
        foreach (float caution in new[] { 0.5f, 1.0f })
        {
            float[] speeds = line.DrivingProfile(Spec, caution);
            for (int i = 120; i < 139; i++)
            {
                float drag = Spec.DragNPerMps2 * speeds[i + 1] * speeds[i + 1] / Spec.MassKg;
                Assert.Equal((RacingLine.BrakingShare * tyres) + drag, Decel(line, speeds, i), 2);
            }
        }
    }

    [Fact]
    public void BrakesWeakerThanTheTyresAreWhatItBrakesWith()
    {
        CarSpec weak = Spec with { BrakeForceN = 4000.0f };
        RacingLine line = CappedStraight(0.0f);
        float[] speeds = line.DrivingProfile(weak, 0.8f);
        float drag = weak.DragNPerMps2 * speeds[131] * speeds[131] / weak.MassKg;
        Assert.Equal((RacingLine.BrakingShare * weak.BrakeForceN / weak.MassKg) + drag, Decel(line, speeds, 130), 2);
    }

    [Fact]
    public void DownhillItBrakesSoonerAndUphillLater()
    {
        // The old plan braked as on the flat everywhere: a 9.5° descent into a 30 m corner put it off the road (2026-11-26).
        float down = CappedStraight(-6.0f).DrivingProfile(Spec, 0.8f)[100];
        float flat = CappedStraight(0.0f).DrivingProfile(Spec, 0.8f)[100];
        float up = CappedStraight(6.0f).DrivingProfile(Spec, 0.8f)[100];
        Assert.True(down < flat - 0.5f && flat < up - 0.5f, $"40 m before the cap: {down:F2} m/s down, {flat:F2} flat, {up:F2} up");
    }

    [Fact]
    public void ItNeverBrakesHarderThanNineTenthsOfTheTyresAndTheAir()
    {
        // Handed over to turning, so in a corner it brakes less than that; on the flat lap, never more.
        RacingLine line = TheFastLine.Value;
        float[] speeds = line.DrivingProfile(Spec, 1.0f);
        for (int i = 0; i + 1 < line.Count; i++)
        {
            float drag = Spec.DragNPerMps2 * speeds[i + 1] * speeds[i + 1] / Spec.MassKg;
            float most = (RacingLine.BrakingShare * Spec.Grip * WheelModel.Gravity) + drag + (WheelModel.Gravity * MathF.Max(0.0f, line.ForwardAt(i).Y));
            Assert.True(Decel(line, speeds, i) <= most + 0.01f, $"sample {i}: {Decel(line, speeds, i):F2} m/s² against {most:F2}");
        }
    }

    [Fact]
    public void WhereThePlanBrakesItBrakesAsHardAsThePlanAndACarStillBelowItKeepsItsThrottle()
    {
        RacingLine line = CappedStraight(0.0f);
        var driver = new Autodriver(line, Spec, 0.8f);
        int at = 110;
        Vector3 position = line.PositionAt(at);
        Vector3 forward = line.ForwardAt(at);
        float plan = driver.SpeedAt(at);

        DriveCommand onThePlan = driver.Drive(position, forward, Vector3.UnitY, forward * plan);
        // The plan's own 0.9 of the tyres, a little under for the air dragging harder here than where the plan is read.
        Assert.Equal(0.0f, onThePlan.Throttle);
        Assert.InRange(onThePlan.Brake, RacingLine.BrakingShare - 0.05f, RacingLine.BrakingShare);

        driver = new Autodriver(line, Spec, 0.8f);
        DriveCommand below = driver.Drive(position, forward, Vector3.UnitY, forward * (plan - 4.0f));
        Assert.Equal(0.0f, below.Brake);
        Assert.True(below.Throttle > 0.0f);
    }

    [Fact]
    public void OnceTheTailStepsOutTheThrottleComesBackOverHalfASecond()
    {
        // His word: "a little more cautious about slip when it occurs". A long straight, the car well under the plan.
        RacingLine line = new RacingLine([new LineCentreline(Frame.Level(Vector3.Zero, 0.0f), 400.0f)], closed: false);
        var driver = new Autodriver(line, Spec);
        Vector3 position = line.PositionAt(50);
        Vector3 forward = line.ForwardAt(50);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 straight = forward * 15.0f;
        Vector3 sliding = (forward * 15.0f) + (right * 15.0f * MathF.Tan(20.0f * MathF.PI / 180.0f));

        Assert.Equal(0.0f, driver.Drive(position, forward, Vector3.UnitY, sliding).Throttle);
        float after = driver.Drive(position, forward, Vector3.UnitY, straight).Throttle;
        for (int tick = 1; tick < 30; tick++)
        {
            after = driver.Drive(position, forward, Vector3.UnitY, straight).Throttle;
        }

        Assert.InRange(after, 0.4f, 0.6f);
        for (int tick = 0; tick < 31; tick++)
        {
            after = driver.Drive(position, forward, Vector3.UnitY, straight).Throttle;
        }

        Assert.Equal(1.0f, after);
    }

    [Fact]
    public void ItEasesTheThrottleFromASixDegreeSlideAndLeavesASliverUntilEighteen()
    {
        RacingLine line = new RacingLine([new LineCentreline(Frame.Level(Vector3.Zero, 0.0f), 400.0f)], closed: false);
        Vector3 position = line.PositionAt(50);
        Vector3 forward = line.ForwardAt(50);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        float At(float slideDeg) => new Autodriver(line, Spec).Drive(
            position, forward, Vector3.UnitY, (forward * 15.0f) + (right * 15.0f * MathF.Tan(slideDeg * MathF.PI / 180.0f))).Throttle;

        Assert.Equal(1.0f, At(5.5f));
        Assert.InRange(At(12.0f), 0.45f, 0.55f);
        Assert.InRange(At(17.0f), 0.05f, 0.12f);
        Assert.Equal(0.0f, At(18.5f));
    }
}
