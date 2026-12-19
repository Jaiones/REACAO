# ADR 0240 — Formato 16: imperfeição geométrica e casos sísmicos

- Situação: proposta (aguarda revisão do consolidador)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`). Número fora das faixas das frentes: a 0057–0059 de Normas acabou e
  a 0060 já é do Catálogo; o consolidador confirma ou troca.

## Contexto

Dois pedidos acumulados para o formato depois do 15:

1. **Imperfeição geométrica (4.4d, Interface B, PR #262).** A tela escolhe o desaprumo h/333 em ±X ou ±Y para o
   próximo cálculo, mas guarda a escolha só na sessão.
2. **Caso sísmico (7.2c, Motor, PR #258).** `SeismicCase` tem um espectro `IDesignSpectrum`, que é interface e não
   tem forma no arquivo, fatores das três direções, a regra de combinação das direções e o amortecimento.

## Decisão

1. **Formato 16.**
2. **`analysis.imperfection`** (`AnalysisSettings.Imperfection`, tipo `SwayImperfection(X, Y, Ratio = 333)`): direção
   horizontal e razão h/n de `GeometricImperfection.Sway`. Nula = nenhuma. A leitura recusa direção nula e razão ≤ 0.
   `CriteriaEdits.SetImperfection` troca o valor com desfazer.
3. **`seismicCases`** (`StructuralModel.SeismicCases`): `{ name, spectrum, factorX, factorY, factorZ, directions,
   damping }`, com os padrões omitidos (fatores 1, 1 e 0; `directions` "srss" ou "percent30"; amortecimento 0,05).
4. **Espectro sempre por pontos.** Tipo novo no Core, `TabulatedSpectrum(periods, accelerations, scale)`, com a
   validação e a interpolação do `ResponseSpectrum` do solver (linear entre os pontos, constante fora da faixa).
   - Um espectro por fórmula é gravado amostrado de 0 a 4 s a cada 0,02 s. Se ele implementar `ISpectrumParameters`,
     os parâmetros da norma vão em `spectrum.source`, para a Normas refazer o espectro. Ao abrir, fica o tabelado.
   - Nomes de caso repetidos, fatores negativos ou todos nulos e amortecimento fora de (0, 1) são recusados.
5. **Migração.** Arquivos até o 15 abrem sem imperfeição e sem casos sísmicos.

## Consequências

- Interface B liga a opção da tela ao documento e passa a razão ao `GeometricImperfection.Sway` (PR próprio, depois
  deste).
- O Motor faz o `ResponseSpectrum` usar o `TabulatedSpectrum` do Core e liga o caso sísmico ao cálculo.
- A amostragem não inclui os períodos de canto do espectro da norma; quando o espectro da NBR 15421 existir, ele os
  informa e a amostragem os acrescenta.
- O próximo campo de formato espera o formato 17.
