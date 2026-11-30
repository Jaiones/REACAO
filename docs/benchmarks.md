# Benchmarks de validação

Cada teste automático compara o Reação com uma solução conhecida. Livros e normas não ficam no repositório; os testes citam a fonte.

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Viga em balanço com carga na ponta | Gere, cap. 9 | Flecha PL³/3EI, rotação, reação, momento no engaste |
| Viga biapoiada com carga uniforme | Gere, cap. 9 | Reações, M = wL²/8, cortante, rotação no apoio |
| Flecha no meio do vão | Gere, cap. 9 | 5wL⁴/384EI com nó intermediário |
| Viga biengastada com carga uniforme | Martha, cap. 4.4.3 | Momentos wL²/12 e wL²/24 |
| Viga engastada e apoiada | Gere, cap. 10 | Reação 3wL/8, momento wL²/8, máximo 9wL²/128 |
| Carga concentrada em viga biengastada | Martha, cap. 4.4.3 | Momentos Pab²/L² e Pa²b/L² |
| Treliça de dois membros | Hibbeler, 8ª ed., Exemplo 14.3, p. 414–415 | Deslocamentos, esforços nas barras, reações |
| Viga Gerber (rótula interna) | Estática | Momento nulo na rótula, reações |
| Barra axial com mola | Solução fechada | u = P/(EA/L + k) |
| Pórtico com carga lateral | Equilíbrio | Soma das cortantes, antissimetria |
| Peso próprio e carga projetada | Estática | Resultantes e reações |
| Mecanismo e nós coincidentes | Verificação do modelo | Erros detectados antes ou durante o cálculo |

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

## Próximos benchmarks

- Hibbeler, cap. 15 (vigas) e cap. 16 (pórtico plano) pelo método da rigidez.
- Martha, cap. 6 (exemplos de viga contínua e pórticos simples).
- Silva Castillo (2017), 10 problemas comparados com o Ftool.
