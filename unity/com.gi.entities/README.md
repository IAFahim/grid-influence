# Gi Entities

Sparse tiled integer influence fields for Unity Entities.

Gi is a standalone .NET library for influence fields: grids of `short` cells that entities deposit
into and read back. This package runs it inside ECS — entities emit influence, splat into transient
layers, sense the field through bindings, and editor windows show what the field looks like.

The public surface is four handles — `World`, `Grid`, `Layer`, `Stamp` — and this package keeps to it.

## Requirements

- Unity **7000.0.0a22** (CoreCLR editor or IL2CPP; there is no Mono in Unity 7).
- The builtin Entities, Collections, Burst and Mathematics modules of that editor.
- Zero external package dependencies. Optional integrations activate automatically when installed or explicitly defined: `GI_QUILL` (BovineLabs Quill installed: debug field draw), `GI_SAVANNA` (BovineLabs Core installed: save tags), `GI_BOVINELABS_CORE` (BovineLabs Core installed: LZ4 flight recorder).

## Install

Add `com.gi.entities` to `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.gi.entities": "https://github.com/IAFahim/grid-influence.git?path=/unity/com.gi.entities"
  }
}
```

For a local checkout, use `"file:../grid-influence/unity/com.gi.entities"` instead of the git URL.
For deterministic unmanaged capture/restore (including ECS rollback/rewind without Savanna), call `GiWorldSnapshot.Capture(EntityManager, NativeList<byte>)` and `GiWorldSnapshot.Restore(EntityManager, ...)`.

Unity compiles the included `Gi` and `Gi.Validation` sources directly on import. Add `Gi` to
your assembly definition when calling the handles directly, and `Gi.Entities` for the adapter.
Use `Gi.Validation` for numeric authoring checks. In the repository, edit the originals in
`src` and run `tools/sync-unity.sh`. CI verifies the committed copies with `--check`.

## Designers: start here (no code)

Every field in Gi's Inspectors has a tooltip: hover a name to see what it does and its unit. Sizes
are in world units (metres), and times are in ticks (fixed steps, 60 a second by default).

### 1. See it run

1. Open **Window > Package Manager**, select **Gi Entities**, open **Samples** and import **Crowd**.
2. Open `Crowd.unity` from the imported folder and press **Play** (top middle). Thousands of agents
   walk to their goals and steer round each other.
3. Choose **Gi > Field Window** from the menu bar and pick a layer to see the field.
   **Gi > Toggle Scene Overlay Heatmap** draws it in the Scene view.

The other samples work the same way: **Territory** (two teams and their border), **Stealth** (guards
that hear footsteps and all turn to face you once you step into a vision cone), **Read** (a game job
that reads the field).

### 2. Make a field

1. In the **Project** window (bottom), right-click and pick **Create > Gi > Profile**.
2. In its **Inspector** (right side), click **+** under **Grids** and set **Power** 7, **Origin**
   (-64, -64) and **Size** 128: a 128 m square with 128 cells a side.
3. Click **Add Persistent**. Open the new layer, and type a name for it in **Name**, for example
   **Smell**.
4. Right-click in the **Project** window and pick **Create > Gi > Stamp**. Set **Shape** to Cone,
   **Radius** 10 and **Value** 100. Drag it into the profile's **Stamps** list.
5. In the **Hierarchy** (top left), right-click on empty space and pick
   **New Sub Scene > Empty Scene...**. Inside it, right-click > **Create Empty**, click
   **Add Component** and add **Gi Profile Authoring**. Set **Profile** to your profile.
6. Still in the SubScene, right-click > **3D Object > Cube**, set its **Position** to (0, 0, 0) and add
   **Gi Emitter Authoring**. Set **Profile**, then pick **Layer** and **Stamp** from their lists, and
   set **Gain** to 8.
7. Press **Play** and open **Gi > Field Window**: a cone of Smell sits round the cube.

### 3. Read it: a sensor

1. In the SubScene, right-click > **3D Object > Sphere**, set its **Position** to (5, 0, 0), and add
   **Gi Sensor Authoring**. Set **Profile** and **Layer**, and tick **Gradient**.
2. A red box says the profile has no binding that writes the gradient. Click **Fix bindings**: the
   profile gets the row it needs, and the box goes away.
3. Press **Play**. Open **Window > Entities > Hierarchy**, select the sphere, and look at
   **Gi Sensor Gradient** in the Inspector. The X value should be negative because the strongest
   influence is to the left, toward the cube at X = 0. A game system reads it from there.

Each sense you tick (Value, Gradient, Area, Max, Nearest) needs its own row in the profile's
**Bindings**. **Fix bindings** adds a row when the output has no writer. If an existing binding
disagrees with the sensor, the red box explains what to match or edit in the profile.

### 4. Nothing shows? Check these

- **A red box on the component.** It says what to fix. The same text is in the Console when the
  SubScene bakes, and that object bakes nothing until it is fixed.
- **The Field Window is empty.** Press Play, and check that **Gi Profile Authoring** is inside the
  SubScene.
- **A sensor always reads 0.** Its sense has no binding row: click **Fix bindings** on the sensor.
- **The cube and sphere do not draw.** Entities Graphics needs URP: start from the
  **Universal 3D (URP)** template.
- **A Gain above 16 does nothing more.** Gi stops at ±16. Raise the stamp's **Value** instead.
- **An emitter on a Transient layer, or a splat on a Persistent one.** The red box says so: emitters
  stay, splats are written again every tick.

The [manual](Documentation~/manual.md) continues from here; [authoring](Documentation~/authoring.md)
covers every asset field, [runtime](Documentation~/runtime.md) the components and systems,
[tools](Documentation~/tools.md) the windows and ConfigVars.

## Export authored fields

Select a **Gi Profile** asset for a reusable field, or select the **Gi Profile Authoring**
GameObject in an open scene to include its actors. In Edit Mode choose **Gi > Export JSON**
and pick a .json file. Scene export scans that scene, including siblings of the selected
object. Use one profile, enable the Gi objects and components, and give each actor a
unique hierarchy name such as `Town/Beacon`. Renaming or reparenting changes its ID.

With Studio Editor tools installed (`com.iafahim.studio.editor` 0.1.0 or later),
the same selection also appears as **Gi influence field** (`com.gi.entities`).
Studio chooses the output folder and Gi writes `gi.json` there.

### Sample scene settings

For the imported Gi samples, select the **Gi Profile Authoring** GameObject in the
open authoring scene. Choose **Gi > Export JSON Folder** and an empty folder, or
use the same selection in Studio. Both write `gi.json` and add `samples.json`
when the scene contains supported sample components. Profile assets and scenes
without these components produce just `gi.json`. **Gi > Export JSON** saves the
single core file. Keep both folder files together when moving a sample.

In version 1, match each row's hierarchy `Id` to its actor where applicable.
Rows are sorted by Id within each list. Position, XYZW Rotation and Scale are
world transforms. Enable the sample objects, use unique paths and select layer
and stamp assets from the scene profile. Slots index that export's `Layers` and
`Stamps` starting at zero.

* `Territory` contains banner Count, Seed and Radius. `Read` adds Speed.
  `Crowd` also includes Layer, Stamp and Gain. The example systems spawn in
  an XZ disk around the world origin and treat a zero seed as one. Read senses
  layer zero. The file preserves the authored pose and raw seed.
* Stealth `Guards` carry Hearing and signed SweepRate in degrees per second.
  `Players` carry Speed, Layer, Step and Clash stamp slots, StepGain, RunGain
  and RunEveryTicks. A zero interval bakes to one tick. Supply movement and
  run input in the host. Generated agents, live alerts and HUD state stay local.

[Beacon.samples.json](Gi.Entities.Editor.Tests/Profile/Beacon.samples.json) pairs with
Beacon.json below. The .NET test uses the player's position, slots and gains
to deposit footsteps and run noise in a Gi world.

[Beacon.json](Gi.Entities.Editor.Tests/Profile/Beacon.json) shows version 1. Plane, Grids, Layers,
Stamps and signed raster Cells follow the Gi.Columns specs. Layer and stamp keys are
zero-based slots in authored order. Names label those slots. Layer input 255 means
absent. CellOffset and CellCount slice Cells. Axes 0 means XZ and 1 means XY.
Layer kinds 0–5 are persistent, transient, sum, min, max and mask. Stamp shapes 0–6
are box, tent, bell, disk, cone, dome and raster.

Actors are sorted by Id and carry world position, XYZW rotation, scale and component
rows in Inspector order. Emitters persist, splats deposit each tick, and sensors use
the matching profile bindings. Binding kinds 0–6 are value, gradient, both, area,
max, nearest and changed. Map each `assembly:namespace.component.field` to your own
storage. A component alone names a tag. Supply motion, tick scheduling, optional
network behavior and visual assets in the host.

The [.NET test](../tests/Gi.Entities.Columns.Tests/ProfileExportTests.cs) reads the file
with System.Text.Json, builds a world with GiWorldBuilder, projects the beacon onto
the plane and checks the field before and after removal. Run it from the checkout
with `dotnet test unity/tests/Gi.Entities.Columns.Tests -c Release -m:1 --filter FullyQualifiedName~ProfileExportTests`.

## Samples

Import them from the Package Manager's Samples list, open the scene, press Play.

| Sample | Shows |
|---|---|
| **Crowd** | thousands of agents that splat noise into a transient layer and steer up the gradient of a derived `Sum` layer toward goals |
| **Territory** | two teams of persistent emitters on one presence layer, a `Mask` layer that keeps the contested border band, and banner probes reading a Value binding |
| **Stealth** | guards with vision-cone emitters, a player whose footsteps splat noise, run-key pulses, a `Nearest` binding on the noise layer that wakes the guards, and a `Nearest` sensor on the player that reads the sight layer so every guard turns to face a player who stands in any vision cone |
| **Read** | a game job that reads the field directly through `GiFrame` behind the read fence, no binding involved |

## Performance

Measured numbers, method and known misses live in [`unity/perf.md`](../perf.md) in the repository.
On Unity 7 with CoreCLR, `com.gi.entities` compiles the vector paths in `Gi`. The field
jobs for `Process`, `Apply`, and `Sync` opt into Burst by default. The jobs that write splats
and read sense results run as managed jobs by default. To test those two jobs with Burst on
a newer editor, add `GI_BURST_SPLAT` and `GI_BURST_SENSE` to Scripting Define Symbols.
IL2CPP players compile the scalar paths and opt all five field jobs into Burst.
Recording uses managed wrappers for the jobs that capture data.

## License

MIT, see `LICENSE.md`.
