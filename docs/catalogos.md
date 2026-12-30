# Catálogos de perfis

O Reação guarda de cada perfil só a **designação, o formato e as cotas**. Todas as propriedades são calculadas a partir disso (ver ADR 0013). Os arquivos ficam em `src/Reacao.Catalogs/Data` e são embutidos na biblioteca.

## Catálogos embutidos

| Arquivo | Conteúdo | Perfis |
| --- | --- | --- |
| `gerdau-w-hp.json` | Gerdau: perfis laminados W e HP | 107 |
| `arcelormittal-perfis.json` | ArcelorMittal: cantoneiras de abas iguais (polegadas e métrica), perfis U e I padrão americano | 116 |
| `arcelormittal-barras.json` | ArcelorMittal: barras laminadas redondas e chatas | 163 |
| `arcelormittal-tubos-dobrados.json` | ArcelorMittal Contagem: tubos redondos, quadrados e retangulares; U e U enrijecido formados a frio | 578 |
| `arcelormittal-tubos-helicoidais.json` | ArcelorMittal Projects: tubos com solda helicoidal de 660 a 2845 mm | 121 |
| `isoeste.json` | Isoeste: U, U enrijecido e cantoneiras formados a frio | 317 |
| `meincol.json` | voestalpine Meincol: terças Z e C (Metsec) e tubos redondos, quadrados e retangulares e oblongos | 1360 |
| `aco-cearense.json` | Grupo Aço Cearense (Sinobras): U e U enrijecido formados a frio, cantoneiras, barras, tubos e metalons | 388 |
| `gerdau-barras-perfis.json` | Gerdau, lâmina Perfil T: T laminado de abas iguais | 11 |
| `abnt-nbr-7590.json` | ABNT NBR 7590:2012: trilhos Vignole TR37, TR45, TR50, TR57 e TR68 | 5 |
| `cype-complemento.json` | Séries brasileiras da biblioteca de perfis do CYPE 3D: só os perfis que os outros catálogos não trazem | 70 |
| `europa-en.json` | Laminados europeus e britânicos (EN 10365, EN 10056-1, EN 10058, EN 10059), origem "Europa" | 981 |
| `abnt-nbr-6355.json` | ABNT NBR 6355:2012: séries comerciais de formados a frio (L, U, Ue, Z90, Z45, cartola e zincados) | 470 |
| `abnt-nbr-15980.json` | ABNT NBR 15980:2011: perfis laminados U e I de mesas inclinadas | 22 |
| `abnt-nbr-5884.json` | ABNT NBR 5884:2013: perfis I soldados CS, CVS, VS e VSM | 508 |
| `abnt-nbr-15279.json` | ABNT NBR 15279 (cancelada): perfis eletrossoldados CE, CVE e VE | 41 |
| `comiaco.json` | Comiaço: Z simples formado a frio (h e b da tabela do fabricante, lida como Z simples conforme o desenho; ri = t adotado) | 24 |
| `aluminio-aa.json` | Alumínio da Aluminum Association: cantoneiras, I e U de mesas paralelas, tubos retangulares e redondos; origem "EUA", designação com "Al" | 530 |
| `aisc-cantoneiras.json` | Cantoneiras laminadas de abas desiguais da série americana (AISC, ASTM A6/A6M), origem "EUA" | 76 |

## Formato do arquivo

```json
{
  "catalogo": "Nome do catálogo",
  "fabricante": "Fabricante",
  "fonte": "Documento e revisão de onde as cotas saíram",
  "unidade": "mm",
  "familias": [
    {
      "familia": "W",
      "descricao": "Perfil laminado I ou H de mesas paralelas",
      "formato": "I",
      "fabricacao": "laminado",
      "norma": "ABNT NBR 15980",
      "cotas": ["d", "bf", "tw", "tf", "r"],
      "observacao": "Texto livre sobre as cotas",
      "perfis": [
        ["W 310 x 38,7", 310, 165, 5.8, 9.7, 10, "W 12 x 26"]
      ]
    }
  ]
}
```

Cada linha de `perfis` traz a designação, as cotas em milímetros na ordem de `cotas` e, se quiser, uma designação alternativa no fim (em geral em polegadas).

## Formatos e cotas

| `formato` | Seção | Cotas |
| --- | --- | --- |
| `I` | I ou H de mesas paralelas | `d`, `bf`, `tw`, `tf` e, opcional, `r` (raio alma-mesa) |
| `I-monossimetrico` | I soldado monossimétrico | `d`, `bf`, `tw`, `tfs`, `tfi` (mesas de mesma largura) ou `d`, `bfs`, `bfi`, `tw`, `tfs`, `tfi` (s = mesa superior, i = inferior) |
| `T` | T laminado de cantos vivos | `d` (altura total), `bf`, `tw`, `tf` |
| `trilho` | Trilho Vignole | `h`, `b` (patim), `c` (boleto), `tw`, `hc` e `hp` (alturas do boleto e do patim no eixo), `i` (inclinação das superfícies de ajuste); opcionais `rc`, `rp`, `rb`, `ra`, `ya`, `rt`, `ib` (inclinação das laterais do boleto), `rt2` e `bt` (raio secundário do coroamento e largura da faixa central) |
| `I-inclinado` | I de mesas inclinadas (padrão americano) | `d`, `bf`, `tw`, `tf` (espessura média da mesa); opcionais `r1`, `r2` |
| `U-inclinado` | U de mesas inclinadas (padrão americano) | `d`, `bf`, `tw`, `tf` (espessura média da mesa); opcionais `r1`, `r2` |
| `L` | Cantoneira laminada | `b`, `t` (abas iguais) ou `a`, `b`, `t`; opcionais `r1` (raio interno) e `r2` (raio das pontas) |
| `redondo` | Barra redonda | `d` |
| `chata` | Barra chata | `b` (largura), `t` |
| `tubo-circular` | Tubo circular | `d`, `t` |
| `tubo-retangular` | Tubo quadrado ou retangular | `b`, `h`, `t`, `r` (raio externo dos cantos) |
| `U-dobrado` | U simples formado a frio | `bw`, `bf`, `t`, `ri` (raio interno de dobra) |
| `UE-dobrado` | U enrijecido formado a frio | `bw`, `bf`, `D`, `t`, `ri` |
| `L-dobrado` | Cantoneira formada a frio | `a`, `b`, `t`, `ri` |
| `ZE-dobrado` | Z enrijecido formado a frio | `bw`, `bf`, `D`, `t`, `ri`; ou, com abas e enrijecedores desiguais, `bw`, `bfs`, `bfi`, `Ds`, `Di`, `t`, `ri`. A chave `anguloEnrijecedor` da família dá o ângulo (90 ou 45) |
| `Z-dobrado` | Z simples formado a frio | `bw`, `bf`, `t`, `ri` (abas iguais) ou `bw`, `bfs`, `bfi`, `t`, `ri` |
| `LE-dobrado` | Cantoneira enrijecida formada a frio | `a`, `b`, `D` (enrijecedor na ponta de cada aba), `t`, `ri` |
| `cartola-inclinada` | Cartola (ômega) de almas inclinadas | `h`, `bt` (mesa superior), `bb` (largura na base), `bf` (aba), `t`, `ri`; opcional `D` (enrijecedor na ponta das abas) |
| `cartola` | Cartola formada a frio | `bw`, `bf`, `D`, `t`, `ri` |
| `concreto-retangular` | Seção retangular de concreto | `b`, `h` |
| `concreto-circular` | Seção circular de concreto | `d` |
| `concreto-T` | Viga T de concreto | `bw` (alma), `h` (altura total), `bf` (largura da mesa), `hf` (espessura da mesa) |
| `concreto-L` | Viga L de concreto (mesa só à direita da alma) | `bw`, `h`, `bf` (largura da mesa, com a alma), `hf` |
| `concreto-U` | Pilar em U de concreto (alma à esquerda, mesas iguais em cima e embaixo) | `bw` (alma), `h` (altura total), `bf` (largura das mesas, com a alma), `hf` |
| `concreto-I` | Seção I de concreto | `bw`, `h`, `bfs`, `hfs` (mesa superior), `bfi`, `hfi` (mesa inferior) |
| `concreto-retangular-vazada` | Caixão de concreto, parede única | `b`, `h`, `t` |
| `concreto-circular-vazada` | Tubo de concreto | `d` (externo), `t` |

Nas famílias de mesas inclinadas, a chave `inclinacao` da família define a inclinação da face interna das mesas (padrão 1:6).

## Contorno da seção

Toda seção do catálogo expõe o contorno real em `Properties.Contour` (`SectionContour`): os laços do polígono de onde
saem as propriedades, com os raios de laminação e de dobra, as mesas inclinadas e os furos. Contorno externo no sentido
anti-horário e furos no horário; coordenadas em metros, nos eixos centroidais da seção (x horizontal, y vertical, X-X o
eixo de maior inércia de um perfil I em pé). Com o perfil em pé (`BendingAxis.X` em `CoreAdapters.ToCoreSection`), x
fica no y local da barra e y no z local. Os arcos vêm discretizados (32 segmentos por quarto de círculo); tubos e barras
redondas, em 128 lados. A área e o centroide do contorno conferem com as propriedades em todos os perfis embutidos
(`SectionContourTests`). Serve para a vista 3D em perfil real (issue #25) e, mais adiante, para verificações que
precisem da forma.

## Cadastrar um perfil

1. Ache a família no arquivo do fabricante (ou crie uma família nova com o `formato` e as `cotas`).
2. Acrescente a linha com a designação e as cotas em milímetros.
3. Se o catálogo impresso traz massa ou área, acrescente o valor no arquivo de conferência em `tests/Reacao.Catalogs.Tests/Data`.
4. Rode `dotnet test`: os testes montam a seção de todos os perfis e comparam com os valores de conferência.

Um catálogo próprio, fora do repositório, pode ser carregado com `ProfileCatalog.Load(stream)`.

## Cotas que os catálogos não informam

- **Formados a frio:** raio interno de dobra igual à espessura, e 1,5 vez a espessura acima de 6,3 mm, conforme a ABNT NBR 6355:2012, Anexo A. As larguras são as nominais da norma, medidas entre os cantos externos das dobras.
- **Tubos quadrados e retangulares:** raio externo dos cantos igual a 2t (adotado; os catálogos não informam).
- **Perfis U e I padrão americano (ArcelorMittal):** o catálogo só traz altura, largura da mesa e espessura da alma. A espessura média da mesa confere com a ABNT NBR 15980:2011 (Tabelas A.2 e A.3) e com a ASTM A6. Única diferença: no U de 8 pol. a NBR dá 9,50 mm e a ASTM 9,91 mm; os dois catálogos usam 9,50, como está na norma brasileira (a massa tabelada corresponde aos 9,91 mm, por isso a calculada fica cerca de 1,8 % abaixo).
- **Raios de laminação de cantoneiras, U e I:** os catálogos de fabricante e a NBR 15980 não informam os raios.
  - **Cantoneiras em polegadas:** `r1` (interno) e `r2` (pontas) são os da série "Cantoneira Gerdau" da biblioteca de perfis do CYPE 3D, por largura de aba e espessura (de 2,5 mm na aba de 1/2" a 16 mm na de 6"). É a melhor referência disponível; a massa calculada fica entre −1,1 % e +2,1 % da impressa nos catálogos.
  - **Cantoneiras métricas e U e I padrão americano:** raios equivalentes, calibrados pela massa tabelada: um `r1` por largura de aba ou por altura, em passos de 0,5 mm, e `r2 = r1/2`, limitado à espessura da aba ou a 0,8 da espessura da ponta da mesa. A massa fecha dentro de 1,2 %.
  - No U de 8 pol. o `r1` (9 mm) foi interpolado entre as alturas vizinhas, porque a massa tabelada não corresponde ao tf de 9,50 mm.
  - A constante de torção J continua pela fórmula de parede fina, sem a contribuição das concordâncias.

## Como a biblioteca é organizada

A biblioteca tem três níveis acima do perfil, como no CYPE (ADR 0014): **fabricação**, **formato** e **série** (fabricante ou norma). Os arquivos de dados continuam um por fonte; a classe `ProfileLibrary` junta todos nessa ordem. Cada família informa a fabricação no campo `fabricacao`: `laminado`, `soldado`, `formado-a-frio`, `madeira`, `aluminio`, `concreto` ou `generico` (sem o campo, vale a usual do formato).

O campo `material` da família (`aco`, `aluminio`, `madeira` ou `concreto`) dá a massa específica da massa linear, independente da fabricação; sem ele, vale o material da fabricação (aço nas de aço). Com `madeira`, o campo `classe` (D20 a D60, NBR 7190-1:2022) usa a densidade da classe; sem classe, 600 kg/m³. Os perfis do usuário usam esses campos para informar o material.

**Aço laminado** (1456 perfis)

| Formato | Séries brasileiras | Séries europeias | Perfis |
| --- | --- | --- | --- |
| I ou H de mesas paralelas | Gerdau (107) | 542 | 649 |
| I de mesas inclinadas | ABNT (10); ArcelorMittal (9) | 21 | 40 |
| U de mesas inclinadas ou paralelas | ABNT (12); ArcelorMittal (10) | 48 | 70 |
| T | Gerdau (11) | — | 11 |
| Trilho | ABNT (5) | — | 5 |
| Cantoneira | Grupo Aço Cearense (Sinobras) (14); ArcelorMittal (97); Biblioteca CYPE 3D (1) | 31 | 143 |
| Barra redonda | Grupo Aço Cearense (Sinobras) (6); ArcelorMittal (56); Biblioteca CYPE 3D (7) | — | 69 |
| Barra chata ou quadrada | Grupo Aço Cearense (Sinobras) (23); ArcelorMittal (107) | 339 | 469 |

**Aço soldado** (670 perfis)

| Formato | Séries brasileiras | Séries europeias | Perfis |
| --- | --- | --- | --- |
| I ou H de mesas paralelas | ABNT (494) | — | 494 |
| I monossimétrico | ABNT (55) | — | 55 |
| Tubo circular | ArcelorMittal (121) | — | 121 |

**Aço formado a frio** (3132 perfis)

| Formato | Séries brasileiras | Séries europeias | Perfis |
| --- | --- | --- | --- |
| Tubo circular | Grupo Aço Cearense (Sinobras) (135); ArcelorMittal (231); voestalpine Meincol (479) | — | 845 |
| Tubo quadrado, retangular ou oblongo | Grupo Aço Cearense (Sinobras) (138); ArcelorMittal (247); Biblioteca CYPE 3D (7); voestalpine Meincol (741) | — | 1133 |
| U simples | ABNT (126); Grupo Aço Cearense (Sinobras) (37); ArcelorMittal (48); Biblioteca CYPE 3D (23); Isoeste Metálica (160) | — | 394 |
| U enrijecido | ABNT (130); Grupo Aço Cearense (Sinobras) (35); ArcelorMittal (52); Biblioteca CYPE 3D (25); Isoeste Metálica (124); voestalpine Meincol (70) | — | 436 |
| Cantoneira dobrada | ABNT (65); Isoeste Metálica (33) | — | 98 |
| Z enrijecido | ABNT (108); Biblioteca CYPE 3D (7); voestalpine Meincol (70) | — | 185 |
| Cartola | ABNT (41) | — | 41 |

**Concreto:** os cinco formatos (retangular, circular, T, L e I) são paramétricos: aparecem na biblioteca sem série e se montam pelas cotas (ver "Seções de concreto paramétricas").

**Madeira e genérico:** ainda sem séries. **Alumínio:** séries da Aluminum Association em `aluminio-aa.json` (ver abaixo).

**Formatos que ainda faltam:**

- Laminado: cantoneira de abas desiguais em série brasileira; trilhos TR25 e TR32 (não constam da NBR 7590:2012).
- Soldado: caixão, T soldado, chapa. As séries PS e PSM (perfis da NBR 5884 fora das tabelas) entram como seções paramétricas: `PS 400 x 200 x 8 x 12,5` e `PSM 400 x 200 x 12,5 x 150 x 9,5 x 8`, cotas em milímetros.
- Formado a frio: perfis de steel frame (guia e montante).

**Z simples:** série Comiaço em `comiaco.json` (19/12/2026). A tabela do fabricante traz uma coluna `a` de 15 mm e pesos que só fecham com enrijecedores; por decisão do João vale o desenho do Z simples, com `h` e `b` da tabela, e a coluna `a` e os pesos ficam de fora.

**Formatos prontos, ainda sem série:** cantoneira enrijecida (`LE-dobrado`) e cartola de almas inclinadas (`cartola-inclinada`) já são calculados pelo motor; falta só cadastrar as cotas quando houver catálogo (busca na internet em 30/11/2026 não achou tabela de fabricante brasileiro). A cantoneira dobrada de abas desiguais usa o `L-dobrado` (cotas `a` e `b`) e a chapa usa o formato `chata`. `ProfileLibrary.MissingShapes` lista esses formatos.

A lista acima inclui os formatos que a biblioteca de perfis do CYPE 3D traz e o Reação ainda não tem (conferência de 30/11/2026: 50 séries do CYPE comparadas por cotas; onde a série é a mesma, as cotas coincidem).

## Seções compostas

`CompositeSection(perfil, disposição, ligação, dados, segundo perfil)` monta a seção composta (documento "Perfis compostos e disposições" do consolidador, com as disposições do CYPE 3D, do mCalc e do AISC). `CompositeSection.OptionsFor(formato)` lista as disposições válidas para o formato, com as ligações aceitas, os dados adicionais e se aceita ou pede um segundo perfil; a primeira é sempre a simples.

| Formato | Disposições |
| --- | --- |
| I e H (mesas paralelas, inclinadas e monossimétrico) | duplo em caixão, duplo em cruz, chapas laterais, chapas nas mesas, meio perfil, U na mesa superior (viga de rolamento), mísula, alveolar castelada, alveolar celular, laje de concreto (seção homogeneizada) |
| U laminado, U e Ue formados a frio | duplo em caixão (soldada, presilhas, chapas contínuas, genérica), duplo em I |
| Cantoneira laminada | dupla em T, em U, em Z (estrela), pelos vértices, em caixa; quádrupla em cruz, em caixão e em I |
| Cantoneira formada a frio | dupla em T, em U, em cruz, pelos vértices, em caixa (a enrijecida: T, U e cruz) |
| T laminado | dupla pelas mesas, dupla pelas almas |
| Tubo retangular e circular | duplo e quádruplo |
| Madeira retangular | dupla e tripla com espaçadores (ou coladas), T, I e caixão (mesas pelo segundo perfil) |

- **Peças diferentes:** nas duplas, a segunda peça pode ser outro perfil do mesmo formato. O caixão fechado pede a mesma altura.
- **Dados adicionais em milímetros**, como as cotas: separação (e vertical nas quádruplas), chapas, altura do meio perfil, altura da mísula no ponto, furo e altura final das alveolares, laje (largura efetiva, espessura, nervuras e razão modular n = Es/Ec), presilhas e troca de abas.
- **Propriedades pelo contorno montado:** área, centroide, Ix, Iy, Ixy e eixos principais, raios de giração, módulos elásticos e plásticos. Nas alveolares, `Properties` é a seção no centro do furo e `Gross` a seção cheia no montante de alma.
- **Torção pela ligação:** peças soldadas, coladas, com chapas contínuas ou com conectores trabalham juntas como uma seção de parede fina pela linha média (`ThinWalledGraph`): células fechadas pela fórmula de Bredt de várias células, centro de cisalhamento pelo fluxo de cisalhamento, Cw pela área setorial (Cw = 0 nas fechadas). Paredes soldadas face a face viram uma parede com a soma das espessuras. Com presilhas, união genérica ou espaçadores, J e Cw somam as peças e o centro de cisalhamento é a média das peças ponderada pelas inércias.
- **Peça isolada:** `Piece` devolve as propriedades do perfil-base, para a esbeltez entre presilhas.
- **Madeira:** seções paramétricas `Mad 6x16` (b × h, em cm) e `Mad Ø20`, com 600 kg/m³ na massa linear; chaves `madeira-retangular` e `madeira-circular` no JSON.

## Seções de concreto paramétricas

Retangular, circular, T, L, U, I, retangular vazada e circular vazada (ADR 0060), montadas pelas cotas sem série de catálogo: `ConcreteSections.Create(formato, cotas em mm)` ou `LibraryShape.Parametric.Create`, com a lista de cotas e a descrição de cada uma em `Parametric.Dimensions`.

- **Seção bruta de cantos vivos:** área, centroide, inércias, produto de inércia (viga L), módulos elásticos e plásticos e contorno, pelas mesmas fórmulas dos perfis. A torção de T, L e I sai da função de tensão de Prandtl no contorno real (`SaintVenantTorsion`, diferenças finitas com extrapolação de Richardson), que conta as quinas reentrantes; a soma de retângulos fica como estimativa (`TorsionByRectangles`). Não há armadura, homogeneização nem estádios (etapa C1 da frente de concreto).
- **Massa linear:** concreto armado, 2.500 kg/m³ (ABNT NBR 6118:2023, item 8.2.2).
- **Designação em centímetros, gerada pelas cotas:** `Ret 20x50` (b × h), `Cir Ø40` (d), `T 20x60 mesa 80x12` (bw × h, mesa bf × hf), `L 20x60 mesa 50x12`, `U 20x220 mesa 220x20`, `I 20x100 mesas 60x15 40x20` (bw × h, mesa superior, mesa inferior), `Ret 60x120 vazada 15` (b × h, parede t) e `Cir Ø80 vazada 15` (d, parede t). `ProfileCatalogs.FindAll` reconhece essas designações, e é assim que o documento guarda a seção.
- **Vazadas:** parede de espessura única e cantos vivos. A torção do caixão é a de Bredt pela linha média da parede (aproximada para parede grossa); a do tubo é exata.
- **Armadura:** `ReinforcingSteels` traz CA-25, CA-50 e CA-60 (NBR 7480) com fyk, Es = 210 GPa (NBR 6118:2023, item 8.3.5) e os diâmetros nominais: no CA-60 só o de 5 mm, que não existe em CA-50; `ReinforcingSteel.MassPerMeter` dá a massa nominal pela área e 7850 kg/m³.
- **Orientação:** a viga L tem a mesa à direita da alma; T e L com a mesa embaixo (T invertido) se obtêm pelo giro da barra.
- **Em arquivo:** os formatos também valem num catálogo JSON (`concreto-retangular` etc.), com fabricação `concreto` por padrão. Serve para séries de vigas e pilares pré-moldados.

## Trilhos da NBR 7590

Os cinco trilhos TR do Anexo A da ABNT NBR 7590:2012 (Figuras A.1 a A.4 e A.7), com a geometria da norma: alturas do boleto e do patim medidas no eixo, superfícies de ajuste da tala inclinadas (1:4; 13° no TR37), concordâncias da alma, raio das faces da alma, raio de coroamento do boleto, inclinação lateral do boleto (1:16 no TR50, 1:40 no TR57 e TR68) e raio secundário do coroamento (TR57 e TR68). Ficaram de fora o raio secundário da alma e os raios de 1,59 mm.

Contra as tabelas da norma: o TR37 fecha em 0,4 % (área, inércia e módulos); nos demais a área fica dentro de 1,3 %, a inércia dentro de 1,7 %, os módulos dentro de 2,5 % e o eixo neutro dentro de 1 mm. A constante de torção sai da seção real (função de Prandtl), cerca de 40 % acima da antiga soma de três retângulos. TR25 e TR32 não constam dessa edição da norma.

## Perfil T e tubos oblongos

- **T laminado (Gerdau):** 11 bitolas da lâmina "Perfil T Gerdau", com mesa igual à altura e espessura única. Área, inércias e centroide conferem com a tabela da lâmina.
- **Tubo oblongo:** entra no formato `tubo-retangular` com o raio dos cantos igual à metade do lado menor (lados planos e extremos em semicírculo). Cadastrados 57 da Meincol e 7 do Grupo Aço Cearense; a massa fecha dentro de 3,1 %.

## Séries europeias (origem "Europa")

O catálogo `europa-en.json` traz o campo `"origem": "Europa"`, e a biblioteca marca essas séries para a interface separar ou filtrar (`ProfileCatalog.Origin`, `LibrarySeries.Origin`). Catálogo sem o campo é brasileiro.

- **Séries:** IPE (e variantes A, AA, O, V, 750), HEAA, HEA, HEB, HEC, HEM, HE, HD, HL, HP, UB, UC, UBP, IPN, UPN, UPE, PFC, cantoneiras de abas desiguais e barras chatas e quadradas. As cotas foram transcritas da biblioteca de perfis do CYPE 3D, que cita as normas EN.
- **Conferência:** 642 perfis conferidos contra a área e as inércias tabeladas: área dentro de 0,7 %, Ix dentro de 0,5 % e Iy dentro de 0,9 %. Nos perfis de mesas paralelas J e Cw também fecham (amostra no teste).
- **Onde tf é medido:** no IPN a norma mede tf a um quarto da largura da mesa e no UPN até 300 mm, no meio da largura da mesa. O campo `tfMedidoEm` da família (`quarto-da-mesa`, `meio-da-mesa` ou `meio-do-balanco`) informa isso, e o Reação converte para a espessura no meio do balanço.
- **Correções sobre a biblioteca de origem:** raio de 15 perfis (HL 1100 A, B e M: 20 mm; UB 610: 12,7 mm; UB 686 x 254: 15,2 mm), refeito pela área tabelada; PFC 180 x 90 x 26 com tf = 12,5 mm (lá 12), que fecha área e inércias.
- **Fora:** séries J e HLZ, cujas cotas não fecham com as propriedades tabeladas; perfil T (ainda sem formato).

## Cantoneiras de abas desiguais americanas (origem "EUA")

Decisão do João em 19/12/2026 (4.6a): nenhum fabricante brasileiro publica cantoneira laminada de abas desiguais, e a NBR 15980 só padroniza abas iguais; além da europeia, entra a série americana.

- **Fonte:** AISC Shapes Database v16.0 (Steel Construction Manual, 16ª ed., Tabela 1-7), lida da base do pacote efficalc 1.2.7 (licença MIT). Só as cotas: abas, espessura e o raio da raiz r1 = kdes − t. A AISC não publica o raio das pontas: r2 = r1/2 (até t), como nas cantoneiras laminadas dos outros catálogos.
- **Conferência:** as 76 cantoneiras contra a base AISC inteira (teste `Serie_inteira_contra_a_base_AISC`): A até 1,5 %, Ix e Iy até 3 % e Iz até 3,7 %. Com r2 = 0 a inércia mínima ficava até 8,8 % acima da tabela, contra a segurança na flambagem; r2 = r1/2 foi o raio que equilibrou os quatro valores (22/12/2026).
- **Designação:** a da AISC em polegadas, `L 8 x 6 x 1`, `L 6 x 4 x 1/2`.

## Alumínio da Aluminum Association (origem "EUA")

Decisão do João em 19/12/2026 (4.6d): sem tabela de fabricante brasileiro, entram as séries da Aluminum Association.

Ligas (`AluminumAlloys`, 22/12/2026): 6061-T6, 6063-T5, 6063-T6, 6005-T5, 6351-T5, 6351-T6 e 6082-T6, com f_y e f_u mínimos da Aluminum Association (Aluminum Standards and Data, Tabela 11.1, perfis extrudados) e E = 70 000 MPa, G = 27 000 MPa, α = 23·10⁻⁶/°C e ρ = 2700 kg/m³ (EN 1999-1-1:2007, 3.2.5).

- **Fonte:** tabelas de perfis do Aluminum Design Manual (Parte VI), lidas da base do pacote efficalc 1.2.7 (licença MIT). Só as cotas; cantoneiras com r1 e r2 da tabela (r2 limitado a t em duas bitolas finas), I com o raio da raiz, U de mesas paralelas como `U-inclinado` com inclinação zero, tubos retangulares de cantos vivos.
- **Fora:** perfis I e U das séries American Standard, Wide Flange e Army-Navy (mesas inclinadas com cotas que a base não traz completas).
- **Massa:** 2700 kg/m³ pela fabricação da família (`CatalogProfile.Density`).
- **Conferência:** os 530 perfis contra a tabela: área dentro de 1 % e inércias dentro de 3,5 % (os tubos pequenos têm inércias arredondadas a dois algarismos).

## Complemento com a biblioteca do CYPE 3D

Conferência de 30/11/2026: 50 séries da biblioteca do CYPE comparadas por cotas com os catálogos do Reação; onde a série é a mesma, as cotas coincidem. O catálogo `cype-complemento.json` guarda só os 70 perfis de séries brasileiras que os outros catálogos não trazem (U simples de padrão e de encaixe, U enrijecido, Z enrijecido, tubos retangulares, uma cantoneira e barras redondas). Séries de outros países que a biblioteca traz (CINTAC, IAS, AHMSA, ASTM A500) ficaram de fora.

## Tubos da voestalpine Meincol

Do Catálogo de Tubos (abril de 2023) entraram 1.163 tubos redondos, quadrados e retangulares. A tabela dá a massa por barra de 6 m em colunas de espessura; cada massa foi associada à espessura pela fórmula do tubo redondo (nos quadrados e retangulares, o tubo redondo de origem), com erro médio abaixo de 0,1 %. Ficaram de fora 34 valores que não fecham com nenhuma espessura da tabela e as bitolas oblongas (30x16, 48x20, 58x29 e 77x40).

## Catálogo do Grupo Aço Cearense

Do Catálogo de Produtos 2026 entraram as tabelas de perfil U simples e enrijecido, cantoneira, barras chata, redonda e quadrada, tubos industrial e patente e metalons quadrado e retangular. Ficaram de fora vergalhões, telas, treliças, bobinas, telhas, caixilho e tubo oblongo. O catálogo não informa raios: valem `ri = t` nos formados a frio e `r = 2t` nos metalons, como nos outros catálogos. A massa calculada fecha com a impressa em 367 das 381 linhas (dentro de 1 % em barras, cantoneiras e tubos redondos; até 5 % nos U; até 15 % abaixo nos metalons, cuja massa é a nominal da tira). Linhas com massa impressa incoerente (cotas mantidas, conferência pulada): 11 metalons quadrados de 30, 40 e 80 mm, com massas embaralhadas entre as linhas; tubos patente Ø 60,30 x 2,65 e Ø 114,30 x 2,00; barra chata 50,80 x 6,35. A barra redonda de 1/2" não foi cadastrada, porque o diâmetro impresso (11,50 mm) e a massa não fecham entre si.

## Séries CS, CVS e VS da NBR 5884

As 453 linhas das Tabelas B.1 a B.3 estão cadastradas e todas fecham com a massa da designação (desvio máximo 0,52 kg/m). As cotas foram cruzadas entre três fontes: a edição de 2005 (142 linhas lidas), a edição de 2013 (212 linhas lidas cota a cota, 405 designações localizadas) e o banco de seções da Dlubal (séries CS, CVS e VS | NBR 5884). Nenhuma cota difere entre as duas edições nas linhas lidas. O catálogo de perfis soldados da FAM (2015) confirma cota a cota as 394 linhas que tem em comum (CS 138, CVS 126, VS 130). Diferenças tratadas:

- A designação da linha d = 650, bf = 300, tw = 8, tf = 22,4 é VS 650 x 143, como na edição de 2013 (massa 143,5 kg/m).
- A norma repete algumas designações da série VS em duas composições de chapas (por exemplo 300 x 28). Como a designação é a chave do catálogo, a segunda leva o sufixo A, como no banco da Dlubal.
- Dois erros do banco da Dlubal corrigidos pela massa: VS 450 x 51 com d = 450 (lá 400) e VS 900 x 142 com tf = 16 (lá 6). A chapa de 4,75 mm aparece lá como 4,8.

## Série VSM da NBR 5884

Perfis monossimétricos (Tabela B.4 da edição de 2013): mesas de mesma largura, a inferior mais espessa. As 55 linhas foram lidas da norma e cada uma fechou com a área, a massa, a altura da alma e a posição do centroide impressas; as 25 linhas de 450 a 650 mm coincidem cota a cota com o catálogo de perfis soldados da FAM (2015). Área, centroide, Ix, Iy, Wxs, Wxi e Cw calculados conferem com a tabela. O Zx da tabela fica de 0,6 % a 2 % acima do módulo plástico exato; o Reação usa o exato, conferido por solução fechada.

## Séries CE, CVE e VE da NBR 15279

Perfis eletrossoldados (solda por alta frequência). A norma consta como cancelada no catálogo da ABNT; as séries entraram por decisão do mantenedor, marcadas como tal. As 41 linhas foram conferidas em 20/12/2026 com as Tabelas B.1, B.2 e B.3 do Anexo B da norma: as cotas são as da norma (chapas de 4,75 e 6,35 mm). Antes vinham do banco de seções da Dlubal, que arredonda as chapas para 4,8 e 6,3 mm. A área calculada sem o cordão de solda fecha com a da tabela.

## Conferência geral antes da v1.0 (22/12/2026)

As propriedades de todos os perfis com valor de tabela no repositório foram recalculadas pela geometria e comparadas com a tabela. As fontes são as massas e áreas dos catálogos em `tests/.../Data`, a tabela Gerdau de W e HP, as séries europeias, o alumínio da AA, a amostra da NBR 6355 e, nesta rodada, a base inteira de cantoneiras da AISC v16 do pacote efficalc 1.2.7. Cada desvio fora do padrão da própria família foi separado.

- **Erros de transcrição do Reação:** nenhum. As 76 cantoneiras AISC têm a, b, t e r1 iguais à base, só com as colunas d e b em ordem trocada, como manda a designação.
- **Erros de impressão dos catálogos:** os mesmos já listados nos testes (`CatalogMisprints` e `AcoCearenseMisprints`). Nenhum caso novo.
- **Desvios sistemáticos explicados:**
  - Tubos, U e Ue com massa nominal da tira: ArcelorMittal Contagem, Meincol e metalons.
  - U de 8 pol. com a mesa da NBR 15980.
  - UB 610 e HL 1100, com inércia tabelada calculada com outro raio.
  - Cantoneiras AISC: J sem a concordância (ver limitacoes.md). O raio da ponta passou a ser r2 = r1/2, e com ele Iz ficou até 3,7 % acima da tabela; antes, com r2 = 0, chegava a 8,8 %.
  - Perfis T Gerdau: as dez bitolas com propriedades na lâmina foram conferidas. A área da lâmina conta a concordância, até 2 % acima da de cantos vivos. O Iy do T 7/8 x 1/8" é erro de impressão: o W e o r da própria lâmina dão 0,30 cm⁴, e não 0,33.
- **Sem tabela no repositório:** Comiaço e o complemento do CYPE. As 76 cantoneiras AISC estão no teste com a base inteira.

## Correspondência com os tipos do Revit (v1.0)

`RevitTypeMap` liga um tipo de família estrutural do Revit a um perfil do catálogo, sem usar a API do Revit. Quem chama é o RevitExchange, ao importar e exportar.

- **Busca pelo nome:** tolera variações de escrita (W310X38.7, W 310x38,70) e aceita a designação em polegadas da série (W12X26).
- **Conferência pelas cotas:** com as cotas do tipo em metros, confere o perfil. Com três cotas ou mais, acha também o perfil de um tipo de nome livre, como "Viga I 310".
- **Criação do tipo:** `TypeFor` devolve o nome do tipo e os valores dos parâmetros em metros, para o add-in duplicar o tipo que faltar. `TemplateFamilies` diz, para cada família de perfil do template do João (projeto do Supermercado Dubairro), de que cota sai cada parâmetro (D, B, d, H, t, r, R, b, OD).
- **Nomes do template:** C100x50x17x2.65 é o U enrijecido, H40x20x0.95 o metalon (tubo retangular), "▢" o caixão de dois perfis (sem letra, de U simples), "└ ┘" a dupla cantoneira e as cantoneiras em polegadas (L 1 x 3/16", 1.1/2 x 1/8") são achadas pela aba e pela espessura mais próximas. `Arrangement` dá a disposição pelo símbolo.
- **Índice:** a busca pelo nome usa um índice pela chave, montado uma vez.

## O que ficou de fora

- Perfis Z45 e Z90 da Isoeste: o catálogo só informa a alma e a espessura. As séries Z90 e Z45 da NBR 6355 estão cadastradas.
- Cumeeiras e beirais da Isoeste; tubo oblongo; chapas; barras mola, trefiladas e descascadas.
- Os perfis W dos catálogos da ArcelorMittal e do catálogo "Vigas W" repetem as bitolas da Gerdau (mesma NBR 15980).

## Componentes de laje (ADR 0132)

`Data/lajes.json` traz os componentes dos tipos de laje, lidos por `Reacao.Catalogs.Slabs.SlabCatalog` (`SlabCatalog.Embedded`; `SlabCatalog.Load` lê um catálogo do usuário no mesmo formato). O `slabSystem` do arquivo do modelo guarda só a designação, e `SlabCatalog.Find` devolve o item. Cotas em mm, e cada item tem `fabricante` e `fonte`. Designações não se repetem, sem diferenciar maiúsculas.

| Lista | Campos | Embutidos |
| --- | --- | --- |
| `trelicas` | `designacao`, `altura`, `banzoSuperior`, `diagonal`, `banzoInferior` (diâmetros), `massa` (kg/m, do fabricante) | 12 TB da ArcelorMittal (Belgo, 2013) e 10 TR da Gerdau (TR 08644 a TR 25857) |
| `vigotas` | `designacao`, `largura`, `altura` (sapata), `barras`, `diametro` | nenhum: o usuário cadastra |
| `enchimentos` | `designacao`, `material` (`EPS`, `ceramico` ou `concreto`), `altura`, `largura`, `comprimento` | nenhum: o usuário cadastra |
| `cubetas` | `designacao`, `bidirecional`, `entreEixo`, `alturas` (lista de `altura`, `nervuraInferior`, `nervuraSuperior` em mm e `vazio` em m³/m²); o consumo de concreto com capa sai de `ConcreteVolume(capa)` | 18 fôrmas Atex (9 bidirecionais e 9 unidirecionais, catálogo de produtos) |
| `alveolares` | `designacao`, `altura`, `largura`, `pesoProprio` (kN/m², sem capa); opcional `inercia` (cm⁴/m) | 8 TATU e 4 BPM |
| `steelDeck` | `designacao`, `alturaNervura`, `larguraUtil`, `espessuras`; opcionais `passo`, `larguraSuperior` e `larguraInferior` da nervura (juntos), `massas` (kg/m², uma por espessura) e `propriedades` por espessura (`espessuraProjeto`, `area` mm²/m, `inercia` mm⁴/m, `modulo` efetivo mm³/m, `centroide` mm) | MF-50 e MF-75 (Metform, com geometria e propriedades), SD 73/850 (geometria e massas), MBP-SD-50 e MBP-SD-75 (largura e espessuras) |

**Tabelas de capacidade.** Vão × sobrecarga ou momento resistente de vigota protendida, alveolar e steel deck são dados do fabricante, e o Reação não os traz. O usuário cadastra ou importa cada tabela num JSON lido por `CapacityTable.Load`, com os campos `item` (designação), `grandeza` (`sobrecarga` em kN/m² ou `momento` em kN·m/m), `vaos` (m, crescentes), `valores`, `fonte` e o opcional `condicao` (por exemplo "capa de 5 cm, sem escoramento"). `CapacityTable.At(vão)` interpola linearmente e devolve nulo fora da faixa tabelada.

