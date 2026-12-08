# ADR 0051 — NBR 8800: limites de esbeltez e contenções laterais

- Situação: aceita; revista em 2026-12-08 para a edição de 2024 (ver a seção de revisão)
- Data: 2026-12-05
- Frente: normas, a pedido da interface (issue #100, lote C, contraventamento)

## Contexto

A janela "Tipo de barra" descreve as verificações de tirantes e contraventamentos citando a norma, mas ainda não existe nenhuma verificação. O caso real que motivou o pedido é a diagonal L 50,8 × 4,76 de 8,5 m do galpão, com esbeltez de cerca de 860.

## Decisões

1. **Edição.** Vale a NBR 8800:2008, que é a vigente.
   - **Limites de esbeltez:** conferidos em Pfeil (8. ed., Tabela 2.1 e item 5.4.3) e no projeto de revisão de 2023 (5.2.8.1 e 5.3.7.1).
   - **Contenções:** pelas expressões de 4.11 da edição de 2008.
     - As do caso nodal são as mesmas do projeto de 2023 (4.12.2.2 e 4.12.3.3), que tirou o caso relativo.
     - Quando a revisão for publicada, entra como edição nova.
2. **`Nbr8800.Slenderness`.**
   - **Tração (5.2.8.1):** L/r ≤ 300, dispensado para barra montada com pré-tensão.
   - **Compressão (5.3.4.1):** K·L/r ≤ 200, com o maior dos dois eixos e o K de `MemberDesign`.
   - **Qual limite vale:**
     - pelo sinal do esforço, quando informado;
     - senão, pelo tipo da barra: tirante ou só tração → tração; pilar, contraventamento ou só compressão → compressão;
     - viga, terça e genérica precisam do esforço.
   - **Barras sem verificação:** barra fora do dimensionamento não é verificada, e "não verificar flambagem" dispensa o limite de compressão.
3. **Raio mínimo.**
   - A seção do núcleo tem as inércias nos eixos locais. Na cantoneira, o eixo de menor inércia é inclinado, por isso a verificação aceita o raio mínimo principal, que o catálogo já calcula (`SectionProperties.Rmin`).
   - Sem esse raio, usa o menor entre √(Iy/A) e √(Iz/A), que fica do lado contra a segurança na cantoneira. Por isso a interface deve passar o raio do catálogo.
4. **Contenções (4.11).**
   - `ColumnBracing` e `BeamBracing` dão a força e a rigidez mínimas, nos casos relativo e nodal, com γr = 1,35.
   - `Diagonal` leva a força resistente e a rigidez axial da diagonal para a direção travada (cos θ e cos²θ, como pede 4.11.1) e diz se atende.
   - A força resistente da diagonal (NRd) é dado de entrada até a verificação de barras da v0.4.
5. **Pré-tensão.**
   - `MemberDesign.Pretensioned` é um campo novo, omitido quando falso. Não muda o número do formato: é opcional, e um programa anterior que lê o campo só perde a dispensa do limite de tração, que é um aviso, não um número de cálculo.
   - O próximo formato (9, issue #95) já o encontra no arquivo.

## Revisão de 2026-12-08: edição de 2024

A decisão 1 estava errada: a NBR 8800:2024 (publicada em 02/10/2024, com errata 1 de 25/02/2025) substituiu a de 2008. O PR da v0.4 (ADR 0052) corrige o código:

- **Compressão:** L/r ≤ 200 com o comprimento destravado (5.3.7.1); a 2024 não usa mais K. O comprimento destravado continua vindo de `MemberDesign` (comprimento informado, ou K vezes o comprimento, com K = 1 por padrão).
- **Tração:** sem mudança de conteúdo (5.2.8.1).
- **Contenções:** só o caso nodal, de 4.12: pilares em 4.12.2.2 (F = 0,01·NSd e S = 2·(4 − 2/n)·γr·NSd/Lbc) e vigas em 4.12.3.3 (F = 0,02·MSd·Cd/ho e S = 10·γr·MSd·Cd/(Lbb·ho)). `BracingKind` saiu da API.
- **Diagonal:** 4.12.1.1.
- **Contenção de torção de vigas** (4.12.3.6 e 4.12.3.7): entrou depois, no mesmo PR (`TorsionalBracing`).
- **Referências:** passam a citar "ABNT NBR 8800:2024".

## Consequências

- A interface chama `Nbr8800.Slenderness` e `Nbr8800.Diagonal` na janela "Tipo de barra" e no relatório, mostrando o item da norma de cada resultado.
- Ficam para a v0.4:
  - a força resistente das barras;
  - a contenção de torção de vigas (4.11.3.6 a 4.11.3.8);
  - o comprimento Lq (4.11.2.4 e 4.11.3.5).
