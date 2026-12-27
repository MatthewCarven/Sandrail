using Sandrail.Core.Tracks;

namespace Sandrail.Core.Generation;

/// <summary>The surface stage's dial (GENERATOR-2-PLAN decision 5): how often a track has a stretch of dirt or sand.</summary>
public sealed record SurfaceSettings
{
    /// <summary>The share of tracks that have one, before the road says whether there's anywhere for it.</summary>
    public float Share { get; init; } = 0.4f;

    public IReadOnlyList<string> Problems() =>
        Share >= 0.0f && Share <= 1.0f ? [] : [$"the share of tracks with dirt or sand is {Share}, and must be 0 to 1"];
}

/// <summary>
/// Dirt and sand (GENERATOR-2-PLAN, "Surfaces"): on some tracks, a stretch of two to four level straights in a line loses its
/// tarmac. Never on legs, on a crossing or right before anything but more road in a line, so nobody has to brake for a
/// corner on it, and not in the run-up to a stunt.
/// </summary>
internal static class SurfaceStage
{
    private const int Shortest = 2;
    private const int Longest = 4;

    /// <summary>How many pieces after a stretch have no stunt among them.</summary>
    private const int RunUp = 6;

    public static List<Placement> Choose(ulong seed, SurfaceSettings settings, List<Placement> plan, Func<Placement, bool> onLegs, PieceCatalogue catalogue)
    {
        ulong state = seed;
        if (Hash64.ToUnitFloat(Next()) >= settings.Share)
        {
            return plan;
        }

        HashSet<int> crosses = Crossing.Pieces(Crossing.Of(plan, catalogue));
        bool Plain(int k) => plan[k].Piece == "base:straight" && !crosses.Contains(k) && !onLegs(plan[k]);
        bool InLine(int k) => plan[k].Piece is "base:straight" or "base:slope-up" or "base:slope-down" or "base:slope-up-steep" or "base:slope-down-steep";
        bool Stunt(int k) => TrackRacing.IsStunt(catalogue.Find(plan[k].Piece)!);

        // Every stretch there's room for, the longest from each place it could start, not on the straight after the start.
        var places = new List<(int At, int Count)>();
        for (int k = 2; k < plan.Count; k++)
        {
            int count = 0;
            while (count < Longest && k + count < plan.Count && Plain(k + count))
            {
                count++;
            }

            // The piece after it is road in a line too: a stretch that runs up to a corner gives its last straight back to it.
            if (k + count < plan.Count && !InLine(k + count))
            {
                count--;
            }

            if (count >= Shortest && !Enumerable.Range(k + count, RunUp).Any(j => j < plan.Count && Stunt(j)))
            {
                places.Add((k, count));
            }
        }

        if (places.Count == 0)
        {
            return plan;
        }

        (int at, int most) = places[(int)(Next() % (ulong)places.Count)];
        int length = Shortest + (int)(Next() % (ulong)(most - Shortest + 1));
        string surface = Next() % 2 == 0 ? "base:straight-dirt" : "base:straight-sand";
        return plan.Select((p, k) => k >= at && k < at + length ? p with { Piece = surface } : p).ToList();

        ulong Next()
        {
            state += 0x9E3779B97F4A7C15UL;
            return Hash64.Mix(state);
        }
    }
}
