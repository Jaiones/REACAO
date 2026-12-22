# Estudo comparativo: Reação × OpenSeesPy

**Data:** 2 dez. 2026. **Versões:** Reação no `main` de 2/12 (com os PRs #9 e #10), .NET 8.0.428; OpenSeesPy 3.8.0.
**Máquina:** contêiner Linux, 2 núcleos Intel Xeon a 2,3 GHz, 7 GB de memória; um processo por vez.
**Código:** `tools/estudo-opensees` (os dois lados com os mesmos dados e o script que compara).

Objetivo: verificar se o motor do Reação tem algum gap de formulação ou de desempenho em relação a um motor de
cálculo consolidado. Os mesmos modelos foram montados nos dois programas e comparados entre si e, onde existe, com a
solução fechada. Complementa as validações de [benchmarks.md](benchmarks.md) (pórticos SMF do OpenSees e exemplos de
Gu e Huang).

## Resumo

- **Cálculo:** em tudo o que os dois programas fazem com a mesma formulação, os resultados são iguais entre 10⁻¹⁰ e
  10⁻¹³: pórticos 3D elásticos (estático e modal), cascas (o quadrilátero do Reação coincide com o ShellMITC4),
  histórico no tempo linear e com ligação bilinear, pushover com fibras e grandes deslocamentos. Não apareceu erro de
  formulação.
- **Onde o Reação é melhor:** P-Delta com 1 elemento erra 0,35% (o `PDelta` do OpenSees, só P-Δ, erra 14,5%);
  flambagem linear (o OpenSees não tem); o balanço com momento na ponta fecha o círculo, enquanto a transformação
  corrotacional 2D do OpenSees para em meia volta; modal 1,5 a 5 vezes mais rápido e histórico linear 2,6 a 38 vezes
  mais rápido.
- **Gaps encontrados:** (1) modal com poucos graus com massa e muitos modos pedidos: 750 s contra 3 s, e erro acima
  de 6000 incógnitas (**resolvido no PR #20**: 0,7 s em 4320 gl e 5 s em 14 580 gl, contra 64 s do OpenSees); (2) pushover e fibras sem carga constante (gravidade) antes do empurrão; (3) solver linear em
  perfil, 1,4 a 2,1 vezes mais lento que o UMFPACK do OpenSees nos modelos 3D. Detalhes e propostas no fim.

## 1. Cálculo

### Placa simplesmente apoiada (cascas)

4 m × 4 m, t = 0,10 m, E = 2,5·10⁷ kN/m², ν = 0,2, q = 10 kN/m². No OpenSees, ShellMITC4 com carga nos nós por área
de influência; no Reação, pressão nas cascas. Navier (placa fina; Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed.):
w = 0,00406·q·a⁴/D = 0,004789 m; a placa é moderadamente espessa (a/t = 40) e as duas formulações incluem o cortante.

| Malha | OpenSees w (m) | Reação w (m) | Diferença |
|---|---|---|---|
| 8×8 | 0,004804538 | 0,004804538 | 1·10⁻¹³ |
| 16×16 | 0,004846185 | 0,004846185 | 9·10⁻¹³ |
| 32×32 | 0,004881440 | 0,004881440 | 8·10⁻¹² |

### P-Delta, flambagem e grandes deslocamentos

Pilar em balanço, L = 6 m, EI = 2·10⁴ kN·m², P = 0,5·Pcr = 685,4 kN e H = 10 kN no topo. Solução fechada da 2ª ordem
(Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 1): δ = H·(tg kL − kL)/(P·k) = 0,071506 m;
Pcr = π²EI/(4L²) = 1370,78 kN.

| Elementos | OpenSees `PDelta` | Reação P-Delta | Reação Pcr | OpenSees corrotacional = Reação grandes desl. |
|---|---|---|---|---|
| 1 | 0,061145 (−14,5%) | 0,071259 (−0,35%) | 1381,09 (+0,75%) | 0,061083 |
| 2 | 0,068154 (−4,7%) | 0,071488 (−0,03%) | 1371,48 (+0,05%) | 0,068076 |
| 4 | 0,070611 (−1,3%) | 0,071505 (−0,002%) | 1370,82 (+0,003%) | 0,070526 |
| 8 | 0,071279 (−0,3%) | 0,071506 (−0,0001%) | 1370,78 (+0,0002%) | 0,071192 |

- A transformação `PDelta` do OpenSees só tem o P-Δ da corda; o P-Delta do Reação usa a rigidez geométrica
  consistente da barra (P-δ incluído) e converge com bem menos elementos.
- Grandes deslocamentos: os deslocamentos do Reação coincidem com os da transformação corrotacional do OpenSees em
  todos os algarismos (as duas são não lineares completas e diferem da 2ª ordem linearizada).
- O OpenSees não tem flambagem linear (autovalores de K + λ·Kg).

### 2ª ordem com tirantes (issue #101, 06/12/2026)

Galpão de exemplo (`galpao-20x18.reacao`) com as oito diagonais passadas a só de tração, ELU 02 (1,0 G + 1,4 V0), em que
os oito tirantes trabalham. Pela ponte (`TensionBracingBridgeTests`), maior diferença relativa entre os motores:

| Diagonais no OpenSees | Deslocamentos | Rotações | Reações | Forças nas pontas | Força no tirante (diagonal 40) |
|---|---|---|---|---|---|
| Treliça comum (referência: só a diferença da 2ª ordem dos pórticos) | 1,3·10⁻³ | 2,5·10⁻³ | 1,7·10⁻⁴ | 2,0·10⁻⁴ | — |
| Tirante como `Truss` bilinear (o que a ponte exporta) | 2,2·10⁻³ | 3,4·10⁻³ | 4,6·10⁻⁴ | 5,0·10⁻⁴ | 1,4527 × 1,4526 kN |
| Tirante como `corotTruss` com pórticos em `PDelta` (mistura, rejeitada) | 1,6·10⁻³ | 2,9·10⁻³ | 1,1·10⁻¹ | 1,5·10⁻¹ | 5,5575 × 1,4526 kN |
| Em 1ª ordem, tirante como `Truss` | 3·10⁻¹³ | 3·10⁻¹³ | 1·10⁻¹³ | 3·10⁻¹³ | igual |

- A `corotTruss` é de grandes deslocamentos. Misturada com pórticos de transformação `PDelta` (linearizados), a
  análise fica inconsistente e a força nos tirantes sai 3 a 4 vezes maior; a comparação ficaria inútil.
- Grandes deslocamentos (verificação de 06/12/2026, `LargeDisplacementBridgeTests.Galpao_com_tirantes`): com o ELU 02
  levado aos nós (q·L/2 por barra, para as cargas serem as mesmas nos dois motores) e o OpenSees todo corrotacional
  (pórticos `Corotational`, tirantes `corotTruss`, 10 passos), a análise de grandes deslocamentos do Reação dá a mesma
  força nos tirantes (diagonal 40: 1,3301 kN nos dois) e os mesmos deslocamentos (6·10⁻⁷). Com as cargas de barra
  originais a força difere 8% (1,33 × 1,44 kN): o Reação leva a carga de barra aos nós na geometria inicial e a
  `eleLoad` do OpenSees acompanha a barra deformada, e a força num tirante pouco carregado é muito sensível aos
  deslocamentos das pontas.
- Em grandes deslocamentos as diagonais 41, 42, 45 e 46 afrouxam nos dois motores; no P-Delta as duas análises
  (Reação e OpenSees) as deixam com pouca tração (0,53 e 0,28 kN). A mudança vem do método, não do motor.
- A `Truss` não tem rigidez geométrica: falta ao OpenSees o P-Δ do próprio tirante (N/L, pequeno e enrijecedor na
  tração). A diferença sobe pouco em relação à treliça comum e fica no catálogo ("tirante-segunda-ordem").
- Nas outras três combinações (ELU 01, ELU 03 e ELS 01) as diagonais afrouxam e a 2ª ordem do próprio Reação acusa
  mecanismo (limitações, "X de tirantes só de tração com as duas diagonais frouxas"); depende dos pares de
  contraventamento do Motor (issue #101, item 2).

Balanço de 1 m com EI = 1, 40 passos de carga:

| Caso | Elementos | OpenSees (u; w) | Reação (u; w) |
|---|---|---|---|
| Momento 2π·EI/L na ponta (exata: −1; 0) | 4 a 32 | para em λ ≈ 0,5 (meia volta) com qualquer malha e até 1000 passos | −1,000000; 0,000000 |
| Força P·L²/EI = 2 (exata: −0,160642; −0,493457) | 4 | −0,159535; −0,495519 | igual |
| | 8 | −0,160314; −0,494026 | igual |
| | 16 | −0,160518; −0,493665 | igual |
| | 32 | −0,160569; −0,493576 | igual (com tolerância 10⁻⁹; ver gap 4) |

A solução exata da força é a da elástica, integrada numericamente (coincide com a tabela de Mattiasson, 1981).

### Histórico no tempo

Registro de El Centro (1940, em m/s², pico 3,13 m/s²), Newmark com aceleração média, passo de 0,01 s.

| Caso | Pico | Maior diferença | Tempo OpenSees | Tempo Reação |
|---|---|---|---|---|
| Oscilador bilinear (m = 1 t, k = 400 kN/m, Fy = 4 kN, 2% de encruamento cinemático, 2% de amortecimento), 2000 passos | 0,017199 m; 4,0576 kN | 5·10⁻¹¹ do pico | 5 ms | 88 ms |
| Grelha 3D 5×5×20 (4320 gl), Rayleigh 5% nos modos 1 e 3, 1500 passos | 0,391437 m | 1·10⁻¹⁰ do pico | 102 s (UMFPACK); 7 s (BandSPD, estimado em 100 passos) | 2,7 s |

### Pushover com fibras

Pilar em balanço de 3 m, seção 0,40 × 0,60 m em 60 camadas, um elemento formulado em forças com 5 pontos de
Gauss–Lobatto, sem 2ª ordem, controle de deslocamento até 3% de deriva em 60 passos. Aço: só Steel01 / bilinear
(fy = 500 MPa, 1% de encruamento). Concreto armado: Concrete01 (fc = 30 MPa, εc0 = 0,002, patamar até εcu = 0,0035,
sem tração) / parábola-retângulo, com 4 + 4 barras de 25 mm. Sem força normal (ver gap 2).

| Seção | 0,25% | 0,50% | 1,0% | 1,5% | 2,0% | 3,0% |
|---|---|---|---|---|---|---|
| Aço: OpenSees = Reação (kN) | 1199,667 | 2399,333 | 4752,769 | 5873,770 | 6146,347 | 6452,994 |
| Concreto: OpenSees (kN) | 66,258 | 131,377 | 175,197 | 185,645 | 195,774 | 204,736 |
| Concreto: Reação (kN) | 66,258 | 131,377 | 175,197 | 183,730 | 191,160 | 202,925 |

A diferença no concreto aparece depois do esmagamento: passada εcu o Concrete01 mantém fpcu (aqui igual a fc) e a
parábola-retângulo da NBR 6118 (item 8.2.10.1) zera a tensão. É escolha de lei, não erro.

### Grelha 3D (pórtico espacial elástico)

Pilares e vigas de 0,16 m² (I = 0,002 m⁴, J = 0,004 m⁴, E = 2,5·10⁷), vãos de 6 m, andares de 3 m, base engastada,
10 t por nó; força de 1 kN em X em cada nó do topo; 12 modos.

| Modelo | gl | u topo (iguais nos dois) | Períodos | Estático OS | Estático Reação | Modal OS | Modal Reação |
|---|---|---|---|---|---|---|---|
| 3×3×10 | 960 | 0,001629969 | iguais em 10⁻¹² | 8 ms | 15 ms | 0,35 s | 0,23 s |
| 5×5×20 | 4 320 | 0,003251090 | iguais em 10⁻¹² | 76 ms | 134 ms | 4,4 s | 1,2 s |
| 8×8×30 | 14 580 | 0,004765345 | iguais em 10⁻¹¹ | 0,83 s | 1,25 s | 61 s | 11,6 s |
| 12×12×40 | 40 560 | 0,006212895 | — | 8,3 s | 17,1 s | não rodado | 75 s |
| 16×16×50 | 86 700 | 0,007687995 | — | 62 s | 89 s | não rodado | 367 s |
| 5×5×20, massa num nó por andar, 30 modos | 4 320 | — | iguais em 10⁻¹² | — | — | 3,2 s | **750 s** |
| 8×8×30, massa num nó por andar, 45 modos | 14 580 | — | — | — | — | 64 s | **erro** |

OpenSees: estático com UMFPACK (o mais rápido dos que testamos: SparseSYM e ProfileSPD ficaram 1,2 a 1,4 e 3 a 4 vezes mais
lentos), modal com o ARPACK padrão (`-genBandArpack`), que passa de 10 min acima de ~40 000 gl e não foi rodado
nesses dois casos.

## 2. Gaps e propostas

| # | Gap | Gravidade | Proposta |
|---|---|---|---|
| 1 | **Modal com poucos graus com massa.** A iteração de subespaços usa q = 2·modos vetores; quando q passa do número de graus com massa (massa concentrada por andar, diafragma), o subespaço degenera e o motor cai na solução completa (densa, n³): 750 s contra 3 s do OpenSees em 4320 gl, e erro acima de 6000 incógnitas. É o caso típico de prédio com diafragma rígido em que se pedem muitos modos. | Resolvido | Tirar do subespaço as direções sem massa (deflação) ou usar Lanczos com deslocamento espectral; limitar q ao posto da massa. Correção localizada em `GeneralizedEigen`. **Resolvido no PR #20 por deflação:** os 10 pórticos SMF caem de cerca de 5 min para 2 s; 0,7 s em 4320 gl e 5 s em 14 580 gl (OpenSees 64 s), períodos iguais aos do OpenSees em 10⁻¹¹. |
| 2 | **Pushover sem gravidade.** A análise com fibras e a de rótulas aplicam um só padrão de carga multiplicado pelo fator; não há carga constante (peso próprio) antes do empurrão com controle de deslocamento, que é o procedimento usual (o OpenSees faz com `loadConst`). | Resolvido | Opção de carga inicial constante em `FiberFrameOptions` e `PushoverOptions`, como a `initialLoad` que a análise no tempo com ligações já tem. **Resolvido em 08/12** (`ConstantLoad` nas duas). |
| 3 | **Solver linear em modelos 3D grandes.** Cholesky em perfil com Cuthill–McKee: custo ~n·b², que nas grelhas 3D medidas cresceu entre n^2,2 e n^2,6; 1,4 a 2,1 vezes mais lento que o UMFPACK (e cerca de 2,3 vezes mais rápido que o perfil do OpenSees, ProfileSPD). Acima de 10⁵ gl, como prédio com lajes em casca, o tempo vai a minutos. | Média | Cholesky esparso supernodal com ordenação de grau mínimo (AMD) ou dissecção aninhada. Decisão de arquitetura (biblioteca ou implementação própria): ADR com número combinado com o consolidador. |
| 4 | **Tolerância abaixo do arredondamento.** Em grandes deslocamentos com 32 elementos e tolerância 10⁻¹² o resíduo estaciona no arredondamento e a mensagem manda aumentar os passos. | Resolvido | Detectar a estagnação e dizer que a tolerância está abaixo da precisão da máquina. **Resolvido em 08/12** (`GRANDES_TOLERANCIA_ABAIXO_DO_ARREDONDAMENTO`, com a tolerância sugerida). |
| 2 | **Pushover sem gravidade.** A análise com fibras e a de rótulas aplicam um só padrão de carga multiplicado pelo fator; não há carga constante (peso próprio) antes do empurrão com controle de deslocamento, que é o procedimento usual (o OpenSees faz com `loadConst`). | Média | Opção de carga inicial constante em `FiberFrameOptions` e `PushoverOptions`, como a `initialLoad` que a análise no tempo com ligações já tem. |
| 3 | **Solver linear em modelos 3D grandes.** Cholesky em perfil com Cuthill–McKee: custo ~n·b², que nas grelhas 3D medidas cresceu entre n^2,2 e n^2,6; 1,4 a 2,1 vezes mais lento que o UMFPACK (e cerca de 2,3 vezes mais rápido que o perfil do OpenSees, ProfileSPD). Acima de 10⁵ gl, como prédio com lajes em casca, o tempo vai a minutos. | Resolvido | Cholesky esparso supernodal com ordenação de grau mínimo (AMD) ou dissecção aninhada. **Resolvido de outro jeito (08/12):** produto escalar vetorizado no perfil, 2,3 vezes mais rápido (93 → 41 s em 86 700 gl), abaixo do UMFPACK; o grau mínimo foi testado e não compensou nessas grelhas (ver `limitacoes.md`). **Em 22/12** entrou a fatoração multifrontal com grau mínimo e blocos densos, por causa do prédio com lajes em casca. |
| 4 | **Tolerância abaixo do arredondamento.** Em grandes deslocamentos com 32 elementos e tolerância 10⁻¹² o resíduo estaciona no arredondamento e a mensagem manda aumentar os passos. | Baixa | Detectar a estagnação e dizer que a tolerância está abaixo da precisão da máquina. |
| 5 | **Custo fixo em modelos pequenos.** Casos de milissegundos no OpenSees levam dezenas de milissegundos no Reação (inclui a compilação JIT da primeira chamada). | Baixa | Sem ação; irrelevante para o uso. |

## 3. O que um faz e o outro não

Fora do escopo congelado do motor (ADR 0016), o OpenSees tem: análise no tempo com fibras (não linear completa),
biblioteca grande de materiais (Concrete02 e Concrete04, Steel02 de Menegotto–Pinto, Pinching4, molas IMK com
degradação, Hysteretic, Bouc–Wen), elementos de parede (MVLEM, SFI-MVLEM), painel de nó, solo e interação
solo-estrutura, fluido (PFEM), sensibilidade, confiabilidade e processamento paralelo. A seção 4.3 e 4.4 de Gu e
Huang e o pushover/histórico dos pórticos SMF ficaram fora da validação por isso.

O Reação traz no próprio motor, ligados ao fluxo de projeto: flambagem linear e lateral com torção, P-Delta com P-δ,
casos e combinações de carga, construção em etapas com fluência, cargas móveis, espectro de resposta, cascas em
camadas e elementos de fundação.

## 4. Como repetir

```bash
cd tools/estudo-opensees
python os_casos.py elcentro.txt os.json                 # casos e grelhas até 8×8×30
python os_casos.py elcentro.txt os_grandes.json --grandes
dotnet run -c Release --project Bench -- elcentro.txt reacao.json            # lê os.json da pasta atual
dotnet run -c Release --project Bench -- elcentro.txt reacao_grandes.json --grandes
python compara.py os.json,os_grandes.json reacao.json,reacao_grandes.json
```

O registro de El Centro (em m/s², passo de 0,01 s) é o `elcentro.txt` do repositório de Gu e Huang
(https://github.com/OpenSeesXMU/A-practical-guide-to-OpenSees---examples). Os tempos dependem da máquina; a
comparação vale entre os dois programas na mesma máquina.
