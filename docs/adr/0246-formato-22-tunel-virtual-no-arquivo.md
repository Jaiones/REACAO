# ADR 0246 — Formato 22: resultados do túnel virtual dentro do arquivo

- Situação: aceita (pedido do João em 19/12, pelo coordenador; faixa da frente Formato 0240–0249)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0230 (ponte OpenFOAM), ADR 0059 (formato 15, vento)

## Contexto

O Cp do OpenFOAM e os campos da janela do escoamento ficavam só na pasta do caso, fora do arquivo. O João pediu que
tudo fique salvo dentro do arquivo do Reação, sem ter de guardar pastas.

## Decisão

1. **Formato 22.**
2. **`StructuralModel.WindTunnel`** (e `ModelDocument.WindTunnel`): lista de `WindTunnelDirection`, uma por direção,
   com tipos só do Core (`Core/Model/WindTunnel.cs`):
   - direção, versão do OpenFOAM, Vk(h) e malha (`WindTunnelMesh`: lado da célula, Nx, Ny, Nz, nível na superfície);
   - Cp e σ por pano (`WindTunnelPanel`), se o Cp se estabilizou e as mensagens para o memorial;
   - campos da janela do escoamento, já reduzidos pela ponte: planos horizontal e vertical (pontos e velocidades) e
     Cp nas faces da edificação.
3. **No arquivo:** `windTunnel`, com pontos, velocidades e Cp em listas planas de números (x, y, z, x, y, z…) numa
   linha só, porque são milhares de valores e o arquivo é indentado. `stable` verdadeiro é omitido.
4. **Validação:** direção repetida, versão vazia, Vk(h) ≤ 0, malha inválida, pano repetido, valores não numéricos e
   listas de tamanhos diferentes são recusados.
5. **Migração.** Arquivos até o 21 abrem sem resultados do túnel.

## Consequências

- A ponte OpenFOAM converte o resultado de cada rodada (`OpenFoamRun`, `FlowField`) para estes tipos, reduz os campos
  e atualiza a ADR 0230. A pasta do caso vira cache descartável.
- O arquivo cresce com os campos; a redução da ponte controla o tamanho.
- Mudar a geometria não apaga os resultados guardados; avisar que o modelo mudou depois da rodada fica com a tela da ponte.
- Testes: `Format22Tests` (Codes).
