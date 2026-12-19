# ADR 0132 — Tipos de laje: modelo, análise, gravação e dimensionamento

- **Situação:** proposta (aguarda a revisão do João)
- **Data:** 2026-12-19
- **Frente:** Concreto (faixa 0130–0149), com as frentes Formato, Motor, Catálogo, Normas e Interface

## Contexto

Hoje a laje do Reação é uma `Plate`: um contorno plano com aberturas, espessura, material e tamanho de malha. O cálculo a trata como casca maciça. O `ShellElement` já aceita uma espessura de flexão diferente da de membrana (rigidez equivalente) e fatores de rigidez, mas só isotrópicos. Há também o `LoadPanel`, que distribui carga em uma ou duas direções sem ter rigidez. Em 19/12/2026 o João pediu os tipos de laje que o Eberick (AltoQi) e o CYPECAD oferecem, e liberou a pesquisa na internet.

Levantamento nas páginas públicas dos dois programas (recursos do Eberick e manual de cálculo e catálogo do CYPECAD):

| Tipo | Eberick | CYPECAD | Como os dois analisam |
|---|---|---|---|
| Maciça | sim | sim | grelha 3D (Eberick); malha de barras de até 25 cm com cortante e torção (CYPECAD) |
| Nervurada com cubeta ou bloco, uni e bidirecional, com capitel e região maciça | sim | "reticular" | grelha pelas nervuras; no CYPECAD a zona aliviada tem metade da inércia da maciça |
| Treliçada 1D e 2D, painel maciço e painel com bloco | sim | vigota in situ | grelha com a posição de cada vigota |
| Vigota pré-moldada convencional (trilho) | sim | vigota armada | barras T na direção das vigotas |
| Vigota protendida | sim, pela tabela vão × sobrecarga do fabricante | sim | barra T; verificação pela tabela |
| Alveolar | sim (guia e relatório próprios) | "placa aligerada" | barras a cada 40 cm (CYPECAD); verificação pela tabela do fabricante |
| Mista com fôrma de aço (steel deck) | não encontrado | sim, fôrma perdida ou colaborante | barras a cada 40 cm |
| Lisa e cogumelo (laje plana sobre pilares) | módulo "Lajes Planas" | sim, com ábacos | casca ou grelha, com punção |
| Protendida com cordoalha (pós-tração) | sim (citada) | sim | — |
| Inclinada | — | planos inclinados | — |

Recursos comuns aos dois: aberturas, regiões maciças, capitéis, editor de grelha, plastificação e redistribuição nas continuidades (Eberick) e momento mínimo de metade do isostático nas vigotas (CYPECAD).

## Decisão

1. **Um tipo de laje por placa.** A `Plate` com `Kind = Slab` ganha um `SlabSystem`: o tipo, a direção principal (para os tipos unidirecionais) e os parâmetros do tipo. Os parâmetros guardam só números e nomes de catálogo, sem tipos de `Reacao.Codes`. Tipos:
   - `Solid`: maciça, como hoje;
   - `Ribbed`: nervurada uni ou bidirecional, com nervura (bw, h, entre-eixo), capa e enchimento (cubeta ou bloco, pelo catálogo);
   - `Lattice`: treliçada 1D ou 2D, com vigota (treliça do catálogo), enchimento e capa;
   - `PrecastJoist`: vigota de concreto armado (trilho) com enchimento e capa;
   - `PrestressedJoist`: vigota protendida, com fabricante e arranjo do catálogo;
   - `HollowCore`: alveolar, com fabricante e painel do catálogo, mais capa opcional;
   - `SteelDeck`: mista, com chapa do catálogo e espessura de concreto, como fôrma perdida ou colaborante;
   - `PostTensioned`: protendida com cordoalha, que fica para a última etapa.
   A laje lisa e a laje cogumelo não são tipos: são lajes `Solid` ou `Ribbed` apoiadas em pilares, com capitel ou ábaco.
2. **Regiões dentro da placa:** região maciça, capitel ou ábaco (espessura maior em torno do pilar) e rebaixo (plano deslocado). As aberturas já existem.
3. **Análise no Motor, decidida pelo tipo ao gerar o modelo de análise.** A `Plate` gravada não muda de forma.
   - `Solid`: casca, como hoje. Regiões maciças e capitéis viram cascas com outra espessura.
   - `Ribbed` bidirecional: casca com a espessura de membrana da área de concreto e a de flexão pela inércia da seção T por metro. É o recurso que o `ShellElement` já tem. As regiões maciças e os capitéis ficam com a espessura cheia.
   - Unidirecionais (`Ribbed` 1D, `Lattice`, `PrecastJoist`, `PrestressedJoist`): grelha de barras T no eixo de cada nervura ou vigota, mais a capa como casca fina para a distribuição transversal. Na treliçada 2D entram também as nervuras transversais. É o que os dois programas fazem e não exige casca ortotrópica.
   - `HollowCore` e `SteelDeck`: barras unidirecionais por painel ou por faixa (o CYPECAD usa 40 cm), biapoiadas por padrão e contínuas por opção. O peso sai do catálogo.
   - Casca ortotrópica fica para depois, se um caso pedir.
4. **Gravação:** um formato novo, a cargo da frente Formato (próximo número livre), com `slabSystem` na placa e as regiões. Uma placa sem `slabSystem` continua maciça, então os arquivos antigos abrem iguais.
5. **Catálogos (frente Catálogo):** treliças e vigotas, blocos de EPS e cerâmicos, cubetas, painéis alveolares e chapas de steel deck, no formato de `docs/catalogos.md`. Vêm com dimensões genéricas e de fabricantes públicos, com a fonte de cada linha, sem copiar tabelas protegidas. As tabelas de capacidade (vão × sobrecarga, momento resistente) de vigota protendida, alveolar e steel deck são dados do fabricante que o usuário cadastra ou importa.
6. **Dimensionamento:**
   - pela NBR 6118:2023 em `Reacao.Codes/Concrete/Slabs` (frente Concreto):
     - maciça: Wood-Armer e mínimas, que já existem;
     - nervurada: limites geométricos de 13.2.4.2, flexão da nervura como seção T, cortante na nervura como laje ou como viga conforme o entre-eixo;
     - espessuras mínimas de 13.2.4.1;
     - punção e capitel, que já existem;
     - flecha com fissuração (17.3.2);
     - redistribuição nas continuidades (14.6.4.3 e 14.7.3);
   - vigota protendida e alveolar pela tabela do fabricante;
   - steel deck pela NBR 8800 (lajes mistas), a cargo da frente Normas.
7. **Ordem:**
   1. Codes do concreto, sem depender de formato;
   2. catálogo;
   3. formato;
   4. Motor;
   5. telas;
   6. pós-tração por último.

## Consequências

- Cada frente trabalha no seu projeto, e o contrato entre elas é o `SlabSystem` do formato novo.
- A grelha das unidirecionais gera muitas barras; os resultados por nervura e por faixa são uma tela nova da Interface B.
- Sem casca ortotrópica, a laje unidirecional depende da grelha. Uma laje grande pode ficar pesada, o que pede uma medição quando o Motor ligar.
- A pós-tração exige perdas, cargas equivalentes e as colunas de armadura ativa da Tabela 19.1. Ela ganha uma ADR própria quando chegar a vez.

## Fontes consultadas

- AltoQi Eberick, páginas de recursos: lajes maciças, nervuradas, pré-moldadas convencionais, com vigotas protendidas, novo modelador de lajes, plastificação e dimensionamento à punção (suporte.altoqi.com.br), acessadas em 19/12/2026.
- CYPE, catálogo "Estructuras" e "CYPECAD – Memoria de cálculo" (downloads2.cype.com), acessados em 19/12/2026.
