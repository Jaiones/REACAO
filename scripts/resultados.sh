#!/usr/bin/env bash
# Mostra o que muda no aproveitamento das peças entre um commit e a cópia de trabalho (docs/vigia-de-resultados.md).
#   scripts/resultados.sh <commit de antes> [pasta com arquivos .reacao]
# Sem a pasta, usa os modelos do repositório. Os arquivos da pasta são copiados, nunca alterados. Sai com erro se algo mudou.
set -euo pipefail
cd "$(dirname "$0")/.."
antes=$(git rev-parse "$1^{commit}")
pasta=$(mktemp -d)
trap 'git worktree remove --force "$pasta/antes" 2>/dev/null || true; rm -rf "$pasta"' EXIT
mkdir "$pasta/modelos"
git worktree add --quiet --detach "$pasta/antes" "$antes"

if [ $# -gt 1 ]; then
  cp "$2"/*.reacao "$pasta/modelos/"
else
  # Os exemplos como eram: o PR pode ter mudado o formato do arquivo, que o programa de antes não lê.
  cp "$pasta"/antes/src/Reacao.App/Examples/*.reacao "$pasta/modelos/"
  gunzip -c tests/Reacao.App.Tests/Modelos/sobrado-divisa.reacao.gz > "$pasta/modelos/sobrado-divisa.reacao"
fi
chmod -R u+w "$pasta/modelos"

teste=tests/Reacao.App.Tests/UtilizationWatchTests.cs
compila() { dotnet build tests/Reacao.App.Tests -c Release --verbosity quiet -clp:ErrorsOnly; }
calcula() {
  REACAO_MODELOS="$pasta/modelos" DOTNET_gcServer=1 dotnet test tests/Reacao.App.Tests --no-build -c Release \
    --filter "FullyQualifiedName~Models_in_the_folder" -- xUnit.Explicit=only 2>&1 | sed -n '/Error Message:/,/Stack Trace:/{//!p}; /^Passed!/p; /^No test/p'
}

# A conta de agora medindo os dois programas; se ela não compila no de antes, a que ele já tinha.
cp "$teste" "$pasta/antes/$teste"
(cd "$pasta/antes" && { compila || { git checkout --quiet -- "$teste" && compila; }; })
compila
dotnet build-server shutdown > /dev/null 2>&1 || true
echo "Antes ($(git log -1 --format='%h %s' "$antes")):"
(cd "$pasta/antes" && calcula) || true # modelo que o programa de antes não calcula sai na lista e fica sem comparação
if ! compgen -G "$pasta/modelos/*.csv" > /dev/null; then
  echo "O programa de antes não calculou nenhum modelo, então não há com o que comparar. O motivo está acima; se for falta de memória, feche outros programas e rode de novo."
  exit 1
fi
echo "Agora:"
calcula
