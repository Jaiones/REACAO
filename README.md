# Reação

**PT-BR** · [EN-US](#english)

Software aberto de análise estrutural, inspirado no conceito do Autodesk React Structures (descontinuado). Feito para engenheiros, estudantes e entusiastas, com normas brasileiras e cálculo transparente: cada resultado pode ser conferido.

> **Aviso técnico.** O Reação é uma ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto. Os autores não se responsabilizam pelo uso dos resultados.

## Situação

Versão **v0.1 (Núcleo)** em construção. Já funciona:

- Modelo único 3D de nós e barras (pórtico e treliça espaciais); o modelo plano é o caso particular no plano XZ.
- Barra com torção, giro da seção, deformação por cortante (Timoshenko), trechos rígidos, liberações de força e momento, ligações semirrígidas, empenamento impedido e base elástica de Winkler.
- Apoios fixos, elásticos (molas) e inclinados; recalques.
- Cargas nodais; na barra: uniformes, trapezoidais e parciais (locais, globais ou projetadas), concentradas, momentos concentrados e distribuídos; temperatura e falta de ajuste; peso próprio.
- Barra de seção variável e barras só de tração ou só de compressão.
- Análise estática linear pelo método da rigidez direta.
- Análise de 2ª ordem (P-Delta), flambagem linear e análise modal.
- Dinâmica: espectro de resposta, histórico no tempo (modal e integração direta) e regime harmônico; diafragmas rígidos.
- Não linearidades: grandes deslocamentos (corrotacional, modelo plano e treliças), rótulas plásticas e construção em etapas.
- Protensão por cargas equivalentes e cargas móveis por linhas de influência.
- Arquivo de modelo `.reacao` (JSON) e flambagem lateral com torção de vigas.
- Sólidos (hexaedro e tetraedros), ligações não lineares, histórico no tempo não linear, cabo com catenária, fluência e retração, seções de fibras e cascas em camadas.
- Placas e cascas: quadrilátero e triângulo planos no mesmo modelo das barras, com malha automática de painéis, viga excêntrica sob a laje, tensões nas faces, base elástica que descola e material ortotrópico.
- Deslocamentos, reações, esforços de extremidade e diagramas N, Vy, Vz, T, My e Mz.
- Verificação do modelo (nós coincidentes, barras de comprimento nulo, nós soltos, liberações instáveis, modelo plano, cargas que citam nó, barra, casca ou sólido de outro modelo) e detecção de mecanismos.
- Conferência de equilíbrio global em todo cálculo.
- Validado contra cerca de 300 casos publicados: AFNOR, manuais de verificação do SAP2000 e do Advance Design (GRAITEC), livros de McKenzie, Martha, Hibbeler, Farshad, Pfeil, Logan e Cook e problemas conferidos no Ftool (lista em [docs/benchmarks.md](docs/benchmarks.md)).
- Catálogo de seções e materiais: seções paramétricas (cheias, tubos, laminadas e formadas a frio), 5.258 perfis (Gerdau, ArcelorMittal, Isoeste, Meincol, Aço Cearense e séries das NBR 6355, 15980, 5884 e 15279) cadastrados só por formato e cotas, com todas as propriedades calculadas; aços estruturais e concretos C20 a C90.

O roteiro completo (v0.1 a v1.0) está em [docs/roteiro.md](docs/roteiro.md). As limitações conhecidas e as pendências, classificadas em práticas, médias e pesadas, estão em [docs/limitacoes.md](docs/limitacoes.md).

## Estrutura

```
src/Reacao.Core      Modelo estrutural e verificação do modelo
src/Reacao.Solver    Motores de cálculo (v0.1: análise estática linear de barras, modelo único 3D)
src/Reacao.Catalogs  Seções paramétricas, perfis de catálogo e materiais
src/Reacao.Editor    Documento editável, desfazer/refazer, ponte para o núcleo e cena das vistas (sem interface)
src/Reacao.App       Interface desktop (Avalonia), em construção na v0.2
src/Reacao.OpenSees  Ponte com o OpenSees: exporta, roda, lê e compara (o OpenSees é externo; docs/opensees)
tests/               Testes automáticos e benchmarks de livros
docs/                Convenções, decisões (ADRs), roteiro, benchmarks e limitações
```

## Como compilar e testar

Requer o [.NET 10 SDK](https://dotnet.microsoft.com/download) 10.0.100 ou mais novo (fixado em `global.json`; o mesmo do CI).

```bash
dotnet build
dotnet test
```

Para abrir a interface (em construção na v0.2):

```bash
dotnet run --project src/Reacao.App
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

**Status:** v0.1 (Core) under construction: single 3D frame/truss model (plane models are the XZ-plane special case), Timoshenko shear deformation, rigid end offsets, force and moment end releases, semi-rigid connections, member-level warping restraint, Winkler elastic foundation, fixed, spring and inclined supports, support settlements, nodal, uniform, trapezoidal, partial, point, moment and self-weight loads, linear static analysis (direct stiffness method), displacements, reactions, N/Vy/Vz/T/My/Mz diagrams, model checks, mechanism detection and global equilibrium check; section and material catalog (parametric shapes; 5,258 profiles (Gerdau, ArcelorMittal, Isoeste, Meincol, Aço Cearense and the NBR 6355, 15980, 5884 and 15279 series) stored as shape and dimensions only, with every property computed; structural steels and C20–C90 concretes).

**Known limitations:** see [docs/limitacoes.md](docs/limitacoes.md) (in Portuguese).

**Build:** `dotnet build` and `dotnet test` (.NET 10 SDK 10.0.100 or newer, pinned in `global.json`).

**License:** [AGPL-3.0-or-later](LICENSE). Contributions require accepting the CLA in [CONTRIBUTING.md](CONTRIBUTING.md).
