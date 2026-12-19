# ADR 0242 — Formato 18: ligações de aço no arquivo

- Situação: aceita (combinada com a frente Ligações; faixa da frente Formato 0240–0249)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0160 (ligações de aço), ADR 0241 (formato 17)

## Contexto

A frente Ligações (8.1, PR #347) criou o modelo da ligação em `Reacao.Connections`: chapa de cisalhamento, duas
cantoneiras e chapa de extremidade, com as partes (chapa, cantoneira, grupo de parafusos, solda de filete) em
números (m, kN/m²) e nomes de material. O núcleo não depende do `Reacao.Connections`, então o arquivo não podia
gravá-las.

## Decisão

1. **Formato 18.**
2. **Os registros vão para o Core** (`Reacao.Core.Model`, arquivo `Model/Connections.cs`), com os mesmos nomes e as
   mesmas validações nos construtores. O `Reacao.Connections` passa a usá-los de lá; o catálogo de materiais das
   ligações (`ConnectionMaterials`) fica no `Reacao.Connections`.
3. **`StructuralModel.Connections`** (e `ModelDocument.Connections`), na ordem de entrada.
4. **`connections` no arquivo**, cada uma com `type` (`shearPlate`, `doubleAngle` ou `endPlate`), `id`, `node`,
   `supportingMember`, `supportedMember`, `face` e as partes do tipo (`plate`, `angles`, `bolts`, `beamBolts`,
   `supportBolts`, `weld`, `flangeWeld`, `webWeld`).
   - No grupo de parafusos, `pitch` e `gauge` nulos e `threadsInShearPlane` verdadeiro (o padrão) são omitidos.
   - A leitura recusa tipo desconhecido, parte que falta, id repetido, nó ou barra inexistente e os valores que a
     validação do núcleo recusa.
   - A gravação deixa de fora a ligação cujo nó ou barra saiu do modelo.
5. **Migração.** Arquivos até o 17 abrem sem ligações.

## Consequências

- A verificação (8.2a) e a tela das ligações leem `StructuralModel.Connections`. O cálculo não muda.
- Apagar uma barra não apaga a ligação no documento; ela só some na gravação. A edição das ligações pela tela decide
  isso quando vier.
- Testes: `Format18Tests` (Codes).
