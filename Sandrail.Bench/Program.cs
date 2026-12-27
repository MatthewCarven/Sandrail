using System.Diagnostics;
using Sandrail.Core.Generation;

namespace Sandrail.Bench;

/// <summary>
/// Headless measurements. <b>Run in Release</b>: Debug reads like a real number and isn't one.
/// </summary>
/// <remarks>
/// One arm per flag, the Overburden way. M3 adds <c>--generate</c>, the sweep over thousands of
/// seeds; until then <c>--noise</c> is the one arm, and the reason it exists is the range it
/// prints: a dial calibrated against the range noise is documented to have, rather than the range
/// it reaches, is a dial that never fires.
/// </remarks>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Contains("--noise"))
        {
            return NoiseArm(args);
        }

        if (args.Contains("--terrain"))
        {
            return TerrainArm(args);
        }

        if (args.Contains("--generate"))
        {
            return GenerateArm(args);
        }

        if (args.Any(a => a == "--fingerprints" || a.StartsWith("--fingerprints=", StringComparison.Ordinal)))
        {
            return FingerprintsArm(args);
        }

        Console.WriteLine("Arms: --noise [--seed=<n>] [--octaves=<n>]");
        Console.WriteLine("      --terrain [--seeds=<n>] [--hills=] [--plains=] [--feature=] [--octaves=] [--gain=] [--region=] [--rarity=]");
        return 1;
    }

    /// <summary>
    /// M3a's measurements, over many seeds: how high the terrain goes on the grid, how steep, how much of
    /// it is a wall to a car on sand, and how often the road could follow the ground from one tile to the
    /// next (M3-PLAN facts 1 to 3). The dials come from the command line, so they can be tried without a
    /// rebuild.
    /// </summary>
    private static int TerrainArm(string[] args)
    {
        int seeds = (int)ParseFlag(args, "--seeds=", 100UL);
        TerrainSettings defaults = new();
        var settings = new TerrainSettings
        {
            HillsM = ParseFloat(args, "--hills=", defaults.HillsM),
            PlainsM = ParseFloat(args, "--plains=", defaults.PlainsM),
            FeatureM = ParseFloat(args, "--feature=", defaults.FeatureM),
            Octaves = (int)ParseFlag(args, "--octaves=", (ulong)defaults.Octaves),
            Gain = ParseFloat(args, "--gain=", defaults.Gain),
            RegionM = ParseFloat(args, "--region=", defaults.RegionM),
            ReliefRarity = ParseFloat(args, "--rarity=", defaults.ReliefRarity),
        };

        // The steepest the stock car climbs from rest on each surface, measured by the climb oracle (worklog, M3a);
        // the road climbs a level every two tiles.
        static float ClimbsDeg(Sandrail.Core.Cars.Surface s) => s.Id switch { "base:dirt" => 25.3f, "base:grass" => 22.5f, "base:sand" => 19.7f, _ => 32.3f };
        const float RoadPerTileM = 1.25f;
        const int Step = 2;

        var heights = new List<float>();
        var slopes = new List<float>();
        var wallShares = new List<float>();
        var followShares = new List<float>();
        var hillyShares = new List<float>();
        double totalMs = 0.0;

        _ = new Terrain(0UL, settings);
        for (int seed = 1; seed <= seeds; seed++)
        {
            var clock = Stopwatch.StartNew();
            var terrain = new Terrain((ulong)seed, settings);
            totalMs += clock.Elapsed.TotalMilliseconds;

            int walls = 0;
            int hilly = 0;
            int count = 0;
            (float Slope, float X, float Z) steepest = (0.0f, 0.0f, 0.0f);
            for (float z = -Terrain.GridHalfM; z <= Terrain.GridHalfM; z += Step)
            {
                for (float x = -Terrain.GridHalfM; x <= Terrain.GridHalfM; x += Step)
                {
                    float slope = terrain.SlopeDegAt(x, z);
                    heights.Add(terrain.HeightAt(x, z));
                    slopes.Add(slope);
                    walls += slope > ClimbsDeg(terrain.SurfaceAt(x, z)) ? 1 : 0;
                    hilly += terrain.AmplitudeAt(x, z) > (settings.PlainsM + settings.HillsM) / 2.0f ? 1 : 0;
                    count++;
                    if (slope > steepest.Slope)
                    {
                        steepest = (slope, x, z);
                    }
                }
            }

            // A few seeds: say where each one's steepest ground is, to look at it in the game.
            if (seeds <= 5)
            {
                Console.WriteLine($"  seed {seed}: steepest {steepest.Slope:F1} deg at x {steepest.X:F0}, z {steepest.Z:F0}, height {terrain.HeightAt(steepest.X, steepest.Z):F1} m");
            }

            int follow = 0;
            int pairs = 0;
            for (int row = 0; row < 32; row++)
            {
                for (int col = 0; col < 32; col++)
                {
                    float x = -Terrain.GridHalfM + (20.0f * col) + 10.0f;
                    float z = -Terrain.GridHalfM + (20.0f * row) + 10.0f;
                    float here = terrain.HeightAt(x, z);
                    if (col < 31)
                    {
                        follow += MathF.Abs(terrain.HeightAt(x + 20.0f, z) - here) <= RoadPerTileM ? 1 : 0;
                        pairs++;
                    }

                    if (row < 31)
                    {
                        follow += MathF.Abs(terrain.HeightAt(x, z + 20.0f) - here) <= RoadPerTileM ? 1 : 0;
                        pairs++;
                    }
                }
            }

            wallShares.Add(walls / (float)count);
            hillyShares.Add(hilly / (float)count);
            followShares.Add(follow / (float)pairs);
        }

        float[] h = heights.Order().ToArray();
        float[] s = slopes.Order().ToArray();
        float[] w = wallShares.Order().ToArray();
        float[] f = followShares.Order().ToArray();
        float[] y = hillyShares.Order().ToArray();
        Console.WriteLine($"terrain  {seeds} seeds  hills {settings.HillsM} m  plains {settings.PlainsM} m  feature {settings.FeatureM} m  "
            + $"octaves {settings.Octaves}  gain {settings.Gain}  region {settings.RegionM} m  rarity {settings.ReliefRarity}");
        Console.WriteLine($"  {totalMs / seeds:F0} ms a terrain ({Terrain.Samples} x {Terrain.Samples})");
        Console.WriteLine($"  height on the grid, m:   min {h[0]:F1}  p1 {Percentile(h, 0.01):F1}  p50 {Percentile(h, 0.5):F1}  p99 {Percentile(h, 0.99):F1}  max {h[^1]:F1}");
        Console.WriteLine($"  slope on the grid, deg:  p50 {Percentile(s, 0.5):F1}  p90 {Percentile(s, 0.9):F1}  p99 {Percentile(s, 0.99):F1}  p99.9 {Percentile(s, 0.999):F1}  max {s[^1]:F1}");
        Console.WriteLine($"  hilly share of the grid: p10 {Percentile(y, 0.1):P0}  p50 {Percentile(y, 0.5):P0}  p90 {Percentile(y, 0.9):P0}");
        Console.WriteLine($"  steeper than its surface climbs (a wall): p50 {Percentile(w, 0.5):P1}  p90 {Percentile(w, 0.9):P1}  max {w[^1]:P1}  seeds with any: {w.Count(v => v > 0) / (float)seeds:P0}");
        Console.WriteLine($"  tile to next tile the road can follow (<= {RoadPerTileM} m): min {f[0]:P0}  p10 {Percentile(f, 0.1):P0}  p50 {Percentile(f, 0.5):P0}");
        return 0;
    }

    /// <summary>
    /// M3b's sweep: makes a track from each of many seeds and lays it against the shipped catalogue. Any
    /// track <see cref="Sandrail.Core.Tracks.Track.Lay"/> refuses is a generator bug, and must be none; the
    /// rest is how hard it worked (attempts, backtracks), what it made (length, pieces, slopes, banks) and how
    /// the road met the ground.
    /// </summary>
    private static int GenerateArm(string[] args)
    {
        int seeds = (int)ParseFlag(args, "--seeds=", 1000UL);
        ulong first = ParseFlag(args, "--first=", 1UL);
        var catalogue = Sandrail.Core.Tracks.PieceCatalogue.Parse(
            Directory.GetFiles(Path.Combine(ContentRoot(), "pieces"), "*.json")
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => (Path.GetFileName(f), File.ReadAllText(f))));
        var settings = new GenSettings
        {
            Route = new RouteSettings
            {
                Turniness = ParseFloat(args, "--turniness=", 1.0f),
                CircuitShare = ParseFloat(args, "--circuits=", new RouteSettings().CircuitShare),
                CrossingShare = ParseFloat(args, "--crossing-share=", new RouteSettings().CrossingShare),
                MostCrossings = (int)ParseFlag(args, "--crossings=", (ulong)new RouteSettings().MostCrossings),
                CrossingWeight = ParseFloat(args, "--crossing-weight=", new RouteSettings().CrossingWeight),
                TallShare = ParseFloat(args, "--tall=", new RouteSettings().TallShare),
                GroundSoftM = ParseFloat(args, "--soft=", new RouteSettings().GroundSoftM),
                CorkscrewShare = ParseFloat(args, "--corkscrews=", new RouteSettings().CorkscrewShare),
            },
            Surfaces = new SurfaceSettings { Share = ParseFloat(args, "--surfaces=", new SurfaceSettings().Share) },
            Stunts = new StuntSettings
            {
                Density = ParseFloat(args, "--stunts=", new StuntSettings().Density),
                CheckpointEveryM = ParseFloat(args, "--checkpoints=", new StuntSettings().CheckpointEveryM),
            },
            Rocks = new RockSettings { PerKm = ParseFloat(args, "--rocks=", new RockSettings().PerKm) },
        };

        int refused = 0;

        // What version 2 promises of every track (GENERATOR-2-PLAN), asked of the finished one, its dirt and sand laid.
        int slow = 0;
        int ungated = 0;
        int loopless = 0;
        string? firstBroken = null;
        int failed = 0;
        var lengths = new List<float>();
        var attempts = new List<int>();
        var backtracks = new List<int>();
        var pieceCounts = new List<int>();
        var made = new List<GenStats>();
        var kinds = new Dictionary<string, int>();
        var times = new List<double>();
        var stunts = new List<StuntStats>();
        var laps = new List<float>();
        var rocks = new List<float>();
        var printTimes = new List<double>();
        string? saveTo = args.FirstOrDefault(a => a.StartsWith("--save=", StringComparison.Ordinal))?["--save=".Length..];
        string? firstRefusal = null;

        for (ulong seed = first; seed < first + (ulong)seeds; seed++)
        {
            var clock = Stopwatch.StartNew();
            Generated g;
            try
            {
                g = TrackGenerator.Generate(seed, settings, catalogue);
            }
            catch (InvalidOperationException e)
            {
                failed++;
                firstRefusal ??= $"seed {seed}: {e.Message}";
                continue;
            }

            times.Add(clock.Elapsed.TotalMilliseconds);

            // Its fingerprint (M4a), timed apart: what a ghost names the track by.
            var printClock = Stopwatch.StartNew();
            string print = Sandrail.Core.Tracks.TrackFingerprint.Of(g.Track, catalogue, g.Terrain, g.Rocks);
            printTimes.Add(printClock.Elapsed.TotalMilliseconds);
            if (saveTo is not null)
            {
                Directory.CreateDirectory(saveTo);
                File.WriteAllText(Path.Combine(saveTo, g.Track.Id.Replace(':', '-') + ".json"), g.Track.Save());
            }

            Sandrail.Core.Tracks.LaidTrack laid = g.Track.Lay(catalogue);
            if (laid.Problems.Count > 0)
            {
                refused++;
                firstRefusal ??= $"seed {seed}: {string.Join("; ", laid.Problems.Take(3))}";
            }
            else
            {
                // The steep bank's hint isn't a stunt's: a corner taken slower than it only holds the better.
                var speeds = new RouteEstimate(laid);
                int slowHere = Enumerable.Range(0, laid.Route.Count).Count(k => laid.Route[k].Def.SpeedKmh is not null
                    && laid.Route[k].Def.Id != "base:corner-50-steep" && !speeds.Judge(k).Approved);
                int ungatedHere = settings.Stunts.CheckpointEveryM <= 0.0f ? 0 : Crossing.Of(laid.Route.Select(p => p.Placement).ToList(), catalogue)
                    .Count(c => !Enumerable.Range(c.First + 1, c.Second - c.First - 1).Any(k => laid.Route[k].Def.Gate == Sandrail.Core.Tracks.GateKind.Checkpoint));
                int looplessHere = settings.Stunts.Density > 0.0f && laid.Route.Count(p => p.Def.Id == "base:loop") != 1 ? 1 : 0;
                slow += slowHere;
                ungated += ungatedHere;
                loopless += looplessHere;
                if (slowHere + ungatedHere + looplessHere > 0)
                {
                    firstBroken ??= $"seed {seed}: {slowHere} stunts, {ungatedHere} crossings, {looplessHere} loops";
                }
            }

            (g.Stats.Circuit ? laps : lengths).Add(g.Stats.LengthM);
            attempts.Add(g.Stats.Attempts);
            backtracks.Add(g.Stats.Backtracks);
            pieceCounts.Add(g.Track.Pieces.Length);
            made.Add(g.Stats);
            stunts.Add(g.Stats.Stunts);
            rocks.Add(g.Rocks.Count);
            foreach (var p in g.Track.Pieces)
            {
                string kind = p.Piece[5..] + (p.Mirrored ? " left" : string.Empty);
                kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
            }

            if (seeds <= 5)
            {
                GenStats m = g.Stats;
                StuntStats s = m.Stunts;
                Console.WriteLine($"  seed {seed}, code {Sandrail.Core.Generation.TrackCode.Of(seed)}, fingerprint {print}: {(m.Circuit ? $"circuit, {g.Track.Laps} laps of" : "sprint,")} {m.LengthM:F0} m, {g.Track.Pieces.Length} pieces, "
                    + $"{(m.Crossings.Count == 0 ? "no crossings" : $"crossings {string.Join(", ", m.Crossings)} levels apart")}, {m.OnLegs} on legs, {m.Slopes} slopes, {m.SteepSlopes} steep, {m.Climbs} climbing corners, {m.Banked} banked, {m.SteepBanks} steeply, "
                    + $"attempt {m.Attempts}, {m.Backtracks} backtracks, highest {m.WorstFillM:F1} m, deepest {m.WorstCutM:F1} m; "
                    + $"stunts {s.Loops} loops, {s.Corkscrews} corkscrews, {s.Humps} humps, {s.Tabletops} tabletops, {s.ShortJumps} short, {s.LongJumps} long ({s.TooSlow} too slow, {s.MustBrake} must brake), {s.Checkpoints} checkpoints, {m.Loose} of dirt or sand");
            }
        }

        static string Spread(IEnumerable<float> values)
        {
            float[] v = values.Order().ToArray();
            return v.Length == 0 ? "-" : $"min {v[0]:F1}  p10 {Percentile(v, 0.1):F1}  p50 {Percentile(v, 0.5):F1}  p90 {Percentile(v, 0.9):F1}  max {v[^1]:F1}";
        }

        Console.WriteLine($"generate  version {TrackGenerator.Version}  seeds {first} to {first + (ulong)seeds - 1}  turniness {settings.Route.Turniness}  circuit share {settings.Route.CircuitShare}  stunt density {settings.Stunts.Density}  checkpoints every {settings.Stunts.CheckpointEveryM} m");
        Console.WriteLine($"  refused by Lay: {refused} (must be 0)   no route found: {failed}{(firstRefusal is null ? string.Empty : $"   first: {firstRefusal}")}");
        Console.WriteLine($"  stunts the car's too slow for: {slow}   crossings with no checkpoint between: {ungated}   tracks without one loop: {loopless}   (all must be 0){(firstBroken is null ? string.Empty : $"   first: {firstBroken}")}");
        Console.WriteLine($"  time a track, ms:   {Spread(times.Select(t => (float)t))}");
        Console.WriteLine($"  fingerprint, ms:    {Spread(printTimes.Select(t => (float)t))}");
        if (saveTo is not null)
        {
            Console.WriteLine($"  saved to:           {Path.GetFullPath(saveTo)}");
        }
        Console.WriteLine($"  sprints {lengths.Count}, circuits {laps.Count} ({(laps.Count + lengths.Count == 0 ? 0 : 100.0 * laps.Count / (laps.Count + lengths.Count)):F0}%)");
        Console.WriteLine($"  sprint length, m:   {Spread(lengths)}");
        Console.WriteLine($"  circuit lap, m:     {Spread(laps)}");
        Console.WriteLine($"  pieces:             {Spread(pieceCounts.Select(c => (float)c))}");
        Console.WriteLine($"  attempts:           {Spread(attempts.Select(c => (float)c))}");
        Console.WriteLine($"  backtracks:         {Spread(backtracks.Select(c => (float)c))}");
        string Share(Func<GenStats, bool> which) => $"{100.0 * made.Count(which) / Math.Max(1, made.Count):F0}%";
        Console.WriteLine($"  routes thrown away: {made.Sum(m => m.NoRoomToClimb)} with no room to climb to a crossing, {made.Sum(m => m.NoGate)} with none for its checkpoint, {made.Sum(m => m.NoLoop)} with none for the loop");
        Console.WriteLine($"  crossings a track:  {Spread(made.Select(m => (float)m.Crossings.Count))}   on {Share(m => m.Crossings.Count > 0)} (circuits {(made.Any(m => m.Circuit) ? 100.0 * made.Count(m => m.Circuit && m.Crossings.Count > 0) / made.Count(m => m.Circuit) : 0.0):F0}%)");
        Console.WriteLine($"  levels apart:       {string.Join(", ", made.SelectMany(m => m.Crossings).GroupBy(l => l).OrderBy(l => l.Key).Select(l => $"{l.Key}: {l.Count()}"))}");
        Console.WriteLine($"  pieces on legs:     {Spread(made.Select(m => (float)m.OnLegs))}   {100.0 * made.Sum(m => m.OnLegs) / Math.Max(1, pieceCounts.Sum()):F0}% of all");
        Console.WriteLine($"  slopes:             {Spread(made.Select(m => (float)m.Slopes))}");
        Console.WriteLine($"  steep slopes:       {Spread(made.Select(m => (float)m.SteepSlopes))}");
        Console.WriteLine($"  climbing corners:   {Spread(made.Select(m => (float)m.Climbs))}");
        Console.WriteLine($"  banked corners:     {Spread(made.Select(m => (float)m.Banked))}");
        Console.WriteLine($"  steep-banked:       {Spread(made.Select(m => (float)m.SteepBanks))}   on {Share(m => m.SteepBanks > 0)}");
        Console.WriteLine($"  highest road, m:    {Spread(made.Select(m => m.WorstFillM))}");
        Console.WriteLine($"  deepest road, m:    {Spread(made.Select(m => m.WorstCutM))}");
        Console.WriteLine($"  dirt or sand:       on {Share(m => m.Loose > 0)}");
        Console.WriteLine($"  stunts a track:     {Spread(stunts.Select(s => (float)s.Placed))}   none on {stunts.Count(s => s.Placed == 0)} tracks");
        Console.WriteLine($"  a loop on:          {Share(m => m.Stunts.Loops > 0)}   none on {made.Count(m => m.Stunts.Loops == 0)} tracks");
        Console.WriteLine($"  other stunts, on:   corkscrew {Share(m => m.Stunts.Corkscrews > 0)}, hump {Share(m => m.Stunts.Humps > 0)}, tabletop {Share(m => m.Stunts.Tabletops > 0)}, short jump {Share(m => m.Stunts.ShortJumps > 0)}, long jump {Share(m => m.Stunts.LongJumps > 0)}; only the loop on {Share(m => m.Stunts.Placed == 1)}");
        Console.WriteLine($"  turned down:        too slow to reach their hint {stunts.Sum(s => s.TooSlow)}, braking through them {stunts.Sum(s => s.MustBrake)}");
        Console.WriteLine($"  checkpoints:        {Spread(stunts.Select(s => (float)s.Checkpoints))}");
        Console.WriteLine($"  rocks:              {Spread(rocks)}");
        Console.WriteLine($"  pieces by kind:     {string.Join(", ", kinds.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
        return refused == 0 && failed == 0 && slow == 0 && ungated == 0 && loopless == 0 ? 0 : 2;
    }

    /// <summary>
    /// Every track's fingerprint, as the game works it out when it loads one (PIECES-PLAN, "Pinned"): the game's
    /// own tracks, and with <c>--fingerprints=&lt;folder&gt;</c> every track file in that folder too (a scratch copy
    /// of his saved tracks, never the folder itself). On generated ground the bed is laid under the route of a
    /// sound track and under every piece of an unsound one, and only a sound track has rocks, as in the game.
    /// Run before and after a change to the pieces or the track layer, the two outputs must match line for line.
    /// A track with joints that hold their bank (BANKS-PLAN) says how many.
    /// </summary>
    private static int FingerprintsArm(string[] args)
    {
        var catalogue = Sandrail.Core.Tracks.PieceCatalogue.Parse(
            Directory.GetFiles(Path.Combine(ContentRoot(), "pieces"), "*.json")
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => (Path.GetFileName(f), File.ReadAllText(f))));
        var folders = new List<string> { Path.Combine(ContentRoot(), "tracks") };
        string? extra = args.FirstOrDefault(a => a.StartsWith("--fingerprints=", StringComparison.Ordinal))?["--fingerprints=".Length..];
        if (!string.IsNullOrEmpty(extra))
        {
            folders.Add(extra);
        }

        foreach (string folder in folders)
        {
            foreach (string file in Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                Sandrail.Core.Tracks.Track track;
                try
                {
                    track = Sandrail.Core.Tracks.Track.Parse(File.ReadAllText(file));
                }
                catch (InvalidDataException e)
                {
                    Console.WriteLine($"{Path.GetFileName(file)}: not read: {e.Message}");
                    continue;
                }

                Sandrail.Core.Tracks.LaidTrack laid = track.Lay(catalogue);
                bool whole = laid.Problems.Count == 0;
                string print;
                if (track.Ground is Sandrail.Core.Tracks.TrackGround ground)
                {
                    Terrain bedded = Bed.Lay(new Terrain(ground.Seed, ground.Terrain), whole ? laid.Route : laid.Placed);
                    IReadOnlyList<Rock> rocks = whole ? Rocks.Scatter(ground.Seed, new RockSettings(), laid, bedded) : [];
                    print = Sandrail.Core.Tracks.TrackFingerprint.Of(track, catalogue, bedded, rocks);
                }
                else
                {
                    print = Sandrail.Core.Tracks.TrackFingerprint.Of(track, catalogue);
                }

                // Joints that hold their bank (BANKS-PLAN), said only where there are any, so a track without reads as it did.
                int held = laid.Placed.Count(p => p.HoldsBankOut);
                Console.WriteLine($"{Path.GetFileName(file)}: {track.Id} {print} | {laid.Placed.Count} pieces, route {laid.Route.Count}, {laid.LengthM:F1} m | "
                    + (held > 0 ? $"{held} joint{(held == 1 ? string.Empty : "s")} banked through | " : string.Empty)
                    + (whole ? "sound" : $"{laid.Problems.Count} problems: {string.Join("; ", laid.Problems)}"));
            }
        }

        return 0;
    }

    /// <summary>The game's content folder, found by walking up from where the bench runs.</summary>
    private static string ContentRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "Sandrail.Game", "content", "base");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Couldn't find Sandrail.Game/content/base above the bench.");
    }

    private static float ParseFloat(string[] args, string prefix, float fallback)
    {
        string? arg = args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal));
        return arg is null ? fallback : float.Parse(arg[prefix.Length..], System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Times 2D fBm over a 1024 × 1024 grid at a terrain-like frequency and prints the spread of
    /// what it returned.
    /// </summary>
    private static int NoiseArm(string[] args)
    {
        ulong seed = ParseFlag(args, "--seed=", 1UL);
        int octaves = (int)ParseFlag(args, "--octaves=", 4UL);
        const int Side = 1024;
        const float Frequency = 0.01f;

        var samples = new float[Side * Side];

        // One untimed pass so the JIT has finished with the loop before the clock starts.
        Fill(samples, seed, octaves, Side, Frequency);

        var clock = Stopwatch.StartNew();
        Fill(samples, seed, octaves, Side, Frequency);
        clock.Stop();

        Array.Sort(samples);
        double nsPerSample = clock.Elapsed.TotalMilliseconds * 1_000_000.0 / samples.Length;

        Console.WriteLine($"fbm2d  seed {seed}  octaves {octaves}  {Side}x{Side} at frequency {Frequency}");
        Console.WriteLine($"  {clock.Elapsed.TotalMilliseconds:F1} ms, {nsPerSample:F1} ns a sample");
        Console.WriteLine(
            $"  min {samples[0]:F3}  p1 {Percentile(samples, 0.01):F3}  p50 {Percentile(samples, 0.50):F3}  "
            + $"p99 {Percentile(samples, 0.99):F3}  max {samples[^1]:F3}");
        return 0;
    }

    private static void Fill(float[] samples, ulong seed, int octaves, int side, float frequency)
    {
        for (int z = 0; z < side; z++)
        {
            for (int x = 0; x < side; x++)
            {
                samples[(z * side) + x] = GradientNoise.Fbm2D(seed, x * frequency, z * frequency, octaves, 2.0f, 0.5f);
            }
        }
    }

    private static float Percentile(float[] sorted, double fraction) =>
        sorted[(int)Math.Min(sorted.Length - 1, fraction * sorted.Length)];

    private static ulong ParseFlag(string[] args, string prefix, ulong fallback)
    {
        string? arg = args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal));
        return arg is null ? fallback : ulong.Parse(arg[prefix.Length..]);
    }
}
