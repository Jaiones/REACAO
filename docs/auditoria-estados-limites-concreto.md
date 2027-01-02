# Auditoria dos estados-limites do concreto

Esta auditoria lista, para cada peça de concreto, os estados-limites que a NBR 6118:2023 pede e o que o programa faz com cada um. Segue o formato de `auditoria-estados-limites-barras.md`. A situação pode ser:

- **verificado**: há uma verificação com o código da tabela;
- **pendência**: a nota deixa o resultado em "atende com pendência" (`PendingChecks`);
- **erro**: a peça fica sem verificação, com o motivo;
- **nota**: só informa, sem mudar o veredito;
- **não verificado**: o programa não olha, e a linha diz o que refazer;
- **não se aplica**: com o motivo.

A auditoria começou em 26/12/2026, pela frente Concreto. Linhas marcadas **(corrigido)** deixavam a peça sair "atende" sem olhar o estado-limite. Os itens citados são da ABNT NBR 6118:2023, salvo indicação. Nenhum texto de norma foi copiado.

## Contra a segurança, ainda abertos

| Peça | Estado-limite | O que refazer |
|---|---|---|
| Todas | Resistência ao fogo (NBR 15200) | Verificada quando o critério do projeto tem o TRRF; sem ele, o memorial, a tela e o assistente dizem que não foi verificada. Alcance e o que fica pendente em `docs/limitacoes.md` ("situação de incêndio"). |

## Viga

| Estado-limite | Item | Situação |
|---|---|---|
| Flexão simples e dupla, T e L | 17.2.2, 14.6.4.3 | verificado (`FLEXAO`); seção que nem com armadura dupla fecha dá erro `SECAO_INSUFICIENTE` |
| Armadura mínima e máxima | 17.3.5.2 | verificado (mínima na As, na T e L também com a mesa tracionada **(corrigido)**; máxima 4 % Ac) |
| Flexão oblíqua e normal na viga | 17.2.5 | verificado com as barras do detalhamento, que sobem até passar; na seção T ou L, erro `FLEXAO_OBLIQUA_VIGA` (barra não verificada); normal alta, pendência `NORMAL_NA_VIGA` (normal alta sem flexo-compressão) |
| Força cortante, modelo I | 17.4.2.2 | verificado (`CORTANTE`); Vc = 0 na seção toda tracionada **(corrigido)** |
| Ligação entre a mesa e a alma | 18.3.7 | verificado (`LIGACAO_MESA_ALMA`) na T e na L com a mesa comprimida; a armadura pedida não é comparada com a da laje (pendência com o mesmo nome) **(corrigido)** |
| Alternância da sobrecarga | 14.6.6.3 | casos gerados com as combinações acima do limite de dispensa (ADR 0285); pendência `SOBRECARGA_SEM_ALTERNANCIA` na viga contínua em que nada alterna **(corrigido)** |
| Torção com cortante | 17.5.1, 17.7.2.2 | verificado (`TORCAO`), com c1 no centro da barra do canto; em trecho de até 2h, VSd ≤ 0,7·VRd2 (`TORCAO_TRECHO_CURTO`, 17.5.1.2) |
| Armadura de suspensão (apoio indireto) | 18.3.6 | verificado (`ARMADURA_SUSPENSAO`) na viga que recebe a carga (pelo sentido da força no nó), com os estribos no detalhamento |
| Armadura de pele | 17.3.5.2.3 | detalhada automaticamente (h > 60 cm) |
| Flecha | 17.3.2.1, Tabela 13.3 | verificado (`FLECHA`), Branson e fluência; depois da parede (`FLECHA_PAREDE`) quando o critério traz o limite, com o giro acima de 0,0017 rad só no aviso `GIRO_SOB_PAREDE`; sem combinação quase permanente, erro `SEM_QUASE_PERMANENTE` |
| Abertura de fissuras | 17.3.3.2, Tabela 13.4 | verificado (`FISSURACAO`) com as barras adotadas; acima do limite as barras sobem (#1376) |
| Largura mínima | 13.2.2 | pendência `VIGA_ESTREITA` abaixo de 12 cm **(corrigido)**: só o pré-dimensionamento olhava |
| Instabilidade lateral | 15.10 | pendência `INSTABILIDADE_LATERAL` quando nenhuma laje do modelo trava a viga e b < ℓ/50 ou b < 0,4·h **(corrigido)**: não era olhada. T e L do catálogo ficam de fora (mesa comprimida). A viga pré-moldada ainda solta segue a NBR 9062:2017, 6.1.6 (`PECA_SOLTA_ESTABILIDADE`) |
| Altura útil mínima | — | erro `SECAO_BAIXA` (d' ≥ d) |
| Furo na alma | 13.2.5 e 21.3 | verificado (`FURO.nbr6118`); sem a dispensa, os banzos da abertura também (`FURO_BANZOS.nbr6118`), com as barras no detalhamento, ou a armar à mão onde não cabem (`FURO_ARMADURA`); a flecha não conta a abertura (`FURO_FLECHA`). Perto do apoio ou de outro furo, banzo fino ou esbelto, torção ou flexão lateral: pendência `FURO_SECAO_REMANESCENTE` |
| Viga-parede biapoiada | 22.4 | verificado (`VIGA_PAREDE`) por bielas e tirantes, com o tirante e a malha no detalhamento; distribuição em 0,15·h, laços e apoio sem pilar pendentes |
| Viga-parede contínua, dividida em barras ou com mesa | 22.4.4.1 | verificado (`VIGA_PAREDE`) **(corrigido)**: a contínua ficava sem verificação, e a biapoiada T ou L passava pela conta de viga esbelta sem aviso. As barras da contínua saem automáticas, em faixas da altura; as da dividida ficam por fazer (`VIGA_PAREDE_DETALHAMENTO`); vão que muda de seção ou atravessado por viga da mesma altura, erro `VIGA_PAREDE` |
| Ancoragem com gancho nos apoios extremos e no topo do pilar | 9.4.2.5 e 18.3.2.4 | verificado (`ANCORAGEM_APOIO`, `ANCORAGEM_TOPO_PILAR`, também no pilar em L, T e U); α = 0,7 só com 3φ de cobrimento ao lado do gancho |
| Espaçamento livre das barras | 18.3.2.2 | nota com o local (`SpacingIssues`, #1362) |
| Malha grossa da laje apoiada | — | pendência `MALHA_LAJE_GROSSA` |
| Vibração | 23.3 | verificado na laje com as vigas, com a frequência crítica no critério (`LAJE_VIBRACAO`) |
| Fadiga | 23.5 | não verificado: aplica-se a viga de rolamento e de máquinas; hoje nenhum gerador de concreto cria essas vigas. Quando aparecer, pendência pelo tipo de carga |

## Pilar

| Estado-limite | Item | Situação |
|---|---|---|
| Flexo-compressão oblíqua | 17.2.5, 15.8.3, 17.3.5.3 | verificado (`FLEXO_COMPRESSAO`) com As adotada, também na seção de menor normal do lance com os momentos dela **(corrigido)**: só entrava a maior compressão |
| Efeitos locais de 2ª ordem | 15.8 | verificado (pilar-padrão e método geral acima de λ = 90); λ > 200 dá erro `PILAR_ESBELTO` e carga acima da crítica, `PILAR_INSTAVEL` (15.8.4) |
| Dimensão mínima | 13.2.3 | γn aplicado (nota `GAMA_N`); abaixo de 14 cm, erro `PILAR_FINO`; área abaixo de 360 cm² reprova (`AREA_MINIMA_PILAR`); o pilar que não passa diz a menor seção que atende (`PILAR_SECAO_MINIMA`) |
| Pilar-parede | 15.9 e 11.3.3.4.3 | verificado (`PILAR_PAREDE`, faixa mais comprimida, com o momento mínimo também no plano; em L, T e U, `PILAR_COMPOSTO` e `LAMINA_PILAR_PAREDE`) |
| Torção com cortante | 17.5.1, 17.7 | verificado no retangular (`TORCAO`), com o estribo e as barras e, em trecho de até 2h, `TORCAO_TRECHO_CURTO`; no circular também, pela parede equivalente em anel |
| Força cortante | 17.4 | verificado no retangular, com os estribos no detalhamento **(corrigido)**; no circular, pela resultante, com bw = D e d = 0,8·D |
| Armadura mínima e máxima | 17.3.5.3 | verificado (máxima 4 % Ac com emenda) |
| Armadura transversal na emenda | 9.5.2.4 | estribos a mais nos terços extremos da emenda do pé do pilar e das emendas da viga, somados no detalhamento |
| Pilar sobre viga | 9.4.2.1 e 9.4.2.5 | verificado (`ANCORAGEM_PILAR_NA_VIGA`), com as esperas no desenho e na lista de ferros |
| Concreto do nó e da fundação mais fraco que o do pilar | 21.2.1 e 17.2.2 | `CONCRETO_DA_PONTA`: seção do pilar com o fck equivalente do piso ou do contato (PR 1652) |
| Nó viga–pilar | 21.4 e 22.3.2 | `NO_PORTICO` (biela no nó), estribos do canto de cobertura que fecha (`ESTRIBOS_NO_CANTO`) e pendência `NO_ABRINDO` no que abre (barras inclinadas geradas, laço não) |
| Fissuração e flecha | 17.3 | fissuração verificada no retangular e no circular (`FISSURACAO`, combinação frequente, estádio II oblíquo) **(corrigido)**: saía como "peça comprimida", e o pilar de cobertura com momento alto traciona as barras; em L, T e U não é verificada; deslocamento horizontal pelo vento verificado (`DESLOCAMENTO_TOPO` e `DESLOCAMENTO_PAVIMENTO`, Tabela 13.3) |
| Fogo | NBR 15200:2024, 8.2, 8.3.2 e Anexo E | verificado com o TRRF no critério (`INCENDIO`); fora do método, pendência `INCENDIO_NAO_VERIFICADO` |

## Parede do modelo

| Estado-limite | Item | Situação |
|---|---|---|
| Flexão e tração no plano, por face | 14.7, 17.2.2 | verificado (Wood-Armer, N + módulo de Nxy), com a mínima de 19.3.3.2 em cada face |
| Compressão com 2ª ordem | 11.3.3.4.3, 15.8.3.3.2, 13.2.3 | verificado por faixa de 1 m; acima de 0,10·fcd·Ac, mínimas de pilar, γn abaixo de 19 cm e recusa com λ > 90 |
| Fissuras | 17.3.3.2 | verificado na frequente |
| Cortante fora do plano | 19.4.1 | verificado, com a tração reduzindo VRd1 |
| Cortante no plano | 17.4.2.2 | biela a 45° e armadura nas duas direções |
| Flecha e incêndio | 17.3.2, NBR 15200 | não verificados; a tela e o memorial avisam da flecha |

## Laje maciça

| Estado-limite | Item | Situação |
|---|---|---|
| Flexão (Wood-Armer) | 14.7, 19.3.3.2 | verificado; malha gravada contra a necessária (`MeshUtilization`) |
| Tração no próprio plano | 17.2.2 | aviso `LAJE_TRACIONADA_NO_PLANO` acima de fctd; a tração entra na armadura e baixa a VRd1 na maciça e na nervurada em duas direções **(corrigido)**: passava calada |
| Armadura mínima | 17.3.5.2.1, Tabela 19.1 | verificado |
| Força cortante | 19.4.1 | verificado: cortante pelo equilíbrio dos momentos (a do elemento de casca erra junto aos apoios), fora das cascas dentro da viga de apoio, contra VRd1 com a armadura adotada; acima de 1, não atende (sem armadura transversal) |
| Punção | 19.5 | verificado nos pilares sem viga, com capitel, aberturas e estacas de radier, e em pilar L, T e U pelo polígono circunscrito (19.5.2.6); momento de borda ou de canto invertido pelo vento **(corrigido)**: descontava MSd* em vez de somar |
| Ligação laje lisa–pilar | 14.7.8 | momento médio da faixa do pilar na face dele e transferência γf·M na borda e no canto **(corrigido)**: saía pelo pico do nó, que cresce com a malha |
| Flecha e fissuras | 17.3.2.1, 17.3.3.2 | verificado (`SlabChecks.Serviceability`), com a fissuração trecho a trecho nas duas direções e nas duas faces **(corrigido)**: só o momento positivo contava, e o balanço e o negativo dos apoios ficavam sem fissuração e sem abertura de fissuras; limite próprio e depois da parede (Tabela 13.3) pelo critério; flecha medida a partir dos topos dos pilares (sem o encurtamento deles) e balanço (uma borda só apoiada) com ℓ = 2 × comprimento (Tabela 13.3) |
| Espessura mínima | 13.2.4.1 | verificado: 7 cm, 10 em balanço, 16 na laje lisa (14 com capitel); entre 7 e 8 cm, nota de só cobertura. Laje para veículos (10 e 12 cm) não é reconhecida |
| Laje em balanço | 13.2.4.1, Tabela 13.2 | verificado: γn nos momentos e na cortante, também no trecho da laje lisa além dos pilares **(corrigido)**: os esforços saíam sem ele, até 1,45 vez menores |

## Laje nervurada, treliçada e de vigota

| Estado-limite | Item | Situação |
|---|---|---|
| Geometria (mesa, entre-eixo, nervura) | 13.2.4.2 | verificado (`GeometryOk`) |
| Flexão da nervura (T) | 17.2.2 | verificado |
| Cortante da nervura | 13.2.4.2, 19.4.1 ou 17.4 | verificado pelo entre-eixo; na bidirecional, cortante pelo equilíbrio dos momentos da casca equivalente (picos junto a pilar no meio da borda dependem da torção da casca e da região maciça, com a Motor) |
| Punção sobre pilar sem viga | 19.5 | verificado na região maciça da bidirecional, como laje de altura total (PR 1649); sem região, ou com ela a menos de 2d da face, sai "não verificada" |
| Punção em pilar com viga estreita | 19.5 | verificado só na laje entre as vigas, com a cortante das cascas a 2d da face |
| Punção sob viga-faixa | 19.5 | verificado, com os estribos da faixa (19.5.3.3); acima de τRd3 sai "não verificada" |
| Flexão e cortante da região maciça | 17.2.2, 19.4.1 | verificado: momento médio da faixa do pilar na face dele (PR 1649); cortante fora do contorno C' da punção |
| Flexão da mesa entre nervuras | 13.2.4.2 | verificado com entre-eixo acima de 65 cm, também sob parede lançada na laje, e sob força num nó da mesa com qualquer entre-eixo, com punção (19.5) e cortante (19.4.1) da mesa (`RibbedFlange`) e a malha no detalhamento; também na capa da treliçada e da de vigota; momento na mesa e força no contorno, pendência `MESA_CARGA_CONCENTRADA` |
| Flecha e fissuras | 17.3 | verificado com a grelha das nervuras (`RibbedServiceOf`); quando a conta não sai, pendência `NERVURADA_SEM_ELS` |

## Laje protendida

| Estado-limite | Item | Situação |
|---|---|---|
| ELU de flexão com cabos | 17.2.4 | verificado (`PrestressedUltimate`) |
| Tensões em serviço e ELS-F/ELS-W | 17.2.4.3, 13.4.2 | verificado (média da faixa, #1028) |
| Força cortante | 19.4.1 | verificado por faixa (`PrestressedShear`), com a compressão da protensão e o alívio do cabo inclinado **(corrigido)**: não era verificada nem avisada |
| Espessura mínima | 13.2.4.1 | verificado: 15 cm sobre vigas, 16 na lisa (14 com capitel); ℓ/42 e ℓ/50 não são conferidos |
| Laje em balanço | Tabela 13.2 | verificado: γn no momento e na cortante **(corrigido)**: saíam sem ele |
| Flecha | 17.3.2.1 | verificado (elástica × (1 + φ); fissurada por Branson) |
| Punção com cabos | 19.5.5 | verificado |
| Perdas de protensão | 9.6 | verificado no Motor (atrito e encunhamento); progressivas pelo critério |

## Sapata

| Estado-limite | Item | Situação |
|---|---|---|
| Tensão no solo e área comprimida | NBR 6122 7.6.2 | verificado (`SOLO`, `AREA_COMPRIMIDA`) |
| Tombamento e deslizamento | NBR 6122 | verificado (`TOMBAMENTO`; `DESLIZAMENTO` na isolada, na de divisa e na associada, com o μ na fundação; na de divisa, com o empuxo da viga alavanca) |
| Bielas e tirantes (rígida) | 22.6.2.2, 22.6.3 | verificado (`BIELA_PILAR`, `BIELA_TRACAO`) |
| Sapata flexível | 22.6.2.3 | isolada, de altura constante e pilar comprimido: verificada como laje, com a nota `SAPATA_FLEXIVEL`; piramidal, com pilar tracionado, de divisa ou associada: erro, não é dimensionada |
| Malha gravada | 22.6.4.1.1 | verificado (`ARMADURA_ADOTADA`) |
| Cobrimento | 7.4.7.2, Tabela 7.2 | verificado (`COBRIMENTO`), pilar sob aterro pendente `COBRIMENTO_PILAR_SOLO` |
| Divisa, associada, viga alavanca | 22.6 | verificado (`VIGA_ASSOCIADA`, `VIGA_ALAVANCA_SECAO`, `VIGA_ALAVANCA_BARRAS` e `VIGA_ALAVANCA_FLECHA`; sem seção ou barras gravadas, pendente `VIGA_ALAVANCA`) |
| Arrancamento dos chumbadores (cone) | ACI 318-19 17.6.2 | frente Ligações |

## Bloco sobre estacas

| Estado-limite | Item | Situação |
|---|---|---|
| Carga nas estacas | 22.7, NBR 6122 | verificado (`ESTACAS`) |
| Ângulo das bielas | 22.3.1 | erro `ANGULO_BIELA` fora de 0,57 a 2 |
| Bielas junto ao pilar e à estaca | 22.7 | verificado (`BIELA_PILAR`, `BIELA_ESTACA`) |
| Tirantes e malha | 22.7.4 | verificado; triângulo e polígono com os tirantes na posição "lado"; só com malha em a e b, pendência `MALHA_NAO_VERIFICADA` |
| Estacas tracionadas | 22.7 | erro `ARRANCAMENTO` |
| Estacas em linha | — | erro `ESTACAS_EM_LINHA` quando o momento transversal não tem viga baldrame que o leve |

## Escada

| Estado-limite | Item | Situação |
|---|---|---|
| Flexão do lance | 17.2.2 | verificado (`Stair.Design`) |
| Cortante sem estribos | 19.4.1 | verificado (VRd1) |
| Armadura de distribuição | Tabela 19.1 | verificado |
| Flecha e fissuras | 17.3.2.1, 17.3.3.2 | verificado (`Stair.Service`) |

## Muro de arrimo

| Estado-limite | Item | Situação |
|---|---|---|
| Tombamento, deslizamento e tensão no solo | NBR 11682 / 6122 | verificado (`RetainingWall.Check`) |
| Flexão de fuste, ponta e talão | 17.2.2 | verificado |
| Cortante sem estribos | 19.4.1 | verificado |
| Fissuras no fuste, na ponta e no talão | 17.3.3.2 | verificado: saem barras que atendem o limite de 0,3 mm, com a carga toda como frequente **(corrigido)** |
| Ancoragem do fuste na base | 9.4.2.5 | verificado, com a dobra para a ponta **(corrigido)** |
| Nó do fuste com a base | 21.4 | não verificado: a tela e o assistente avisam; sem ponta, a terra abre o canto |
| Estabilidade global do talude | NBR 11682 | não se aplica: é de geotecnia, fora do programa |

## Reservatório

| Estado-limite | Item | Situação |
|---|---|---|
| Flexão de paredes e fundo | 14.7, 17.2.2 | verificado (γf = 1,2 da água, 11.4.1.3) |
| Cortante sem estribos | 19.4.1 | verificado |
| Fissuras (estanqueidade) | 13.4.2, 17.3.3.2 | verificado: armadura sobe até o limite do critério |
| Tração que uma parede passa à outra e ao fundo | 17.2.2, 17.3.3.2 | verificado no cálculo da caixa inteira **(corrigido)**: a faixa vertical não a tinha nem dava a armadura horizontal |
| Flecha do fundo | 17.3.2.1 | não verificado: a tela avisa; lançar o fundo como laje maciça |

## Consolo

| Estado-limite | Item | Situação |
|---|---|---|
| Tirante e biela | 22.5, NBR 9062:2017 | verificado (`Corbel`), Hd mínimo pelo tipo de apoio |
| Consolo muito curto | 22.5.1.4 | verificado (atrito e τwu) |
| Armadura de costura | 22.5.2.4 | verificado |
