# Ponte OpenSees (`Reacao.OpenSees`)

Dois motores e três modos (ADR 0017 e ADR 0080): **Reação** (motor próprio, padrão), **OpenSees** (o mesmo modelo
resolvido no OpenSees) e **Comparação** (os dois lado a lado, com as diferenças explicadas).

| Documento | Conteúdo |
| --- | --- |
| [correspondencia.md](correspondencia.md) | Tabela pública do que o exportador traduz, com que comando do OpenSees, e do que bloqueia |
| [diferencas-de-formulacao.md](diferencas-de-formulacao.md) | Catálogo das diferenças de formulação conhecidas, com explicação e referência |
| [diagnosticos.md](diagnosticos.md) | Códigos de erro e de aviso da ponte, em PT-BR e EN-US |

## O OpenSees é externo

O OpenSees tem direitos da Universidade da Califórnia e licença própria, incompatível com a AGPL do Reação
(https://opensees.berkeley.edu/OpenSees/copyright.php). Por isso:

- nada do OpenSees está neste repositório, no build nem no instalador: nem código, nem binário, nem submódulo, nem
  pacote (o teste `Nada_do_OpenSees_entra_no_projeto` confere);
- quem instala é o usuário. O Reação mostra os termos de uso (o endereço oficial, um resumo com palavras próprias e
  o texto oficial baixado na hora) e, só depois do aceite, roda `python -m pip install --upgrade openseespy` na
  máquina do usuário. O texto da licença não é copiado para o repositório;
- o Reação gera um script Python, roda o Python do usuário como processo separado e lê um arquivo JSON. Não há
  ligação de código entre os dois programas;
- o uso do OpenSees em projetos pagos pode exigir licença da Universidade da Califórnia. O Reação não concede direito
  algum sobre o OpenSees.

## As peças

| Peça | Tipo | O que faz |
| --- | --- | --- |
| Localizador | `OpenSeesLocator` | Acha o Python (`REACAO_OPENSEES_PYTHON`, `python3`, `python`, `py -3`) e o OpenSeesPy, informa as versões e consulta no PyPI se há versão nova. Confere a versão de um executável do OpenSees (Tcl) indicado. |
| Termos e instalação | `OpenSeesLicense`, `OpenSeesInstaller` | Mostra os termos; instala ou atualiza só com o aceite (`TermsAcceptance`). |
| Exportador | `OpenSeesExporter` | Modelo → script Python determinístico. O que não tem equivalente bloqueia o modo OpenSees, com a lista do que faltou. |
| Executor | `OpenSeesRunner` | Processo separado, tempo limite (padrão 10 min), cancelamento, captura da saída e dos erros. |
| Leitor | `OpenSeesResultReader` | JSON → resultados nas grandezas, eixos e sinais do Reação. |
| Comparador | `EngineComparer` | Diferença absoluta e relativa por grandeza, tolerância configurável, maiores desvios. |
| Catálogo | `FormulationCatalog` | Diferenças de formulação conhecidas, com explicação e referência. |
| Verificação cruzada | `CrossCheck` | Dados da seção "Verificação cruzada" do memorial (ADR 0019). |
| Entrada única | `OpenSeesBridge` | `RunAsync` (modo OpenSees) e `CompareAsync` (modo Comparação). |

Uso, em resumo:

```csharp
var located = await OpenSeesLocator.LocateAsync();                 // Python + OpenSeesPy + versões
var analyses = new EngineAnalysis[] { new StaticAnalysis(caso), new ModalRequest(6, opcoesDeMassa) };
var (comparacao, reacao, opensees) = await OpenSeesBridge.CompareAsync(modelo, analyses, located.Installation!);
var secao = CrossCheck.From(comparacao);                           // dados para o memorial
```

## O que esta versão resolve

- **Modelos de barras**, planos e espaciais: pórtico, treliça, rótulas de flexão, ligações semirrígidas de flexão,
  trechos rígidos, giro de seção, fatores de rigidez, deformação por cortante, apoios, molas, recalques, diafragma
  rígido, igualdade de graus de liberdade e corpo rígido.
- **Cargas:** nodais, peso próprio, uniforme (com carga projetada), uniforme em trecho e concentrada.
- **Análises:** estática linear, 2ª ordem (P-Delta) e modal (massa das barras concentrada ou consistente e massas
  nos nós).
- **Ficam bloqueados** (com a lista no diagnóstico): cascas, sólidos, flambagem linear e o que mais está em
  [correspondencia.md](correspondencia.md).

## Testes e versão conferida

- Testes que precisam do OpenSeesPy: categoria `OpenSees`. Sem o OpenSeesPy na máquina, são **pulados**; os demais
  rodam sempre. Com `REACAO_OPENSEES_OBRIGATORIO=1`, a falta do OpenSeesPy vira falha.
- `dotnet test --filter "Category=OpenSees"` roda só eles; `--filter "Category!=OpenSees"` roda os outros.
- O job semanal `.github/workflows/opensees-semanal.yml` instala o OpenSeesPy mais recente do PyPI e roda a categoria
  `OpenSees`, que inclui os dez pórticos SMF de Elkady e Lignos e os exemplos de Gu e Huang. Se falhar, abre um issue.
- **Última versão conferida:** OpenSeesPy 3.8.0.0 (OpenSees 3.8.0), Python 3.13, em 02/12/2026.

## O que a validação da ponte achou

No OpenSeesPy 3.8 (por isso bloqueados na exportação):

- carga trapezoidal ou triangular na barra elástica espacial: os valores finais são aceitos e ignorados;
- carga concentrada ou parcial em barra elástica com liberação (`-releasey`, `-releasez`): os momentos de
  engastamento não são liberados e os esforços de extremidade saem errados (a carga uniforme sai certa);
- carga concentrada na barra de Timoshenko (`ElasticTimoshenkoBeam`): ignorada, com aviso só na saída de erro;
- restrições encadeadas (nó dependente de um nó que também depende de outro) com o tratamento `Transformation`:
  inexatas; e o tratamento por multiplicadores de Lagrange não serve à análise modal;
- o elemento formulado em forças só leva a carga de barra ao equilíbrio na segunda iteração: a análise linear
  roda com Newton;
- massa consistente da barra espacial: a inércia de torção se comporta como ρ·J (constante de torção) e não como
  ρ·(Iy + Iz) (momento polar). Em tubo circular coincide com o Reação; em perfil aberto os modos de torção das barras
  mudam de lugar. É diferença de formulação (catálogo, `massa`), não bloqueio.

No Reação (issue para a frente do motor): mola de ponta dez ordens de grandeza mais rígida que E·I/L da barra perde
precisão na condensação (4·10⁻⁶ no 1º período do pórtico SMF2CG; teste
`SMF_molas_muito_rigidas_na_condensacao`).
