using System;
using System.Globalization;
using System.Text;
using Godot;
using Sandrail.Core.Driving;

namespace Sandrail.Game.Oracles;

/// <summary>
/// <c>--trace=&lt;path.csv&gt;</c> with the <c>lap</c> or <c>track</c> oracle: a row a tick of what the autodriver planned
/// and did, so where it brakes can be set against where it had to (2026-11-29, the autodriver's braking).
/// </summary>
/// <remarks>
/// Nothing the oracle prints changes with it: the rows are kept in memory and written as it finishes.
/// </remarks>
public partial class Oracle
{
    /// <summary>Where the trace goes; null for none.</summary>
    public string? TracePath { get; init; }

    private StringBuilder? _trace;

    private void TraceTick(Autodriver driver, RacingLine line, DriveCommand cmd)
    {
        if (TracePath is null)
        {
            return;
        }

        _trace ??= new StringBuilder("t_s,index,along_m,piece,speed_mps,forward_mps,plan_mps,target_mps,throttle_asked,brake_asked,throttle,brake,accel_mps2,grounded,lateral_m,curvature_per_m,bank_deg,slip_deg,steer\n");
        int i = driver.Index;
        Vector3 forward = -Car.GlobalBasis.Z.Normalized();
        Vector3 right = forward.Cross(Car.GlobalBasis.Y.Normalized()).Normalized();
        Vector3 v = Car.LinearVelocity;
        float slip = v.Length() > 3.0f ? Mathf.RadToDeg(MathF.Atan2(v.Dot(right), MathF.Abs(v.Dot(forward)))) : 0.0f;
        _trace.Append(string.Create(CultureInfo.InvariantCulture,
            $"{Time:F4},{i},{line.DistanceAt(i):F2},{line.PieceAt(i)},{Car.LinearVelocity.Length():F3},{Car.LinearVelocity.Dot(forward):F3},"
            + $"{driver.SpeedAt(i):F3},{driver.TargetSpeed:F3},{cmd.Throttle:F3},{cmd.Brake:F3},{Car.Throttle:F3},{Car.Brake:F3},"
            + $"{Car.Acceleration.Dot(forward):F3},{Car.GroundedCount},{driver.Lateral:F3},{line.CurvatureAt(i):F5},{line.BankDegAt(i):F2},{slip:F2},{cmd.Steer:F3}\n"));
    }

    private void WriteTrace()
    {
        if (TracePath is not null && _trace is not null)
        {
            System.IO.File.WriteAllText(TracePath, _trace.ToString());
        }
    }
}
