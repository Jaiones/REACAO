# Reação

**PT-BR** · [EN-US](#english)

Software aberto de análise estrutural, inspirado no conceito do Autodesk React Structures (descontinuado). Feito para engenheiros, estudantes e entusiastas, com normas brasileiras e cálculo transparente: cada resultado pode ser conferido.

> **Aviso técnico.** O Reação é uma ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto. Os autores não se responsabilizam pelo uso dos resultados.

## Situação

No `main`, ainda sem versão publicada, já estão a verificação do aço e a estabilidade global (v0.4), o vento da NBR 6123:2023 e o sismo da NBR 15421, o concreto da NBR 6118:2023, os módulos de Ligações e de Fundações em janela própria e a ponte OpenFOAM; o resumo está no [CHANGELOG](CHANGELOG.md).

Versão **v0.3 (IA no lançamento)** publicada (`V0.3.0`). Já funciona:

**Assistente de IA (v0.3)**

- Servidor MCP (`Reacao.Mcp`) para o Claude Desktop e outros clientes: lê o modelo, os casos, as combinações, os resultados e a verificação.
- O assistente só propõe: nós, barras, apoios, cargas, seções (inclusive compostas) e pórticos gerados chegam como proposta no painel "Propostas do assistente", e só entram no modelo depois da sua aprovação, como um passo do desfazer. A IA nunca produz número de engenharia: quem calcula é o motor.
- Texto e voz pelo cliente de IA; croqui ou planta lidos da máscara DWG, DXF ou PDF; análise da proposta antes de aprovar; scripts em Python pelo mesmo canal. Guia em [docs/mcp.md](docs/mcp.md).

**Interface (v0.2 e v0.3)**

- Programa desktop em Avalonia (Windows, Linux e macOS), em PT-BR e EN-US, com faixa de abas pelo fluxo de trabalho, painéis acopláveis, temas claro e escuro e busca de comandos (Ctrl+K).
- Abrir e salvar `.reacao`, desfazer e refazer, exemplo de galpão embutido.
- Vista 3D com os perfis do catálogo, planta, elevação, cortes, várias vistas e cubo de vista.
- Seleção, snap, grade, eixos e níveis; criar e editar nós, barras, apoios e cargas; mover, copiar, espelhar, matriz e medir.
- Inspetor, propriedades com edição em lote, tabelas editáveis, catálogo de perfis e cadastro de perfis do usuário.
- Calcular (F5) e ver deformada, reações e diagramas por caso, combinação ou envoltória; mensagens da verificação apontando o elemento na tela.
- Dois motores: o Reação e o OpenSees (instalado pelo usuário), com comparação lado a lado e o motor oficial gravado no projeto.

**Normas, critérios e cargas (v0.2)**

- Natureza, ocorrência e grupos dos casos de carga; geração das combinações da NBR 8681:2025 (ELU e ELS).
- Coeficientes γ e ψ e cargas da NBR 6120:2019 como dados, cada valor com o item e a tabela de origem.
- Imperfeições globais como casos de carga, perfis de critérios em três níveis com aviso de desvio da norma, importação de cargas por CSV e dados do memorial.

**Núcleo de cálculo (v0.1)**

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
- Catálogo de seções e materiais, com o contorno real de cada perfil: seções paramétricas (cheias, tubos, laminadas e formadas a frio), 5.258 perfis (Gerdau, ArcelorMittal, Isoeste, Meincol, Aço Cearense e séries das NBR 6355, 15980, 5884 e 15279) cadastrados só por formato e cotas, com todas as propriedades calculadas; aços estruturais e concretos C20 a C90.

O roteiro completo (v0.1 a v1.0) está em [docs/roteiro.md](docs/roteiro.md). As limitações conhecidas e as pendências, classificadas em práticas, médias e pesadas, estão em [docs/limitacoes.md](docs/limitacoes.md).

## Estrutura

```
src/Reacao.Core      Modelo estrutural, arquivo .reacao e verificação do modelo
src/Reacao.Solver    Motor de cálculo: análises lineares, dinâmicas e não lineares no modelo único 3D
src/Reacao.Catalogs  Seções paramétricas, perfis de catálogo (com contorno) e materiais
src/Reacao.Codes     Normas plugáveis: natureza das ações, combinações NBR 8681, cargas NBR 6120, critérios
src/Reacao.Editor    Documento editável, desfazer/refazer, ponte para o núcleo e cena das vistas (sem interface)
src/Reacao.App       Interface desktop (Avalonia)
src/Reacao.OpenSees  Ponte com o OpenSees: exporta, roda, lê e compara (o OpenSees é externo; docs/opensees)
tests/               Testes automáticos e benchmarks de livros
docs/                Convenções, decisões (ADRs), roteiro, benchmarks, limitações, normas e OpenSees
```

## Como compilar e testar

Requer o [.NET 10 SDK](https://dotnet.microsoft.com/download) 10.0.100 ou mais novo (fixado em `global.json`; o mesmo do CI).

```bash
dotnet build
dotnet test
```

Para abrir a interface:

```bash
dotnet run --project src/Reacao.App
```

Os instaladores para Windows e macOS, e como gerá-los, estão em [docs/instaladores.md](docs/instaladores.md).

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

**Status:** v0.3 (AI-assisted modelling) released (`V0.3.0`): an MCP server lets an AI client read the model and propose changes that enter the model only after the user approves them on screen. Desktop application (Avalonia, PT-BR and EN-US) with 3D view of catalog profiles, plan, elevation and sections, selection and editing tools, undo/redo, tables, analysis with deformed shape, reactions and diagrams by load case, combination or envelope, and model checks pointing at the elements; two analysis engines (Reação and a user-installed OpenSees) with side-by-side comparison; load nature and groups, NBR 8681:2025 load combinations (ULS and SLS), NBR 6120:2019 loads as data with their source, global imperfections, design-criteria profiles and CSV load import. Calculation core (v0.1): single 3D frame/truss model (plane models are the XZ-plane special case), Timoshenko shear deformation, rigid end offsets, force and moment end releases, semi-rigid connections, member-level warping restraint, Winkler elastic foundation, fixed, spring and inclined supports, support settlements, nodal, uniform, trapezoidal, partial, point, moment and self-weight loads, linear static analysis (direct stiffness method), displacements, reactions, N/Vy/Vz/T/My/Mz diagrams, model checks, mechanism detection and global equilibrium check; section and material catalog (parametric shapes; 5,258 profiles (Gerdau, ArcelorMittal, Isoeste, Meincol, Aço Cearense and the NBR 6355, 15980, 5884 and 15279 series) stored as shape and dimensions only, with every property computed; structural steels and C20–C90 concretes).

**Known limitations:** see [docs/limitacoes.md](docs/limitacoes.md) (in Portuguese).

**Build:** `dotnet build` and `dotnet test` (.NET 10 SDK 10.0.100 or newer, pinned in `global.json`).

**License:** [AGPL-3.0-or-later](LICENSE). Contributions require accepting the CLA in [CONTRIBUTING.md](CONTRIBUTING.md).
