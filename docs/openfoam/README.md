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
  - domínio de 10H a montante, 15H a jusante, 5H acima e nas laterais, alargadas até 3% de obstrução (COST 732, AIJ);
  - malha de fundo de H/4, H/6 ou H/8 (grossa, média, fina) e refino de superfície nível 2, 3 ou 3, com caixa de esteira;
  - entrada com Vk(z) = V0·S1·S2(z)·S3 da NBR 6123 tabelado (`timeVaryingMappedFixedValue`), k e ω por Richards e
    Hoxey (1993) com z0 pela categoria;
  - RANS permanente k-ω SST (`simpleFoam` na OpenCFD, `foamRun -solver incompressibleFluid` na Foundation);
  - `Allrun` com `blockMesh`, `snappyHexMesh -overwrite`, `checkMesh` e o solver.

## Rodar e ler o Cp (F.3)

- `OpenFoamRunner.RunAsync(instalação, caso, pasta)`: grava o caso e roda `blockMesh`, `snappyHexMesh -overwrite`,
  `checkMesh` e o solver, cada um com o seu `log.<utilitário>`; tempo limite padrão de 2 h por direção e cancelamento
  que mata a árvore de processos. No Windows, pelo WSL (`wsl.exe -d <distro> --cd <pasta> --exec bash -c ...`; com `--` em vez de `--exec` o shell padrão expandia as variáveis do script antes da hora);
  `OpenFoamRunner.LocateWslAsync` acha as instalações dentro das distribuições. O OpenFOAM recusa caminho com espaço ou
  aspas (`fileName::stripInvalid`, fatal na Foundation: código 134). Por isso, no WSL e em pasta assim no Linux, o caso
  roda em `/tmp/reacao-openfoam/<id>` dentro do Linux. Os `log.*` e o `postProcessing` voltam à pasta do caso a cada
  passo, e a pasta de trabalho é apagada no fim. No WSL isso também evita o `/mnt/c`, que é bem mais lento.
- O caso grava a pressão média de cada pano a cada iteração (`postProcessing/pano_<n>/0/surfaceFieldValue.dat`).
- Paralelo e andamento: logo depois do `blockMesh`, o `decomposePar` divide a malha de fundo pelos núcleos físicos
  (`lscpu`, ou `nproc`), e o `snappyHexMesh`, o `checkMesh` e o solver rodam com `mpirun -np <n> ... -parallel`. Cada
  `processor*` recebe o `0/` original: os panos que o snappy cria entram pelo grupo `wall`, e as fronteiras entre
  processadores pela entrada `"proc.*"`. No galpão de exemplo (150 mil células), a malha caiu de cerca de 30 s para 8 a
  11 s por direção (22/12/2026). Com um núcleo, ele roda sozinho. O `log.*` volta à pasta do caso a
  cada 5 s, e o `IProgress<OpenFoamProgress>` recebe a etapa, a iteração do solver e a fração da direção (o solver vale
  82% dela). Iterações: 300 na malha grossa, 800 na média e 1200 na fina, sem correção de não ortogonalidade na pressão (`nNonOrthogonalCorrectors 0`). No exemplo `galpao-mezanino`, cada direção leva cerca de 1 min com 4 núcleos (22/12/2026). Antes, com 500 iterações e uma correção, levava 1 min 30 s, e o Cp mudou até 0,01. Nos panos das formas da F.4 (T, U, shed), o Cp de 300 iterações ficou a até 0,01 do de 500. No galpão 40 × 20 × 8 m, malha grossa (188 mil
  células) com 4 núcleos, a v2506 levou 4 min 26 s com 1000 iterações. O Cp das iterações 400 a 500 ficou a até
  0,003 do Cp das iterações 800 a 1000.
- Panos soltos (platibanda, marquise, parede de edificação aberta): `OpenFoamCaseBuilder.FreePanels` reconhece o pano com ar dos dois lados. Saem raios de logo à frente e de logo atrás do pano, na horizontal ou subindo; um lado está fora quando algum raio escapa sem cruzar outro pano. Na malha, o pano vira uma chapa de duas células de refino de espessura (0,75 m na grossa, 0,25 m na média): a frente é o patch `pano_<n>`, o verso é `pano_<n>_verso` e as bordas ficam em `pano_<n>_borda`, fora do Cp. O Cp é o líquido, frente menos verso, e o caso de vento recebe −q·Cp ao longo da normal do contorno, sem Cpi, como a força de muro do gerador. Antes, a superfície sem espessura deixava o pano com a pressão de um lado só.
- Edificações vizinhas (formato 41, `StructuralModel.NeighborBuildings`): cada uma vira um bloco fechado no STL, patch `vizinho_<n>`, fora do Cp e do controlDict. A base no nível do chão desce uma célula abaixo dele, para não coincidir com a face do chão. O bloco que sai do domínio fica de fora, com aviso.
- Falhas e interrupções: quando um utilitário sai com erro, a mensagem traz o bloco `FOAM FATAL ERROR` do log (ou as últimas linhas) e uma dica para os casos conhecidos (divergência, malha que recusa a geometria, divisão em núcleos), porque a pasta de trabalho é apagada no fim da rodada (`OpenFoamRunner.Failure`). Cada direção vai para o arquivo assim que termina; se a rodada para no meio (cancelada ou com falha), a tela desmarca as direções já gravadas e "Rodar" continua só com as que faltam.
- Ideias do manual do RWIND Simulation (Dlubal, que também usa o OpenFOAM em regime permanente):
  - `OpenFoamProgress.Residuals` traz o resíduo inicial da pressão por iteração (`OpenFoamRunner.PressureResiduals`), e a tela mostra o gráfico em escala log. O RWIND aceita resíduo abaixo de 1e-3; aqui, na esteira, ele para perto de 1e-2 e quem decide é a estabilidade do Cp.
  - A tela deixa escolher 1000, 2000 ou 4000 iterações em vez do padrão da malha, para quando o Cp ainda varia. Escolher mais iterações em Rodar recomeça a direção do zero. "Continuar cálculo" segue a última rodada a partir da última iteração, sem refazer a malha, como no RWIND (`OpenFoamRunner.ContinueAsync`).
  - Túnel mais longo atrás do modelo: o domínio já tem 15H a jusante (COST 732), mais que o padrão curto do RWIND.
- `OpenFoamRunner.Read`: Cp = média da pressão nas últimas 40% das iterações sobre ½·Vk(h)², com o desvio padrão. O resultado fica estável quando o erro da média é até 0,03 (diferença entre as malhas grossa e média no prisma), calculado por médias de 5 lotes seguidos (desvio dos lotes sobre √5, ou metade da diferença entre o primeiro e o último lote, o que for maior). Assim, a esteira oscilando em torno de um valor fixo não é mais confundida com média que ainda anda;
  instável quando as metades da janela diferem mais de 0,02.

## Casos de vento com o Cp (F.5)

`OpenFoamWindCases.Generate(modelo, norma, instalação, direções rodadas, Cpi)` devolve os casos no mesmo formato do
gerador do 5.1c (`WindGeneration`): em cada pano, q(h)·(Cp − Cpi) na normal, com q(h) = 0,613·Vk(h)² no topo, a origem do
formato 15 (direção e Cpi) e o nome terminado em "(OpenFOAM)". A descrição do caso guarda a versão do OpenFOAM, Vk(h), q,
a malha e a pasta do caso. Avisa `CARGA_MENOR_QUE_A_TABELA` em cada pano em que o Cp, em módulo, fica mais de 0,05 abaixo
do Ce das Tabelas 6 a 8 (quando a forma cabe nelas) e recusa direção com Cp instável.

## Campos para a janela do vento

O caso grava, no último passo, a velocidade num plano horizontal a meia altura da edificação e num plano vertical na
linha do vento (pelo centro), e a pressão nas faces da edificação (function object `visualizacao`, texto `raw`).
`OpenFoamFlowField.Read(caso, pasta)` devolve `FlowField`: os dois planos (pontos e vetores de velocidade) e o Cp em cada
face, tudo nas coordenadas do modelo. Lê os dois formatos: um arquivo por campo na OpenCFD (`U_planoHorizontal.raw`) e um
por superfície na Foundation (`planoHorizontal.xy`). Conferido nas duas linhas.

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
REACAO_OPENFOAM=/usr/lib/openfoam/openfoam2606/etc/bashrc dotnet test tests/Reacao.OpenFoam.Tests   # malha e rodada completa (~4 min)
REACAO_OPENFOAM_DOCKER="opencfd/openfoam-run:2506|/usr/lib/openfoam/openfoam2506/etc/bashrc" dotnet test tests/Reacao.OpenFoam.Tests
```

## Resultado no arquivo

`OpenFoamWindTunnel.ToDirection(instalação, caso, rodada, campos)` devolve o `WindTunnelDirection` do Core, que vai para
`StructuralModel.WindTunnel` (formato 22, ADR 0246). Guarda a versão, a malha, Vk(h), o Cp e o σ por pano e os campos
da janela do escoamento, com até 3000 pontos por plano e nas faces. Depois disso, a pasta do caso pode ser apagada.
