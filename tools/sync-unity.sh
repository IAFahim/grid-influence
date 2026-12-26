#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
cd "$(dirname "$0")/.."
case "${1:-}" in
    ""|--check) ;;
    *) echo "usage: tools/sync-unity.sh [--check]" >&2; exit 2 ;;
esac
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
mkdir -p "$stage/Tests/GiBenchmarks"
bash tools/frames.sh "$stage/Tests/GiBenchmarks"
python3 -I - "$stage" "${1:-}" <<'PY'
import hashlib
import json
import re
import shutil
import sys
import xml.etree.ElementTree as xml
from pathlib import Path

stage = Path(sys.argv[1])
package = Path("unity/com.gi.entities")
check = sys.argv[2] == "--check"

def write_asset(path, text):
    path.write_bytes(text.encode("utf-8"))


def hosted_source(source, text):
    def condition(match):
        directive, expression = match.groups()
        if not re.search(r"\bNET\w*", expression):
            return match.group()
        if source.name == "SkipLocalsInitAttribute.cs" and expression == "!NET":
            return match.group()
        if expression not in ("NET", "NET && !GI_HOSTED"):
            raise SystemExit(f"{source}: unknown framework condition: {expression}")
        return directive + "NET && ENABLE_CORECLR" + expression[len("NET"):]

    return re.sub(r"^([ \t]*#(?:if|elif)[ \t]+)(.*)$", condition, text, flags=re.MULTILINE)


def lifecycle_policy(dest, filename, owner, fields, policy):
    path = dest / filename
    text = path.read_text(encoding="utf-8")
    if policy == "AutoStaticsCleanup":
        declaration = f"internal static class {owner}\n"
        if text.count(declaration) != 1:
            raise SystemExit(f"{path}: expected one lifecycle owner {owner}")
        text = text.replace(declaration, f"internal static partial class {owner}\n")
    for field in fields:
        pattern = rf"^(    (?:public|internal|private) static (?:readonly )?[\w?\[\]]+ {field}\b)"
        attribute = f"    [Unity.Scripting.LifecycleManagement.{policy}]\n"
        text, count = re.subn(pattern, attribute + r"\1", text, flags=re.MULTILINE)
        if count != 1:
            raise SystemExit(f"{path}: expected one lifecycle field {owner}.{field}")
    write_asset(path, text)


roots = []
for name in ("Gi", "Gi.Validation", "Gi.Corpus", "GiBenchmarks"):
    test = name in ("Gi.Corpus", "GiBenchmarks")
    folder = ("Tests" if test else "Runtime") + "/" + name
    roots.append(folder)
    dest = stage / folder
    dest.mkdir(parents=True, exist_ok=True)
    project = Path("unity/tests" if test else "src") / ("Gi.Frames" if name == "GiBenchmarks" else name)
    sources = []
    for path in project.rglob("*.cs"):
        if path.relative_to(project).parts[0] in ("bin", "obj"):
            continue
        if path.parent != project:
            raise SystemExit(f"{path}: nested source needs an explicit mirror mapping")
        sources.append(path)
    for link in xml.parse(next(project.glob("*.csproj"))).findall(".//Compile"):
        if link.get("Link"):
            sources.append(project / link.get("Include").replace("\\", "/"))
    for source in sorted(sources):
        if (dest / source.name).exists() or source.name == "Host.cs":
            raise SystemExit(f"{name}: duplicate mirror input {source}")
        text = source.read_text(encoding="utf-8")
        if name == "Gi":
            text = hosted_source(source, text)
        write_asset(dest / source.name, text)
    asm = dict(name=name, references=["Gi", "UnityEngine.TestRunner"] if test else [], allowUnsafeCode=True,
               overrideReferences=True, precompiledReferences=[], autoReferenced=not test,
               defineConstraints=["UNITY_INCLUDE_TESTS"] if test else [], noEngineReferences=name == "Gi.Validation")
    write_asset(dest / (name + ".asmdef"), json.dumps(asm, indent=4) + "\n")
    flags = ["-langversion:latest", "-nullable:enable"]
    imports = ["System"]
    if name != "Gi.Validation":
        imports.extend(["System.Collections.Generic", "System.Threading"])
    if test:
        imports.extend(["System.IO", "System.Linq", "System.Threading.Tasks"])
    lines = ["global using " + space + ";" for space in imports]
    if name == "Gi":
        flags.append("-define:GI_HOSTED")
        lines.extend(["#if !GI_HOSTED", "#error Gi requires GI_HOSTED in the Unity package", "#endif"])
        for friend in ("Gi.Entities", "Gi.Corpus", "GiBenchmarks"):
            lines.append(f'[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("{friend}")]')
        version = xml.parse("Directory.Build.props").findtext(".//GiVersion")
        lines.append(f'[assembly: System.Reflection.AssemblyInformationalVersion("{version}")]')
        lifecycle_policy(dest, "Runtime.cs", "Runtime", ["Root"], "NoAutoStaticsCleanup")
    if name == "GiBenchmarks":
        lifecycle_policy(dest, "FrameHarness.cs", "ReadMode",
                         ["Fused", "View", "Transient", "Mirror"], "AutoStaticsCleanup")
        lifecycle_policy(dest, "FramePieces.cs", "FramePieces",
                         ["_workers", "_threads", "_generation", "_world", "_count", "_next", "_busy"],
                         "AutoStaticsCleanup")
    write_asset(dest / "Host.cs", "\n".join(lines) + "\n")
    write_asset(dest / "csc.rsp", "\n".join(flags) + "\n")

for asset in sorted(stage.rglob("*")):
    relative = asset.relative_to(stage).as_posix()
    if relative in ("Runtime", "Tests"):
        continue
    guid = hashlib.md5(("com.gi.entities/" + relative).encode()).hexdigest()
    importer = {".cs": "MonoImporter", ".asmdef": "AssemblyDefinitionImporter"}.get(asset.suffix, "DefaultImporter")
    folder = "folderAsset: yes\n" if asset.is_dir() else ""
    write_asset(Path(str(asset) + ".meta"), f"fileFormatVersion: 2\nguid: {guid}\n{folder}{importer}:\n  externalObjects: {{}}\n")

failed = False
for folder in roots:
    target = package / folder
    expected = stage / folder
    if check:
        paths = {
            p.relative_to(base)
            for base in (target, expected)
            for p in base.rglob("*")
            if p.is_file() and not p.name.endswith((".gen.csproj", ".Analyzers.gen.props"))
        }
        paths.add(Path("../" + target.name + ".meta"))
        for path in sorted(paths):
            actual = target / path
            source = expected / path
            if actual.is_symlink() or not actual.is_file() or not source.is_file() or source.read_bytes() != actual.read_bytes():
                print("Missing, extra or stale:", actual, file=sys.stderr)
                failed = True
    else:
        if target.exists():
            shutil.rmtree(target)
        shutil.copytree(expected, target)
        shutil.copyfile(str(expected) + ".meta", str(target) + ".meta")
for definition in sorted(package.rglob("*.asmdef")):
    assembly = json.loads(definition.read_text(encoding="utf-8"))
    for reference in assembly.get("precompiledReferences", []):
        if reference in ("Gi.dll", "Gi.Validation.dll", "Gi.Corpus.dll", "GiBenchmarks.dll"):
            print("Stale plugin reference:", definition, reference, file=sys.stderr)
            failed = True
for dll in sorted(package.rglob("*.dll")):
    print("Unexpected plugin:", dll, file=sys.stderr)
    failed = True
if failed:
    sys.exit(1)
PY
