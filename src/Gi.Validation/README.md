# Gi.Validation

Pure numeric checks for Gi authoring tools. The assembly targets .NET 10 and .NET Standard 2.1 and contains no Unity dependency or runtime reference to Gi.Influence.

```csharp
using Gi.Validation;

if (!GiValidation.TryRectangle(width, height, value, out var error))
    ShowValidationError(error);
```

Successful checks return true and a null error. Failed checks return false and a deterministic error message; inputs are never clamped. Counts include zero and represent totals, rather than the next handle index. Stamp totals exclude the reserved zero handle.

`TryWorldIndex`, `TryLayerIndex`, and `TryStampIndex` validate zero-based register positions before converting them to bytes. Their ranges are 0–254, 0–31, and 0–254 respectively. These positions are authoring register indices, not runtime handles. A missing selection represented by -1 is rejected. Use count checks for register sizes; count 255 is valid for worlds and stamps, but index 255 is invalid. Checking that a selected asset belongs to a particular register remains the authoring tool's responsibility.

`TryDerivedLayer` checks signed weights from -32767 through 32767 and a shift from 0 through 15. The operation and input layer membership belong to the calling tool; weights and shift share Gi's runtime validation rules.

Use the netstandard2.1 Gi.Validation.dll in Unity with its Plugin Inspector restricted to Editor. Guard validation references and baking members in authoring assemblies with UNITY_EDITOR so MonoBehaviours remain available in player builds. Player assemblies must not reference Gi.Validation; it is tooling, not a game dependency. Membership in settings registers, Unity object references, and texture readability remain Unity authoring responsibilities.

Gi and Gi.Validation compile the same internal src/Gi/ValidationRules.cs source. The helper does not link to Gi.dll or require a new API on that runtime assembly, so it can validate inputs for an existing compatible Gi.Influence installation. Runtime exceptions and gain clamping remain unchanged. `TryGrid(power, x, y, size, out error)` applies the runtime's `Grid.New` rules from the same source: power 5–14, finite origin, finite positive size, and a truncated `ScaleQ8` of 1 through 1,048,576. `TryGrid(power, size, out error)` checks the same rules at origin (0, 0). `TryGridScaleQ8(power, size, out scaleQ8)` returns that `ScaleQ8`, and `GridContains(power, x, y, size, px, py)` answers whether the world point (px, py) falls in a cell of that grid by the runtime's own cell rule (the one `Grid.SpatialKeys` and every sense call use), so authoring tools can draw coverage before any world exists. `TryFootprint` checks that a scaled stamp footprint is at most 512 cells per axis and `TryReach` that a sensing reach is at most 4,096 cells.

Gi.Validation has an independent version, currently 0.1.0-alpha.5. Build and package it with dotnet pack src/Gi.Validation -c Release. Keep the helper version aligned with the runtime constraints it describes; do not replace published versions or tags.
