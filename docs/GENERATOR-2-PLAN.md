# Generator version 2: the new pieces, and roads that cross

> Planned 2026-12-23, before any code, at his word that his pieces are finished: *"Yes, plan it"*. Read
> [M3-PLAN.md](M3-PLAN.md) first (the generator as it is) and [PIECES-PLAN.md](PIECES-PLAN.md)'s model for crossings and
> "Elevated or on raised land". Figures marked **prototype** come from a scratch version of the walk and the levels,
> built to find out whether this could be done and not kept. The decisions at the end are his, all taken as recommended.
>
> **Built 2026-12-24**, G1 to G4, at his *"Yes, build it"*. "As built", just before the levers, has the figures and what
> came out differently from the plan. G5, his play, is next.

The generator makes tracks from the pieces there were at M3. Since then the set has gained steep slopes, 70 m
corners, U-turns, climbing corners, a steep-banked corner, a hump, a tabletop, a corkscrew, dirt and sand, and two things
that change what a track can be: **roads that cross over themselves** and **roads on legs**. Version 2 uses all of them.

**The aim comes from his own tracks**, not from the list of pieces. He has built six since elevated roads landed (fact 1),
and they're much alike: long circuits that climb, run on legs and pass over themselves. Version 2 takes the crossings, the
legs and the climbing from them.

**But it isn't a copy of how he builds** (his word, 2026-12-23, on reading this plan): *"dont worry about my choices in
regard to build style like for the authentic stunts experience the loop de loop is essential driving experience"*, and
*"like never doing it before would do just to experience but i like the generator so far"*. So **every track has a loop**, for
whoever has never driven one, and what version 1 does well stays: its corners, its banks, its lengths of straight.

What ships, if he says yes: **the walk and the levels** (G1), **stunts, banks and gates** (G2), **the corkscrew and
surfaces** (G3), **version 2 in the game** (G4), and **a play** (G5, his).

Out of scope, on purpose: the ground itself (fact 8), rocks, new stunts such as a jump over a road, crossings under
corners or slopes (a lever), and the autodriver.

---

## Eleven facts that shape it

1. **What he builds isn't what the generator makes.** His six (`test03` to `test-09`, read from a scratch copy), beside
   seeds 1 to 1000 of version 1:

   | | His six | Version 1 |
   |---|---|---|
   | Kind | all circuits | half circuits, half sprints |
   | A lap | 2.3 to 4.1 km | 0.8 to 1.5 km, median 1.04 |
   | Crossing over itself | all six; 51 tiles in all, 34 of them on `test05` | never |
   | Pieces on legs | 200 of 427 | none |
   | Steep slopes and climbing corners | on all six | none |
   | How far apart crossing roads are | 2 to 8 levels, usually 4 or more | - |
   | Stunts, checkpoints | none at all | a median of 1 stunt; none on 36% of tracks |

   All six stand on a seed's ground, so he already uses the generator for its terrain and draws the road himself.
2. **The walk can cross itself cheaply.** A straight may run over a tile that holds one plain straight going the other way
   across. **Prototype**, 48 seeds each: 62% of circuits and 72% of sprints cross themselves at least once, and `Lay`
   refused none of them.
3. **A crossing ties two distant places together, and the level chooser works along one line.** Version 1 finds the
   cheapest levels piece by piece, knowing only the level it's at. Two roads that share a tile must be two levels apart
   there, so the search has to remember the level it had at the first visit until it reaches the second. Remembering one
   level for each crossing that's open, two at most at once, keeps the answer exact: a median of 14 to 38 ms, 254 at worst.
   About one walk in seven has a crossing with no room to climb to it. That walk is thrown away and another tried; with that,
   all 96 seeds got a track.
4. **Laps close as soon as they're allowed to.** The search for the way home succeeds at once, so with laps of 1.5 to 3 km
   allowed the median was 1.6. Version 1 has the same lean. Each seed needs **a length of its own**, drawn first and aimed
   for: the median becomes 2.2 km.
5. **They can be driven.** The `track` oracle, stock car, finished cleanly (under half a second off the road, no slide past
   30°):

   | | at 70% | at 80% |
   |---|---|---|
   | Version 1, seeds 1 to 14 | 10 of 14 | 6 of 14 |
   | Prototype circuits, 14 (1.5 to 3 km, 2 laps) | 12 of 14 | 6 of 14 |
   | Prototype sprints, 14 (1 to 2.5 km) | 11 of 14 | 6 of 14 |
   | His six (3 laps) | 1 of 6, and 2 more clean when time ran out | 0 of 6 |

   So twice the road, with crossings and climbs, is no harder on the autodriver than today's. **Not quite like for like**:
   version 1's tracks have their jumps and loops, and the prototype had no stunts yet (fact 11 has the
   loops put in). His own are harder: they go much higher. (The oracle stops at 300 seconds, which three laps of 4 km don't
   fit in.)
6. **A crossing is a shortcut unless a checkpoint says otherwise.** A car that drops off the deck lands on the road below
   and has skipped the loop between. Half the prototype's crossings made a loop shorter than 400 m, the spacing between
   checkpoints, so spacing alone would miss them.
7. **A gate can't stand under a deck.** A gate counts a car up to 6 m above its road, and its arch has a beam 5 m up. A
   deck two levels over is 5 m up with its underside at 4.5: the beam would come through it, and a car on the upper road
   would pass the lower road's gate.
8. **Nothing he has saved needs to be lost.** He was ready to lose his tracks for this. A saved track is its pieces and its
   ground's seed, so it's rebuilt the same as long as the terrain, the bed, the rocks and the existing pieces stay as they
   are. Version 2 changes only which pieces a seed lays. His six, his saved seeds and `gen-5v1` keep their files,
   fingerprints and ghosts. What goes is version 1's code: a code like `3v1` that was never saved can't be made any more,
   and the menu already says so.
9. **There are places for the new stunts on nearly every track.** Prototype circuits, a track, by the speed estimate: 3.3
   places for a hump and 1.8 for a tabletop (none on 14% of tracks), against 0.3 for the short jump, whose five straights
   in a line are rare. A 50 m corner that the car could enter at 90 km/h or more if it were steep-banked: 1.9.
10. **The corkscrew has nowhere to go.** It's 3 × 5 tiles and comes out two tiles to the side, and no plain road does
    that. The loop had the same problem at M3, and the S-bend was made as its plain twin (M3-PLAN fact 5). The corkscrew
    needs one too: a **wide S-bend**, two 43.6° arcs of 72.5 m on 3 × 5 tiles.
11. **A loop on every track has to be planned for by the walk.** Left to luck it goes where an S-bend happens to have a
    run-up before it and road after it: about one track in five on version 1 (211 loops in 1000 seeds), and 40% of the
    prototype's, whose other S-bends mostly had a corner too soon after. Given **a move of its own**, two straights, the
    S-bend and two straights, the prototype's first walk had a place for a loop on 88% of tracks, and **within four walks
    all 300 did** (150 circuits, 150 sprints), judged by the same speed estimate, as long and as often crossed as before.
    Driven at 70%, 14 circuits and 14 sprints with the loop in: **every loop taken cleanly**, in at 88 to 96 km/h and 80
    over the top, and 22 of the 28 tracks clean, against 23 of the 28 without loops. What went wrong was on slopes and
    corners elsewhere.

---

## The model, written down

**The stages and their seeds stay as they are** (non-negotiable 4), with one added for surfaces, `GenStage.Surfaces`, so
the stunt and surface dials still can't move the route.

**The walk** (`RouteWalker`):
- **More moves**: the 70 m corner and the U-turn, each left and right, and the wide S-bend, beside today's straights, 30
  and 50 m corners, S-bend and chicane.
- **A place for the loop**: two straights, an S-bend and two straights, laid as one move, once a track (fact 11). A walk
  with nowhere the speed estimate would let a loop stand is thrown away and another tried, as with a crossing that can't
  be climbed to.
- **Over a road**: a straight may be laid on a tile holding one plain straight that runs across it. Never the start, the
  finish or the line, and never a third road. Weighted up so that crossings happen, up to three a track.
- **A length of its own**: drawn from the route's seed inside the range (decision 1), with a 500 m window above it.
- **Softer about the ground.** A step is marked down for ground the road can't follow. With steep slopes, climbing corners
  and legs it can follow far more, so the marking eases (0.75 m to 2 m in the prototype).
- **Quicker.** Three quarters of the walk's time is the flood fill that asks, for every move, whether home can still be
  reached. Asked once a step it's the same answer for most moves. Giving an attempt up after 800 pieces, not 4000, takes
  the slowest tenth of walks from about 0.9 s to 0.5, for a slightly slower median.

**The levels** (`Levels`), all chosen at once as today, with:
- **more ways to climb**: a steep slope for three straights (two levels), and a climbing 30 m corner (one level) or 50 m
  corner (two) for its level twin, at a small cost, since a climbing corner can't be banked;
- **crossings held apart** (fact 3): both roads level at the crossing and at least two levels apart, whichever is on top.
  **Some are drawn taller**, three or four levels, from the route's seed, since his are;
- **legs cheaper than earth**: past 3 m, a metre of height costs 0.4 of what it did, so a road may carry on across a
  valley where today it would follow the ground down. With that, the prototype put 8% of its
  pieces on legs, against his 47%; a dial to try at the play, not a target.

**Legs or land**: the editor's own rule (`TrackEditor.StandsClear`, moved to where both can use it), so a generated road
goes up on legs exactly where a plain click would put it (decision 4). Such a track is written in format 4.

**Banks**: a corner taken fast becomes its banked twin, the 70 m corner and the U-turn included. **A 50 m corner the car
arrives at faster than its 20° bank holds becomes the steep one.**

**Stunts** (`StuntPlanner`), swapped in only where the footprint already is, each approved by the speed estimate, as today:

| Stunt | Takes the place of | Arriving at |
|---|---|---|
| Hump | two level straights | 75 km/h |
| Tabletop | three level straights | 72 |
| Short jump, long jump | as today, steep slopes now part of a run | 85, 110 |
| Loop | an S-bend | 90 |
| Corkscrew | a wide S-bend | 105 |

**The loop is placed first**, one on every track, and the rest go round it, so chance can't leave it out. Never on a
crossing or under one. The estimate reads the same plan the autodriver drives (`DrivingProfile`), on the road as
it's really laid, banked joints included. Both were held back only so version 1's seeds wouldn't move (BANKS-PLAN fact 8),
so `Lay`'s `holdBanks` switch goes.

**Checkpoints**: spaced as today, and **at least one on every crossing's loop** (fact 6). Never on a crossing or under one
(fact 7). About one loop in ten has no plain straight on it to hold one, and that walk is tried again.

**Surfaces**: now and then a stretch of two to four level straights becomes dirt or sand, from its own seed: never on legs,
in a stunt's run-up or right before a corner (decision 5).

---

## Pinned: nothing he has changes under him

- **Every track file that exists keeps its fingerprint**: his 26 and the game's three, from a scratch copy, before and
  after, line for line. Terrain, the bed, rocks and the existing piece files aren't touched.
- **Every oracle but two is unchanged.** `bank` drives seed 1, which becomes another track, and `pieces2` gains the wide
  S-bend at its end. Both go into `tools/oracles-baseline.txt` with the change that moves them.
- **`gen-5v1.json` still ships.** Seed 5 is his favourite, and version 2 makes another track of it.
- **It lands once.** Every slice changes every seed, so they're built on a branch and reach main together, as version 2. A
  code like `7v2` then means one track, never one of three drafts.

---

## Decisions

**All taken as recommended, 2026-12-24** (*"Yes, build it"*). Numbered so they can be answered by number; the
recommendation is first. That version 2 replaces version 1 outright, with no version 1 kept generating beside it, was his
word already (2026-11-29).

1. **Length: laps of 1 to 3 km, and sprints of 1 to 2.5 km.** Three laps where a lap is under 1.5 km and two where it's
   longer, so a circuit is a run of about two to four and a half minutes. Half the seeds stay circuits. The alternatives:
   **as today** (laps up to 1.5 km, sprints to 2), or **as long as his** (laps to 4 km), which run to six
   minutes and fill the grid.
2. **Crossings on about two tracks in three**, up to three on one, some of them tall. The alternatives: on **every** track,
   which costs variety, or on **a few**, as a surprise.
3. **Stunts: taken, 2026-12-23. A loop on every track** ("essential"), and about one more stunt beside it, humps and
   tabletops the commonest and a corkscrew on about one in three. This adds the wide S-bend, one more plain piece, which the
   editor gets too. As first asked, a loop or a corkscrew was on one track in three, from there being none on his own.
4. **On legs where the road stands clear of the ground**, the editor's plain click. The alternative: **raised land
   everywhere but at crossings**, as version 1, where a car that runs wide can drive back up. On legs it falls.
5. **A little dirt and sand**: a stretch on about one track in four. The alternative: **none**, and they stay the editor's.

---

## G1: the walk and the levels

- **Core:** the moves, crossings, a place for the loop, a length for each seed, the levels as above, legs, and the 70 m
  corner and U-turn banked.
- **Bench:** `--generate` reports crossings, how far apart they are, pieces on legs, climbing corners, and walks thrown away.
- **Checks:** 1000 seeds, none refused by `Lay` and none without a track; every crossing two levels clear; the levels on
  small routes against a search of every possibility; a median under 200 ms and nine in ten under 600; the same seed twice,
  the same track; his tracks' fingerprints.

## G2: stunts, banks and gates

- **Core:** the hump, the tabletop and the steep bank; stunts kept off crossings; checkpoints on every loop; the estimate on
  the autodriver's plan; `holdBanks` removed.
- **Checks:** every stunt in 1000 seeds is one the estimate approved; the route is the same with stunts on and off; no gate
  under a deck, and none of the crossings' loops without one; **a loop on every one of the 1000**.

## G3: the corkscrew and surfaces

- **The wide S-bend**: a piece file, a showroom station after the others, the palette, and its trials in `pieces2`.
- **Core:** the corkscrew swapped in for it; the surfaces stage and its dial.
- **Checks:** as G2, and the oracles but `pieces2` unchanged.

## G4: version 2, in the game

- **`TrackGenerator.Version` 2**, seeds 1 to 10 pinned under it, version 1's code and its own tests gone; the menu's words
  for an old code checked; the `track` oracle's limit of 300 seconds raised to suit long tracks.
- **Checks:** the `track` oracle on seeds 1 to 28 at 70%, **at least 20 clean**, version 1's share (10 of 14; the
  prototype's was 22 of 28 with a loop on each), and where one isn't, where; screenshots from above and from the car; the
  tests, the headless check, the oracles and CI; then a pull request, and main.

## G5: the play

His: **are these tracks he wants to drive, and are they as good as his own?** Too long, too many crossings, too high? Each
verdict goes into the worklog word for word, and the dials move by them. A dial moved after this is version 3, so it's worth
driving a good number of seeds before he shares a code.

---

## Order and why

The walk and the levels come first because everything else goes on the route they make, and because crossings are the only
part there was any doubt about. Stunts and gates next, since a crossing without its checkpoint is a shortcut. The corkscrew
and surfaces last, being the only slice that needs a new piece and the easiest to leave out if he'd like it sooner. One
landing at the end, so a version 2 code never means two tracks.

## As built, 2026-12-24

**1000 seeds**: none refused by `Lay`, none without a track; a loop on every one, a checkpoint between the two roads of
every crossing, and no stunt the estimate wouldn't approve on the finished road (the bench asks all of it now, so CI does).
A track takes about 110 ms (nine in ten under 160, the slowest about 1 s, four benches running at once).

| | |
|---|---|
| Length | sprints 1.2 to 2.6 km, half of them over 2.1; laps 1.1 to 3.0, half over 2.2 |
| Crossings | on two tracks in three; about half of them two levels apart, the rest three or four |
| Stunts | two on a middling track; besides the loop, a hump on half, a corkscrew on 30%, a short jump on 26%, a tabletop on 18%, a long jump on 3%; only the loop on 21% |
| On legs | 9% of pieces |
| Steep banks | on four tracks in ten |
| Dirt or sand | on 29% |

**Driven by the `track` oracle at 70%**, a clean run being the same as in fact 5:

| Seeds | Clean | |
|---|---|---|
| 1 to 56 | 47 of 56 | the last changes were made looking at these |
| 57 to 112 | 40 of 56 | how risky a slope down by a bend is was measured on these too |
| 113 to 140 | **22 of 28** (79%) | nothing was tuned on them; 20 of 28 were asked for |
| Version 1, 1 to 14 | 10 of 14 (71%) | |

At 80%, 13 of seeds 1 to 28 (version 1: 6 of 14). So it's about as hard on the autodriver as version 1. On seeds 1 to 112
every loop and corkscrew it came to was driven through, and a clean run is 1 to 5 minutes, half of them under two.

**Getting back on the road**: over 200 tracks, 3.5% of the roadside of raised land is steeper than the 25° bank, against
4.3% for version 1, about 30 m a track on both, nearly all in short stretches. Another 8% of the roadside is on legs, where
a car falls (decision 4). The tallest banks now stand at crossings and at the ends of legs, where they stop short for the
road below, so the `bank` oracle, which tries a track's three tallest, sticks on 7 of 48 on land (version 1: none of 75).

**What came out differently from the plan:**

- **Whether a track crosses itself is drawn first**, two seeds in three. Weighting the step over a road, as planned, never
  got past 58% of tracks however heavy it was, since some walks don't come near their own road.
- **The steep bank only goes between straights or slopes.** Three of the first 28 tracks had steep corners back to back,
  and the autodriver left the road on all three where one bank rolls into the next.
- **A slope down with a bend close by costs more**: 30 m of earth a level for each bend right before it, right after it or
  a tile after it. Per time driven, such a slope was near a failure 3 to 5 times in 100, and one with two pieces of straight
  road after it 0.6, as an ordinary corner is. It takes away a quarter of them; the walk often leaves no room to do better.
- **Five straights are a move too**, or the jumps nearly vanished: a short jump was on 14% of tracks without it.
- **The corkscrew's place is a move**, like the loop's.

---

## Levers, named now so nobody has to rediscover them

Each move's weight, and how much more a step over a road weighs; the most crossings on a track, how tall they're drawn, and
whether a road may cross under a corner or a slope (his do: a climbing corner under a straight is his commonest); the range
of lengths and the 500 m window; laps by length; the share of circuits; what a climbing corner costs; where legs start to be
cheaper than earth, and by how much; how soft the walk is about the ground; stunt density and each stunt's weight; the speed
at which a corner gets the steep bank; how often a surface changes and for how long; how many pieces an attempt gets.
