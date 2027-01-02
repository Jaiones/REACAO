# Versões do Reação

Registro das versões publicadas. O roteiro está em [docs/roteiro.md](docs/roteiro.md).

## Não publicado (no main desde a V0.3.0)

O main já passou do escopo da v0.4 (aço e estabilidade): entraram em paralelo as frentes da v0.5 à v0.8, o concreto e a ponte OpenFOAM. O que segue é o resumo por área; o detalhe de cada item, com o PR, está em [docs/roteiro.md](docs/roteiro.md).

> **Aviso técnico.** Ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto.

### Correções contra a segurança (o programa avisa ao abrir)

Ao abrir um projeto gravado antes de uma destas correções, o Reação diz o que refazer e seleciona no modelo os elementos tocados (lista em `src/Reacao.Editor/Session/SafetyFixes.cs`; nível gravado no arquivo desde o formato 50). Esta lista está fechada: desde 02/01/2027 cada correção nova é um arquivo em [`src/Reacao.Editor/Session/Correcoes`](src/Reacao.Editor/Session/Correcoes/LEIAME.md), sem número (ADR 0291).

1. #1029: Emendas parafusadas: verifique de novo (mesa na seção dos furos).
2. #1034: Galpões gerados: gere de novo (terças e longarinas com carga a menos).
3. #1055: Bases de pilar tubular engastadas: verifique de novo (momento ignorado).
4. #1059: Sapatas de galpão leve: verifique de novo (tombamento com pilar tracionado).
5. #1119: Vento em planta L, T ou U: gere de novo (cobertura).
6. #1139: Vigas de concreto com torção, flexo-tração ou armadura editada: verifique de novo.
7. #1140: Galpões gerados: gere de novo (mesa interna travada onde não devia).
8. #1105: Tubos retangulares e oblongos à flexão: verifique de novo (até 17 % e 31 % contra a segurança).
9. #1169: Vento em planta L, T ou U: gere de novo (paredes do pátio e canto reentrante).
10. #1178: Madeira colada: verifique de novo (k_mod3 das emendas dentadas).
11. #1191: Galpões gerados: gere de novo (terça sem girar com o telhado).
12. #1197: Cargas de pano, punção de borda e de canto e lajes desenhadas no sentido horário: verifique de novo.
13. #1206: Lajes contínuas: verifique de novo (armadura negativa até 47 % menor).
14. #1220: Cantoneiras simples: verifique de novo (cortante não verificada).
15. #1228: Vigas que recebem laje: verifique de novo (cortante junto ao pilar).
16. #1245: Lajes finas, muros, escadas, reservatórios e vigas de alavanca: verifique de novo (armadura de compressão).
17. #1258: Blocos sobre estacas e sapatas de divisa ou associadas: verifique de novo.
18. #1261: Vento em prédio de vários pavimentos: gere de novo (torção da excentricidade).
19. #1263: Pilares com excentricidade diferente no pé e no topo: verifique de novo.
20. #1275: Pavimentos copiados para outro pé-direito com carga nos pilares: confira a altura das cargas.
21. #1278: Vigas-parede, balanços curtos, escadas, consolos, muros e reservatórios: verifique de novo.
22. #1282: Torres de cantoneira com pé engastado: verifique de novo as bases.
23. #1288: Galpões com ponte rolante: gere a ponte de novo (cortante até 31 % menor).
24. #1294: Sapatas: verifique de novo (área comprimida mínima da base).
25. #1301: Muros de arrimo: verifique de novo (peso como ação favorável).
26. #1322: Cargas em posição relativa lançadas depois de mover um nó: confira a posição.
27. #1319: Bases engastadas de pilar de perfil I: verifique de novo (solda do pilar na placa).
28. #1348: Lajes por faixas em plano inclinado com pressão normal (vento no telhado): calcule de novo.
29. #1348: Laje nervurada em grelha com fator de rigidez abaixo de 1: refaça a estabilidade global.
30. #1387: Lajes com o contorno começando por um lado em Y, com lado inclinado ou com cabos: verifique de novo (armaduras de x e y trocadas).
31. #1356: Emendas com talas: verifique de novo (rasgamento da tala e da mesa).
32. #1356: Pés de escada: verifique de novo (tração com corte no chumbador).
33. #1356: Chapa de extremidade estendida, joelho e cumeeira: verifique de novo (pressão de contato na cortante).
34. #1365: Sismo por espectro com modos abaixo de 90 % da massa: aumente os modos e calcule de novo.
35. #1313: Vigas I com carga concentrada no meio do vão: verifique de novo (alma sob a carga, NBR 8800 5.7).
36. #1405: Vigas mistas: verifique a flecha de novo (saía de 2 a 3 vezes menor).
37. #1419: Peças compostas de madeira: verifique de novo (flecha da viga com pinos até 4 vezes menor, torção sem conta).
38. #1420: Vão ou pé-direito mudado depois de lançado: confira K·L, Lb e travamentos digitados em metros e o contorno dos panos de fechamento (ficavam nas medidas antigas).
39. #1331: Treliças de tubo com barras soldadas no banzo em mais de um plano: verifique de novo os nós (fator μ e tipos misturados).
40. #1416: Nós soldados de tubo com o banzo fletido no nó: verifique de novo (momento do banzo em n_p, EN 1993-1-8).
41. #1372: Ligações de vigas que apoiam laje: verifique de novo e refaça o memorial (saíam não verificadas e escondiam reprovações).
42. #1379: Pilares mistos com sucção do vento e barras de aço com carga localizada, torção ou formado a frio: verifique de novo (flexão do misto sem verificação; o resto passa a pendência).
43. #1423: Lajes nervuradas em duas direções: calcule e verifique de novo (a casca torcia como laje maciça; momento positivo da nervura até uns 35 % menor).
44. #1443: Projetos com P-Delta ligado (galpões e prédios gerados saem assim): memoriais, verificações e trocas de perfil pedidos ao assistente saíam em 1ª ordem; refaça-os (o botão Calcular já fazia a 2ª ordem).
45. #1447: Ligações gravadas antes de o arquivo guardar a geometria da geração: se algum nó foi movido ou alguma barra girada depois de gerar as ligações, gere-as de novo (as peças seguiam a geometria antiga, sem aviso).
46. #1448: Fundações em cotas diferentes: refaça a estabilidade global (γz, B2 e α viam só os pilares da base mais funda e saíam errados, para mais ou para menos).
47. #1446: Pilares de concreto sem viga ou laje travando uma direção num nível: verifique de novo (o comprimento de flambagem era o do lance, não o até o travamento).
48. #1446: Vigas e lajes de concreto com mais de uma combinação frequente ou quase permanente (vento): verifique de novo fissuras e flechas (só a primeira da lista entrava).
49. #1446: Sapatas: verifique de novo (o tirante não tinha armadura mínima).
50. #1446: Lajes treliçadas e de vigota: a armadura positiva saía da vigota engastada, menor que a da biapoiada; confira a vigota.
51. #1455: Lajes sobre viga com trecho rígido para o lado (pilar fora do eixo da viga): calcule e verifique de novo (a borda da laje ficava solta da viga, sem aviso).
52. #1457: Sapatas com momento: verifique de novo (quando a base descola no ELU, a face de cima da aba fica tracionada pelo peso da sapata e do aterro, e isso não era verificado).
53. #1459: Barras de aço giradas de 180° com travamento de mesa, correntes ou telha: verifique de novo (a mesa de cima era tomada como a de baixo, e a gravidade como sucção).
54. #1460: Lajes maciças vizinhas: refaça as barras e as folhas de laje (o negativo da borda comum saía com a armadura da laje de menor número, menor que a da sacada ao lado).
55. #1466: Ligações de topo de pilar (tê, assento, console, chapas ou tês de momento, dupla cantoneira), joelho e cumeeira com mísula, console enrijecido e cartela: verifique de novo (parafusos acima do pilar, solda da ponta da mísula e da cartela contada onde não encostava).
56. #1468: Cartelas de contraventamento e de mão-francesa: gere-as de novo (no banzo U a chapa podia encostar só na ponta da aba, com o filete fora de 60° a 120°; com cantoneira ou U, em parte dos planos, a chapa ficava do lado da outra aba, longe dos parafusos; na barra girada, a borda ficava afastada da mesa).
57. #1473: Vigas e pilares de concreto: refaça as barras e as folhas de armação (na troca de passo dos estribos da viga e entre lances do pilar sobrava um vão maior que o passo, e a espera do pilar podia ficar para fora do estribo do lance de cima).
58. #1474: Nós soldados de treliça de U: verifique de novo (a barra de alma que chegava ao banzo pelo lado da alma, sem aba onde soldar, era verificada como encaixada; gire esse banzo 180° e gere as ligações de novo).
59. #1471: Chapa de topo de montante sobre pilar, toco de diagonal I e mão-francesa: gere de novo (a solda de fora da chapa de topo e, no topo do pilar, metade da do toco ficavam sem onde apoiar; o parafuso da mão-francesa ficava na ponta da cantoneira, sem a distância à borda que a conta usa).
60. #1479: Sapatas com força horizontal, momento ou pilar tracionado: verifique de novo (o deslizamento usava fator 1,5 em serviço e o arrancamento e o tombamento contavam 0,9 do peso; pela NBR 6122:2019, 6.2.1.1.2, o ELU com o peso dividido por 1,2 e o atrito por 1,4). No galpão IBLab, 6 das 10 sapatas passam a reprovar no deslizamento e o ajuste automático as resolve com 15 a 18 cm a mais na base.
61. #1477: Sapatas com pilar retangular: confira a posição do pilar (a geração de sapatas punha o lado maior do pilar sempre na direção a, girando a sapata em 90° quando o lado maior estava em Y).
62. #1478: Nervuradas com região maciça e sacadas: verifique de novo e refaça as barras e as folhas de laje (as barras de cima da região maciça não tinham gancho nem ancoravam até a face do pilar de borda, o positivo dentro dela não tinha barra embaixo, e a sacada sem viga dos lados saía sem barra de cima na outra direção).
63. #1483: Lajes de concreto (maciças, nervuradas e de vigota) sobre vigas: verifique a flecha de novo (a descida das vigas levava a fissuração e a fluência da laje, e não as da viga; com a não linearidade de 15.7.3, a flecha elástica voltava à rigidez integral pelo 0,4 das vigas em vez do 0,3 da laje). Na vigota sobre vigas, a flecha cai; na laje maciça sobre viga fissurada, pode subir.
64. #1481: Nós soldados de treliça de U: gere-os de novo (o cordão contava a borda da aba onde fica a barra vizinha e o lado errado das abas da barra de alma; as pontas não eram recortadas).
65. #1482: Vigas de concreto com pilar na ponta da corrida e pilares do último lance: refaça as barras e as folhas (a barra de cima da viga parava no pilar com gancho de 8φ, e a do pilar no nó, no meio da altura da viga, sem completar a ancoragem; agora a da viga desce pelo nó, a do pilar sobe até o topo da viga e dobra, e a verificação aponta quando não cabe).
66. #1485: Barras com limite de flecha ativa (depois da parede) no critério: verifique de novo (o cálculo não lia esse limite; nas vigas de concreto passa a ser verificado pela Tabela 13.3 da NBR 6118, e nas de aço e de madeira vira pendência).
67. #1486: Fundações de pilar de aço com aterro: verifique de novo e refaça as barras (a fundação ficava logo abaixo da placa, sem o pilarete até ela: o momento da força horizontal no aterro e o peso do pilarete ficavam de fora, e o pilarete não tinha armadura).
68. #1489: Lajes maciças de concreto: verifique a flecha e as fissuras de novo (só o momento positivo contava: a laje em balanço saía com a flecha da seção sem fissura, e a abertura de fissuras em cima dos apoios não era verificada). Nas demais lajes a flecha costuma cair, porque a fissuração passa a entrar trecho a trecho.
69. #1490: Bases sobre pilarete (sapata com aterro) e nós soldados de treliça de U: verifique de novo (o cone dos chumbadores usava as bordas da sapata, e não as faces do pilarete, e não pedia a armadura de suspensão; a ponta da barra de alma não levava o momento do cordão fora do eixo).
70. #1492: Barras de perfil de catálogo: calcule e verifique de novo (a flecha e os deslocamentos passam a somar a deformação por cortante da alma, viga de Timoshenko, com a área de cisalhamento do catálogo: uns 3% a mais com L/h 20 e 10% a 15% com L/h 8 a 10 numa viga I).
71. #1499: Duplas cantoneiras em Z ou opostas pelos vértices: verifique a esbeltez de novo (o limite de 200 ou 300 era conferido nos eixos horizontal e vertical da dupla, e não no eixo inclinado de menor inércia; a esbeltez saía até um terço menor).
72. #1496: Pilares de concreto do último lance: refaça as barras e as folhas (no pilar mais largo que a viga do topo, as barras subiam fora da largura da viga, fora do concreto, e a ancoragem passava; agora desviam a 1:6 para dentro dela ou param no topo do pilar, e a verificação aponta quando a perna não basta).
73. #1496: Blocos com estacas fora de polígono regular: verifique de novo e refaça as barras (com momento no pilar, o tirante de cada direção somava as estacas de um lado, mas as barras saem divididas por igual entre as filas de estacas, e a fila mais carregada ficava com menos aço do que pede; agora cada fila leva o tirante da pior).
74. #1503: Sapatas de divisa e associadas: verifique de novo (sapata flexível na largura, com h menor que um terço de b menos o lado do pilar, passava pelo modelo de bielas da rígida, sem aviso; agora sai como não verificada até a altura subir).
75. #1518: Vigas de concreto que terminam em pilar com mais de uns 30 cm na direção delas: refaça as barras e as folhas (a barra de cima pedida só em parte no apoio parava logo depois do eixo do pilar, sem gancho e sem ancoragem; agora vai à face de fora com gancho).
76. #1520: Cartelas parafusadas de cantoneira (simples ou 2L costas com costas): gere-as de novo (a linha de furos ficava no centroide da cantoneira, perto do dorso, e a porca batia na outra aba; agora vai no meio da aba ligada).
77. #1522: Mãos-francesas opostas no mesmo nó do banzo (cada uma com a sua cartela): gere-as de novo (a aba de fora de uma cantoneira entrava na cartela da outra; agora cada ponta recua até a bissetriz e cada cartela é aparada nela).
78. #1524: Lajes de concreto: refaça as barras e as folhas (na borda que a laje vizinha cobre só em parte, o resto da borda ficava sem o negativo de borda, só com a malha; e a ponta das barras na viga estreita sem laje do outro lado, a primeira barra junto da borda e o gancho da região maciça ficavam abaixo do cobrimento).
79. #1526: Mãos-francesas opostas no mesmo nó do banzo: verifique de novo (a cartela aparada na bissetriz deixa a solda no apoio fora da linha da força, e agora a solda leva também o momento N·e).
80. #1527: Cartela no mesmo nó de outra ligação: verifique de novo (a cartela que atravessa uma barra cortada pela outra ligação, como a da mão-francesa no vão do banzo U sobre as barras da treliça, passava; agora reprova como não montável).
81. #1530: Vigas de concreto com torção: refaça as barras e as folhas (os estribos e as barras automáticos saíam só da cortante e da flexão, sem o aço de torção que a verificação calculava, e nada avisava; agora ele entra, com barras nas laterais, e a torção pequena que é desprezada sai dita no memorial).
82. #1532: Lajes de concreto: refaça as barras e as folhas (borda apoiada por várias vigas seguidas, nenhuma com a metade da borda sozinha, saía como borda livre: sem o negativo de borda, só com a malha).
83. #1533: Vigas de concreto com pilar na ponta da corrida: verifique de novo e refaça as barras e as folhas (em pilar estreito a barra de baixo não ancorava, e só a tela de detalhamento mostrava; agora grampos em U completam a ancoragem, mais barras vão até o apoio onde eles não bastam, e a que não fecha reprova a viga no resumo e no memorial).
84. #1534: Mão-francesa no banzo U com as barras da treliça encaixadas no mesmo nó: gere de novo (a cartela no vão entre as abas atravessava as pontas delas; agora ela vai embaixo da alma do U).
85. #1537: Vigas de concreto contínuas sobre apoios simples, sem pilar: verifique de novo e refaça as barras (o momento positivo podia ficar abaixo do que o vão tem com engastamento nos apoios internos, o mínimo da NBR 6118, 14.6.6.1).
86. #1539: Vigas de concreto com torção: refaça as barras e as folhas (as barras laterais terminavam retas no nó, sem ancorar no apoio; agora seguem pelos apoios da linha de vigas e fecham em U nas pontas).
87. #1540: Pilares-parede e pilares com esbeltez acima de 90: verifique de novo (com momentos de sinais contrários nas pontas, o momento total podia ficar abaixo do momento mínimo com 2ª ordem da NBR 6118, 11.3.3.4.3 e 15.3.2).
88. #1540: Vigas-parede de concreto: verifique de novo (o tirante saía até 20 % menor, com o braço de alavanca de viga esbelta).
89. #1541: Lajes nervuradas em duas direções: verifique de novo e refaça as barras e as folhas (as nervuras de cima podiam ficar com até 5 % menos aço, sem a altura útil da segunda camada; e a direção de menor momento levava o aço da outra, agora cada uma com o seu).
90. #1549: Prédios com efeito construtivo e P-Delta ligados: calcule e verifique de novo (as combinações com P-Delta saíam sem o efeito construtivo, e o momento de vigas e pilares podia ficar menor, mais nos andares de cima).
91. #1550: Vigas de concreto que terminam em outra viga, sem pilar no nó: verifique de novo e refaça as barras e as folhas (as barras paravam antes do eixo da viga que apoia, sem ancorar, e nada avisava; agora vão à face de fora dela, a ancoragem é verificada e a que não fecha reprova a viga).
92. #1552: Consolos e dentes Gerber: verifique de novo (faltava o coeficiente adicional 1,2 da NBR 6118, 22.2; e a biela do dente ia só até a face da viga, não até a armadura de suspensão, o que deixava o tirante com perto da metade num exemplo de livro).
93. #1566: Pilares de concreto: verifique de novo e refaça as barras e as folhas (a flexo-compressão punha 8 barras a cobrimento + 1,5 cm; com φ 25 e estribo φ 6,3 elas ficam a cobrimento + 1,9 cm e o aproveitamento saía até uns 5 % menor; agora a verificação usa as barras e o estribo do detalhamento, no lugar deles, e as automáticas sobem até passar).
94. #1569: Vigas de concreto com pilar ou viga de apoio na ponta da corrida: verifique de novo e refaça as barras e as folhas (a ancoragem na ponta contava a dobra da barra de cima duas vezes, uns 3φ, e a força na face do apoio saía sem o diagrama decalado e, em cima, sem a torção: até uns 12 % menos aço ancorado do que o necessário).
95. #1570: Vigas largas de concreto: verifique de novo e refaça as barras e as folhas (o estribo saía sempre com 2 ramos, sem conferir a distância máxima entre eles na largura; agora sai com 4 ou mais onde a NBR 6118, 18.3.3.2, pede, e o gravado com ramos afastados demais reprova; quem gravou 4 ramos tinha só o estribo de fora na lista de ferros e nas folhas).
96. #1572: Sapatas piramidais: verifique de novo (quando a base descola, a face de cima da aba era conferida como se a sapata tivesse a altura cheia na largura toda; com as rampas, o módulo da seção cai para perto da metade, e agora a conta usa a seção real).
97. #1573: Vigas de concreto: verifique de novo e refaça as barras e as folhas (a altura útil contava as barras a cobrimento + 1,5 cm da face ou só a 1ª camada; com bitola grossa ou em mais de uma camada, podia faltar aço sem aviso. As barras automáticas também não somavam a tração normal nem a armadura de compressão. Agora valem os centros reais das barras, e a armadura mínima não se soma mais à parte da tração).
98. #1578: Pilares de concreto: refaça as barras e as folhas, e as das fundações deles (o traspasse das esperas contava só compressão e a bitola do lance de baixo; onde o momento traciona as barras no pé do lance de cima, comum nos últimos pavimentos, ele saía curto, de 21 para até uns 90 cm com φ 10 num prédio de teste, e barras finas de baixo podiam não cobrir a armadura pedida em cima; agora valem a maior bitola e a tração, as barras automáticas de baixo cobrem a armadura de cima e, nas gravadas que não cobrem, saem esperas próprias com a bitola de cima).
99. #1582: Vigas de concreto em balanço com outra viga chegando na ponta (sacadas com viga de borda): verifique de novo a flecha (a ponta era tomada como apoio e a flecha saía contra a corda, quase zero; agora vale o balanço inteiro até o apoio).
100. #1582: Vigas de concreto que apoiam a ponta de outra: verifique de novo e refaça as barras e as folhas (a armadura de suspensão era cobrada da viga que passa no nó mesmo quando é ela que se apoia na outra, e a que recebe a carga ficava sem aviso; agora o sentido da força diz qual delas apoia).
101. #1582: Pilares de concreto retangulares com torção (viga excêntrica ou em balanço no pilar): verifique de novo e refaça as barras e as folhas (a torção do pilar não era verificada nem avisada; agora entra nas bielas com a cortante, nos estribos e nas barras, e no pilar circular fica como pendência).
102. #1587: Blocos sobre estacas com momento, pilar tracionado ou estacas a mais de três alturas do bloco: verifique de novo e refaça as barras e as folhas (a estaca tracionada no ELU passava sem aviso no bloco em polígono regular, e a armadura de suspensão não era pedida; agora saem as barras de cima, a armadura da estaca que sobe ao topo e os estribos de suspensão. Nos outros arranjos, a malha era conferida com a combinação de maior tensão na biela, que nem sempre é a de maior tração).
103. #1589: Pilares retangulares de concreto com barras no meio da face e viga chegando nela: verifique de novo e refaça as barras e as folhas onde a armadura mudar (essas barras saem do centro para a barra da viga passar, e a flexo-compressão, a envoltória da tela e o espaçamento contavam com elas no centro; num prédio de teste a resistência caiu até 4,4 % e um dos 144 lances deixou de atender; agora valem as posições em que as barras são montadas, nos dois sentidos de cada momento).
104. #1591: Pilares de concreto com barras a mais no lance de cima, ou com bitola ou seção que muda de um lance para o outro: verifique de novo e refaça as barras e as folhas onde a armadura mudar (o limite de 8 % de Ac na emenda contava só o dobro das barras do próprio lance, sem as do lance de baixo e as esperas próprias; num prédio de teste, uma troca de barras chegou a 8,95 % sem aviso. A soma agora é verificada, e o que o detalhamento do pilar não fecha reprova no resumo e no memorial, não só na tela de detalhamento).
105. #1586: Vigas de concreto em balanço com outro vão depois do apoio, ou com viga na ponta: verifique de novo a flecha (só 15 % do balanço entrava como trecho de momento negativo, e a fissuração do resto era medida pelo momento positivo, quase nulo; agora vale o trecho negativo do diagrama, e a flecha pode dobrar).
106. #1586: Vigas de concreto com torção e barras grossas ou cobrimento grande: verifique de novo e refaça as barras e as folhas (o centro da barra do canto era tomado a 4,5 cm da face; quando ele fica mais dentro, a área da seção vazada de torção é menor e pode faltar aço; agora vale a barra do detalhamento).
107. #1592: Sapatas de divisa com viga alavanca: refaça a viga (a cortante mostrada era só a do vão, R1d − N1d; dentro da sapata, junto à face interna do pilar de divisa, ela é várias vezes maior, 410 contra 79 kN num exemplo de livro, e os estribos podiam faltar; agora a verificação tem os dois trechos, com a seção e as barras gravadas).
108. #1593: Vigas de concreto divididas em mais de uma barra (por pilar que nasce nela, por viga que se apoia nela ou pela malha da laje): verifique de novo a flecha (cada barra era medida entre as próprias pontas e comparada com ℓ/250 do próprio trecho, mesmo unidas em peça; agora vale o vão entre os apoios).
109. #1593: Vigas de concreto com pilar que nasce nelas: verifique de novo e refaça as barras (o pilar só para cima contava como apoio: o vão da instabilidade lateral e o da redistribuição saíam curtos, a armadura de suspensão da viga que chega ali não era avisada, e o trecho curto podia sair como viga-parede, não verificado).
110. #1593: Projetos calculados com desaprumo em Y, em −X ou na diagonal: calcule e verifique de novo (o pilar inclinado mudava de eixos locais e entrava com a seção girada, 90° com o desaprumo em Y, no concreto e no aço).
111. #1593: Lajes de projetos calculados com desaprumo: verifique de novo a flecha (as vigas eram procuradas na posição inclinada e não apareciam: a flecha total saía até a metade; as regiões maciças também não eram vistas).
112. #1596: Sapatas de divisa e associadas: verifique de novo e refaça as barras (a armadura era a da combinação com a biela ou a cortante mais carregada, e não a maior entre as combinações: podia faltar aço, quase 10 % na face de cima de uma associada; agora cada armadura sai pela pior combinação dela).
113. #1597: Vigas sob laje com "Considerar no cálculo" ligado na disposição da seção: calcule e verifique de novo e refaça as barras (com o topo da viga no nó, a laje virava mesa da viga: parte do momento saía como tração na capa, que ninguém arma, e a viga pedia menos aço; no P-Delta, com vigotas, o cálculo parava).
114. #1599: Sapatas associadas: verifique de novo e refaça as barras (com largura menor que cinco vezes a altura útil ela é viga e pede ao menos o estribo mínimo, que não era pedido com cortante baixa; e a altura útil não descontava o estribo nem a segunda camada da malha, até uns 10 % menos aço em sapata baixa; agora as barras de cima e os estribos entram na lista de ferros e no desenho).
115. #1621: Vigas e lajes de concreto com TRRF definido no critério: verifique o incêndio de novo e, com 90 min ou mais, refaça as barras das vigas (na NBR 15200:2024 a sobra de aço não reduz mais o c1 da viga, até 7 mm a menos de exigência; e com 90 min ou mais as negativas da viga contínua ficam mais longas, e a laje contínua ou lisa sem negativa longa usa uma tabela mais exigente).
116. #1624: Pilares circulares de concreto sobre fundação ou em laje sem vigas: verifique de novo a punção, as sapatas e os blocos (o pilar entrava como quadrado de lado igual ao diâmetro, com 27 % a mais de perímetro e de área: a tensão junto ao pilar saía até 22 % menor, e a punção em C', uns 10 %).
117. #1624: Lajes nervuradas em duas direções: verifique de novo e refaça as barras onde a armadura mudar (a laje equivalente tinha o efeito de Poisson de uma maciça, que as nervuras não têm, e a flecha elástica saía uns 15 % menor que a da grelha das nervuras; em painel retangular o momento do vão menor também saía uns 6 % menor, com lados 1:1,5, e o do vão maior, a mais).
118. #1623: Lajes nervuradas, treliçadas e de vigota contínua: verifique de novo e refaça as barras (nas nervuras em uma direção a cortante saía cerca de um terço menor, sem a parte da capa; a malha da mesa ficava abaixo de 0,9 cm²/m; com entre-eixo acima de 65 cm a mesa não era verificada; e barras de baixo podiam sair sobrepostas em nervura estreita).
119. #1625: Vigas-parede de concreto (vão menor que duas ou três vezes a altura): verifique de novo e refaça as barras (as barras automáticas eram as de viga esbelta, até uns 20 % menos aço que o tirante da verificação, e a armadura gravada não era comparada com ele; agora o tirante vai inteiro aos apoios, com a malha das duas faces, e a viga-parede contínua, que o programa não calcula, sai sem barras).
120. #1625: Vigas de concreto que apoiam outras vigas fora dos pilares: verifique de novo e refaça as barras (os estribos automáticos não incluíam a suspensão, só avisada em nota, e com estribos gravados o aço da torção contava como sobra para ela; agora os estribos junto do apoio já saem com ela).
121. #1626: Pilares retangulares de concreto: verifique de novo e refaça as barras onde os estribos mudarem (os estribos automáticos saíam só da bitola das barras e da torção: a armadura da cortante, e a mínima da seção que fissura, apareciam na verificação e não chegavam às barras).
122. #1626: Vigas e pilares de concreto com tração (tirantes, vigas presas a lajes ou a pórticos com vento): verifique de novo e refaça as barras onde os estribos mudarem (na seção toda tracionada a norma não conta a parcela Vc do concreto, e ela era somada: faltava estribo).
123. #1626: Vigas contínuas de concreto com sobrecarga maior que a carga permanente, ou acima de 5 kN/m²: alterne a sobrecarga entre os vãos (o programa a punha em todos ao mesmo tempo, sem avisar, e o momento positivo do vão podia sair menor).
124. #1626: Vigas T e L de concreto: verifique de novo (a ligação entre a mesa e a alma, 18.3.7, não era verificada: bielas na mesa e armadura transversal, pelo menos 1,5 cm²/m).
125. #1627: Vigas de concreto que terminam em pilar da largura delas e pilares do último lance, com barras de 12,5 mm ou mais: verifique de novo e refaça as barras onde a ancoragem não fechar (o gancho tinha sempre α = 0,7, que a NBR 6118, 9.4.2.5, só dá com cobrimento de 3φ ao lado dele; as barras dos cantos, com 3 cm, não o têm).
126. #1630: Emendas com talas e chapas de cisalhamento com força normal: verifique de novo (nas duas talas da alma da emenda faltavam a flexão com o momento da alma somada à força normal e o rasgamento em bloco; na chapa de cisalhamento, o rasgamento em bloco da chapa e da alma da viga pela força normal, e ela somada à flexão).
127. #1630: Mãos-francesas na mesa inferior da tesoura de perfil I: verifique de novo (junto do ponto de inflexão do momento a NBR 8800:2024, 4.12.3.3, pede o dobro da força e da rigidez do travamento, e a rigidez usa 1,35, não 1/0,75).
128. #1630: Barras tracionadas de madeira: verifique de novo (a esbeltez máxima da peça tracionada, comprimento até 50 vezes a dimensão da seção, NBR 7190-1:2022, 9.3, não era verificada).
129. #1628: Consolos muito curtos (carga a até metade da altura útil da face) com força horizontal: verifique de novo (o tirante podia sair até uns 10 % menor que o do modelo de bielas).
130. #1628: Bases de aço com chumbador tracionado ou levando a cortante, ou com dente de cisalhamento, e a fundação no modelo: verifique de novo (a cabeça do chumbador, o rompimento lateral junto à borda e a quebra da borda do concreto pela cortante, do dente ou dos chumbadores, não eram verificados).
131. #1629: Barras com trecho rígido na ponta: refaça a flambagem e o P-Delta (o trecho rígido entrava sem o momento de 2ª ordem do esforço normal, e a carga crítica saía até 6 % alta).
132. #1631: Flambagem do modelo inteiro com barras: refaça a análise (o fator de carga crítica só via o esforço normal, e a flambagem lateral e a torção das barras ficavam de fora; sem os travamentos no modelo ele pode cair muito).
133. #1634: Vigas e pilares curtos de concreto (até duas vezes a altura) com torção: verifique de novo (nesse trecho a NBR 6118, 17.5.1.2, limita a cortante a 70 % da resistência das bielas, e o limite não era verificado).
134. #1634: Pilares de concreto com emenda no pé: refaça as barras e as folhas de pilar (faltavam os estribos a mais nos terços extremos da emenda, NBR 6118, 9.5.2.4: os ramos somam ali a força de uma barra emendada).
135. #1633: Pilares de concreto que recebem viga rotulada: verifique de novo (a reação entrava no eixo do pilar, sem o momento da excentricidade do apoio e sem aviso).
136. #1638: Vigas contínuas de concreto com barras emendadas: refaça as barras e as folhas de viga (faltavam os estribos a mais nos terços extremos das emendas, NBR 6118, 9.5.2.4).
137. #1638: Vigas de concreto paralelas a vigotas biapoiadas: verifique de novo e some a faixa de laje da nota (a parte da carga que a capa leva a elas, uns 12 % da laje por viga no painel quadrado, ficava fora sem aviso).
138. #1639: Vigas de concreto que acabam em pilar e pilares do último lance: verifique de novo e refaça as barras e as folhas (a barra tracionada que dobra no nó saía com o pino do gancho, 5φ ou 8φ, e a NBR 6118, 18.2.2, pede 15φ com o aço em fyd, na proporção da tensão; em pilar estreito a dobra pode não caber).
139. #1639: Pilares de concreto com cortante acima de Vc ou com torção: verifique de novo e refaça as barras (os estribos seguiam só os limites de pilar, e a NBR 6118, 18.4.3, pede também o passo das vigas).
140. #1639: Vigas e pilares de concreto com estribo de 12,5 mm: refaça as barras e as folhas (o pino da dobra saía com 4φ, e a Tabela 9.2 da NBR 6118 pede 5φ).
141. #1640: Lajes maciças de concreto com borda livre ou abertura, ou com barra maior que a comercial: refaça as barras e as folhas (faltava o U da Figura 20.1 da NBR 6118, item 20.2, e a barra comprida saía inteira, sem o traspasse e a armadura transversal de 9.5.2).
142. #1640: Blocos sobre estacas: refaça as barras e as folhas (faltava a malha de distribuição com 20 % dos tirantes em cada direção, NBR 6118, 22.7.4.1.2).
143. #1632: Ligações com pouca força: verifique de novo (a força mínima não era aplicada; agora é 45 kN no perfil laminado ou soldado, NBR 8800:2024, 6.1.5.2, menos na terça e no tirante redondo, e metade da resistência axial da barra no formado a frio, NBR 14762:2010, 10.1-a).
144. #1645: Pilares de concreto com vigas engastadas no topo: verifique de novo e, no último lance, refaça as barras e as folhas (o nó viga–pilar não era verificado, nem ganhava estribos ou barras inclinadas no canto de cobertura, NBR 6118, 21.4).
145. #1647: Lajes de concreto direto sobre pilares de borda ou de canto: verifique de novo e refaça as barras e as folhas de laje (com o momento invertido pelo vento, a punção descontava a excentricidade em vez de somar; e as barras de cima junto aos pilares saíam pelo pico do nó, quase sempre a mais).
146. #1649: Lajes nervuradas ou treliçadas direto sobre pilares, sem viga no nó: verifique de novo e refaça as barras e as folhas de laje (a punção não era verificada nem avisada).
147. #1652: Pilares de concreto mais forte que o do piso ou da fundação: verifique de novo e refaça as barras e as folhas de pilar (o nó no concreto do piso e o contato com a sapata ou o bloco não eram verificados nem avisados).
148. #1653: Vigas-parede de concreto: verifique de novo e refaça as barras e as folhas (com mesa, seção T ou L, elas passavam pela conta de viga esbelta, sem aviso, e o tirante e a malha saíam a menos; nas ligadas a pilares, a barra de cima do momento no apoio não usava o braço de viga-parede).
149. #1654: Vigas e pilares de aço com furos de ligação nas mesas: verifique de novo (a mesa tracionada com furos perde momento resistente fora da emenda, NBR 8800:2024, 5.4.2.6).
150. #1658: Barras de aço que travam pilares, banzos e vigas (terças, vigas, escoras e tirantes): verifique de novo (a força de contenção, 1% da compressão e 2% de M/h_o da peça travada, não era verificada, NBR 8800:2024, 4.12).
151. #1660: Barras de madeira de telhado e que travam pilares, banzos e vigas: verifique de novo (a força de 1 kN de obra em terças e caibros, NBR 7190-1:2022, 10.2.1, e a do contraventamento das peças comprimidas, 6.6, não eram verificadas).
152. #1662: Ligações com chapa de cisalhamento: verifique de novo as chapas a mais de 89 mm do apoio (espessura máxima, flambagem e torção da chapa não eram verificadas) e as com força normal (o rasgamento era visto para a cortante e para a normal em separado).
153. #1661: Lajes maciças de concreto em balanço (sacadas) com menos de 19 cm, também as lançadas na mesma placa da laje: verifique de novo e refaça as barras e as folhas de laje (os esforços não levavam o γn da NBR 6118:2023, 13.2.4.1, de até 1,45, e a espessura abaixo de 10 cm passava sem aviso).
154. #1663: Ligações com chapa de cisalhamento na alma do pilar ou da viga de apoio e força normal na viga: verifique de novo (a flexão da alma do apoio, puxada ou empurrada pela chapa, não era verificada).
155. #1665: Vigas mistas: verifique de novo e confira na ficha a armadura da laje que cruza a viga (o cisalhamento longitudinal da laje, NBR 8800:2024, L.5.3.4, não era calculado, nem quando o concreto não o resiste).
156. #1665: Diagonais em perfil I emendadas na cartela e emendas de viga ou pilar: verifique de novo (o calço entre a alma e a cartela, 6.5.7.2, a pega acima de 5 diâmetros, 6.3.7, e a ligação longa, 6.3.8, não reduziam os parafusos, NBR 8800:2024).
157. #1667: Vigas de concreto de seção T ou L com momento negativo: verifique de novo e refaça as barras e as folhas de viga (a armadura mínima de cima contava só a alma, sem a mesa tracionada, NBR 6118:2023, 17.3.5.2.1).
158. #1667: Lajes lisas com menos de 19 cm que passam dos últimos pilares: verifique de novo e refaça as barras e as folhas de laje (o trecho em balanço não levava o γn da NBR 6118:2023, 13.2.4.1).
159. #1676: Lajes maciças de concreto com menos de 16 cm: refaça as barras e as folhas de laje (na borda apoiada o negativo ficava com 1φ a 6φ retos depois da dobra, e o gancho de ângulo reto da NBR 6118:2023, 9.4.2.3, pede 8φ; agora sai semicircular).
160. #1676: Sapatas piramidais: refaça as barras e as folhas de fundação (o gancho da malha parava na altura da borda com menos de 8φ retos, NBR 6118:2023, 9.4.2.3; agora sai semicircular).
161. #1676: Vigas de concreto que acabam em pilar com barras de cima em duas camadas: verifique de novo e refaça as barras e as folhas (as camadas dobram no mesmo plano, e a NBR 6118:2023, 18.2.2, multiplica o pino pelo número delas).
162. #1676: Pilares de concreto com emenda ou esperas da fundação: refaça as barras e as folhas de pilar e de fundação (faltava o estribo a até 4φ além da ponta de baixo das barras emendadas, NBR 6118:2023, 9.5.2.4.2).
163. #1684: Lajes e paredes de concreto com barras de 5 mm: verifique de novo e refaça as barras e as folhas (o fio de 5 mm é CA-60, com a aderência η1 = 1,00 da NBR 6118:2023, Tabela 8.2, e era contado com a do CA-50, 2,25: a ancoragem e o traspasse saíam com 37 % do comprimento e a abertura de fissuras com 44 % do valor).
164. #1692: Vigas de concreto que se apoiam em outras vigas fora dos pilares: verifique de novo (onde a viga de apoio é mais baixa ou acaba no nó, a ancoragem das barras de baixo saía atendida sem ter sido calculada, NBR 6118:2023, 18.3.2.4.1; agora fica pendente ou é conferida).
165. #1693: Pilares de concreto que acabam em viga alinhada com o topo deles ou que nascem em viga: verifique de novo e refaça as barras e as folhas (as barras de cima acabavam retas, sem conferir a ancoragem, e as esperas do pé não eram verificadas nem saíam no desenho e na lista, NBR 6118:2023, 9.4.2.1 e 9.4.2.5).
166. #1693: Sapatas de divisa com viga alavanca e atrito da base gravado: verifique de novo o deslizamento (o empuxo que a viga, engastada no pilar, faz na base não entrava).
167. #1693: Pilares de concreto em projeto com vento: verifique de novo (o deslocamento horizontal pelo vento não era verificado nem avisado: H/1700 no total e Hi/850 entre pavimentos, NBR 6118:2023, Tabela 13.3).
168. #1699: Lajes sobre pilares com mais de um vão na mesma placa: verifique de novo a flecha (o limite ℓ/250 usava o lado da placa inteira, e não o vão entre os pilares: 112 mm no lugar de 28 mm numa placa de 4 vãos de 7 m, NBR 6118:2023, 13.3).
169. #1699: Lajes nervuradas com região maciça sobre o pilar: verifique de novo a flexão, a punção e as fissuras dela (com mais armadura do que cabe em φ20 a cada 8 cm, a região saía como atendida e a punção contava a armadura pedida, e não a que cabe; a fissura em cima da região não era verificada).
170. #1699: Lajes nervuradas com cubeta do catálogo: verifique de novo o cortante, o incêndio e as barras das nervuras (valia a largura média da nervura, e não a menor, NBR 6118:2023, 19.4.1: até 42 % a mais de resistência ao cortante).
171. #1699: Lajes com a borda a milímetros do eixo da viga ou com viga torta em planta: calcule e verifique de novo a laje, as vigas e os pilares (a laje ficava solta da viga, sem aviso: a viga saía com até metade do momento).
172. #1703: Pilares de concreto com o topo sem viga nem laje em alguma direção: verifique de novo e refaça as barras (a flambagem usava ℓe = ℓ, e não 2ℓ, NBR 6118:2023, 15.6: pilar de 25 × 60 com 13,90 m, λ = 385, saía como atendido, e um de 6 m pede 4 vezes o aço).
173. #1703: Lajes nervuradas em duas direções com região maciça: verifique de novo e refaça as barras (o momento de cima da nervura era lido no centro da casca, e não na borda do maciço: 26 no lugar de 35 kN·m por nervura; e a cortante da região maciça muda com a malha: com malha grossa sai uma pendência).
174. #1704: Lajes de concreto sobre pilar fora do eixo da viga, mas na largura dela: calcule e verifique de novo a laje, as vigas e os pilares (a laje ficava presa ao pilar e à viga ao lado, um binário que não existe: numa viga de fachada, 436 no lugar de 77 kN de cortante, e o momento do meio da laje até 16 % menor).
175. #1710: Barras com o empenamento impedido e torque no vão: calcule e verifique de novo (o torque se dividia entre as pontas pela distância, como sem empenamento: com o torque a L/4 de uma W14×68 de 3,45 m, a ponta perto dele levava 0,75 do torque em vez de 0,84).
176. #1723: Lajes de concreto sobre pilar encostado na viga, com o nó dele além da largura dela: calcule e verifique de novo a laje, as vigas e os pilares (a laje ficava presa ao pilar e à viga ao lado, um binário que não existe: numa nervurada, 1,81 no lugar de 0,82 de aproveitamento na cortante).
177. #1736: Lajes de concreto nervuradas em duas direções, ou com fator de torção, com as nervuras (ou as barras) giradas em relação ao contorno: calcule e verifique de novo e refaça as barras (a laje era calculada como se as nervuras seguissem a malha: num painel de 8 × 8 m com elas a 45°, flecha de 17,9 no lugar de 9,8 mm e os momentos de cada direção de outro modelo).
178. #1736: Lajes de concreto nervuradas em duas direções: verifique de novo e refaça as barras (a tração no plano da laje não entrava na armadura nem baixava a cortante resistente: num prédio com nervuradas, a barra de cima da nervura sobe até um terço; nas maciças medidas, no máximo 2 %).
179. #1717: Vento gerado: gere de novo e verifique terças, longarinas e pilares do vão da ponta (o pano levava a média das zonas, e a faixa de borda, EG na cobertura e A1/B1 nas paredes, saía diluída: no galpão IBLab da v1.0, terças da ponta com 10 % a mais de sucção na envoltória, e até 1,8 vez num caso só).
180. #1716: Bases de aço com chumbadores: verifique de novo e, nas de 6 ou 8 chumbadores, dimensione de novo (o espaçamento e a borda mínimos do ACI 318-19, 17.9.2, não eram verificados, e em placa estreita o dimensionamento automático podia pôr chumbadores de 19 mm a 24 mm um do outro).
181. #1759: Bases de pilar com mesa e placa de mais de 19 mm: verifique de novo (o filete do pilar na placa tem 6 mm e a perna mínima da NBR 8800:2024, Tabela 11, é 8 mm; a conta conferia a resistência e não a perna).
182. #1712: Sapatas de divisa com viga alavanca: verifique de novo os pilares, as vigas e as fundações (o momento da viga alavanca nos pilares ficava fora da armadura).
183. #1714: Sapatas de divisa e associadas: verifique de novo e refaça as barras (com o pilar de divisa tracionado, o peso da sapata era comparado só com a tração, sem o braço da viga alavanca: 45 no lugar de 54 kN num exemplo; a sapata invertida, a viga com tração embaixo e a associada com os pilares tracionados ficavam sem verificação; e a fundação do pilar interno não contava o alívio que a viga alavanca traz; com essa tração, as barras de baixo da viga alavanca eram desenhadas retas na divisa, sem ancorar).
184. #1730: Vigas de concreto: verifique de novo e refaça as barras (a tração normal não entrava no ponto de corte das barras nem na ancoragem do apoio de extremidade, que pede (aℓ/d)·Vd + Nd, NBR 6118:2023, 18.3.2.4; e a barra que descia para a segunda camada podia deixar a armadura abaixo da pedida sem aviso).
185. #1730: Vigas-parede com torção: verifique de novo (as bielas não somavam a compressão da torção, NBR 6118:2023, 17.7.2.2, e a viga saía como atendida).
186. #1785: Apoios em nó ligado a corpo rígido, diafragma ou igualdade de graus: calcule e verifique de novo as fundações (a força que os nós dependentes passam ao nó apoiado ficava fora da reação).
187. #1778: Pilares de concreto com menos de 360 cm² de seção: aumente a seção e verifique de novo (a área mínima da norma não era cobrada).
188. #1772: Barras de perfil formado a frio em peça de mais de um trecho, com ligação na ponta: verifique de novo (na flexo-tração, a ponta ligada do trecho levava a seção bruta, sem os furos nem o C_t, quando o trecho é mais curto que a peça).
189. #1772: Nós soldados K e N de tubo retangular e nós X de tubo retangular com a diagonal deitada (cos θ maior que h₁/h₀): verifique de novo (faltavam a normal do banzo no afastamento, com a cortante que ele leva de uma diagonal à outra, e o cisalhamento do banzo entre os pés do nó X; EN 1993-1-8, tabelas 7.10 e 7.11).
190. #1746: Lajes nervuradas e de vigotas: refaça as barras (o comprimento das de cima não seguia o diagrama de momentos: em duas direções parava a 1/4 do vão junto a um pilar, com a zona negativa indo até 4 m, e na nervura contínua de uma direção, a 1/4 do menor lado da laje; nas de uma e duas direções e na barra adicional da vigota, a barra de baixo passava só 4 cm do eixo da viga de borda, sem gancho quando a reta não ancora) e verifique de novo as que têm abertura (a nervura cortada sem viga na borda passava sem aviso); lajes maciças com malha acima de 0,5 m: verifique de novo (a cortante era lida no centro da casca, e não a d do apoio: numa laje de 4 m com malha de 1 m, 20 % menor); sacadas maciças com menos de 19 cm presas noutra laje ou numa parede, sem viga na raiz: verifique de novo e refaça as barras (os esforços não levavam o γn de até 1,45 da NBR 6118:2023, 13.2.4.1, e a espessura abaixo de 10 cm passava sem aviso).
191. #1770: Coberturas isoladas de uma água com vento gerado: gere o vento de novo e verifique as terças e as vigas (a variação do coeficiente de barlavento a sotavento, NBR 6123:2023, 7.2.1, Tabela 24, virava a média do pano, e a terça do beiral ficava com menos carga que a da tabela).
192. #1797: Coberturas em shed com vento gerado: gere o vento de novo e verifique (com o vento pelas costas das faces verticais, a água de barlavento passa de −0,20 para −0,65 e a do último tramo de −0,10 para −0,30, pelo túnel virtual).
193. #1806: Panos de carga inteiros sobre uma laje, como a base de uma caixa d'água: calcule e verifique de novo a laje e as vigas (a força dependia da malha e podia ficar até 40 % abaixo de carga × área).
194. #1798: Lajes treliçadas e de vigota: escolha o enchimento e verifique de novo a laje e as vigas que a recebem (o peso da lajota não entrava no peso próprio e a flecha saía de 8 a 13 % menor).
195. #1805: Blocos sobre estacas: verifique de novo (a ancoragem dos tirantes na estaca, NBR 6118:2023, 22.7.4.1.1, não era conferida, e o bloco flexível, 22.7.1, e a estaca fora do contorno do bloco passavam sem aviso).
196. #1792: Vigas em volta de lajes com vigotas biapoiadas: verifique de novo as vigas, os pilares e as fundações, refaça as barras e tire a faixa de laje que tiver somado à mão (o cálculo passa a levar às vigas paralelas às vigotas a parte da carga que a capa dá a elas, e tira o mesmo total das vigas de apoio; antes isso era só uma nota).
197. #1765: Cascas empenadas (quatro nós fora de um plano) com temperatura: calcule e verifique de novo (a carga térmica ficava no plano médio sem o momento do desvio e não se equilibrava: numa placa livre de 2 × 2 m com 0,4 m de desnível e 30 °C, a quina subia 12,7 mm no lugar de 0,12 mm; a retração das etapas construtivas tinha o mesmo erro).
198. #1796: Vigas de rolamento: verifique de novo (a força transversal da ponte age no topo do trilho e o modelo não tem essa torção; o momento em y ia para a seção inteira, e agora só a mesa superior o leva: a viga da galeria passou de 96 % a 103 % e foi trocada).
199. #1796: Barras de madeira com f_c0,k no material abaixo do da classe: verifique de novo (a cortante, a flambagem e a flecha usavam f_v0,k, E_0 e G da classe; agora caem com o f_c0,k, NBR 7190-1:2022).

### Aço e estabilidade (v0.4)

- Pilares de aço: a laje lançada como placa também conta como pavimento no limite do topo (H/400 e h/500 em vez de H/300). Antes só o pano de carga e a malha contavam. (#1693)
- Verificação por barra na tela, pela NBR 8800:2024 e NBR 14762: I/H em pé e deitado, tubos, U laminado e enrijecido, cantoneira, T, área líquida pelos furos das ligações; Cb pelo diagrama, flechas, ficha de verificação por barra e trilha de cálculo em folha.
- Correções achadas ao comparar um galpão treliçado com um memorial externo: esbeltez da barra tracionada por eixo e com os travamentos, C_b da terça em peça, L_b informado no perfil deitado, dois U formando I ou caixão verificados, torção até 10% da resistência desprezada, treliça da cobertura lida como um pavimento só e barra só tração que não vira mais mecanismo no P-Delta.
- Memorial igual à tela, achado ao levar um galpão do modelo ao PDF: a base de pilar aparece com o aproveitamento que governa (antes a pressão no concreto ficava fora do quadro, e uma base reprovada podia sair com 0,52), e a conclusão não diz mais "há itens que não atendem" por causa de um B2 que não se aplica no cálculo em 2ª ordem. Gere de novo os memoriais com base de pilar de perfil I.
- Grupo de barras com uma barra só (a viga de um vão com nome) não some mais na primeira edição, e mexer em grupo não desatualiza o cálculo. Num prédio com esses grupos, gerar as sapatas impedia o memorial até calcular de novo.
- Ligações: base e emenda com momento no eixo fraco vão aos elementos finitos em vez de reprovar sem conta, diagonal dobrada fina parafusada segue a NBR 14762, chapa estendida em viga baixa sem linhas de parafusos encavaladas e aproveitamento da base sem o 100% falso dos casos C3 e T3.
- Deslocamento do topo do pilar de aço contra H/300 (H/400 e h/500 com dois ou mais pavimentos) na verificação e no memorial, com o n no critério; viga em balanço verificada pela flecha da ponta livre, com vão de duas vezes o balanço (antes dava flecha quase zero).
- Base de pilar I: a força das diagonais presas no mesmo apoio entra na placa, nos chumbadores e na cortante (antes a verificação lia só a força do pilar, contra a segurança). Confira de novo as bases dos pilares contraventados.
- Compressão com flexo-torção: o comprimento de torção passa a ser o trecho entre seções com as duas mesas travadas, como na FLT (antes era sempre o da peça inteira, e um banzo de treliça travado a cada 1,67 m era calculado com 10 m). E a tela aceita, numa barra de peça, travamento medido ao longo da peça.
- Base de pilar tubular engastado: o momento do apoio entra no concreto, nos chumbadores, na placa e na solda (antes era ignorado, sem aviso, contra a segurança). Confira de novo as bases de tubo com apoio engastado e verifique se o apoio devia ser rotulado.
- Base de perna de cantoneira engastada (torre treliçada): o momento entra na pressão do concreto, na espessura da placa e na solda, e o equilíbrio do chumbador é feito em torno da borda comprimida da cantoneira. Antes o momento ia só para os chumbadores, e a compressão da perna era descontada inteira da tração deles (contra a segurança, #1282). Torres com pé rotulado não mudam; confira de novo as de pé engastado.
- Correções achadas ao comparar uma torre de tubos com um memorial externo: placa de base de pilar tubular verificada à flexão e na solda quando há arrancamento (antes só os chumbadores eram conferidos), placa de base gerada também quando há diagonais no apoio, com a reação do nó inteiro, ligações verificadas com o aço cadastrado pelo usuário, ASTM A500 no catálogo e vento de seção circular no tubo cadastrado pelo usuário. Confira de novo as bases de tubo com arrancamento.
- Três projetos completos de acesso aberto (galpão, prédio de aço e prédio de concreto) refeitos no Reação e guardados como teste, com a causa de cada diferença em [docs/validacao.md](docs/validacao.md). Correções que saíram daí:
  - seção composta com um perfil do usuário saía "não verificada", porque a barra apontava para um catálogo que não existe. Em arquivos antigos, escolha a seção de novo;
  - dois perfis Ue em caixão com solda contínua são verificados como seção fechada, sem o modo distorcional, que não existe nela.
- Madeira colada: as resistências passam a levar o k_mod3 = 0,95 das emendas dentadas (NBR 7190-1:2022, 6.7.4.9), que faltava (5% contra a segurança), editável no critério da barra. Confira de novo as barras de madeira colada. O erro apareceu ao refazer cinco trabalhos de acesso aberto, guardados como teste: ligações de aço, sapata, blocos sobre estacas, vigas mistas e ponte de madeira ([docs/validacao.md](docs/validacao.md)).
- Laje maciça e nervurada em duas direções: a armadura negativa passa a usar o momento na linha do apoio. Antes lia o centro do elemento, 26% abaixo com a malha padrão de 0,5 m e 47% com 1 m (contra a segurança). Verifique de novo as lajes contínuas. O erro apareceu ao refazer um prédio publicado de 16 pavimentos; a segunda rodada de projetos (prédio alto, γz e P-Delta, punção, galpão com ponte rolante e vento por zonas) e o quadro único do que já foi comparado, e do que não foi, estão em [docs/validacao.md](docs/validacao.md).
- Laje, muro de arrimo, escada, parede de reservatório e viga de alavanca que precisam de armadura de compressão passam a ser reprovados, com o motivo. Antes saíam "atende" só com a armadura tracionada (contra a segurança). Verifique de novo as peças finas e muito carregadas. Uma laje assim também não impede mais a verificação das outras.
- Peças de concreto que podiam sair "atende" sem a conta valer (todas contra a segurança; confira de novo as já verificadas):
  - viga-parede (vão menor que 2 alturas, ou 3 na contínua) e balanço mais curto que a altura útil saem "não verificada", com o motivo. Antes levavam a conta de viga comum, com armadura a menos;
  - escada: a flecha leva em conta a inclinação do lance (15% a 18% maior);
  - consolo e dente Gerber: o contato sob o aparelho de apoio é verificado, e a biela segue a resultante com a força horizontal;
  - muro de arrimo: a pressão na base considera a sobrecarga sobre o talão, e o assistente passa a conferir a cortante;
  - muro de arrimo: o ELU passa a ter também a combinação com o peso próprio e a terra como ação favorável (γg = 1,0) e o empuxo majorado, que aproxima a resultante da ponta; o momento da ponta subiu até 16% nos muros sorteados, e a sobrecarga sobre o talão entra ou sai dos dois lados ao mesmo tempo, o que pode diminuir o talão (#1301). Verifique de novo os muros já verificados;
  - parede de reservatório: a tela compara a cortante no fundo com a resistência sem estribos.
- Sapata isolada, de divisa e associada: a base precisa ter pelo menos 2/3 da área comprimida em serviço (NBR 6122:2019, 7.6.2). Antes, com a pressão em ordem, a sapata saía "atende" com menos que isso. Confira de novo as sapatas com muito momento e pouca carga, como as de galpão; o ajuste automático já respeita o limite.
- Muro de arrimo, consolo e escada conferidos com uma conta à mão de cada, passo a passo, em [docs/validacao.md](docs/validacao.md).
- Reservatório enterrado (UFRJ, 2005) e viga-parede (UFMG, 2024) comparados; tabelas em [docs/validacao.md](docs/validacao.md).
- Sismo (NBR 15421) e laje protendida conferidos com projetos publicados da UFRJ e da UFMG, sem erro no Reação; tabelas em [docs/validacao.md](docs/validacao.md).
- Critérios de projeto por tipo de barra (formato 14) para aço, concreto e madeira; barra dividida no cálculo verificada inteira; peças de barras alinhadas verificadas pelo comprimento da peça (formato 29).
- Exemplo completo com os perfis redimensionados, já com o vento de sucção no telhado: as 63 barras de aço atendem.
- Janela de Fundações: reações sempre do nó escolhido, campos preservados ao editar o modelo e tabela rápida com centenas de combinações.
- Estacas em grupo na janela de Fundações: criar o grupo pelos nós selecionados, com reação, recalque, carga admissível e punção de cada estaca na tela e no memorial, e aviso depois do cálculo quando o grupo deixa de atender.
- Punção do pilar que nasce no radier: a força do pilar entra na conta, descontadas as estacas dentro do contorno (antes a tela de lajes tomava força zero e a verificação saía atendida, contra a segurança). Confira de novo os radiers.
- Verificação sem esforço não sai mais como "atende" (todas contra a segurança; confira de novo o que já foi verificado):
  - punção: pilar desenhado de cima para baixo e laje de transição empurrada para baixo tomavam força zero; pilar de aço ou madeira direto na laje, pilar sem dimensões ou sem esforços aparece como "punção não verificada". Ao abrir um arquivo gravado por versão anterior com um desses pilares, o programa pede para verificar a punção de novo;
  - sapata associada: a combinação que traciona um dos dois pilares era descartada;
  - lajes e ligações cuja peça ficou sem esforços numa combinação última aparecem como não verificadas.
  - laje protendida sem resultado e estaca sem reação aparecem como não verificadas, e nó de tubos com diagonal sem esforço fica de fora (antes saía com aproveitamento zero); um teste geral passa por todas as verificações e falha se alguma atender sem ter recebido esforço.
- Base de pilar I cuja cortante passa do atrito: a verificação dimensiona o dente de cisalhamento e, se preciso, a placa mais grossa, e um botão na janela Ligações grava os dois.
- Base de pilar I que reprova só pela cortante mostra o motivo e o aproveitamento V_Sd/V_Rd do atrito (antes aparecia "não atende" com aproveitamento abaixo de 1,00 e nenhuma linha reprovada).
- Sapata com arrancamento e momento: pressão no solo com solução fechada, peso da sapata nas bielas e barras sugeridas mais econômicas; gravar a fundação não esconde os resultados.
- Sapata isolada ganha a verificação de tombamento no ELU, com aproveitamento finito, inclusive com o pilar tracionado (antes a sapata que tombava saía como biela infinita, e com o pilar tracionado o tombamento não era visto no ELU). Confira de novo as sapatas de galpões leves.
- Verificação de terças de chapa dobrada em segundos (galpão treliçado: de mais de 4 minutos para 3 s) e lançamento de panos dez vezes mais rápido.
- Tabela de combinações mostra o nome inteiro dos casos de vento; editar um fator não troca mais o caso.
- Gerador mantém as escolhas depois de gerar e usa seção de concreto com material de concreto.
- Flambagem de modelos grandes com fatores muito próximos em segundos (o exemplo completo passou de 49 s para 2 s).
- Janela de Ligações: verifica também as ligações genéricas depois da análise, e gerar as ligações do modelo inteiro não para mais a tela.
- Diagonais que cruzam longarinas e correntes entre terças não geram mais avisos falsos na verificação do modelo.
- P-Delta com muitas combinações: cada uma parte da soma dos casos e corrige só a 2ª ordem, sem montar a estrutura de novo (casa com lajes treliçadas, 1.484 combinações: de 75 para 13 s e um terço da memória), sem mudar os números.
- Verificação de vigas, pilares, nervuras e espaçamento de barras com muitas combinações: só as que podem ser a pior pagam a conta inteira da flexão oblíqua, e os núcleos não esperam uns pelos outros (a mesma casa: de 155 para uns 33 s), com as mesmas verificações.
- Verificar prédios de concreto com muitas lajes ficou duas vezes mais rápido (8 pavimentos: calcular e verificar de 98 para 49 s), e as ligações de galpões com centenas de combinações também, com os mesmos resultados.
- Corrigido: depois de fechar ou calcular outros projetos na mesma sessão, um cálculo grande podia ser recusado por falta de memória mesmo cabendo, porque a memória já solta ainda contava como ocupada.
- Memorial de casas e prédios de concreto com lajes quase duas vezes mais rápido (casa com 1.484 combinações: de 22 para 12 s, com um quarto a menos de memória), porque a flexão das lajes e a verificação das vigas saem uma vez por cálculo; prédios de aço com contraventos calculam com um quarto a menos de memória. Os resultados não mudam.
- Verificar pilares de concreto esbeltos (λ acima de 90) ficou duas vezes mais rápido, com os mesmos resultados: numa casa com 1.484 combinações, calcular e verificar caiu de 100 para 62 s.
- Detalhar e verificar vigas de concreto largas ficou bem mais rápido, com as mesmas barras: numa loja com vigas-faixa de 1,60 m, o espaçamento das barras caiu de 100 para 45 s.
- Prédios com lajes calculam muito mais rápido: no de 8 pavimentos o P-Delta passou de 177 s para 22 s, a flambagem de 34 s para 6 s e a modal de 17 s para 7 s.
- Prédio de concreto: duas opções novas de análise, trecho rígido da viga dentro do pilar e faixa efetiva no pilar alongado (Configuração > Análise). O efeito construtivo passa a valer também com P-Delta.
- Prédio de concreto com lajes: análise até três vezes mais rápida, e a punção do pilar interno com várias lajes em volta sai como pilar interno (antes, como quatro cantos).
- Barras das vigas de concreto nos nós: as laterais desviam para dentro das barras do pilar, a emenda das barras do meio do pilar vai ao longo da face quando isso abre passagem para as de cima da viga, e os grampos procuram lugar entre as outras. O que ainda se cruza sai numa nota por viga, `BARRAS_CRUZADAS`, para afastar na montagem. Viga com torção e grampos não recebe mais barra lateral φ 32. O dimensionamento não muda; refaça as folhas de viga e de pilar.
- Vigas de concreto: o grampo do pilar de extremidade sobe até 5 cm, e não só 2 cm, quando as duas camadas da viga que cruza não deixam a folga de 18.3.2.2. Refazer as folhas das vigas com esse aviso.
- Vigas de concreto: cada marca (N1, N2…) passa a valer para um só tipo de barra e uma só bitola. Antes, a barra unida à do vão vizinho podia sair com a marca das outras e bitola maior, e os grampos dividiam o número com os estribos de dentro. Refaça as folhas e a lista de ferros de viga.
- Vigas de concreto: porta-estribos retos nos cantos do estribo que ficam a mais de 5 cm de qualquer barra, como na viga que passa por dentro das barras da que cruza (NBR 6118, 18.3.4). Entram na lista de ferros e nas folhas, com a bitola do critério "Porta-estribo" (8 mm se vazio) e não menor que a do estribo, e não contam na resistência. Refaça as folhas de viga.
- Vigas de concreto: a busca da posição sobe as barras que desciam de camada e deixavam a armadura curta, também nos vãos cujas barras vêm do vizinho; a ancoragem de cima ou a dobra que não cabe no pilar recebe barras mais finas ou de uma a três a mais, com o menor aço. Vigas que quase se alinham (até 3° de desvio em planta) saem com a nota VIGA_QUASE_ALINHADA. No canto de cobertura que abre, o pilar ganha barras inclinadas a 45°, mostradas na prumada (#1730).
- IFC cortado logo depois de uma instrução é recusado, em vez de entrar com parte do modelo (#1730).
- Alinhar vigas (aba Modelo): acha as vigas que seguem uma da outra com desvio pequeno em planta, mostra o antes e o depois e põe cada linha na mesma reta, sem mover nó nem pilar; um passo para desfazer (#1792).
- Laje de vigota biapoiada: a parte da carga que as vigas paralelas às vigotas recebem, (42 − 17λ) % para as duas, entra no cálculo, e a mesma carga sai das vigas em que as vigotas se apoiam. Muda os esforços das vigas e das fundações ao recalcular; a pendência VIGA_PARALELA_VIGOTA fica só onde a conta não vale (#1792).
- Viga que passa sob a peça de apoio: a pendência da ancoragem traz as armaduras da ponta em dente (#1792).
- Vigas de concreto: a posição automática das barras procura deixar uma barra em cada canto do estribo (NBR 6118, 18.3.4), em vez de juntar as de uma face de um lado só, e evita barras encostadas por mais que o comprimento de uma emenda. As posições das barras mudam: refaça as folhas de viga.
- Viga de concreto que continua numa viga mais larga: a barra que não ancora no pilar entre as duas segue reta pela vizinha (NBR 6118, 9.4.2.5), em vez de reprovar como ponta de viga. As barras de uma viga deixam de passar dentro da curva do gancho da que cruza, e a perna do gancho perto da barra do pilar não conta mais como espaçamento abaixo do mínimo, que a norma mede entre barras longitudinais. As posições das barras mudam: refaça as folhas de viga.
- Pilares de concreto automáticos com menos aço: a escolha começava sempre em 8 barras e só engrossava a bitola. Agora compara os arranjos a partir de 4 barras (6 no circular e com TRRF definido) que atendem à NBR 6118 (17.3.5.3, 18.2.4, 18.4.2 e 18.4.3), fica no mais leve ou, até 10 % acima dele, no de menos barras, e prefere os que ancoram na fundação e no topo. Cada arranjo é verificado com as barras no lugar delas, a partir da área mínima, e não pela área do cálculo com 8 barras no contorno: 4 barras de canto resistem com menos aço. As barras de baixo seguem cobrindo o que o lance de cima pede no pé, e agora não são menos que as dele: servem de espera, sem barra solta no nó. Refaça as folhas de pilar, viga e fundação; barras gravadas não mudam até "Voltar à automática".
- Empuxo de terra ou de água em parede do modelo (Cargas > Gerar > Empuxo em parede, ou o assistente): a pressão cresce com a profundidade, com sobrecarga no terreno e lençol, para cortina de subsolo e reservatório. Arquivo no formato 62 (ADR 0286).
- Viga alavanca das sapatas de divisa com barras de cima curtas junto à divisa, cortadas pela cobertura do diagrama: menos aço com a mesma verificação. Projeto já gravado ganha ao sugerir as barras de novo. O pé das esperas do pilar junto à borda da sapata não sai mais do concreto. Arquivo no formato 63 (ADR 0287).
- Desenho das fundações com a quantidade, a bitola, o espaçamento e o comprimento de cada posição, os dois cortes e a viga alavanca na planta.
- Fundações: blocos de 3 estacas, e de 5 ou mais em polígono, com os tirantes nos lados do bloco (posição "lado"), conferidos, sugeridos e desenhados; critérios para igualar sapatas parecidas e para as bitolas das fundações.
- Parede de concreto do modelo verificada pela NBR 6118: armadura vertical e horizontal de cada face, com flexão, tração, compressão com 2ª ordem e fissura, e cortante sem estribos. Sai na aba Paredes da tela do concreto, no memorial e no assistente, com barras sugeridas.
- Flecha da parede de concreto para fora do plano, com fissuração e fluência, contra o limite da Tabela 13.3 da NBR 6118 (o dobro da altura na de topo livre). Antes só um aviso dizia que faltava.
- Paredes de concreto no quantitativo, na planilha e no memorial: volume, fôrma e lista de ferros, com esperas, emendas, dobras e reforço das aberturas. Antes o concreto e o aço delas ficavam fora do total, sem aviso. As barras ainda não vão para as folhas do Revit.
- Parede comprimida com verticais a partir de φ 10 e grampos entre as faces na lista de ferros; paredes em situação de incêndio pela NBR 15200, com o tempo exigido do critério. A 2ª ordem da parede usa o ponto mais desfavorável de cada elemento da malha, e não o centro, que em malha grossa dava menos.
- Ganchos e emendas do concreto mais perto da NBR 6118: gancho semicircular onde a laje ou a borda da sapata não tem altura para o de ângulo reto, pino maior nas barras em camadas que dobram no nó, estribo além das duas pontas da emenda comprimida, e metade do passo dos estribos do pilar em C55 a C90, como a norma recomenda. Pilar com estribo fino demais para a emenda ganha a nota `ESTRIBO_FINO_NA_EMENDA`.
- Pilares de concreto com cortante: entre dois estribos automáticos quase do mesmo peso (até 6 %), sai o mais fino, com passo menor. As barras ficam mais perto da face, e o pilar pode fechar com menos delas (numa casa de dois pavimentos, um pilar 20 × 35 passa de 12 para 10 φ 16). O dimensionamento anterior seguia seguro.
- Módulo Concreto: trocar a armadura longitudinal de um pilar ou de uma viga não grava mais o estribo que não foi editado. Ele acompanha a troca (12φ da NBR 6118, 18.4.3, no pilar), e o que já estava gravado e reprovaria com as barras novas volta à escolha automática. Estribo digitado vale como está.
- Vigas de concreto: barras iguais da mesma posição saem com o mesmo comprimento. O gancho recuado para passar das barras do pilar deixava uma delas alguns centímetros menor, com outra linha na lista de ferros. Refaça as folhas de viga.
- Estribos das vigas de concreto só entre as faces dos pilares: iam de nó a nó e batiam nas barras do pilar. Refaça as folhas de viga; a quantidade de estribos diminui.
- Verificações, tabelas e memorial não usam mais o cálculo antigo depois de uma edição: a tela aberta diz "desatualizado" e o memorial pede para calcular de novo.
- Corrigido: fechar o programa deixava um Reacao.exe rodando sem janela, um a cada vez que se fechava.
- Corrigido: com o computador quase sem memória livre, até um galpão pequeno era recusado com "Nada foi calculado". Agora só cálculos grandes são recusados, e só depois de liberar a memória do cálculo anterior.
- Avisos novos: carga de pano que ficou fora do cálculo e lajes sobrepostas.
- Laje de steel deck (MF-50 e MF-75) entra no cálculo com o peso e a rigidez da chapa com o concreto; antes era calculada como maciça e ficava sem verificação.
- Exportar IFC leva o vento e as outras cargas lançadas em panos, repartidas nas barras; antes os casos voltavam vazios.
- P-Delta com muitas combinações gasta bem menos memória: o prédio de concreto de 8 pavimentos com 112 combinações calcula em menos de 2 minutos, com pico de 5,8 GB (antes, mais de 15 minutos).
- P-Delta com contraventamentos que só trabalham à tração mais de duas vezes mais rápido (prédio de aço de 5 pavimentos, 96 combinações: de 5 min para 2 min 20 s).
- Verificação das barras muito mais rápida em modelos com muitas combinações (galpão com ponte rolante, 1.296 combinações: de 19 minutos para 17 segundos).
- Corrigido: em telhado inclinado, terças cujos nós ficavam centésimos de milímetro fora do plano do pano não recebiam a carga da telha nem do vento, e as vizinhas recebiam o triplo. Recalcule os galpões com carga em pano.
- Corrigido: os casos de ponte rolante do gerador entram nas combinações com ψ0 = 1,0 (NBR 8681:2025, Tabela 6), não mais com 0,8.
- Corrigido: posições da ponte rolante geradas sobre vigas de rolamento biapoiadas. A roda ficava exatamente sobre o apoio e a carga ia direto para ele, sem passar pela viga: a cortante e a reação na ponta saíam até 31% menores, e isso entrava também na ligação da viga com o consolo. Faltavam ainda as posições com só parte das rodas no vão, que governam o momento (até 14% menor). As duas estavam contra a segurança (#1288). **Galpões com ponte rolante gerados antes disso precisam gerar a ponte de novo.**
- Corrigido: na laje protendida, o cabo na divisa entre a faixa de pilar e a central conta metade em cada uma; faixas simétricas agora saem iguais.
- Mais rápido: análise modal de galpões com muitas peças iguais (330 s para 5 s num galpão de 3 naves) e P-Delta de prédios com laje (cerca de 30 % menos tempo), sem mudar os números.
- Galpões com ponte rolante e tirantes calculam mais rápido (1.315 casos e combinações: linear de 28 para 17 s, P-Delta de 88 para 52 s) e com cerca de 40% menos memória, sem mudar os números; os avisos do modelo aparecem uma vez só no painel, e não de novo em cada combinação (de 13 mil para 2,6 mil mensagens).
- Gerar as ligações, verificar pilares de concreto e montar o memorial ficaram mais rápidos, com os mesmos resultados: ligações do prédio de aço de 5 pavimentos de 100 para 16 s, memorial do prédio de concreto de 8 pavimentos de 23 para 8 s.
- Abrir outro projeto solta da memória o cálculo do anterior (antes ficava guardado, às vezes com mais de 1 GB), fecha as telas com os números dele e não deixa comparar cálculos de projetos diferentes.
- Corrigido: abrir outro projeto, fechar a tela ou editar o modelo no meio do cálculo, da verificação, do memorial, do vento dinâmico ou dos elementos finitos da ligação deixava números antigos na tela (cores do projeto anterior no 3D, verificações de dois cálculos misturadas, memorial do modelo antigo gravado sem aviso).
- Corrigido: com desaprumo ligado, o cálculo parava com "arquivo danificado" quando uma barra inclinada que encurta tinha carga até a ponta (o exemplo completo em P-Delta depois de gerar as ligações).
- Verificar as ligações rígidas pelos elementos finitos ficou mais rápido (prédio de aço com 382 ligações: de 129 s para 99 s), com os mesmos resultados.
- Calcular com P-Delta ficou mais de duas vezes mais rápido em casas e prédios com lajes e muitas combinações (casa de dois pavimentos com 446 combinações: de 42 para 17 s), com os mesmos resultados. Pelo Visual Studio em Debug, de 129 para 17 s.
- Gerar e verificar as ligações do galpão ficou um terço mais rápido (8,5 para 5,6 s e 16,2 para 10,4 s), com o mesmo relatório: o contato entre as chapas é achado com uma fatoração em vez de cinco.
- Bases de pilar geradas passam também na verificação por elementos finitos: o gerador dimensiona a solda do pilar na placa (campo novo na base, de 6 a 16 mm, formato 66), o chumbador ou a placa, conforme a peça que reprova. No prédio de aço, 10 das 15 bases reprovavam e agora nenhuma; nos galpões de 20 m, de uma água e de duas naves e no mezanino também não. Na malha, a força da diagonal entra no pilar na altura em que ela chega, e o dente de cisalhamento leva a cortante.
- Gerar as ligações do galpão de uma água e do mezanino não trava mais: 11 e 18 s, contra mais de 8 minutos.
- Chumbador de 25 mm deixa de dar erro na verificação por elementos finitos da base.
- Contraventamento em X de barra redonda no prédio de aço gerado (padrão Redondo 25,40), com a ponta soldada na cartela; o pé fica 5 cm acima da placa de base, como no galpão.
- As pontas de tubo do contraventamento que se cruzam fora do plano da treliça, e as diagonais em U enrijecido, ganham ligação dimensionada.
- Cantoneira dupla e chapa de extremidade mais largas que o vão entre as mesas do pilar saem da escolha, com o motivo; na alma fina do pilar, a chapa de cisalhamento desce a 8 e 6,3 mm para não puncionar a alma. No prédio de aço, trocar todas as ligações pela mais leve deixava 52 reprovadas e 20 encontros sem tipo; agora, nenhum.
- Terças em peça de mais de um trecho deixam de reprovar no meio do vão com a seção da ponta ligada (1,30 e 1,45 em galpões da galeria). A terça padrão do galpão de duas naves passa a Ue 300 x 100 x 25 x 3,35.
- Viga inclinada no pilar (pórtico de galpão): a proposta do projeto deixa de escolher a chapa estendida, que fica no esquadro da viga, entra no pilar e não monta; vai o joelho com mísula, e a estendida já gravada reprova com o motivo. No galpão de 3 naves, os encontros sem tipo somem.
- Nó de tubo retangular com a diagonal quase da largura do banzo (β acima de 0,85) passa a ser verificado pela parede lateral (EN 1993-1-8, tabela 7.11); antes reprovava pelo domínio.
- Troca pelo perfil mais leve em treliça de tubo: ao acertar um nó soldado, a diagonal nova não pode mais tirar outro nó que atendia.
- Terça de tubo soldada sobre viga I: a mesa da viga é verificada à flexão local (NBR 8800:2024, 5.7.2).
- O gerador de ligações dimensiona com 3 % de folga nos esforços, porque a rigidez da própria ligação desloca o momento da base em 1 a 2 % no cálculo seguinte.
- Gerar as ligações do prédio de aço em 9 s, com o mesmo resultado: a conferência da solda do pilar na placa de base tinha levado de 13 para 29 s, porque procurava o perfil em todos os catálogos a cada combinação; e as bases são dimensionadas em paralelo.
- Verificar as barras de aço de um galpão com ponte rolante (12 mil combinações) caiu de 76 para 44 s, e calcular, de 56 para 49 s, com os mesmos aproveitamentos: os pavimentos e pórticos são achados uma vez para todas as combinações, a trilha de cálculo é montada só para a pior seção e o engastamento das cargas é somado do de cada caso.
- Verificar as ligações do galpão gerado (20 × 30 m, 366 barras) caiu de 18 para 11 s, e o PDF do memorial dele, com 743 páginas, de 8,5 para 6,5 s, com o mesmo conteúdo.
- Linhas de influência com a matriz fatorada uma vez só e sem saltos falsos de arredondamento (viga com 800 barras: de 19 s para 5 s); cascas em camadas até três vezes mais rápidas, com os mesmos resultados.
- O memorial aproveita a verificação das ligações já feita na tela, sem repetir os elementos finitos.
- Verificação e troca de perfis de chapa dobrada mais rápidas: a curva de flambagem de cada perfil sai três vezes mais rápido e é calculada uma vez só (85 perfis Ue de 23 para 9 s), com os mesmos resultados.
- Ligações com chapa estendida, joelho e cumeeira verificadas mais rápido: a análise elastoplástica usa a fatoração esparsa e monta a rigidez da malha uma vez (382 ligações de um prédio de aço, de 54 para 30 s), com os mesmos resultados.
- Posições das barras das vigas de concreto achadas em cerca de metade do tempo em pavimento com vigas largas (43 para 22 s num prédio de 477 barras), com as mesmas posições.
- Verificação de vigas, pilares e lajes nervuradas de concreto mais rápida em projetos com sapata de divisa e viga alavanca: numa casa de 1.484 combinações, as barras passam de 23 para 17 s e as nervuradas de 14 para 8 s, com os mesmos resultados.
- Cálculo mais rápido em estrutura com contraventamento só de tração: prédio de aço de 8 pavimentos de 63 para 44 s, galpão de 899 combinações de 21 para 17 s, com os mesmos resultados.
- Detalhamento do concreto mais rápido em projeto com pilar que não ancora: numa casa, de uns 20 para 9 a 14 s, com as mesmas notas.
- Detalhamento do concreto mais rápido quando o excesso de barras na emenda vem do lance de cima do pilar: num prédio, de 138 para 19 s, com as mesmas notas.
- Verificação do concreto relê menos esforços em projeto com muitas combinações: o limite do que fica guardado cresce com a memória do computador.
- Verificação de barras em 2ª ordem um pouco mais rápida: a curva de cada barra sai nos dois planos na mesma conta, com os mesmos números.
- Sessões longas sem sobra na memória: fechar uma vista (planta, elevação, 3D dividido) solta o que ela ocupava e para de redesenhá-la, e o cálculo lido pela revisão do modelo sai da memória com o projeto (num galpão com mezanino ficavam mais de 100 MB).
- A revisão do modelo aproveita o cálculo que já está na tela, em vez de calcular outra vez, quando o modelo e as opções são os mesmos.
- Memorial conta as cargas de lajes, paredes e panos em cada caso e no resumo do modelo.
- Estabilidade global: γz, α e B2 (NBR 8800:2024) com tela própria e imperfeição gravada no projeto (formato 16); em galpão sem diafragma, γz e B2 por pórtico.
- Viga mista com a inércia efetiva na análise, conectores pela peça e flecha com I_ef; pilar misto de tubo preenchido e de perfil I revestido (NBR 8800:2024, Anexo M); vibração de piso pelo caminhar (Anexo I); forças localizadas (5.7) nos nós da barra I.
- Efeito construtivo (pavimento a pavimento) nas cargas permanentes, gravado no projeto (formato 39).
- Geradores: galpão com várias naves, mezanino, telha de aço e ponte rolante (NBR 6120, Anexo C); prédio de aço com laje mista; a troca pelo mais leve confere flecha e deslocamento do topo.
- Troca de perfil pela família do catálogo, com nova análise e verificação.
- Apostila do cálculo em três níveis e memorial na tela (ADR 0019).

### Vento, sismo e interface (v0.5 e v0.7)

- NBR 6123:2023 (padrão; 1988 como alternativa) no gerador de casos: S1, S2, S3, Cpe e Cpi, coberturas, telhados múltiplos, força de atrito, vizinhança, vento dinâmico; tela guiada com mapa do Brasil e isopletas.
- Vento: edificações vizinhas e abertura dominante gravadas no projeto (formatos 36 e 41), vento dinâmico com o 2º modo e conforto humano (9.6), pressões locais para telhas e fixações, vento nas barras isoladas e em torres, memorial rastreável com a tabela e a zona de cada pano.
- NBR 15421: espectro de resposta, casos sísmicos e forças horizontais equivalentes com torção acidental.
- Paredes como objeto (formato 17), tipos de laje (formatos 19 e 21), cascas em camadas com plasticidade.
- Seleção, edição, snaps, apoio inclinado, tabelas e CSV, cor por caso, vista 3D em OpenGL, cartão de progresso com Cancelar, início pela aba Arquivo, exemplo completo do galpão.
- Planta de um nível com o nome dos pilares (e se morrem ou nascem), o nome, a seção e a carga lançada das vigas, sem os nós; lajes treliçadas, nervuradas, alveolares, steel deck e protendidas desenhadas pelo tipo e pelo sentido, na planta e no 3D.

### Revit (v1.0)

- Troca do modelo com o Revit 2026 pelo pacote `.rvtreacao` (ADR 0180): pilares, vigas, contraventamentos, perfis (métricos ou em polegadas), materiais, níveis, eixos, apoios e a armadura calculada de pilares e vigas; importar, atualizar o modelo aberto sem perder cargas, e exportar. O add-in cria no projeto os tipos de perfil que faltam nas famílias de concreto e nas do template. Add-in em `src/Reacao.Revit` ([docs/revit.md](docs/revit.md)), testado no Revit 2026 com um modelo de 1.014 barras.
- Armadura de pilares e vigas como vergalhão nativo do Revit, e folhas de armação do pilar e da viga (elevação 1:50, seção, estribo desdobrado, faixas cotadas, tabela de ferros do Revit) feitas só de elementos do Revit ligados ao modelo, que acompanham a mudança da armadura; conferidas no Revit 2026 em 22/12/2026. Lajes e fundações ainda não.
- Ligações padrão do Revit como Structural Connection nativa: oito tipos testados no Revit 2026; faltam os outros e a volta para o Reação.

### Instaladores (v1.0)

- Ícone próprio do programa e do arquivo `.reacao`.
- Duplo clique num `.reacao` com o programa aberto: com a máquina ocupada, o arquivo podia abrir numa segunda janela em vez de ir para a que já estava aberta.
- Modelo de milhares de barras mais leve na edição: num prédio de 5.888 barras, mover ou desfazer cai de perto de 0,45 s para 0,3 s, copiar 300 barras de 0,8 s para 0,4 s, e passar o mouse sobre a deformada não refaz mais o desenho inteiro.
- Vários projetos abertos em seguida: a tela de cada painel fechado ficava na memória (perto de 8 MB por galpão pequeno, mais em prédio); agora sai junto com o projeto.
- Memorial e quantitativo do concreto voltam a sair rápido em prédio: o detalhe de cada pilar e de cada viga é feito uma vez, e não de novo a cada viga vizinha (8 pavimentos: 20 s para 8 s, com o mesmo memorial).
- Modelo de milhares de barras em computador sem placa de vídeo: girar, deslocar e aproximar desenham só os eixos e a deformada em traço fino, e o desenho completo volta ao parar (5.888 barras com a deformada: de 0,3 a 0,5 s para menos de 0,1 s por quadro).
- Instalador do Windows (`.exe`, sem senha de administrador) e imagens do macOS (`.dmg`, Apple Silicon e Intel), com o .NET e o servidor do assistente dentro e o `.reacao` ligado ao programa pelo duplo clique, gerados e testados pelo CI ([docs/instaladores.md](docs/instaladores.md)).

### Formatos e interoperabilidade (v0.6)

- CSV de ida e volta, IFC4 (GeometryGym, MIT) e DXF; pacote público de benchmarks rodando no CI. Combinações vão no CSV e no IFC, e cascas, placas e panos no CSV; ao exportar, a barra de mensagens conta o que ficou só no `.reacao`.
- Níveis a partir do IFC: a tela de Níveis lista os pavimentos do IFC (o das máscaras, ou um aberto só para isso) e gera os marcados, sem digitar as medidas.
- IFC físico para compatibilização (Arquivo > Exportar IFC físico): perfis reais, lajes, paredes, sapatas (a piramidal com a rampa), blocos, estacas e ligações com chapas, parafusos e soldas, conferido no IfcOpenShell.
- Ler IFC: arquivos de outros programas entram ou são recusados com o motivo; 81 arquivos públicos da buildingSMART conferidos sem travar. Arquivo cortado, também logo depois de uma instrução, é recusado.
- Formato do `.reacao` do 13 ao 43, cada um com migração do anterior; os exemplos gravados nos formatos 1 a 42 abrem sem perda. Do 32 ao 43: perfil adicional, plano de referência e abertura nas ligações (32), rigidez reduzida da laje e atrito/excentricidade do vento (33), armaduras de laje (34), cabos de protensão (35), abertura dominante (36), perfis próprios com f_y e f_u (37), aterro sobre a fundação (38), efeito construtivo (39), peças compostas e ligações de madeira (40), edificações vizinhas (41), atrito base–solo (42) e sapata piramidal (43).
- Arquivo mais seguro: gravação por arquivo temporário, Salvar confere se o arquivo abriria de volta, cópia automática com Arquivo > Recuperar; desfazer, refazer e recuperar conferidos num modelo de 47 mil barras.

### Ligações e fundações (v0.8, módulos auxiliares)

- Prédio de aço contraventado: a troca pelo mais leve escolhe vigas que cabem na alma do pilar e que aguentam a ligação com a diagonal, a flecha horizontal da viga mista deixa de usar a inércia da laje, o X de barra redonda vai na cartela em vez de furar a viga perpendicular, e a viga de 150 mm ganha ligação. Refazer pendentes passa a refazer contraventamento, terça e corrente. No galpão de duas naves, todos os encontros ganham ligação proposta, e gerar o resto depois de aprovar a proposta não põe mais uma junta entre as tesouras por cima dos joelhos. No galpão com ponte rolante, a proposta põe o assento da viga de rolamento no consolo, e ele não reprova mais por uma interferência que só existia no desenho. (#1828)
- Viga contínua na alma do pilar: nova ligação rígida, com chapas de continuidade entre as mesas do pilar, mesas da viga soldadas nelas e alma parafusada. O pórtico espacial da galeria, que ficava com 40 pontas de viga sem ligação, agora sai com todas.
- Torção do perfil U laminado: a verificação soma a tensão de empenamento, e a barra deixa de ficar com essa pendência.
- Nó soldado de treliça de U formado a frio: quando a solda na borda da aba do banzo não leva a força mínima da NBR 14762, o gerador põe duas chapas que prolongam as abas, com um rasgo de solda ao longo de cada barra, e verifica a solda, a barra e a chapa. Nenhum perfil muda.
- Ligações iguais (tipo, perfis, aços e face) formam um grupo: a geração dá a todas o mesmo detalhe, pela mais solicitada ou pela força mínima da norma, também nas bases com chumbadores; a lista de resultados e o memorial mostram a conta uma vez por grupo, com os números das ligações que ela cobre. Cada ligação segue verificada com os esforços dela.
- Fundações: a geração parte da menor sapata que atende, em vez de começar em h = 40 cm, e compara altura constante e piramidal sob pilar de concreto (opção na janela). O botão "Otimizar as sapatas", no lugar de "Ajustar", propõe a mais econômica para cada uma das gravadas, com ou sem folga, e o assistente usa a mesma busca. Quando o que falta não é solo, o ajuste sobe a altura antes de alargar a base. Em três projetos de teste, o concreto caiu 36 % no prédio e na casa e 9 % no galpão, que segue com altura constante
- Módulo de Ligações em janela própria (ADR 0100, 0160 a 0165), num fluxo inspirado no CYPE Connect: árvore de operações, esforços automáticos das combinações, geração automática com modelos prontos, dimensionamento automático, emendas, bases de pilar, contraventamentos e tubos; elementos finitos de casca da ligação (linear, elastoplástico, rigidez à rotação, flambagem) e verificação por eles; rigidez das ligações de volta à análise.
- Perfil inclinado cortado pela face de uma chapa (pé de escada, cumeeira, viga quebrada) chega inteiro nela, no 3D, no Revit e nos elementos finitos; antes, a parte da seção além do nó parava no nó. Um teste novo confere pelo sólido onde a solda encosta, por onde o parafuso passa e se as peças se cruzam.
- Bloco sobre estacas: opção no critério de concreto para verificar a biela junto à estaca no nível da armadura, com a área alargada a 45° como em Araújo (2021). Sem ela, segue a área da cabeça da estaca, que reprova blocos usuais (2,3 contra 0,9 no exemplo do livro)
- Fundações: a sapata isolada flexível passa a ser verificada como laje, por flexão, força cortante e punção (NBR 6118, 22.6.2.3, 19.4.1 e 19.5); antes saía "não verificada"
- Lajes: cobrimento por pavimento, na mesma tela dos de vigas e pilares; vale na verificação, nas barras e no memorial
- Lajes: o gancho das barras de cima da segunda camada para no cobrimento de baixo (descia um diâmetro a mais)
- Fundações: o ajuste e a geração de sapatas isoladas sobem a altura até ancorar as barras do pilar
- Fundações: o ajuste automático sobe o cobrimento que está abaixo do mínimo (antes a sapata crescia até 6 m de lado sem resolver) e usa os critérios e o sismo do projeto
- Pilares: o detalhamento confere se a altura da fundação ancora as barras do primeiro lance (NBR 6118, 22.6.4.1.2 e 22.7.4.1.4)
- Módulo de Fundações em janela própria (ADR 0131): sapatas isoladas, de divisa e associadas, blocos sobre estacas, gravados no arquivo (formato 24).
- Fundações com o peso próprio e o do aterro (formato 38), arrancamento, deslizamento pelo atrito base–solo (formato 42) e ajuste automático da sapata isolada que não atende (antes e depois, sem gravar; ainda sem botão na janela). Sapata piramidal (altura na borda e folga do topo, formato 43) gravada no arquivo e no IFC físico; a verificação e a janela ainda tratam a altura como constante.
- Acréscimo da tensão admissível do solo e da carga admissível das estacas com o vento como ação variável principal (NBR 6122:2019, 6.3.2): campo no critério de concreto, em porcentagem até 30, desligado por padrão; vale só nessas combinações de serviço, cada combinação contra o seu limite, também no ajuste automático e no memorial, com a nota do fator de segurança global de 1,6 e, acima de 15 %, das obras listadas no item.
- Radier estaqueado com efeito de grupo (formato 44): cada estaca carregada afunda as vizinhas, e as de canto recebem mais carga. Sem o grupo, o programa agora avisa que as molas são independentes, porque a estaca mais carregada pode sair menor do que é. Conferido com um memorial externo de 16 estacas: a mais carregada a 0,6%, as demais a até 2,5% e o mesmo recalque máximo. Ainda sem campos na tela.
- Espaçamento (4 diâmetros) e borda (cobrimento) mínimos dos chumbadores, pelo ACI 318-19, 17.9.2, em todas as bases com a fundação no modelo. (#1716)
- Estaca do bloco pela sondagem (formato 64, ADR 0288): com tipo, comprimento e SPT na janela de Fundações, a carga admissível digitada é comparada com Aoki-Velloso e Décourt-Quaresma, um botão usa a menor delas, e o fuste é verificado pela NBR 6122:2019 (8.6.3 e Tabela 4), com a armadura em nota.
- Bloco de uma estaca: com a carga centrada, é verificado na biela vertical e no fendilhamento (NBR 6118:2023, 21.2 e 22.7.3), com a área dos estribos horizontais, que a janela sugere, confere e desenha (posição "estribo horizontal"), com os verticais construtivos; antes saía como não verificado.
- Estaca pela sondagem: linha em branco entre as leituras de N é recusada na tela; antes as leituras de baixo entravam um metro acima.
- Viga alavanca: a ancoragem no pilar interno usa o menor lado dele quando tem menos de 20 cm; antes valia sempre o do pilar de divisa.
- Viga alavanca da sapata de divisa: o empuxo que o pilar de divisa, engastado nela, faz na base fica na própria viga, que liga as duas sapatas, e não vai mais para o solo. Desde o #1712 ele entrava na tensão no solo e no deslizamento das duas, com folga a mais: no Beachlife, a sapata interna F8 passava de 0,93 para 1,07 da tensão admissível. O momento nos pilares e a carga vertical seguem como estavam.
- Sapata isolada ou de divisa com o pilar tracionado: as barras de cima ganham posição própria ("superior a" e "superior b"), sugeridas, conferidas, desenhadas e na lista de ferros; antes a área só aparecia na trilha. Na piramidal, acompanham a rampa.
- Fundação baixa para ancorar as barras do pilar: o aviso do pilar e a janela de Fundações dizem a altura que resolve, sem mudar a gravada.
- Altura da fundação para ancorar o pilar: a janela e "Otimizar as sapatas" usam a menor altura em que as barras automáticas que saem nela ancoram (no P1 de uma casa, 40 cm em vez de 50).
- Sapatas vizinhas com as bases em cotas diferentes: aviso com o ângulo entre os bordos e a distância que resolve (NBR 6122:2019, 7.7.4).
- Sapata com a base descolada no ELU: quando o concreto simples não basta (sismo ou fck acima de 40 MPa), a malha de cima é sugerida, desenhada e conferida nas mesmas posições; antes ficava só uma nota.
- Blocos de 3 e de 5 ou mais estacas: os ganchos dos tirantes de um lado sobem entre as barras do lado vizinho; onde não cabem, sai a nota GANCHOS_NO_VIZINHO.
- Bloco sobre estacas com a sondagem gravada: a força horizontal passa a dar momento, deslocamento, armadura do fuste e estribos da estaca da fila da frente, a mais solicitada (Matlock e Reese, 1960; AASHTO LRFD, 2020, 10.7.2.4); antes saía só um aviso de que não era verificada. A estaca que precisa de mais aço que a taxa máxima reprova.
- Blocos sobre estacas: a ancoragem dos tirantes é conferida com as barras gravadas, da face de dentro da estaca à ponta (NBR 6118:2023, 22.7.4.1.1), e "Sugerir barras" escolhe as que ancoram. O bloco flexível (22.7.1) e a estaca fora do contorno do bloco deixam de passar: saem como não verificados, com o motivo.
- Pilarete de concreto sob pilar de aço: verificação da flexão composta nas duas direções, com 2ª ordem e momento mínimo, e da cortante; as barras do desenho, da lista de ferros e do Revit passam a ser as verificadas. "Otimizar as sapatas" lê os esforços uma vez só (13 para 8 s no galpão da v1.0).
- Sapata corrida sob parede (formato 69, ADR 0293): alvenaria com a carga por metro digitada ou parede de concreto com as reações do cálculo, no centro ou na divisa, com travessas de equilíbrio; dimensiona largura, altura e barras, e entra no memorial, na lista de ferros e nas quantidades.
- Sapata corrida de divisa com travessas: informe a fundação interna que as segura (pilares ou outra sapata corrida, formato 72, ADR 0295), e ela passa a ser verificada com o alívio e com a carga a mais que as travessas trazem.
- Sapata corrida sob parede de concreto: confere se as esperas da parede ancoram na altura dela e desconta a área que divide com outra sapata.
- Bloco sobre estacas com a biela alargada até a armadura (critério do projeto): o alargamento para na face do bloco e no meio do caminho até a estaca vizinha.
- Fundação do pilar interno da viga alavanca: entra metade do peso da viga, no que passa do alívio que ela traz.
- Sapata associada com pilar tracionado: as barras transversais de cima passam a ser sugeridas, conferidas e desenhadas (antes ficava só a pendência).

### Concreto (NBR 6118:2023)

- Pilar que não passa: a verificação diz a menor seção que atende, de 5 em 5 cm, já com o momento a mais que um pilar mais rígido atrai, e a menor que mantém um dos lados, com os limites de bitola, armadura máxima e emenda do detalhamento (num pilar de 15 × 30 cm, 20 × 30; num de 50 × 60 sob um de 30 × 70, 50 × 70). Com barras gravadas que não bastam, diz se a seção atende com as automáticas. Pilar com menos de 360 cm² (13.2.3), como o de 14 × 20 cm, passa a ser reprovado, e o γn dos lados entre 14 e 19 cm aparece na conta.
- Pilar que não ancora no pé ou no topo: a verificação traz a saída já calculada, com a menor altura da sapata, da viga de apoio ou da viga alavanca, de 5 em 5 cm, e, sem nenhuma dessas, a menor seção. No Beachlife, os cinco pilares que reprovavam por isso passam com as alturas propostas.
- Incêndio nos pilares de concreto: com o TRRF no critério e γz acima de 1,30, o memorial deixa a pendência no capítulo de estabilidade, porque os métodos da NBR 15200 para pilares não valem ali.
- Nervurada em duas direções: a cortante da nervura passa a ser a média das cascas na largura do entre-eixo, e não o pico de uma casca só. No contorno da região maciça, a malha de 0,25 m dava 38 % a mais que a de 0,50 m; agora dá 13 %. Laje que reprovava só por esse pico pode passar.
- O concreto que a laje e a viga moldadas no local têm em comum conta uma vez só no peso próprio, em todos os projetos; o cálculo diz quantos kN são. As cargas dos prédios de concreto caem: os projetos já calculados mudam ao recalcular, e as reações, as fundações e as armaduras com eles.
- Pilares, emenda: as barras dos lances e as esperas da fundação emendam com o comprimento de ancoragem inteiro (φ 10 em C30: 33 cm, antes 20). "Reduzir a emenda pela sobra de aço", na janela Concreto, volta ao comprimento menor de 9.5.2.3. As barras e as folhas de pilar de projetos existentes mudam: refaça-as. Sapata de divisa: o memorial explica por que a altura não é comparada com (a − ap)/3 na direção da viga alavanca. (#1693)
- Memorial: tabela com todas as vigas e todos os pilares, com Md, As calculada, As adotada, barras e situação. (#1693)
- Pilar circular com a cortante e a torção verificadas e levadas ao estribo (`CORTANTE` e `TORCAO`); antes saíam só como pendência. A NBR não dá bw e d da seção circular: valem D e 0,8·D do ACI 318.
- Memorial com a carga vertical de cada pavimento, permanente e de uso, em kN e por m² de laje: a laje esquecida ou a carga lançada em dobro salta à vista (Kimura, 2007, cap. 5).
- Aviso quando o prédio calculado em 1ª ordem é pouco rígido ao giro em planta, que o γz e o B2 não mostram, com o aumento do giro no memorial (Wight e MacGregor, 6ª ed., 12-9). Prédio com as paredes ou o núcleo perto do centro é o caso comum.
- Aviso quando uma laje de concreto é puxada no próprio plano além do que o concreto resiste (laje que leva a força do vento de uma parede de contraventamento a outra), com a armadura a somar. A tração também entra na fissura e na flecha, e na face das vigas segue na direção dela.
- Módulo Concreto, aba Reservatórios: cálculo da caixa inteira (paredes e fundo) por um modelo de cascas, com a flexão nas duas direções, a tração que uma parede passa à outra e ao fundo, a armadura de cada face e a fissura. Antes só havia a faixa vertical de 1 m, sem armadura horizontal nem essa tração.
- Barras corridas de vigas alinhadas que a busca das posições deixava uma dentro da outra, com o aviso ESPACAMENTO_LIVRE, passam a ser separadas: as duas percorrem a largura juntas, e as vizinhas se acomodam.
- Vigas: o par de barras dos cantos corre por vários vãos, até a barra comercial, com as duas iguais numa posição só ("2 N1"). Antes, onde faltava lugar no apoio, só uma do par se juntava à do vão vizinho, e a viga saía com barras avulsas e bitolas misturadas. A lista de ferros de projetos já gravados muda.
- Vigas, união dos negativos como no Eberick, com duas opções na janela Concreto. "Unir negativos com distância de até" (450 cm): até essa distância entre as pontas, uma barra só corre o vão; acima, sai uma por apoio. Antes a barra corria sempre. "Agrupar bitolas com relação de área menor que" (3): os pares de cima de vãos vizinhos com φ 8 e φ 12,5, por exemplo, viram um par só, na bitola maior. A lista de ferros de projetos já gravados muda.
- Vigas, quatro opções novas de dimensionamento na janela Concreto. "Mesma bitola nos vãos vizinhos" (10 %): na viga contínua, o vão troca a bitola dele pela do vizinho quando isso custa até essa parte do aço dos dois, e o mesmo par de barras corre por mais vãos; muda o aço automático das vigas contínuas, e as barras gravadas ficam. "Bitola mínima da armadura comprimida", "Comprimento mínimo de cada faixa" de estribos e "Aumentar a bitola abaixo de (fração de h)" nascem desligadas.
- Vigas, porta-estribo: no vão em que os negativos ficam a mais de 4,50 m um do outro, as duas barras de canto também param e o meio leva 2 φ 8 emendadas nelas, em vez do φ do negativo de ponta a ponta. E a barra de viga cruzada por outra mais alta não sai mais do canto à toa: antes ela desviava de barras que passam bem abaixo dela.
- Vigas, desenho: a janela Concreto mostra a viga inteira, com todos os vãos, cada barra uma vez só e um número só por posição, o mesmo da folha do Revit e da ficha da barra. Entram as laterais, os grampos, os estribos das emendas e um estribo desdobrado por posição, e o gráfico de As acompanha a viga toda. A seção sai das barras no lugar, no meio do vão e na face do apoio, com o número de cada uma: antes ela arrumava as camadas por conta própria e podia não bater com a chamada (1c/2c). As faixas de estribo passam a contar os estribos da lista de ferros.
- Barras de viga quase iguais saem numa posição só: as gêmeas que só diferiam no recuo do gancho ficam com a mesma medida, e as cortadas pelo diagrama com até 40 cm de diferença viram um corte só. O limite está na janela Concreto, em "Igualar barras com diferença de até". Com isso, a lista de ferros de projetos já gravados muda.
- Barra de cima da viga e barra do topo do pilar que dobram tracionadas no nó de pórtico saem com o diâmetro de dobra de 18.2.2 (15φ·σs/fyd), a perna mais longa que ele pede e a verificação DOBRA_NO_PORTICO; estribos do pilar com cortante ou torção seguem também o passo das vigas (18.4.3).
- Pilar cujo estribo cobre cortante ou torção, e pilar-parede: sai o par de bitola e passo mais leve, em vez de só engrossar a bitola.
- Pilar-parede em L, T e U, de caixa de escada e elevador: verificação da seção inteira e de cada lâmina (NBR 6118, 15.9), com barras e estribos na lista de ferros. A punção da laje sobre ele usa o polígono circunscrito à seção (19.5.2.6). O empenamento fica de fora (docs/limitacoes.md).
- Nó viga–pilar: a compressão diagonal é verificada no topo de cada lance, o canto de cobertura com viga alta ganha estribos no nó e o que abre avisa das barras inclinadas (NBR 6118, 21.4).
- Viga-parede contínua: as barras saem automáticas, com a armadura do apoio dividida entre a face de cima e as laterais (NBR 6118, 22.4.4.1) e corrida pelos apoios. A armadura do apoio cai até 19 % entre vãos de viga-parede com vão acima de 1,25 vez a altura, porque a deformação por cortante passa momento do apoio para o vão.
- Abertura grande em viga: sem a dispensa da NBR 6118, 13.2.5.1, os banzos de cima e de baixo são verificados (21.3), e as barras deles, os estribos ao lado e as inclinadas dos cantos saem no detalhamento e nas folhas (onde não cabem, a nota traz as áreas para armar à mão); o que a conta não cobre segue "não verificada".
- Choque de veículo em pilar de garagem ou ao lado de via (NBR 6120:2019, 6.6.1): os pilares selecionados ganham os casos excepcionais das Tabelas 13 e 14, em Cargas > Choque de veículo ou pelo assistente.
- Estribos de suspensão no apoio de viga em viga e armadura da viga-parede (tirante inteiro até os apoios e malha das duas faces) saem no detalhamento, na lista de ferros e nas folhas; antes só um aviso dizia para fazer à mão
- Barras automáticas de viga estreita: menos camadas quando nenhuma bitola cabe nas do critério, e a compressão e os estribos cobrem o que a altura útil dessas camadas pede.
- Sobrecarga alternada entre vãos: Gerar combinações cria os casos com vãos alternados, dois vãos vizinhos e xadrez nos pisos em que a NBR 6118 (14.6.6.3) não os dispensa, e os refaz quando a carga ou o piso muda. Critério "Sobrecarga alternada entre vãos" para gerar sempre ou não gerar. O aviso de falta de alternância passa a olhar só as lajes que chegam na viga (ADR 0285).
- Flecha de viga medida e limitada pelo vão entre os apoios, mesmo com a viga dividida em várias barras; pilar que nasce na viga deixa de contar como apoio dela.
- Flecha da laje em duas verificações: em relação às vigas, com o vão dela, e do conjunto até os pilares, com a diagonal dos dois vãos.
- Desaprumo nas quatro direções (+X, −X, +Y e −Y) num cálculo só, em Configurações do concreto, na aba Estabilidade global e no assistente: as combinações saem com os dois sinais e cada barra fica com o pior caso.
- Os relatórios do assistente e a tela de verificação guardam o detalhamento junto com a análise: num prédio de 477 barras de concreto, o relatório de concreto caiu de 43 para 8 s, a revisão de 27 para 1 s e o memorial de 44 para 17 s. Mudar o modelo, a armadura ou o critério refaz a conta.
- Configurações do concreto por tipo de peça: cobrimento, estribo e bitolas separados para vigas e pilares, cobrimento e bitolas próprios das lajes, limite de flecha das vigas e rigidez à torção das vigas a 15 % (14.6.6.2) num clique.
- Lajes nervuradas com região maciça sobre pilar de borda não reprovam mais por engano na flexão: cada borda ancora o momento médio na face da viga, na faixa do pilar, e não o pico no eixo do pilar, e o gancho vai até a face de fora da viga de borda
- Laje nervurada em duas direções com menos aço: cada direção com o momento dela, e a barra da nervura com a menor sobra (1 φ12,5 no lugar de 2 φ10 quando basta). No prédio de Paiva, 11 % menos aço nessas lajes. A fissura passa a usar a bitola que a nervura recebe
- Quantitativo e memorial: o aço das lajes nervuradas calculadas entra no total (as mesmas barras do Revit); antes ficava em "Fora da armadura"
- Espaçamento das barras nas vigas: na mudança de largura cada viga para no pilar com gancho; o traspasse por contato encosta no vizinho do próprio lado e só vai para o lado com a folga até a posição seguinte; o memorial conta cada encontro uma vez e separa nó ou emenda de vão (Paiva: 1.087 → 684 avisos, nenhum no vão)
- Barras das vigas de concreto posicionadas pela viga contínua inteira: as emendas ficam encostadas ou à folga de 18.3.2.2, passam entre as barras dos pilares e das vigas que cruzam e, onde não cabem, viram uma barra só até a barra comercial. No prédio de Paiva, de 239 para 4 vigas com barras perto demais, e de cerca de 4.000 para 121 cruzamentos com barra de pilar. As posições mudam: refaça as folhas de viga já impressas. A barra do meio da face do pilar passa a deixar também a folga da norma até a faixa da viga, e a dobra do pilar no topo do prédio desce onde vigas se cruzam: refaça também as folhas de pilar.
- Lajes nervuradas, treliçadas e de vigota: flecha e fissuras da nervura como viga T (Branson, fluência, ℓ/250 e wk), na tela e no memorial; a pendência NERVURADA_SEM_ELS fica só quando faltam as combinações de serviço
- Vigas (flexão, T e L, cortante, torção, flecha, fissuração), pilares (até o método geral e pilares-parede), lajes (punção, Wood-Armer, mínimas), ancoragem e emendas; tela em abas e módulo com detalhamento de viga e armaduras editadas (formato 26).
- Lajes protendidas (ELU e ELS), muro de arrimo, consolo, dente Gerber e furo em viga; elevação da viga no padrão de detalhamento (camadas, faixas de estribo, estribo desdobrado); padronização das armaduras por grupo; quantitativo e taxas de aço por tipo de peça.
- Configurações do concreto, aba Detalhamento: espaçamento em múltiplos, mínimo e máximo (estribos de vigas e de pilares e malha das lajes), camadas de barras nas vigas e taxa máxima de armadura do projeto em vigas e pilares. Em branco, tudo sai como antes.
- O espaço entre barras de vigas, pilares e fundações usa o agregado do critério (NBR 6118, 18.3.2.2 e 18.4.2.2). Antes usava sempre 19 mm: quem adota agregado maior deve gerar as armaduras de novo.
- Flecha das lajes com a fissuração trecho a trecho, nas duas direções e nas duas faces (numa laje publicada, 6,2 cm contra 5,0 medidos na obra; antes, 10,4). Nas configurações: limite de flecha total e depois da parede das lajes, idade média da carga na flecha de vigas e lajes, e a opção de voltar à seção mais fissurada na laje inteira.
- Fator da rigidez à torção das lajes, de 0 a 1, em Configurações do concreto > Análise (formato 55; padrão 1, sem mudança nos projetos antigos).
- Concreto (fck) de vigas, pilares e lajes e cobrimento de vigas e pilares por pavimento, em Configurações do concreto > Pavimentos.
- Flecha das vigas de concreto com as barras adotadas: a rigidez fissurada usa o aço do detalhamento, a fluência desconta o aço comprimido, e no balanço o giro do apoio leva a rigidez do vão vizinho. A flecha total sai menor, sobretudo em balanços.
- Contraflecha de vigas e lajes descontada da flecha total, até ℓ/350, e fator da fluência (αf) digitado, em Configurações do concreto > Flecha e vibração.
- Fatores da não linearidade física aproximada (15.7.3) editáveis para vigas, pilares e lajes, em Configurações do concreto > Análise. O memorial diz os usados e avisa quando passam do que a norma aceita.
- Laje apoiada nas vigas sem continuidade, para todas em Configurações do concreto > Análise ou por laje nas propriedades (formato 56; padrão contínua, sem mudança nos projetos antigos).
- Cortante e torção das vigas pelo modelo de cálculo II (NBR 6118, 17.4.2.3), com o ângulo da biela de 30° a 45°, em Configurações do concreto > Dimensionamento. Vazio segue o modelo I.
- Redistribuição do momento negativo das vigas contínuas nos pilares internos (NBR 6118, 14.6.4.3), com δ de 0,75 a 1, em Configurações do concreto > Flexão, cortante e taxas. Vazio segue a análise elástica.
- Situação de incêndio (NBR 15200:2024) em vigas, pilares e lajes de concreto, com o tempo requerido de 30 a 180 min em Configurações do concreto > Incêndio. Vem desligada; o que o método não cobre sai como não verificado (docs/limitacoes.md). A edição de 2024 passa a cobrir pilar com b' abaixo de 19 cm, excêntrico ou esbelto (Anexo E), pilar-parede (Tabela 13) e laje maciça ou lisa com cabos.
- Vibração do piso (NBR 6118, 23.3): frequência natural das lajes com as vigas contra 1,2 vez a crítica do uso, digitada em Configurações do concreto > Flecha e vibração. Vem desligada.
- Detalhamento das vigas de concreto: separar em duas a barra negativa pedida nos dois apoios, a partir de uma folga; barras de baixo sem corte; comprimento arredondado para um múltiplo. Em Configurações do concreto > Detalhamento, desligados por padrão.
- Plantas em PDF (Arquivo): uma folha por nível, em escala, com nomes, seções, cargas, lajes e eixos, direto do Reação. No tema claro, o fundo dos nomes na planta deixa de sair escuro.
- Peso das paredes a partir do IFC de arquitetura: "Propor carga das paredes", no painel Máscaras, leva cada parede para a viga embaixo dela ou, sem viga, para a laje, com o peso da NBR 6120 pelo material do tipo, e o assistente faz o mesmo. A laje passa a aceitar carga em linha (formato 60, ADR 0282).
- Interferência com a arquitetura: "Conferir interferência", no painel Máscaras, aponta viga que desce no vão de porta ou janela, pilar no vão, viga com pouca altura livre, pilar fora das paredes e peça que passa da face da parede, pelo IFC importado; o clique mostra a peça, e o assistente faz a mesma conferência.
- Carga das paredes pelo IFC: pilar que a arquitetura desenhou como parede (tão curto quanto a espessura) deixa de virar carga, com aviso.
- Planta: viga em pedaços com o nome automático ("P5") passa a sair com o número do primeiro pedaço ("V92"), para não se confundir com o pilar P5.
- Botão Escada na aba Modelo: escada reta, em L ou em U por cliques, na planta ou no 3D, com a prévia no cursor. O número de espelhos sai do desnível, o lance fica no esquadro da viga, a espessura é a menor que atende e a viga do patamar é criada quando falta. A planta mostra os degraus e a seta de subida, e a escada se seleciona, edita, move, copia e apaga como as outras peças.
- Aba Escadas da janela Concreto: corte longitudinal com as barras de cada escada do modelo, tabela de barras, consumo e o resultado do dimensionamento. No canto reentrante do patamar de cima as barras se cruzam (NBR 6118:2023, 18.2.3). O memorial ganhou a tabela de barras.
- Escada: ancoragem da barra principal conferida nas vigas de concreto dos apoios (NBR 6118:2023, 18.3.2.4.1), com gancho quando a reta não cabe e ℓb,mín exigido nos dois casos, e espera na viga de baixo com a emenda calculada. A escada que não ancora passa a sair como não atende na tela e no memorial. O Quantitativo, a planilha dele e o memorial somam o concreto, a fôrma e o aço das escadas.
- Escada: aviso quando o degrau sai da fórmula de Blondel (piso + 2 espelhos de 63 a 65 cm, NBR 9050:2020, 6.8.2), ao digitar as medidas no lançamento, nas Propriedades e na aba Escadas, com o número de espelhos e o piso que atendem.
- Escada no modelo: a aba Escada do módulo Concreto lança o lance entre duas vigas, e as reações dele, permanente e de uso, carregam as vigas ou a laje de cada ponta. A escada aparece na vista e no memorial, com o dimensionamento, e o assistente faz o mesmo (formato 61, ADR 0283).
- Janela Concreto em abas por tipo de peça: Pilares, Vigas, Lajes, Escadas, Muros, Reservatórios, Consolos e furos e Quantitativo.
- Vista Prumada na aba Pilares: o pilar inteiro, da fundação ao topo, com a armadura, a envoltória, o aproveitamento de cada lance e o que muda na emenda.
- Laje que atende à flecha ganha um aviso, na tela e no memorial, quando passaria do limite se fissurasse com 2/3 do momento de fissuração. Essa fração também é critério, em Configurações do concreto > Flecha e vibração; vazio segue a NBR 6118.
- Laje maciça em balanço (sacada): momentos e cortante com o γn da NBR 6118, 13.2.4.1 (1,45 com 10 cm, 1,35 com 12 cm, 1 a partir de 19 cm), também no trecho de uma placa única que passa além da viga, mostrado na tela, no memorial e ao assistente. Laje abaixo da espessura mínima (7 cm; 10 em balanço; 16 lisa, 14 com capitel) ou sem bitola que cubra a armadura não atende, com o motivo; entre 7 e 8 cm sai a nota de que só serve a cobertura.
- Muro de arrimo: saem as barras do fuste, da ponta e do talão, com a fissuração (NBR 6118, 17.3.3.2), a ancoragem do fuste na base e a distribuição; antes vinham só as áreas, e a tela não avisava que essas contas faltavam. O que segue fora (nó do fuste com a base, estabilidade do talude e drenagem) aparece no resultado.
- Muro de arrimo: fatores mínimos ao tombamento e ao deslizamento digitados na tela (padrão 2,0 e 1,5).
- Configurações do concreto > Detalhamento: comprimento comercial da barra (padrão 12 m) e alcance mínimo dos negativos das lajes (padrão 0,25 e 0,20 do vão).
- Configurações do concreto em janela própria, fora da janela onde se editam vigas, pilares e lajes: análise, dimensionamento e detalhamento por tipo de peça, com a explicação e o item da norma ao lado de cada campo. Entraram nela o nó de viga e pilar, o efeito construtivo, o aumento da tensão do solo com vento e a biela do bloco sobre estacas.
- Menor lado, menor altura e múltiplo dos lados das sapatas isoladas em Configurações do concreto > Fundações, usados ao gerar e ao ajustar sapatas.
- Bitola do porta-estribo, bitola e altura mínima da armadura de pele e um só espaçamento de estribos no vão, em Configurações do concreto > Vigas.
- Viga com as barras cortadas de duas em duas: a que sobrava sozinha no vão, cada uma com um comprimento, sai no mesmo corte da vizinha enquanto a mais curta cresce até três vezes o valor de "Igualar barras com diferença de até"; e, das barras que vão ao apoio, vai a última também quando ela sobraria sozinha.
- Vigas de concreto com menos barras, em vez da menor área de aço, em Configurações do concreto > Vigas.
- Viga automática com menos barras e mais grossas quando custam até 5 % a mais de aço (4 φ 10 no lugar de 6 φ 8), e com a bitola mais fina só onde a grossa não ancora no apoio extremo.
- Rotação da viga sob parede de alvenaria (0,0017 rad, NBR 6118, Tabela 13.3), junto da flecha depois da parede, onde o critério traz esse limite.
- Estribos de suspensão concentrados numa faixa até a altura da viga de apoio (Leonhardt e Mönnig): antes a faixa ia até a largura da apoiada mais a altura dela, e o passo saía maior.
- Pilar de concreto com a menor área de aço, mesmo com mais barras, em Configurações do concreto > Pilares. A tabela de verificações e a folha de cálculo do pilar mostram as barras do detalhamento; antes diziam sempre 8, também onde ele punha mais.
- Folga para o vibrador entre as barras de cima das vigas, em Configurações do concreto > Vigas: menos barras por camada, com o vão no meio da largura e a altura útil das camadas que sobram. O corte da viga na tela passa a desenhar as barras de cima em camadas; antes punha todas numa linha.
- Armadura de punção com a disposição dos conectores: linhas, conectores por linha, s0 e sr, até o contorno que dispensa a armadura (NBR 6118, 19.5.3.4 e 20.4), na aba Punção e no memorial. Em Configurações do concreto > Lajes, bitola e distâncias dos conectores e a armadura mínima quando a estabilidade do prédio depende da laje (19.5.3.5). Os conectores entram na lista de ferros e no quantitativo da laje, no memorial e na planilha.
- Blocos sobre estacas: estaca tracionada, com o modelo de bielas espelhado e as barras de cima (NBR 6118, 22.7.4.1.1), e armadura de suspensão quando as estacas ficam a mais de três alturas do bloco (22.7.4.1.3). As duas entram na sugestão de barras, no desenho, na lista de ferros e no memorial. Em Configurações do concreto > Fundações, a carga admissível à tração como fração da de compressão.
- Viga alavanca da sapata de divisa: seção e barras gravadas no arquivo (formato 59, ADR 0281), verificação de flexão, cortante na sapata e no vão, pele e ancoragem na divisa, desenho na janela de Fundações e no memorial, lista de ferros e quantitativo. "Otimizar as sapatas" passa a dimensionar também a de divisa, com a viga, e a associada.
- Blocos sobre estacas, em Configurações do concreto > Fundações: ângulos menor e maior da biela, menor distância entre estacas, distância da estaca à face do bloco e as armaduras lateral e superior dos blocos com estacas em linha.
- Limite de abertura de fissura das vigas e lajes, em Configurações do concreto > Flecha e vibração. Vale o menor entre ele e o da NBR 6118, Tabela 13.4.
- Número mínimo de barras do pilar automático (padrão 4 no retangular e 6 no circular ou com TRRF) e barras de fora dos cantos só nas duas faces maiores, em Configurações do concreto > Pilares. O pilar circular passa a sair com mais de 8 barras onde o espaçamento pede.
- Situação de incêndio do pilar: a resistência usa as barras gravadas ou as do detalhamento, no lugar delas. Antes usava sempre 8 barras com a área que o cálculo pedia.
- Estribos de 4 ramos ou mais nas vigas de concreto largas, com os estribos de dentro no desenho, na lista de ferros e no Revit, e a largura até a qual bastam 2 ramos em Configurações do concreto > Vigas.
- As barras sugeridas na folha da barra, na verificação de concreto e nas fundações seguem o agregado do critério; as duas primeiras, também o estribo, as bitolas e as camadas. Antes usavam os valores padrão.
- Laje treliçada: linhas de escoras na concretagem, distância entre elas e carga por metro, na janela de lajes e no memorial. (#1716)
- Viga pré-moldada com capa moldada no local: a peça sozinha na montagem, com ou sem escora, os estribos que costuram o contato dos dois concretos e a flecha da montagem, pela NBR 9062:2017, 6.3, nas opções da aba Norma do tipo de barra. (#1766)
- Pré-laje treliçada como tipo de laje: armadura que cruza as juntas calculada e desenhada só na capa, contato entre a placa e a capa pela NBR 9062:2017, 6.3.3, e escoras na concretagem. (#1771)
- Nervura de travamento da laje treliçada, com o número, a largura e as barras pelo vão e pela altura da treliça, na planta e na lista de ferros. (#1782)
- Consolo e dente Gerber: força horizontal mínima pelo tipo de apoio (NBR 9062, 7.3.9), barras do tirante e da costura e as medidas mínimas da peça. (#1826)
- Viga pré-moldada: aviso quando a peça solta é esbelta demais para o saque, o transporte e a montagem (NBR 9062, 6.1.6). (#1826)
- Cálice de fundação com colarinho: embutimento, pressões e armaduras pela NBR 9062 (7.7), na janela Concreto e no assistente. (#1826)
- Cálice gravado na sapata ou no bloco, verificado com as reações do cálculo, com as barras do colarinho e a punção da sapata, na tela, no assistente e no memorial. (#1845)
- Consolo nas opções de norma da viga pré-moldada, verificado com a reação do cálculo, e o botão Apoiar em consolo em Liberações, que leva o momento da excentricidade ao pilar. (#1845)
- Lista de ferros e quantitativo com as barras do consolo, as do colarinho do cálice e o trecho do pilar dentro dele. (#1845)
- Viga e pilar pré-moldados verificados no saque, no transporte e na montagem, com a posição das alças escolhida ou digitada. (#1875)
- Consolo no critério da viga: ancoragem do tirante verificada na largura do pilar, com as barras escolhidas para caber. (#1875)
- Peça pré-moldada solta: cortante, fissuração e alça de içamento, com o ângulo do cabo no critério. (#1894)
- Torção da viga no consolo do pilar pré-moldado, com a torção acidental do apoio. (#1894)
- Concreto pré-moldado (C30 a C50) na lista de materiais. (#1845)
- As opções de norma digitadas para barras de concreto ou madeira sem tipo de barra passam a valer: antes o botão ficava desligado. (#1845)
- Aviso no pilar de concreto que só recebe vigas rotuladas: 0,4·EcIc no lugar de 0,8 (El Debs, 2000, 3.7). (#1716)

### Assistente de IA

- Roteiros completos pelo assistente, do gerador ao memorial: galpão em Belém (V0 pela posição, troca pelo mais leve), prédio de concreto de 5 andares e prédio de aço com laje mista; propostas novas de vento dinâmico, vento nas barras, carga nos pisos e madeira. Revisão do modelo (cargas sem destino, nós soltos, verificações omitidas) também na tela, com "Comparar antes e depois" no cartão da proposta.

### Validação

- Os 22 pórticos de Ziemian (análise linear, P-Delta, grandes deslocamentos e αcr), exemplos de Bastos, SCI P358/P398/P460 e um relatório do CYPE 3D comparados em `docs/benchmarks.md` e `docs/validacao.md`; ligações, viga mista, torres e torção conferidas contra o OpenSees.

### Desempenho

- Janela Concreto: clicar num pilar ou numa viga aproveita o detalhamento já feito, em vez de refazer o dos vizinhos a cada clique, e as outras peças vão sendo detalhadas enquanto a pessoa olha a primeira. A conta das lajes só roda com a aba delas à vista.
- Cálculo com o computador cheio: as combinações continuam em paralelo enquanto a memória que sobra dá para elas (antes, passando de 3/4 de uso, rodavam uma por vez, com uma limpeza de memória em cada uma). O IFC de arquitetura de fundo devolve a memória da leitura e não se refaz a cada edição.
- Estudar o galpão inteiro cerca de um terço mais rápido (as variantes são calculadas ao mesmo tempo, até três, e a troca de perfis não segura mais um núcleo pelo outro) e verificação da seção de pilares de concreto em cerca de 40 % menos tempo, com os mesmos resultados.
- Análise linear cerca de 3 vezes e P-Delta cerca de 5 vezes mais rápidos no exemplo completo; modal, flambagem e verificação de pilares de concreto aceleradas em prédio com lajes; Verificar modelo, edição e tabelas de resultado sem travar a tela em modelo de mais de mil barras.
- Corrigido: com a imperfeição geométrica (desaprumo) ligada, a verificação do aço usava Cb = 1 na ponta da barra e dava aproveitamento maior que o certo, ou parava com erro quando a barra era dividida no cálculo; a redução de cargas da NBR 6120 não encontrava os pilares.

### Ponte OpenFOAM

- CFD de vento com o OpenFOAM instalado pelo usuário (ADR 0230): caso gerado, rodado e lido, Cp virando casos de vento, túnel virtual na tela com resultado guardado no arquivo (formato 22).

## V0.3.0 — IA no lançamento (08/12/2026)

Terceira versão: o Reação ganha um **assistente de IA** que lê o modelo e **propõe** alterações, e elas só entram no modelo depois da aprovação do usuário na tela. A IA nunca produz número de engenharia: quem calcula é o motor.

> **Aviso técnico.** Ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto.

### Assistente de IA (`Reacao.Mcp` e `Reacao.Editor.Assistant`)

- Servidor MCP em processo próprio (ADR 0090), para o Claude Desktop e outros clientes: leitura do modelo, dos casos, das combinações, dos resultados e das mensagens da verificação.
- Propostas com aprovação (ADRs 0091 e 0092): nós, barras e apoios por coordenadas, cargas, troca de seção (inclusive seção composta), alteração de barras e pórtico plano gerado. Aprovação total ou parcial no painel "Propostas do assistente", como um passo do desfazer marcado como do assistente.
- Registro do que o assistente alterou gravado no `.reacao` (formato 8), com só as linhas aprovadas.
- Análise da proposta antes de aprovar: deslocamentos, esforços e reações atuais e propostos.
- Entrada por texto e voz pelo cliente de IA (ADR 0093), por croqui ou planta lidos da máscara DWG, DXF ou PDF vetorial, com contornos fechados e camadas (ADR 0095), e por scripts em Python pelo mesmo canal, instalável com pip e testado no Windows (ADR 0094).

### Interface

- Máscara DWG, DXF ou PDF de lançamento, com escala, origem e snap (ADR 0038, formato 10).
- Vistas com nome gravadas no arquivo (formato 9): plantas por nível, elevações e cortes como no Revit e no Eberick, e 3D da seleção.
- Laje como objeto, com a malha gerada só no cálculo; panos de carga; contraventamento com tirantes e pares de contraventamento (formato 12).
- Contorno real das seções na tela, perfil deitado e disposição da seção composta na janela de seção.
- Gerador de pórtico plano, cota e entrada dinâmica, nó no cruzamento, unidades de exibição nas caixas de entrada, mínimo das reações na envoltória e botões de P-Delta, modal e flambagem na aba Análise.

### Catálogo e núcleo

- Seção composta: perfil-base, disposição, ligação e dados adicionais para laminados, soldados e formados a frio, com torção pela linha média de parede fina.
- Perfis soldados PS e PSM (NBR 5884) e perfis T laminados.
- Motor: barra de seção variável (mísulas), pares de contraventamento na flambagem e na 2ª ordem, pushover com carga constante, fibras em forças com carga no vão, gerador de tetraedros para sólidos, Cholesky 2,3 vezes mais rápido em modelos 3D grandes, flecha exata depois de carga concentrada.
- Ponte OpenSees: seção variável, empenamento impedido, Timoshenko e ligação semirrígida com carga concentrada, liberações de força, massa consistente, flambagem com P-δ dentro da barra e diagramas ao longo da barra.

### Adiantado da v0.4 (Normas)

- NBR 8800:2024: compressão com barras compostas e presilhas, flexão e cortante de todas as seções, tração, flexocompressão, torção, forças localizadas, seção variável, viga mista, fadiga e ligações metálicas (ADRs 0052, 0054 e 0055); viga alveolar por método próprio (ADR 0053).
- NBR 14762: compressão, flexão, distorcional e faixas finitas.
- NBR 6120: redução de cargas variáveis em pilares e fundações; posições de ponte rolante; γg do peso próprio por material.
- Infraestrutura da trilha de cálculo e cadastro único de bibliografia (ADR 0019, feita na ADR 0052).

### Decisões

ADRs 0032 a 0039 (interface), 0051 a 0056 (normas e formatos 8 a 12), 0090 a 0095 (IA).

### Validação

1.700 testes automáticos (motor 783, editor 285, interface 200, catálogo 194, normas 161, ponte OpenSees 49, servidor MCP 28), mais 84 que rodam quando o OpenSees está instalado. Testado pelo mantenedor de ponta a ponta: Claude Desktop, servidor MCP e Reação desenhando o modelo proposto.

### Ainda não tem

Aba de verificações por barra na tela (o dimensionamento existe no núcleo, falta ligar à interface), γz e α, apostila do cálculo, vento (v0.5) e instalador. O programa ainda não foi testado em uso real no macOS.

## V0.2.0 — Interface e cargas (04/12/2026)

Segunda versão: o Reação ganha **interface gráfica**, **normas de ações e combinações** e um **segundo motor de cálculo** para conferência (OpenSees). Ainda sem dimensionamento.

> **Aviso técnico.** Ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto.

### Interface (`Reacao.App` e `Reacao.Editor`)

- Programa desktop em Avalonia, .NET 10, em PT-BR e EN-US: faixa de abas pelo fluxo de trabalho, painéis acopláveis, temas claro e escuro, busca de comandos (Ctrl+K).
- Abrir e salvar `.reacao`, desfazer e refazer, exemplo de galpão 20 × 18 m embutido (aba Arquivo → Exemplo).
- Vista 3D com os perfis do catálogo extrudados pelas cotas, planta, elevação, cortes, várias vistas e cubo de vista; eixos e níveis com nome.
- Seleção por janela, cruzada e filtro; snap, ortogonal, grade e entrada de coordenadas; criar e editar nós, barras, apoios e cargas; mover, copiar, espelhar, matriz e medir.
- Inspetor do modelo, propriedades com edição em lote, tabelas editáveis, escolha de seção pelo catálogo e cadastro de perfis do usuário.
- Aba Configuração (antes Critérios): dados gerais do projeto, unidades de exibição, norma e nível dos critérios, coeficientes de cada caso e combinações geradas.
- Melhorias da avaliação de 03/12 (ADR 0024): escolha de seção por fabricação, formato e série; carga em barra visual com cor por caso; apoios por botões e apoio personalizado; símbolos de ligação nas pontas das barras; gerador de eixos e níveis.
- Calcular (F5), em segundo plano: deformada, reações e diagramas por caso, combinação ou envoltória, com extremos e sondas; mensagens da verificação e do cálculo apontando os elementos na tela.

### Normas, critérios e cargas (`Reacao.Codes`)

- Norma plugável; natureza, ocorrência e grupos dos casos de carga.
- Geração das combinações da NBR 8681:2025: ELU normal, especial ou de construção e excepcional; ELS quase permanente, frequente e rara.
- γ e ψ da NBR 8681 e cargas de uso, pesos de materiais e componentes da NBR 6120:2019 como dados, cada valor com o item e a tabela de origem (sem texto da norma).
- Imperfeições globais como casos de carga; perfis de critérios em três níveis com aviso de desvio da norma; importação de cargas por CSV; dados do memorial com a origem de cada coeficiente.
- Formato `.reacao` evoluiu da versão 1 à 7 (natureza e grupos, eixos e níveis, orientação do perfil, dados do projeto, motor oficial, tipo do material, descrição do caso, camadas, projeto da barra, placas e panos de carga), com migração automática.
- γg do peso próprio pelo tipo de cada material (aço, moldado no local, pré-moldado, madeira etc.), com a opção do projeto como sobrescrita; sem tipo informado, vale o maior coeficiente, como antes, e nenhum projeto existente muda de número.
- Ajuda em PT-BR e EN-US de cada opção e coeficiente da NBR 8681, em redação própria, para o botão "?".

### Dois motores (`Reacao.OpenSees`)

- Modos Reação, OpenSees e Comparação; o motor oficial fica gravado no projeto.
- O OpenSees é externo (licença da Universidade da Califórnia): o usuário instala o OpenSeesPy, e o Reação gera o script, roda em processo separado, lê os resultados e compara deslocamentos, reações, esforços, modos e flambagem, com tolerância por grandeza.
- Catálogo das diferenças de formulação entre os dois motores, com explicação e 14 referências conferidas.

### Núcleo e catálogo

- Diagnósticos com código, argumentos e elementos citados; cancelamento e progresso nas análises longas; resultado montado a partir de outro motor.
- Correções do motor: análise modal com massa concentrada (de minutos para segundos), mola muito rígida em ligação semirrígida, carga que cita elemento de outro modelo.
- Seções de concreto paramétricas no catálogo (retangular, circular, T, L e I; ADR 0060) e malha de contorno qualquer reaproveitando os nós da borda.
- Contorno real das seções (raios de laminação e de dobra, mesas inclinadas, furos) em todos os 5.258 perfis do catálogo e orientação do perfil gravada na seção; a tela passa a usá-los na próxima versão.

### Entrou depois do fechamento de 03/12 (PRs #66 a #80)

- Interface: deformada em cores, camadas, janela Tipo de barra, materiais do modelo, varredura do Verificar, cargas pela seleção (momentos, recalque, alongamento), placas pela tela, panos de carga e modelo de análise no Calcular (PRs #66, #67, #69, #71, #73, #76, #77, #79).
- Formato `.reacao` versão 7: projeto da barra, disposição da seção, configurações de análise, placas e panos de carga (ADR 0050, PR #72).
- Núcleo: panos de carga e lista de verificações (#70), barras carregadas divididas nos nós (#74), revisão do motor gráfico (#75).
- Catálogo: tipo do material (#68), `Section.Bounds` (#78), concreto vazado e aço de armadura (#80).

### Decisões

ADRs 0015 a 0031 (frentes, escopo do motor congelado, dois motores, .NET 10, trilha de cálculo e apostila, interface), 0040 a 0050 (normas e formatos 2 a 7), 0060 (seções de concreto) e 0080 e 0081 (ponte OpenSees).

### Validação

1.372 testes automáticos (motor 752, catálogo 171, editor 183, interface 144, normas 78, ponte OpenSees 44), mais 62 que rodam quando o OpenSees está instalado. Projeto em .NET 10.

### Ainda não tem

Dimensionamento (aço na v0.4, concreto na frente paralela), apostila do cálculo (ADR 0019), vento (v0.5) e assistente de IA (v0.3). A redução de cargas variáveis em pilares e fundações fica para a v0.4. O programa ainda não foi testado em uso real no Windows e no macOS.

## V0.1.0 — Núcleo de cálculo (01/12/2026)

Primeira versão: o núcleo de cálculo, sem interface. Para usar, é preciso programar em C# (.NET 8).

> **Aviso técnico.** Ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto.

### O que tem

- **Modelo único 3D:** barras (pórtico e treliça, Timoshenko, liberações, ligações semirrígidas, trechos rígidos, seção variável, só tração ou só compressão, cabos), cascas planas (quadrilátero MITC4 e triângulo) e sólidos (hexaedro e tetraedros). O plano XZ é um caso particular.
- **Apoios e restrições:** fixos, molas, inclinados, recalques, base elástica (com descolamento), diafragma rígido, igualdade de graus de liberdade e corpo rígido.
- **Cargas:** nodais, na barra (uniforme, trapezoidal, parcial, concentrada, momentos), temperatura, deformação imposta, peso próprio, cargas em casca e em sólido, protensão por cargas equivalentes e cargas móveis.
- **Análises:** linear, P-Delta, flambagem, modal, espectro de resposta, histórico no tempo (linear e não linear), regime harmônico, grandes deslocamentos, rótulas plásticas, fibras, cascas em camadas, ligações não lineares, construção em etapas, fluência e retração.
- **Combinações e envoltórias, cortes de esforços, linhas e superfícies de influência.**
- **Catálogo:** 5.258 perfis brasileiros e internacionais cadastrados só por formato e cotas, com as propriedades calculadas; aços e concretos C20 a C90.
- **Arquivo `.reacao`** (JSON versionado), verificação do modelo e conferência de equilíbrio em todo cálculo.

### Validação

819 testes automáticos e cerca de 300 casos publicados (AFNOR, SAP2000, GRAITEC, McKenzie, Martha, Hibbeler, Farshad, Pfeil, Logan, Cook e Ftool). Lista em `docs/benchmarks.md`; limitações em `docs/limitacoes.md`.

### O que não tem

Interface gráfica, normas (combinações da NBR 8681, NBR 6120, 6123 etc.) e dimensionamento. Ficam para a v0.2 em diante (`docs/roteiro.md`).
