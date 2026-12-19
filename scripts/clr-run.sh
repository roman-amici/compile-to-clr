#!/usr/bin/env bash
# Compile a Tern program to IL, assemble it with ilasm, and run it.
# Build output always goes to <repo>/.program.
#
# usage: scripts/clr-run.sh <file.tern>
set -euo pipefail

if [[ $# -ne 1 ]]; then
    echo "usage: $0 <file.tern>" >&2
    exit 2
fi

src=$(realpath "$1")
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
out="$root/.program"
mkdir -p "$out"

echo "==> tern clr $src" >&2
dotnet run --project "$root/src/Tern.Cli" -- clr "$src" > "$out/Program.il"

echo "==> ilasm $out/Program.il" >&2
if ! ilasm "$out/Program.il" -output:"$out/program.dll" > "$out/ilasm.log" 2>&1; then
    cat "$out/ilasm.log" >&2
    echo "ilasm failed (log: $out/ilasm.log)" >&2
    exit 1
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
