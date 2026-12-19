# ADR 00196 — Caso sísmico por espectro de projeto qualquer

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-19
- Frente: motor, roteiro v0.7, item 7.2c (parte que não depende da NBR 15421)

## Contexto

A análise por espectro de resposta já existia (`ResponseSpectrumAnalysis`), mas para um espectro por pontos e uma direção por vez. Faltava o caso de carga sísmico, que junta o espectro de projeto e as direções, e um contrato para a frente de Normas entregar o espectro da NBR 15421 sem esperar o Motor.

## Decisões

1. **Contrato no núcleo:** `IDesignSpectrum.Acceleration(período)` em `Reacao.Core.Model`. O `ResponseSpectrum` do solver (por pontos) implementa a interface; a frente de Normas entrega `Nbr15421Spectrum` em `Reacao.Codes`, sem mexer no Motor.
2. **`SeismicCase`** (núcleo): nome, espectro, fator de cada direção global (X e Y em 1, Z em 0 por padrão), regra das direções (SRSS ou 100/30) e amortecimento da CQC.
3. **`ResponseSpectrumAnalysis.Run(modal, caso, regra modal)`**: roda o espectro em cada direção com fator não nulo, combina os modos (CQC por padrão, ou SRSS, soma absoluta, 10%) e depois as direções. `SeismicResult` dá deslocamentos, reações, esforços e qualquer grandeza por `Combine`, sempre como máximos prováveis positivos.
4. **Fora do arquivo por enquanto.** O caso não entra no `StructuralModel` nem no `.reacao`; gravar o espectro e o caso fica para a frente Formato (formato 16), quando a tela pedir.

## Consequências

- Combinações de projeto com o sismo (± máximos somados às cargas estáticas) e a tela de sismo (7.2d) usam o `SeismicResult`.
- O espectro da NBR 15421 entra sem mudar o solver.

## Testes

`SeismicCaseTests`: dois osciladores desacoplados (treliças em x e y com massa no nó) conferem u = Sa(T)/ω² em cada direção (Chopra, *Dynamics of Structures*, 4ª ed., seções 2.1 e 6.6) e a soma das direções por SRSS e por 100/30 (Rosenblueth e Contreras, 1977); fatores das direções escalam e tiram a direção.
