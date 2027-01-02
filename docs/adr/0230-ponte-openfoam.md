# ADR 0230 — Ponte OpenFOAM: CFD de vento como motor auxiliar, com a instalação do usuário

- **Situação:** proposta (aguarda revisão do João)
- **Data:** 19/12/2026
- **Frente:** Ponte OpenFOAM (faixa 0230–0239). Roteiro: F.1. Segue o molde das ADRs 0017 e 0080 (ponte OpenSees).

## Contexto

O vento entra no Reação pelas tabelas da NBR 6123:2023 (ADR 0120) e pelo gerador de casos sobre os panos (5.1c). As
tabelas cobrem formas simples; para forma irregular, vizinhança ou cobertura fora das tabelas a norma remete a ensaio
em túnel de vento. O roteiro previa um túnel virtual próprio em Lattice Boltzmann na v0.9. O João propôs (19/12) usar o
OpenFOAM, gratuito e consolidado, como motor auxiliar de CFD, no mesmo modelo da ponte OpenSees: o Reação gera o caso,
roda o OpenFOAM instalado pelo usuário em processo separado e lê as pressões.

Fatos que pesaram:

- O OpenFOAM é distribuído sob a GNU GPL versão 3 (os cabeçalhos dizem "versão 3 ou, a seu critério, posterior"). Há
  duas linhas com versões próprias: a da OpenCFD/ESI (openfoam.com, `vAAMM`, hoje v2606) e a da OpenFOAM Foundation
  (openfoam.org, numeradas, hoje 13 e 14). Os dicionários dos casos diferem entre elas (por exemplo, a Foundation trocou
  `simpleFoam` por `foamRun -solver incompressibleFluid` a partir da 11).
- "OPENFOAM®" é marca registrada da OpenCFD Ltd.
- No Windows não há executável nativo oficial: as duas linhas recomendam o WSL (Ubuntu com os pacotes apt). O
  blueCFD-Core é uma compilação nativa (MinGW) da linha Foundation, mantida por terceiros (versão 2024-1, OpenFOAM 12).
- RANS em regime permanente dá bem o Cp médio na face a barlavento e erra mais nas zonas de separação (beirais,
  cantos, cobertura), em geral subestimando a sucção. Pico de pressão pede LES, com custo de horas a dias.

## Decisões

1. **Licença: processo externo, sem ligação nem distribuição.** O Reação (AGPL-3.0-or-later, ADR 0002) escreve
   arquivos de texto do caso, chama os utilitários do OpenFOAM por linha de comando e lê arquivos de saída. Nenhum
   binário, biblioteca ou fonte do OpenFOAM entra no repositório nem no instalador; o usuário instala o OpenFOAM por
   conta própria. É o mesmo arranjo da ponte OpenSees (ADR 0017): programas separados que trocam dados por arquivos.
   Mesmo se um dia houvesse combinação, GPL-3.0 e AGPL-3.0 são compatíveis entre si (seção 13 de ambas).
   - Os dicionários do caso são escritos pelo Reação, sem copiar arquivos dos tutoriais do OpenFOAM.
   - A marca só aparece de forma descritiva, com o aviso "Este produto não é aprovado nem endossado pela OpenCFD
     Limited, produtora e distribuidora do software OpenFOAM e detentora da marca OPENFOAM®" na tela e na documentação
     da ponte.

2. **Projeto `src/Reacao.OpenFoam/`**, dependente de `Reacao.Core` e `Reacao.Codes` (perfil de vento da NBR 6123),
   sem pacote externo. Testes em `tests/Reacao.OpenFoam.Tests/`. Nada liga na tela antes da F.6.

3. **Saída da ponte: Cp médio por pano de carga, por direção de vento.** Tipo próprio (`PanelPressureCoefficients`:
   pano, direção, Cp médio, área molhada e as faces do OpenFOAM que contribuíram), com o `EngineInfo` do OpenFOAM
   (linha, versão). Cp referido à pressão dinâmica na altura de referência da NBR 6123 (topo da edificação, z = h):
   `Cp = (p − p∞) / (½·ρ·V(h)²)`. Cp por pano = média das faces ponderada pela área, cada face no pano que contém o
   seu centro. Quem transforma Cp em caso de carga é o gerador da frente Vento (F.5); `Reacao.Codes` não depende de
   `Reacao.OpenFoam`, a ligação fica no App ou num adaptador do lado da ponte.

4. **As tabelas da norma continuam o padrão.** O Cp do OpenFOAM é alternativa escolhida pelo engenheiro, caso a caso,
   sempre mostrado ao lado do valor da tabela (quando a tabela cobre a forma). Quando a ponte der carga menor que a da
   tabela num pano coberto por ela, o Reação avisa. O resultado de CFD não é ensaio de túnel e fica sob
   responsabilidade do engenheiro; a tela e o memorial dizem isso.

5. **Física da primeira entrega: RANS permanente, incompressível, k-ω SST, só Cp médio.** Uma simulação por direção
   (as direções do gerador 5.1c). LES e pico de pressão ficam para depois, com ADR própria.

6. **Perfil de entrada pela própria NBR 6123.** A velocidade média na entrada é o perfil do S2 da categoria e classe
   do modelo (ADR 0120), tabelado em pontos e gravado como `boundaryData` (`timeVaryingMappedFixedValue`), que existe
   nas duas linhas sem compilar código. k e ω da entrada seguem Richards e Hoxey (1993), com u* e z0 ajustados ao
   perfil da norma; o ajuste fica registrado no caso.

7. **Domínio e malha pelas diretrizes publicadas** (COST 732, Franke et al., 2007; AIJ, Tominaga et al., 2008): 5H a
   montante, 15H a jusante, 5H nas laterais e no topo, obstrução até 3%. Malha de fundo por `blockMesh` e ajuste ao
   contorno por `snappyHexMesh` a partir de um STL fechado gerado do contorno externo do modelo (panos de vento). Três
   níveis de malha prontos (grossa, média, fina) para o estudo de convergência.

8. **Duas linhas, com dialeto.** Um gerador de caso só, com uma camada pequena de dialeto (nome do solver, chaves que
   mudaram). Suportadas e testadas: OpenCFD ≥ v2406 e Foundation ≥ 12. Versão fora da lista roda com aviso; linha não
   reconhecida bloqueia. A tabela de versões testadas fica em `docs/openfoam/README.md`.

9. **Como localizar a instalação**, em ordem:
   1. Caminho informado nas configurações do App (não no `.reacao`) ou na variável `REACAO_OPENFOAM`, apontando o
      `etc/bashrc` da instalação.
   2. Linux: `WM_PROJECT_DIR` do ambiente; depois `/usr/lib/openfoam/openfoam*/etc/bashrc` (pacote OpenCFD) e
      `/opt/openfoam*/etc/bashrc` (pacote Foundation), a versão mais nova primeiro.
   3. Windows, WSL: `wsl.exe -l -q` lista as distribuições; em cada uma, a mesma busca do Linux. Os comandos rodam com
      `wsl.exe -d <distro> -- bash -lc "source <bashrc> && <comando>"`; a pasta do caso fica na pasta temporária do
      Windows e é passada ao WSL traduzida pelo `--cd` do `wsl.exe`.
   4. Windows, blueCFD-Core: `C:\Program Files\blueCFD-Core-*` (ou o caminho informado), rodando pelo ambiente MSYS
      que acompanha a instalação.
   5. macOS: sem suporte na primeira entrega (as duas linhas só oferecem Docker no Mac); bloqueia com diagnóstico.
   O localizador confere a instalação rodando `foamVersion` (ou lendo `WM_PROJECT_VERSION`) e devolve linha, versão e
   modo (nativo, WSL, blueCFD), como o `OpenSeesLocator`.

10. **Execução em processo separado**, reaproveitando o molde do `ProcessRunner` da ponte OpenSees: um diretório de
    caso por direção, registro de cada utilitário (`log.blockMesh`, `log.snappyHexMesh`, `log.<solver>`), tempo limite
    padrão de 2 horas por direção (configurável), cancelamento que mata a árvore de processos, falha de uma direção que
    não derruba as outras, execução paralela opcional (`decomposePar` + `mpirun -np N`). Convergência pelos resíduos e
    pelo Cp de controle estável nas últimas iterações; sem convergência, o resultado volta marcado e não pode ser usado.

11. **Leitura das pressões em texto**, pelo function object `surfaces` em formato `raw` no patch da edificação, no
    último passo. O Reação lê os centros, as áreas e p de cada face e faz a média por pano (decisão 3). Nada de ler o
    formato binário do OpenFOAM.

12. **Diagnósticos no formato do núcleo, com tabela própria** em `docs/openfoam/diagnosticos.md` (instalação não
    achada, versão fora da lista, malha com erros do `checkMesh`, sem convergência, tempo esgotado), separada de
    `docs/diagnosticos.md`, como na ponte OpenSees.

13. **Testes em três camadas.** (a) Gerador do caso conferido por texto e por regras (domínio, perfil de entrada
    igual ao S2 da ADR 0120). (b) Execução com um OpenFOAM simulado (scripts que imitam os utilitários e escrevem a
    saída), para cancelamento, tempo limite e erros. (c) Rodada real na categoria `OpenFoam`, pulada quando não há
    instalação; no CI, só se a instalação couber no tempo do job.

14. **Validação (F.4) contra a NBR 6123:2023 e ensaios publicados**, com a fonte citada em cada teste: Cp médio das
    paredes de prisma retangular contra a Tabela 6 da norma; cubo de Silsoe (Richards, Hoxey e Short, 2001); base de
    dados aerodinâmica da Tokyo Polytechnic University para edificações baixas (galpão com cobertura em duas águas).
    Critério de aceitação a fixar na F.4, com estudo de malha; os desvios por zona entram em `docs/benchmarks.md`.

15. **Resultado guardado no arquivo** (19/12, pedido do João; formato 22, ADR 0246). Cada direção rodada vai para
    `StructuralModel.WindTunnel` por `OpenFoamWindTunnel.ToDirection`. Guarda a versão, a malha, Vk(h), o Cp e o σ por
    pano e os campos da janela do escoamento, com no máximo 3000 pontos por plano e nas faces (um a cada k). A pasta
    do caso vira só lugar de trabalho e pode ser temporária. Isso substitui a decisão da F.5 de deixar o Cp fora do
    arquivo, como cache na pasta.

16. **Tabela da NBR 6123 como piso por pano, opcional e ligada por padrão** (02/01/2027). Em malha média, o túnel deu
    menos que a norma a jusante das quinas e no sotavento de prédio alto (RANS permanente, sem desprendimento de
    vórtices; `docs/benchmarks.md`, 02/01/2027). Ao gerar os casos, cada pano de cada caso (direção e Cpi) fica com a
    maior carga em módulo entre q·(Cp − Cpi) e q·(Ce − Cpi); no pano solto, o Cp líquido contra Ce − Cpi. Só entra o
    pano que o aviso de carga menor já apontava. A descrição do caso lista os panos que ficaram com o Ce, a mensagem
    CE_DA_TABELA troca o aviso CARGA_MENOR_QUE_A_TABELA, e o memorial mostra a origem por pano. Sem formato novo: a
    opção fica só na tela. Vem desligada quando o projeto já tem casos do túnel gerados sem ela, para não mudar um
    projeto gravado sem o usuário pedir. A norma não exige esse piso (Seção 1, Nota 4); é escolha conservadora do
    programa. A escolha é pelo módulo: quando o túnel dá sinal oposto com carga maior, o caso principal fica com o
    túnel. Desde 02/01/2027 (escolha do coordenador, que o João pode mudar), um caso alternativo da mesma direção e Cpi,
    "(OpenFOAM, tabela)", leva o Ce da tabela nesses panos, com a mensagem CASO_ALTERNATIVO. Ele só existe quando há
    pano nessa situação; na conferência das formas comuns em malha média apareceu só no galpão de 10% a 0°, nas paredes
    laterais depois de 20 m, com Cpi −0,3.

## Fica para depois

- LES e pico de pressão; vento dinâmico (5.1f) com CFD.
- Vizinhança e terreno (importar edificações vizinhas e topografia).
- macOS (Docker) e conferir o blueCFD-Core na máquina do João (roteiro 10.4).
- O túnel virtual próprio da v0.9 (Lattice Boltzmann) só segue se a ponte não atender.

## Consequências

- A frente F.2 começa o projeto `Reacao.OpenFoam` pelo localizador e pelo gerador do caso; a F.3 pela execução e pela
  leitura; a F.5 liga ao gerador de casos de vento, depois do PR do 5.1c.
- O usuário precisa instalar o OpenFOAM (no Windows, WSL com Ubuntu ou blueCFD-Core) e tempo de máquina: uma direção
  em malha média leva de minutos a horas, conforme o modelo.
- As limitações da ponte ficam na seção "Ponte OpenFOAM" de `docs/limitacoes.md`.

## Referências

- GNU General Public License v3 e GNU Affero General Public License v3 (seção 13 de cada uma).
- OpenFOAM: openfoam.com (OpenCFD) e openfoam.org (OpenFOAM Foundation); blueCFD-Core: bluecfd.github.io.
- Franke, J. et al. Best practice guideline for the CFD simulation of flows in the urban environment. COST Action 732,
  2007.
- Tominaga, Y. et al. AIJ guidelines for practical applications of CFD to pedestrian wind environment around
  buildings. Journal of Wind Engineering and Industrial Aerodynamics, v. 96, 2008.
- Richards, P. J.; Hoxey, R. P. Appropriate boundary conditions for computational wind engineering models using the
  k-ε turbulence model. Journal of Wind Engineering and Industrial Aerodynamics, v. 46–47, 1993.
- Richards, P. J.; Hoxey, R. P.; Short, L. J. Wind pressures on a 6 m cube. Journal of Wind Engineering and Industrial
  Aerodynamics, v. 89, 2001.
- Tokyo Polytechnic University. TPU Aerodynamic Database (edificações baixas).
- ABNT NBR 6123:2023 (citada por item; texto não reproduzido).
