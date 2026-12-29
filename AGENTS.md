# Repository rules

Gi is a standalone .NET library for sparse tiled integer influence fields. It has no dependency
on any timeline package and must not gain one.

## One API

The public surface is exactly `World`, `Grid`, `Layer`, `Stamp`. Do not add a second engine, a
parallel field type, or an alternate query surface — this repository carried two engines once
and the re-emitted marks engine was retired for it. Extensions go through the existing handles;
`World.FieldView` (a `ref struct` nested in `World`) and the `Grid` spatial-order helpers are the
only nested additions.

## Code rules

- Production code contains no explanatory comments. Names, types, file boundaries, and tests carry
  the design.
- The warm data path is unmanaged: no managed arrays, LINQ, delegates, boxing, reflection, locks,
  or exceptions on place, process, or query paths. Unsafe code requires a stated lifetime,
  aliasing, alignment, and concurrency proof in `docs/model.md`.
- Generated or written files are deterministic and culture-independent.
- Unity compiles this code with Burst. Never write a vector `!=` or `~` (`OnesComplement`): Burst turns
  both into constants. Write `!Vector256.EqualsAll(a, b)` and `a ^ Vector256<T>.AllBitsSet` instead.
  `tests/Gi.Tests/BurstTrapTests` enforces this.
- Correctness receipts precede timing. Benchmarks consume success and output state; warm process
  and query must allocate 0 B, with and without hardware intrinsics.

## Validation

```sh
dotnet build Gi.slnx -c Release -m:1
dotnet test Gi.slnx -c Release --no-build
dotnet test tests/Gi.Tests -c Release -p:GiHosted=true
dotnet run --project samples/world -c Release --no-build
dotnet run --project benchmarks -c Release --no-build -- --verify
DOTNET_EnableHWIntrinsic=0 dotnet run --project benchmarks -c Release --no-build -- --verify
jb inspectcode Gi.slnx --severity=WARNING --build --output=inspect.json   # CI fails on any finding
```

CI's `inspect` job fails on any JetBrains finding at warning level, which the compiler does not
report: unused parameters and locals, redundant qualifiers and usings, private static field
names. Install the tool with `dotnet tool install --global jetbrains.resharper.globaltools` and
read `inspect.json` before pushing; a refactor that removes a use of a parameter leaves one behind.

Changes that can move a timing also run `dotnet run --project benchmarks -c Release --no-build -- --gate` on one
pinned core (`taskset -c 0`), and refresh `benchmarks/gate-baseline.json` with `--gate --update` only
on the host that recorded it.

## Unity work

**Start here:** pull your clone of https://github.com/IAFahim/unity-cli-skill (`git -C <clone> pull --ff-only`, clone it if missing) and read `skills/unity-cli-field-notes/SKILL.md` and `skills/unity-dots/SKILL.md`, and follow its hard rules (one scratch project, serialize Unity launches with a lock directory, no `-quit` with `-runTests`, inspect package manifests before guessing types).

Applies to anything under `unity/`.

- After every edit run `unity/compile.sh`: it compiles the host project, tests included, with the editor in batch mode (about 25 s, no tests) and must print `errors: 0`. Prefer it, `unity/lint.sh` and the dotnet tests over any Unity test run.
- Prove engine-neutral logic in `unity/com.gi.entities/Gi.Entities/Columns` with dotnet tests first.
- Keep one flat folder per assembly at `unity/com.gi.entities/` root, named identically to its `.asmdef` `"name"`, with `Samples~/` intact, `UNITY_INCLUDE_TESTS` on test assemblies, and `versionDefines`+`defineConstraints` on optional integrations. Preserve existing `.meta` GUIDs; never hand-write `.meta` files in `tools/sync-unity.sh`.
- `unity/validate.sh editmode|playmode|perf` (editor runs through the `unity` CLI) are allowed on the head of a stack after a change. The Linux player suites (`coreclr`, `il2cpp`) are not wanted: the owner dropped them on 2026-10-18.
- Drive the editor through the `unity` CLI (`unity skill show` prints its guide) rather than hand-built editor command lines.

Package changes also require `dotnet pack src/Gi` plus a version review. Never move a published
tag.
