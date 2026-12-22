# ADR 0257 — Formato 33: rigidez à flexão da placa e atrito e excentricidade do vento

- Situação: aceita (pedidos das frentes Concreto e Vento; faixa da frente Formato 0250–0259)
- Data: 2026-12-22
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0059 (formato 15, vento), ADR 0241 (formato 17, parede)

## Contexto

A não linearidade física simplificada da NBR 6118 (15.7.3) reduz a rigidez das lajes (0,3·E_c·I_c), mas a placa não
tinha onde guardar o fator. O gerador de vento fixava o coeficiente de atrito em 0,04 e só ligava a excentricidade da
NBR 6123 (6.1.4) por parâmetro, sem lugar no arquivo.

## Decisão

1. **Formato 33.** `Plate.StiffnessFactor` (0 < f ≤ 1, padrão 1) multiplica só a rigidez à flexão da casca (D); a de
   membrana não muda. Há um fator só, sem separar x e y. No arquivo é `stiffnessFactor` da placa, omitido quando 1.
   O Motor aplica o fator ao montar a casca. A Concreto põe 0,3 nas lajes e deixa as paredes com 1.
2. **Vento:** `WindSettings.Friction` (C_f, 0 ≤ C_f < 1; nulo = padrão do gerador, 0,04; 0 desliga o atrito) e
   `WindSettings.Eccentric` (casos e+ e e− da 6.1.4). No arquivo são `friction` e `eccentric`, omitidos quando nulo e
   falso. O arquivo guarda só o número do atrito: a tabela de tipos de telha fica no Codes ou na tela, para a norma
   não entrar no arquivo.
3. **Migração:** nada muda do 32 para o 33.

## Consequências

- A frente Concreto liga o fator na janela do Concreto, o Motor o aplica na casca e a frente Vento passa os dois campos
  ao `Generate(model)`.
- Testes: `Format33Tests` (Codes).
