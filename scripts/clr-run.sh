#!/usr/bin/env bash
# Compile a Tern program to IL, assemble it with ilasm, and run it.
# Build output always goes to <repo>/.program.
#
# usage: scripts/clr-run.sh [--verify] <file.tern>
#   --verify   run the assembly through ilverify instead of executing it
set -euo pipefail

usage() { echo "usage: $0 [--verify] <file.tern>" >&2; exit 2; }

verify=false
if [[ ${1:-} == --verify ]]; then
    verify=true
    shift
fi
[[ $# -eq 1 ]] || usage

src=$(realpath "$1")
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
out="$root/.program"
mkdir -p "$out"

# Build separately: when `dotnet run` rebuilds, it prints compiler warnings to stdout, which
# would end up in Program.il.
echo "==> dotnet build Tern.Cli" >&2
if ! dotnet build "$root/src/Tern.Cli" -nologo -v q > "$out/build.log" 2>&1; then
    cat "$out/build.log" >&2
    echo "build failed (log: $out/build.log)" >&2
    exit 1
fi

echo "==> tern clr $src" >&2
dotnet run --no-build --project "$root/src/Tern.Cli" -- clr "$src" > "$out/Program.il"

echo "==> ilasm $out/Program.il" >&2
if ! ilasm "$out/Program.il" -output:"$out/program.dll" > "$out/ilasm.log" 2>&1; then
    cat "$out/ilasm.log" >&2
    echo "ilasm failed (log: $out/ilasm.log)" >&2
    exit 1
fi

if $verify; then
    # ilverify needs the framework assemblies to resolve references; use the newest NETCore.App runtime.
    rt=$(dotnet --list-runtimes | awk '/^Microsoft.NETCore.App /{v=$2; p=$3} END{gsub(/[][]/, "", p); print p "/" v}')
    echo "==> ilverify $out/program.dll" >&2
    exec ilverify "$out/program.dll" -r "$rt/*.dll" -s System.Runtime
fi

if [[ ! -f "$out/program.runtimeconfig.json" ]]; then
    cat > "$out/program.runtimeconfig.json" <<'EOF'
{
    "runtimeOptions": {
        "tfm": "net10.0",
        "framework": {
            "name": "Microsoft.NETCore.App",
            "version": "10.0.0"
        }
    }
}
EOF
fi

echo "==> dotnet $out/program.dll" >&2
dotnet "$out/program.dll"
