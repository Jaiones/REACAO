# ADR 00194 — Imperfeição geométrica inicial como cópia do modelo

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-19
- Frente: motor, roteiro v0.4, item 4.4b

## Contexto

A análise de 2ª ordem do aço pela NBR 8800:2008 (item 4.9.7.1) pede as imperfeições geométricas iniciais: um desaprumo de h/333 entre pavimentos ou uma forma equivalente. Outra prática corrente é deslocar os nós pela forma do 1º modo de flambagem com uma amplitude pequena. O motor não tinha nenhuma das duas: o usuário precisava mover os nós à mão ou aplicar forças nocionais.

## Decisões

1. **Imperfeição como geometria, não como carga.** `GeometricImperfection` (em `Reacao.Core.Preprocessing`) devolve uma cópia do modelo com os nós deslocados; o modelo do usuário não muda. A 2ª ordem (P-Delta, grandes deslocamentos, flambagem) roda sobre a cópia sem nenhuma mudança no solver. Forças nocionais equivalentes ficam de fora: dependem da combinação e a geometria já cobre o caso.
2. **Duas formas.**
   - `Sway(modelo, dx, dy, razão = 333)`: cada nó anda (z − z₀)/razão na direção horizontal pedida, com z₀ a menor cota dos nós com apoio.
   - `FromShape(modelo, forma, amplitude)`: forma qualquer (o modo de flambagem, por exemplo), escalada para que a maior translação valha a amplitude.
3. **Cópia pelo arquivo**, como no `AnalysisModel` (ADR 0050): as barras, os apoios e as cargas passam a apontar para os nós novos. Não mexe no formato `.reacao`.
4. **A escolha da direção, da amplitude e da combinação fica com a tela (item 4.4d)** e, para o desaprumo, com a frente de Normas, que sabe quando a NBR 8800 ou a NBR 6118 pedem cada uma.

## Consequências

- Os resultados da cópia têm os números de nós e barras do modelo do usuário, então a tela mostra os resultados sem tradução.
- O comprimento das barras muda pouco (da ordem de 1/333²); as cargas com posição na barra continuam na mesma distância da extremidade inicial.
- A NBR 6118 (θ₁ = 1/(100·√H)) usa a mesma função `Sway` com outra razão, calculada pela frente de Normas ou de Concreto.

## Testes

`GeometricImperfectionTests`: desaprumo de h/333 num pórtico de dois andares (coordenadas exatas) e pilar biapoiado com curvatura inicial na forma do 1º modo sob 0,5·Pcr, conferindo a amplificação e₀·(P/Pcr)/(1 − P/Pcr) (Timoshenko e Gere, *Theory of Elastic Stability*, 2ª ed., seção 1.12) em 0,5%.
