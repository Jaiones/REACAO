# Validação pública do Reação

Gerado por `dotnet run --project tests/Reacao.Benchmarks`. Cada caso compara o valor publicado na fonte com o de cada motor;
a diferença é relativa ao valor de referência e a tolerância é a do arredondamento publicado. Só os números e a citação vêm da fonte.

- Reação: Reação 1.0.0+085aa6702d3d7fd2d8d4a7016ff99e252ef7c31b (.NET 10.0.16)
- OpenSees: OpenSees 3.8.0 (OpenSeesPy 3.8.0.0, Python 3.13.18)
- Data: 2026-12-19 18:10 UTC

## Hibbeler 14.3: Treliça plana de dois membros

Fonte: Hibbeler, Análise das Estruturas, 8ª ed., Exemplo 14.3, p. 414–415.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Ux do nó 2 (m) | Reação | 2.2525E-06 | 2.25E-06 | -0.111% | dentro (tol. 0.2%) |
| Ux do nó 2 (m) | OpenSees | 2.2525E-06 | 2.25E-06 | -0.111% | dentro (tol. 0.2%) |
| Uz do nó 2 (m) | Reação | -9.5015E-06 | -9.5E-06 | 0.0158% | dentro (tol. 0.2%) |
| Uz do nó 2 (m) | OpenSees | -9.5015E-06 | -9.5E-06 | 0.0158% | dentro (tol. 0.2%) |
| Normal da barra 2 (kN) | Reação | 2.5 | 2.5 | 0% | dentro (tol. 0.0001%) |
| Normal da barra 2 (kN) | OpenSees | 2.5 | 2.5 | 0% | dentro (tol. 0.0001%) |
| Reação Fx no nó 1 (kN) | Reação | 1.5 | 1.5 | 0% | dentro (tol. 0.0001%) |
| Reação Fx no nó 1 (kN) | OpenSees | 1.5 | 1.5 | 0% | dentro (tol. 0.0001%) |
| Reação Fz no nó 1 (kN) | Reação | 2 | 2 | 0% | dentro (tol. 0.0001%) |
| Reação Fz no nó 1 (kN) | OpenSees | 2 | 2 | 0% | dentro (tol. 0.0001%) |

## Hibbeler 15.1: Viga com balanço

Fonte: Hibbeler, Análise das Estruturas, 8ª ed., Exemplo 15.1, p. 435–436.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Flecha na ponta (m) | Reação | -0.0013335 | -0.00133333 | 0.0125% | dentro (tol. 0.03%) |
| Flecha na ponta (m) | OpenSees | -0.0013335 | -0.00133333 | 0.0125% | dentro (tol. 0.03%) |
| Rotação na ponta (rad) | Reação | -0.0008335 | -0.000833333 | 0.02% | dentro (tol. 0.03%) |
| Rotação na ponta (rad) | OpenSees | -0.0008335 | -0.000833333 | 0.02% | dentro (tol. 0.03%) |
| Rotação no apoio do meio (rad) | Reação | -0.0003335 | -0.000333333 | 0.05% | dentro (tol. 0.06%) |
| Rotação no apoio do meio (rad) | OpenSees | -0.0003335 | -0.000333333 | 0.05% | dentro (tol. 0.06%) |
| Reação no apoio do meio (kN) | Reação | 10 | 10 | 0% | dentro (tol. 0.0001%) |
| Reação no apoio do meio (kN) | OpenSees | 10 | 10 | 0% | dentro (tol. 0.0001%) |

## Hibbeler 15.4: Viga contínua engastada

Fonte: Hibbeler, Análise das Estruturas, 8ª ed., Exemplo 15.4, p. 440–441.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Rotação em B (rad) | Reação | 0.0008333 | 0.000833333 | 0.004% | dentro (tol. 0.02%) |
| Rotação em B (rad) | OpenSees | 0.0008333 | 0.000833333 | 0.004% | dentro (tol. 0.02%) |
| Rotação em C (rad) | Reação | -0.0002778 | -0.000277778 | 0.008% | dentro (tol. 0.02%) |
| Rotação em C (rad) | OpenSees | -0.0002778 | -0.000277778 | 0.008% | dentro (tol. 0.02%) |
| Momento no engaste A (kN·m) | Reação | 108 | 108 | 0% | dentro (tol. 0.0001%) |
| Momento no engaste A (kN·m) | OpenSees | 108 | 108 | 0% | dentro (tol. 0.0001%) |

## Logan 5.8: Pórtico espacial de três barras (kip e in)

Fonte: Logan, A First Course in the Finite Element Method, 4ª ed., Exemplo 5.8, p. 261–268.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Ux do nó 1 (in) | Reação | 7.098E-05 | 7.09826E-05 | 0.0036% | dentro (tol. 0.1%) |
| Ux do nó 1 (in) | OpenSees | 7.098E-05 | 7.09826E-05 | 0.0036% | dentro (tol. 0.1%) |
| Uy do nó 1 (in) | Reação | -0.014 | -0.0139951 | 0.0348% | dentro (tol. 0.1%) |
| Uy do nó 1 (in) | OpenSees | -0.014 | -0.0139951 | 0.0348% | dentro (tol. 0.1%) |
| Uz do nó 1 (in) | Reação | -0.002352 | -0.00235189 | 0.0047% | dentro (tol. 0.1%) |
| Uz do nó 1 (in) | OpenSees | -0.002352 | -0.00235189 | 0.0047% | dentro (tol. 0.1%) |
| Rx do nó 1 (rad) | Reação | -0.003996 | -0.00399609 | -0.0023% | dentro (tol. 0.1%) |
| Rx do nó 1 (rad) | OpenSees | -0.003996 | -0.00399609 | -0.0023% | dentro (tol. 0.1%) |
| Ry do nó 1 (rad) | Reação | 1.78E-05 | 1.78007E-05 | 0.0039% | dentro (tol. 0.1%) |
| Ry do nó 1 (rad) | OpenSees | 1.78E-05 | 1.78007E-05 | 0.0039% | dentro (tol. 0.1%) |
| Rz do nó 1 (rad) | Reação | -0.0001033 | -0.000103343 | -0.0415% | dentro (tol. 0.1%) |
| Rz do nó 1 (rad) | OpenSees | -0.0001033 | -0.000103343 | -0.0415% | dentro (tol. 0.1%) |
| Mz no início da barra 2 (kip·in) | Reação | 264.957 | 264.957 | -0.0001% | dentro (tol. 0.1%) |
| Mz no início da barra 2 (kip·in) | OpenSees | 264.957 | 264.957 | -0.0001% | dentro (tol. 0.1%) |
| My no início da barra 3 (kip·in) | Reação | 235.532 | 235.532 | 0% | dentro (tol. 0.1%) |
| My no início da barra 3 (kip·in) | OpenSees | 235.532 | 235.532 | 0% | dentro (tol. 0.1%) |

## AFNOR SSLL01: Viga biengastada com cargas variadas (N e m)

Fonte: AFNOR, Guide de validation des progiciels de calcul de structures (1990), SSLL01; valores no manual de verificação do Robot (2025), p. 6.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Flecha no meio (m) | Reação | -0.0490196 | -0.0490196 | 0% | dentro (tol. 0.0001%) |
| Flecha no meio (m) | OpenSees | -0.0490196 | -0.0490196 | 0% | dentro (tol. 0.0001%) |
| Reação horizontal à esquerda (N) | Reação | -24000 | -24000 | 0% | dentro (tol. 0.0001%) |
| Reação horizontal à esquerda (N) | OpenSees | -24000 | -24000 | 0% | dentro (tol. 0.0001%) |

## AFNOR SSLL09: Treliça de duas barras (N e m)

Fonte: AFNOR, Guide de validation des progiciels de calcul de structures (1990), SSLL09; valores no manual de verificação do Robot (2025), p. 15.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Flecha do nó 3 (m) | Reação | -0.003 | -0.003 | 0% | dentro (tol. 0.0001%) |
| Flecha do nó 3 (m) | OpenSees | -0.003 | -0.003 | 0% | dentro (tol. 0.0001%) |
| Normal da barra 1 (N) | Reação | 21000 | 21000 | 0% | dentro (tol. 0.0001%) |
| Normal da barra 1 (N) | OpenSees | 21000 | 21000 | 0% | dentro (tol. 0.0001%) |

## AFNOR SSLL11: Treliça de quatro barras (N e m)

Fonte: AFNOR, Guide de validation des progiciels de calcul de structures (1990), SSLL11; valores no manual de verificação do Robot (2025), p. 17.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Ux do nó 3 (m) | Reação | 0.00026517 | 0.000265165 | -0.0019% | dentro (tol. 0.002%) |
| Ux do nó 3 (m) | OpenSees | 0.00026517 | 0.000265165 | -0.0019% | dentro (tol. 0.002%) |
| Uz do nó 3 (m) | Reação | 8.839E-05 | 8.83883E-05 | -0.0019% | dentro (tol. 0.002%) |
| Uz do nó 3 (m) | OpenSees | 8.839E-05 | 8.83883E-05 | -0.0019% | dentro (tol. 0.002%) |
| Ux do nó 4 (m) | Reação | 0.00347902 | 0.00347903 | 0.0002% | dentro (tol. 0.002%) |
| Ux do nó 4 (m) | OpenSees | 0.00347902 | 0.00347903 | 0.0002% | dentro (tol. 0.002%) |
| Uz do nó 4 (m) | Reação | -0.00560084 | -0.00560035 | 0.0088% | dentro (tol. 0.01%) |
| Uz do nó 4 (m) | OpenSees | -0.00560084 | -0.00560035 | 0.0088% | dentro (tol. 0.01%) |

## AFNOR SSLL14: Pórtico de duas águas rotulado nos pés (N e m)

Fonte: AFNOR, Guide de validation des progiciels de calcul de structures (1990), SSLL14; valores no manual de verificação do Robot (2025), p. 20.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Reação vertical à esquerda (N) | Reação | 31500 | 31500 | 0% | dentro (tol. 0.0001%) |
| Reação vertical à esquerda (N) | OpenSees | 31500 | 31500 | 0% | dentro (tol. 0.0001%) |
| Reação horizontal à esquerda (N) | Reação | 20239.4 | 20239.4 | 0% | dentro (tol. 0.001%) |
| Reação horizontal à esquerda (N) | OpenSees | 20239.4 | 20239.4 | 0% | dentro (tol. 0.001%) |
| Flecha da cumeeira (m) | Reação | -0.03072 | -0.0307175 | 0.0082% | dentro (tol. 0.05%) |
| Flecha da cumeeira (m) | OpenSees | -0.03072 | -0.0307175 | 0.0082% | dentro (tol. 0.05%) |

## SAP2000 1-014: Cinco modos de flexão de um balanço, 10 barras, massa consistente (kip, in e s)

Fonte: Computers and Structures, Analysis Verification Examples (2016), Exemplo 1-014; referência de Clough e Penzien (1975), p. 313.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Período do modo 1 (s) | Reação | 0.038005 | 0.0380008 | -0.0109% | dentro (tol. 0.04%) |
| Período do modo 1 (s) | OpenSees | 0.038005 | 0.0380008 | -0.0109% | dentro (tol. 0.04%) |
| Período do modo 2 (s) | Reação | 0.025337 | 0.0253339 | -0.0122% | dentro (tol. 0.04%) |
| Período do modo 2 (s) | OpenSees | 0.025337 | 0.0253339 | -0.0122% | dentro (tol. 0.04%) |
| Período do modo 3 (s) | Reação | 0.006064 | 0.00606355 | -0.0074% | dentro (tol. 0.04%) |
| Período do modo 3 (s) | OpenSees | 0.006064 | 0.00606355 | -0.0074% | dentro (tol. 0.04%) |
| Período do modo 4 (s) | Reação | 0.004043 | 0.00404237 | -0.0157% | dentro (tol. 0.04%) |
| Período do modo 4 (s) | OpenSees | 0.004043 | 0.00404237 | -0.0157% | dentro (tol. 0.04%) |
| Período do modo 5 (s) | Reação | 0.002165 | 0.00216505 | 0.0024% | dentro (tol. 0.04%) |
| Período do modo 5 (s) | OpenSees | 0.002165 | 0.00216505 | 0.0024% | dentro (tol. 0.04%) |

## SAP2000 1-019: Flambagem de pórtico de bases rotuladas, 4 barras por peça (kip e in)

Fonte: Computers and Structures, Analysis Verification Examples (2016), Exemplo 1-019; referência de Timoshenko e Gere (1961), art. 2.4, p. 62–66.

| Grandeza | Motor | Referência | Obtido | Diferença | Situação |
| --- | --- | ---: | ---: | ---: | --- |
| Carga crítica (kip) | Reação | 280.185 | 280.188 | 0.001% | dentro (tol. 0.01%) |
| Carga crítica (kip) | OpenSees | 280.185 | 280.188 | 0.0011% | dentro (tol. 0.01%) |

Todas as grandezas do Reação ficaram dentro da tolerância.
