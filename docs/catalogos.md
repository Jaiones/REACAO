# Catálogos de perfis

O Reação guarda de cada perfil só a **designação, o formato e as cotas**. Todas as propriedades são calculadas a partir disso (ver ADR 0004). Os arquivos ficam em `src/Reacao.Catalogs/Data` e são embutidos na biblioteca.

## Catálogos embutidos

| Arquivo | Conteúdo | Perfis |
| --- | --- | --- |
| `gerdau-w-hp.json` | Gerdau: perfis laminados W e HP | 107 |
| `arcelormittal-perfis.json` | ArcelorMittal: cantoneiras de abas iguais (polegadas e métrica), perfis U e I padrão americano | 116 |
| `arcelormittal-barras.json` | ArcelorMittal: barras laminadas redondas e chatas | 163 |
| `arcelormittal-tubos-dobrados.json` | ArcelorMittal Contagem: tubos redondos, quadrados e retangulares; U e U enrijecido formados a frio | 578 |
| `arcelormittal-tubos-helicoidais.json` | ArcelorMittal Projects: tubos com solda helicoidal de 660 a 2845 mm | 121 |
| `isoeste.json` | Isoeste: U, U enrijecido e cantoneiras formados a frio | 317 |
| `meincol.json` | voestalpine Meincol (Metsec): terças Z e C enrijecidas | 140 |
| `aco-cearense.json` | Grupo Aço Cearense (Sinobras): U e U enrijecido formados a frio, cantoneiras, barras, tubos e metalons | 381 |
| `abnt-nbr-6355.json` | ABNT NBR 6355:2012: séries comerciais de formados a frio (L, U, Ue, Z90, Z45, cartola e zincados) | 470 |
| `abnt-nbr-15980.json` | ABNT NBR 15980:2011: perfis laminados U e I de mesas inclinadas | 22 |
| `abnt-nbr-5884.json` | ABNT NBR 5884:2013: perfis I soldados CS, CVS, VS e VSM | 508 |
| `abnt-nbr-15279.json` | ABNT NBR 15279 (cancelada): perfis eletrossoldados CE, CVE e VE | 41 |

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
| `cartola` | Cartola formada a frio | `bw`, `bf`, `D`, `t`, `ri` |

Nas famílias de mesas inclinadas, a chave `inclinacao` da família define a inclinação da face interna das mesas (padrão 1:6).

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
- **Raios de laminação de cantoneiras, U e I:** nem os catálogos nem a NBR 15980 informam os raios. As cotas `r1` e `r2` cadastradas são **raios equivalentes, calibrados pela massa tabelada**, não raios de fábrica:
  - um `r1` por largura de aba (cantoneiras) ou por altura (U e I), em passos de 0,5 mm, o que melhor fecha a massa de todas as bitolas do grupo;
  - `r2 = r1/2` por hipótese, limitado à espessura da aba (cantoneiras) ou a 0,8 da espessura da ponta da mesa (U e I);
  - a massa calculada fecha com a tabelada dentro de 1,3 % nas cantoneiras e de 1 % nos U e I (antes ficava até 3 % abaixo);
  - nas cantoneiras em polegadas a diferença é pequena e próxima do arredondamento da massa, então o raio varia de um grupo a outro (de 0 a 11 mm);
  - no U de 8 pol. o `r1` (9 mm) foi interpolado entre as alturas vizinhas, porque a massa tabelada não corresponde ao tf de 9,50 mm;
  - a constante de torção J continua pela fórmula de parede fina, sem a contribuição das concordâncias.
- **Terças Z e C da Meincol:** os enrijecedores vêm da tabela de furação do catálogo e foram adotados a 90°.

## Como a biblioteca é organizada

A biblioteca tem três níveis acima do perfil, como no CYPE (ADR 0005): **fabricação**, **formato** e **série** (fabricante ou norma). Os arquivos de dados continuam um por fonte; a classe `ProfileLibrary` junta todos nessa ordem. Cada família informa a fabricação no campo `fabricacao`: `laminado`, `soldado`, `formado-a-frio`, `madeira`, `aluminio`, `concreto` ou `generico` (sem o campo, vale a usual do formato).

**Aço laminado** (451 perfis)

| Formato | Séries | Perfis |
| --- | --- | --- |
| I ou H de mesas paralelas | Gerdau (W, HP) | 107 |
| I de mesas inclinadas | ABNT (I); ArcelorMittal (I) | 19 |
| U de mesas inclinadas | ABNT (U); ArcelorMittal (U) | 22 |
| Cantoneira | Grupo Aço Cearense (Sinobras) (Cantoneira); ArcelorMittal (L (polegadas), L (métrica)) | 111 |
| Barra redonda | Grupo Aço Cearense (Sinobras) (Barra redonda); ArcelorMittal (Barra redonda) | 62 |
| Barra chata ou quadrada | Grupo Aço Cearense (Sinobras) (Barra chata, Barra quadrada); ArcelorMittal (Barra chata) | 130 |

**Aço soldado** (670 perfis)

| Formato | Séries | Perfis |
| --- | --- | --- |
| I ou H de mesas paralelas | ABNT (CE, CVE, VE, CS, CVS, VS) | 494 |
| I monossimétrico | ABNT (VSM) | 55 |
| Tubo circular | ArcelorMittal (Tubo helicoidal) | 121 |

**Aço formado a frio** (1843 perfis)

| Formato | Séries | Perfis |
| --- | --- | --- |
| Tubo circular | Grupo Aço Cearense (Sinobras) (Tubo industrial, Tubo patente); ArcelorMittal (Tubo redondo) | 366 |
| Tubo quadrado ou retangular | Grupo Aço Cearense (Sinobras) (Metalon quadrado, Metalon retangular); ArcelorMittal (Tubo quadrado, Tubo retangular) | 378 |
| U simples | ABNT (U); Grupo Aço Cearense (Sinobras) (U simples); ArcelorMittal (U dobrado); Isoeste Metálica (U perfilado (CIVIL 300), U perfilado (ZAR 345), U dobrado) | 371 |
| U enrijecido | ABNT (Ue, Ue zincado); Grupo Aço Cearense (Sinobras) (U enrijecido); ArcelorMittal (UE dobrado); Isoeste Metálica (UE perfilado (CIVIL 300), UE perfilado (ZAR 345), UE dobrado); voestalpine Meincol (C (ZAR 400), C (CIVIL 300)) | 411 |
| Cantoneira dobrada | ABNT (L); Isoeste Metálica (L dobrado) | 98 |
| Z enrijecido | ABNT (Z90, Z45); voestalpine Meincol (Z (ZAR 400), Z (CIVIL 300)) | 178 |
| Cartola | ABNT (Cr, Cr zincado) | 41 |

**Madeira, alumínio, concreto e genérico:** ainda sem séries.

**Formatos que ainda faltam:**

- Laminado: T, cantoneira de abas desiguais, I, H e U europeus e britânicos (IPE, HE, IPN, UPN, UPE, UB, UC), trilho.
- Soldado: caixão, série PS/PSM (o formato `I-monossimetrico` já aceita mesas diferentes), T soldado, chapa.
- Formado a frio: Z simples, cantoneira de abas desiguais e cantoneira enrijecida, ômega e cartola de almas inclinadas, tubo oblongo, perfis de steel frame (guia e montante).

A lista acima inclui os formatos que a biblioteca de perfis do CYPE 3D traz e o Reação ainda não tem (conferência de 30/11/2026: 50 séries do CYPE comparadas por cotas; onde a série é a mesma, as cotas coincidem).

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

Perfis eletrossoldados (solda por alta frequência). A norma consta como cancelada no catálogo da ABNT; as séries entraram por decisão do mantenedor, marcadas como tal. As cotas vêm do banco de seções da Dlubal e as 41 linhas fecham com a massa da designação (desvio máximo 0,53 kg/m), mas não foram conferidas contra o texto da norma.

## O que ficou de fora

- Perfis Z45 e Z90 da Isoeste: o catálogo só informa a alma e a espessura. As séries Z90 e Z45 da NBR 6355 estão cadastradas.
- Cumeeiras e beirais da Isoeste; tubo oblongo; chapas; barras mola, trefiladas e descascadas.
- Os perfis W dos catálogos da ArcelorMittal e do catálogo "Vigas W" repetem as bitolas da Gerdau (mesma NBR 15980).
