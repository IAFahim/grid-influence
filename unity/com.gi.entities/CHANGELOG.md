## Unreleased

- Both Gi plugins rebuilt with the spread rewind fix (root changelog, Fixed).
- Both Gi plugins include `Layer.Spread` for deterministic spread, decay and drift with
  optional barriers. The Burst process comparison checks smoke pages against the managed
  simulation on every frame.
- `Plugins/Gi/portable/Gi.dll` (IL2CPP players, Burst field jobs) rebuilt with the scalar
  transient `Process` and `Splat` loops shaped for vectorising compilers (root changelog,
  Changed); `coreclr/Gi.dll` rebuilt from the same source. Outputs are unchanged.
- `GiProcessSystem` runs `Process` across job threads: a Burst `BeginJob`, a Burst
  `IJobParallelForDefer` of `World.ProcessPiece` over the count `World.BeginProcess` returns,
  and a Burst `FinishJob`. The field, the frame tick, faults and token are byte-identical to the
  single `ProcessJob`, which still runs with `gi.process.pieces` 1, with no job worker threads, or
  while the flight recorder is attached. `Gi.Process` marks all three jobs, so its summed time is
  the total work across threads, not the wall time.
- **Breaking:** a Gi Sensor Authoring whose ticked sense has no binding row that writes it,
  or a row that reads another layer, has another Exclude Self, or ignores the sensor's Reach,
  Threshold or found tag, now logs an error naming the row to add or mend, and bakes nothing.
  Before, it baked and read 0 or the wrong layer without a word (#183).
- **Fix bindings** on the sensor Inspector adds rows for outputs without writers in one Undo step
  (`GiSensorBindings.Fix`). The check is `GiSensorResolve.Sensor`, shared by the baker and the
  Inspector.
- The Emitter, Splat and Sensor authoring components have Inspectors: **Layer** and **Stamp** are
  picked from the assigned profile, and the baker's errors show before any bake.
- Every authoring field has a tooltip with its unit (metres, ticks, -16..16).
- A layer is renamed with **Name** at the top of its Inspector (`GiLayerStack.Rename`, undoable;
  no blank or taken names).
- **Assets > Create > Gi > Stamp** (#184).
- The README starts with a designer walk-through: a sample, a field, a sensor, and what to check
  when nothing shows.
- `GiMirrorTests.TheHeatmapPaintsEveryCellWithThePaletteOfItsValue` reads the heatmap back on
  the GPU. Every pixel matches the palette within 2/255, including negative, partial and
  saturated cells, in the project's linear colour space.

## 0.2.0

- **Breaking:** `GiRestoreDriver`, `GiRestoreGate` and `GiRestoreStepSystem` are removed.
  Restore installs an in-flight fade with `World.Fade(…, elapsed)`, so it keeps its staircase
  with no per-tick `SetGain` replay. `GiRestore.Place(world, tables, state, out id)`,
  `GiRestore.Schedule(world, id, state)` and `GiRestore.Sources(world, tables, sources, map,
  beforeProcess)` lose their driver and tag parameters. `GiSaveRestoreSystem.Tag` and
  `FromTag` are gone (#139).
- **Breaking:** `GiRecordingCodec.Version` is 2. Recorder and lockstep hashes now come from
  Gi (`World.TileHash`, `World.LayerHash`), so version-1 `.girec` files are rejected; record
  them again (#139).
- `GiPulseSingleton.CreateWriter` waits for the previous frame's drain job. Call it on the
  main thread each frame you write, and hand the writer to jobs. Before this, a main-thread
  `Enqueue` could throw while the drain job ran, and a pulse could be skipped for a frame.
- The reconcile registers itself as the writer of `GiPulseMirror`, so `GiSave.Entries` and the
  restore path wait for the job that appends to it.
- `GiMirror` checks whether a tile is empty 8 bytes at a time. That check cost 0.103 ms per
  512 uploaded tiles and is now below Stopwatch resolution. The L8 perf test now really uploads
  512 tiles and steps real frames with the heatmap drawn: 0.32–0.84 ms in the CoreCLR and
  IL2CPP players on an RTX 3060, against the 0.5 ms budget (#180).
- Red-team fixes #171–#178: pulse lifetimes, job pulse writers, save, restore and snapshot
  edge cases, generation reuse, the guard under Burst, and hostile `.girec` input.
- `Plugins/Gi/coreclr/Gi.dll` rebuilt with the Burst-safe change detection (root changelog,
  Fixed); the portable build is byte-identical.
- `GiBurstProcessLawTests` runs `GiProcessSystem.ProcessJob` as Burst next to a managed
  `World.Process` twin for 67 frames and compares change feeds and tile sums, with a
  `[BurstDiscard]` witness that fails any frame that ran managed. On the Linux Editor it is
  Inconclusive while Burst disables the Gi.Entities jobs there (IAFahim/grid-influence#159).

## 0.1.1

- Field draw: the Refresh, Sources and Bounds jobs no longer carry `[BurstCompile]` — they
  read the library's static state, which Burst cannot compile, so every field-draw job has
  been silently running on the managed fallback since 0.1.0. Heat, Bindings and Publish
  now genuinely Burst-compile. No runtime behavior change.
- Zero warnings on Unity 7000.0.0a9 and a10: static-cleanup attributes on the static-state
  types, the current `FindObjectsByType` overloads, `CurrentAssemblies.GetLoadedAssemblies`,
  and a nullable-clean GiBenchmarks build.
- `compile.sh` fails on Burst errors, not just C# errors.
- Plugin DLLs build deterministically across environments (pinned `RepositoryUrl`).

## 0.1.0

- Initial Gi Entities adapter: authoring, baking, runtime systems, netcode gates,
  presentation (inspector, mirror, field draw), samples, and the editor test suites.
