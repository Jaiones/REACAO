# Pórticos SMF do OpenSees → Reação

Scripts usados para montar os dados de `tests/Reacao.Solver.Tests/Data/OpenSeesSMF` a partir dos modelos de
A. Elkady e D. G. Lignos (https://github.com/amaelkady/OpenSEES_Models_SMF, licença GPL-3.0). Os arquivos `.tcl`
originais não entram neste repositório; baixe-os de lá.

Requisitos: Python 3.12 com `tkinter` e `openseespy` (testado com OpenSeesPy 3.8).

```bash
# 1. Roda o .tcl no OpenSees e registra o modelo e os autovalores
python capture.py <pasta_do_modelo> SMF4B.tcl SMF4B.json eigen
# 2. Converte para barras planas do Reação (mesma rigidez elemento a elemento)
python convert.py SMF4B.json SMF4B_reacao.json SMF4B
#    depois copie "eigenvalues" (a primeira lista) do SMF4B.json para o SMF4B_reacao.json
# 3. Conferência: remonta o modelo convertido no OpenSees e compara os períodos com o original
python rebuild.py SMF4B_reacao.json
```

O que a conversão faz:

- nós ligados nas translações (equalDOF 1 2, ou mola elástica de ligação de 1e9 nas direções 1 e 2) viram um nó só;
- molas de rotação de comprimento nulo entram em série na ponta da barra; só a mola `Elastic` de ligação (≥ 1e8) é
  tratada como rígida — molas IMK de pilar grande passam de 1e8 e continuam molas;
- encaixes de rotação separados no mesmo nó (cantos do painel de Krawinkler ligados só nas translações) viram rótula;
- a flexibilidade básica de cada elemento (inclusive `ModElasticBeam2d`, rigidez modificada por n = 10) mais as molas
  das pontas vira uma barra EI' com molas nas pontas ou, quando a mola equivalente sairia negativa, com trechos rígidos;
- equalDOF só em 1 vira igualdade de Ux (pisos e coluna inclinada).

`rebuild.py` usa `equalDOF` encadeado (nó de mola preso a nó que já está preso por Ux); no handler `Transformation`
do OpenSees isso dá erro de ~1e-3 nos modelos CG. O teste do Reação não tem esse problema.
