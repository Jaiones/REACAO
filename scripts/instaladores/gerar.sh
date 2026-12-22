#!/usr/bin/env bash
# Gera o instalador do Reação (roteiro 10.4): bash scripts/instaladores/gerar.sh win-x64|osx-arm64|osx-x64
# Windows: roda no Git Bash e precisa do Inno Setup 6. macOS: precisa rodar num Mac (codesign e hdiutil).
# O resultado sai em saida/instaladores/. Guia em docs/instaladores.md.
set -euo pipefail

rid="${1:-}"
case "$rid" in
  win-x64 | osx-arm64 | osx-x64) ;;
  *) echo "uso: gerar.sh win-x64|osx-arm64|osx-x64" >&2; exit 2 ;;
esac

cd "$(dirname "$0")/../.."
saida="$PWD/saida/instaladores"
programa="$saida/$rid"
rm -rf "$programa"
mkdir -p "$programa/licencas"

versao=$(dotnet msbuild src/Reacao.App -getProperty:Version | tr -d '\r')
[[ "$versao" =~ ^[0-9]+\.[0-9]+\.[0-9]+ ]] || { echo "versão não lida do Reacao.App.csproj: '$versao'" >&2; exit 1; }

for projeto in Reacao.App Reacao.Mcp; do
  dotnet publish "src/$projeto" -c Release -r "$rid" --self-contained -o "$programa" \
    -p:PublishSingleFile=true -p:DebugType=none \
    -p:PublishDocumentationFiles=false -p:PublishReferencesDocumentationFiles=false
done
rm -f "$programa"/*.pdb

# Licenças do que vai dentro do instalador.
cp LICENSE THIRD-PARTY-NOTICES.md scripts/instaladores/Apache-2.0.txt scripts/instaladores/OFL-1.1-Inter.txt "$programa/licencas/"
pacotes=$(dotnet nuget locals global-packages --list | tr -d '\r' | sed 's/^global-packages: //')
[[ "$rid" == win-x64 ]] && pacotes=$(cygpath -u "$pacotes")
nativos=win32; [[ "$rid" == osx-* ]] && nativos=macos
for pacote in "microsoft.netcore.app.runtime.$rid" "skiasharp.nativeassets.$nativos" \
  "harfbuzzsharp.nativeassets.$nativos" avalonia.angle.windows.natives communitytoolkit.mvvm; do
  [[ -d "$pacotes/$pacote" ]] || { echo "pacote sem licença copiada: $pacote" >&2; exit 1; }
  versaoPacote=$(ls "$pacotes/$pacote" | sort -V | tail -n 1)
  find "$pacotes/$pacote/$versaoPacote" -maxdepth 1 \( -iname 'license*' -o -iname 'third*notices*' \) |
    while read -r arquivo; do cp "$arquivo" "$programa/licencas/$pacote-$(basename "$arquivo")"; done
done

if [[ "$rid" == win-x64 ]]; then
  iscc=$(command -v ISCC || true)
  for pasta in "/c/Program Files (x86)/Inno Setup 6" "$(cygpath -u "$LOCALAPPDATA")/Programs/Inno Setup 6"; do
    [[ -z "$iscc" && -f "$pasta/ISCC.exe" ]] && iscc="$pasta/ISCC.exe"
  done
  [[ -n "$iscc" ]] || { echo "Inno Setup 6 não encontrado (winget install JRSoftware.InnoSetup)" >&2; exit 1; }
  # Sem a conversão do Git Bash, que trocaria /D por um caminho.
  MSYS2_ARG_CONV_EXCL='*' "$iscc" /Qp "/DVersao=$versao" "/DPrograma=$(cygpath -w "$programa")" \
    "/DSaida=$(cygpath -w "$saida")" 'scripts\instaladores\reacao.iss'
else
  imagem="$saida/dmg-$rid"
  app="$imagem/Reacao.app"
  rm -rf "$imagem"
  mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
  mv "$programa/licencas" "$app/Contents/Resources/licencas"
  cp src/Reacao.App/Assets/Icones/*.icns "$app/Contents/Resources/"
  mv "$programa"/* "$app/Contents/MacOS/"
  sed "s/@VERSAO@/$versao/g" scripts/instaladores/Info.plist > "$app/Contents/Info.plist"
  # Assinatura local (ad hoc): o Apple Silicon não abre programa sem assinatura. Não substitui a da Apple.
  codesign --force --deep --sign - "$app"
  ln -s /Applications "$imagem/Applications"
  # Tamanho com folga: o que o hdiutil estima sozinho às vezes não cabe ("No space left on device"). A folga some na compressão.
  tamanho=$(( $(du -sm "$imagem" | cut -f1) + 100 ))
  hdiutil create -volname "Reação $versao" -srcfolder "$imagem" -size "${tamanho}m" -format UDZO -ov "$saida/Reacao-$versao-$rid.dmg"
fi
ls -l "$saida"
