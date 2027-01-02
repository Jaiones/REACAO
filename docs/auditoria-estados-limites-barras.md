# Auditoria dos estados-limites das barras

Esta auditoria lista, para cada família de barra, os estados-limites que a norma pede e o que o programa faz com cada um. A situação pode ser:

- **verificado**: existe uma verificação com o código da tabela;
- **pendência**: a nota deixa o resultado em "atende com pendência" (`PendingChecks`);
- **erro**: a barra fica sem verificação, com o motivo;
- **nota**: só informa, sem mudar o veredito;
- **não se aplica**: com o motivo.

A auditoria começou em 26/12/2026, pela frente Normas. As linhas marcadas com **(corrigido)** deixavam a barra sair "atende" sem verificar o estado-limite.

Os itens citados são da ABNT NBR 8800:2024, da NBR 14762:2010, da NBR 7190-1:2022 e do Anexo M/N da NBR 8800. Nenhum texto de norma foi copiado.

## Perfil I laminado e soldado (galpão e prédio)

| Estado-limite | Item | Situação |
|---|---|---|
| Tração: escoamento da seção bruta | 5.2.2-a | verificado (`nbr8800.tracao`) |
| Tração: ruptura da seção líquida efetiva | 5.2.2-b, 5.2.4, 5.2.5 | verificado com os furos da ligação do modelo ou do critério; sem eles, pendência `TRACAO_SEM_FUROS`, só nota abaixo de 5% do escoamento da seção bruta |
| Esbeltez da barra tracionada | 5.2.8 | verificado (`nbr8800.esbeltez`); em viga com tração desprezível, nota (decisão de 22/12) |
| Compressão: flambagem por flexão, torção e flexo-torção | 5.3.2, 5.3.3 | verificado (`nbr8800.compressao`, N_e nos três modos) |
| Compressão: flambagem local (Q) | 5.3.4, Anexo F | verificado (A_ef) |
| Esbeltez da barra comprimida | 5.3.7 | verificado (200, decisão de 26/12) |
| Flexão: FLT, FLM, FLA (alma não esbelta) | 5.4.2, Anexo D | verificado (`nbr8800.flexao.*`), C_b pelo diagrama |
| Flexão: viga de alma esbelta | Anexo E | verificado no I soldado; U de alma esbelta dá erro |
| Flexão no eixo de menor inércia | Anexo D, Tabela D.1 | verificado |
| Força cortante na alma (V_z) e nas mesas (V_y) | 5.4.3 | verificado (`nbr8800.cortante.*`), sem o campo de tração (a favor da segurança) |
| Interação força axial e momentos | 5.5.1.2 | verificado (`nbr8800.interacao`) |
| Torção: tubo | 5.5.2.1, 5.5.2.2 | verificado |
| Torção: I duplamente simétrico | 5.5.2.3 | verificado (Saint-Venant e empenamento por limite superior) |
| Torção: U, I monossimétrico e compostas | 5.5.2.3 | pendência `TORCAO_SAINT_VENANT` **(corrigido)**: antes era nota com "contra a segurança" no texto e a barra saía "atende" |
| Torção: T, cantoneira, chapa | 5.5.2.3 | verificado por Saint-Venant; o empenamento é desprezível (nota `TORCAO_SEM_EMPENAMENTO`) |
| Forças localizadas: escoamento e enrugamento da alma, flambagem lateral e por compressão da alma, flexão local da mesa | 5.7 | verificado no I de mesas paralelas em pé, nos nós das pontas e sob carga concentrada no vão (#913, #1313). Nos outros casos (I monossimétrico, I de abas inclinadas, U laminado, I deitado ou composto) e na carga no vão não coberta, pendência `FORCAS_LOCALIZADAS_NAO_VERIFICADAS` **(corrigido)**: antes era nota |
| Enrijecedores transversais | 5.7.9 | verificado quando o enrijecedor é necessário (pendência `ENRIJECEDOR_NECESSARIO`) |
| Estabilidade global e efeitos de 2ª ordem | 4.9.7 | análise do Motor; análise linear em estrutura deslocável dá a pendência `ESFORCOS_SEM_2A_ORDEM` |
| Flecha | Anexo B | verificado com limite no critério; sem limite, nota (decisão de produto, não muda o veredito) |
| Vibração de piso | Anexo I | verificado com as chaves `vibration.*`; sem elas, nota em viga I |
| Fadiga | Anexo H (impresso K) | verificado com as chaves `fatigue.*`; caminho de ponte sem as chaves dá pendência |
| Furo na alma | Anexo F | verificado na viga I ou H em pé e na viga mista (`FURO.nbr8800`, `FURO.nbr8800.flt`, `FURO.nbr8800.construcao`); fora dos limites, pendência `FURO_NA_ALMA_NAO_VERIFICADO` |
| Seção variável (mísula) | Anexo G | erro `SECAO_VARIAVEL` (a barra não sai "atende") |

## Tubo (circular e retangular)

| Estado-limite | Item | Situação |
|---|---|---|
| Tração, compressão, esbeltez, flexão, cortante, interação | 5.2 a 5.5.1 | verificado |
| Flambagem local da parede | Anexo F, Anexo D | verificado |
| Torção | 5.5.2.1, 5.5.2.2 | verificado |
| Forças localizadas na parede | — | não se aplica à barra: é verificação do nó soldado (frente Ligações, ADR 0160) |

## Formado a frio (NBR 14762)

| Estado-limite | Item | Situação |
|---|---|---|
| Tração: escoamento da seção bruta | 9.6.2 | verificado |
| Tração: ruptura da seção líquida | 9.6.2 | verificado com os furos da ligação do modelo (chapa de apoio e transpasse da terça, cartela do contravento: A_n com 0,9 e C_t da chapa equivalente, da cantoneira ou do U soldado) ou com A_n/A_g e C_t do critério (`tension.netRatio`, `tension.ct`); sem eles, pendência `TRACAO_SEM_FUROS` **(corrigido)**: a seção líquida era tomada igual à bruta, sem aviso. Abaixo de 5% da resistência bruta fica só a nota, porque nem com C_t·A_n/A_g = 0,2 a ruptura passa de uns 25% |
| Compressão: global, local (MLE ou largura efetiva) e distorcional | 9.7 | verificado |
| Flexão: FLT, local e distorcional | 9.8.2 | verificado (Anexo F com a telha na mesa) |
| Cortante e momento com cortante | 9.8.3, 9.8.4 | verificado |
| Interação | 9.9 | verificado |
| Enrugamento da alma no apoio de extremidade | Anexo D | verificado com o comprimento de apoio; barra apoiada pela alma: não se aplica (nota) |
| Enrugamento da alma no apoio interno de terça contínua | Anexo D | verificado pela força interna das Tabelas D.2 a D.4 com a reação dos dois lados, quando a barra continua numa barra alinhada da mesma seção **(corrigido)**: antes a ponta com momento usava a fórmula de extremidade com a cortante de um lado só. Ponta com momento sem a vizinha (transpasse, peça): pendência `NBR14762_ENRUGAMENTO_APOIO_INTERNO`. A NBR 14762:2010 não pede a interação com o momento |
| Torção | — | desprezada até 10% da resistência ao cisalhamento (nota); acima disso, erro |
| Esbeltez | 9.6.3, 9.7.4 | verificado |

## Composta de perfis laminados

| Estado-limite | Item | Situação |
|---|---|---|
| Compressão da composta e flambagem local entre ligações | 5.3.6 | verificado (2L em T, estrela, vértices; 2U; 2I; caixão com presilhas) |
| Flexão | 5.4 | verificado; 2L em estrela ou pelos vértices com momento: erro `COMPOSTA_SO_AXIAL` |
| Presilhas e ligações | 5.3.6.3 | pendência `COMPOSTA_PRESILHAS_DIMENSIONAMENTO` |
| Solda intermitente | 5.3.6 | verificado; sem trecho ou perna, pendência `COMPOSTA_SOLDA_SEM_DADOS` **(corrigido)**: antes era nota |
| Fluxo de cisalhamento | — | pendência `COMPOSTA_FLUXO_CISALHAMENTO` |

## Pilar misto (Anexo M)

| Estado-limite | Item | Situação |
|---|---|---|
| Compressão | M.3 | verificado |
| Flexo-compressão | M.5 | verificado |
| Flexão e flexo-tração (seção sem compressão) | 5.5.1.2, só com o aço | verificado pelo perfil de aço, com o concreto desprezado **(corrigido)**: antes a flexão e a interação do aço saíam junto com as de compressão, e a seção tracionada com momento (sucção do vento) ficava sem verificação |
| Cortante | 5.4.3 (perfil de aço) | verificado |
| Introdução de cargas, fase antes do concreto endurecer | M.2, M.1.3 | nota `PILAR_MISTO` (ficam com o usuário) |

## Viga mista (Anexo L)

O código cobre o momento positivo e o negativo, os conectores e a disposição deles, a flambagem lateral com distorção, a fase de construção sem escoramento, a flecha com I_ef e a interação mínima. O cisalhamento longitudinal da laje é verificado com a armadura informada no critério; sem ela, a pendência `VIGA_MISTA_OMISSOES` diz quanto precisa. A fissuração segue como pendência.

## Laje mista (Anexo N)

Estão cobertos:

- a fôrma na fase inicial;
- o momento positivo;
- o m-k;
- o cortante vertical;
- a punção (#1352);
- a flecha das ações variáveis;
- o momento negativo e a fissuração (#1374).

Sem m-k, sem armadura negativa ou sem a força da carga concentrada, o resultado fica pendente.

## Madeira (NBR 7190-1)

O código verifica:

- tração;
- compressão paralela e normal às fibras;
- flexão;
- flexotração e flexocompressão;
- estabilidade e estabilidade lateral;
- cisalhamento;
- esbeltez;
- flecha final com fluência.

A torção está na nota `MADEIRA_TORCAO` e é verificada. Sem comprimento de apoio, a compressão normal fica pendente. A área líquida sem dados da ligação também fica pendente. A vibração do piso de madeira ainda não é verificada (ELS, não muda a segurança).

## Ainda a conferir nesta auditoria

- Madeira, viga mista e laje mista em detalhe (a lista acima resume o que já existia).
- Compostas de madeira e ligações de madeira (formato 40).
