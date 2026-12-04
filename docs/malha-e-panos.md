# Malha de placas e panos de carga

Guia para a interface: como transformar um contorno clicado em cascas (`PanelMesher`) ou em cargas nas vigas
(`AreaLoadDistributor`). As duas rotinas ficam no núcleo (`Reacao.Core`) e não dependem do solver.

## Placas a partir de um contorno (`PanelMesher`)

Sequência para lançar uma laje ou parede:

1. Encoste os cliques nos nós existentes (pilares, pontas de vigas). A rotina compara pontos pela distância absoluta
   `tolerance` (padrão 1e-6, na unidade do modelo); um clique a 1 mm de um nó cria outro nó.
2. Chame `PanelMesher.Polygon(model, contorno, tamanhoMáximo, propriedades, aberturas, pontosDePassagem)`.
   - Os nós do modelo que já estão sobre o contorno (nós intermediários das vigas de borda, nós de um painel vizinho)
     entram na divisão dos lados sozinhos.
   - Nós internos (pilares no meio da laje, ponta de parede, carga concentrada) entram só por `through`.
   - Contorno ortogonal ou de quatro lados: prefira `Rectilinear` ou `QuadrilateralBySize`, que fazem quadriláteros
     (mais precisos); `Polygon` faz triângulos.
3. Chame `PanelMesher.SplitMembersAtNodes(model)` para dividir as vigas nos nós da malha.
4. As cargas podem vir antes ou depois: as cargas das barras divididas vão para os trechos (uniforme e
   temperatura em todos, trapezoidal recortada, concentrada no trecho onde cai, alongamento pelo comprimento),
   nos casos de carga que estão no modelo.

Restrições do `Polygon` (todas saem como `ArgumentException`, antes de criar qualquer nó):

| Restrição | Observação |
|---|---|
| Vértices no mesmo plano | Tolerância absoluta `tolerance`. Contorno de laje inclinada serve, desde que plano. |
| Pelo menos três vértices; `maxSize > 0` | |
| Aberturas dentro do contorno, sem tocá-lo, e fora umas das outras | Abertura que encosta no contorno: incorpore-a ao contorno. |
| Contorno sem cruzar a si mesmo | Não é conferido; o resultado é indefinido. |
| Malha que não respeita o contorno | Sai com a mensagem "reduza o tamanho ou divida o painel". Acontece com tamanho grande perto de ângulos muito agudos. |

Efeitos que a interface precisa conhecer:

- O sentido dos vértices dá a normal das cascas (eixo local z): anti-horário visto de cima aponta para +Z. Pressão em
  eixo local muda de sinal com o sentido; em `GlobalZ`, não.
- Os nós e cascas novos recebem números a partir do maior existente.
- `SplitMembersAtNodes` vale para o modelo inteiro: toda barra de pórtico com um nó sobre o eixo é dividida; o
  primeiro trecho fica com o número da barra e os outros recebem números novos. Barras de treliça, de seção
  variável ou com empenamento restringido ficam inteiras (com o nó solto no meio). Quem guarda as cargas fora do
  modelo (o documento da interface) precisa trazê-las de volta depois da divisão.
- Painéis vizinhos ficam ligados nó a nó quando malhados com o mesmo tamanho, ou o mais fino primeiro.

## Panos de carga (`AreaLoadDistributor`)

A laje não entra no modelo, só a sua carga nas vigas, como os "panos" do CYPE:

```csharp
var d = AreaLoadDistributor.Distribute(model, contorno, -5.0, LoadDirection.GlobalZ,
    new AreaLoadOptions { Method = AreaLoadMethod.Tributary, Edges = bordas, Uniform = true });
d.AddTo(casoDeCarga);
```

Métodos:

| Método | O que faz | Contorno |
|---|---|---|
| `Tributary` (padrão) | Áreas de influência pelas charneiras da ABNT NBR 6118:2023, item 14.7.6.1: 45° entre bordas do mesmo tipo, 60° a partir da engastada, 90° junto da livre. `Uniform = true` leva q·A/L uniforme a cada viga (o que a norma permite); `false` mantém triângulos e trapézios. | Convexo |
| `OneWay` | Faixas paralelas a `SpanDirection`; cada faixa reparte a carga como viga de um vão: 1/2 e 1/2, 5/8 do lado engastado e 3/8 do apoiado, tudo para o apoio se a outra ponta é livre. Bordas paralelas às faixas não recebem carga. | Qualquer |
| `TwoWay` | Divide a carga entre as faixas de `SpanDirection` e as perpendiculares pela igualdade das flechas das faixas que passam pelo centroide (Grashof e Rankine; coeficientes 5/384, 1/185, 1/384 e 1/8 conforme as pontas) e aplica cada parte como `OneWay`. `SpanFraction` impõe a divisão. Ignora a torção da placa. | Centroide dentro |

Regras:

- Cada lado com carga precisa de barras de pórtico de ponta a ponta sobre ele (uma ou várias, sem sobreposição);
  senão sai `ArgumentException` com o número do lado. Lado sem viga: marque a borda como `Free`.
- A pressão é por metro quadrado do pano, no seu plano; a direção da carga é global (X, Y ou Z).
- Carga sobre trecho rígido longitudinal da viga (largura do pilar) vira força concentrada na ponta do trecho
  deformável.
- `AreaLoadDistribution.Edges` traz, por lado, a força total e as barras usadas: serve para o memorial e para a
  interface mostrar a divisão.
