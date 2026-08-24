#!/usr/bin/env bash
# Extract every "## Experiment" C# snippet from learn/, compile it, run it, and diff the
# output against the kata's "## Expected Output" block.
#
#   ./scripts/verify-learn-snippets.sh            # report differences
#   ./scripts/verify-learn-snippets.sh --write    # rewrite Expected Output from the real run
#
# Each snippet is compiled as a standalone top-level program, which is exactly how a reader
# would paste it into `dotnet new console`. Timings will differ from the committed output;
# only structural differences matter.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WORK="${TMPDIR:-/tmp}/dotnet-katas-snippets"
WRITE=0
[[ "${1:-}" == "--write" ]] && WRITE=1

mkdir -p "$WORK/proj"
cat > "$WORK/proj/proj.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net9.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <NoWarn>CS0168;CS0219;CS1998;CS8321;CS0162</NoWarn>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.cs" />
    <PackageReference Include="System.Collections.Immutable" Version="9.0.0" />
    <PackageReference Include="System.Threading.RateLimiting" Version="9.0.0" />
  </ItemGroup>
</Project>
EOF
echo 'Console.WriteLine();' > "$WORK/proj/Program.cs"
dotnet restore "$WORK/proj/proj.csproj" -v q --nologo

REPO="$REPO" WORK="$WORK" WRITE="$WRITE" python3 - <<'PY'
import os, pathlib, re, subprocess, sys

repo, work, write = pathlib.Path(os.environ["REPO"]), pathlib.Path(os.environ["WORK"]), os.environ["WRITE"] == "1"
proj, prog = work / "proj" / "proj.csproj", work / "proj" / "Program.cs"
bad = 0

for md in sorted((repo / "learn").rglob("[0-9][0-9][0-9]-*.md")):
    text = md.read_text()
    exp = re.search(r"^## Experiment\s*\n(.*?)^## Expected Output", text, re.S | re.M)
    out = re.search(r"(^## Expected Output\s*\n\n```\n)(.*?)(```)", text, re.S | re.M)
    rel = md.relative_to(repo)
    if not exp or not out:
        print(f"SKIP  {rel}: missing Experiment or Expected Output"); bad += 1; continue

    blocks = re.findall(r"```csharp\n(.*?)```", exp.group(1), re.S)
    if not blocks:
        print(f"SKIP  {rel}: no csharp fence"); continue

    prog.write_text("\n".join(blocks) + "\n")
    build = subprocess.run(["dotnet", "build", str(proj), "-c", "Release", "-v", "q",
                            "--nologo", "--no-restore"], capture_output=True, text=True)
    if build.returncode != 0:
        errs = sorted({l.strip() for l in build.stdout.splitlines() if ": error " in l})
        print(f"FAIL  {rel}: does not compile")
        for e in errs[:5]: print("        " + e.split(" [")[0])
        bad += 1; continue

    try:
        run = subprocess.run(["dotnet", "run", "--project", str(proj), "-c", "Release",
                              "--no-build", "--no-restore"], capture_output=True, text=True, timeout=300)
    except subprocess.TimeoutExpired:
        print(f"FAIL  {rel}: timed out"); bad += 1; continue
    if run.returncode != 0:
        print(f"FAIL  {rel}: exited {run.returncode}\n        {run.stderr.strip()[:300]}"); bad += 1; continue

    actual, lines = run.stdout.rstrip("\n"), run.stdout.rstrip("\n").split("\n")
    if len(lines) > 26:
        actual = "\n".join(lines[:14] + ["..."] + lines[-6:])

    if out.group(2).rstrip("\n") == actual:
        print(f"ok    {rel}"); continue

    if write:
        md.write_text(text[:out.start(2)] + actual + "\n" + text[out.end(2):])
        print(f"WROTE {rel}")
    else:
        print(f"DIFF  {rel}: output differs (timings vary; check the shape)")

print(f"\n{bad} kata(s) failed to compile or run")
sys.exit(1 if bad else 0)
PY
