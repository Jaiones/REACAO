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
| `I-inclinado` | I de mesas inclinadas (padrão americano) | `d`, `bf`, `tw`, `tf` (espessura média da mesa); opcionais `r1`, `r2` |
| `U-inclinado` | U de mesas inclinadas (padrão americano) | `d`, `bf`, `tw`, `tf` (espessura média da mesa); opcionais `r1`, `r2` |
| `L` | Cantoneira laminada | `b`, `t` (abas iguais) ou `a`, `b`, `t` |
| `redondo` | Barra redonda | `d` |
| `chata` | Barra chata | `b` (largura), `t` |
| `tubo-circular` | Tubo circular | `d`, `t` |
| `tubo-retangular` | Tubo quadrado ou retangular | `b`, `h`, `t`, `r` (raio externo dos cantos) |
| `U-dobrado` | U simples formado a frio | `bw`, `bf`, `t`, `ri` (raio interno de dobra) |
| `UE-dobrado` | U enrijecido formado a frio | `bw`, `bf`, `D`, `t`, `ri` |
| `L-dobrado` | Cantoneira formada a frio | `a`, `b`, `t`, `ri` |
| `ZE-dobrado` | Z enrijecido formado a frio, abas e enrijecedores podem ser desiguais | `bw`, `bfs`, `bfi` (abas superior e inferior), `Ds`, `Di` (enrijecedores a 90°), `t`, `ri` |

Nas famílias de mesas inclinadas, a chave `inclinacao` da família define a inclinação da face interna das mesas (padrão 1:6).

## Cadastrar um perfil

1. Ache a família no arquivo do fabricante (ou crie uma família nova com o `formato` e as `cotas`).
2. Acrescente a linha com a designação e as cotas em milímetros.
3. Se o catálogo impresso traz massa ou área, acrescente o valor no arquivo de conferência em `tests/Reacao.Catalogs.Tests/Data`.
4. Rode `dotnet test`: os testes montam a seção de todos os perfis e comparam com os valores de conferência.

Um catálogo próprio, fora do repositório, pode ser carregado com `ProfileCatalog.Load(stream)`.

## Cotas que os catálogos não informam

- **Formados a frio:** raio interno de dobra igual à espessura, e 1,5 vez a espessura acima de 6,35 mm (ABNT NBR 6355).
- **Tubos quadrados e retangulares:** raio externo dos cantos igual a 2t.
- **Perfis U e I padrão americano (ArcelorMittal):** o catálogo só traz altura, largura da mesa e espessura da alma. A espessura média da mesa é a da ASTM A6 (séries C e S), conferida nas tabelas de dimensões do AISC; falta conferir no texto da NBR 15980.
- **Terças Z e C da Meincol:** os enrijecedores vêm da tabela de furação do catálogo e foram adotados a 90°.
- **Cantoneiras, U e I laminados:** sem raios de laminação.

## O que ficou de fora

- Perfis Z45 e Z90 da Isoeste: o catálogo só informa a alma e a espessura, sem a aba e o enrijecedor. O formato Z enrijecido já existe (terças da Meincol); falta a fonte das cotas e o enrijecedor a 45°.
- Perfis soldados CS, CVS e VS (NBR 5884): o formato `I` já atende, mas falta uma tabela de cotas de fonte confiável.
- Cartolas, cumeeiras e beirais da Isoeste; tubo oblongo; chapas; barras mola, trefiladas e descascadas.
- Os perfis W dos catálogos da ArcelorMittal e do catálogo "Vigas W" repetem as bitolas da Gerdau (mesma NBR 15980).
