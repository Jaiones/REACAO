# Validação do Reação para a versão 1.0

Este documento junta as comparações do Reação com exemplos resolvidos de livros, normas, apostilas e outros programas. Para cada uma, diz a fonte, o valor publicado, o do Reação e a causa de cada diferença. Os detalhes, as tabelas completas e as soluções fechadas do motor de cálculo estão em [benchmarks.md](benchmarks.md). Os casos que rodam a cada PR estão em [validacao-publica.md](validacao-publica.md).

Livros, normas e PDFs com direitos autorais não entram no repositório. Cada teste cita a fonte (autor, edição, exemplo e página) e guarda só os números necessários para a comparação.

Como ler a coluna "Causa":

- **Edição**: a fonte usa outra edição da norma.
- **Método**: a fonte e o Reação seguem caminhos de cálculo diferentes, ambos aceitos.
- **Arredondamento**: a fonte arredonda um valor intermediário.
- **Falta no Reação**: o Reação deixa de verificar algo ou calcula com um dado errado. Uma falta contra a segurança vai à frente dona e fica registrada aqui até ser corrigida.

## Resumo

| Área | Fonte | Resultado | Achado contra a segurança |
|---|---|---|---|
| Análise (barras, cascas, sólidos, dinâmica, não linear) | McKenzie, Martha, Hibbeler, Logan, Timoshenko e Gere, AFNOR SSLL, SAP2000, Advance Design, Code_Aster e outras | Iguais ou dentro do arredondamento publicado | Um no Martha 10.7 (cortante junto ao apoio da linha de influência), corrigido pelo Motor |
| Estabilidade global (γz, α, B2, P-Delta) | Soluções fechadas: pilar em balanço (Timoshenko e Gere 1.2) e fator k/(k − ΣP/h) | Exatos; P-Delta dentro de 0,03% | Nenhum |
| Vento NBR 6123 | Pinheiro, cap. 11 (galpão); Calil e Molina, cap. 2 (treliça Howe) | Até 6%, explicados pelo q do livro | Um no gerador (h do oitão), corrigido |
| Concreto NBR 6118 | Bastos (UNESP): vigas, cortante, sapata, pilares | Iguais; pilares a 0,1% | Nenhum |
| Aço NBR 8800 (barras) | Relatório do CYPE 3D (W 250 × 44,8) | Dentro de 0,1% | Nenhum |
| Formados a frio NBR 14762 | Aula 5 do Calculista de Aço (Ue 200 × 75 × 25 × 3,00) | Dentro de 1%; faixas finitas 2% a 4% abaixo | Nenhum |
| Ligações simples | SCI P358, exemplos 1 (chapa de cisalhamento e de extremidade) | Diferenças de norma explicadas | **Sim**: pressão de contato na alma da viga apoiada sem a borda da ponta (411 contra 291 kN), enviada à frente Ligações |
| Bases de pilar | SCI P460, exemplo 1 | Placa 6% mais grossa no Reação | Nenhum |
| Ligações de momento | SCI P398, exemplo C.1 (pela malha) | Reação reprova no M_j,Rd do livro (linha 1 a 1,20) | Nenhum (lado seguro) |
| Tubos (emendas e bases) | SCI P358, exemplos 3, 4 e 5 | Iguais | Nenhum |
| Madeira NBR 7190:2022 | Sem exemplo público resolvido de flexocompressão pela edição de 2022 | Pendente | Pendente |

## Concreto armado (NBR 6118:2023)

Fonte: notas de aula do prof. Paulo S. Bastos (UNESP Bauru), públicas em wwwp.feb.unesp.br/pbastos: "Flexão normal simples – vigas" (out/2023), "Dimensionamento de vigas de concreto armado à força cortante" (mar/2025), "Sapatas de fundação" (out/2023) e "Pilares de concreto armado" (mai/2017). Teste: `BastosExamplesTests`.

| Elemento | Publicado | Reação | Causa |
|---|---|---|---|
| Viga, flexão (1º exemplo, C20) | x = 18,1 cm; As = 8,10 cm² | 18,1; 8,10 | Nenhuma |
| Viga, flexão (3º exemplo, C25) | x = 16,2 cm; As = 9,95 cm² | 16,2; 9,95 | Nenhuma |
| Viga, cortante, modelo I | VRd2 = 279,5 kN; Asw/s = 5,73 cm²/m | 279,5; 5,73 | Nenhuma |
| Viga, cortante, modelo II (θ = 30°) | VRd2 = 242,0 kN; Asw/s = 4,17 cm²/m | 242,0; 4,17 | Nenhuma |
| Sapata rígida (bielas) | T = 444,7 kN; τSd = 1,35 MPa | 444,7; 1,31 | Método: o Reação desconta a reação do solo sob o pilar |
| Pilar intermediário | Md,tot = 40,08 kN·m; As = 12,49 cm² | 40,08; aproveitamento 0,98 com 12,49 cm² | Método: o Reação usa a seção por fibras e a fonte, o ábaco |
| Pilar de extremidade | Md,tot = 56,43 kN·m | 56,49 | Arredondamento: a fonte usa ν = 0,78 em vez de 0,777. Quanto à edição, a nota é de 2014, mas o pilar-padrão não mudou |
| Pilar de canto | Md,tot = 41,42 e 34,44 kN·m | 41,5; 34,44 | Arredondamento, o mesmo do pilar de extremidade |

## Aço (NBR 8800)

Fonte: relatório de verificação do CYPE 3D publicado em calculistadeaco.com.br (2017, NBR 8800:2008). Barra W 250 × 44,8 em A572 Gr.50, com 2 m de comprimento e mesas destravadas em 4 m. Teste: `CypeSteelComparisonTests`.

| Verificação | CYPE 3D | Reação | Causa |
|---|---|---|---|
| Compressão (flambagem por torção) | χ = 0,711; N_c,Rd = 130,93 tf | 0,711; 130,96 | Nenhuma (C_w 0,1% acima) |
| FLT | M_Rd = 13,849 tf·m | 13,852 | Nenhuma |
| FLM e FLA | 19,062 tf·m | 19,061 | Nenhuma |
| Cortante | V_Rd = 38,78 tf; λp = 59,22 | 38,78; λp = 61,21 | Edição: k_v = 5,34 na NBR 8800:2024 e 5,0 na de 2008. Sem efeito no V_Rd |
| Flexocompressão | 1,219 (não passa) | 1,219 | Nenhuma |

## Perfis formados a frio (NBR 14762:2010)

Fonte: aula 5 de "Dimensionamento de perfis formados a frio" (calculistadeaco.com.br, 2017). Ue 200 × 75 × 25 × 3,00 em CF26, com N = 42 kN e M_x = 800 kN·cm. Teste: `ColdFormedLectureComparisonTests`.

| Verificação | Publicado | Reação | Causa |
|---|---|---|---|
| N_dist (faixas finitas) | 434,37 kN | 424,1 | Método: o Reação usa a linha média sem os cantos arredondados (−2,4%, a favor da segurança) |
| M_dist (faixas finitas) | 5573 kN·cm | 5345 | Mesmo método (−4%, a favor da segurança) |
| k_ℓ da compressão (Tabela 11) | 5,59 | 5,60 | Nenhuma |
| N_c,Rd distorcional | 214,14 kN | 213,1 | Arredondamento: a fonte usa λ_dist = 0,82 |
| M_Rd (governa a FLT) | 1475,56 kN·cm | 1486,4 | A fonte usa χ_FLT = 0,899. Pelo item 9.8.2.2, com λ0 = 0,814, dá 0,906 (+0,7%) |
| k_ℓ da flexão (Tabela 12) | 25,92 | 27,01 (faixas finitas: 28,3) | A fonte lê a tabela de outra forma. Sem efeito aqui, porque a alma é compacta |
| Interação | 0,928 | 0,924 | Vem do M_Rd |

## Ligações e bases

Detalhes em [benchmarks.md](benchmarks.md), nas seções "Ligações simples: SCI P358", "Bases de pilar: SCI P460" e "Ligações de momento: SCI P398". Testes: `P358ComparisonTests`, `ConnectionsTests.Base_do_exemplo_1_do_SCI_P460_pede_placa_mais_grossa_que_o_eurocodigo`, `P398ComparisonTests`, `BracingDesignTests` e `TubeBaseDesignTests`.

Falta contra a segurança em aberto: na chapa de cisalhamento, a pressão de contato na alma da viga apoiada não considera a borda da ponta da viga (411 kN no Reação contra 291 kN no P358). Também faltam a verificação da alma da viga apoiada ao cisalhamento e a solda pela resistência total. Os três pontos estão com a frente Ligações.

## Vento (NBR 6123)

Detalhes em [benchmarks.md](benchmarks.md), na seção "Vento: exemplos resolvidos de livro". Teste: `WindTextbookTests`. As diferenças de até 6% vêm do q que o livro adota (S2 abaixo de 3 m e cota de referência). A comparação achou um erro no gerador: a altura h considerava o topo do oitão. Já foi corrigido.

## Estabilidade global

Teste: `GlobalStabilityTests`. Os casos são γz de três pavimentos e do pilar em balanço, comparado com a solução fechada u = H·h³/(3·EI), α com o pilar equivalente e B2 com a classificação da NBR 8800:2024. O P-Delta confere com o fator k/(k − ΣP/h) (ver "Estabilidade e dinâmica" em [benchmarks.md](benchmarks.md)). Não há, nos arquivos do projeto, um edifício publicado com γz e P-Delta resolvidos para comparar de ponta a ponta.

## Omissões silenciosas

Varredura de 22/12/2026: casos em que o Reação mostrava "atende" sem a verificação que a norma pede, ou perdia carga, barra ou ligação sem aviso. Cada caso tem um teste de regressão em `tests/Reacao.Mcp.Tests/OmissionRegressionTests.cs`. O teste falha se a barra sair "atende" sem a verificação ou sem a nota de pendência. Os casos que esperam a correção da frente dona estão com `Skip`, e o `Skip` é tirado quando a correção entra no main.

| Omissão | Frente | Teste | Estado |
|---|---|---|---|
| Torção ignorada no aço laminado, formado a frio e madeira (W 200 com T = 4 kN·m saía "atende") | Normas | `Torcao` | corrigido (verificação por barra) |
| Formado a frio com KL/r > 200 saía "atende" | Normas | `Esbeltez_do_formado_a_frio` | corrigido (verificação por barra) |
| Flecha de aço e madeira sem limite nos critérios: nem verificação nem nota | Normas | `Flecha_do_aco_sem_limite` | corrigido (verificação por barra) |
| Vibração de piso não verificada e sem nota | Normas | sem teste | nota `VIBRACAO_NAO_VERIFICADA` na viga (verificação ainda pendente) |
| Caso de carga fora das combinações perdido sem aviso | Motor | `Caso_fora_das_combinacoes` | resolvido: aviso `CASO_FORA_DAS_COMBINACOES` (#818) |
| Pilar de concreto não marcado, comprimido, verificado só à flexão simples | Concreto | `Pilar_de_concreto_nao_marcado` | resolvido com nota (passa) |
| Viga de concreto tracionada verificada como flexão simples, sem nota | Concreto | `Viga_de_concreto_tracionada` | resolvido: verificada à flexo-tração (#821) |
| Viga de concreto em flexão oblíqua | Concreto | `Viga_de_concreto_em_flexao_obliqua` | resolvido: a viga sai "não verificada" (#821) |
| Fundação com `SEM_SERVICO` ou `SEM_ELU` sai "atende"; deslizamento e tombamento da sapata não verificados | Concreto | `FoundationDesignerTests.MissingCombinationsLeaveTheFoundationNotCheckedAndHorizontalForceIsNoted` (Codes) | resolvido (#821): sem combinação a fundação fica não verificada; força horizontal gera a nota `DESLIZAMENTO`; tombamento aparece como aproveitamento infinito do solo (resultante fora da base) |
| B2 de galpão sem diafragma pela soma do galpão e com a abertura do pórtico pela carga vertical (pórtico mais carregado saía 1,111 contra 1,292 real) | Motor | `StoreyBuilderTests.Heavier_frame_governs_the_B2_without_diaphragm` (Editor) | resolvido: B2 por pórtico (#846) |
| Chapa de cisalhamento: contato na ponta da viga, alma da viga, garganta mínima e alma do apoio não conferidos (SCI P358) | Ligações | `PlateDesignTests.Chapa_de_cisalhamento_confere_a_ponta_da_viga_do_exemplo_1_do_P358` (Connections) | resolvido (#836) |
| Ligação articulada de registro com momento de eixo forte na ponta saía "atende" só pela cortante; emenda e base com momento de eixo fraco | Ligações | `Articulada_com_momento_na_ponta_nao_atende` | resolvido (#862) |
| Laje protendida por faixas: na faixa sem cabo o hiperestático entrava sem perdas progressivas (Md 3,4% baixo) | Concreto/OpenSees | `SlabChecksTests.Long_term_losses_also_reduce_the_hyperstatic_moment_of_strips_without_tendons` (Editor) | aguardando o #841 |
| Viga mista contava os conectores de meio vão também com o momento máximo no terço | Normas | `SteelMemberDesignerTests.Viga_mista_com_momento_maximo_no_terco_conta_os_conectores_ate_o_terco` (Codes) | resolvido (#838) |
| Cumeeira paralela ao lado menor: com vento ao longo da cumeeira a zona IJ da Tabela 7 dava −0,20/−0,40 contra −0,56 a −0,64 no túnel (#848) | Vento | `Cumeeira_paralela_ao_lado_menor_nao_alivia_a_agua` | resolvido: água inteira com o Ce de EG (#871) |
| Viga de aço só com combinação última: flecha sem verificação e sem nota (a nota `FLECHA_NAO_VERIFICADA` só sai quando há combinação de serviço) | Normas | `Flecha_sem_combinacao_de_servico` | resolvido (#882) |
| Viga mista saía "atende" sem o cisalhamento longitudinal da laje e sem a fase de construção (notas explicativas fora de `PendingChecks`) | IA/Normas | `SteelMemberDesignerTests.Viga_mista_pelo_criterio_resiste_ao_momento_positivo_com_a_laje` (Codes) | resolvido: "atende com pendência" (`VIGA_MISTA_OMISSOES`); a fase de construção virou a verificação `nbr8800.mista.construcao` |
| Viga que só atende com o par de enrijecedores (5.7) e ligação de madeira por pinos sem espaçamentos e bordas | Normas | notas `ENRIJECEDOR_NECESSARIO` (#913) e `MADEIRA_LIGACAO_ESPACAMENTOS` (#922) | códigos já em `PendingChecks`; saem com pendência quando os PRs entrarem |
| Joelho e cumeeira só pelo momento (sem o normal acima de 5% de N_pl nem a cortante nos parafusos); malha só na combinação de maior momento | Ligações | passos `ligacao.momento.normal` e `ligacao.momento.cortante` (#939) | aguardando o #939 |
| Calculadoras avulsas do módulo Concreto: muro sem o cortante do fuste e da base, escada sem flecha nem fissuração, consolo e dente Gerber com Hd = 0 sem aviso | Concreto | `ConcreteElementToolsTests` (Mcp) cobre o assistente | assistente resolvido (lista em `NaoVerificado`); tela avisada à frente Concreto |
| Lajes, paredes, apoios sem fundação, nós e bases de aço sem ligação fora das verificações de barra | IA | `EndToEndHandTests.Verificacoes_dizem_o_que_ficou_de_fora_das_barras` | resolvido: `Fora` no `reacao_verificacoes` (#817) |
| Memorial sem os avisos do cálculo e sem dizer o que ficou sem verificar | Interface B | sem teste (aguarda o estado "não verificado" na tela e no memorial) | pendente |

Verificados sem omissão: seção sem verificação sai "não verificada" com nota; ligação genérica de momento sem verificação sai com problema, não "atende"; a base de pilar confere N, M e V; carga de pano sem barra gera nota.

## Pendências

- Madeira (NBR 7190:2022), flexocompressão: as fontes públicas encontradas usam a edição de 1997 ou não trazem o exemplo resolvido completo. Um livro pela edição de 2022 fecharia este item.
- Edifício com γz e P-Delta publicados (por exemplo, de um TCC ou artigo com o modelo completo).
- As de pilar de canto: o valor do ábaco fica fora da cópia pública da nota de Bastos.
