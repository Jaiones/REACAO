# Reação

**PT-BR** · [EN-US](#english)

Software aberto de análise estrutural, inspirado no conceito do Autodesk React Structures (descontinuado). Feito para engenheiros, estudantes e entusiastas, com normas brasileiras e cálculo transparente: cada resultado pode ser conferido.

> **Aviso técnico.** O Reação é uma ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto. Os autores não se responsabilizam pelo uso dos resultados.

## Situação

Versão **v0.1 (Núcleo)** em construção. Já funciona:

- Modelo plano de nós e barras (pórtico e treliça), com rótulas nas extremidades das barras.
- Apoios fixos e elásticos (molas) em Ux, Uy e Rz.
- Cargas nodais, distribuídas uniformes (locais, globais ou projetadas), concentradas na barra e peso próprio.
- Análise estática linear pelo método da rigidez direta.
- Deslocamentos, reações, esforços de extremidade e diagramas N, V e M.
- Verificação do modelo (nós coincidentes, barras de comprimento nulo, nós soltos) e detecção de mecanismos.
- Conferência de equilíbrio global em todo cálculo.
- Catálogo de seções e materiais: seções paramétricas (cheias, tubos, laminadas e formadas a frio), 5.258 perfis (Gerdau, ArcelorMittal, Isoeste, Meincol, Aço Cearense e séries das NBR 6355, 15980, 5884 e 15279) cadastrados só por formato e cotas, com todas as propriedades calculadas; aços estruturais e concretos C20 a C90.

O roteiro completo (v0.1 a v1.0) está em [docs/roteiro.md](docs/roteiro.md).

## Estrutura

```
src/Reacao.Core      Modelo estrutural e verificação do modelo
src/Reacao.Solver    Motores de cálculo (v0.1: pórtico plano linear)
src/Reacao.Catalogs  Seções paramétricas, perfis de catálogo e materiais
tests/               Testes automáticos e benchmarks de livros
docs/                Convenções, decisões (ADRs) e roteiro
```

## Como compilar e testar

Requer o [.NET 8 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build
dotnet test
```

## Validação

Todo motor de cálculo entra com testes contra soluções fechadas e exemplos resolvidos de livros (Hibbeler, Martha, Gere). A lista está em [docs/benchmarks.md](docs/benchmarks.md).

## Contribuir

Leia [CONTRIBUTING.md](CONTRIBUTING.md). Contribuições exigem a aceitação do termo de contribuição (CLA) descrito lá.

## Licença

[GNU Affero General Public License v3.0](LICENSE) (AGPL-3.0-or-later).

---

<a name="english"></a>
## English

Open-source structural analysis software, inspired by the concept of the discontinued Autodesk React Structures. Built for engineers, students and enthusiasts, with Brazilian design codes (NBR) and transparent calculations.

> **Technical notice.** Reação is an educational tool under development. Results must be checked by a licensed engineer before any use in design. The authors accept no liability for the use of results.

**Status:** v0.1 (Core) under construction: plane frame/truss model, end releases, fixed and spring supports, nodal, distributed, point and self-weight loads, linear static analysis (direct stiffness method), displacements, reactions, N/V/M diagrams, model checks, mechanism detection and global equilibrium check; section and material catalog (parametric shapes; 5,258 profiles (Gerdau, ArcelorMittal, Isoeste, Meincol, Aço Cearense and the NBR 6355, 15980, 5884 and 15279 series) stored as shape and dimensions only, with every property computed; structural steels and C20–C90 concretes).

**Build:** `dotnet build` and `dotnet test` (.NET 8 SDK).

**License:** [AGPL-3.0-or-later](LICENSE). Contributions require accepting the CLA in [CONTRIBUTING.md](CONTRIBUTING.md).
