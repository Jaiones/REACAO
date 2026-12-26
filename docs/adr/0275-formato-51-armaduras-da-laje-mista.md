# ADR 0275 — Formato 51: armadura negativa e tela da laje

- Status: aceita
- Data: 26/12/2026
- Frente: Formato (pedido da frente Normas, momento negativo e punção da laje mista)

## Contexto

A verificação da laje mista (steel deck) pela NBR 8800 deixava pendentes o momento negativo sobre os apoios e a punção,
porque o arquivo não dizia qual armadura existe sobre os apoios nem qual tela vai na capa.

## Decisão

- Três campos opcionais no `SlabSystem` (Core/Model/Slabs.cs), valendo para a laje inteira (todas as faixas dela):
  - `NegativeRebar` (`slabSystem.negativeRebar`): armadura negativa sobre os apoios, na direção principal, em m²/m;
  - `NegativeCover` (`slabSystem.negativeCover`): cobrimento dela, em m, de 0 a 1; nulo = o do critério da laje;
  - `TransverseRebar` (`slabSystem.transverseRebar`): armadura transversal à direção principal (a tela da capa), em m²/m;
    entra também na taxa ρ da punção.
- Unidades SI, como o resto do arquivo (m, m²/m), e não cm²/m e mm: a tela converte.
- Nulo = nada informado, e a pendência de hoje continua. Área precisa ser maior que zero; omitidos no arquivo quando nulos.
- Valem em qualquer tipo de laje, mas só a verificação da laje mista os lê por enquanto.

## Consequências

- A frente Normas lê os campos na verificação da laje mista; a tela (Interface A) põe as três caixas no inspetor da laje.
- IFC, CSV e DXF não levam os campos.
