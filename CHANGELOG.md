# Versões do Reação

Registro das versões publicadas. O roteiro está em [docs/roteiro.md](docs/roteiro.md).

## V0.1.0 — Núcleo de cálculo (01/12/2026)

Primeira versão: o núcleo de cálculo, sem interface. Para usar, é preciso programar em C# (.NET 8).

> **Aviso técnico.** Ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto.

### O que tem

- **Modelo único 3D:** barras (pórtico e treliça, Timoshenko, liberações, ligações semirrígidas, trechos rígidos, seção variável, só tração ou só compressão, cabos), cascas planas (quadrilátero MITC4 e triângulo) e sólidos (hexaedro e tetraedros). O plano XZ é um caso particular.
- **Apoios e restrições:** fixos, molas, inclinados, recalques, base elástica (com descolamento), diafragma rígido, igualdade de graus de liberdade e corpo rígido.
- **Cargas:** nodais, na barra (uniforme, trapezoidal, parcial, concentrada, momentos), temperatura, deformação imposta, peso próprio, cargas em casca e em sólido, protensão por cargas equivalentes e cargas móveis.
- **Análises:** linear, P-Delta, flambagem, modal, espectro de resposta, histórico no tempo (linear e não linear), regime harmônico, grandes deslocamentos, rótulas plásticas, fibras, cascas em camadas, ligações não lineares, construção em etapas, fluência e retração.
- **Combinações e envoltórias, cortes de esforços, linhas e superfícies de influência.**
- **Catálogo:** 5.258 perfis brasileiros e internacionais cadastrados só por formato e cotas, com as propriedades calculadas; aços e concretos C20 a C90.
- **Arquivo `.reacao`** (JSON versionado), verificação do modelo e conferência de equilíbrio em todo cálculo.

### Validação

819 testes automáticos e cerca de 300 casos publicados (AFNOR, SAP2000, GRAITEC, McKenzie, Martha, Hibbeler, Farshad, Pfeil, Logan, Cook e Ftool). Lista em `docs/benchmarks.md`; limitações em `docs/limitacoes.md`.

### O que não tem

Interface gráfica, normas (combinações da NBR 8681, NBR 6120, 6123 etc.) e dimensionamento. Ficam para a v0.2 em diante (`docs/roteiro.md`).
