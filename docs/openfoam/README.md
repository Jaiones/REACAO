# Ponte OpenFOAM

Motor auxiliar e opcional de CFD do vento (ADR 0230). O Reação gera o caso, o OpenFOAM instalado pelo usuário roda em
processo separado e o Reação lê as pressões. Nada do OpenFOAM vem junto com o Reação.

> OPENFOAM® é marca registrada da OpenCFD Limited, produtora e distribuidora do software OpenFOAM. Este programa não é
> aprovado nem endossado pela OpenCFD Limited.

## O que já existe (F.2)

- `OpenFoamLocator`: acha o `etc/bashrc` (caminho informado, `REACAO_OPENFOAM`, `WM_PROJECT_DIR`,
  `/usr/lib/openfoam/openfoam*`, `/opt/openfoam*`, blueCFD-Core em Arquivos de Programas) e lê linha e versão.
- `OpenFoamCaseBuilder`: monta o caso de uma direção de vento a partir dos panos de carga:
  - STL com um sólido por pano; cada pano vira o patch `pano_<número>` depois do `snappyHexMesh`;
  - modelo girado para o vento soprar em +x, centro da base da edificação na origem;
  - domínio de 5H a montante, 15H a jusante, 5H acima e nas laterais, alargadas até 3% de obstrução (COST 732, AIJ);
  - malha de fundo de H/4, H/6 ou H/8 (grossa, média, fina) e refino de superfície nível 2, 3 ou 3, com caixa de esteira;
  - entrada com Vk(z) = V0·S1·S2(z)·S3 da NBR 6123 tabelado (`timeVaryingMappedFixedValue`), k e ω por Richards e
    Hoxey (1993) com z0 pela categoria;
  - RANS permanente k-ω SST (`simpleFoam` na OpenCFD, `foamRun -solver incompressibleFluid` na Foundation);
  - `Allrun` com `blockMesh`, `snappyHexMesh -overwrite`, `checkMesh` e o solver.

Rodar e ler as pressões é a F.3.

## Versões conferidas

| Linha | Versão | Como | Resultado |
| --- | --- | --- | --- |
| OpenCFD | v2506 | imagem `opencfd/openfoam-run:2506` | galpão 40 × 20 × 8 m: malha OK (188 mil células na grossa), um patch por pano, `simpleFoam` roda 1000 iterações sem divergir |
| Foundation | 11 | imagem `openfoam/openfoam11-paraview510` | idem com `foamRun` |

Prévia (não é validação, que é a F.4): vento a 0° na malha grossa da OpenCFD, Cp médio pela pressão média de cada patch
sobre ½·Vk(h)²: oitão a barlavento +0,77, a sotavento −0,16, paredes laterais −0,33, águas −0,36. A Tabela 6 da
NBR 6123:2023 dá +0,7 a barlavento; a sucção a sotavento sai menor que a da norma, como se espera de RANS.

A ADR 0230 pede Foundation ≥ 12; a 12 e a 13 não têm imagem pública no Docker Hub e ficam para conferir.

## Testes

```bash
dotnet test tests/Reacao.OpenFoam.Tests                       # sem OpenFOAM: a malha real é pulada
REACAO_OPENFOAM=/usr/lib/openfoam/openfoam2606/etc/bashrc dotnet test tests/Reacao.OpenFoam.Tests
REACAO_OPENFOAM_DOCKER="opencfd/openfoam-run:2506|/usr/lib/openfoam/openfoam2506/etc/bashrc" dotnet test tests/Reacao.OpenFoam.Tests
```
