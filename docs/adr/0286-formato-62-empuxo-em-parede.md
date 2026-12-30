# ADR 0286 — Formato 62: empuxo de terra ou de água em parede

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-30
- Frente: cargas, concreto.

## Contexto

A placa só aceitava pressão uniforme. A cortina de subsolo e a parede de reservatório do modelo recebem uma pressão que cresce com a
profundidade, e a saída era dividir a parede em faixas ou calcular fora. O núcleo já tinha pressão variável por casca, mas ela não saía da
placa, da tela nem do arquivo.

## Decisão

- `loadCases[].platePressures[]` ganha `gradient` (kN/m³, com sinal) e `surface` (cota do nível, m), omitidos na carga uniforme. A carga na
  cota z é `value + gradient·max(0, surface − z)`. No cálculo, cada casca recebe o valor nos seus nós.
- Uma carga por camada: o lençol entra como segunda carga na mesma parede, com γw·(1 − K) a partir da cota dele, que é a terra submersa mais a
  água inteira.
- **Cargas > Gerar > Empuxo em parede** e a operação `empuxo_parede` do assistente montam as cargas num caso permanente. O padrão é a terra em
  repouso (K0 = 1 − sen φ), porque a cortina é segura pelas lajes e o empuxo ativo pede que o topo ande.
- O sentido sai do centro do modelo em planta: para dentro com a terra fora, para fora com água dentro. A lista de cargas da parede inverte.
- Aplicar de novo no mesmo caso troca o empuxo das paredes escolhidas, sem somar. As outras cargas do caso ficam.

## Consequências

- Arquivo de formato anterior abre igual.
- O nível acompanha a parede ao mover e ao copiar.
- CSV e IFC não levam o empuxo, e a contagem do que ficou de fora o inclui.
- A sobrecarga do terreno vale na parede inteira, também acima do nível (a favor da segurança).
