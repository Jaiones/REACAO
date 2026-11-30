# Benchmarks de validação

Cada teste automático compara o Reação com uma solução conhecida. Livros e normas não ficam no repositório; os testes citam a fonte.

## Exemplos de livro

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Treliça plana de dois membros | Hibbeler, 8ª ed., Exemplo 14.3, p. 414–415 | Deslocamentos, esforços nas barras, reações |
| Viga com balanço | Hibbeler, 8ª ed., Exemplo 15.1, p. 435–436 | Rotações, flecha na ponta e reações |
| Viga composta com pino interno | Hibbeler, 8ª ed., Exemplo 15.2, p. 437–438 | Flecha do pino, rotações e cortante em função de M0, L e EI |
| Viga de dois vãos com recalque do apoio central | Hibbeler, 8ª ed., Exemplo 15.3, p. 438–439 | Rotações nas pontas e as três reações |
| Viga contínua | Hibbeler, 8ª ed., Exemplo 15.4, p. 440–441 | Rotações em B e C, momento de 108 kN·m em A |
| Viga com apoio deslizante | Hibbeler, 8ª ed., Exemplo 15.5, p. 441–443 | Flechas, rotação, reações em função de P e EI |
| Pórtico de dois membros | Hibbeler, 8ª ed., Exemplo 16.1, p. 451–453 | Cinco deslocamentos e quatro reações |
| Pórtico com membro inclinado | Hibbeler, 8ª ed., Exemplo 16.2, p. 453–456 | Deslocamentos, reações e esforços (ver nota) |
| Eixos locais de barra no espaço | Logan, 4ª ed., Exemplo 5.7, p. 259–260 | Cossenos diretores de x, y e z locais |
| Pórtico espacial de três barras | Logan, 4ª ed., Exemplo 5.8, p. 261–268 | Seis deslocamentos do nó livre e os 36 esforços locais de extremidade |
| Treliça espacial de três barras | Logan, 4ª ed., Exemplo 3.8, p. 93–97 | Deslocamentos e tensões nas barras |
| Viga de Timoshenko biapoiada | Logan, 4ª ed., Exemplo 4.5, p. 172–173 | Flecha no meio do vão com deformação por cortante |

Nota sobre o Exemplo 16.2 do Hibbeler: os deslocamentos impressos (0,716 mm; −2,76 mm; −0,00261 rad) ficam 0,5% a 0,7% abaixo da solução do próprio sistema de equações do livro (0,7194 mm; −2,775 mm; −0,002628 rad). O Reação reproduz a solução do sistema; o teste aceita 1% contra os valores impressos.

## Casos de validação da AFNOR (série SSLL)

Fonte: AFNOR, *Guide de validation des progiciels de calcul de structures* (1990), com os valores de referência reproduzidos no *Autodesk Robot Structural Analysis Verification Manual — Comparison with AFNOR benchmarks* (2025), p. 6–20. São os mesmos casos com que o Robot é validado.

| Caso | Estrutura | O que confere | Resultado |
| --- | --- | --- | --- |
| SSLL01 | Viga biengastada com carga uniforme, forças axiais, força e momento concentrados | Cortante, momento, flecha, reação horizontal | Igual à referência |
| SSLL02 | Viga de Timoshenko biapoiada | Flecha com deformação por cortante | Igual à referência |
| SSLL03 | Viga com apoio elástico no meio | Momento, flecha, reação da mola | Igual à referência |
| SSLL05 | Duas vigas unidas por ligação rígida | Flecha, reações e momentos (com trecho rígido) | Dentro de 0,01% |
| SSLL06 | Arco de quarto de círculo engastado | Dois deslocamentos e a rotação da ponta | Dentro de 0,05% (poligonal de 90 barras) |
| SSLL07 | Arco com carga fora do plano | Deslocamento, torção e flexão | Dentro de 0,05% |
| SSLL08 | Arco semicircular biapoiado | Rotações nos apoios, flecha, deslocamento do apoio móvel | Dentro de 0,05% (poligonal de 180 barras) |
| SSLL09 | Treliça de duas barras | Flecha e esforços | Igual à referência |
| SSLL11 | Treliça de quatro barras | Quatro deslocamentos | Igual ao Robot; 0,008% da AFNOR num valor, como o próprio manual registra |
| SSLL04 | Pórtico espacial sobre apoios elásticos, com rótula esférica | Deslocamentos, rotações e momentos, com barras incompressíveis (AFNOR) e com A = 0,001 m² (ICAB) | Igual às duas referências |
| SSLL10 | Pórtico com ligações laterais (quatro barras num nó) | Rotação do nó e os quatro momentos | Igual à referência |
| SSLL13 | Viga armada com tirante encurtado por temperatura | Tração no tirante, momento no meio e flecha (Timoshenko) | Igual à referência |
| SSLL14 | Pórtico de duas águas rotulado nos pés | Reações e flecha da cumeeira | Igual à referência |
| SSLL15 | Viga livre sobre base elástica (Winkler) | Momento, flechas e rotação | Igual ao Robot (elemento exato); 0,06% da AFNOR na flecha da ponta, como o manual registra |
| SSLL16 | Viga biapoiada sobre base elástica | Rotação, reação, flecha e momento | Dentro de 0,01% |

Casos da série que ainda não rodam:

| Caso | Motivo |
| --- | --- |
| SSLL12 | Treliça com temperatura, recalques e apoio inclinado: as fontes consultadas não trazem a lista de barras nem a seção de cada uma |

Os dados de entrada que o manual do Robot só mostra em figura (seções, módulo, cargas) foram conferidos com o enunciado original da AFNOR transcrito no guia de validação da ICAB: https://www.icab.eu/guide/valid/icab_guide_ssll.pdf. Conferem com os usados em SSLL06, 09, 11, 14, 15 e 16, e são a fonte de SSLL04, 10 e 13.

## Exemplos de verificação do SAP2000

Fonte: COMPUTERS AND STRUCTURES. *Analysis Verification Examples for SAP2000 and CSiBridge*. 2016, grupo 1 (Frames). Os resultados independentes do manual são cálculos manuais. Unidades: kip e polegada.

| Exemplo | Estrutura | O que confere | Resultado |
| --- | --- | --- | --- |
| 1-001 | Pórtico isostático de três barras, sete carregamentos (peso próprio, distribuídas globais, locais, projetada, trapezoidais, concentradas, força e momento nodais) | Um deslocamento por caso | Os sete iguais |
| 1-002 | Balanço sob temperatura uniforme e gradiente | Deslocamentos livres e reações com a ponta impedida | Iguais, inclusive o caso de temperatura variando ao longo do eixo |
| 1-003 | Eixo com torque distribuído uniforme e triangular e torques concentrados | Reação e dois giros por caso | Iguais |
| 1-004 | Balanço em W12X106 com a seção girada 30° | Uy e Uz na ponta, três carregamentos | Iguais |
| 1-005 | Pórtico com seis condições no apoio: recalque, mola com recalque, giro imposto, mola de rotação com giro, rolo inclinado, rolo inclinado com recalque | Reações e giro | Os seis iguais |
| 1-006 | Balanço de seção variável em quatro trechos (variação linear, parabólica e cúbica da inércia) | Momento do peso próprio e seis deslocamentos da ponta | Iguais (5 algarismos) |
| 1-007 | Liberação de cortante, de normal e de momento | Reações no engaste | Iguais |
| 1-008 | Balanço com engaste parcial (molas de rotação e de cortante) | Flecha com flexão e cortante | Igual |
| 1-010 | Balanço com trecho rígido de 0%, 50% e 100% | Flecha na ponta | Iguais |
| 1-011 | Barra lançada fora do eixo dos nós (ponto de inserção) | Momentos no engaste e na barra, carga no nó e no eixo | Iguais |
| 1-012 | Pórtico contraventado com diagonal sem compressão ou sem tração | Deslocamento do topo e reações, três modelos | Iguais |
| 1-013 | Viga biapoiada sobre base elástica (Timoshenko, 1956) | Flecha e momento no meio | Iguais, com duas barras (o SAP2000 precisa de 100 elementos por barra) |
| 1-014 | Balanço: cinco primeiros modos de flexão | Períodos, seis discretizações | Iguais aos do SAP2000 com massa concentrada; com massa consistente e 10 barras, dentro de 0,04% da solução de Clough e Penzien |
| 1-016 | Tirante com carga transversal (P-Delta) | Flecha e momento no meio, três discretizações | Iguais aos do SAP2000 em cada malha; com 32 barras, iguais a Timoshenko |
| 1-017 | Corda tracionada (modal com rigidez do caso de tração) | Três frequências | Iguais aos do SAP2000 com 10 elementos; dentro de 0,03% da teoria da corda |
| 1-018 | Pórtico com deformação de flexão, cortante e normal | Flecha com tudo e só com flexão | Iguais |
| 1-019 | Flambagem de pórtico de bases rotuladas | Carga crítica, três discretizações | Iguais aos do SAP2000; 280,19 kip de Timoshenko e Gere com 4 barras por peça |
| 1-021 | Pórtico de Bathe e Wilson, 10 vãos e 9 andares | Três primeiros autovalores | Iguais (6 algarismos) |

Nota sobre o Exemplo 1-019: o enunciado imprime E = 29 900 ksi, mas o cálculo manual do próprio exemplo (e o resultado de 280,19 kip) usa E = 29 000 ksi. O teste usa 29 000.

Exemplos do grupo que continuam fora do alcance, cada um com o módulo em que entra:

| Exemplo | Assunto | Por que ainda não | Onde entra |
| --- | --- | --- | --- |
| 1-009 | Protensão com cabo e perdas | Precisa do traçado do cabo, das perdas e das cargas equivalentes; é assunto do concreto protendido | Trilha de concreto |
| 1-015 | Carregamento harmônico em regime permanente | Análise no domínio da frequência com amortecimento | v0.7 (dinâmica) |
| 1-020, 1-022, 1-024, 1-025 | Espectro de resposta e histórico no tempo | Precisam de combinação modal, amortecimento e integração no tempo; a análise modal que eles usam já existe | v0.7 (dinâmica) |
| 1-023 | Autovalores de pórtico espacial (ASME) | Dados da figura ilegíveis no PDF do acervo | Quando houver o enunciado completo |
| 1-026 | Rótulas plásticas | Não linearidade do material | Depois da v1.0 |
| 1-027 | Construção em etapas | Sequência de montagem com mudança de modelo | Depois da v1.0 |
| 1-028, 1-029 | Grandes deslocamentos | Equilíbrio na geometria atualizada (o P-Delta do Reação vale para deslocamentos pequenos) | Depois da v1.0 |
| 1-030 | Cargas móveis | Linhas de influência e envoltórias | Módulo de pontes (fora do roteiro atual) |

## Estabilidade e dinâmica: exemplos de livro e soluções fechadas

| Teste | Fonte | O que confere | Resultado |
| --- | --- | --- | --- |
| Coluna engastada e livre com um elemento | Cook, Malkus e Plesha, 3ª ed., exemplo "Classical Linear Buckling", p. 443–444 (eqs. 14.5-8 a 14.5-10) | λcr = 2,4860·EI/L² e forma do modo | Iguais |
| Coeficientes de flambagem de barras isoladas | ABNT NBR 8800:2008, Anexo E, Tabela E.1, casos (a) a (f), valores teóricos de K | K a partir da carga crítica, com 8 barras | Dentro de 0,05% (caso b: 0,699 contra 0,7 da tabela) |
| Viga-coluna com carga uniforme e compressão de 60% da carga de Euler | Timoshenko e Gere, Theory of Elastic Stability, cap. 1 (solução fechada) | Flecha e momento no meio; recusa acima da carga crítica | Dentro de 0,01% com 16 barras |
| Vibração axial de barra engastada | Logan, 4ª ed., Exemplo 16.3, p. 665–668 | λ = (2 ∓ √2)·μ com massa concentrada, 0,648μ com massa consistente, forma do 1º modo | Iguais |
| Viga biengastada | Logan, 4ª ed., Exemplo 16.5, p. 675–678 | ω = 4,90 (dois elementos, massa concentrada) e 5,59 (exato) vezes √(EI/Aρ)/L² | Iguais |
| Balanço | Logan, 4ª ed., Exemplo 16.6, p. 678–680 | 205 rad/s com dois elementos; 228 e 1434 rad/s da teoria de vigas | Iguais (ver nota) |
| Massa no nó | Solução fechada do oscilador de um grau de liberdade | ω = √(3EI/mL³) e √(EA/mL) | Exatos |

Nota sobre o Exemplo 16.6 do Logan: a conta manual do livro dá o coeficiente 3,148; o valor do modelo de dois elementos com massa concentrada é 3,156 (205,2 rad/s, os 205 rad/s da Tabela 16-3).

## Validação com fontes publicadas na internet

| Teste | Fonte | O que confere | Resultado |
| --- | --- | --- | --- |
| Galpão de duas águas, quatro carregamentos em separado | Code_Aster, manual de validação V3.01.014 (SSLL14): https://ericca.uqtr.ca/fr11.7/man_v/v3/v3.01.014.pdf | Empuxo e reação vertical no pé, dois deslocamentos da cumeeira, por caso (carga na água, carga na cumeeira, força horizontal e momento no topo do pilar) | Iguais, com 6 a 7 algarismos |
| Pórtico retangular, pés rotulados e engastados | Fórmulas de Kleinlogel, em New Steel Construction, fev. 2022: https://www.newsteelconstruction.com/wp/wp-content/uploads/2022/02/techFeb22.pdf | Momentos no canto e no pé, empuxo | Iguais |
| Pórtico retangular com ligações flexíveis | Mesma fonte (fórmulas modificadas com molas no pé e na ligação viga–pilar) | Momentos no canto e no pé para três combinações de rigidez | Iguais |
| Estaca longa, solo de rigidez constante, topo livre e topo impedido de girar | Solução de Winkler/Hetényi; rigidezes de topo em Agapaki, Karatzia e Mylonakis (2018): https://core.ac.uk/download/195282991.pdf | Deslocamento e rotação do topo, momento máximo e sua profundidade, momento de engastamento | Dentro de 0,01% a 0,05% |
| Estaca em solo de rigidez crescente (Reese e Matlock) | Rocscience, exemplo do RSPile: https://www.rocscience.com/learning/reese-and-matlock-pile-response-to-lateral-loading-in-elastic-soil-using-rspile | Momento de engastamento no topo: 271,1 kN·m | 271,16 kN·m |

## Problemas de Castillo (2017), conferidos no Ftool

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Viga contínua de três vãos | Castillo, Problema 04, p. 124–126 (Pytel e Singer, Prob. 812) | M2 = −7560/17 e M3 = −10365/17 N·m, exatos |
| Viga contínua biengastada | Castillo, Problema 09, p. 158–163 (Pytel e Singer, Prob. 873) | 1200, 5600 e 9200 N·m, exatos |
| Pórtico indeslocável | Castillo, Problema 10, p. 164–167 (Hibbeler, Exemplo 12.5) | Momentos dentro de 0,05% do Ftool e de 0,5% da distribuição de momentos |

## Modelo plano (plano XZ)

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Viga em balanço com carga na ponta | Gere, cap. 9 | Flecha PL³/3EI, rotação, reação, momento no engaste |
| Viga biapoiada com carga uniforme | Gere, cap. 9 | Reações, M = wL²/8, cortante, rotação no apoio |
| Flecha no meio do vão | Gere, cap. 9 | 5wL⁴/384EI com nó intermediário |
| Viga biengastada com carga uniforme | Martha, seção 4.4.4 | Momentos wL²/12 e wL²/24 |
| Viga engastada e apoiada | Gere, cap. 10 | Reação 3wL/8, momento wL²/8, máximo 9wL²/128 |
| Carga concentrada em viga biengastada | Martha, seção 4.4.4 | Momentos Pab²/L² e Pa²b/L² |
| Viga Gerber (rótula interna) | Estática | Momento nulo na rótula, reações |
| Barra axial com mola | Solução fechada | u = P/(EA/L + k) |
| Pórtico com carga lateral | Equilíbrio | Soma das cortantes, antissimetria |
| Peso próprio e carga projetada | Estática | Resultantes e reações |
| Plano contra espacial | O mesmo pórtico nos dois espaços | Deslocamentos e N, V, M iguais |
| Mecanismo, nós coincidentes, nó e carga fora do plano | Verificação do modelo | Erros detectados antes ou durante o cálculo |

## Modelo espacial

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Balanço com carga na ponta, nos dois planos | Gere, cap. 9 | PL³/3EI com Iy e com Iz, rotações, sinais de My e Mz |
| Torção e tração no balanço | Gere, caps. 2 e 3 | φ = TL/GJ e δ = PL/EA |
| Giro da seção de 90° e de 30° | Gere, cap. 9, superposição | Troca de inércia e flexão oblíqua |
| Pilar vertical | Logan, eq. 5.5.15 | Eixos locais do caso especial e inércia usada |
| Balanço em L fora do plano | Gere, caps. 3 e 9, superposição | Flexão dos dois trechos mais torção do primeiro |
| Viga biengastada ao longo de Y | Martha, seção 4.4.4 | qL²/12 e qL²/24 no plano x–z local |
| Viga engastada e rotulada, inclinada em planta | Gere, cap. 10 | 3qL/8, 9qL²/128 e travamento de rotações inclinadas |
| Pórtico espacial com todos os recursos | Estática | Equilíbrio global e estática de cada barra, com trecho rígido, ligação semirrígida, apoio inclinado, recalque e todas as cargas |
| Grelha em T, com e sem torção | Estática | Torção de compatibilidade e liberação de torção |
| Peso próprio e carga projetada no espaço | Estática | Resultantes |
| Viga que gira livre no próprio eixo | Verificação do modelo | Mecanismo detectado |

## Recursos da barra e dos apoios

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Timoshenko em balanço | Timoshenko e Gere; Martha, eq. 4.15 | PL³/3EI + PL/(G·As) |
| Carga na barra × nó sob a carga | Consistência interna, com e sem cortante | Engastamento perfeito pelo PFV |
| Carga triangular em viga biengastada | Martha, Figura 4.45 | qL²/30, qL²/20, 3qL/20, 7qL/20 |
| Carga triangular em viga biapoiada | Gere, cap. 4 | qL/6, qL/3, qL²/(9√3) em L/√3 |
| Carga uniforme parcial | Estática | Reações e momentos |
| Momento concentrado em viga biengastada | Martha, Figura 4.45 | M·b(2a − b)/L², M·a(2b − a)/L², 6Mab/L³ |
| Momento distribuído em viga biapoiada | Estática | Momento fletor nulo, cortante constante |
| Torque distribuído em balanço | Gere, cap. 3 | t·L²/2GJ |
| Normal liberada numa ponta | Estática | Toda a carga axial na outra ponta |
| Cortante liberado numa ponta | Gere, cap. 10, por simetria | −qL²/3 e +qL²/6 |
| Ligação semirrígida nas duas pontas | Pfeil, seção 1.9.3 (conceito); solução fechada | (qL²/12)/(1 + 2EI/kL) e os limites rígido e rotulado |
| Liberações instáveis | Verificação do modelo | Barra solta recusada |
| Trecho rígido com braço vertical | Cinemática de corpo rígido | PL/EA + Ph²L/EI e −PhL²/2EI |
| Trechos rígidos nos pilares | Martha, seção 4.4.4, no vão livre | q·l₀²/12 e momento no eixo do pilar |
| Empenamento impedido | Vlasov; Timoshenko e Gere | Giro com uma e com duas pontas impedidas |
| Empenamento dominante | Limite analítico | Rigidez 12·E·Cw/L³ |
| Apoio móvel inclinado | Logan, seções 3.9 e 5.3; estática | Reação normal ao plano, deslocamento ao longo do plano |
| Recalque em viga hiperestática | Martha, seções 2.5 e 4.4.2 | 6EIρ/L², 12EIρ/L³, 3EIρ/L², 3EIρ/L³ |
| Recalque em viga isostática | Martha, seção 2.5 | Movimento de corpo rígido, sem esforços |
| Temperatura uniforme | Martha, seção 4.3.1.2 | N = −EAαΔT na barra impedida; alongamento livre αΔT·L |
| Gradiente de temperatura | Martha, seção 4.3.1.2; Gere, cap. 9 | αgL²/8, αgL²/2 e momento EIαg na viga biengastada |
| Encurtamento imposto | Solução fechada | N = EAδ/L |
| Recalque transmitido por mola | SAP2000 Basic Analysis Reference, "Spring Displacements"; solução fechada | u = k·u_t/(EA/L + k) |
| Liberações instáveis | SAP2000 Basic Analysis Reference, "Unstable End Releases" | Lista de combinações recusadas na verificação do modelo |
| Base elástica com carga uniforme | Hetényi (modelo de Winkler); solução fechada | w = q/k, sem esforços; reação da base igual à carga |

## Próximos benchmarks

- Logan, Exemplos 5.5 e 5.6 (grelhas) e Exemplo 3.9 (treliça espacial em SI).
- Martha, cap. 6 (exemplos de viga contínua e pórticos simples).
- Silva Castillo (2017): faltam os problemas 1 a 3 e 5 a 8 (os de linha de influência não se aplicam ainda).
- Hibbeler: restam os Exemplos 15.1 a 15.3 e 16.3 (o PDF é digitalizado; os exemplos foram lidos das páginas).
- AFNOR SSLL04, 10, 12 e 13, quando o enunciado original estiver no acervo.
- Empenamento e trechos rígidos contra exemplo publicado, quando a fonte entrar no acervo.
