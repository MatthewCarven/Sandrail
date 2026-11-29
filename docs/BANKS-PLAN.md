# Banks through a joint: two banked corners that meet

> Planned 2026-11-29, before any code, at his ask: *"should two side by side corners have a flat area between them? Like
> how difficult is this to implement"*, then *"Just plan"*. Asked which flat area, he picked **the bank at the joint**:
> where two banked corners are joined back to back, the road goes flat. Read [PIECES-PLAN.md](PIECES-PLAN.md) first (its
> "Pinned", and P1 and P3 on how a bank eases) and [M2-PLAN.md](M2-PLAN.md)'s model. Every figure here was measured on
> scratch pieces and scratch tracks, none of them kept. **His four decisions were taken the same day** (at the end).
>
> **B1 and B2 were built the same day** at his *"Ok its a go on the plan"*, with everything in "Pinned" holding. The
> worklog has the figures: 1000 seeds' files byte for byte, the 22 tracks' old and new fingerprints, the 18 oracles
> unchanged, and the sprints and Seed 5 before and after. **B3, his play, is next.**

Every banked corner eases its bank in from flat over its first half and out to flat over its second (M2's ease, 0.5), so
it meets a straight on the flat. Two banked corners joined meet on the flat too. At the joint the road lies level while
it's still turning at full curvature: its outer edge comes down 3.4 m to level and goes back up. That's right where the
curve changes sides (an S) and wrong where it doesn't. **So the answer to his question is no: two banked corners turning
the same way shouldn't have a flat between them.** What the flat costs is measured below. A car held to the road loses a
little, and only on 30 m corners. The autodriver loses a lot.

What ships, at his word:
- **B1**: the bank carried through every such joint, in Core, on every track, generated ones included. The fingerprint
  names it, and the generator stays version 1, making exactly the placements it makes today.
- **B2**: the game and the editor drawing it.
- **B3**: his play.

About a day of work before the play. **What moves**: 22 of his 45 tracks, `gen-5v1` among them, and nine of seeds 1-10,
each with a new fingerprint. His ghosts and profile sheets for those are orphaned; he'll delete his sheets and ghosts
himself (*"I'll delete my sheets and ghosts"*), and the game deletes nothing.

Out of scope, on purpose:
- gradual ends for the 20° corners (P3's transition): a lever, but it would move every track with a banked corner;
- a bank eased into a flat corner (decision 2);
- the generator choosing anything differently (decision 3).

---

## What's there already

- **The ease.** Every banked piece has `TurnStep.Ease` at 0.5, and since the field isn't nullable it's written into every
  fingerprint. `TurnCentreline.BankShare` ramps the bank by smoothstep, from flat at each end to full at the middle. So a
  90° banked corner has its full bank at one point: its middle.
- **Gradual ends** (P3, `TransitionTurnCentreline`): a turn that's straight wherever it's flat. Only the steep corner has
  them, so it already meets anything flat and straight.
- **Pillars** (X1) are worked out by `Lay` from where the pieces are and never kept in the file (`PlacedPiece.Pillars`).
  The editor rebuilds a piece when that changes (`EditorView.Rebuild`). A bank held at a joint is the same kind of thing.
- **The autodriver's plan reads the bank from the road's frames** (`RacingLine`), so whatever the road does, the plan
  follows.

---

## Ten facts that shape it

1. **Joined banked corners are common.** 45 tracks are sound: his 42 saved ones (a scratch copy) and the game's 3. Of
   those, 22 have two banked arc corners turning the same way back to back, 39 joints in all:
   - five he built: `2` (10 joints), `test01` (4), `test02` (2), `3` and `4` (1 each);
   - sixteen generated tracks he saved;
   - the game's own `gen-5v1`.

   Nine of seeds 1-10 have one, and 590 of seeds 1-1000. **Most are the 30 m corner into itself** (22 of his 39 joints,
   586 of the 861 in 1000 seeds), since the generator banks the 30 m corner most. The shakedown and the crossover have
   none.
2. **Joints that turn opposite ways (an S) must pass flat**, since the bank changes sides where the curve does. There are
   30 in the 45 tracks. **A banked corner into a flat corner** turning the same way (30 joints) goes flat only so the flat
   corner can stay flat. Neither changes here. The steep corner's joints (2, both in `test02`) are already flat and
   straight.
3. **A bank carried through meets edge to edge.** Every banked arc is 20° and pivots on its inside edge, lifting its
   middle 1.7 m. So two corners holding their bank at a joint meet position for position and up for up at any radius,
   30 m into 50 m as well as 30 into 30.
4. **A car held to the road gains 5 km/h on 30 m corners and nothing measurable on 50 or 70.** Measured with `pieces2`'s
   corner trial: the speed held by throttle and brake, steered down the middle, in steps of 5 km/h. It was run on
   scratch pieces of each pair:
   - **joint flat**: two 90° corners in one piece, joined as today;
   - **bank through**: one 180° turn eased over its outer quarters, which is exactly the same two corners holding their
     bank at the joint.

   Speeds are as the car came in:

   | Pair (180°) | Flat, no bank | Joint flat (today) | Bank through | One corner alone |
   |---|---|---|---|---|
   | 30 m (94 m long) | 59 | **64**, off at 69 just past the joint | **69**, off at 74 in its full bank | 69, off at 74 (P3) |
   | 50 m (157 m) | 74 | 89, off at 94 before the joint | 89, off at 94 in its full bank | 89, off at 99 (P3) |
   | 70 m (220 m) | 79 (one corner, P1) | 103, off at 108 just before the joint | 103, off at 108 in its full bank | 99, off at 108 (P1) |

   On 30 m it's the flat joint that loses the road, and it costs 5 km/h: today the pair holds less than either corner
   alone, and with the bank through it holds what one corner does. On 50 and 70 m the car leaves the road at the same
   speed either way, and with the bank through it does so in the full bank. **There the 20° bank itself is the limit,
   not its ends.** The textbook sum says 125 km/h at 50 m, so something in the car holds it back. That isn't pinned
   down, as with the steep corner's springs and steering lock.
5. **The autodriver loses most: about 0.8 s a pair.** It was measured on two scratch sprints. Each is a long straight, a
   right-hand pair, a straight back, then a left-hand pair: 688 m on 30 m corners, 1334 m on 50 m. The two versions of
   each are identical in every metre except the joints. The `track` oracle, by caution:

   | Sprint | 70% | 80% | 90% | 100% |
   |---|---|---|---|---|
   | 30 m, joint flat | 30.05 | 29.08 | off, stuck in a pair's second corner | off, stuck the same |
   | 30 m, bank through | 28.43 | 27.41 | finished, 37 s off the road | finished, 12 s off |
   | 50 m, joint flat | 44.16 | 43.01 | off, stuck in a pair's second corner | off, stuck the same |
   | 50 m, bank through | 42.46 | 41.18 | **40.20, clean** | finished, 13 s off |

   It's 1.6-1.8 s a sprint, and the 50 m sprint is clean one caution higher. **Why**: the plan reads the joint as what it
   is, a flat corner at full curvature, so it slows down in the middle of the pair, where the car could have held on
   (fact 4). With the bank through, it plans the pair as one banked corner. So every autodriver run and profile row on a
   track with these joints pays for the flat.
6. **A rule worked out when the track is laid isn't in the fingerprint.** The fingerprint reads three things: the track
   file; every piece it uses, as the catalogue has it; and, on generated ground, the bedded heights and the rocks. A bank
   held because of a neighbour is in none of them. A road changed that way would keep its old fingerprint, so a ghost
   would play on a road that had moved under it, and a profile row would be filed beside rows from the old road. On
   generated ground the bed would move and show it (the outer edge stands 3.4 m up at the joint), but on the plain
   nothing would. **So the fingerprint must read the held joints itself.**
7. **What moves.** 22 of the 45 tracks change road and fingerprint (21 fingerprints, since `gen-5` and `gen-5v1` are the
   same track); the other 23 keep both.
   - **Ghosts**: 15 of the 22 have them, about 1,100 in all, nearly all profile bests, his own bests on Seed 5 and on `4`
     among them.
   - **Sheets**: of his profile sheets today, Seed 5's.
   - **Seeds**: nine of seeds 1-10 drive a different road from the same placements.
8. **The generator lays its route to choose stunts.** It hands its stunt planner `Build(pieces).Lay(catalogue)`, and the
   planner approves each jump and loop by a speed estimate over that laid road (`SpeedEstimate.Achievable`). If that road
   held its banks, the estimates would change, and with them which stunts a seed gets, so its placements could change.
   **So the generator's own estimates must read the joints flat**, as today. Then every seed makes the same file, and
   only the road it's driven on carries the bank through.
9. **`TheGeneratorVersionPinsItsTracks` pins the seeds' fingerprints, not their files.** Nine of its ten will move,
   although the generator's output doesn't. Changing a piece's shape would move them just the same, so they're re-pinned
   under version 1 (decision 3), and the generator's files are held instead (the bench's `--generate --save` over 1000
   seeds, before and after, file for file).
10. **A held bank changes clearance.** At the joint the outer edge stands 3.4 m up, where today it's level. A deck
    crossing over a joint has less room under it (PIECES-PLAN fact 4), so `Lay` must measure with the held bank. No
    generated route crosses itself, and the crossover has no joined banked corners. Whether any of his tracks has a deck
    over a joint was for B1 to check: none has, since all 45 stayed sound.

---

## The model, written down

**A joint** is where one route piece's way out meets the next one's way in. On a circuit, the last piece's way out and
the first one's way in are a joint too.

**The bank carries through a joint**, on every track, when all of these hold:
- the two steps that meet there (the last step of the piece before and the first step of the piece after) are both arc
  turns, with no `transition` and no `rise`;
- both are banked by the same angle;
- both turn the same way on the grid (a turn's angle, times −1 when mirrored).

Then the piece before holds its bank all the way to its way out, and the piece after holds it from its way in: no ease at
that end. Each piece's other end eases as today. Seen from above nothing changes: tiles, way out, centreline and length
stay the same.
- A corner between two such joints is banked end to end.
- Two 90° corners of one radius become a 180° turn with its bank full from 45° to 135°. That's what facts 4 and 5
  measured.

**`Lay` works it out** from where the pieces are, as it does pillars: `PlacedPiece.HoldsBankIn` and `HoldsBankOut`. It's
never kept in the file, and no piece or track file changes. In the editor a track is unsound while it's being built, so
joints are found by connection, and a corner laid onto a corner shows its held bank at once.

**The fingerprint reads the held joints** (fact 6). A track with any folds in which of its pieces hold their bank at which
end, and a track with none is hashed exactly as today. So the fingerprint changes exactly where the road does: on the 22,
not on the other 23.

**The generator reads its joints flat** (fact 8). Its stunt planner's lay asks `Lay` for joints flat, as today, so its
estimates and its output are the same to the bit. The track it hands back is laid as every track is, with its banks
through, and so are the bed and the rocks under it.

**Everything that reads the road** sees it without knowing about joints:
- the slab and its collider (`TrackView`);
- the racing line and its plan (`TrackRacing`);
- the bed and rocks on generated ground;
- clearance and legs (`Stacking`).

**The editor** rebuilds every piece whose held ends change, as for pillars, so laying or erasing a corner redraws its
neighbour. There's no key and no setting.

---

## Pinned, and what isn't

He's agreed to orphan his ghosts and sheets on the 22 tracks (decision 1). Everything else stays.

- **Every track without such a joint** keeps its road and its fingerprint: 23 of the 45, the shakedown and the crossover
  among them (the shakedown's is pinned by a test). The bench's `--fingerprints` runs on a fresh scratch copy of his
  tracks before and after every slice. The other 23 must match line for line, and the 22 that change are listed in the
  worklog with old and new fingerprints.
- **The generator's output, for every seed.** The same files, byte for byte, over 1000 seeds, and the version stays 1.
  Its pinned fingerprints are re-pinned, with the worklog saying why (fact 9). `gen-5v1.json` is the same file, with a
  new fingerprint.
- **The pieces.** No piece file changes, and no field is added to a piece: the hold belongs to the placement, worked out
  at lay time.
- **The oracles stay byte for byte, all but perhaps `bank`.** It climbs seed 1's three tallest banks from rest, and seed 1
  has two joints. If one of those banks is at a joint, its line changes, and the worklog says which and by how much. Every
  other oracle drives the shakedown, the showroom or the test ground, which have no joined banked corners.
- **The showroom, the palette and the stock car.**

---

## Decisions

Numbered so they can be answered by number; the recommendation was first. **All four were taken 2026-11-29.** Decision 1
went against the recommendation: always, on every track, generated ones too. A follow-up question confirmed it (*"Every
track, generated too"*), with *"I'll delete my sheets and ghosts"*. Decisions 2 and 3 were as recommended. Decision 4
went the other way and is folded into decision 1.

1. **How it's turned on: always, on every track, generated ones included** (his pick). The alternatives offered:
   - **a switch on the track** (recommended): on for new tracks, off for every existing one until he turned it on;
   - **banked hairpins instead**: three new pieces, a 180° on 30, 50 and 70 m with the bank through by construction (the
     scratch pieces measured here), with no Core code and nothing moved;
   - **leave it flat.**
2. **Which joints: turning the same way, both banked arcs of the same angle** (as recommended). The alternative also
   eased a bank across a joint into a flat corner turning the same way, which banks part of a flat piece.
3. **The generator stays version 1** (as recommended). With decision 1, that means its placements stay exactly as they
   are and its tracks are driven with their banks through (facts 8 and 9). The alternative was a version 2, with
   version 1 kept generating beside it so every v1 code still makes its track (PIECES-PLAN fact 10): days of work for
   0.8 s a pair.
4. **His existing tracks: turn it on for the five he built** (his pick, against "all stay off, he chooses"). Decision 1
   turns it on for every track, these five included.

---

## B1: the bank through a joint, in Core

About half a day with tests. **Built 2026-11-29.**

- **Core**:
  - `TurnCentreline` takes its ease at each end separately, and a held end has none.
  - `PlacedPiece.HoldsBankIn` and `HoldsBankOut` are worked out in `Lay` on every track (by connection on an unsound
    one), and `Road()` passes them on.
  - `Lay` can be asked for joints flat, and the generator's stunt planner asks for that.
  - `TrackFingerprint` folds in the held joints when a track has any.
  - `Stacking` measures clearance with the held bank. It reads `Road()`, so it may need nothing.
  - `TheGeneratorVersionPinsItsTracks` is re-pinned under version 1.
- **Checks**:
  - Two joined 90° corners holding their bank are the 180° eased over its outer quarters, frame for frame, to a
    millimetre.
  - Held joints meet in position and up, 30 into 30 and 30 into 50.
  - An S joint, a banked corner into a flat one, and the steep corner's joints are untouched.
  - The 23 tracks without such joints keep their fingerprints, line for line, from a fresh scratch copy.
  - The 1000 seeds' files are identical before and after, `Lay` refuses none of them, and `SeedFiveShipsAsVersionOne`
    still holds.
  - A deck over a held joint is measured with its raised edge.

## B2: in the game and the editor

A few hours. **Built 2026-11-29**, all but the editor's keys-alone check, which is left to his play.

- **Game**: the editor rebuilds pieces whose held ends change. Nothing else changes, since everything reads the road.
- **Checks**:
  - The `track` oracle on the two sprints of fact 5, built of ordinary corners. They now carry the bank through by
    themselves, so the times should come out near the "bank through" rows.
  - `gen-5v1` at 70, 80 and 90%, before and after.
  - Screenshots of a joint, from the car and from the editor, before and after.
  - A pair laid in the editor by keys alone, its joint redrawn as the second corner goes down and again when it's
    erased.
  - `dotnet test`, the headless check, and `pwsh tools/oracles.ps1` byte for byte, with `bank` explained if it moves.

## B3: his play

He drives his tracks with joined banked corners: `test01` (four 70 m corners in a row), `2` (ten joints) and Seed 5. The
question: does the joint feel right now? His verdict goes into the worklog verbatim, and it passes on his word. Once his
sheets are cleared, Profile unprofiled cars drives every track's new fingerprint afresh overnight.

---

## Levers, named now so nobody has to rediscover them

- **The ease (0.5)**: how far into a corner the bank takes to come in. With joints held, it matters only at a run's two
  ends.
- **Which joints count** (decision 2).
- **Gradual ends for the 20° corners.** A run's two ends are still flat at full curvature, and P3's transition is what
  mends that. It's a later question, because it moves every track with a banked corner unless it comes as new pieces.
- **Whatever caps a 20° bank at 50 and 70 m** (fact 4): not the joint, and not yet pinned down.
