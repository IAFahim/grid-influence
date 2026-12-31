# Changelog

## Unreleased

### Added

* `Layer.Spread` advances a field from a source layer on every tick. `Layer.Flow.TryCreate`
  sets four- or eight-way spread, decay and wind in Q16. An optional mask blocks transfers.
  `Layer.TryGetFlow` reads the settings back. History participates in snapshots, hashes
  and rewind. Worlds without spread layers keep their existing memory and snapshot sizes.

### Fixed

* A box narrower than one cell, placed between cell corners with both edges in the same
  cell, was weighted as `1 + its size` of a cell instead of its size. Reads, hashes and
  snapshots of worlds that hold such a box change (#229). `TryRestore` now refuses an older
  snapshot with a live deposit that could leave influence behind after a move or removal
  (#233). Rebuild those worlds from source. Versions 4 and 5 use the same header on both
  sides of #231, so this includes affected placements saved immediately after that fix.
  Other deposits keep their existing format.

* A spread layer now rewinds to the same tick as its sources. A `Record` made while a rewind
  was waiting for its next `Process` kept the older pages, and a `Rewind` without a journal
  left the replay pending. In both cases a later tick paired the older field with newer
  sources.

* **`Layer.MirrorReads(world, layer, enabled)`: an opt-in dense copy for column reads.** A
  mirrored layer keeps one `short` per cell plus a one-cell zero border, `(Size + 2)² × 2` bytes
  per grid (2.1 MB at 1024²), updated by `Process` from the tiles it changed and cleared by
  `Clear`. `SenseColumn` and `SenseGradientColumn` on a one-grid world then read it with four
  gathers per eight agents and no page lookups. Results are bit-identical to the paged reads; a
  layer that is not mirrored costs nothing extra. Off by default; `enabled: false` frees the
  copy. On a shared Xeon (AVX-512) host, frame C's fused reads drop from about 8.0 to 3.0 ms
  for about 0.4 ms more `Process` and 2.3 MB more memory. Only grids of up to 4 MB (about
  1448² cells) get a copy: frame W's 2048² layer got slower with one (reads 3.7 to 5.3 ms,
  `Process` about 1.7 ms more), so larger grids keep reading the tile pages and cost nothing.

* **`World.SenseAreaColumn` takes an optional scratch block.** `World.AreaScratchLength(world, count,
  reach)` gives its length. Large batches then read in tile order from running row sums and return
  exactly what the overload without scratch returns. On a shared cloud Xeon, a million radius-64 reads
  that each exclude their own source went from about 11,400 to 500 ns each. Small batches use the
  ordinary read. `--frames B1-area64 --areas column` measures it.

* **Crowds of moving boxes are swept in tile order.** When at least 4,096 sources changed and the
  moving boxes average 16 or more per tile, `Process` groups them by tile and adds each tile's sum
  once, instead of touching the tile planes in source order. Pages, hashes and changed tiles are the
  same. A world that moves a million boxes keeps 12 MB more memory. Smaller or sparser changes use
  the ordinary sweep.

* **Process pieces.** `World.BeginProcess(world, pieces)`, `World.ProcessPiece(world, piece)` and
  `World.FinishProcess(world)` split one `Process` so a host can run tile publishes and fused
  transient box tiles on its own threads. The result is byte-identical to `Process` (pages,
  summaries, tile and layer hashes, epochs, changed lists), Gi starts no thread, a skipped piece
  is finished serially, the window allocates nothing and `WorldCtx` keeps its size. Plain
  `Process` is unchanged.

### Changed (breaking)

* **Each world owns its stamp catalog (#179).** Every stamp factory and stamp call now takes
  the world first: `Stamp.Box/Tent/Bell(world, width, height, value)`,
  `Stamp.Disk/Cone/Dome(world, radius, value, arc)`, `Stamp.New(world, samples, width, height)`,
  `Stamp.Free(world, stamp)` and `Stamp.TryGetSpec(world, stamp, out spec)`. A stamp id names a
  stamp only in the world that made it, and the same build order gives the same ids in every
  world. `World.Free` releases the catalog with the world, and a reused handle starts with an
  empty catalog. `Stamp.Free` checks and flushes only its own world. The factories throw
  `ArgumentOutOfRangeException` (`world`) for a dead world; `Free` and `TryGetSpec` return
  false. The process-wide catalog, `World.FlushKernels` and the stamp part of
  `World.Teardown` are gone. Cell values, the pinned corpus and frame checksums are unchanged.
* **Snapshot format `GISN` version 4.** A snapshot carries every live stamp's definition
  (kind, size, value, arc, and raster samples) with its fingerprint. `TryRestore` rebuilds a
  missing stamp at its id, keeps an identical one, keeps stamps the snapshot does not name, and
  refuses a stamp that differs. Version 3 snapshots are refused.
* **Unity adapter.** `GiWorldBuilder` bakes the profile's stamps into the world it builds;
  `GiWorldBuilder.TryBuild` and `Release` lose the registry argument, and `GiWorldBuilder.Bake`
  makes one stamp in a given world. `GiStampRegistry`, `GiRuntime.Stamps` and
  `GiBuildStatus.StampLimit` are removed. `GiOrphans` becomes `GiLiveWorlds` (`Count`,
  `Reclaim`), which frees leftover worlds and with them their stamps. The runtime panel's
  "Stamps used" row reads the selected world.

### Added

* **`World.TrySense` and `World.TrySenseGradient` with `ownX, ownY`** read a transient layer minus
  the reader's own splat made at another point, such as a look-ahead splat at `x + v·τ`. The answer
  equals splatting without that agent, for Box, Tent, Bell and Disk stamps, as tests check.
* **`FieldView.TryWindow(x, y, reach, out center, out stride)`** hands out the published page when
  the square of cells within `reach` of `(x, y)` lies in one present page, and returns false
  otherwise; **`FieldView.Window(x, y, reach, scratch, out stride)`** copies the square into the
  caller's scratch when it does not. Reads through the window equal the indexer on every cell.
* **`FieldView.Raycast(x, y, dirX, dirY, maxDistance, threshold, out hitX, out hitY, out value)`**
  walks the cells a ray crosses and returns the first at or above `threshold`, stepping through
  tiles whose summary maximum is below it. Answers equal a cell-by-cell march, as tests check.
* **`Stamp.Wall(world, length, thickness, fringe, value, oneSided)`** bakes a straight wall: a
  `length × thickness` core at `value` and a fringe that falls off linearly over `fringe` cells.
  `oneSided` keeps the fringe on the left of the wall's direction after `World.Turn`.
* **`samples/steering`** shows field-tier steering on these reads: a look-ahead and a current
  transient layer, 9 candidate velocities scored per agent on any number of threads, a walled
  arena, and a raycast guard. It prints the same position hash at 1 and N threads and allocates
  0 B per warm frame.

None of these are called by existing paths and none add state, so frame checksums and gate
timings are unchanged.

### Changed

* **The scalar build's transient `Process` and `Splat` are shaped for compilers that vectorise.**
  The `netstandard2.1` build (the `portable` plugin that IL2CPP players load and Burst compiles
  for the five field jobs) has no hand-written SIMD. Its fused box filter now sums and slides
  whole stage rows instead of walking one column at a time through the page table, and builds
  each output row in one branch-free pass (window sum, saturate, merge, change bits, row sum
  and row max). The `Splat` tail takes in-grid points on existing pages straight into the
  histogram before it falls back to the general path. Cell values, tile hashes, frame
  checksums and both `--verify` legs are unchanged, and the `net10.0` vector paths are not
  touched. On .NET's JIT (which does not vectorise) frame C's `Process` drops by about a
  quarter and `Splat` by about an eighth; the same loops built with clang `-O3` (the LLVM back
  end Burst uses) are about 4x faster than the old ones and vectorise for NEON on arm64.
* **Transient `Process` does less work per tile.** The fused box publish steps its row pointers
  instead of recomputing them from the page table on every row, hashes the published pages
  four tiles at a time after the tile loop instead of in one serial chain inside it, sums and
  maxes each row with `pmaddwd` and `phminposuw` on x86, and prefetches the next tile's field
  page. Cell values, tile hashes, layer hashes and frame checksums are unchanged. Frame C's
  `Process` drops by about a fifth on a shared Xeon (AVX-512) host.
* **Column reads and `Splat` use hardware gathers where AVX2 is present.** The vector read
  paths gathered taps with eight scalar loads and lane inserts; on AVX2 hosts they now issue
  `vpgatherdd`, and the window path reads left and centre with one gather. The scalar build,
  the Vector128 path and hosts without AVX2 keep the portable gather. Outputs are identical:
  frame checksums and both `--verify` legs are unchanged. Frame C's fused reads drop from
  about 6.9 to 4.7 ms on a shared Xeon (AVX-512) host.
* **Explain Cell measures only sources that can reach the cell (#182).** `GiExplain.Cell` skips a
  source whose padded, scaled stamp cannot reach the point before the leave-one-out read, so a
  far source costs one comparison. The answer is the same as measuring every source, as a test
  checks over 2,400 probes with turned and scaled sources on two grids.
* **`ChangedMask` reads only the tiles a row can see.** On a world with one grid, a reach-zero
  mask quantizes 64 rows at a time with the column-read quantizer and tests each row's own tile
  along its path up the epoch pyramid, reusing the answer while rows stay in one tile; a disk
  that touches at most 16 tiles tests those tiles directly, and a larger disk keeps the pyramid
  walk. Answers equal `World.Changed` on every row, for every `since`, as tests check against the
  walk. Frame B1's changed stage drops from 47.5 to 8.2 ms (1M agents) and a reach-24 mask over
  100k agents from 7.7 to 6.2 ms; frame checksums are unchanged.

## 2.0.0-alpha.4 (2026-12-02)

### Added

* **`World.Fade(world, source, from, gain, ticks, elapsed)`** installs a fade that has already
  run `elapsed` of its `ticks`. The source takes the gain the uninterrupted fade has at that
  point, and later steps land on the same ticks. The write journals for `Record`/`Rewind` and
  keeps the `MaxGain` clamp. A finished, empty or flat fade sets the target and clears the fade.
  Restore code no longer has to replay the staircase with `SetGain` (#139).
* **`World.TileHash(world, grid, layer, tile)`** reads one tile's term of the incremental
  layer hash: the same FNV-1a 64 page hash that `World.LayerHash` XORs together. It returns 0
  for an empty tile, a tile outside the grid or an absent handle. Hosts can find which tiles
  of two worlds differ without reading cells (#139).

### Fixed

* **Changed history for never-changed tiles after 2^31 ticks.** Tile epochs start at 0, and
  once the tick passed 2^31 every never-stamped tile read as changed for a `since` in the
  negative half (`ChangedTiles(t - 1)` returned the whole grid). Every 2^16 ticks `Process` now
  raises any epoch older than `2^31 - 1 - 2^16` ticks to that age and rebuilds the epoch
  pyramid, and a layer allocated once 0 has aged past that point, or after the tick has wrapped
  through 0, starts at it, so its untouched tiles never read as changed at tick 0. `TryRestore`
  keeps the wrap state, applies the same rule and always rebuilds the pyramid from the restored
  epochs. Every live epoch then stays within 2^31 - 1 ticks of the tick, so the serial
  comparison is a total order and `Changed`, `ChangedMask` and `ChangedTiles` are exact for any
  `since` up to `2^31 - 1 - 2^16` ticks back, including across the wrap to 0. An older `since`
  can report a clamped tile as changed and never misses one. This also covers the restore and
  first-stamp cases of #189. The mark epoch skips 0 when it wraps, so a snapshot taken after a
  mark rollover restores.
* **Snapshot version 5 for worlds past the epoch window.** A world whose epoch baseline is 0
  (it has not wrapped through 0 and is under `2^31 - 1 - 2^16` ticks old) still writes version 4.
  Any other world, including a wrapped world with no layers, writes version 5: one flags byte
  after the fold limits records the wrap, and page-free epochs equal to the baseline are left
  out, so the snapshot stays sparse. The reader accepts versions 4 and 5. A build that reads
  only version 4 refuses a version 5 snapshot. Version 4 output is not always byte-identical to
  the earlier version 4 writer, because a restored layer saved again now keeps its page-free
  change epochs.

* **Change detection under Unity Burst.** Burst compiles vector `~` (`OnesComplement`) on
  `System.Runtime.Intrinsics` vectors to all bits set (IAFahim/sv#131; `int16` lanes too), so
  in a Burst job `Publish256`/`Publish128` and `Combine256`/`Combine128` marked every
  republished or recombined tile as changed: `ChangedTiles`, `Changed`, `ChangedMask` and the
  epoch pyramid over-reported while cells, sums and maxima stayed exact. The four sites now
  accumulate `published ^ cells`, the form the whole-row publishers already use. .NET results
  and pinned hashes are unchanged.

## 2.0.0-alpha.3 (2026-10-20)

### Added

* **Snapshots.** `World.SnapshotSize(world)` and `World.TrySnapshot(world, destination, out
  written)` serialize a whole world — grid specs, layer recipes, every source column including
  dead slots and generations, fade/expire schedules, deposit records, live-tile planes and
  summaries, change epochs, and the transient deferred-clear state — into a caller-supplied
  little-endian buffer (`GISN` version 2) with zero managed allocation. Capture requires a
  quiescent world: no mutation since the last `Process` and not recording. `World.TryRestore(world,
  data)` rebuilds that state into an empty world: two passes (validate, then apply) so a malformed
  or tampered buffer never half-mutates the target and never throws — refusing, beyond
  structural checks, every state no API sequence can produce (alive columns or records on
  transient/derived layers, mark epoch 0, out-of-range fold limits, impossible `Reads` masks,
  sparse pairs naming live tiles, derived summaries disagreeing with their pages), hashes recomputed to equal the
  capture-time values, in-flight fades and expiries resuming on their original ticks, `Changed(since)`
  answering across the boundary, and the free ring rebuilt canonically like `Rewind`'s. Stamps are
  carried as id + content fingerprint; a restore refuses if the live catalog's stamp under that id
  was baked differently. Sample: `samples/world` `Rollback`.

## 2.0.0-alpha.1 (unreleased)

The engine is rebuilt around change-rate work: `Process` re-emits only the sources whose snapped
state changed, directly into per-tile planes, and publishes only the tiles they touched. The public
surface is still `World`, `Grid`, `Layer` and `Stamp`; the additions are nested.

### Breaking

* **Source ids.** `Place` returns `World.SourceId(uint Slot, uint Generation)` instead of an `int`.
  Every scalar mutator, `TryGetSourceSpec`, the column calls (`SourceId*`), batch commands and
  results, and `TransformRange.Sources` take it. Generations are 32 bits, a slot is retired when its
  generation reaches `uint.MaxValue`, and free slots are reused first-in first-out. There are no
  `int` overloads.
* **Precision.** `Layer.New(world)` still means `Layer.Precision.Exact` (1/256 cell, 65,536 angles);
  `Layer.New(world, precision)` takes `Exact`, `Half`, `Quarter`, `Cell` or `new Precision(phaseBits,
  turnBits)`. A source costs work only when its snapped key changes, so crowds should pass `Cell`.
* **Residency.** `Layer.New(world, Layer.Residency.Transient, precision)` creates a layer that
  forgets its contents every `Process`; it is written with `World.Splat` / `World.BeginSplat` and
  rejects `Place` (`WriteStatus.WrongResidency`).
* **`Changed` means published bytes.** A tile has changed when its published `int16` bytes differ
  from those of the previous `Process`, whichever code path ran. `Changed`, `ChangedTiles` and
  `ChangedMask` follow it; `ChangedTiles(world, grid, layer, dst)` now lists tiles in ascending index.
* **Statuses.** Mutators return `World.WriteStatus` (`Place` also has an overload with `out
  WriteStatus`); column reads return `World.ReadStatus` instead of `bool`. Scalar reads still
  return `bool`.
* **Caps.** A stamp footprint after scaling may not exceed 512 cells per axis (`Place` →
  `InvalidStamp`, `Scale` → `CapacityReached`), and a disk read's reach may not exceed 4,096 cells.
* **Exact overflow.** The 1.x plane limits (a wrap at 1,048,576 stacked max-amplitude boxes or 4,096
  tents) are gone: planes fold into wide planes before they could overflow, and totals saturate once.
* **Removed** (all were internal or documented as unsupported surfaces of 1.x): the resolve worker
  pool and the `SerialOnly` switch, the rebuild-from-bins crowd path and its heuristics, the timer
  heap, the difference and dense planes, and the per-world op pipeline. `World` is single-threaded.

### Added

* `World.Splat`, `World.BeginSplat`/`SplatWriter`, `World.View` and `World.FieldView`, the fused
  `SenseGradientColumn` overload with values, `TrySense`/`TrySenseGradient`/`TrySenseArea` overloads
  that exclude a splat made at the query point, `Grid.SpatialKeys`, `Grid.SortByKeys`, `Grid.Disorder`.
* `World.Memory(world, out storeBytes, out liveTiles, out pages, out kernelEntries, out liveSources)`:
  the tooling read-out. Summed plane-store bytes, live tiles, live slab units, occupied kernel-cache
  entries and live sources, allocation-free, zeros for a dead handle.

* `World.Teardown()`: runtime teardown for domain/code reload. Once no world is live, frees the
  stamp payloads and every process-wide pool so the next creation call starts pristine; returns
  `false` and changes nothing while a world is live, and keeps slot revisions increasing across
  teardowns so pre-teardown tokens stay refused.
* `World.TryGetSchedule(world, source, out gain, out fadeFrom, out fadeTo, out fadeTicks,
  out fadeTicksLeft, out expireTicksLeft)`: the schedule read-back for exact saves. False for dead
  or unscheduled sources; reports the current gain, a stepping fade's ends, duration and ticks left,
  and an expiry's remaining ticks, allocation-free.
* `benchmarks --frames|--gate|--floor|--area|--region|--splat|--kinds|--order|--changed|--view`,
  `tools/fuzz`, a reference interpreter and a committed golden corpus under `tests/Gi.Tests`, and a
  determinism matrix in CI.
* Exact exclusion of a source's own contribution from cached kernel taps, an epoch pyramid behind
  `Changed`/`ChangedTiles(since)`, and a generic `Pyramid<T, TOp>`.

### Fixed

* A published page that rounded to all zeros dropped its tile together with sub-unit tent or bell
  residue, so later deposits started from a lost partial sum.
* An exclusion by the id of a source whose removal was pending, after another source reused its slot in
  the same frame, excluded nothing (or the old deposit for the new id).
* A raster stamp placed at a scale other than 1 could sample taps outside its one-sample border and add
  whatever bytes lay next to the stamp's buffer to a few edge cells. Such taps are zero by definition and are
  now skipped; seven golden-corpus streams (23 frames) had recorded the stale bytes and were regenerated.
