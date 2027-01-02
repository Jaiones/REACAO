# Benchmarks de validação

Cada teste automático compara o Reação com uma solução conhecida. Livros e normas não ficam no repositório; os testes citam a fonte. O resumo por área, com o valor publicado, o do Reação e a causa de cada diferença, está em [validacao.md](validacao.md).

## Validação pública (roteiro 10.3)

O pacote `tests/Reacao.Benchmarks` roda uma seleção dos casos abaixo (Hibbeler 14.3, 15.1 e 15.4; Logan 5.8; AFNOR SSLL01, 09, 11 e 14; SAP2000 1-014 e 1-019) no Reação e, quando o OpenSeesPy está instalado, no OpenSees, e escreve a tabela "referência × motor × diferença" de cada grandeza, com a fonte (autor, edição, exemplo, página). Só os números de referência e a citação vêm da fonte.

```bash
dotnet run --project tests/Reacao.Benchmarks -- docs/validacao-publica.md
```

Sem o OpenSees, a linha dele é pulada (ou use `--sem-opensees`). O comando sai com código 1 se alguma grandeza do Reação ficar fora da tolerância, que é a do arredondamento publicado; o CI roda o pacote a cada PR. A última tabela gerada está em [validacao-publica.md](validacao-publica.md). Para acrescentar um caso, inclua em `tests/Reacao.Benchmarks/Cases.cs` o modelo, as análises e as grandezas com o valor publicado.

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
| Viga contínua com mísulas parabólicas | Hibbeler, 8ª ed., Exemplo 13.1, p. 396–398 | Momentos em B e C: 241,35 e 98,00 kN·m contra 241,43 e 98,01 |
| Treliça com rolo num plano a 45° | Hibbeler, 8ª ed., Exemplo 14.6, p. 419–421 | Deslocamentos e reações, iguais |
| Barra feita curta demais | Hibbeler, 8ª ed., Exemplo 14.7, p. 423–424 | Deslocamentos e forças, iguais |
| Diagonal aquecida em quadro hiperestático | Hibbeler, 8ª ed., Exemplo 14.8, p. 424–425 | Força na diagonal: −27,63 kN, igual à solução exata; o livro dá −27,09 porque arredonda 0,03536 para 0,035 |
| Viga com a ponta presa a um cabo | Gere, Mecânica dos Materiais, 5ª ed., Exemplo 10.6, p. 530–531 | Força no cabo, igual à fórmula |
| Eixos locais de barra no espaço | Logan, 4ª ed., Exemplo 5.7, p. 259–260 | Cossenos diretores de x, y e z locais |
| Pórtico espacial de três barras | Logan, 4ª ed., Exemplo 5.8, p. 261–268 | Seis deslocamentos do nó livre e os 36 esforços locais de extremidade |
| Treliça espacial de três barras | Logan, 4ª ed., Exemplo 3.8, p. 93–97 | Deslocamentos e tensões nas barras |
| Viga de Timoshenko biapoiada | Logan, 4ª ed., Exemplo 4.5, p. 172–173 | Flecha no meio do vão com deformação por cortante |
| Viga mista VS 450 × 60, vão de 12 m, laje maciça de 120 mm (`CompositeBeamPublishedTests`) | Lucena Filho, TCC UFPB 2023, "Exemplo de cálculo 1" (Tabelas 7 a 11), com as notas de J. Fruchtengarten (NBR 8800:2008) | b = 2,5 m; ΣQRd mínimo 2094 kN; linha neutra na laje a 64,8 mm do topo do perfil; MRd = 665 kN·m em interação completa. O QRd de um pino sai 71,3 kN na edição de 2024 (ruptura do aço, L.8.2.1.1), contra 88,4 kN da fórmula do concreto de 2008, por isso os 24 pinos do exemplo dão interação parcial aqui |
| Consolo curto 30 × 50, Fd = 300 kN a 0,25 m, Hd = 60 kN (`CorbelTests.Short_corbel_tie_matches_the_precast_code_formula`) | Fórmula do tirante dos consolos curtos da ABNT NBR 9062:2017 (7.3), transcrita em V. C. Santos, TCC UnB 2022, eq. 27 e 28 | Tirante das bielas e tirantes da NBR 6118 a menos de 10 % de (0,1 + a/d)·Fd/fyd + Hd/fyd. Não há exemplo numérico completo de consolo nas fontes públicas consultadas (UTFPR e UnB só trazem resultados parciais); muro de arrimo segue em conta fechada (Rankine), sem exemplo público achado |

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

### Segunda leva: os exemplos que tinham ficado fora

| Exemplo | Estrutura | O que confere | Resultado |
| --- | --- | --- | --- |
| 1-009 | Viga protendida com cabo parabólico, atrito e perda por encurtamento | Flecha e momento no meio | 0,17001 in e −2058,7 kip·in, contra 0,17028 e −2061,5 do SAP2000 com protensão por cargas (0,15%); cálculo manual simplificado do exemplo: 0,16564 e −2004,3 (o manual aceita 3%) |
| 1-015 | Viga biengastada com carga harmônica | Flecha no meio em regime permanente | 0,0544 in, igual ao SAP2000; Paz (cinco modos): 0,0541 |
| 1-020 | Pórtico de dois andares, espectro de resposta, SRSS | Períodos, deslocamentos e seis momentos | Iguais aos do SAP2000; dentro de 0,3% de Chopra |
| 1-022 | Pórtico de sete andares com pisos indeformáveis | Estático, sete períodos, massa participante, espectro SRSS e CQC, histórico modal e direto | Estático, modal e espectro iguais (4 a 6 algarismos). Histórico: ver nota |
| 1-023 | Pórtico espacial da ASME, 24 modos | Doze primeiras frequências | Dentro de 1% das independentes (Peterson; DeSalvo e Swanson) e de 3% do SAP2000 (ver nota) |
| 1-024 | Pórtico espacial de dois andares com diafragmas rígidos e massa excêntrica | Quatro períodos e Ux por CQC, SRSS, ABS e 10% | Iguais |
| 1-025 | Edifício em L contraventado, três diafragmas, massa com inércia de rotação | Frequências, deslocamentos e normais por CQC, SRSS e ABS | Iguais (17 valores) |
| 1-026 | Balanço com rótulas plásticas de momento e de cortante, com queda de resistência | Carga, flecha e rotação nos três pontos | Iguais ao cálculo manual |
| 1-027 | Construção em três etapas (entra e sai barra) | Flecha e reação por etapa | Iguais |
| 1-028 | Arco triarticulado com 1 ft de deslocamento | Reação vertical de 3497 kip | Igual |
| 1-029 | Pilar em balanço dobrado até 180° | Ux, Uz e momento com 4, 16 e 64 barras | Iguais aos do SAP2000 em cada malha (65,328; 63,764; 63,668 in); 63,662 in e 10 295 kip·in exatos |
| 1-030 | Ponte biapoiada com caminhão H20-44 e carga de faixa (exemplo do CSiBridge) | Momento e reação máximos | 345,96 kip·ft na seção crítica (AASHTO: 346,0), 345,6 nas seções a cada 2 ft (igual ao programa), reações de 37,2 e 38,8 kip |

Com isso os 30 exemplos do grupo de barras estão reproduzidos.

Nota sobre o histórico no tempo do Exemplo 1-022: o arquivo de registro do SAP2000 (ELCENTRO) não é público e é outra digitalização do terremoto. O espectro tabelado no exemplo fica 13% acima do espectro do registro usado aqui (o de Chopra) no período do 1º modo. Por isso os picos do histórico (4,89 in contra 5,49 in) não são comparáveis em valor absoluto. O que o teste confere: (a) histórico modal e integração direta com o mesmo amortecimento dão o mesmo resultado, como o manual mostra para os casos MHIST2 e DHIST2; (b) a razão entre o pico do histórico e o resultado espectral bate com a do manual (1,01); (c) o mesmo registro reproduz os valores publicados por Chopra para osciladores simples (tabela abaixo).

Nota sobre o Exemplo 1-023: o enunciado imprime E = 27 900 lb/in²; o valor coerente com as frequências é 27,9×10⁶. Com deformação por cortante (área de metade da seção do tubo) o Reação fica dentro de 1% das frequências independentes; o SAP2000 fica 2% a 3% acima delas nos modos 5 a 12, diferença que o próprio manual aceita.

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

| Oscilador sob o registro de El Centro, 2% de amortecimento | Chopra, *Dynamics of Structures*, Figura 6.4.1 | Deformação máxima de 2,67 in (T = 0,5 s) e 5,97 in (T = 1 s), por histórico modal e por integração direta | Dentro de 0,8% (valores do livro com 3 algarismos) |
| Oscilador amortecido com força harmônica | Solução fechada (Chopra, cap. 3) | Amplitude em regime permanente pelo método harmônico, pelo histórico modal e pela integração direta | Exato; 0,02%; 0,2% |
| Carga súbita | Solução fechada u = (F/k)(1 − cos ωt) | Histórico e máximo de 2F/k | Exato na integração modal |
| Treliça abatida de duas barras | Equilíbrio na posição deformada (Crisfield, vol. 1, cap. 1) | Deslocamento com 40% da flecha e reações | Exato |
| P-Delta com diagonais só de tração | Fator k/(k − ΣP/h) sobre a 1ª ordem | Deslocamento lateral | Dentro de 0,03% |
| Cabo reto excêntrico e cabo parabólico sem perdas | Cargas equivalentes (Lin e Burns) | Momento −P·e, normal −P, contraflecha | Exatos; 0,02% com 200 trechos |
| Linha de influência de viga contínua de dois vãos | Tabelas de vigas contínuas (Hibbeler, seção 10.10) | Reação central 11/16, momento no apoio −3L/32, carga de faixa só nos trechos desfavoráveis | Exatos; 0,3% nas áreas |
| Máximos dos diagramas | Gere, cap. 10 | 9wL²/128 a 5L/8 do engaste; máximo sob carga concentrada | Exatos |

## Cascas (primeira etapa)

Fonte dos problemas: MACNEAL, R. H.; HARDER, R. L. A proposed standard set of problems to test finite element accuracy. *Finite Elements in Analysis and Design*, 1985. São os mesmos dos exemplos 2-001, 2-002, 2-005 e 2-006 do manual de verificação do SAP2000 (o PDF do acervo traz só o índice desse grupo).

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Teste da malha de membrana (malha fora de esquadro) | Deslocamentos internos e tensões constantes | Exato | Exato |
| Teste da malha de flexão | Flechas, rotações e momentos constantes | 1,111×10⁻⁷ | Exato |
| Placa quadrada apoiada, carga uniforme, malha 8 × 8 | Flecha no centro | 4,062 | 4,041 (−0,5%) |
| Placa quadrada apoiada, carga concentrada | Flecha no centro | 11,60 | 11,54 (−0,5%) |
| Placa quadrada engastada, carga uniforme | Flecha no centro | 1,26 | 1,251 (−0,7%) |
| Placa quadrada engastada, carga concentrada | Flecha no centro | 5,60 | 5,40 (−3,5% com 8 × 8) |
| Viga reta, seis elementos: tração | Deslocamento da ponta | 3,0×10⁻⁵ | 2,987×10⁻⁵ (−0,4%) |
| Viga reta: cortante no plano | Deslocamento da ponta | 0,1081 | 0,1073 (−0,7%) |
| Viga reta: cortante fora do plano | Deslocamento da ponta | 0,4321 | 0,4235 (−2,0%) |
| Cobertura de Scordelis-Lo, 8 × 8 e 16 × 16 | Flecha no meio da borda livre | 0,3024 | 0,3016 com 16 × 16 (−0,3%) |
| Viga curva, 6 elementos | Deslocamento da ponta, no plano e fora | 0,08734 e 0,5022 | 0,0766 e 0,4666 (−12% e −7%; ver ADR 0007) |
| Viga curva, 24 elementos (24 × 4 fora do plano) | Idem | 0,08734 e 0,5022 | 0,0883 e 0,4853 (+1% e −3%) |
| Triângulo: testes da malha de membrana e de flexão | Campos constantes | Exato | Exato |
| Triângulo: placa quadrada 16 × 16, apoiada e engastada | Flecha no centro | 4,062 e 1,26 | 3,989 e 1,178 (−1,8% e −6,5%) |
| Malha mista de quadriláteros e triângulos, placa apoiada | Flecha no centro | 4,062 | 4,051 (−0,3%) |
| Viga torcida, 12 × 2 elementos empenados | Deslocamento da ponta nas duas direções | 0,005424 e 0,001754 | 0,005423 e 0,001761 |
| Casca hemisférica com abertura, 8 × 8 e 16 × 16 | Deslocamento radial na carga | 0,0940 | 0,0928 e 0,0931 (−1%) |
| Placa retangular 2 m × 1 m, teoria de placa fina (RFEM, exemplo de verificação 0073 da Dlubal) | Flecha no centro: uniforme, hidrostática, parcial, concentrada | 2,916; 2,916; 0,776; 7,848 mm | 2,907; 2,907; 0,774; 7,849 mm |
| Placa quadrada engastada, 16 × 16: momentos recuperados nos nós | Centro e meio da borda | 0,0231·qa² e −0,0513·qa² | −0,6% e −3,2% |
| Placa quadrada apoiada, 30 × 30 e 60 × 60 (montagem esparsa e fatoração em perfil) | Flecha e momento no centro | 0,00406·qa⁴/D e 0,0368(1+ν)·qa² | Dentro de 0,6% e 0,5%; 0,2 s e 2 s |
| Placa quadrada apoiada, malha 10 × 10, massa concentrada | Frequência fundamental (2π²/a²)·√(D/ρt) | 125,9 rad/s | 124,6 (−1,0%) |
| Laje sobre viga de borda | Equilíbrio global e trabalho conjunto de casca e barras | Estática | Fecha |

O manual antigo do SAP2000 (COMPUTERS AND STRUCTURES, *SAP2000 Verification Manual*, 20 exemplos) traz os mesmos problemas com os resultados do elemento de casca do programa, o que dá uma segunda comparação:

| Problema | Teórico | SAP2000 (casca) | Reação |
| --- | --- | --- | --- |
| Viga reta, cortante no plano | 0,1081 | 0,1072 | 0,1062 |
| Viga reta, cortante fora do plano | 0,4321 | 0,4263 | 0,4235 |
| Viga curva, no plano e fora | 0,0873 e 0,5022 | 0,0775 e 0,4518 | 0,0766 e 0,4666 |
| Viga torcida | 0,005424 e 0,001754 | 0,005413 e 0,001770 | 0,005423 e 0,001761 |
| Placa apoiada, uniforme e concentrada | 4,062 e 11,60 | 4,061 e 11,77 | 4,041 e 11,54 |
| Placa engastada, uniforme e concentrada | 1,26 e 5,60 | 1,29 e 5,76 | 1,251 e 5,40 |
| Scordelis-Lo | 0,3024 | 0,3068 (6 × 6) e 0,3012 (18 × 72) | 0,3038 (8 × 8) e 0,3016 (16 × 16) |
| Casca hemisférica, 8 × 8 | 0,0940 | 0,0937 | 0,0928 |

Outros exemplos do manual antigo:

| Exemplo | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| 10, torção da viga reta | Giro da ponta | 0,03208 (MacNeal e Harder) | 0,0302 com um elemento na largura; 0,0334 com seis (ver nota) |
| 14, placa 2 × 10, malha 12 × 30 | Flecha no centro: apoiada (uniforme, concentrada) e engastada | 12,97; 16,96; 2,56; 7,23 | 12,83; 16,77; 2,53; 7,00 |
| 15, placa quadrada em balanço, 10 × 10 | Períodos dos cinco primeiros modos | Leissa (placa fina, ν = 0,3): 0,01708; 0,00700; 0,00278; 0,00218; 0,00192 s | 0,01726; 0,00713; 0,00284; 0,00227; 0,00198 s (ver nota) |
| 18, pórtico com P-Delta, carga no meio | Rotação, momentos na base e no canto, empuxo | 0,09192; 4606,6; 8254,0; 128,6 (funções de estabilidade) | Dentro de 0,2% |
| 18, carga a um quarto do vão | Deslocamento lateral, rotações, momentos | 1,893; 0,1013; 0,0367; 2544,9; 6088,6; 4456,9 | Deslocamento e rotações dentro de 1%; momentos dentro de 2,5% |
| Placa apoiada sobre base elástica, 20 × 20 | Flecha no centro pela série de Navier | 2,901 mm | 2,916 mm (+0,5%) |

Etapas seguintes das cascas:

| Teste | Referência | Reação |
| --- | --- | --- |
| Temperatura uniforme e gradiente, placa livre e placa impedida | α·ΔT·L sem esforços; N = −E·α·ΔT·t/(1 − ν); curvatura α·g sem momentos; M = E·t³·α·g/(12(1 − ν)) | Exatos |
| Flambagem de placa quadrada apoiada, 16 × 16, compressão numa e nas duas direções | k·π²·D/a² com k = 4 e k = 2 (Timoshenko e Gere) | +0,5% |
| Flambagem de chapa no próprio plano (coluna engastada e livre) | π²·E·I/(4L²) | −0,5% |
| P-Delta com cascas: tirante do Exemplo 1-016 em faixa de casca | 0,54330 in (Timoshenko) | 0,5416 in (−0,3%) |
| Modos de placa apoiada, 24 × 24, massa consistente, iteração de subespaços | ω_mn = π²(m² + n²)/a²·√(D/ρt) | Dentro de 0,5% no 1º e de 1,5% até o 4º |
| Placa ortotrópica apoiada, 20 × 16 | Série de Navier (Timoshenko e Woinowsky-Krieger, arts. 85 e 86) | −0,1% |

Nota sobre o Exemplo 10: o manual imprime 0,00321 (teórico) e 0,00233 (casca do SAP2000), dez vezes menores que o valor de MacNeal e Harder; a torção de Saint-Venant da seção dá 0,0341. A razão entre o programa e o teórico no manual é 73%; no Reação, 94% com a mesma malha.

Nota sobre o Exemplo 15: o manual não dá o coeficiente de Poisson. Com ν = 0,3 o Reação fica 1% a 4% acima da solução de placa fina de Leissa em todos os modos. Os períodos do SAP2000 no manual (0,01787; 0,00654; 0,00288; 0,00228; 0,00190) coincidem com os do Reação no 3º e no 4º modo e diferem 3% no 1º e 8% no 2º; no 2º modo o valor do manual fica 6% abaixo do de Leissa.

Nota sobre o Exemplo 18: a solução teórica usa o engastamento perfeito de 1ª ordem para a carga no vão. Com a viga numa barra só o Reação reproduz essa hipótese; dividindo a viga num nó sob a carga, entra também a amplificação do engastamento pela compressão da viga e a rotação sobe 1,2%.

## Cascas: recursos para o edifício e exemplos 2-008 a 2-017 do SAP2000

Os enunciados dos exemplos de casca do SAP2000 que faltavam vieram de duas fontes públicas: o relatório de validação do SAP2000 v8.3.1 feito para a NRC dos Estados Unidos (ML063050178, com os dados de entrada dos exemplos 2-008, 2-009, 2-010 e 2-013) e as tabelas de resultados do manual de verificação da versão 14. O documento "Methodology" posto na pasta Manuais traz só o resumo de cada exemplo (o que testa e a referência independente), sem os dados.

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| SAP2000 2-008: placa em balanço 24 × 24 × 1 in, malha automática 12 × 12 | Períodos dos 5 primeiros modos | Harris e Crede, tabela 7.7: 0,01723; 0,00704; 0,00281; 0,00219; 0,00193 s | 0,01736; 0,00713; 0,00281; 0,00222; 0,00195 (até +1,4%; o SAP2000 10 × 10 fica de +1,3% a +5,0%) |
| SAP2000 2-009: placa 300 × 300 × 1 in sobre base elástica, 50 kip no centro | Flecha sob a carga | Timoshenko e Woinowsky-Krieger, eq. 185: 0,1782 in (k = 800 k/ft³) e 0,9205 in (k = 30) | 0,1750 (−1,8%) e 0,9167 (−0,4%); SAP2000: +2,5% e +0,9% (fina), +0,1% e +0,5% (espessa) |
| SAP2000 2-010: cilindro R = 60, t = 1, p = 1 ksi | Deslocamento radial, encurtamento e tensão circunferencial | Roark e Young, tabela 29, caso 1b: 0,12414 in; 0,12414 in; 60 ksi | 0,12387; 0,12387; 59,87 (−0,2%, igual ao SAP2000 com 24 × 48) |
| SAP2000 2-013: temperatura constante na espessura, malha irregular | Dilatação livre e tensão com contorno impedido | 0,000132 in; 0,000066 in; −733,33 psi | Exato |
| SAP2000 2-017: flambagem no plano de pilar-parede 100 × 12 × 1 in | Carga crítica | Euler, π²EI/4L² = 1030,4; com cortante 1021,0 | 1021,1 (−0,9% de Euler; 0,02% da solução com cortante) |
| Viga T: nervura 20 × 50 com eixo 0,31 m abaixo da laje de 12 cm | Flecha, N e M da nervura | Seção composta (Steiner): 2,380 mm; 181,1 kN; 22,31 kN·m | 2,398 mm (+0,8%); 180,4 kN; 22,5 kN·m |
| Mesma viga sem excentricidade | Flecha | Inércias somadas | Dentro de 1% |
| Tensões nas faces, faixa em balanço com tração | σ nas duas faces, no plano médio e τ do cortante | N/t ± 6M/t²; 1,5·Q/t | Dentro de 0,2% |
| Empuxo hidrostático em parede em balanço | Cortante e momento na base, flecha no topo | γH²/2, γH³/6, q0·H⁴/30EI mais cortante | Cortante exato; flecha +0,1% |
| Força concentrada dentro de um elemento, placa apoiada | Flecha em quatro nós; resultante e posição da carga | Série de Navier (Timoshenko, art. 29) | Dentro de 0,4%; equilíbrio exato |
| Carga em linha no lado do elemento | Flecha de balanço com carga de borda; resultante de carga linear | PL³/3EI mais cortante; (q1 + q2)·L/2 | Dentro de 0,5%; exato |
| Sapata rígida com carga fora do núcleo, base sem tração | Pressão máxima e levantamento | c = 3(L/2 − e), p = 2P/(b·c): 133,33 kN/m² e 4,444 mm | Exato (133,33 e 4,444) |
| Mesma sapata com base nos dois sentidos | Pressão máxima | P/A·(1 + 6e/L) | Dentro de 1% |
| Ortotropia a 30° dos eixos, quadriláteros com eixos trocados e triângulos | Módulo aparente e dilatação livre | 1/Ex = c⁴/E1 + (1/G12 − 2ν12/E1)s²c² + s⁴/E2; αx = α1c² + α2s² | Exato (10⁻⁸) |
| Faixa tracionada, análise modal com a rigidez de membrana | 1ª frequência com e sem tração | ω² = (π/L)²·[D(π/L)² + N]/(ρt): 17,976 e 90,450 rad/s | 17,990 e 90,452 |
| Malha automática: painéis vizinhos, abertura, divisão de barras | Nós compartilhados, contagem de elementos, ligações nas pontas | Contagem | Confere |
| Laje em L com abertura e parede em linha | Área da malha, vértices como nós, reação total | 30,3 m²; 5·A + 8·4 kN | Exato |
| Pavimento: laje 6 × 4, vigas excêntricas, quatro pilares | Reação total, reação por pilar (simetria), modal e P-Delta no mesmo modelo | Peso próprio mais sobrecarga; um quarto por pilar | Exato (10⁻⁹ e 10⁻⁶) |

### Grandes deslocamentos em casca

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| SAP2000 2-019 (o 1-029 em cascas): faixa em balanço dobrada em semicírculo, 16 quadriláteros | Deslocamentos da ponta e momento | 2L/π = 63,662; −100; π·EI/L = 303,69 (Roark e Young, art. 7.1) | 63,764 (o mesmo valor da barra e do SAP2000 com 16 elementos); −100,00; 303,69 |
| Idem, com 32 triângulos | Idem | Idem | 63,770; −99,99; 303,24 |
| SAP2000 2-018 (metade do 1-028 em cascas): painel inclinado levado 12 in para baixo | Reação vertical e esforço de membrana | Estática na posição deformada: 3497 kip | 3497,3 (exato) |
| Faixa em balanço com força na ponta, P·L²/EI = 4 (Sze, Liu e Lo, 2004) | Flecha e encurtamento da ponta | 6,698 e 3,286 (elástica de Mattiasson) | 6,6984 e 3,2862 |
| Mesma faixa com carga muito pequena | Flecha | Análise linear | Dentro de 10⁻⁵ |

Os enunciados originais do 2-018 e do 2-019 não foram localizados; os testes reproduzem os problemas equivalentes do grupo de barras (1-028 e 1-029) com cascas, com a mesma solução independente que o resumo do manual cita.

### SAP2000 2-014 (gradiente de temperatura em placa anular)

Dados e valores independentes obtidos do manual de verificação do LARSA 4D (problema L28, que reproduz o exemplo e lista também os resultados do SAP2000): raio interno 3 in, externo 30 in, espessura 1 in, borda externa engastada, 100 °F/in, E = 29000 ksi, ν = 0,3, α = 6,5·10⁻⁶/°F. Referência: Roark e Young, tabela 24, caso 8e.

| Grandeza | Roark | Reação 9 × 16 | Reação 27 × 48 | SAP2000 9 × 16 (fina / espessa) |
| --- | --- | --- | --- | --- |
| Flecha na borda interna (in) | 0,01931 | 0,01859 (−4%) | 0,01917 (−0,7%) | −1% / −8% |
| Rotação na borda interna (rad) | 0,00352 | 0,00320 (−9%) | 0,00347 (−1,4%) | −1% / −12% |
| Momento radial na borda externa (k·in/in) | 2,181 | 2,182 | 2,181 | 0% / 0% |
| Momento tangencial na borda interna (k·in/in) | 4,406 | 4,645 (+5%) | 4,613 (+5%) | −9% / +2% |

Com a malha de 9 × 16 o Reação dá exatamente os valores do elemento MITC4 do LARSA (0,01859; 0,00320; 2,182; 4,645). O momento tangencial é o valor do elemento no nó da borda do furo, onde o esforço varia com 1/r²; fica 5% acima mesmo com a malha fina.

Exemplos do grupo de cascas do SAP2000 que continuam sem reprodução: 2-011 (torre de resfriamento) e 2-016 (flambagem fora do plano), cujas fichas não trazem geometria, vínculos e carregamento suficientes. Os exemplos 2-012, 2-015 e 2-020 foram reproduzidos depois, com os dados das fichas reunidos pelo João em planilha (ver abaixo).

### SAP2000 2-012, 2-015 e 2-020 (dados da planilha do João)

Antes de usar, os dados da planilha foram conferidos pela solução fechada: com eles, a fórmula de Ugural dá −1,0692 in, −80,71 e −40,35 k·in/in no 2-015, e o 2-020 é a mesma viga do 1-009.

| Exemplo | Resultado | Independente | SAP2000 | Reação |
| --- | --- | --- | --- | --- |
| 2-012, placa anular fina (6 × 96) | Flecha na borda livre | −0,00521 in (Roark e Young) | −0,00522 | −0,005218 |
| 2-012, placa espessa | Idem, com cortante | −0,00534 in | −0,00534 | −0,005343 |
| 2-015, placa ortotrópica engastada, 8 × 16 | Flecha no centro | −1,069 in (Ugural) | −1,077 | −1,0690 |
| Idem | M11 e M22 em A; M11 e M22 em B | −80,71; −16,14; −16,14; −40,35 | −81,54; −16,20; −15,94; −39,70 (fina); −89,90; −16,11; −14,12; −43,28 (espessa) | −88,02; −18,73; −18,68; −42,35 |
| 2-015, 16 × 32 | Flecha; momentos | Idem | −1,070; −83,66; −16,35; −15,95; −41,66 | −1,0692; −82,45; −16,73; −16,82; −40,88 |
| 2-020, protensão em cascas no plano (4 × 10) | Flecha no meio do vão | 0,16564 in | 0,16485 (por cargas) | 0,16482 |
| Idem | S11 médio em cima e embaixo | 0,3681 e −1,1163 ksi | 0,3707 e −1,1297 | 0,3612 e −1,1227 |

Os momentos de borda do 2-015 são os da recuperação por trechos; na malha de 8 × 16 ficam 5% a 16% acima, na mesma faixa do SAP2000 com placa espessa, e caem para 1% a 4% com 16 × 32. No 2-020 o "S11 médio" é a média dos valores dos elementos no nó (`ShellAverageAtNode`), e a força do cabo é repartida entre os dois nós vizinhos de cada linha vertical da malha (`ShellTendon.Columns`).

## Não linearidade: comprimento de arco e interação N–M

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Treliça de von Mises por comprimento de arco (plano e espaço) | Curva completa com salto: carga máxima, mínima e ramo invertido | P(w) = 2·EA·(L − L0)/L0·(h + w)/L em todos os pontos | 10⁻⁷ em cada ponto; λ mínimo −0,9996 |
| Painel abatido em cascas por comprimento de arco | Idem, com E·b·t | Mesma solução fechada | 10⁻⁶ em cada ponto |
| Pórtico com rótulas de interação N–M linear | Carga de colapso, momento e normal nas quatro rótulas | Mp = M0/(1 + 2M0/(L·Ny)) = 90,909; H = 4Mp/h = 121,212; N = 45,455 | 121,2121 (10⁻⁶); todas as rótulas sobre o diagrama em todos os eventos |
| Mesmo pórtico sem interação | Carga de colapso | 4·M0/h | 10⁻⁶ |
| Pilar em balanço com carga inclinada, diagrama em dois trechos | Fator de carga do escoamento | 1,2·M0/(h + 1,2·M0·v/Ny) | 10⁻⁹ |
| Cargas móveis em várias faixas sobre longarina biapoiada | Momento máximo com duas faixas, com fatores de presença simultânea, com um só veículo e com faixa que alivia | P·L/4 e q·L²/8 combinados | Exato |

## Flambagem lateral com torção, arquivo de modelo e malha de contorno qualquer

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Viga I com momento uniforme e apoios de garfo | Momento crítico | (π/L)·√(E·Iz·G·J)·√(1 + π²·E·Cw/(G·J·L²)) (Timoshenko e Gere, cap. 6) | 106,902 contra 106,902 (10⁻⁵) |
| Mesma viga com contenção no meio do vão; com empenamento e rotação lateral impedidos nas pontas | Momento crítico | Mesma fórmula com L/2 | 10⁻⁵ e 10⁻⁴ |
| Seção retangular estreita, biapoiada, carga no meio | Coeficiente de P·L²/√(E·Iz·G·J) | 16,94 | 16,936 |
| Idem, carga distribuída | Coeficiente de q·L·L² | 28,3 | 28,315 |
| Balanço com carga na ponta | Coeficiente | 4,013 | 4,013 |
| Balanço com carga distribuída | Coeficiente | 12,85 | 12,854 |
| Carga 5 cm acima e abaixo do centro de cisalhamento | Carga crítica | 16,94·(1 − 1,74·a/L·√(E·Iz/G·J)), aproximação de Timoshenko e Gere | Dentro de 0,2% |
| Arquivo `.reacao`: modelo com barras, cascas, apoios inclinados e todos os tipos de carga | Gravar, reler e recalcular | Mesmos resultados; regravar dá o mesmo texto | 10⁻¹² |
| Malha de triângulos, placa circular engastada (polígono de 48 lados), 752 elementos | Flecha no centro, área e reação total | q·R⁴/(64·D) (Timoshenko e Woinowsky-Krieger, art. 16) | 9,579·10⁻⁴ contra 9,600·10⁻⁴ (−0,2%) |
| Malha de triângulos, trapézio com furo triangular | Área e vértices como nós | Área do painel | Exato |
| Protensão em laje: cabo parabólico numa faixa biapoiada | Contraflecha, compressão e momento no meio | 5·w·L⁴/384EI com w = 8·P·f/L²; P/A; P·f | 1,5442·10⁻² contra 1,5432·10⁻² |
| Idem com atrito | Força no fim do cabo | P·exp(−μ·α − k·L) | Dentro de 0,5% |
| Reação por metro em linha de apoio | Laje apoiada em dois lados, carga uniforme | q·L/2 em todos os nós | 10⁻⁶ |
| Espessura de flexão diferente da de membrana, faixa em balanço | Alongamento e flecha | P·L/(E·b·t); P·L³/(3·E·b·tf³/12) mais cortante | 10⁻⁶ e 0,5% |
| Grandes deslocamentos em casca com solução esparsa (26 × 4, mais de 600 incógnitas) | Faixa de Sze, Liu e Lo | 6,698 e 3,286 | 6,6995 e 3,2882 |

A análise harmônica passou a usar matriz esparsa complexa; os testes anteriores (ressonância, amortecimento, fase e quadratura) continuam passando sem mudança de tolerância.

## Combinações, fatores de rigidez, massa das cargas, cortes e restrições

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Viga biapoiada, combinações 1,4g + 1,4q e 1,0g + 1,4w | Momento, flecha e reação de cada combinação; envoltória com o nome da combinação | p·L²/8, 5·p·L⁴/384EI, p·L/2 | 10⁻¹² |
| Pórtico com 0,4·EI na viga e 0,8·EI nos pilares | Mesmos resultados do pórtico com as inércias já reduzidas; peso próprio sem mudança | Equivalência | 10⁻¹² |
| Casca em balanço com fator de flexão 0,5 e de membrana 0,25 | Flecha dobra; alongamento quadruplica | Proporção | 10⁻⁹ e 10⁻⁶ |
| Massa das cargas: pilar em balanço com P no topo (g + 0,25·q) | Massa e frequência | m = P/g; ω = √(3EI/mL³) | 10⁻⁹ |
| Massa das cargas: carga distribuída em viga | Massa total e do nó do meio | q·L/g | 10⁻¹² |
| Corte em pilar-parede de cascas (H, N excêntrica, vento e peso próprio) | Normal, cortantes e momentos no corte | Estática do trecho acima do corte | 10⁻⁹ |
| Corpo rígido: balanço carregado por um nó num braço rígido | Flecha, rotação, reações | P·L³/3EI + P·a·L²/2EI; P·L²/2EI + P·a·L/EI | 10⁻¹⁰ |
| Igualdade só da flecha entre duas pontas de balanço | Divisão da carga pelas rigidezes; rotações independentes | P/(ka + kb) | 10⁻¹⁰ |
| Igualdade da flecha e da rotação | Viga biengastada contínua | P·L³/192EI | 10⁻¹⁰ |

## Ligações não lineares, estática e histórico no tempo não linear

Os Exemplos 19 e 20 do manual antigo do SAP2000 (choque entre dois pórticos e isolamento de base com pêndulo de atrito) são "sample only": o manual não traz valores para comparação e a geometria está só nas figuras. Não foram reproduzidos; os mesmos recursos foram validados por solução fechada.

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Folga: balanço com batente elástico | Flecha e força no batente em 8 passos de carga | P/k_b até fechar; depois g + (P − k_b·g)/(k_b + k_s) | 10⁻⁹ |
| Gancho: tirante com folga | Resultado espelhado | Idem | 10⁻⁹ |
| Curvas p-y: estaca curta rígida, resistência última uniforme | Carga de ruptura e ponto de giro | Hu = pu·L·(√2 − 1); giro a L/√2 (Broms, 1964) | Converge a 0,97·Hu com giro entre 5,6 e 5,8 m (teoria 5,66); acusa mecanismo a 1,03·Hu |
| Estacas em grupo: par igual e três em linha sob bloco rígido (`PileGroupTests`) | Recalque e carga de cada estaca | w = N·(1 + α)/k; N_ponta/N_centro = (1 − α₁)/(1 + α₂ − 2·α₁), da interação de Randolph e Wroth (1979) | Exato no par; 10⁻⁴ nas três estacas |
| Amortecedor viscoso linear, resposta ao degrau | Deslocamento em cinco instantes | Solução do oscilador amortecido (Chopra, cap. 4) | 0,2% |
| Oscilador elastoplástico sob degrau | Deslocamento máximo e mínimo seguinte | u_m = Ry·u_y/(2(Ry − F)) (balanço de energia; Biggs) | 4,00000·10⁻² contra 4,00000·10⁻² |
| Choque contra batente com folga | Deslocamento máximo e força no batente | Balanço de energia, equação do 2º grau | 6,00000·10⁻⁴ contra 6,00000·10⁻⁴ |
| Isolador de pêndulo com atrito, empurrado devagar | Deslocamento | d = (H − μW)·R/W | 0,1% |
| Isolador sem atrito | Período e amplitude | T = 2π√(R/g); pico 2·F·R/W | 0,5% e 0,1% |

## Elementos sólidos

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Teste da malha (cubo com nó interno fora do lugar), hexaedro, tetraedro de 10 e de 4 nós | Deslocamentos internos e tensões constantes | Exato | Exato (10⁻⁹) |
| Viga reta de MacNeal e Harder, 6 hexaedros com modos incompatíveis | Alongamento, flecha no plano e fora do plano | 3,0·10⁻⁵; 0,1081; 0,4321 | 2,963·10⁻⁵; 0,1057 (−2,2%); 0,4204 (−2,7%) — o artigo dá 0,981 para o HEXA(8) |
| Mesma viga, tetraedros de 10 nós (12 células) | Idem | Idem | 2,990·10⁻⁵; 0,1062 (−1,8%); 0,4229 (−2,1%) |
| Pilar de sólidos com peso próprio e pressão no topo | Reação, encurtamento, tensão vertical, von Mises e principal | p·H/E + γH²/2E; p + γ(H − z) | 10⁻⁹; 10⁻⁴; 10⁻⁶ |
| Vibração axial de barra de sólidos (massa concentrada) | 1ª frequência e massa total | (π/2H)·√(E/ρ) | 0,2% |
| Bloco de sólidos com pilar de barra ligado por corpo rígido | Reações e momento de tombamento | Estática | 10⁻⁶ |

## Solver iterativo, cabo com catenária, fluência e superfícies de influência

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Gradientes conjugados precondicionados: bloco de sólidos 14 × 14 × 14 e pavimento de cascas | Deslocamentos, tensões e reações | Fatoração direta | 10⁻⁷ (88 iterações para 19 575 incógnitas) |
| Cabo com catenária, apoios no mesmo nível, peso próprio | Componente horizontal, reação vertical e tração máxima | h = H·L0/EA + (2H/w)·asenh(w·L0/2H) (Irvine, 1981), por bissecção | 45,85680 contra 45,85680 (10⁻⁹) |
| Cabo com apoios desnivelados | Soma das reações e apoio mais carregado | Estática | 10⁻¹⁰ |
| Dois cabos leves com carga no nó do meio | Flecha e tração | f = √(L0² − L²/4); T = P·L0/2f | 3,2044 contra 3,2016; 82,11 contra 81,99 (peso e alongamento do cabo) |
| Fluência, estrutura homogênea (φ = 2,5) | Deslocamentos × (1 + φ); esforços e reações sem mudança | Módulo efetivo ajustado pela idade | 10⁻⁹ |
| Retração em barra biengastada | Esforço normal | E·A·ε_cs/(1 + χ·φ) | 10⁻⁹ |
| Pilar misto concreto–aço com fluência e retração | Encurtamento e migração da carga | Δu = k_c'(φ·u0 + ε_cs·L)/(k_s + k_c') | 10⁻⁹ (aço de 500 para 1365; concreto de 1500 para 635) |
| Superfície de influência em tabuleiro de cascas biapoiado | Ordenada em cinco pontos, veículo de quatro rodas e multidão | Linha de influência da viga; 2P·L/4 + 2P·(L/2 − 3)/2 + q·b·L²/8 | 10⁻⁶ |

## Seções de fibras e plasticidade distribuída

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Seção retangular elastoplástica, 400 fibras | Momento × curvatura em cinco pontos | M/My = 1,5·[1 − (κy/κ)²/3] | 2·10⁻⁵ |
| Idem com esforço normal de 0,4·Ny | Momento plástico reduzido | Mp·[1 − (N/Ny)²] | 0,1% |
| Seção de concreto armado 20 × 50, parábola-retângulo | Momento último | Bloco parábola-retângulo: 0,8095·σ·b·x a 0,416·x | 136,04 contra 136,04 kN·m |
| Pórtico com fibras elásticas | Deslocamentos e reações | Análise linear | 10⁻⁵ |
| Balanço com força na ponta, controle de deslocamento | Carga de colapso | Mp/L = 187,5 | 188,15 (+0,35%, 96 elementos) |
| Viga biengastada com carga uniforme | Carga de colapso | 16·Mp/L² = 250,0 | dentro de 1% (96 elementos por metade) |

O elemento de fibras é formulado em deslocamentos: a carga de colapso converge por cima com o refinamento (1,4% com elementos de L/48; 0,35% com L/96).

## Não linearidade do material em cascas (seção em camadas)

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Camadas elásticas iguais ao material do elemento, malha fora de esquadro | Deslocamentos e esforços | Análise linear | 2·10⁻⁵ |
| Faixa de aço em flexão cilíndrica, von Mises | Momento de colapso e carga | (2/√3)·fy·t²/4 = 28,868 | 28,849 no elemento do engaste; carga +1,2% (40 elementos) |
| Placa quadrada de aço apoiada, pressão uniforme, von Mises | Carga de colapso q·a²/Mp | Entre 24,86 e 26,54 (Hodge e Belytschko, 1968); 25,02 em análises limite refinadas | 25,08 |
| Laje de concreto armado fissurada (estádio II), momento constante | Rotação da ponta e momento | κ = M/(Ec·I_II), x de b·x²/2 = n·As·(d − x) | 1,8622·10⁻² contra 1,8622·10⁻² |

### Grandes deslocamentos no espaço

| Teste | Referência | Reação |
| --- | --- | --- |
| Pilar do Exemplo 1-029 no modelo espacial, giro de π em torno de Y e de X, 16 barras | Ux = 63,764 in (SAP2000, modelo plano); M = π·EI/L | 63,764 in; momento exato nos dois eixos |
| Viga curva de 45° com carga fora do plano (Bathe e Bolourchi, 1979), ponta com P = 300 e 600 | (22,33; 58,84; 40,08) e (15,79; 47,23; 53,37), Simo e Vu-Quoc; (22,16; 58,53; 40,53) e (15,61; 46,84; 53,71), Crisfield | (22,13; 58,56; 40,50) e (15,57; 46,89; 53,68) |

## Casos da AFNOR de membranas, placas, cascas, sólidos e dinâmica

Fonte dos valores: *Autodesk Robot Structural Analysis Verification Manual — Comparison with AFNOR benchmarks* (2025), enviado pelo João. O manual traz só a figura do modelo e os resultados. Os dados de cada caso são os do guia da AFNOR e foram aceitos só quando a solução fechada com eles reproduz o valor de referência (a conta está no comentário de cada teste). Testes em `AfnorPlateShellSolidTests.cs`.

| Caso | O que confere | AFNOR | Robot | Reação |
| --- | --- | --- | --- | --- |
| SSLP01, chapa em balanço 4 × 16 | Flecha (mm); tensão no engaste (MPa) | 0,3573; −80,0 | 0,3582; −79,56 | 0,3591; −80,57 |
| SSLP02, chapa com furo, um quarto | σθθ na borda do furo (MPa) | 7,50 e −2,50 (placa infinita) | 7,40 e −2,49 | 8,42 e −3,22 na chapa de 100 mm; 7,57 e −2,54 com a chapa 4 vezes maior |
| SSLS02, placa quadrada apoiada, peso próprio | Flecha (mm) | −0,1648 | −0,1647 | −0,1645 |
| SSLS03, placa circular engastada | Flecha (mm) | −6,500 | −6,477 | −6,494 |
| SSLS06, cilindro com pressão interna | δR; δL (m); σθ (kPa) | 2,380·10⁻⁶; −2,860·10⁻⁶; 500,0 | 2,371·10⁻⁶; −2,964·10⁻⁶; 498,1 | 2,376·10⁻⁶; −2,851·10⁻⁶; 498,9 |
| SSLS07, cilindro com carga axial | δR; δL; σz | −7,140·10⁻⁷; 9,520·10⁻⁶; 500,0 | −7,152·10⁻⁷; 9,626·10⁻⁶; 500,6 | −7,148·10⁻⁷; 9,531·10⁻⁶; 500,4 |
| SSLS08, cilindro com pressão hidrostática | δR; δL; σθ | 2,380·10⁻⁶; −2,860·10⁻⁶; 500,0 | 2,371·10⁻⁶; −2,964·10⁻⁶; 498,1 | 2,376·10⁻⁶; −2,851·10⁻⁶; 498,9 |
| SSLS09, cilindro com peso próprio | δR; δL; σz na base | 2,245·10⁻⁷; −3,0·10⁻⁶; 314,2 | 2,243·10⁻⁷; −3,019·10⁻⁶; 312,5 | 2,243·10⁻⁷; −2,990·10⁻⁶; 304,2 |
| SSLS24, placa retangular apoiada, b/a = 1 | Flecha; Mxx; Myy | 44,30; 4,79; 4,79 | 44,35; 4,82; 4,82 | 44,30; 4,775; 4,775 |
| Idem, b/a = 2 | Idem | 110,06; 10,17; 4,64 | 110,16; 10,20; 4,63 | 110,22; 10,146; 4,613 |
| Idem, b/a = 5 | Idem | 141,60; 12,46; 3,75 | 140,53; 12,46; 3,77 | 140,77; 12,415; 3,759 |
| SSLV07, prisma pendurado, peso próprio | Uz da ponta (m); σzz a meia altura (MPa); contração | −1,72·10⁻⁶; 0,1145; 0,17·10⁻⁶ | −1,72·10⁻⁶; 0,1147; 0,17·10⁻⁶ | −1,730·10⁻⁶; 0,1146; 0,167·10⁻⁶ |
| SDLL05, viga biapoiada, sem e com compressão | Frequências (Hz) | 28,702; 114,807; 22,434; 109,080 | 28,694; 114,701; 22,428; 108,981 | 28,702; 114,809; 22,434; 109,082 |
| SDLL09, balanço que afina nas duas dimensões, β = 4 | Cinco frequências (Hz) | 54,18; 171,94; 384,40; 697,24; 1112,28 | 54,19; 171,69; 383,05; 692,02; 1099,65 | 54,15; 171,81; 384,13; 696,68; 1111,27 |
| SDLL09, β = 5 | Cinco frequências (Hz) | 56,55; 175,79; 389,01; 702,36; 1117,63 | 56,56; 175,57; 387,74; 697,21; 1105,51 | 56,51; 175,63; 388,63; 701,55; 1116,35 |
| SDLL12, anel engastado em dois pontos | Sete frequências (Hz) | 235,3; 575,3; 1105,7; 1405,6; 1751,1; 2557,0; 2801,5 | 235,9; 577,1; 1109,3; 1410,0; 1755,5; 2558,5; 2765,5 | 235,3; 575,0; 1104,8; 1404,7; 1747,2; 2551,1; 2753,2 |
| SDLL14, tubo em cotovelo, L = 0 | Quatro frequências (Hz) | 44,23; 119; 125; 227 | 44,18; 119,68; 126,06; 226,49 | 44,18; 119,69; 126,08; 226,56 |
| SDLL14, L = 0,6 m | Quatro frequências (Hz) | 33,4; 94; 100; 180 | 33,24; 94,23; 98,96; 183,37 | 33,24; 94,23; 98,97; 183,36 |
| SDLL14, L = 2 m | Quatro frequências (Hz) | 17,9; 24,8; 25,3; 27 | 17,66; 24,43; 24,95; 26,72 | 17,66; 24,43; 24,95; 26,73 |
| SDLS01, placa quadrada em balanço | Seis frequências (Hz) | 8,7266; 21,3042; 53,5542; 68,2984; 77,7448; 136,0471 | 8,6655; 21,2450; 53,6890; 68,5652; 77,9989; 137,1204 | 8,68; 21,29; 53,67; 68,39; 77,97; 136,71 |
| SDLS03, placa retangular apoiada | Seis frequências (Hz) | 35,63; 68,51; 109,62; 123,32; 142,51; 197,32 | 35,72; 68,84; 110,85; 124,63; 143,99; 199,84 | 35,71; 68,79; 110,81; 124,53; 143,82; 199,44 |

No SSLP02 o valor do guia é o da placa infinita (Kirsch). Na chapa do caso, com furo de 20% da largura, o pico real é maior, e a malha fina mostra isso; com a chapa quatro vezes maior o Reação chega a 0,9% de Kirsch. A média dos elementos no nó e a recuperação por trechos dão o mesmo pico (8,421 e 8,415): junto a furos o que decide é a malha.

Casos do manual que ficaram de fora porque o dado não pôde ser conferido pela solução fechada: SSLS01, 04, 05, 10, 11, 16, 17, 20 a 23, 26 e 27, SSLV01 e 02, SDLL03, 06 a 08, 10, 11, 13 e 15, SDLX01 e 02, SDLS02, 04 a 06, HSLL01 e HSLS01. Em SDLL09, 12 e 14 as medidas não estão no manual; foram aceitas porque todas as frequências do caso conferem ao mesmo tempo. Os outros entram quando o enunciado original da AFNOR estiver no acervo.

## Exemplos de outros programas

| Fonte | Problema | Referência | Reação |
| --- | --- | --- | --- |
| Manual de exemplos do ETABS (exemplo do SP 22, 15 pavimentos, pórtico de cisalhamento) | Três períodos e massas participantes | 1,042; 0,348; 0,210 s e 83,67%; 9,15%; 3,18% (cálculo manual); ETABS com o pórtico completo: 83,64%; 9,16%; 3,20% | 1,0410; 0,3483; 0,2105 s e 83,65%; 9,16%; 3,20% |
| Documentação da API do RFEM 6, exemplo "Column Buckling" (HEB 300 de 10 m, mola de giro de 5000 kN·m/rad na base) | Cargas críticas nos dois eixos | O exemplo não publica resultado; solução fechada tan(kL) = kL/(1 + (kL)²·EI/(c·L)): 2461,7 e 6087,6 kN | 2461,7 e 6087,6 kN |
| OpenSees, exemplo de verificação PortalFrame2d | Pórtico de 7 andares: períodos e estática | É o Exemplo 1 do manual antigo do SAP2000, já validado em `DynamicsTests` (1,2732 s; 1,45076 in; 2324,68 kip·in); o OpenSees e o SeismoStruct publicam os mesmos valores | Igual |

Os demais exemplos da página da API do RFEM são roteiros de modelagem sem valor de referência publicado, e a página de verificação do OpenSees indicada não lista os casos (os testes ficam no repositório de código do programa). Do manual do ETABS, os exemplos de 5 e de 4 pavimentos dependem do espectro e das regras da norma indiana IS 1893 e têm os resultados só em figuras.

## Ataque às limitações (ADR 0012)

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Combinação 1,4g + 1,4q + 1,4w como caso único | Igual à superposição na análise linear, com peso próprio majorado; em 2ª ordem, flecha do pilar em balanço | u = H·L³/(3EI)·3(tan kL − kL)/(kL)³ (Timoshenko e Gere, viga-coluna) | 10⁻¹² e 2·10⁻⁴ |
| Cabo de protensão reto com excentricidade nos dois eixos, em balanço | N, My, Mz e deslocamentos da ponta; dois cabos simétricos | N = −P; M = P·e; P·e·L²/(2EI) (carga equivalente; Lin e Burns) | 10⁻⁹ |
| Cabo parabólico com atrito por duas barras | Forças por trecho, momentos e contraflecha | Mesmo cabo numa barra só; 5wL⁴/(384EI) | Idêntico; 2·10⁻⁴ |
| Corrente com peso próprio em grandes deslocamentos (48 barras, a partir de uma parábola) | Flecha e tração horizontal | Catenária: 2c·senh(h/2c) = S; f = c(cosh(h/2c) − 1); H = w·c (Irvine) | 0,2% |
| Treliça de duas barras aquecida; barra biengastada aquecida | Subida do topo sem esforço; normal | √(L0²(1 + αΔT)² − a²); −E·A·α·ΔT | 10⁻⁸ e 10⁻⁹ |
| Barra com a ponta em apoio inclinado, grande deslizamento | Deslocamento, normal e reação normal | Equilíbrio na posição deformada (fechada) | 10⁻⁸ |
| Braço rígido com mola de giro (corpo rígido no plano; diafragma no espaço) | Giro e posição da ponta | k·θ = P·r·cos θ | 10⁻⁸ |
| Comprimento de arco com carga uniforme na barra | Ponto da curva carga–deslocamento | Análise por passos com a mesma carga | 10⁻⁶ |
| Flambagem lateral de viga-coluna | Pz, Pφ e interação com o momento | M² = r0²·(Pz − P)·(Pφ − P) (Timoshenko e Gere) | Exato |
| Flambagem lateral de seção monossimétrica, momento uniforme | Momento crítico | Fórmula com βx (Timoshenko e Gere; Trahair) | Exato |
| Viga sobre base que só reage para baixo: vibração | 1ª frequência com a viga apertada e levantada | ω² = (π⁴EI/L⁴ + k)/(ρA) e sem k (Hetényi) | 2·10⁻⁴ |
| Idem: flambagem | Carga crítica nos dois estados | π²EI/L²·(m² + kL⁴/(m²π⁴EI)) e Euler (Timoshenko e Gere, art. 2.10) | 10⁻³ |
| Idem: 2ª ordem | Flecha | Modelo com base nos dois sentidos e modelo sem base | 10⁻⁹ |
| Bloco de sólidos aquecido, livre e com a dilatação impedida (três tipos de elemento) | Deslocamentos e tensões | α·ΔT·L; σ = −E·α·ΔT/(1 − 2ν) (Timoshenko e Goodier) | 10⁻⁹ |
| Tensão nos nós de sólidos, balanço com força na ponta | σx na fibra extrema | P·(L − x)·(h/2)/I | Hexaedros: 3750,0 contra 3750,0; tetraedros de 10 nós: +0,4% |
| Pilar em balanço de 20 hexaedros: flambagem e 2ª ordem | Carga crítica e amplificação da flecha | π²EI/(4L²) = 411,23; 3(tan kL − kL)/(kL)³ = 1,6576 (Timoshenko e Gere) | 411,02 (−0,05%); 1,6578 |
| Braço rígido com mola de giro por comprimento de arco | Equilíbrio em cada ponto da curva | λ·P·r·cos θ = k·θ | 10⁻⁷ |
| Placa apoiada sob flexão no próprio plano, a/b = 2/3 (12 × 18) | Coeficiente de flambagem | k = 23,9 (Timoshenko e Gere, tabela 9-6) | 24,19 (+1,2%), com o esforço de membrana interpolado entre os nós |
| Grandes deslocamentos com ligação semirrígida, rótula e gradiente de temperatura, ações pequenas (plano e espaço) | Deslocamentos, giros e reação | Análise linear | 10⁻⁵ (plano); 10⁻⁴ (espaço) |
| Barra quase rígida com ligação semirrígida no engaste, força de direção fixa | Posição da ponta | c·θ = P·L·cos θ | 10⁻⁶ |
| Viga sobre base elástica em grandes deslocamentos (48 barras) | Flecha com carga pequena; base de um só lado | Análise linear; viga sem base e com base nos dois sentidos | 2·10⁻³; 10⁻⁹ |
| Nó entre dois tirantes só de tração | Deslocamento e esforços | F·L/(E·A), com o tirante frouxo sem esforço | 10⁻⁸ |
| Comprimento de arco com temperatura (treliça aquecida) | Altura do topo em cada ponto | √(L0²·(1 + α·λ·ΔT)² − a²) | 10⁻⁷ |
| Comprimento de arco com deslocamento imposto (balanço) | Ponto da curva | Análise por passos com o mesmo deslocamento | 10⁻⁶ |
| Massa entre tirantes só de tração, com caso de rigidez | Frequência, resposta harmônica e espectral | ω² = E·A/(L·m); F/(k − Ω²·m); Sa/ω² | 10⁻⁹ |
| Pilar de sólidos comprimido com metade da carga crítica | Queda da 1ª frequência | Pilar de barras: 0,7209; √(1 − P/P_cr) = 0,7071 | 0,7205 |
| Placa sob flexão no plano com 98% da carga crítica | 1ª frequência | Vai a zero na carga crítica da própria malha | 34,86 → 6,30 Hz |
| Solver iterativo em bloco apoiado só na vertical | Acusa mecanismo em Ux ou Uy | Solver direto | Acusa |
| Cabo vertical com peso próprio e carga na ponta | Alongamento, reação e desvio lateral | P·L/EA + w·L²/(2EA); (H/w)·ln(1 + w·L/P) (Irvine) | 10⁻⁹; 10⁻⁶; 1% com o cabo já fora do prumo (catenária geral) |
| Oscilador elastoplástico já carregado por W recebe F de repente | Deslocamento inicial e máximo | (W + F)(u_m − u0) = (Ry² − W²)/(2k) + Ry(u_m − u_y) (balanço de energia; Biggs) | 10⁻⁹ e 0,2% |

## Fibras com descarga e no espaço; rótula de fibras; fluência em etapas (ADR 0012, decisões 19 a 21)

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Aço bilinear com encruamento cinemático, ciclo de deformações | Tensões na descarga e na inversão | Retorno elástico com E; escoa de novo 2·fy abaixo (Simo e Hughes) | 10⁻¹⁰ |
| Concreto parábola-retângulo, descarga e recarga | Tensões e deformação residual | Reta de módulo inicial até a envoltória | 10⁻¹² |
| Seção retangular plastificada em flexão oblíqua (120 × 120 fibras) | Os dois momentos | m1 + (3/4)·m2² = 1 | 0,9999 a 1,0000 |
| Balanço elastoplástico, ciclo +0,12 / −0,12 | Carga no pico, descarga e inversão | Mp/L = 187,5; ΔP = (3EI/L³)·Δδ; −Mp/L | 188,79; 10⁻⁴; −188,79 |
| Pilar em balanço no espaço, força oblíqua (32 elementos, 40 × 40 fibras) | Carga de colapso | Superfície de interação: 142,08 | 143,53 (+1,0%) |
| Rótula de fibras com N = 0,4·Ny (trecho de 0,1·L) | Fator de carga no colapso | M = Mp·(1 − n²) → 1 | 1,006 |
| Rótula de fibras com encruamento de 5% | Inclinação final da curva carga–flecha | 1/f com r·E·I no trecho da rótula: 813,14 | 813,12 |
| Pilar misto carregado em duas idades, com retração | Deslocamento e esforços nos quatro instantes | Solução fechada do método passo a passo | 10⁻⁹ |
| Viga biapoiada que passa a engastada em t1 | Momento de engastamento no fim | q·L²/12·[φ(t, t0) − φ(t1, t0)]/[1 + χ·φ(t, t1)] = 89,381 (Ghali, Favre e Elbadry) | 89,381 |
| Barra biengastada com encurtamento imposto | Relaxação num intervalo; convergência com passos | N0·[1 − φ/(1 + χφ)]; 16 e 48 passos | 10⁻⁹; 2% entre si |
| Barra de concreto retirada depois de fluir | Esforço e deslocamento da barra que fica | Estática | 10⁻⁹ |

## Sólidos em grandes deslocamentos, pressão seguidora, isolador biaxial e degradação (ADR 0012, decisões 22 a 25)

| Teste | O que confere | Referência | Reação |
| --- | --- | --- | --- |
| Barra de sólidos esticada 30% (três tipos de elemento) | Força e tensão de Cauchy | P = A0·λ·E·(λ² − 1)/2 (Bathe, cap. 6) | 10⁻⁹ |
| Balanço de tetraedros de 10 nós, P·L²/(E·I) = 2 | w/L e u/L | 0,4935 e 0,1606 (Mattiasson, 1981) | 0,4944 e 0,1612 |
| Mesmo balanço com 20 hexaedros (modos incompatíveis) | w/L e u/L | 0,49346 e 0,16064, recalculados no teste pela equação da elástica | 0,4942 e 0,1611 |
| Anel fino de hexaedros com pressão interna na face, seguidora | λ = r/R | √(1 + 2·p·R/(E·t)) = 1,18322 | 1,18373 |
| Mesmo anel com pressão de direção fixa | λ | λ·(λ² − 1)/2 = p·R/(E·t): 1,15970 | 1,16010 |
| Degradação em ciclo (carga, descarga, recarga, inversão) | Deslocamentos e força da mola nos quatro pontos | Soluções por bissecção | 10⁻⁶ |
| Degradação de rigidez | Inclinação da descarga | K + k(p) = 4427,7 (K + k0 = 5000) | 4427,7 |
| Isolador com atrito dependente da velocidade | Deslocamento em 0,5 s; deslizamento lento | Runge-Kutta: 0,22703; (H − μ_lento·W)·R/W | 0,22713; 10⁻³ |
| Anel com pressão interna seguidora, p·R/(E·t) = 0,2 | Raio deformado | R/(1 − p·R/(E·t)) = 2,5000 | 2,49967 |
| Mesmo anel com pressão de direção fixa | Raio deformado | R·(1 + p·R/(E·t)) = 2,4000 | 2,39979 |
| Isolador de pêndulo, força horizontal a 30° | Deslizamento nas duas direções | d = (H − μ·W)·R/W na direção da força | 10⁻³ |
| Pórtico rígido sobre dois isoladores, com tombamento | Normais e força horizontal de cada isolador | W/2 ∓ H·h/b = 335 e 665; N·(d/R + μ) | 335,00 e 665,00; 36,85 e 73,15 |
| Isolador sem atrito, a partir do equilíbrio sob o peso | Período e pico | 2π·√(R/g); 2·F·R/W | 0,5% e 0,1% |
| Mola com degradação em paralelo com barra | Deslocamento e força da mola | K·u + Fy(p) = F com Fy(p) = Fy0·[ρ + (1 − ρ)·e^(−p/δ)] | 8,36812·10⁻² contra 8,36812·10⁻²; 66,319 contra 66,319 |

## Plasticidade em sólidos, etapas com grandes deslocamentos e resíduos (ADR 0012, decisões 30 a 35)

| Caso | Fonte | Conferido |
|---|---|---|
| Tração uniaxial elastoplástica com encruamento, carga e descarga (hexaedro, tetraedros de 4 e de 10 nós) | Simo e Hughes (1998), cap. 3; Hill (1950), cap. 2; solução fechada | Deformações axial e lateral e deformação residual, 10⁻⁷ |
| Flexão pura elastoplástica, M = 1,35·My | Hibbeler, Resistência dos Materiais, 7ª ed., seção 6.10 | Flecha 1,128·10⁻² contra 1,141·10⁻² (1,2%) |
| Pilar de fibras com compressão e força lateral | Timoshenko e Gere, Theory of Elastic Stability, cap. 1 | Amplificação 3·(tan kL − kL)/(kL)³ |
| Viga curta de fibras com área de cisalhamento | Análise linear com viga de Timoshenko | Mesma flecha |
| Seção variável e liberação de cortante em grandes deslocamentos | Análise linear (ações pequenas); corpo rígido com mola de giro, c·θ = P·L·cos θ | Mesmos deslocamentos; barra sem esforço no giro de corpo rígido |
| Fluência de chapa (cascas) e de bloco (sólidos) em paralelo com aço | Solução fechada do módulo efetivo ajustado pela idade (Ghali, Favre e Elbadry, cap. 4) | Δu = k_c'·φ·u0/(k_s + k_c') |
| Tirantes em linha, o segundo entrando com deformação de 10% | Estática na posição deformada (solução fechada) | Deslocamentos e esforços das três etapas, 10⁻⁹ |
| SAP2000 1-027 com cargas divididas por mil, em grandes deslocamentos | Manual de verificação do SAP2000, Exemplo 1-027 | Igual à análise linear em etapas, 10⁻⁴ |
| Viga que entra num pilar já fletido (giro de 0,59 rad), plano e espaço | Consistência: entrada sem esforço; saída devolve o pilar isolado com a carga total | 10⁻⁸ e 10⁻⁶ |

## Fibras e plasticidade com grandes deslocamentos; etapas completas; Drucker–Prager (ADR 0012, decisões 36 a 40)

| Caso | Fonte | Conferido |
|---|---|---|
| Fibras com deslocamentos pequenos, seção assimétrica escoada, plano e espaço (flexão oblíqua), carga nos dois sentidos | Análise de fibras de pequenos deslocamentos, mesma malha | Flechas a menos de 0,2% |
| Flexão pura elastoplástica com grandes rotações (giro de 0,91 rad) e descarga, em etapas, plano e espaço | Hibbeler, Resistência dos Materiais, 7ª ed., seção 6.10 (κ = κy/√(3 − 2M/My)); arco de círculo; descarga elástica | Giro a 2·10⁻⁴; posição da ponta a 10⁻³; giro residual 0,23786 contra 0,23787 |
| Pilar elastoplástico com compressão e força lateral além da carga máxima (comprimento de arco) | Equilíbrio na posição deformada com a rótula da base, M = Mp·(1 − n²) | Ramo descendente a menos de 3%; 38 passos |
| Dois blocos de sólidos em série, o segundo entrando na forma deformada e o primeiro saindo (três elementos) | Bathe (1996), cap. 6: N(λ) = A0·λ·E·(λ² − 1)/2; estática | Deslocamentos, reações e tensões das quatro etapas, 10⁻⁷ |
| Duas chapas de cascas em série, a segunda entrando deslocada e a primeira saindo | Estática (k = E·t·b/L) | Deslocamentos e reações, 10⁻⁷ |
| Alongamento imposto, temperatura e recalque em etapas sucessivas | Solução fechada dos dois tirantes | 10⁻⁸ |
| Pressão seguidora aplicada numa etapa | Análise por passos de carga | Mesma posição da ponta, 10⁻⁶ |
| Drucker–Prager: resistências uniaxiais | Definição do critério | 99% de ft e de fc elástico; 101% sem equilíbrio |
| Drucker–Prager: tração com as laterais impedidas, ψ = 1 e ψ = 0,8 (três elementos) | Solução fechada do estado axissimétrico (Chen, 1982; de Souza Neto, Perić e Owen, 2008) | Deformação e tensão lateral, 10⁻⁶ |
| Barra de sólidos tracionada com encruamento e alongamento de 5%, em grandes deslocamentos | Bathe (1996), cap. 6: P = A0·λ·S, com S e E elastoplásticos | Alongamento, contração lateral e tensão de Cauchy, 10⁻⁶ |
| Flexão elastoplástica de sólidos pela análise de grandes deslocamentos | Análise elastoplástica de pequenos deslocamentos | 1,1261·10⁻² contra 1,1280·10⁻² |

## Cascas em camadas completas e pontos abertos dos itens 9, 18 e 20 (ADR 0012, decisões 41 a 49)

| Caso | Fonte | Conferido |
|---|---|---|
| Flexão elastoplástica de faixa com descarga e recarga contrária (camadas de lei uniaxial) | Hibbeler, Resistência dos Materiais, 7ª ed., seção 6.10; descarga elástica | Giro 0,228217 contra 0,228218; residual 5,9466·10⁻² contra 5,9468·10⁻² |
| Chapa de aço (von Mises, ν = 0,3) em ciclo de tração e compressão | Solução fechada do estado uniaxial | σ/fy = 1; 0,5; −1 e deformação lateral, 10⁻⁶ |
| Faixa de aço em triângulos até o colapso e descarga | Chakrabarty, Theory of Plasticity: (2/√3)·Mp em flexão cilíndrica | 5,845 contra 5,774 (malha de curvatura constante); rigidez de descarga a 0,1% |
| Laje em camadas com viga de bordo, tirante e nós presos entre si | Análise linear (camadas elásticas); rigidez do tirante depois da plastificação | 2·10⁻⁵; inclinação 800,07 contra 800 |
| Tirante de concreto armado com amolecimento à tração, com duas descargas | N(ε) = as·Es·ε + t·σc(ε), solução fechada | Deformações nos quatro pontos, 10⁻⁶ |
| Cortante transversal limitado numa faixa em balanço, dúctil e frágil | P = v_R·b e P = 0,4·v_R·b | 60,000 e 24,000 |
| Drucker–Prager com encruamento e com amolecimento, tração confinada | Solução fechada do estado axissimétrico (duas equações lineares) | Deformação e tensão lateral, 10⁻⁶ |
| Barra de sólidos plástica em série com mola elastoplástica | Solução fechada da cadeia | Alongamento da barra e deformação da mola, 10⁻⁷ |
| Sólido plástico que escoa dentro das etapas, com outro bloco entrando e o primeiro saindo | Bathe (1996), cap. 6: N = A0·λ·S com S elastoplástico | Deslocamentos das quatro etapas, 10⁻⁶ |
| Balanço elastoplástico como uma barra só, dividida pela análise em oito | Modelo com oito barras | 10⁻⁸ |
| Fluência e retração em etapas com grandes deslocamentos, pilar misto em duas idades | Ghali, Favre e Elbadry, caps. 4 e 5: solução fechada do método | 10⁻⁸ |
| Fluência na treliça abatida, com mudança de geometria | Equilíbrio na posição deformada com o módulo efetivo | Flecha −0,036317 contra −0,036317 (a elástica vezes 1 + φ daria −0,0327) |
| Fluência na flexão de um balanço, plano e espaço | Estrutura isostática: flecha (1 + φ) vezes a elástica | 10⁻⁴ |

## Rodada dos práticos e dos médios 7, 8 e 13 (ADR 0012, decisões 50 a 59)

| Caso | Fonte | Conferido |
|---|---|---|
| Tirante de concreto com elemento mais fraco, malhas de 4 e 10 elementos | Bažant e Oh (1983): σ = (u − 2Gf/ft)/(L/E − 2Gf/ft²) | Igual nas duas malhas, 10⁻⁵ |
| Cubo de Drucker–Prager com energia de fratura, lados 0,1 e 0,25 m | Mesma solução fechada | 2·10⁻³ |
| Chapa e bloco de concreto com fluência e retração, em paralelo com aço | Ghali, Favre e Elbadry, cap. 4 | 10⁻⁹ |
| Biapoiada, balanço com cortante nos dois planos, apoiada-engastada: deslocamentos ao longo da barra | Gere, Mecânica dos Materiais, cap. 9 | 10⁻⁷ |
| Biengastada com carga uniforme e fluência: flecha a L/4 | q·x²·(L − x)²/(24EI) vezes (1 + φ) | 10⁻⁴ |
| Barra dividida pela análise com carga uniforme | 5qL⁴/384EI e qL²/8; modelo com oito barras sob carga grande | 10⁻⁵ e 10⁻⁸ |
| Viga sobre base elástica dividida pela análise | Modelo com as barras explícitas | 10⁻⁹ |
| Trecho rígido: pórtico com carga pequena, giro de 90°, carga grande | Análise linear; corpo rígido; nó a mais com corpo rígido | 10⁻⁵; exato; 10⁻⁷ |
| Peso próprio com uma casca fora da estrutura | Estática | 10⁻⁸ |
| Segmento novo na tangente da deformada | Cinemática de corpo rígido | 10⁻⁹ |
| Laje toda fissurada em triângulos e quadriláteros, armadura nas duas direções | Leonhardt e Mönnig, estádio II: ε = N/(as·Es) | 10⁻⁶ |
| Isolador com atrito dependente da velocidade | Runge-Kutta (resultado igual); iterações de 1888 para 1803 | — |
| Fluência por fibra: momento constante; pilar misto | (1 + φ)·M·L/EI; análise linear em etapas com 60 intervalos | 10⁻⁶; 0,14% com 240 passos |
| Fluência com fissuração em laje de concreto armado | Módulo efetivo E/(1 + φ∞) no estádio II (Ghali, Favre e Elbadry, cap. 7) | 0,3% |
| Resistência à punção | ABNT NBR 6118:2014, item 19.5.3.2 | 130,56 kN/m para d = 15 cm, ρ = 1%, fck = 30 MPa |

## Guia de validação do Advance Design (GRAITEC, versão 2.1)

Fonte: GRAITEC, "Guide de validation Advance Structure", versão 2.1 beta, 9 de janeiro de 2007 (o PDF não entra no repositório). Testes em `GraitecValidationTests` (arquivos `GraitecValidationTests.cs`, `GraitecModalTests.cs` e `GraitecShellTests.cs`); cada teste cita o caso e a página e mostra, na saída, a referência, o valor do Reação, a diferença e o valor do Advance Structure 2.1 (AS 2.1). Margens do guia: estática 2%; dinâmica, flambagem e sísmica 5%.

### Casos rodados

| Caso | Grandeza | Referência | Reação | AS 2.1 |
|---|---|---|---|---|
| 01-0001 placa em balanço | flecha na ponta | −9,71 cm | −9,58 (−1,4%) | −9,59 |
| 01-0004 balanço de seção variável | 5 frequências | 54,18 a 1112,28 Hz | todas a 0,03% | até −3,3% |
| 01-0006 anel engastado em dois pontos | 7 frequências | 235,3 a 2801,5 Hz | até −1,7% (7º modo) | até +0,6% |
| 01-0007 a 0010 losangos engastados | 2 frequências × 4 ângulos | Barton/ensaio | modo 1 até 1,5%; modo 2 a 0,5% do AS 2.1 | ver nota |
| 01-0011 a 0013 e 0067 a 0069 cotovelos | 2 no plano + 2 fora × 3 casos | Rayleigh | até 1,7% | até −5,4% |
| 01-0014 anel com pata elástica | 6 frequências (ensaio) | 28,80 a 1063 Hz | até 0,1% | até 0,3% |
| 01-0015 viga com mola no meio | flecha | −0,11905 mm | −0,119048 | −0,119 |
| 01-0016 viga biengastada | flecha e 4 frequências | 0,05079 m; 2,937 a 26,228 Hz | 0,01%; até +0,7% | até −1,8% |
| 01-0017 viga curta de Timoshenko | 6 frequências | 431,555 a 4377,837 Hz | até 0,2% | até 2,6% |
| 01-0018 a mesma com apoios na face | 5 frequências (média de programas) | 392,8 a 3126,2 Hz | +0,4% a +5,7% | −4,4% a +4,5% |
| 01-0021 flambagem do balanço | carga crítica | 98 696 N | 98 699 | 98 699 |
| 01-0022 placa anular | 8 frequências por forma | 79,26 a 609,70 Hz | até 0,8% | até −2,6% |
| 01-0023 pórtico de dois andares | 13 frequências | 8,8 a 335 Hz | até 0,2% | até 0,2% |
| 01-0037 caixão em torção | deslocamentos, rotações, τ | −0,617 e −0,987·10⁻⁶ m | 0,08% e 0,03%; τ = 0,0997 MPa (Bredt 0,10) | −0,6159; −0,9868 |
| 01-0039 chapa 2 × 2 m | deslocamentos | solução do elemento bilinear | outro elemento: −5% e +2% com 4 elementos | iguais |
| 01-0041 viga com cortante | flecha | −1,017 cm | −1,0172 | −1,017 |
| 01-0045 toro sob pressão | δR, σ₁₁, σ₂₂ | membrana | σ a 0,2%; δR externo −0,4%; δR interno −4,2% | +0,8% a −0,9% |
| 01-0046 hemisfério sob pressão | δR e σ | 8,33·10⁻⁷ m; 2,5·10⁵ Pa | +0,08%; −0,09% | +0,12%; 0% |
| 01-0047 hemisfério, peso próprio | δR e σ | 4,86·10⁻⁷ m; 7,85·10⁴ Pa | −0,13%; σ a 0,1% da membrana no centro do elemento | −0,25% |
| 01-0048 cilindro apertado | deslocamento | −113,9·10⁻³ m (± 2%) | −113,39 (+0,45%) | −113,36 |
| 01-0049 hemisfério com furo | deslocamento | 94,0 mm (± 2%) | 93,29 (−0,8%) | 95,149 |
| 01-0050 calota engastada | deslocamento e tensão | −1,73 e −1,02·10⁻³ m; −74 e −68 MPa | −2,5%; +0,6%; −67,8 (ver nota); −1,2% | +24%; −1%; +10%; +1,5% |
| 01-0054 placa com cargas de canto | w em C | −12,480 m | −1,561 com h = 1 m; −12,482 com h = 0,5 m (ver nota) | −12,667 |
| 01-0055 placa em torção | w em C | 35,37·10⁻³ m (± 3%) | 35,77 (+1,1%) | 35,67 |
| 01-0057 a 0066 placas engastadas de a/h = 100 a 10 | flecha, pressão e força | faixas Kirchhoff–Mindlin | todas dentro das faixas | dentro |
| 01-0077 e 0078 pórtico de duas águas | reações e momentos | Kleinlogel | até 0,09% | até 0,21% |
| 01-0085 balanço de seção variável (β = 5) | 5 frequências | 56,55 a 1117,63 Hz | até −0,04% | até +3,4% |
| 01-0086 viga de largura exponencial | 4 frequências | 143,303 a 1289,577 Hz | +1,8% a +0,3% (ver nota) | igual ao Reação |
| 01-0091 flambagem térmica, biengastada | N e N crítico | −29,925 kN; −117,724 kN | exato; −0,02% | −0,08%; +0,3% |
| 01-0092 flambagem do balanço com temperatura | u, N, N crítico | −1,0 cm; −100 kN; 98 696 N | exatos; 0,003% | iguais |
| 01-0094 barras espaciais com apoio elástico | v, N, reações | −1,885 mm; −1759 N | até 0,04% | iguais |
| 01-0095 balanço com massa na ponta | 10 frequências | 1,65 a 103,2 Hz | até 0,3%; torção 80,47 exata | torção +10,2% |
| 01-0096 balanço com massa excêntrica | 8 frequências | 1,636 a 63,93 Hz | até 0,04% | até +2,8% |
| 01-0097 cruz dupla (NAFEMS FV2) | 16 frequências | 11,336 a 57,390 Hz | até 0,6% | até −2,3% |
| 01-0098 viga biapoiada (NAFEMS FV5) | flexão, axial e torção | 42,649 a 284,55 Hz | flexão até 0,3%; axial 0,02%; torção ver nota | −5,3% no 8º; sem torção |
| 01-0100 a 0102 viga com batente | rotações, flecha e momentos | fórmulas fechadas | até 1,2% (valores do guia com 2 algarismos) | iguais |
| 01-0103 quadro de barras | 4 deslocamentos, 6 esforços | fórmulas fechadas | exatos | iguais |
| 01-0104 quadro com diagonais só à tração | deslocamentos e esforços | fórmulas fechadas | exatos (ver nota) | −0,42% |
| 02-0112 mastro sob sismo (PS92) | frequências, modos, participação, deslocamento, cortante | 2,085 e 10,742 Hz; 4,814·10⁻² m; 2,929·10⁵ N | até 0,05%; 0,00%; −0,01% | −8,6% e −8,6% |

Casos do guia que repetem dados da AFNOR já cobertos com as mesmas referências (passam nos testes indicados): 01-0002 (SSLL09), 0003 (SSLS03), 0005 (SSLL13), 0019 (SDLS01), 0020 (SDLS03), 0024 a 0029 (SSLL01, 03, 05, 06, 07, 08), 0030 (SSLL10), 0031 (SSLL11), 0032 (SSLL15), 0034 (SSLL16), 0035 (SSLP01), 0036 (SSLS02), 0038 e 0042 a 0044 (SSLS06 a 09), 0051 a 0053 (SSLS24), 0084 (SSLL02) e 0089 (SSLL14). No 01-0028 o AS 2.1 erra o momento fletor a 15° em 1,8%; o Reação fica a 0,05%.

Fora do escopo ou sem dados no texto: 01-0033 (pilone da EDF: geometria só no desenho), 01-0040 (Bathe, ex. 5.13: seção da barra só no desenho), 01-0056 (SSLL12: geometria só no desenho), 01-0090 (flambagem térmica de perfil em cascas: o Reação não faz flambagem de cascas), 01-0099 (NAFEMS T1: geometria só no desenho), 02-0158 e 02-0162 (BAEL), 03-0206 e 03-0207 (CM66) e 03-0208 (laje pelo BAEL 91): dimensionamento por normas francesas, fora do motor de análise.

### O que a comparação achou

Erros do Reação, corrigidos:

- **Rotações travadas em barras pequenas no modelo plano** (achado no 01-0014, anel com pata de 27,5 mm): a busca de rotações sem rigidez usava como escala a maior rigidez à rotação de todos os graus de liberdade, inclusive os fora do plano, que no modelo plano usam a inércia fictícia de 1 m⁴. Com barras pequenas, a rotação verdadeira caía abaixo da tolerância e era travada: o balanço de 27,5 mm saía 4 vezes rígido demais com uma barra e 100 vezes com cinco, e o 1º modo do anel saía com 2015 Hz em vez de 28,8. Corrigido (a escala agora usa só os graus livres); regressão em `Rotacao_de_barras_pequenas_no_modelo_plano`.
- **Massa da viga de Timoshenko**: a massa consistente usava as funções de forma da viga de Euler-Bernoulli mesmo quando a rigidez tinha deformação por cortante, e não havia inércia de rotação da seção. A viga curta (01-0017) saía 3,8% alta no 1º modo e 6% no 3º. Agora a massa usa as funções de forma da viga de Timoshenko (as mesmas da rigidez) e há a opção `ModalOptions.RotaryInertia`; com 40 barras o resultado converge para a fórmula fechada da viga de Timoshenko biapoiada (431,88; 1500,37; 2870,81 Hz).

Erros ou inconsistências do guia:

- **01-0017 e 01-0022**: o guia dá E = 2,1·10¹¹ Pa, mas as referências saem com E = 2·10¹¹ Pa (os modos axiais do 01-0017 batem exatamente com 2·10¹¹; a própria fórmula do 01-0022 dá 81,22 Hz com 2,1·10¹¹ e 79,26 com 2·10¹¹).
- **01-0036 (SSLS02)**: referência −0,158 μm; a série de Navier com os dados dá −0,1647, que é o valor do Reação, do AFNOR e do AS 2.1 (+4,4% "de erro" no guia).
- **01-0054**: com a espessura impressa (1 m) a flecha é −1,561 m (torção pura pela força de canto; os momentos de canto, com os sinais do guia, não trabalham nesse campo). A referência −12,48 é a da placa com 0,5 m.
- **01-0086**: a integração numérica da equação da viga de seção exponencial dá 145,877; 400,295; 783,232; 1293,572 Hz. A referência impressa (143,303 …) está 1,8% abaixo no 1º modo; o Reação e o AS 2.1 concordam com a integração.
- **01-0103 e 01-0104**: a área das diagonais é S/√2 (o radical se perde no texto); no 01-0104 a fórmula de u₃ = u₄ tem um "11" a mais e o valor está arredondado (5PL/ES = 1,1905 mm, impresso 1,195).
- **01-0112**: o momento na base do guia (1,578·10⁷ N·m) combina as forças de cada nó antes de somar os braços; a combinação SRSS do momento de cada modo dá 1,312·10⁷ N·m. O AS 2.1 erra o deslocamento e o cortante em 8,6%.
- **01-0050**: em ψ = 15° a flexão da borda engastada já se apagou (comprimento de amortecimento de 3,1°); o Reação dá a tensão de membrana, −67,8 MPa, contra −74 da referência (média de programas) e −81,1 do AS 2.1. O AS 2.1 também erra o deslocamento nesse ponto em 24%.
- **01-0007 a 0010**: no 2º modo com 30° e 45°, a referência (Barton, que o próprio guia diz ter sido calculada com ordem insuficiente) difere 7%; o Reação e o AS 2.1 diferem entre si 0,5%.
- **01-0098 (FV5)**: a torção da NAFEMS usa a inércia de massa ρ·J; o Reação usa ρ·Ip (Ip = Iy + Iz), a inércia de massa da seção, e dá 71,2 Hz em vez de 77,5. É convenção do modelo de referência, não erro.

Diferenças de formulação (não são erros): 01-0039 (a referência é a solução do elemento bilinear de quatro nós; o Reação usa outro elemento de membrana) e 01-0018 (média de programas com modelos desconhecidos; o 4º e o 5º modos ficam 5,7% e 4,3% acima).

## Exemplos do McKenzie (Examples in Structural Analysis, 2ª ed.)

Fonte: McKENZIE, W. M. C. *Examples in Structural Analysis*, 2ª ed., CRC Press, 2014 (o PDF não entra no repositório). Testes em `McKenzieExamplesTests.cs`; cada teste cita o exemplo e a página. O livro resolve à mão com coeficientes arredondados; quando a diferença vem disso, o teste confere a conta exata e mostra o valor impresso.

| Exemplos | Assunto | Resultado |
|---|---|---|
| 3.1 a 3.3 | Treliças: seções, coeficientes de tração, treliça espacial | Iguais (até 0,1%) |
| 3.4 e 3.5 | Deslocamentos pela carga unitária; falta de ajuste e temperatura | Exatos; o livro difere até 0,6% por arredondar as forças u (conferido também por montagem independente em Python) |
| 3.6 e 3.7 | Treliças hiperestáticas | Exatos com u = 1/√2; o livro difere até 1% pelo arredondamento |
| 4.1 a 4.10 | Vigas isostáticas, Macaulay, superposição | Iguais; no 4.4 o livro arredonda a constante de integração (−305,5 contra −305,17 exato) |
| 4.11 a 4.16 | Carga unitária em balanços e vigas de inércia variável (4.13 numa só barra de inércia linear), viga com tirante | Iguais (até 0,25%) |
| 4.17 a 4.21 | Vigas hiperestáticas (carga unitária, distribuição de momentos) | Iguais, exceto 4.18 (ver abaixo); 4.21 com distribuição truncada, até 0,75% |
| 5.1 a 5.5 | Pórticos isostáticos, triarticulado, hiperestático com deslocamento de apoio, sem e com deslocamento lateral, recalques | Iguais; 5.2 com as equações do livro sem arredondar; 5.5 até 2,7% nos valores pequenos (distribuição arredondada) |
| 7.1 e 7.2 | Método da rigidez | Exatos; o livro arredonda os coeficientes (MC = 4,30 contra 4,50 exato no 7.1) |
| 8.1 a 8.7 | Colapso plástico de vigas e pórticos (mecanismos de viga, lateral, de nó e de duas águas) | Fator de colapso 1,000 (8.4: 1,700) com o Mpl do livro, até 0,02% |
| 9.4 a 9.7 | Linhas de influência e cargas móveis | Iguais (até 0,2%), ver 9.7 abaixo |

O que a comparação achou:

- **Erro do Reação, corrigido:** a análise com rótulas plásticas parava com "mecanismo detectado" justamente ao formar o mecanismo de colapso, quando as barras eram muito rígidas axialmente (a rigidez desprezível das rótulas em patamar caía abaixo da tolerância da fatoração). Agora o mecanismo encerra a análise como evento de colapso, com o fator de carga do último evento.
- **Exemplo 4.18:** o livro erra uma das áreas do diagrama de momentos (0,5 × 5,0 × 22,5 = 56,25, impressa 52,25), e VB sai 29,01 kN em vez de 29,54. A integração numérica independente confirma 29,537 kN, igual ao Reação; VA, VD, MB e MC mudam até 6%. O livro também imprime MC com o sinal trocado.
- **Exemplo 9.7:** o VA máximo do livro (21,88 kN) é o das três cargas sobre o vão; com a carga de 5 kN já fora do vão, VA = 28,13 kN. O livro considera essa posição para o cortante a L/3, mas não para VA.

Não rodados: o 2.1 (propriedades plásticas da seção, que é do catálogo de seções e não do motor), o 4.22 (redistribuição de momentos, critério de projeto), os 6.1 a 6.4 (flambagem pelas curvas europeias de dimensionamento), os 9.1 a 9.3 (só traçado das linhas de influência, já coberto pelo 9.4 a 9.7) e os 10.1 a 10.10 (métodos aproximados, cujo resultado é de propósito diferente da análise exata). Os problemas propostos estão na subseção seguinte.

### Problemas propostos do McKenzie

Testes em `McKenzieProblemsCh3Ch6Tests.cs`, `McKenzieProblemsCh4Tests.cs`, `McKenzieProblemsCh5Tests.cs` e `McKenzieProblemsCh7Ch9Tests.cs` (partes da mesma classe dos exemplos). Cada teste cita o problema e a página da solução. Onde o livro arredonda ou erra, o valor exato foi conferido por uma conta independente (rigidez direta ou integração em Python, fora do repositório), e o teste mostra o impresso e confere o exato. Nenhum erro do Reação apareceu.

| Problemas | Assunto | Resultado |
|---|---|---|
| P3.1 a P3.10 | Treliças planas isostáticas (seções, nós, apoio rebaixado, banzo inclinado) | Iguais até 0,36% (arredondamento) |
| P3.11 a P3.16 | Treliças espaciais | Até 0,5%; a parte de arredondamento conferida pela conta exata |
| P3.17 a P3.20 | Deslocamentos pela carga unitária, falta de ajuste e temperatura | Até 0,35%; P3.19 com 0,57% (o livro soma com duas casas) |
| P3.21 a P3.24 | Treliças hiperestáticas (recalque, diagonais cruzadas, temperatura, falta de ajuste) | Até 0,5%; nas barras de força pequena o livro arredonda u |
| P4.1 a P4.10 | Vigas isostáticas, inclusive cargas triangulares | Até 0,15% |
| P4.11 a P4.19 | Flechas por Macaulay e pela carga unitária | Até 0,15%; P4.13, P4.15 e P4.19 com erro do livro (abaixo) |
| P4.17 a P4.23 | Pilaretes deformáveis, inércia linear, tirante e biela, vigas sobre treliças | Até 0,7% (P4.18 e P4.20 por arredondamento, conferidos pela conta exata) |
| P4.24 a P4.32 | Vigas hiperestáticas pela carga unitária e por Cross, com recalque | Até 0,8%; P4.25, P4.27, P4.28, P4.31 e P4.32 conferidos pela conta exata (abaixo) |
| P5.1 a P5.8 | Pórticos isostáticos e com uma redundante (apoio elástico, rótula com engaste) | Até 0,35% |
| P5.9 a P5.22 | Pórticos por Cross, sem e com deslocamento lateral (P5.22 com recalques) | Até 2% nos momentos principais pelos fatores arredondados; conta exata conferida; P5.21 com erro do livro |
| P6.5 | Carga crítica elástica de pilar treliçado | +0,39% (Ncr com I efetivo) e +0,45% (com o cortante das diagonais) das fórmulas contínuas, pela treliça discreta de 10 painéis |
| P7.1 a P7.6 | Método da rigidez: viga contínua e pórticos | Igual à conta exata (< 0,01%); o impresso difere de 0,2 a 1,3% |
| P8.1 a P8.21 | Colapso plástico de vigas contínuas (λ = 1,7) e de pórticos (vários vãos, dois pavimentos, duas águas, tirante, rótula interna) | Fator de colapso igual ao do livro, até 0,07%; nenhum mecanismo diferente |
| P9.1 a P9.4 | Linhas de influência (balanços, faixa, trem de duas cargas, viga com rótula) | Até 0,13%, com dois erros do livro |

O que a comparação achou (todos erros ou arredondamentos do livro):

- **P3.4:** F_DE impresso −41,80 kN, mas a barra é tirante (+41,667 exato); 1/6 arredondado para 0,167 (VN = 125,14 contra 125,0).
- **P3.21 e P3.24:** u = 0,71 e √2 = 1,42 levam a VG = 107,76 (exato 108,040) e VC = 10,98 (a própria tabela dá 10,87).
- **P3.13:** o nó E só tem barras no plano y = 5 (mecanismo em y); o teste põe um apoio auxiliar em y, com reação nula.
- **P4.13:** a flecha soma 2,61 em vez de 1,61 (−656,5/EI contra −646,78/EI).
- **P4.15:** 0,42 no lugar de 5/12 (ponta +83,47/EI contra +91,33/EI).
- **P4.19:** a flecha em G aparece como −7,36, −7,20 e −7,14 mm; o exato é 7,108 mm para cima.
- **P4.25:** a solução usa 15 kN na ponta D, o enunciado mostra 4 kN; o teste confere as duas.
- **P4.31:** a solução usa 2I em BE, a figura indica 1,5I; o teste confere as duas.
- **P4.27 e P4.32:** MC = −31,27 na conta e 31,96 no diagrama (exato −32,064); a tabela de Cross do P4.32 não converge (MC = −24,6 contra −25,0).
- **P5.21:** o par de equações do deslocamento lateral é resolvido errado (V'A = −11,46 em vez de −7,34); MA = 30,13 contra 35,37 kN·m exato, e os valores impressos não fecham o equilíbrio.
- **P5.22:** a seta da figura aponta a carga em +x, mas a solução é a do Exemplo 5.4, em −x; o teste segue a solução.
- **P7.4:** as horizontais impressas somam 49,5 kN, não os 50 aplicados (exato HA = 19,56 e HD = 30,44 kN).
- **P9.1:** o enunciado pede o momento em B e a solução calcula em C; com a faixa só no balanço, o mínimo é 0,0 (livro 3,50 kN·m).
- **P9.2:** os 13,60 kN de VA são o VA na posição do momento máximo; o máximo de VA é 20,8 kN.

Não rodados: P6.1 a P6.4 e a verificação do banzo do P6.5 (resistência pelo EN 1993-1-1, que é dimensionamento). Ficaram sem conferir as reações que o livro diz não saírem de Cross com barras inextensíveis (P5.11, P5.14, P5.15 e P5.21) e os máximos aproximados do P5.22.

## Exemplos e problemas do Farshad (Design and Analysis of Shell Structures)

Fonte: FARSHAD, M. *Design and Analysis of Shell Structures*. Dordrecht: Kluwer (Springer), 1992 (o PDF não entra no repositório). Testes em `FarshadShellTests.cs`, em kgf e m como no livro; cada teste cita o exemplo ou problema e a página. O livro resolve pela teoria de membrana, pela flexão de borda aproximada e pela flambagem clássica; nos problemas que só pedem dedução, o teste escolhe dimensões e compara com a fórmula pedida.

| Caso | Assunto | Resultado |
|---|---|---|
| Ex. 3.1 | Abóbada semicircular sob peso próprio (membrana, diafragmas nas pontas) | Nx e Nφ até 0,06%; flecha no topo 0,8% da fórmula do livro (o texto arredonda 0,665 mm para 0,6) |
| Ex. 4.1 | Reservatório engastado na base (empuxo de água) | Momento de engaste 1,8% (nó extrapolado); momentos e esforço de anel ao longo da altura até 1,5% |
| Ex. 6.1 | Cúpula em paraboloide, peso próprio e neve, apoio de membrana | Nφ até 0,1%; Nθ 2,4% (peso) e 5% (neve, valor pequeno) das fórmulas corretas; ver os erros abaixo |
| Ex. 6.2 | Cúpula esférica, deslocamento do topo | 1,0% de 0,954·a²q/(Et) |
| Ex. 7.8 | Cúpula engastada, flexão de borda (aproximação de Geckeler) | Nφ na borda 0,4%; momento de borda 4,6%, cortante de borda 7,7% e Nθ na borda 5,9% (diferença da aproximação do livro) |
| Ex. 10.1 | Guarda-chuva de quatro paraboloides hiperbólicos | Reação do pilar exata, tirante 1,1%, cisalhamento puro da casca 1,2%; forças nas vigas de borda e cumeeira mostradas sem conferir (ver abaixo) |
| Ex. 12.7 | Reservatório de concreto, base articulada e engastada | Momento máximo 0,7%, reações horizontais até 0,5%, momento de engaste 1,5% |
| § 13.7.2 | Cilindro com compressão axial (flambagem clássica) | 2,9% acima de Et/[a√(3(1 − ν²))] |
| P3.4 | Chaminé sob vento, membrana × viga em balanço | Nx, Nθ e Nxθ até 0,3% |
| P4.1 | Tubo longo com carga em anel | M0 = P/(4β) a 1,8%; momentos ao longo do tubo até 1% |
| P6.1 | Cúpula ogival sob peso próprio | Nφ e Nθ até 1,3% das fórmulas pedidas |
| P13.1 | Anel sob pressão externa (e fórmula 13-32 do tubo longo) | 3EI/R³ a 0,2% com pressão seguidora; 4EI/R³ a 0,2% com pressão de direção fixa |
| P13.2 | Arco biarticulado sob pressão | (EI/R³)(π²/α² − 1) a 0,2% com pressão seguidora; sem aviso de simetrização com as pontas fixas e com aviso no arco em balanço |

O que a comparação achou:

- **Recurso novo do Reação:** a flambagem não tinha a rigidez de carga da pressão seguidora, e o anel e o arco de P13.1 e P13.2 davam 9% acima do livro. Agora a pressão de casca marcada como seguidora entra na flambagem com a rigidez de carga −∂f/∂x (simetrizada), e os dois casos fecham (ADR 0012, decisão 64).
- **Anel de barras retas:** com forças nodais de direção fixa, a carga crítica depende dos apoios, porque a rotação rígida do anel sob cargas que não giram gera um binário desestabilizante. Com dupla simetria o anel de 64 barras dá 4·EI/R³ (como a faixa de casca); com três apoios tangenciais pontuais, 3,27. Não é erro do motor: a busca anterior que dava 4 com esses apoios pegava o autovalor errado. O teste cobre os dois casos.
- **Exemplo 6.1:** o texto dá 2400 kgf/m³, mas as contas usam 2240 (w = 224 kgf/m²). No esforço de anel o livro divide Nφ por √(1 + K²) em vez de (1 + K²) e soma a parcela da neve com o sinal trocado, chegando a uma tração de 103,1 kgf/m na base; o equilíbrio dá compressão de 188,1 kgf/m.
- **Exemplo 10.1:** a membrana põe toda a força acumulada nas vigas de borda e na cumeeira (−5,69 tf junto ao pilar, −10,8 tf no centro). Com vigas de 20 × 40 cm e casca de 6 cm, a casca ao lado das vigas leva a maior parte (viga de borda −4,4 tf; cumeeira −2,2 tf); a soma é a mesma, porque o equilíbrio do quadrante amarra a cumeeira ao tirante. Com um tirante deformável, as duas vigas de borda funcionam como um V invertido entre pilares e seguram parte do empuxo (tirante de 10 cm² de aço: 3,9 tf em vez de 5,4).
- **Problema P4.1:** o livro imprime M0 = P·a/(4β), dimensionalmente incoerente com P em força por unidade de largura; a solução clássica, que o Reação reproduz, é P/(4β).
- **Problema P13.2:** o livro imprime (3EI/R³)(π²/α² − 1); a fórmula clássica (Timoshenko e Gere) não tem o fator 3. O Reação dá 8,01 para α = 60° (clássica 8; a do livro daria 24).
- **Exemplos 3.1 e 6.2:** os valores impressos (0,06 cm e 0,03 mm) são arredondamentos de 0,665 mm e 0,026 mm.

Não rodados: os casos (3) a (5) do 12.7 (laje de fundo flexível e cobertura), os exemplos 5.1 (método aproximado viga-arco), 8.6, 10.7, 11.6 e 12.11 (dimensionamento) e os problemas que só pedem projeto, armadura ou traçado sem dados numéricos (P3.1–P3.3, P3.5, P4.2, P5.1, P5.2, P6.2–P6.4, P7.1–P7.6, P8.1, P8.2, P9.1, P9.2, P10.1–P10.3, P11.1, P11.2, P12.1, P12.2, P13.3). Muitos deles repetem, com outra geometria, a teoria já conferida acima.

## Hibbeler, Resistência dos Materiais (7ª ed.)

Fonte: HIBBELER, R. C. *Resistência dos Materiais*. 7. ed. São Paulo: Pearson, 2010, conferido com a resolução comentada de S. R. D. dos Santos (2016), que não é oficial (os dois ficam fora do repositório). Testes em `HibbelerMechanicsTests.cs`, `HibbelerDeflectionTests.cs` e `HibbelerAxialTorsionTests.cs`: 134 problemas. Os de resposta literal usam valores escolhidos (L = 4 m, a = 2 m, P = 10 kN, w = 10 kN/m, M0 = 10 kN·m) e comparam com a fórmula da resposta; as figuras foram lidas das páginas da resolução.

| Problemas | Assunto | Resultado |
|---|---|---|
| 4.45, 4.65, 4.66 | Barras hiperestáticas (suspensão, raios de roda, poste com mola) | Iguais (4.66: 0,1% pelo arredondamento) |
| 4.76, 4.77 | Temperatura entre paredes, com folga | Iguais; no 4.77 a resolução usa os comprimentos já dilatados (+0,13%) |
| 12.89 a 12.92 | Flechas e rotações de balanço e de viga biapoiada com perfis W | Até 0,08% |
| 12.103 a 12.127 (14 problemas) | Vigas hiperestáticas: reações e momentos de engaste, viga com tirante | Exatos |
| 13.3, 13.10, 13.11, 13.14, 13.15, 13.18, 13.19 | Carga de Euler com vários vínculos | Exatos; com K = 0,7 (engastada e articulada) a resolução fica 0,24% abaixo do valor exato (K = 0,6992) |

| 4.33, 4.34, 4.53 | Peças em paralelo (tubo com núcleo, pilar armado, parafuso em luva) | Até 0,04% |
| 4.36, 4.39 | Tubo entre paredes; dois cabos com falta de ajuste de 2,5 mm | Exato; 0,08% (a geometria usa 1250 mm nos dois cabos) |
| 4.50, 4.57, 4.68 | Barras rígidas sobre tirantes e cabos inclinados | Até 0,04% |
| 4.79, 4.82, 4.85 | Temperatura entre paredes, inclusive variando ao longo da barra | Até 0,03% |
| 5.73, 5.76, 5.77, 5.83, 5.85, 5.87 | Torção hiperestática com trechos de diâmetros diferentes e torque distribuído (uniforme, linear e parabólico) | Exatos |
| 6.1 a 6.38 (13 problemas) | Reações, momentos de engaste e momento máximo, com rótula, balanços, cargas triangulares e trapezoidais e binários | Até 0,11% (arredondamento) |
| 12.3 a 12.28 (22 problemas) | Linha elástica por integração: flechas e rotações com forças, binários, cargas parciais e triangulares, inércia variável e apoio deslizante | Exatos |
| 12.35 a 12.88 (35 problemas) | Funções de descontinuidade e superposição: vigas com balanços, eixos em mancais, binários e cargas numéricas | Exatos nos literais; até 0,16% nos numéricos |
| 12.93 a 12.143 (16 problemas) | Superposição e hiperestáticas: binário que anula a flecha, mola de torção, viga contínua com mola, haste resfriada, reações de engaste | Exatos |
| 13.2, 13.4, 13.16, 13.17, 13.20, 13.21, 13.42 a 13.44 | Cargas críticas (inclusive barra rígida com mola e apoio que impede o giro) | Até 0,17% (a resolução usa K = 0,7) |
| 13.45, 13.46, 13.53, 13.54, 13.66 | Vigas-coluna em 2ª ordem (P-Delta): momento com força no meio e com peso próprio, colunas excêntricas pela fórmula da secante | Até 0,02% |

Faltam os problemas de tensões e deformações em pontos (caps. 1 a 3, 7 a 10), dimensionamento (caps. 11 e 13 com AISC e NFPA) e os que dependem de figura com dados ilegíveis (ver [limitacoes.md](limitacoes.md)).

## Exemplos do Martha (Métodos Básicos da Análise de Estruturas)

Fonte: MARTHA, L. F. *Métodos Básicos da Análise de Estruturas*. PUC-Rio (apostila; fica fora do repositório). Testes em `MarthaExamplesTests.cs`. O livro considera só a flexão (e a torção nas grelhas); as barras têm área 10⁵ vezes a inércia, exceto onde o livro dá A/I. Os valores impressos têm uma casa decimal; o teste aceita 0,06 kN·m de diferença.

| Casos | Assunto | Resultado |
|---|---|---|
| Ex. 01 a 16 (seção 5.5) | Quadros com rótulas, recalques, temperatura uniforme e gradiente, viga contínua, treliça hiperestática com temperatura | Hiperestáticos e momentos finais iguais (até 0,06 kN·m) |
| Ex. 17 a 23 (seção 5.5) | Grelhas com GJ/EI de 1,5 a 6 | Reações, momentos e torções iguais; no Ex. 20 o livro imprime X1 = 4,4 kN (exato 360/81 = 4,44) |
| 6.5 e 6.6.1 a 6.6.3 | Método dos Deslocamentos: viga contínua, pórticos com A/I = 2 m⁻² e com barra inclinada | Iguais, inclusive os deslocamentos D1 a D3 do 6.6.3 |
| 7.2.1, 7.3.1 a 7.3.3, 7.4.1 e 7.4.2 | Barras inextensíveis, articulações, vigas infinitamente rígidas, barra rígida com giro | Iguais |
| 8.3, 8.4.1, 8.4.2 e 8.5 | Processo de Cross | Iguais à solução exata; no 8.4.1 o livro arredonda os coeficientes de distribuição (7,8 contra 7,94 exato) |
| 10.7 | Envoltórias de viga com balanços: carga permanente e trem-tipo (eixos de 20 e 10 kN e 10 kN/m) pelas linhas de influência | Momentos iguais; cortantes até 0,2% abaixo (linha amostrada a cada 1 cm); ver abaixo |

No 10.7, junto aos apoios do lado do balanço (Besq e Fdir), o livro dá ∓60 kN com o eixo de 10 kN encostado no apoio, do lado do balanço, e o Reação também: a linha de influência guarda os dois lados do salto do cortante (antes saía ∓49,95). Não rodado: o apêndice B (viga conjugada), que não está no PDF do acervo (a cópia pula da p. 312 para as referências). Algumas figuras foram lidas com cuidado especial: no Ex. 01 há rótula também no apoio central; nos Ex. 05 e 11 a rótula fica no pilar logo acima ou abaixo da escora, não na escora; no 8.5 o apoio da direita é fixo.

## Exemplos do McGuire (Matrix Structural Analysis, 2. ed.)

McGuire, Gallagher e Ziemian (2000), `McGuireExamplesTests`. Números do livro contra o Reação:

| Exemplo | O que confere | Livro | Reação |
| --- | --- | --- | --- |
| 7.5, p. 193 | Torção de três perfis W com o empenamento livre e impedido | θ/T de 1,93 a 6,52 (×10⁻³) | até 0,5% |
| 9.1, p. 247 | Bifurcação e ponto limite de duas barras de treliça | 400 e 340 kN | 400 e 339 |
| 9.2, p. 248 | Treliça abatida com pendural (três áreas) | 2564, 4066 e 6104 kN | 2564, 4073 e 6109 |
| 9.5, p. 251 | Coluna de dois lances: crítica e momentos em 2ª ordem | 6630 kN; 272, 869 e 932 kN·m | 6630; 270, 845 e 908 (grandes deslocamentos) |
| 9.6, p. 252 | Pórtico em que o momento troca de sinal na 2ª ordem | λ = 2,20; 9078 e 2661 kip·pol | 2,199; 9098 e 2664 (P-Delta) |
| 9.7, p. 252 | Treliça de nós rígidos | 210 lb | 210,7 |
| 9.8, p. 254 | Escora mínima no meio da coluna | 53,5 e 215,7 kip | iguais |
| 9.9 a 9.12, p. 256–261 | Torção da cruciforme, momento uniforme, balanço e viga-coluna | 3718; 6280; 267; 147,7 | 3718; 6280; 267,4; 147,7 |
| 9.13, p. 262 | Quadro com X, fora do plano | 86,0 e 150,0 kip | 86,1 e 150,2 |
| 9.14, p. 263 | Pórtico espacial de quatro barras | 116,1 kN | 116,1 |
| Problema 9.16, p. 267 | Coluna escalonada | 6,68·E·I₂/L² | 6,678 |
| 10.4 e 10.5, p. 282–285 | Rótulas plásticas com interação N–M, 1ª ordem | 259,7 e 331 kip; 0,972 | 259,5 e 330,8; 0,972 |
| 13.9, p. 402 | Pórtico com e sem trechos rígidos | λ = 21,15 e 24,58 | 21,33 e 24,76 |
| A.1, p. 437 | Pórtico em ângulo reto, fora do plano, em grandes deslocamentos | 1,093 N | patamar em 1,09 |
| A.2 e A.3, p. 439–441 | Momento crítico e viga-coluna com empenamento | 12300 e 11100; 170 e 225 | 12304 e 11096; 169,5 e 225,1 |

Os exemplos 9.9 a 9.12 e A.1 a A.3 saem também da flambagem do modelo inteiro (`MemberMomentBucklingTests`, 16 barras): 3717; 6289;
267,6; 147,8; 1,091 N; 12341 e 11131; 169,8 e 225,4. Com a carga do A.1 para baixo dá 0,681 N, e o caminho em grandes
deslocamentos com desvio de 0,1% chega a 0,672. O eixo torcido de Timoshenko e Gere (art. 2.21) dá 8,988 contra 8,987.

O 13.9 achou um defeito nosso: o trecho rígido do nó girava sem o momento de 2ª ordem N·e·θ, e a carga crítica saía
26,24, 6% acima da do modelo com elos quase rígidos (24,76). `MemberMatrices.LinkGeometric` soma a parcela na P-Delta e na
flambagem. A figura do 13.9 cota a coluna com 12 pés, mas os resultados do livro são os de 10 pés (o equilíbrio H·h só
fecha com 10).

## Exemplos do Logan (A First Course in the Finite Element Method, 4. ed.)

Logan (2007), `LoganExamplesTests`. Os Exemplos 4.5, 5.7, 5.8, 16.3, 16.5 e 16.6 já estavam em outras seções.

| Exemplo | O que confere | Resultado |
| --- | --- | --- |
| 3.9, p. 98–100 | Treliça espacial em SI | Deslocamentos a menos de 1% (o livro arredonda em três algarismos) |
| 5.5 e 5.6, p. 244–255 | Grelhas de três barras e em L | Grelha em L: 0,2627 cm contra 0,259 impresso (arredondamento do livro) |
| 12.1, p. 523–525 | Placa engastada com carga no centro | Converge para a solução de Timoshenko |
| 15.1 a 15.3, p. 623–630 | Dilatação impedida, barras de materiais diferentes, treliça com uma barra aquecida | Iguais; no 15.2, 11,365 contra 11,38 |

## Casos do Cook, Malkus e Plesha (3. ed.)

`CookExamplesTests`. O livro dá gráficos, lidos com cerca de 3% de incerteza.

| Caso | O que confere | Resultado |
| --- | --- | --- |
| Fig. 11.5-4 | Fita torcida com um elemento empenado, comprimento de 2 a 12 | Um elemento a 2% (L = 2) e 7% (L = 12) da malha fina |
| Fig. 11.5-2 | Placa rômbica simplesmente apoiada sob pressão | M/(q·a²) no centro de 0,0189 e 0,0108 contra 0,0193 e 0,0113; sinais contrários junto ao canto obtuso |
| p. 221 | Barra excêntrica por trecho rígido | Flecha do balanço 100%, 25%, 6% e 1,6% maior com 1, 2, 4 e 8 elementos (erro de 1/n²; ver `docs/convencoes.md`) |

## Estruturas de Aço do Pfeil (análise)

Fonte: PFEIL, W.; PFEIL, M. *Estruturas de Aço: Dimensionamento Prático de Acordo com a NBR 8800:2008*. 8. ed. Rio de Janeiro: LTC, 2009 (fica fora do repositório). O livro é de dimensionamento; entram só as partes de análise. Testes em `PfeilExamplesTests.cs`.

| Caso | Assunto | Resultado |
|---|---|---|
| Probl. 8.7.1 | Esforços da treliça de cobertura de 18 m (tabela 8.1, combinação C1) | Até 1% (D3: 4,30 contra 4,2 impresso); o livro dá 0,4 kN num trecho que a estática da carga simétrica anula |
| Probl. 7.6.6 | Rigidez do contraventamento em X, k = E·Ad·cos²θ/l | Igual à fórmula; Ad = 0,422 cm² para a rigidez pedida (livro 0,42) |
| Ex. 11.3.1 e Probl. 11.4.1 | Viga contínua de três vãos: 0,100·qℓ² elástico e colapso plástico com Mp = 0,0858·qℓ² | Iguais; fator de colapso 1,100 com Mp = 653 kN·m |

Não rodados: o 7.6.5 (o pórtico não tem geometria nem cargas no texto, só os esforços já calculados) e os demais problemas, que são de dimensionamento de peças e ligações.

## Casca em grelha de madeira do Bend and Break (TU Delft, grupo 2, 2024)

Fonte: BOT, Y.; CAUWELS, F.; WIERINGA, R. *Shell Structure Design*, grupo 2, minor Bend and Break, TU Delft, 2024 (relatório de alunos, orientação de P. C. J. Hoogenboom, cálculo no SCIA Engineer; fica fora do repositório). Teste em `BendAndBreakGridShellTests.cs`.

Grelha de 27 × 27 ripas de madeira C14 (80 × 40 mm, bordas livres de 80 × 120 mm), arcos de 10 m de vão com flecha de 3 m no meio e 2 m nas bordas livres inclinadas a 25,06°, neve de 1 kN/m² convertida em carga nas ripas mais o peso próprio. O relatório não dá a superfície por fórmula; a reconstrução (arcos circulares, flecha caindo em parábola) dá 601,6 m de ripas e 123,0 m² contra 598,8 m e 122 m² do SCIA.

| Grandeza | SCIA (relatório) | Reação |
|---|---|---|
| Fator de flambagem linear, modo 1 | 1,91 | 1,909 (−0,03%), com o modo nas bordas livres, como no SCIA e no ensaio |
| Modos 2 a 4 | 5,12; 5,44; 5,62 | 4,44; 5,48; 5,54 |
| Deslocamento linear máximo | 23 mm (texto); escala da figura até 29 mm | 21,9 mm |

O teste confere o modo 1 (10%) e a posição dele; os demais valores são mostrados, porque dependem da forma exata da superfície. A conta à mão do relatório (0,6·E·t²/a = 569) é a carga crítica do cilindro com compressão axial por unidade de largura (N/mm), lida como força total em N.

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
| Duas barras com carga no nó | Castillo, Problema 01, p. 102–109 (Pytel e Singer, Prob. 202) | 50 e −40 kN; 1,60 e 9,08 mm |
| Vigas com balanço | Castillo, Problemas 02 e 03, p. 110–123 | Reações, momentos e flechas iguais |
| Barra inclinada com carga por metro de projeção | Castillo, Problema 05, p. 128–134 | N, V e M exatos com a opção "por comprimento projetado"; no Ftool a carga é corrigida à mão |
| Arco parabólico por barras retas | Castillo, Problema 06, p. 135–143 | M exato nos nós; N e V exatos no meio de cada barra (nos nós o cortante da poligonal erra até 42%) |
| Linhas de influência de viga com balanços | Castillo, Problema 07, p. 143–151 | Momento e reação iguais às Tablas 17 e 18 |
| Treliça em balanço de 18 barras | Castillo, Problema 08, p. 151–158 | Reações e os 18 esforços iguais |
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

## Catálogo de seções e materiais

Os perfis de catálogo têm só as cotas; os valores dos fabricantes abaixo ficam nos dados de teste e servem de conferência.

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Retângulo e círculo | Gere, apêndice D; Pfeil, 8ª ed., Tabela A12 | A, I, W, raio de giração, Z e coeficiente de forma (1,5 e 1,70) |
| Torção do retângulo | Timoshenko e Goodier, 3ª ed., torção de barras retangulares | Coeficiente k1 para b/a de 1 a 10 e limite 1/3 |
| Tubo circular de parede fina | Pfeil, 8ª ed., Tabela A12 | Z = t·d² e Z/W = 1,27 |
| Tubos circular e retangular | Diferença de áreas cheias; Bredt | A, I, Z e J |
| Tubo com cantos arredondados | Solução fechada (vira tubo circular quando r = b/2) | Contorno com arcos: A, I, Z |
| Perfil I soldado | Gere, seção 12.5 (eixos paralelos) | A, Ix, Iy, W, Zx, Zy, J e Cw |
| Perfil Z | Gere, cap. 12, Exemplos 12.6 e 12.7, p. 619 | Ix, Iy, Ixy, inércias principais e ângulo 19,2° |
| Perfis T, U e cantoneiras | Gere, seções 12.3, 12.5 e 12.7 | Centroide, inércias, produto de inércia, linha neutra plástica |
| Perfis de mesas inclinadas | Solução fechada | Área independente da inclinação; inclinação nula recai no perfil de mesas paralelas |
| Centro de cisalhamento e Cw do U e do Z | Fórmulas fechadas de parede fina contra a integração da área setorial | e, Cw |
| Formados a frio | Solução fechada: A = t × comprimento desenvolvido | Contorno com dobras dos 1.027 perfis formados a frio cadastrados |
| 107 bitolas W e HP | Gerdau, Tabela de Bitolas, rev. 11/2018 | A, Ix, Iy, Wx, Wy, Zx, Zy, rx, ry, It, Cw e massa calculados pelas cotas contra a tabela (desvio máximo 0,6 %) |
| Cantoneiras, U e I laminados | ArcelorMittal, catálogo Perfis | Massa calculada contra a de catálogo (até 2,5 % abaixo, por falta dos raios) |
| Tubos e dobrados | ArcelorMittal Contagem; Isoeste; Meincol | Massa ou área calculada contra a de catálogo, com tolerância por família |
| Z enrijecido | Solução fechada: A = t × comprimento desenvolvido; simetria de ponto | Contorno, centroide e centro de cisalhamento |
| Tubos helicoidais | ArcelorMittal Projects, fórmula (D − e)·e·0,02466 | Massa calculada (desvio máximo 0,25 %) |
| Séries da NBR 6355 | ABNT NBR 6355:2012, Anexo A, Tabelas A.1 a A.8 (amostra de 69 perfis no repositório; as 470 linhas conferidas fora dele) | A, Ix, Iy, I1, I2, ângulo principal, It, Cw, Xg e x0; Cw dentro de 0,05 % |
| U e I da NBR 15980 | ABNT NBR 15980:2011, Tabelas A.2 e A.3 | Massa calculada contra a da norma, com os raios equivalentes (dentro de 1 %; U de 8 pol. até 2 % abaixo) |
| Trilhos | ABNT NBR 7590:2012, Anexo A, Tabelas A.1 a A.4 e A.7 e eixo neutro das figuras; trapézios por solução fechada | Área (1,3 %), inércia (2 %), módulos do boleto e do patim (2,7 %), eixo neutro (1 mm) |
| Perfil T | Gerdau, lâmina Perfil T Gerdau | Área, Ix, Iy e centroide de três bitolas |
| Séries europeias | EN 10365:2017 e EN 10056-1:2017, área e inércias tabeladas (transcritas da biblioteca de perfis do CYPE 3D), 642 perfis | A dentro de 0,7 %, Ix de 0,5 %, Iy de 0,9 %; J e Cw em amostra de mesas paralelas |
| Tubos Meincol | voestalpine Meincol, Catálogo de Tubos (04/2023), massa por barra de 6 m | Tubos redondos dentro de 0,3 %; quadrados e retangulares entre −11,5 % e +2,5 % (massa impressa é a do tubo redondo de origem) |
| Aço Cearense | Grupo Aço Cearense, Catálogo de Produtos 2026, massa linear impressa | Massa calculada por família (tolerâncias no teste; 14 linhas com massa incoerente puladas) |
| Soldados da NBR 5884 | ABNT NBR 5884:2013, Anexo B, Tabelas B.1 a B.3 (453 perfis) | Massa da designação (até 0,55 kg/m), regra d/bf de cada série e área exata |
| Eletrossoldados da NBR 15279 | Solução fechada A = 2·bf·tf + (d − 2·tf)·tw e massa da designação (41 perfis) | Massa (até 0,55 kg/m), regra d/bf e área exata |
| I monossimétrico e série VSM | Eixos paralelos (Gere, seção 12.5); parede fina aberta (Timoshenko e Gere, Theory of Elastic Stability, seção 5.3); ABNT NBR 5884:2013, Tabela B.4 | A, centroide, Ix, Iy, Zx, J, centro de cisalhamento e Cw por solução fechada; A, d2, Ix, Iy, Wxs, Wxi e Cw de três linhas da norma |
| Aços estruturais | ABNT NBR 7007:2022, Tabela 3; ABNT NBR 8800:2024, item 4.6.2.9 e Anexo A, Tabela A.2 | fy, fu, E, G, ν e peso específico |
| Concreto C20 a C90 | ABNT NBR 6118:2023, itens 8.2.2, 8.2.5, 8.2.8 e 8.2.9; valores da Tabela 8.1 da edição de 2014 | Eci, Ecs, αi, αE por agregado, fct,m, Gc e peso específico |
| Viga de perfil W no solver | Gere, cap. 9 | 5wL⁴/384EI com I calculado pelas cotas do perfil |

## Pórticos especiais de aço do OpenSees (Elkady e Lignos)

Os dez pórticos SMF de https://github.com/amaelkady/OpenSEES_Models_SMF (A. Elkady e D. G. Lignos; GPL-3.0): prédios
arquétipo de Los Angeles com 2 a 20 andares, sem laje composta (B) e com ela (CG), com molas IMK nas vigas e pilares,
elementos de rigidez modificada (n = 10), painel de Krawinkler e coluna inclinada de gravidade. Os `.tcl` foram rodados
no OpenSeesPy 3.8 e registrados; o modelo foi convertido para barras do Reação com a mesma rigidez elemento a elemento
(`tools/opensees-smf`). Teste: `OpenSeesSmfTests`, todos os modos que o `.tcl` calcula (um por andar, 78 no total).

| Pórtico | Barras | T1 OpenSees (s) | T1 Reação (s) | Maior diferença nos modos |
|---|---|---|---|---|
| SMF2B | 98 | 0,90045 | 0,90044 | 0,0002% |
| SMF4B | 202 | 1,43205 | 1,43205 | 0,002% |
| SMF8B | 410 | 1,91346 | 1,91346 | 0,005% |
| SMF12B | 618 | 2,57130 | 2,57130 | 0,007% |
| SMF20B | 1034 | 3,29204 | 3,29200 | 0,032% (modo 13) |
| SMF2CG | 98 | 0,83382 | 0,83382 | 0,0004% |
| SMF4CG | 202 | 1,30960 | 1,30960 | 0,001% |
| SMF8CG | 410 | 1,80267 | 1,80267 | 0,005% |
| SMF12CG | 618 | 2,44015 | 2,44014 | 0,006% |
| SMF20CG | 1034 | 3,18687 | 3,18684 | 0,031% (modo 13) |

A diferença que sobra é da conversão: o original liga nós por molas elásticas de 1e9 (penalidade) e o modelo
convertido usa ligação rígida. Com essas molas a 1e11 o próprio OpenSees dá os períodos do Reação (SMF20B, modo 13:
0,08083 → 0,08081 s), e o modelo convertido remontado no OpenSees confere com o Reação até a quinta casa. A
comparação é elástica (modos); pushover e análise no tempo ficam fora (ver limitacoes.md).

O que a comparação achou na conversão (não no motor): cantos do painel ligados só nas translações são giros
independentes (rótulas), e uma mola IMK de pilar grande (1,1·10⁸) não pode ser confundida com a mola rígida de ligação.

## Exemplos do livro de Gu e Huang (A Practical Guide to OpenSees)

Modelos de https://github.com/OpenSeesXMU/A-practical-guide-to-OpenSees---examples transcritos para o OpenSeesPy 3.8,
que deu as respostas de referência. Teste: `GuHuangOpenSeesTests`. A integração é Newmark com aceleração média nos
dois programas; as diferenças ficam no arredondamento das referências gravadas (7 algarismos).

| Exemplo | O que confere | Maior diferença |
|---|---|---|
| Cap. 2: treliça de três barras, carga estática e El Centro × 3 sem amortecimento (2000 passos) | Deslocamentos e reações estáticos; histórico Ux e Uz do nó livre | 4·10⁻⁷ do pico |
| Seção 4.1: pilar de concreto em balanço, carga axial e Tabas com 2% proporcional à rigidez | Encurtamento, ω1, histórico do topo e do momento na base | 4·10⁻⁷ do pico |
| Seção 4.2: pórtico de concreto de um vão, carga na viga e Tabas | Deslocamentos e reações estáticos, ω1, histórico do topo | 1·10⁻⁷ do pico |
| Cap. 11: duas barras de aço bilineares (Steel01, encruamento de 5%) sob El Centro × 300 | Histórico dos dois nós e da força na barra, com escoamento e descarga | 1·10⁻⁷ do pico |

Observações:

- Seção 4.2: no livro a flexão dos pilares é bilinear (My = 1,47·10⁴ kN·m) e o pico passa o escoamento em 0,2%; a
  referência dinâmica é a do mesmo modelo com a flexão elástica (com o escoamento a resposta muda até 2,6% do pico).
- Cap. 11: o OpenSees começa o histórico no tempo 1,0 em que terminou a parte estática, lê o registro a partir daí e
  parte com aceleração nula; o teste reproduz isso (registro deslocado de 1 s e primeiro ponto zerado).
- Ficaram de fora: seções 4.3 e 4.4 (fibras com Concrete01 sob sismo: o motor não tem análise no tempo com fibras),
  paredes (cap. 5), solo, fluido, ferrovia, peridinâmica, otimização e os capítulos de programação.

## Estudo comparativo com o OpenSeesPy

Placa, P-Delta, flambagem, grandes deslocamentos, histórico no tempo, pushover com fibras e grelhas 3D de até
86 700 gl, nos dois programas: [estudo-opensees.md](estudo-opensees.md).

## Próximos benchmarks

- Casos da AFNOR ainda sem enunciado no acervo (lista na seção dos casos de placas, cascas, sólidos e dinâmica).
- FM-2D (Elkady): os pórticos CBF, EBF e o de concreto saem do gerador em MATLAB (ou do aplicativo web); falta
  exportar os .tcl.

## Soluções fechadas dos recursos não lineares da segunda rodada (ADR 0012, decisões 70 a 77)

| Teste | Referência | Resultado |
|---|---|---|
| `Tangente_nao_simetrica_grande_por_GMRES_coincide_com_LU_denso` | LU denso | erro relativo < 1e-10 |
| `Barra_de_secao_variavel_dividida_em_grandes_deslocamentos` | análise linear da barra variável; oito barras explícitas | 1e-5; 1e-7 |
| `Torcao_nao_linear_em_eixo_biengastado` | equilíbrio e compatibilidade (torção inelástica, Hibbeler, seção 5.10) | 1e-6 em todos os passos |
| `Cortante_nao_linear_em_viga_biengastada` | mesma solução, com G·As e Vu | 0,1% |
| `Fluencia_por_fibra_converge_em_segunda_ordem` | análise linear em etapas, 960 intervalos | 0,017% com 24 intervalos; erro cai ~3,5× ao dobrar |
| `Casca_em_camadas_no_historico_no_tempo` | oscilador elastoplástico sob degrau (Biggs, cap. 2) | 0,003% |
| `Solido_plastico_no_historico_no_tempo` | idem | 0,003% |
| `Casca_em_camadas_com_grandes_deslocamentos` | casca homogênea; arco de círculo com a curvatura da análise de pequenos deslocamentos | 2e-5; 0,1% |
| `Fluencia_e_retracao_de_cascas_com_grandes_deslocamentos` | (1 + φ)·M·L/(E·I) em arco de 2,4 rad; ε_sh·L | 0,04%; exato |
| `Fluencia_e_retracao_de_solidos_com_grandes_deslocamentos` | (1 + φ)·elástico + ε_sh·L; σ = F/A | 0,1%; 0,06% |
| `Puncao_pelo_perimetro_de_controle_na_laje_fissurada` | equilíbrio (reação do pilar menos carga interna) | até 1,2%; 3% entre malhas (o pontual muda 48%) |
| `Cortante_transversal_com_resistencia_limitada` (triângulos) | v_R·b | exato no patamar |
| `Ruptura_por_cortante_regularizada_nao_depende_da_malha` (triângulos) | quadriláteros, 4 e 8 elementos | 87,66 contra 87,67 kN/m |
| `Torcao_nao_linear_em_eixo_biengastado` e `Cortante_nao_linear_em_viga_biengastada` (grandes deslocamentos) | mesmas soluções fechadas | 1e-6 e 0,04% |
| `Casca_em_camadas_em_etapas_com_descarga` | carga numa etapa; descarga elástica θ − ML/EI | 1e-5; 0,035% |
| `Coluna_de_Ziegler_com_forca_parcialmente_seguidora` | Ziegler (1952); Bažant e Cedolin, seção 3.1: P·l/k = [3 − √(9 − 4/(1 − η))]/2 para η ≤ 5/9, sem raiz real para η = 1 | 1e-10; flutter detectado |
| `Flambagem_nao_simetrica_esparsa_igual_a_densa` | iteração inversa densa (mesmo problema, 300 graus) | 1e-7 |
| `Fluencia_e_retracao_de_cascas_com_grandes_deslocamentos` (em camadas) | giro (1 + φ)·θ0 | 2e-5 |
| `Fluencia_de_casca_em_camadas_com_aco_redistribui` | duas barras em paralelo, análise linear em etapas (960 intervalos) | 0,002% |
| `Fissura_fixa_no_cisalhamento_puro` | Rots e Blaauwendraad (1989): tensões no eixo da fissura a 45°, retenção β | 1e-9 |
| `Fissura_fixa_no_tirante_regularizada` (h = 0,1 e 0,05 m) | faixa de fissura: u = Lσ/E + 2Gf/ft·(1 − σ/ft) | 0,2%; malhas iguais |
| `Elemento_em_forcas_elastico_igual_a_viga_de_Timoshenko` (3, 5 e 7 pontos) | balanço espacial: P·L³/(3EI) + P·L/(G·As), P·L²/(2EI), N·L/(EA) | 1e-9 |
| `Rotula_de_comprimento_fisico_no_elemento_em_forcas` (lp = 0,1 e 0,2 m) | Scott e Fenves (2006): δ = M·L²/(3EI) + lp·L·(κ − M/EI), M(κ) da seção da rótula com história | 0,1% do pico em toda a curva |
| `Fissura_girante_no_teste_de_Willam` | Willam, Pramono e Sture (1987); Rots e Blaauwendraad (1989): tensões principais = lei uniaxial das deformações principais, coaxiais; fixa com β = 0,2 trava acima de ft | 1e-6·ft; 2996 contra 3232 kPa |
| `Esmagamento_regularizado_na_fissura_girante` (h = 0,1 e 0,05 m) | faixa de esmagamento: u = (L − h)·ε_s(σ) + h·ε_c0·σ/fc + 2Gc/fc·(1 − σ/fc) | 0,2% |

## Auditoria técnica de 02/12/2026 (`AuditTests`)

| Teste | Referência | Tolerância |
|---|---|---|
| `Subespacos_conferem_residuo_e_recusam_nao_convergido` | autovalores fechados de tridiag(−1, 2, −1), n = 700 (Strang, seção 1.5); resíduo de cada par | 1e-8; 1e-6 |
| `Achado03_Poisson_negativo_admissivel` | tração uniaxial com ν = −0,3: alongamento σ/E e engorda lateral −ν·σ/E (Timoshenko e Goodier) | 1e-9 |
| `Achado04_segunda_ordem_preserva_o_mecanismo` | balanço com 1,5·Pcr, Pcr = π²EI/(4L²) | exceção interna preservada |
| `Achado05_jacobiano_dos_solidos_em_todos_os_pontos` | cubo (razão 1), hexaedro invertido num canto com volume positivo, tetraedro de 10 nós com nó de meio de aresta além de 1/4 | sinal |
| `Achado06_jacobiano_das_cascas_nos_cantos` | quadrado (razão 1) e quadrilátero côncavo de área positiva | sinal |
| `Achados07a10_entradas_da_dinamica` | interpolação linear das funções e do espectro; durações múltiplas e não múltiplas | 1e-9 |
| `Achado11_cargas_nao_finitas_recusadas` | NaN e ±∞ em cada família de carga | recusa |
| `Achado12_face_curva_do_tetraedro_quadratico` | resultante da pressão = ½·∮ x × dx no contorno quadrático; área da face curva por 400² subtriângulos | 1e-12; 2e-4 |
| `Achados13e14_recuperacao_nodal_por_grupo` | Nx = E·t·ε e σ = E·ε de cada lado da interface (cascas e sólidos) | 1e-6 |
| `Achado15_condicao_inicial_nos_graus_sem_massa` | momento súbito com giro sem massa: u = u_st·(1 − cos ωt), u_st = M·L²/(2EI) (Chopra, caps. 4 e 9); giro inicial M·L/(4EI) | 0,1% (0,023%; antes 0,81%) |
| `Achado16_pivo_nulo_nao_e_ressonancia` | duas massas em série em Ω² = k/m: K − Ω²M = [0 −k; −k 0], u_meio = −F/k, u_ponta = 0 | 1e-9 |
| `Itens16e39_validacao_pelos_parametros_usados` | casca só ortotrópica aceita; seção variável sem Iz na ponta recusada | recusa |
| `Itens19a35_dominios_das_leis` | domínios das leis (fibras, ligações, sólidos, fluência, camadas) | recusa |
| `Item23_ligacao_ve_recalque_do_apoio` | mola e treliça em série sob recalque δ: u = k·δ/(k + k_b), força k·(u − δ) | 1e-9 |
| `Item25_superficie_de_influencia_com_troca_de_sinal` | triângulo (1, −1, −1): A/12 e −5A/12; quadrado com v = x − 0,5: ±1/8 | 1e-12 |
| `Item26_pushover_parcial_avisa` | exemplo 1-026 do SAP2000 com um evento só | aviso |
| `Item31_carga_sem_funcao_do_tempo_e_constante` | degrau: u = (F/k)·(1 − cos ωt) (Chopra, cap. 4); histórico com ligações igual ao direto | 1e-9; 1e-6 |
| `Item37_grau_de_controle_sem_resposta` | Ux da ponta de balanço sob carga transversal | recusa |
| `Item38_escala_de_momentos_separada` | resíduo de momento 10⁻³ com forças 10⁶ e escala de momentos 10 | recusa |

## Ponte OpenSees: os mesmos modelos nos dois motores (`Reacao.OpenSees.Tests`)

Modelos do Reação exportados pela ponte (ADR 0080) e resolvidos no OpenSeesPy 3.8.0.0, comparados com o motor próprio. Tolerância: fração do maior valor da grandeza na análise. Testes da categoria `OpenSees`, pulados sem o OpenSeesPy.

| Caso | Recursos | Resultado |
| --- | --- | --- |
| Pórtico plano com cargas de barra | Uniforme global e local, projetada, concentrada, uniforme em trecho, peso próprio | Deslocamentos, reações e esforços nas pontas iguais em 10⁻⁹ |
| Rótulas e treliça no plano; treliça espacial | Liberação de momento, treliça com peso próprio, rotações travadas | 10⁻⁹ |
| Ligações semirrígidas, plano e espaço | Molas My e Mz nas pontas, barra inclinada com giro | 10⁻⁹ |
| Trechos rígidos; molas e recalques; cortante (Timoshenko); pórtico espacial com fatores de rigidez; diafragma, igualdade e corpo rígido | — | 10⁻⁹ |
| 2ª ordem, pilar em balanço com P = 0,5·Pcr (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 1: δ = 0,071506 m) | P-Delta | 1 elemento: Reação 0,071259, OpenSees 0,061145 (diferença esperada, catálogo "segunda-ordem"); 8 elementos: 0,071506 e 0,071279 |
| 2ª ordem em treliça | Rigidez geométrica da corda | 10⁻⁷ |
| Modal: pórticos planos e espaciais, treliça, diafragma | Massa concentrada e consistente, massas nos nós | Períodos e formas (1 − MAC) em 10⁻⁸ |
| Modal: balanço de perfil aberto com massa consistente | Inércia de torção | Flexão igual (78,435 e 135,853 rad/s); 1º modo de torção do Reação a 75,80 rad/s (exato 75,32), fora da faixa no OpenSees (catálogo "massa") |
| Dez pórticos SMF de Elkady e Lignos, pela ponte | Rótulas, molas, trechos rígidos, treliças, igualdades de Ux, massas por andar | Formas em 10⁻⁹; períodos em 10⁻⁵ (10⁻⁷ do 2º modo em diante); contra os autovalores do modelo .tcl original, 0,02% e 0,05% |
| Gu e Huang, cap. 2 e seções 4.1 e 4.2, pela ponte | Estática e 1º modo | 10⁻⁹ entre os motores; 10⁻⁶ contra o registro do livro |

O que a comparação achou está em [opensees/README.md](opensees/README.md).

## Barra com mísulas (ADR 00192)

Fonte: Hibbeler, Análise das Estruturas, 8ª ed., Tabela 13.1 (mísulas retas, largura constante), p. 392, tirada do Handbook of Frame Constants da PCA. Teste `HaunchedMemberTests.Constantes_da_tabela_de_misulas_retas_do_Hibbeler`, barra única com seções intermediárias e lei cúbica da inércia.

| Caso | Grandezas | Tabela | Reação | Desvio máximo |
|---|---|---|---|---|
| a_A = a_B = 0,3, r_A = r_B = 1,0 | C, k, MEF uniforme, MEF de carga no meio | 0,705; 10,85; 0,1034; 0,1640 | 0,7052; 10,855; 0,10339; 0,16400 | 0,04% |
| a_A = 0,3, a_B = 0,2, r_A = r_B = 1,0 | C_AB, C_BA, k_AB, k_BA, MEF uniforme em A e B | 0,622; 0,748; 10,06; 8,37; 0,1089; 0,0942 | 0,6225; 0,7480; 10,064; 8,375; 0,10887; 0,09422 | 0,07% |

O Exemplo 13.1 do livro usa mísulas parabólicas (Tabela 13.2), que a lei de inércia do motor não reproduz numa barra só; não foi usado.

## Vento: exemplos resolvidos de livro (NBR 6123, `WindTextbookTests`)

Galpões de livro refeitos de ponta a ponta: gerador de casos (q, Ce, Cpi nos panos), carga que os panos levam às barras
e, na treliça, os esforços. Os livros usam a edição de 1988; o gerador roda com a de 2023 (os dados de 1988 do Reação
não têm telhados), e para estes dois galpões os Cpe de paredes e telhado coincidem nas duas edições. A diferença que
sobra está no q e vem de escolha do livro.

| Exemplo | O que se compara | Livro | Reação | Diferença |
|---|---|---|---|---|
| Pinheiro, *Estruturas Metálicas*, 2ª ed., cap. 11 (galpão 30 × 20 m, 15°, Manaus) | Carga no pilar de barlavento do pórtico intermediário, Cpi +0,2 | 0,91 kN/m | 0,97 kN/m | +6%: o livro usa S2 = 0,72 abaixo de 3 m; a de 2023 não deixa S2 cair abaixo do de 5 m |
| idem | Águas, Cpi +0,2 e −0,3 (Ce − Cpi = 1,2; 0,6; 0,7; 0,1) | 2,74 / 1,37 / 1,60 / 0,23 kN/m | 2,58 / 1,29 / 1,50 / 0,21 kN/m | −5,7%: o livro toma q a 10 m; o Reação, na cumeeira (7,68 m) |
| idem | Resultante vertical no pórtico, Cpi +0,2 | 41,10 kN | 38,70 kN | −5,7%, idem |
| Calil e Molina (eds.), *Coberturas em Estruturas de Madeira*, PINI, 2010, cap. 2 (treliça Howe de 12 m) | Esforços nas 29 barras, VENTO 01, com as cargas nodais do livro | Tabela 2.5 | até 0,6% | só arredondamento das cargas |
| idem | Sucção nas águas e esforços com o vento do Reação (Cpi +0,1) | q = 0,434 kN/m² (S2 = 0,80) | q = 0,424 kN/m² (S2 = 0,791 na cumeeira) | −2,2% em tudo, na razão do q |

Achado: a treliça de Calil e Molina mostrou um erro do gerador. A altura h das Tabelas 6 a 8 era o ponto mais alto das
paredes, e o oitão sobe até a cumeeira; com h = 6,61 m em vez de 5 m o galpão passava para h/b > 1/2 e a água de
sotavento recebia −0,6 em vez de −0,4. Agora h é o topo horizontal mais alto das paredes.

Não refeitos: Pinheiro, cap. 12 (shed, tabela de coeficientes ilegível no PDF), Pfeil & Pfeil 8.7.1 (o livro já dá
o q pronto) e os exemplos de casca e cúpula da PINI (sem os dados do S2). Edifício alto e cobertura isolada resolvidos
não há nos livros do acervo.

## Vento: galpão de duas águas da PUC Goiás (`WindShedPucTests`)

Fonte: SOUZA, L. A. F. *Determinação de pressão de vento em galpões não isolados*. Monografia, PUC Goiás, 2022,
Tabelas 3.4 e 3.5 (p. 29–30), pela edição de 1988. Galpão de 30 × 20 m e 8 m de altura, com inclinações de 10 %, 15 % e
20 % (θ = 5,71°, 8,53° e 11,31°), que caem entre as linhas da tabela. Os Cpe das paredes (A1 −0,8, A2 −0,5,
A3 −0,35 interpolado, 0,7/−0,4 a 0° e a 90°) e os Ce do telhado interpolados em θ (EF −0,94/−1,11/−1,15,
FH −0,43/−0,54/−0,60, GH −0,4, EG −0,8) batem com o Reação nas duas casas do trabalho.

## Vento dinâmico: edifício alto resolvido (NBR 6123, `WindTallBuildingTests`)

Fonte: SANTOS, R. M. P. *Análise estrutural de um edifício de múltiplos pavimentos considerando a ação do vento via
método estático, simplificado e discreto conforme NBR 6123*. TCC, UTFPR Campo Mourão, 2019, Tabelas 12 (p. 72) e 14
(p. 74), no repositório RIUT da UTFPR. Edifício de 21 pavimentos (h = 79,8 m), V0 = 45 m/s, Categoria IV, Ca = 1,4,
f1 = 0,27 Hz, ζ = 2 %. O trabalho usa a edição de 1988.

| Grandeza | TCC | Reação | Diferença |
|---|---|---|---|
| q(z) do modelo contínuo simplificado (9.3.2), 21 cotas | 217,53 a 1802,81 N/m² | idem | menos de 0,05 % |
| Força média do modelo discreto (9.4.3), 21 cotas | 23,18 a 91,98 kN | idem | menos de 0,05 % |
| Força flutuante do modelo discreto | 3,08 a 101,92 kN | idem | até 4 % nos andares de baixo (forma modal com duas casas no TCC) |
| Força total, 0° | 2611,1 kN | a menos de 0,5 % | nenhuma |

O teste usa o ξ = 1,53 do TCC para comparar só o cálculo; a fórmula de q(z), p e bm (Tabela 32) não mudaram de 1988 para
2023. Com as mesmas entradas, a Figura 23 b) da 2023 dá ξ perto de 3,6, e o Reação usa esse valor. A figura de 1988 não
foi conferida (fora do acervo), então não se sabe se a diferença vem da mudança de edição ou de uma leitura errada no TCC.
Não há pressões por zona nem aberturas no exemplo.

## Ponte OpenFOAM: prisma contra a NBR 6123:2023 (F.4, ADR 0230)

Prisma de 40 × 20 × 6 m, cobertura plana, um pano por zona das Tabelas 6 e 7 da NBR 6123:2023 (h/b = 0,3, a/b = 2),
categoria III, V0 = 30 m/s. Ce da norma pelo gerador do 5.1c (Cpi = 0); Cp do OpenFOAM v2506 pela ponte, malha grossa
(H/4 com refino nível 2 na superfície), RANS k-ω SST, média das últimas 200 de 1000 iterações. Teste:
`Nbr6123BenchmarkTests` (categoria `OpenFoamValidacao`, ~15 min por direção). Critério: mesmo sinal em todas as
zonas, barlavento com Cp ≥ Ce − 0,05 e as demais zonas a até 0,35 do Ce.

| Vento | Zona (Tabela 6 ou 7) | Ce da norma | Cp do OpenFOAM |
| --- | --- | --- | --- |
| 0° (ao longo de a) | Barlavento (oitão) | +0,7 | +0,86 |
| 0° | Sotavento | −0,3 | −0,20 |
| 0° | A1/B1 (x ≤ 10 m) | −0,8 | −0,78 |
| 0° | A2/B2 (até a/2) | −0,4 | −0,37 |
| 0° | A3/B3 | −0,2 | −0,08 |
| 0° | Cobertura E/G | −0,8 | −0,82 |
| 0° | Cobertura F/H | −0,4 | −0,42 |
| 0° | Cobertura I/J | −0,2 | −0,10 |
| 90° (ao longo de b) | Barlavento (três panos) | +0,7 | +0,90; +1,09; +0,99 |
| 90° | Sotavento (três panos) | −0,5 | −0,47; −0,39; −0,43 |
| 90° | C1/D1 (y ≤ 10 m) | −0,9 | −0,84 |
| 90° | C2/D2 | −0,5 | −0,65 |
| 90° | Cobertura, metade a barlavento (E/F/I) | −0,8 | −0,83; −0,80; −0,81 |
| 90° | Cobertura, metade a sotavento (G/H/J) | −0,4 | −0,66; −0,71; −0,68 |

O que mostra: as zonas de sucção perto das quinas (A1, E/G, F/H, C1) batem com a norma a 0,06; a barlavento o
OpenFOAM dá de 0,15 a 0,4 a mais que o Ce médio (a favor da segurança); nas zonas de esteira (A3, I/J, sotavento)
dá menos sucção, como se espera de RANS permanente; a 90° a metade de sotavento da cobertura sai com sucção maior que
a da Tabela 7. O resultado a 0° ficou marcado como ainda variando em quatro zonas (até 0,026 entre as metades da
janela). Ensaios de túnel publicados (cubo de Silsoe, base TPU) ficam para quando houver os dados à mão.

### Estudo de malha (F.4, parte 2)

Mesmo prisma a 0°, OpenFOAM v2506 em paralelo (4 núcleos), com as iterações padrão de cada malha (22/12/2026). A malha
grossa tem o fundo H/4 e refino 2 na superfície (cerca de 190 mil células); a média tem o fundo H/6 e refino 3
(1,19 milhão de células).

| Zona | Ce da norma | Grossa (500 iterações, 2 min 47 s) | Média (800 iterações, 23 min) | Diferença |
| --- | --- | --- | --- | --- |
| Barlavento | +0,7 | +0,86 | +0,87 | 0,01 |
| Sotavento | −0,3 | −0,20 | −0,19/−0,20 | 0,01 |
| A1/B1 | −0,8 | −0,78 | −0,80/−0,81 | 0,03 |
| A2/B2 | −0,4 | −0,37/−0,36 | −0,35 | 0,02 |
| A3/B3 | −0,2 | −0,08 | −0,07 | 0,01 |
| Cobertura E/G | −0,8 | −0,81/−0,82 | −0,81/−0,82 | 0,00 |
| Cobertura F/H | −0,4 | −0,42 | −0,44 | 0,02 |
| Cobertura I/J | −0,2 | −0,10 | −0,10 | 0,00 |

O Cp médio por zona muda até 0,03 da grossa para a média. Por isso a grossa ficou como padrão da tela; a média serve
para confirmar. As diferenças para a norma (barlavento acima, menos sucção na esteira) são do modelo RANS e não da
malha. A grossa saiu marcada como ainda variando nas zonas A2/B2, por uma oscilação lenta de ±0,02 em torno de
−0,36 com período de cerca de 150 iterações. Isso levou a tolerância de estabilidade do Cp a 0,03, a mesma ordem da
diferença entre as malhas.

### Galpão em L (planta côncava)

Galpão de 6 m de altura em L: 40 × 20 m menos o canto 20 × 10 m (x ≥ 20, y ≥ 10). Uma parede por pano e a
cobertura plana inteira num pano só (côncavo, triangulado por recorte de orelhas). Malha grossa, OpenFOAM v2506 em 4
núcleos (22/12/2026): 2 min 48 s a 0° e 4 min 55 s a 90°, as duas estáveis. Ce pelo gerador do 5.1c, que trata a
planta em L pelo retângulo envolvente (ADR 0120, decisão 11). Teste: `Nbr6123BenchmarkTests` com `"L"`.

| Pano | Ce a 0° | Cp a 0° | Ce a 90° | Cp a 90° |
| --- | --- | --- | --- | --- |
| y = 0 (40 m) | −0,40 | −0,30 | +0,70 | +0,99 |
| x = 40 (10 m) | −0,30 | −0,12 | −0,90 | −0,69 |
| y = 10, dentro do recorte | −0,20 | −0,15 | −0,50 | −0,47 |
| x = 20, dentro do recorte | −0,30 | −0,21 | −0,50 | −0,63 |
| y = 20 | −0,60 | −0,61 | −0,50 | −0,46 |
| x = 0 (oitão) | +0,70 | +0,85 | −0,70 | −0,78 |
| Cobertura (média) | −0,47 | −0,45 | −0,67 | −0,82 |

Todos os panos têm o mesmo sinal da norma e passam no critério do prisma. As faces dentro do recorte, que o
retângulo envolvente não enxerga, ficam a até 0,13 do Ce. A 90° a cobertura em L sai com sucção média 0,15 maior que
a do gerador. Nesse caso o gerador fica contra a segurança, e vale conferir pelo túnel virtual.

### Plantas em T e U e telhados múltiplos

Mesmo procedimento do L (malha grossa, v2506, 4 núcleos, 22/12/2026; 9 rodadas em 38 min, entre 2 min 40 s e
7 min cada). Modelos em `Nbr6123BenchmarkTests`: `TPlan` (barra 40 × 10 m e haste 10 × 20 m), `UPlan` (40 × 20 m
com pátio 20 × 12 m aberto para +y), ambos de 6 m com cobertura plana; `MultiSpan` com três tramos de 10 m num
galpão de 30 × 20 m, calha a 6 m e cumeeira a 8 m, em duas águas (Tabela 10, θ = 21,8°) ou shed com face vertical
(Tabela 12, θ = 11,3°), fechado pelos oitões recortados. O gerador reconheceu os dois telhados múltiplos. Todas as
rodadas saíram estáveis, menos a do U a 90°, em que as pontas dos braços oscilam (σ = 0,21).

A tabela traz só os panos em que o OpenFOAM dá carga mais desfavorável que o gerador, por mais de 0,1. Nos demais
panos a diferença fica abaixo de 0,15, ou o OpenFOAM dá menos sucção que a norma.

| Forma e vento | Pano | Ce do gerador | Cp do OpenFOAM |
| --- | --- | --- | --- |
| T, 0° | Parede y = 10 entre o oitão e a haste (olha para +y) | −0,70 | +0,21 |
| T, 90° | Paredes laterais da haste e pontas da barra | −0,40 a −0,43 | −0,59 a −0,60 |
| U, 0° | Face interna do pátio em x = 30 (olha para o vento) | +0,70 | −0,20 |
| U, 0° | Face interna do pátio em x = 10 | −0,30 | −0,44 |
| U, 90° | Cobertura | −0,65 | −0,82 |
| Duas águas, 90° (ao longo das cumeeiras) | As seis águas | −0,49 | −0,63 a −0,68 |
| Shed, 0° (vento subindo as águas) | 1ª e 2ª águas | −0,20; −0,10 | −0,60; −0,30 |
| Shed, 90° | As três águas | −0,49 | −0,58 a −0,63 |
| Shed, 180° (vento contra as faces verticais) | Face vertical x = 10 | +0,17 | −0,41 |
| Shed, 180° | 2ª água; face x = 20; 3ª água | −0,20; −0,53; −0,63 | −0,56; −0,78; −0,78 |

Nas plantas côncavas, o retângulo envolvente erra o canto reentrante. A face que ele trata como barlavento ou zona
A1 pode estar abrigada (U, 0°) ou receber estagnação (T, 0°), e aí o sinal se inverte. Nos telhados múltiplos, o
gerador não aplica os Cpe médios das bordas (hachuras das Tabelas 10 a 12). Isso explica parte da sucção maior
pelo CFD, sobretudo com o vento ao longo das cumeeiras. RANS permanente costuma subestimar a sucção nas
separações, então a sucção real tende a ser ainda maior. Já a malha mudou o Cp em até 0,03 no estudo do prisma. Para essas formas, o túnel virtual é a referência a usar. As rodadas desta seção usaram 500 iterações na malha grossa; desde 22/12 o padrão é 300 (openfoam/README.md), e o Cp muda até 0,01.

#### Sensibilidade à malha e ao modelo de turbulência

Os panos contra a segurança a 0° foram rodados de novo na malha média (k-ω SST, de 1,2 a 1,6 milhão de células,
800 iterações, de 13 a 38 min) e com k-ε realizável na malha grossa, com ε = Cμ·k·ω na entrada e função de parede de
ε (22/12/2026).

| Pano | Ce do gerador | SST, grossa | SST, média | k-ε realizável, grossa |
| --- | --- | --- | --- | --- |
| T: parede no canto reentrante | −0,70 | +0,21 | +0,18 | +0,22 |
| U: face do pátio voltada para o vento | +0,70 | −0,20 | −0,19 | +0,03 |
| U: face do pátio em x = 10 | −0,30 | −0,44 | −0,45 | −0,26 |
| Shed: 1ª água | −0,20 | −0,60 | −0,65 | −0,51 |
| Shed: 2ª água | −0,10 | −0,30 | −0,24 | −0,27 |

A malha muda o Cp em até 0,06 e o modelo de turbulência em até 0,23 (na face do pátio do U). O canto reentrante do T
e as águas do shed saem contra a segurança nas três rodadas. A face do pátio do U fica sempre bem abaixo do +0,70 da
tabela. A face x = 10 do U depende do modelo e não sustenta conclusão.

### Platibanda e marquise (panos soltos)

Modelo `WithParapetOrCanopy` em `Nbr6123BenchmarkTests`: prisma 40 × 20 × 6 m com platibanda de 1 m nos quatro lados,
ou com marquise de 20 × 3 m a 4 m de altura na face y = 0. O túnel reconhece esses panos como soltos (ar dos dois
lados), dá a eles espessura na malha e tira o Cp líquido, frente menos verso (openfoam/README.md). Rodadas na malha
grossa (300 iterações) e média (800 iterações), v2506, 4 núcleos, 22/12/2026, todas estáveis. Platibanda: 1 min 31 s
e 17 min; marquise: 3 min e 31 min. A carga é a força líquida sobre q(h), no sentido do vento para a platibanda e para
cima para a marquise.

| Pano | Gerador | Grossa | Média |
| --- | --- | --- | --- |
| Platibanda de barlavento (0°) | 1,20 (muro, Tabela 23) | 1,22 | 1,21 |
| Platibanda de sotavento (0°) | 1,20 (sem abrigo) | 0,34 | 0,40 |
| Platibandas paralelas ao vento | 0 | 0,03 | 0,01 |
| Marquise, vento de frente (90°) | 1,50 para cima (beiral, Nota 1 da Tabela 7) | 1,34 | 1,24 |

A platibanda de barlavento bate com a força de muro da norma. Na de sotavento, a norma fica a favor da segurança. A
marquise não tem coeficiente na norma; o gerador a trata como beiral, e o túnel dá de 10 a 17 % menos. Nenhuma
diferença contra a segurança nas duas malhas. Antes da espessura, a superfície sem volume dava o Cp de um lado só
(marquise 0,56 e platibanda de barlavento −0,18, sem sentido físico).

### Cumeeira paralela ao lado menor

A Tabela 7 pede a cumeeira ao longo do lado maior. Com ela no lado menor, o gerador aplica a tabela com as zonas
pelo vão e pela cumeeira e avisa (ADR 0120, PR #790). Modelos em `RidgeShortSideTests.Gable`: duas águas com θ = 10°,
beiral a 6 m, cumeeira × vão de 20 × 30, 20 × 40 e 15 × 45 m. As águas são divididas nas bordas das zonas do
gerador a 0° (x da Tabela 7 e a/2). Malhas grossa (de 1 a 2 min por rodada) e média (de 10 a 20 min), v2506,
4 núcleos, 22/12/2026, todas estáveis. Ce do gerador antes da correção; Cp do túnel, grossa / média.

| Planta, vento | Zona | Ce do gerador | Cp do OpenFOAM |
| --- | --- | --- | --- |
| 20 × 30, 0° (ao longo da cumeeira) | EG (até x = 10 m) | −0,80 | −0,67 / −0,68 |
| 20 × 30, 0° | IJ (metade de trás) | −0,40 | −0,57 / −0,58 |
| 20 × 40, 0° | EG | −0,80 | −0,61 a −0,63 / −0,63 a −0,65 |
| 20 × 40, 0° | IJ | −0,20 | −0,56 / −0,59 |
| 15 × 45, 0° | EG | −0,80 | −0,60 a −0,63 / −0,60 a −0,63 |
| 15 × 45, 0° | IJ | −0,20 | −0,63 / −0,64 |
| As três, 0° | Oitão de barlavento | +0,70 | +0,78 a +0,80 |
| 20 × 30, 90° (perpendicular) | Água de barlavento (EFI) | −1,20 | −0,57 / −0,55 |
| 20 × 40, 90° | EFI | −1,20 | −0,44 / −0,42 |
| 15 × 45, 90° | EFI | −1,20 | −0,31 a −0,33 / −0,31 a −0,33 |
| As três, 90° | Água de sotavento (GHJ) | −0,40 | −0,21 a −0,30 |

Com o vento ao longo de uma cumeeira curta, o escoamento separado no oitão não se recola, e a sucção fica quase
uniforme na água inteira (de −0,56 a −0,68). A zona IJ da tabela sai contra a segurança nas três plantas e nas duas
malhas. As demais zonas e as paredes ficam a favor, exceto o oitão de barlavento, com o mesmo excesso de pressão do
prisma. Com esse resultado, a frente Vento ajustou o gerador: com a cumeeira no lado menor e o vento ao longo
dela, a água inteira leva o Ce da faixa EG (−0,8 com θ = 10°), e o aviso cita estes números.

### Duas naves, lanternim, cobertura isolada e galpão aberto

Modelos em `GalpaoEdgeCaseModels` e `Nbr6123BenchmarkTests.MultiSpan(shed, 2)`. Rodadas na malha grossa (16, de 1 a
4 min cada) e na média, só nos casos com divergência contra a segurança acima de 0,1. Feitas com v2506, 4 núcleos,
22/12/2026, todas estáveis. Os valores vêm como grossa / média.

- **Duas naves de duas águas** (20 × 20 m, calha a 6 m, cumeeira a 8 m, Tabela 10):

| Vento | Pano | Ce do gerador | Cp do OpenFOAM |
| --- | --- | --- | --- |
| 0° | 1ª água da 2ª nave | −0,28 | −0,48 / −0,53 |
| 90° | As quatro águas | −0,49 | −0,59 a −0,61 / −0,60 a −0,64 |

- **Shed de duas naves:** o gerador não reconhecia o telhado múltiplo (pedia três águas inclinadas). A face vertical do meio ficava sem carga, e a da ponta virava platibanda. A frente Vento corrigiu a triagem.
- **Lanternim** (40 × 20 m, θ = 10°, lanternim de 4 m com faces de 1,5 m): a face de barlavento do lanternim fica com −0,14 contra −1,20 da tabela. A 90°, a água de sotavento do lanternim dá −0,47 / −0,54 contra −0,40; as demais águas de sotavento dão −0,40 a −0,46 / −0,40 a −0,41. A 0°, tudo fica a favor da segurança: águas −0,35 / −0,35 contra −0,45, oitões +0,72 / +0,73 contra +0,70 e −0,14 / −0,14 contra −0,30. No lanternim a malha mexe até 0,38 (faces de 1,5 m com poucas células na grossa), então vale a média. A frente Vento não mudou o coeficiente: o aviso do lanternim cita o −0,54 e sugere o túnel (ADR 0120, decisão 23).
- **Cobertura isolada** (20 × 10 m, beiral a 5 m, θ = 10°, vento a 90°). O túnel dá a carga líquida para cima sobre q; a tabela dá a envoltória dos carregamentos 1 e 2.

| Cobertura | Água | Tabela 24 ou 25 | OpenFOAM |
| --- | --- | --- | --- |
| Duas águas, livre | Barlavento | −1,02 a +0,63 | +0,06 / +0,01 |
| Duas águas, livre | Sotavento | −0,03 a +1,00 | +0,49 / +0,50 |
| Duas águas, bloco 20 × 4 × 3,5 m embaixo, a sotavento | Barlavento | −1,02 a +0,63 | +1,29 / +1,20 |
| Duas águas, com o bloco | Sotavento | −0,03 a +1,00 | +0,75 / +0,61 |
| Uma água, livre (90° e 270°) | Inteira | ±1,09 | ±0,61 |
| Uma água, com o bloco | Inteira | ±1,09 | −0,33 e +0,46 |

- **Galpão 40 × 20 × 6 m com o oitão x = 0 aberto.** No gerador, a abertura dominante (6.3.2.2) é tratada com razão 6. No túnel, o oitão sai do modelo, e os demais panos têm Cp líquido (fora menos dentro):

| Vento | Pano | Ce − Cpi do gerador | Cp líquido do OpenFOAM |
| --- | --- | --- | --- |
| 0° (entrando) | Laterais e cobertura | −1,20 | −1,34 a −1,38 / −1,31 a −1,36 |
| 0° | Oitão do fundo | −1,10 | −1,16 / −1,20 |
| 90° | Parede de barlavento | +1,60 | +1,73 / +1,78 |
| 180° (saindo) | Todos | −0,10 e +1,00 | −0,12 a −0,15 e +0,98 |

A frente Vento ajustou o gerador e registrou a decisão na ADR 0120, decisão 20:
- no telhado múltiplo simétrico, a água de barlavento das naves seguintes leva ao menos o Ce de b\*, e a faixa b3 sobe para b2 a 90°;
- o oitão aberto com razão ≥ 6 ganha aviso, porque o Cpi 0,8 já é o teto da norma;
- toda cobertura isolada ganha aviso de obstrução, com os números do bloco.

Com a malha média do oitão aberto a 90°, o João escolheu ajustar o gerador. A abertura dominante em alta sucção, com
razão ≥ 6, passa a usar Cpi −1,1 (ADR 0120, decisão 21).

### Edificação vizinha contra o fator de vizinhança (6.4.4)

O modelo é o prisma 40 × 20 × 6 m (`Nbr6123BenchmarkTests.Prism`), com um vizinho igual ao lado (+Y). O vento a 0°
corre pelo vão. O vizinho entra no túnel como bloco sem Cp (formato 41). Com afastamento s = 6 m, o gerador dá
fv = 1,3 nas paredes voltadas para o vizinho e 1,3 na cobertura; com s = 20 m, dá 1,24 na cobertura. Os valores vêm
como grossa / média, contra Ce·fv do gerador; v2506, 4 núcleos, 22/12/2026.

| Afastamento | Pano | Ce·fv do gerador | Cp do OpenFOAM | Sem vizinho |
| --- | --- | --- | --- | --- |
| 6 m | Parede voltada para o vizinho, faixa A1 | −1,04 | −1,06 / −1,11 | −0,76 |
| 6 m | Parede voltada para o vizinho, faixa A2 | −0,52 | −0,63 / −0,60 | −0,37 |
| 6 m | Parede voltada para o vizinho, faixa A3 | −0,26 | −0,27 / −0,28 | −0,08 |
| 6 m | Parede do outro lado, faixa A1 (sem fv) | −0,80 | −0,93 / −0,96 | −0,77 |
| 6 m | Cobertura, faixa 1 | −1,04 | −0,98 / −1,04 | |
| 6 m | Cobertura, faixa 2 | −0,52 | −0,61 / −0,58 | |
| 20 m | Paredes e cobertura | Ce·fv | coberto (só na grossa) | |

O vizinho acelera o escoamento dos dois lados, não só no vão. A parede do outro lado passou do gerador por 0,16, contra
a segurança; a frente Vento passou a aplicar o fv nela também (ADR 0120, decisão 22). As faixas A2 e a cobertura ficam
até 0,11 acima, perto da tolerância de malha, e foram mantidas.

### Cubo de Silsoe em escala real (F.4, parte 2b)

Único valor aberto e citável encontrado: Gough et al., "Evaluating single-sided natural ventilation models against
full-scale idealised measurements: Impact of wind direction and turbulence", J. Wind Eng. Ind. Aerodyn. 191 (2019),
seção 4.3, com licença CC BY 4.0. Na face de barlavento do cubo de 6 m, com o vento normal a ela, o Cp médio na
linha central é 0,85, com q na altura do cubo. A dispersão dos dados vai de 0,6 a 1,3, e a dispersão entre estudos é
de cerca de 0,2. Os artigos de Richards e Hoxey e a base TPU não têm licença aberta. O conjunto de dados da
Universidade de Reading está marcado como aberto, mas sem licença declarada, e não foi usado.

Modelo: cubo de 6 m com a face de barlavento em 3 × 3 panos de 2 m, categoria I (z0 = 0,005 m; no local, de 0,006 a
0,01 m), malha média, v2506, 5 min 55 s (22/12/2026). Teste: `SilsoeCubeTests`.

| Linha central da face de barlavento | Cp do OpenFOAM |
| --- | --- |
| Faixa de baixo (0 a 2 m) | +0,98 |
| Meio (2 a 4 m) | +1,02 |
| Faixa de cima (4 a 6 m) | +0,79 |

No meio da face, o OpenFOAM dá 0,17 a mais que o ensaio (0,85), dentro da faixa medida. É o mesmo sentido do prisma,
em que o barlavento ficou acima da Tabela 6 (a favor da segurança). Uma causa provável é o perfil da entrada, que se
deforma no terreno liso até chegar à edificação (limitacoes.md, "Perfil não homogêneo no terreno"). O critério
inicial (até 0,15 do ensaio) falhou por 0,02. O critério do teste ficou em não ficar abaixo do ensaio por mais de
0,05 nem acima por mais de 0,2, a dispersão entre estudos.
### Parada antecipada do solver (25/12/2026)

O solver para quando o Cp de todos os panos estabiliza: depois de 100 iterações, o erro da média tem de estar em até
0,03 e a média da janela pode ter mudado no máximo 0,01 desde um quarto das iterações atrás (`OpenFoamRunner.CanStop`).
Os testes estão em `EarlyStopTests`, com as histórias do Cp gravadas em `tests/Reacao.OpenFoam.Tests/Data/ParadaAntecipada`.

| Caso (v2506, 4 núcleos) | Parou em | Maior diferença de Cp contra a rodada inteira | Tempo |
| --- | --- | --- | --- |
| Galpão de exemplo, malha grossa, 0° / 90° / 180° / 270° | 138 / 143 / 149 / 145 de 300 | 0,011 | 3 min 38 s nas 4 direções (eram 5 min) |
| Cubo de Silsoe, malha média | não parou (800) | 0 | 9 min |
| Galpão de exemplo na Foundation 14 (compilada do código-fonte), malha grossa, 0° / 90° / 180° | 272 a 284 / não parou / não parou | sem rodada inteira a 0° para comparar | 1 min 15 s a 1 min 23 s a 0° |

No cubo de Silsoe, a média do Cp nas faces laterais, na cobertura e a sotavento ainda anda até 0,1 em trechos de 50
iterações, até a iteração 800. Por isso a parada não disparou, e o resultado contra o ensaio é o mesmo da rodada inteira.

### Galpão IBLab 10 × 20 m com fechamento lateral (25/12/2026)

Modelo da thread de comparação de memoriais (`galpao-10x20-paredes.reacao`, guardado nos arquivos do projeto), com
V0 = 30 m/s, categoria III e classe A, rodado na v2506 com 4 núcleos. No arquivo, as águas começam a 0,25 m das paredes
laterais. O túnel viu a edificação aberta nos beirais e tratou as paredes como panos soltos, e a 0° e 180° o OpenFOAM
caiu ("No matching patches"). Os valores abaixo são de uma cópia com as águas encostadas nas paredes. Desde então, a
falha diz na tela que a causa provável é uma fresta entre panos.

| Vento | Pano | Ce do gerador | Cp do OpenFOAM (grossa / média) |
| --- | --- | --- | --- |
| 0° | Parede de barlavento | +0,70 | +0,86 / +0,87 |
| 0° | Parede de sotavento | −0,60 | −0,44 / −0,44 |
| 0° | Água de barlavento | −0,93 | −0,67 / −0,69 |
| 0° | Água de sotavento | −0,60 | −0,58 / −0,59 |
| 0° | Oitão e fachadas | −0,70 | −0,61 a −0,67 |
| 90° | Fachada de barlavento | +0,70 | +0,85 / +0,86 |
| 90° | Oitão de barlavento | +0,70 | +0,56 / +0,56 |
| 90° | Paredes laterais | −0,425 | −0,42 / −0,41 |
| 90° | Fachada de fundo | −0,30 | −0,15 / −0,18 |
| 90° | Águas | −0,47 | −0,40 / −0,40 |

O telhado e as paredes de sotavento ficam do lado da segurança. As paredes de barlavento passam a tabela por +0,15 a
+0,17 nas duas malhas, como no prisma (seção acima).


### Entrada do túnel: de 5H para 10H a montante (25/12/2026)

O barlavento saía acima da Tabela 6 no prisma, no galpão IBLab e no galpão de exemplo, sempre por +0,15 ou mais.
Conferido no galpão IBLab fechado, a 0°, na malha grossa da v2506, com sondas de pressão e velocidade e com o mesmo
caso sem a edificação:

- **Pressão de referência:** a pressão longe da edificação fica entre −0,01·q e 0 nas bordas da entrada e na saída.
  O Cp é referido a ela (p = 0 na saída), e isso está certo.
- **Altura de q:** o Cp usa q(h) no topo (6 m). Na beirada (5,5 m), o q é só 1,5% menor.
- **Perfil de entrada:** é o Vk(z) da NBR 6123, constante abaixo de 5 m. Sem a edificação, no lugar dela, U(6 m) fica
  1,6% acima da entrada com 5H de terreno à frente e 3,5% com 15H. Isso dá 3% a 7% a mais de q, que entra no Cp.
- **Modelo de turbulência:** é k-ω SST, não o k-ε padrão. Não foi trocado neste estudo.
- **Entrada perto demais:** com a entrada a 5H da face de barlavento, o mínimo do COST 732, a pressão na linha de centro
  da entrada fica em +0,155·q. A edificação ainda empurra a pressão até lá, e a velocidade fixa da entrada põe pressão
  total a mais no escoamento. No centro da face, o Cp chega a 1,03, acima do 0,96 que a estagnação do perfil daria.

| Entrada a montante da face | Parede de barlavento (média) | Centro da face | Sotavento | Água de barlavento | Água de sotavento |
| --- | --- | --- | --- | --- | --- |
| 5H (antes) | +0,863 | +1,03 | −0,44 | −0,67 | −0,58 |
| 10H | +0,743 | | −0,42 | −0,61 | −0,54 |
| 15H | +0,716 | +0,85 | −0,42 | −0,57 | −0,54 |
| 25H | +0,729 | | −0,41 | −0,61 | −0,56 |

A partir de 10H o Cp de barlavento fica em +0,72 a +0,74, dentro da tolerância de estabilidade (0,03). A entrada
passou a 10H (`OpenFoamCaseBuilder.Upstream`), com cerca de 23% de células a mais na malha de fundo. Com ela:

| Caso (malha grossa, salvo o cubo) | Pano | 5H | 10H | Norma ou ensaio |
| --- | --- | --- | --- | --- |
| Prisma 40 × 20 × 6, 0° | Barlavento | +0,86 | +0,74 | +0,7 |
| Prisma, 0° | A1/B1; cobertura E/G | −0,78; −0,82 | −0,70; −0,74 | −0,8 |
| Prisma, 0° | Sotavento; A3/B3; I/J | −0,20; −0,08; −0,10 | −0,18; −0,07; −0,11 | −0,3; −0,2; −0,2 |
| Prisma, 90° | Barlavento (três panos) | +0,90; +1,09; +0,99 | +0,74; +0,83; +0,79 | +0,7 |
| Prisma, 90° | Cobertura, metade a sotavento | −0,66 a −0,71 | −0,60 a −0,64 | −0,4 |
| L, 90° | Cobertura | −0,82 | −0,73 | −0,67 (retângulo envolvente) |
| U, 90° | Cobertura | −0,82 | −0,74 | −0,65 (retângulo envolvente) |
| T, 0° | Parede y = 10 junto à haste | +0,21 | +0,16 | −0,70 (gerador) |
| U, 0° | Faces internas x = 30 / x = 10 | −0,20 / −0,44 | −0,20 / −0,43 | +0,70 / −0,30 (gerador) |
| Cubo de Silsoe, malha média | Faixa de baixo, meio e faixa de cima da linha central | +0,98; +1,02; +0,79 | +0,93; +1,00; +0,79 | 0,85 (média das 9 tomadas) |

No cubo, com largura igual à altura, a entrada mexe pouco (−0,02 no centro). O efeito cresce com a largura da face,
que leva a pressão da edificação mais longe a montante. O 0,85 de Gough et al. (2019) é a média das nove tomadas
de pressão das linhas centrais da face, cinco na vertical e quatro na horizontal (seção 4.2). A média dos cinco panos
do túnel que essas linhas cortam (centro, faixas de cima e de baixo, faixas laterais) dá +0,86. A posição das tomadas
não coincide com a dos panos, então a comparação é aproximada. O ensaio em túnel do mesmo artigo dá menos que a escala
real e menos que o CFD.

Conclusão: a maior parte do excesso a barlavento vinha do túnel (entrada perto demais), e não da simplificação da
Tabela 6. Com 10H, as paredes de barlavento das formas largas ficam entre +0,72 e +0,83, contra +0,7. O que sobra é da
ordem da aceleração do perfil no terreno (3% a 7% de q) e da diferença entre malhas. As conclusões de canto reentrante
das plantas em T e U não mudaram. A sucção a mais na cobertura do L e do U a 90° caiu de 0,15 para 0,06 a 0,09.

### Prédios em H contra ensaio em túnel de vento (26/12/2026)

Fonte: Carvalho, Silva, Bre, Gimenez e Labaki, "Experimental wind pressure database of low-rise and H-shaped
buildings", Zenodo (2023), DOI 10.5281/zenodo.8257276, CC BY 4.0. Ensaio no túnel do LNEC com camada limite suburbana.
São três modelos com planta em H de 0,334 m de lado; aqui foram usados na escala 1:100:

- M1: 33,4 × 33,4 m com 33,4 m de altura;
- M2: 33,4 × 33,4 m com 8,3 m de altura;
- M3: 33,4 × 83,5 m com 33,4 m de altura.

Condições: categoria III, malha grossa, v2506, entrada a 10H. O túnel do Reação dá o Cp médio do pano, que foi
comparado com a média simples das tomadas da face no ensaio. Teste: `HShapeBuildingTests`. Cada célula traz o túnel
do Reação primeiro e o ensaio depois.

| Modelo, direção | Barlavento | Cobertura M | Sotavento | Faces da reentrância | Diferença média (13 faces) |
| --- | --- | --- | --- | --- | --- |
| M1, 0° (contra A) | A +0,69 / +0,69 | −0,51 / −0,52 | G −0,33 / −0,14 | −0,48 a −0,50 / −0,14 a −0,32 | 0,18 |
| M1, 90° (contra B, F) | B, F +0,60 / +0,55; D +0,82 / +0,62 | −0,50 / −0,57 | H, L −0,36 / −0,34 | I, K −0,33 / −0,13 | 0,10 |
| M1, 45° | A +0,34 / +0,47; B +0,59 / +0,48 | −0,55 / −0,59 | H −0,44 / −0,63 | J −0,44 / −0,56 | 0,09 |
| M2, 0° | A +0,69 / +0,65 | −0,54 / −0,40 | G −0,20 / −0,16 | E, I −0,60 / +0,12 | 0,31 |
| M2, 90° | B, F +0,75 / +0,70 | −0,49 / −0,42 | A, G −0,47 / −0,21 | J −0,34 / −0,28 | 0,13 |
| M2, 45° | A +0,36 / +0,40; B +0,59 / +0,53 | −0,56 / −0,49 | H −0,46 / −0,30 | I −0,55 / −0,33 | 0,10 |
| M3, 0° | A +0,62 / +0,42 | −0,55 / −0,52 | G −0,40 / −0,38 | C, K −0,52 / −0,79 | 0,19 |
| M3, 90° | B, F +0,64 / +0,70 | −0,39 / −0,17 | A, G −0,36 / −0,39 | C, E +0,51 / +0,16 | 0,15 |

Nas 104 faces, a diferença média é de 0,16: 47 faces ficam a até 0,10 do ensaio e 73 a até 0,20.

- **Barlavento principal:** bate, salvo no M3 a 0°. Ali o ensaio dá só +0,42 na face longa.
- **Prédio baixo (M2):** o túnel dá mais sucção que o ensaio na cobertura (0,07 a 0,14) e nas paredes de sotavento
  (até 0,26).
- **Faces laterais e da reentrância:** o túnel fica com menos sucção que o ensaio, sobretudo a 45° e no M3 (até 0,27).
  São 13 faces que passam de 0,10 nesse lado.

### Galpões que o gerador passou a cobrir: comprido e uma água (26/12/2026)

Condições: malha grossa, entrada a 10H, V0 30 m/s, categoria III. Os modelos são `RidgeShortSideTests.Gable(cumeeira, 15)`
(duas águas, θ = 10°, beiral a 6 m) e uma água de 40 × 20 m, θ = 10°, subindo para +y. A Ce é a do gerador do main
de 26/12.

| Caso | Pano | Túnel | Gerador |
| --- | --- | --- | --- |
| Duas águas 15 × 70 m (a/b 4,7), 0° | Paredes; águas | −0,19 / +0,72 (barlavento); −0,07 a −0,65 | −0,30 a −0,37 / +0,70; −0,20 a −0,80 |
| Duas águas 15 × 70 m, 90° | Água de barlavento; água de sotavento | −0,72 a −0,76; −0,59 a −0,62 | −1,20; −0,40 |
| Duas águas 15 × 40 m, 90° | Água de barlavento; água de sotavento | −0,65 a −0,66; −0,52 | −1,20; −0,40 |
| Duas águas 15 × 20 m, 90° | Água de barlavento; água de sotavento | −0,65; −0,39 a −0,41 | −1,20; −0,40 |
| Uma água, 0° | Cobertura | −0,09 a −0,77 | −0,20 a −1,00 |
| Uma água, 90° (vento no lado baixo) | Barlavento; cobertura | +0,61; −0,24 a −0,58 | +0,70; −0,40 a −1,00 |
| Uma água, 270° (vento no lado alto) | Metade baixa da cobertura (sotavento) | −0,56 a −0,60 | −0,50 |
| L 40 × 20, 0° | Oitão de barlavento; demais | +0,74; −0,12 a −0,59 | +0,70; −0,30 a −0,80 |
| T, 90° | Parede de barlavento; demais | +0,79; −0,24 a −0,68 | +0,70; −0,40 a −0,80 |

Na malha grossa, a água de sotavento a 90° cresce com o comprimento do galpão (−0,40, −0,52, −0,60), enquanto a
Tabela 7 dá −0,40 em todos. Nos prédios em H, porém, a mesma malha exagera a sucção a sotavento do prédio baixo.

Para ver se o valor vem da malha, rodei de novo na malha média os galpões de 15 × 40 e 15 × 70 a 90°, também com
entrada a 10H. Os dois pararam estáveis, na iteração 373 e na 348.

| Caso a 90° | Células | Água de sotavento | Água de barlavento | Tempo e memória (4 núcleos) |
| --- | --- | --- | --- | --- |
| 15 × 40, grossa → média | → 1,43 milhão | −0,52 → −0,52 a −0,53 | −0,65 → −0,66 a −0,69 | cerca de 2,4 GB |
| 15 × 70, grossa → média | → 2,44 milhões | −0,59 a −0,62 → −0,59 a −0,63 | −0,72 a −0,76 → −0,73 a −0,79 | 26 min, pico de 3,9 GB |

A malha não muda a água de sotavento.

Para ver o papel da inclinação, rodei os galpões de 15 m de vão (pé-direito 6 m) a 90° com telhado a 5° e a 20°, malha
grossa, cada água como um pano só. Todos pararam estáveis; o 15 × 70 a 5° precisou de 800 iterações. O Ce é o da
Tabela 7 para a água inteira.

| Água a 90°, comprimento 20 / 40 / 70 m | 5° | 10° (tabela acima) | 20° |
| --- | --- | --- | --- |
| Sotavento (Ce −0,40) | −0,48 / −0,58 / −0,68 | −0,40 / −0,52 / −0,60 | −0,39 / −0,46 / −0,51 |
| Barlavento (Ce −0,90 a 5°, −0,40 a 20°) | −0,57 / −0,67 / −0,77 | −0,65 / −0,65 / −0,74 | −0,43 / −0,49 / −0,55 |

A sucção a mais na água de sotavento cresce com o comprimento e cai com a inclinação. A 20° as duas águas passam do
−0,40 da tabela a partir de 40 m; a 5° a água de barlavento fica com menos sucção que a tabela. Como nos prédios em H
o RANS exagerou a sucção da cobertura em 0,07 a 0,14, só o excesso acima disso pesa (5° a 70 m: 0,28).

### Chão rugoso no túnel (01/01/2027)

O terreno do túnel usa parede lisa, e o perfil da entrada acelera um pouco até a edificação (limitacoes.md, "Perfil não
homogêneo no terreno"). Testei o chão rugoso coerente com o z0 da categoria, pela relação ks = 9,793·z0/Cs de Blocken,
Stathopoulos e Carmeliet (2007, *Atmospheric Environment* 41), com `nutkRoughWallFunction` e o ks na metade da menor
célula junto ao chão. Rodei os 8 casos dos prédios em H (Carvalho et al. 2023) e o prisma a 0°, malha grossa.

| Variante | Diferença média nas 104 faces | Faces a até 0,20 | Faces com menos carga que o ensaio (mais de 0,10) | Viés médio (CFD − ensaio) | Barlavento do prisma (Tabela 6: +0,70) |
| --- | --- | --- | --- | --- | --- |
| Parede lisa (atual) | 0,16 | 73 | 13 | −0,08 | +0,74 |
| Chão rugoso, entrada da NBR | 0,13 | 85 | 39 | +0,02 | +0,60 |
| Chão rugoso, entrada logarítmica | — | — | — | — | +0,58 |

O chão rugoso aproxima a média, mas tira sucção e pressão de muitas faces: o prédio baixo a 90° passa de −0,47 para
−0,20 a sotavento, e o barlavento fica abaixo da tabela. A entrada logarítmica com o mesmo z0 não muda isso. A causa
mais provável é o q de referência: o Cp continua referido ao q(h) da entrada, e o chão rugoso freia o escoamento antes
da edificação. Sem medir o perfil no lugar da edificação num domínio vazio, não dá para separar as duas coisas. Ficou a
parede lisa, que erra para o lado da segurança.

## Ligações simples: SCI P358 (Eurocode 3) contra a NBR 8800

Fonte: SCI P358, *Joints in Steel Construction: Simple Joints to Eurocode 3* (SCI/BCSA, 2014), exemplos resolvidos de chapa de cisalhamento e de chapa de extremidade parcial. O PDF não entra no repositório. O Reação verifica pela NBR 8800, então as resistências diferem pela norma. Esta comparação separa a diferença que vem da norma, que é esperada, da que vem de falta no modelo, que precisa de conserto. O teste é `P358ComparisonTests.cs`. O catálogo não tem S275 (f_y 275, f_u 410), por isso a conta usa MR250 (250 e 400). Os valores do Reação abaixo são a cortante que leva cada verificação ao aproveitamento 1.

**Chapa de cisalhamento, exemplo 1** (viga 406 × 178 × 74 UKB, quatro M20 8.8 numa linha, p = 70, z = 50, chapa 290 × 10, V = 200 kN)

| Verificação | P358 (kN) | Reação (kN) | Causa da diferença |
|---|---|---|---|
| Força no parafuso mais solicitado | 65,3 com β arredondado | 65,85 | Mesmo método elástico; com β exato dá igual (teste) |
| Corte dos parafusos | 288 | 254 | Norma: 0,45·A_b·f_ub/γ_a2 = 83,8 kN por parafuso, contra 0,6·A_s·f_ub/γ_M2 = 94 kN no EC3 |
| Pressão de contato na chapa | 332 | 313 | f_u 400 contra 410; o Reação compara a resultante com a resistência da direção da borda, a favor da segurança |
| Pressão de contato na alma da viga | 291 | 411 | **Falta no modelo:** a borda da ponta da viga apoiada (40 mm) não entra, e o Reação usa ℓ_f = p − d_h. Com a borda, daria 298. Enviado à frente Ligações |
| Cisalhamento e rasgamento da chapa | 347 | 345 | Iguais na prática; a fórmula do rasgamento difere (0,6·f_u·A_nv contra f_y·A_nv/√3) |
| Flexão da chapa | não governa (h_p > 2,73z) | 451 | O Reação sempre confere a flexão na seção líquida |
| Alma da viga apoiada ao cisalhamento | 312 | não verificada | **Falta no modelo**, enviada à frente Ligações |
| Solda | garganta ≥ 0,5·t_p (resistência total) | só para V (aproveitamento 0,28) | O P358 dimensiona a solda pela chapa, por ductilidade; a NBR verifica a força |

**Chapa de extremidade parcial, exemplo 1** (406 × 178 × 74 UKB, chapa 200 × 10 × 290, 4 × 2 M20 8.8, gabarito 140, V = 340 kN)

| Verificação | P358 (kN) | Reação (kN) | Causa da diferença |
|---|---|---|---|
| Grupo de parafusos | 602 | 670 | O P358 reduz para 0,8·n·F_v,Rd por causa da tração nos parafusos; a NBR não reduz. A resistência por parafuso também difere, como na chapa de cisalhamento |
| Pressão de contato na chapa | 85 por parafuso (k_1 pela borda lateral e_2 = 30) | 103 por parafuso | A NBR (6.3.3.3) não reduz pela borda lateral; o EC3 reduz pelo k_1 |
| Cisalhamento da chapa (duas colunas) | 691 (rasgamento) | 662 (rasgamento, 2 × 331) | Fórmula do rasgamento e f_y/f_u, −4% |
| Alma da viga junto à solda | 394 | 376 | f_y 250 contra 275 e 0,6/γ_a1 contra 0,9·h_p/√3, −5% |
| Solda da alma | a ≥ 0,4·t_w (resistência total) | só para V/2 por cordão | Mesma diferença de critério da chapa de cisalhamento |

O que a comparação achou: o grupo de parafusos e o cisalhamento das chapas batem a menos da norma. Há uma falta contra a segurança, a pressão de contato na alma da viga apoiada sem a borda da ponta da viga. Faltam também duas verificações que o P358 faz: a alma da viga apoiada ao cisalhamento junto aos parafusos (Check 4) e a alma do apoio (Check 10). As duas foram enviadas à frente Ligações.

## Bases de pilar: SCI P460 (Eurocode 3) contra a NBR 8800

Fonte: SCI P460, *Joints in Steel Construction: Column Bases* (SCI, 2026), exemplo resolvido 1 (p. 53–54): pilar 305 × 305 × 137 UC com contraventamento, placa 600 × 600, concreto C30, força axial equivalente na mesa mais carregada 5081 kN e cortante 321 kN. Teste: `ConnectionsTests.Base_do_exemplo_1_do_SCI_P460_pede_placa_mais_grossa_que_o_eurocodigo`. No Reação: AR350, quatro chumbadores M30 em A36, a_1 = (600 − d)/4 para ℓ_x = ℓ_y = 600.

| Verificação | P460 | Reação | Causa da diferença |
|---|---|---|---|
| Espessura mínima da placa | 49,9 mm (f_y = 335 acima de 40 mm, área efetiva com c = 128) | 52,9 mm (caso C1, σ_c,Sd = 14,1 MPa contra σ_c,Rd = 18,2) | A NBR 6.7.2.2 flete a placa em balanço desde a face do perfil, com a pressão na placa toda; o EC3 só na faixa c em volta do perfil. Reação 6% mais grossa |
| Atrito na base (compressão de 3917 kN) | C_f,d·N = 0,3 × 3917 = 1175 kN | 0,45/1,35 × 3917 = 1306 kN (6.7.2.2-a, abaixo do limite τ_c,Rd·A) | Coeficiente de atrito 0,45 na NBR contra 0,3 no EC3 (11% acima) |

Sem achado contra a segurança. A queda do f_y com a espessura (acima de 16 e de 40 mm) é dos aços europeus da EN 10025 usados no P460. Os aços brasileiros e ASTM do catálogo têm o mesmo f_y mínimo em toda a faixa fornecida (A36 até 150 mm, A572 Gr.50 até 101,6 mm, NBR 6648 CG 250), como conferiu a frente Normas.

## Ligações de momento: SCI P398 (Eurocode 3) contra a malha de elementos finitos

Fonte: SCI P398, *Joints in Steel Construction: Moment-Resisting Joints to Eurocode 3* (SCI/BCSA, 2013), exemplo C.1 (chapa de extremidade estendida, pilar sem enrijecedor, folhas 1 a 23): viga 533 × 210 × 92 UKB em pilar 254 × 254 × 107 UKC, chapa 670 × 250 × 25, M24 8.8, gabarito 100. Resistências das linhas 377, 320 e 144 kN (a 3ª reduzida pela compressão da alma do pilar, 841 kN), M_j,Rd = 416 kN·m. Teste: `P398ComparisonTests`, com W 530 × 92,0 e W 250 × 101,0, chapa em MR250 e `ConnectionFem` (malha 40 mm).

| Grandeza, com M = 416 kN·m | P398 | Reação (malha) | Causa da diferença |
|---|---|---|---|
| Linha 1 (acima da mesa) | resistência 377 kN | 484 kN (2 × 242), tração 1,20 de F_t,Rd | O P398 limita a linha pelo T-stub com plastificação e redistribuição; a malha é elástica linear e concentra a tração na 1ª linha |
| Linha 2 | 320 kN | 315 kN (2 × 157,5), 0,78 | Mesma ordem |
| Linha 3 | 144 kN | 183 kN (2 × 91,7), 0,46 | A malha não reduz pela alma do pilar; acusa a alma pelo von Mises linear (1,44) |
| Ligação | atende com 416 kN·m | não atende (parafusos da linha 1 a 1,20; 1,46 com o cortante) | Elástico contra plástico: o Reação fica do lado da segurança |

Sem achado contra a segurança: no momento resistente do P398 o Reação reprova a ligação. A diferença (cerca de 20% na linha 1) é o custo de verificar parafusos pela análise linear (`shortcut` da 8.8b na frente Ligações, até o parafuso ter a mola não linear da norma).

### Formas comuns contra a NBR 6123:2023, zona por zona (02/01/2027)

Malha média, OpenCFD v2506, entrada a 10H, categoria III, V0 30 m/s. As faces foram divididas em faixas de 5 m para comparar com as zonas das Tabelas 6, 7 e 25, pelo Ce que o gerador de casos dá a cada faixa. Na tabela, "abaixo" conta as faixas em que o túnel dá carga menor que a norma (folga de 0,05).

| Forma | Direção | Faixas | Abaixo | Média de \|Δ\| | Onde o túnel fica abaixo |
| --- | --- | --- | --- | --- | --- |
| Galpão 15 × 40 × 6 m, 10% | 0° (ao longo da cumeeira) | 38 | 31 | 0,12 | Paredes laterais e águas depois de 10 m: −0,06 a −0,17 contra −0,20 a −0,43; oitão de sotavento −0,17 contra −0,30 |
| Galpão 10% | 90° | 38 | 14 | 0,14 | Água de barlavento −0,66 a −0,70 contra −0,94 (EF); oitões −0,66 contra −0,90. A água de sotavento fica com mais sucção: −0,58 contra −0,40 |
| Galpão 30% | 0° | 38 | 33 | 0,15 | O mesmo padrão a 0°: faixas a jusante −0,02 a −0,09 contra −0,20 |
| Galpão 30% | 90° | 38 | 12 | 0,06 | Parede de sotavento −0,29 a −0,41 contra −0,50; a água de barlavento bate (−0,75 a −0,81 contra −0,80) |
| Prédio 20 × 30 × 60 m | 0° | 84 | 42 | 0,12 | Faixas da borda da face de barlavento +0,38 a +0,54 contra +0,80 (o centro dá +0,74 a +0,88); laterais na 1ª faixa −0,70 a −0,76 contra −1,00 |
| Prédio alto | 90° | 84 | 40 | 0,16 | Sotavento −0,29 a −0,39 contra −0,60; laterais na 1ª faixa −0,57 a −0,67 contra −1,00 |
| Cobertura isolada de duas águas 20 × 10 m, 10° | 90° | 2 | 2 | — | Líquido para cima −0,09 e −0,55 contra −0,63 e −1,00 do 2º carregamento da Tabela 25; o túnel não chega ao 1º carregamento (+1,02 para baixo) |

Leitura:
- O que falha é do RANS permanente, não do caso montado. A malha não explica: no estudo de malha do prisma, grossa e média diferem até 0,03. O domínio (10H a montante, 15H a jusante) não explica: passar a entrada de 5H para 10H mexeu só no barlavento (seção de 25/12). A turbulência da entrada confere com a categoria III (σu ≈ 5,4 m/s no topo do galpão). O chão rugoso já foi testado e piorou a comparação (seção de 01/01).
- O k-ω SST permanente fecha a bolha de separação cedo e sem desprendimento de vórtices. Por isso as zonas a jusante das quinas (paredes laterais depois da 1ª faixa, águas a 0°, sotavento) ficam com 0,1 a 0,3 de sucção a menos. É o mesmo desvio das faces laterais dos prédios em H contra o ensaio (até 0,27; seção de 26/12). O sotavento do prédio alto é o caso mais forte, porque ali o desprendimento alternado de vórtices aprofunda a sucção média.
- Parte é da própria norma. A Tabela 6 dá um Ce médio por zona que envolve ensaios com vários perfis e turbulências. A borda da face de barlavento do prédio alto (+0,4 a +0,5) fica abaixo da média da face, que a norma põe inteira em +0,8. A Tabela 25 da cobertura isolada é envoltória de obstruções embaixo, que o túnel não tem.
- Nada foi ajustado no modelo. Esses panos já saem marcados como carga menor que a tabela, na tela, no aviso do gerador e no memorial.
- Para os prédios altos, conferir o sotavento com URANS ou LES seria o próximo passo; custa cerca de 10 vezes o tempo.

### Método dos componentes (EndPlateMomentDesign) contra o P398

Mesmas fontes (exemplos C.1 e C.2), agora pela verificação por norma do Reação (EN 1993-1-8:2005, 6.2.7), com as medidas e o γ = 1 do livro e F_t,Rd = 203 kN. Teste: `P398ComparisonTests.Metodo_dos_componentes_reproduz_o_exemplo_C1_do_P398` e `Enrijecedor_de_compressao_do_exemplo_C2_tira_o_corte_das_linhas`.

| Grandeza | P398 | Reação | Diferença |
|---|---|---|---|
| C.1: linhas 1, 2 e 3 | 377, 320 e 291 kN; 3ª cortada para 144 | 377, 320 e 291; 3ª cortada para 144 | nenhuma |
| C.1: alma do pilar à compressão | 841 kN | 840 kN | arredondamento de b_eff,c,wc (248 mm) |
| C.1: M_j,Rd | 416 kN·m | 416 kN·m | nenhuma |
| C.1: α da linha 2 | 7,5 (lido no gráfico) | 7,4 (expressões do apêndice G) | não muda a linha 2, limitada pelo grupo do pilar |
| C.2: M_j,Rd com enrijecedor de compressão | 471 kN·m | 471 kN·m | nenhuma |

Na chapa rente do achado da ponte OpenSees (VS 450 × 51 no CS 300 × 62, 6 M16, chapa de 9,5 a 25 mm, sem enrijecedor), o método dá M_j,Rd de 38 a 39 kN·m (a mesa do pilar de 9,5 mm governa a partir de 16 mm de chapa), abaixo do mecanismo da malha (88 a 100 kN·m) e da verificação por elementos finitos (41 a 45 kN·m): do lado da segurança.

## Concreto: exemplos resolvidos de Bastos (NBR 6118:2023)

Fonte: notas de aula do prof. Paulo S. Bastos (UNESP Bauru), públicas em wwwp.feb.unesp.br/pbastos, todas já pela NBR 6118:2023, então não há diferença de edição: "Flexão normal simples – vigas" (out/2023), "Dimensionamento de vigas de concreto armado à força cortante" (mar/2025) e "Sapatas de fundação" (out/2023). Os pilares vêm da nota "Pilares de concreto armado" (mai/2017), ainda pela edição de 2014; o pilar-padrão (15.8.3.3.2), o momento mínimo e o λ1 têm as mesmas expressões na de 2023, então também ali a diferença de edição é nula. Teste: `BastosExamplesTests`.

| Exemplo | Bastos | Reação | Diferença |
|---|---|---|---|
| Flexão, 1º (20 × 50, d = 47, C20, Mk = 100 kN·m) | x = 18,1 cm; As = 8,10 cm²; As,mín = 1,50 | 18,1; 8,10; 1,50 | nenhuma |
| Flexão, 3º (22 × 60, d = 55, C25, Mk = −150 kN·m) | x = 16,2 cm; As = 9,95 cm²; As,mín = 1,98 | 16,2; 9,95; 1,98 | nenhuma |
| Cortante, 1, modelo I (14 × 50, d = 46, C25, VSd = 153 kN) | VRd2 = 279,5; Vc0 = 49,6; Asw/s = 5,73 cm²/m; mínima 1,44 | iguais | nenhuma |
| Cortante, 1, modelo II, θ = 30° | VRd2 = 242,0; Vc1 = 22,9; Asw/s = 4,17 | iguais | nenhuma |
| Sapata rígida, 1 e 2 (pilar 80 × 20, Nk = 1250 kN, 265 × 205 × 70, d = 65, C25) | rígida; tirante pelas bielas 444,7 kN nas duas direções; τSd = 1,35 MPa contra τRd2 = 4,34 | rígida; 444,7; τSd 1,31; τRd2 4,34 | O Reação desconta da força no pilar a reação do solo sob ele (3%), como faz a própria `ColumnFaceShear`; Bastos não desconta |
| Sapata corrida, 6 (parede de 20 cm, N = 200 kN/m, 190 × 60, d = 55, C20) | rígida; tirante 77,3 kN/m; As = 2,49 cm²/m | 77,3; 2,49 | nenhuma (`StripFootingTests`) |
| Sapata corrida, 7 (a mesma com h = 50, d = 45) | flexível; Mk = 42,5 kN·m/m; VRd1 = 175,9 kN/m; VSd = 125,3 na face | 42,5; 175,9; VSd = 92,1 a d/2 da face | O livro toma a cortante na face; o Reação, a d/2 (NBR 6118, 17.4.1.2.1) |
| Pilar intermediário, 1 (50 × 20, ℓe = 280, Nd = 1100 kN, C20) | λy = 48,4; M1d,mín = 23,10; Md,tot = 40,08 kN·m; ábaco A-4: As = 12,49 cm² | 48,5; 23,10; 40,08; com 12,49 cm² a seção por fibras dá aproveitamento 0,98 | nenhuma (a leitura do ábaco fica 2% a favor) |
| Pilar de extremidade, 1 (20 × 70, Nd = 1554 kN, M1d,A = −M1d,B = 21,70) | αb = 1 (M1d,A abaixo do mínimo); Md,tot = 56,43 kN·m; As = 18,40 cm² | αb = 1; 56,49; As de 18,40 cm² fica entre 0,95 e 1,05 de aproveitamento | Bastos arredonda ν para 0,78 (0,777); +0,1% no Reação |
| Pilar de canto, 1 (20 × 50, Nd = 1148 kN) | Md,tot = 41,42 e 34,44 kN·m | 41,5; 34,44 | mesmo arredondamento de ν; o As do ábaco fica fora da cópia pública |

Sem achado contra a segurança. O 1º exemplo de sapata usa o método do CEB-70 para os momentos (As 15,01 e 16,20 cm²). O Reação dimensiona pelas bielas (exemplo 2, As = 1,4·444,7/43,48 = 14,32 cm² por direção), um pouco menos que o CEB-70, como mostra o próprio Bastos.

## Flecha de concreto, aço e madeira (`Reacao.Exercicios.Tests`)

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Laje L14 | Arruda, monografia, UFMG, 2018, p. 22–27 (acesso aberto) | Mr, estádio II, rigidez de Branson, αf e flecha elástica, NBR 6118 |
| Laje L3 | Pinto, monografia, UFMG, 2015, p. 18–25 (acesso aberto) | O mesmo e a flecha total, do arquivo à verificação |
| Viga T contínua | Wight e MacGregor, 6ª ed., Exemplo 9-5, p. 456–460 (ACI 318) | Só o comum: Ig, Icr, Branson e a média do vão |
| Viga W 360 × 44 | Pfeil, 8ª ed., Problema 6.5.4, p. 188–189 | Flecha de serviço |
| Terça 6 × 12 cm | Calil Junior e Molina, 2010, item 2.2.2.8 | Flecha nos dois eixos, flexão oblíqua |
| Prédio de nove pavimentos | Araújo, *Projeto Estrutural de Edifícios de Concreto Armado*, 4ª ed., 2021 | Pórticos, vigas, flecha fissurada, lajes, pilares, γz, vento e estacas; prédio inteiro |
| Seções, vigas e lajes de concreto | Araújo, *Curso de Concreto Armado*, 4ª ed., 2014, vol. 1 e 2, e *Programas para Dimensionamento e Verificação de Concreto Armado*, 2018 | Flexão, ruína, cortante, torção, ancoragem, flecha, fissura, lajes contínuas e em L, viga contínua completa (`CursoAraujoTests`) |
| Pilares, vigas-parede, reservatórios, lajes sem vigas e sapatas | Araújo, *Curso de Concreto Armado*, 3ª ed., 2010, vol. 3 e 4 | Pilares curtos, esbeltos e pilares-parede, flexo-tração, consolo, caixas d'água, lajes nervurada e lisa, punção, sapatas isolada e associada (`CursoAraujoVol3e4Tests`) |
| Análise de edifícios de concreto | Kimura, *Informática Aplicada em Estruturas de Concreto Armado*, PINI, 2007 | γz, α, P-Delta, M-N-1/r, trecho rígido, pilar alongado e laje em vigas (`KimuraTests`) |
| Bielas e tirantes | Silva e Giongo, *Modelos de Bielas e Tirantes Aplicados a Estruturas de Concreto Armado*, EESC-USP, 2000 | Estribos pelos modelos I e II, viga-parede, consolo e dente Gerber (`GiongoTests`) |
| Suspensão, torção, viga-parede, consolo, dente Gerber e sapata associada | Wight e MacGregor, *Reinforced Concrete: Mechanics and Design*, 6ª ed., 2012 (ACI 318), exemplos 6-4, 7-2, 15-5, 17-2 a 17-4 e 17-6 | Do modelo às barras (`MacGregorTests`) |
| Estacas com força horizontal, blocos com estacas inclinadas e estaca circular em flexão composta | Alonso, *Dimensionamento de fundações profundas*, 1989, exemplos 1.7, 2.2, 2.6 e 4.1 a 4.5 | `AlonsoTests` |
| Ligação deformável na ponta da viga e consolo muito curto | El Debs, *Concreto pré-moldado: fundamentos e aplicações*, 2000, Anexo C e p. 142 | `ElDebsTests` e `CorbelTests` |
| Momento da reação excêntrica da viga rotulada no pilar | Elliott, *Precast Concrete Structures*, 2002, exemplo 6.4 | `ElliottTests` |
| Cabeça do chumbador, rompimento lateral, borda do dente e borda pela cortante | ACI 318-19, 17.6.3, 17.6.4, 17.7.2, 17.8.3 e 17.11.3; modelos em Eligehausen, Mallée e Silva, *Anchorage in Concrete Construction*, 2006, p. 290 a 292, 334 a 336 e 341 | Conta à mão (`ColumnBaseDesignTests`) |
| Lajes nervuradas e lisas, vento, pilares, sapatas e blocos | Carvalho e Pinheiro, *Cálculo e detalhamento de estruturas usuais de concreto armado*, vol. 2, 1ª ed., PINI, 2009 | Nervuras e grelha, laje lisa, punção (pilar circular e com momento), pórtico com vento, α e γz, flexão composta, pilares, sapatas isolada, excêntrica e de divisa, blocos (`CarvalhoPinheiroTests`) |
| Lajes nervuradas e de vigotas | Bocchi Júnior, *Lajes nervuradas de concreto armado: projeto e execução*, dissertação, EESC-USP, 1995, exemplos 1, 2, 4 e 6 e cap. 5 | Momento e cortante por nervura, balanços, mesa, estribos e vigotas biapoiadas (`BocchiNervuradasTests`) |
| Galpão com tesoura treliçada | Pinheiro, *Estruturas metálicas*, 2ª ed., 2005, cap. 11 | Tesoura, terça, contraventamento, coluna de 2 U, base e ligações |

O mesmo projeto repete os exercícios de barra dos livros pelo caminho do usuário (salvar, abrir, calcular e ler); ver [validacao.md](validacao.md).

## Aço: relatório do CYPE 3D (NBR 8800)

Fonte: relatório de verificação de barra do CYPE 3D publicado em calculistadeaco.com.br ("Relatorio-CYPE-VIGA.pdf", 2017, pela NBR 8800:2008): W 250 × 44,8 em A572 Gr.50, barra de 2 m com mesas destravadas em 4 m (β = 2), C_b = 1. O teste usa as propriedades e as unidades do relatório para comparar só o cálculo. Teste: `CypeSteelComparisonTests`.

| Verificação | CYPE 3D | Reação | Diferença |
|---|---|---|---|
| FLT (λ, λp, λr, Mr) | 114,42; 42,38; 139,35; 13,249 tf·m | 114,42; 42,38; 139,40; 13,249 | E de 2.038.736 kgf/cm² no CYPE contra 200 GPa |
| M_x,Rd (governa a FLT) | 13,849 tf·m | 13,852 | nenhuma |
| FLM e FLA | 19,062 tf·m (plástico) | 19,061 | nenhuma |
| Cortante | V_Rd = 38,780 tf; λp = 59,22 | 38,780; λp = 61,21 | Edição: a NBR 8800:2024 usa k_v = 5,34 sem enrijecedores; a de 2008 usava 5,0. Sem efeito aqui (alma compacta) |
| Compressão (L_z = 4 m) | N_ez = 248,539 tf; χ = 0,711; N_c,Rd = 130,926 tf | 248,74; 0,711; 130,96 | C_w de I_y·(d − t_f)²/4, 0,1% acima do do CYPE |
| Flexocompressão (N = 2,230 tf, M = 16,767 tf·m) | 1,219, não passa | 1,219 | nenhuma |

Sem achado contra a segurança. Barra comprimida isolada, viga com FLT e flexocompressão batem a menos de 0,1%.

## Flexão oblíqua com compressão (Pfeil, Problema 7.6.3)

Fonte: PFEIL, W.; PFEIL, M. *Estruturas de Aço: Dimensionamento Prático de Acordo com a NBR 8800:2008*. 8. ed. LTC, 2009, Problema 7.6.3, p. 221–222 (fora do repositório). CVS 450 x 116 em MR250, 6 m sem contenção lateral, C_b = 1, N_d = 1120 kN, M_dx = 72,7 kN·m e M_dy = 31,2 kN·m já amplificados pelo B_1 do livro. Teste em `PublishedCombinedTests.cs`.

| Grandeza | Livro | Reação | Diferença |
|---|---|---|---|
| N_d,res | 2309 kN (χ = 0,685 de tabela) | a menos de 2 % | χ pela expressão de 5.3.3 |
| M_dx,res (FLT) | 540,6 kN·m | a menos de 0,5 % | nenhuma |
| M_dy,res | 164 kN·m | a menos de 0,5 % | nenhuma |
| Interação | 0,81 | 0,77 | o livro somou as parcelas sem o 8/9 de 5.5.1.2-a); com ele dá 0,77 |

Sem achado contra a segurança. A torção combinada não tem exemplo publicado no acervo; a interação de 5.5.2.2 dos tubos segue conferida com contas à mão (`TorsionInMemberDesignTests`).

## Pórticos de aço em 2ª ordem (Ziemian e Ziemian, 22 pórticos)

Fonte: ZIEMIAN, R. D.; ZIEMIAN, C. W. Benchmark Frames for Structural Analysis. Mendeley Data v1,
doi:10.17632/39sjhchwtx.1 (CC BY 4.0); artigo em *Data in Brief* 39, 2021, 107564. Os 22 pórticos entraram no
repositório convertidos das planilhas (`tests/Reacao.Solver.Tests/Data/Ziemian/frameN.json`, com a fonte citada):
geometria já com o desaprumo, cargas fatoradas nos nós, E reduzido (0,8E), ligações rotuladas, pilares apoiados e
barras no eixo de menor inércia (pórticos 8 e 10). Referências da direção RIGHT: LA (1ª ordem), WC (2ª ordem elástica do
MASTAN2, 4 elementos por barra) e α_cr. Teste: `ZiemianBenchmarkTests` (um caso por pórtico, 18 s no total).

Diferença máxima nos deslocamentos laterais e nos momentos de projeto (em % de Mp); grandes deslocamentos com cada
elemento dividido em 2.

| Pórtico | 1ª ordem | P-Delta contra WC | Grandes desl. contra WC | α_cr (ref.) | α_cr Reação |
|---|---|---|---|---|---|
| 1 | 0,000 / 0,000 | 0,35 / 0,05 | 0,07 / 0,03 | 7,857 | 7,858 |
| 2 (duas águas) | 0,001 / 0,000 | 1,76 / 0,26 | 0,08 / 0,02 | 6,024 | 6,026 |
| 3 | 0,14 / 0,02 | 1,17 / 0,37 | 0,22 / 0,06 | 1,387 | 1,387 |
| 4 (pilares apoiados) | 0,000 / 0,001 | 3,37 / 1,21 | 0,12 / 0,03 | 1,191 | 1,191 |
| 5 | 0,001 / 0,001 | 1,64 / 0,20 | 0,13 / 0,03 | 3,408 | 3,400 |
| 6 | 0,001 / 0,001 | 3,31 / 0,45 | 0,21 / 0,03 | 5,727 | 5,729 |
| 7 (contraventado) | 0,000 / 0,000 | 0,57 / 0,06 | 0,05 / 0,00 | 6,354 | 6,353 |
| 8 (eixo menor) | 0,004 / 0,001 | 0,53 / 0,11 | 0,12 / 0,01 | 3,434 | **2,358** |
| 9 | 0,001 / 0,002 | 2,70 / 0,08 | 0,22 / 0,05 | 2,616 | 2,617 |
| 10 (eixo menor) | 0,000 / 0,001 | 3,34 / 0,27 | 0,48 / 0,15 | 1,306 | 1,306 |
| 11 a 22 | até 0,003 / 0,002 | até 0,66 / 0,22 | até 0,21 / 0,13 | — | até 0,10 % de diferença |

Achados:

- **Grandes deslocamentos com uma divisão por elemento fica abaixo do WC** nos pórticos perto da carga crítica
  (α_cr de 1,2 a 1,4): até 3,3 % no deslocamento (pórtico 10) e 1,3 % (pórtico 3), contra a segurança. Com 2 divisões
  cai para 0,5 %. Com 8 divisões o resultado convergido fica 1,7 % acima do WC, ou seja, o próprio WC (4 elementos por
  barra) está um pouco abaixo do exato. Avisado ao Motor.
- **P-Delta** fica a até 3,4 % do WC, para mais ou para menos conforme o nó (pórtico 6: +0,4 % no andar de baixo e
  −3,3 % no de cima; pórtico 2: −1,8 %). Os momentos ficam a menos de 0,5 % de Mp, fora o pórtico 4 (1,2 %, α_cr 1,19).
- **Pórtico 4** (um vão com 10 pilares apoiados nas pontas): os pilares apoiados usam o material 3 da planilha
  (E = 2,9·10⁶ ksi, axialmente rígidos, como o material 2 dos pórticos 14 a 16). A conversão tinha posto o material 2
  (0,8E): o encurtamento dos pilares apoiados recalcava a ponta rotulada das vigas e os momentos de 1ª ordem saíam até
  5,8 % de Mp acima. Com o material 3, o LA bate nos 5 momentos (0,001 % de Mp) e o deslocamento a 0,000 %.
- **Pórtico 8:** o resumo do conjunto dá α_cr = 3,434, número redondo fora do padrão dos outros 21; o Reação dá 2,358,
  e os deslocamentos de 2ª ordem batem com o WC a 0,5 %, o que indica que a referência é que está errada.
- **Pórticos 5 a 8:** o Px da planilha de modelo tem o sinal trocado em relação aos resultados. Com o sinal trocado,
  o LA bate a 0,004 %. A correção está anotada em cada arquivo.

## Carga de área chega certa às barras e às lajes (`AreaLoadBalanceTests`, 22/12)

Em quatro planos (horizontal, telhado de 10°, 30° girado em planta, parede), pela montagem do modelo de análise:
força total q·A na direção da carga (global ou normal), momento nulo em torno do centroide onde o caminho é
estaticamente exato, e a parcela de cada barra.

| Caso | Confere | Resultado |
| --- | --- | --- |
| Uma direção, vigas a 0, 2, 5 e 6 m, viga da borda maior que o pano | q·b·L por viga (b = 1,0; 2,5; 2,0; 0,5 m), laterais sem carga, momento nulo | Dentro de 2 células da grade do pano (0,06 m em 6 m) |
| Uma direção em paralelogramo | q·A/2 em cada viga, momento nulo | 0,5% |
| Duas direções em retângulo 8 × 5 m | Trapézios q·13,75 e triângulos q·6,25 (retas a 45°, NBR 6118, 14.7.6.1) | 1% |
| Duas direções em L (côncavo) | Força total, nada fora, as seis barras carregadas | Exato |
| Laje 6 × 4 m com abertura 2 × 1 m | Pressão das cascas = q·22 m², momento nulo no centroide da área líquida | 10⁻⁹ |

Nó arredondado a 0,1 mm (como a tela grava): pano inclinado no teste do #955 (`PanelNormalLoadTests`); laje com casca sobre quatro vigas nos mesmos quatro planos em `Laje_inclinada_com_nos_arredondados_leva_a_carga_aos_apoios` (vigas cortadas nos nós da malha, sem nó sobre barra, reação na normal = q·A até 1e-6).

## Problemas publicados que faltavam (`PublishedBenchmarkTests`, 22/12)

| Problema | Referência | Reação |
| --- | --- | --- |
| Placa quadrada torcida, apoiada em três cantos, malha 8 × 8 com nós internos fora de esquadro | w = P·a²/(2D(1 − ν)) (Timoshenko e Woinowsky-Krieger, art. 11) | +0,1% |
| Placa esconsa de Morley, 30°, L/t = 1000, apoio só na flecha | w = 0,4083·10⁻³·qL⁴/D (Morley, 1963) | −16% (16 × 16), −11% (32 × 32), −7% (64 × 64); igual ao ShellMITC4 do OpenSees 3.8 na mesma malha a 10⁻³; ShellDKGQ dá 0,443, 0,425 e 0,418 |
| Flambagem de placa quadrada apoiada sob cisalhamento puro, 32 × 32 | k = 9,34 (Timoshenko e Gere, art. 9.7) | 9,39 (+0,5%); 9,52 com 20 × 20 |
| Quadro rotulado com X de tirantes só de tração, força lateral e P nos pilares, P-Delta | Δ = H/(k − 2P/h), k = E·A·cos²θ/d (Galambos e Surovek, cap. 2) | +0,06% com P = 0,5·P_cr; +0,3% com 0,8·P_cr; diagonal comprimida desligada |

- **Membrana de Cook** (trapézio 48 × 44/16, E = 1, ν = 1/3, F = 1): o valor citado na literatura, 23,96, não foi
  reproduzido. O Reação converge para 25,1 (64 × 64) e um cálculo independente com Q4 de integração completa dá
  25,04 (64 × 64) e 25,16 (256 × 256). Como a referência não fechou com o enunciado, o caso não entrou no teste.
- Já estavam cobertos e não foram repetidos: modal e espectro (SAP2000 1-020 a 1-025; Chopra), flambagem de placa à
  compressão e à flexão no plano, MacNeal e Harder (malha distorcida de membrana e de flexão, viga torcida, casca
  hemisférica), Scordelis-Lo e α_cr dos 22 pórticos de Ziemian.
