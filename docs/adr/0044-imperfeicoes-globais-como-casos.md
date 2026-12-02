# ADR 0044 — Imperfeições globais como casos de carga

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-01

## Decisões

1. A imperfeição global é um **caso de forças horizontais**: as cargas verticais de um caso multiplicadas pela inclinação, com a mesma distribuição (carga nodal vira força nodal, carga na barra vira carga na barra, peso próprio vira γ·A por comprimento e γ·t por área).
2. **Um caso de imperfeição por caso de origem e por direção** (X e, no modelo espacial, Y), ligado por `LoadCase.Imperfection`. Como a conversão é linear, a imperfeição de uma combinação é a soma dos casos de imperfeição com os mesmos coeficientes.
3. Nas **combinações últimas**, cada combinação se desdobra numa direção e num sentido de cada vez; o caso de imperfeição entra com o coeficiente do caso de origem. Não entra nas de serviço. Opção `imperfeicoes = nao` desliga.
4. **O valor da inclinação é dado de entrada.** Quem o define é a norma de dimensionamento (aço ou concreto), fora desta fase. A interface pede o valor; os módulos de dimensionamento vão fornecê-lo.
5. Momentos, temperatura, recalque e variação de comprimento não geram força. Pressão em face de sólido e peso próprio de sólidos não são convertidos, e o resultado avisa.

## Limites

- A imperfeição entra em todas as combinações últimas, inclusive nas que têm vento. Regras do tipo "só quando não há outra força lateral" ou "o mais desfavorável entre vento e desaprumo" pertencem às normas de dimensionamento.
- Imperfeições locais de barra não fazem parte.
