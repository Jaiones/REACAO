# Diagnósticos da ponte OpenSees

Erros e avisos da ponte saem no formato de diagnóstico do núcleo (`Reacao.Core.Diagnostics.Diagnostic`, ver
[../diagnosticos.md](../diagnosticos.md)): código estável, argumentos por nome, elementos a apontar e o texto em
português como reserva. As frases estão em `BridgeDiagnostics.Templates`; `BridgeDiagnostics.Text(d, "en")` devolve a
frase em inglês. O teste `CatalogAndDocsTests.Codigos_documentados` confere que todo código do projeto está aqui, que
todo código daqui existe e que as frases são as mesmas.

Os diagnósticos do motor próprio (por exemplo, o mecanismo) e os erros do verificador do modelo aparecem junto, com
os códigos de sempre. Onde o diagnóstico vem:

| Origem | Onde chega |
| --- | --- |
| Localização, PyPI, instalação | `LocateResult.Diagnostics`, `UpdateCheck.Diagnostics`, `InstallResult.Diagnostics` |
| Exportação bloqueada | `ExportResult.Blocking` (um bloqueio geral e um diagnóstico por recurso, com os elementos) |
| Avisos da exportação | `ExportResult.Notes` |
| Execução e leitura | `OpenSeesRunOutput.Diagnostics`, `EngineResults.Diagnostics` |
| Comparação | `ComparisonReport.Diagnostics` (reúne os dos dois motores e os da comparação) |

| Código | Argumentos | PT-BR | EN-US |
|---|---|---|---|
| `OPENSEES_PYTHON_NAO_ENCONTRADO` | — | Python não encontrado. Instale o Python 3 ou indique o caminho do executável. | Python not found. Install Python 3 or set the path to its executable. |
| `OPENSEES_NAO_INSTALADO` | `python` | O OpenSeesPy não está instalado no Python {python}. | OpenSeesPy is not installed in Python {python}. |
| `OPENSEES_IMPORTACAO_FALHOU` | `erro` | O OpenSeesPy está instalado, mas não carrega: {erro} | OpenSeesPy is installed but fails to load: {erro} |
| `OPENSEES_VERSAO_NOVA` | `nova`, `instalada` | Há uma versão mais nova do OpenSeesPy no PyPI: {nova} (instalada: {instalada}). | A newer OpenSeesPy is available on PyPI: {nova} (installed: {instalada}). |
| `OPENSEES_PYPI_INDISPONIVEL` | `erro` | Não foi possível consultar a versão mais recente do OpenSeesPy no PyPI: {erro} | Could not check the latest OpenSeesPy version on PyPI: {erro} |
| `OPENSEES_TERMOS_NAO_ACEITOS` | — | A instalação do OpenSees só começa depois do aceite dos termos de uso do OpenSees. | OpenSees is only installed after its terms of use are accepted. |
| `OPENSEES_INSTALACAO_FALHOU` | `codigo`, `saida` | A instalação do OpenSeesPy falhou (código {codigo}): {saida} | OpenSeesPy installation failed (exit code {codigo}): {saida} |
| `OPENSEES_INSTALACAO_SO_PYTHON` | — | A instalação automática vale só para o OpenSeesPy; o executável do OpenSees (Tcl) é instalado pelo usuário. | Automatic installation applies only to OpenSeesPy; the OpenSees (Tcl) executable is installed by the user. |
| `OPENSEES_EXECUTAVEL_NAO_ENCONTRADO` | `caminho` | O executável do OpenSees indicado não foi encontrado ou não respondeu: {caminho} | The given OpenSees executable was not found or did not answer: {caminho} |
| `OPENSEES_SEM_EQUIVALENTE` | `recurso`, `motivo` | Sem equivalente no OpenSees: {recurso}. {motivo} | No OpenSees equivalent: {recurso}. {motivo} |
| `OPENSEES_MODO_BLOQUEADO` | `quantidade` | O modo OpenSees está bloqueado para este modelo: {quantidade} recurso(s) sem equivalente. | OpenSees mode is blocked for this model: {quantidade} feature(s) without an equivalent. |
| `OPENSEES_ROTACOES_TRAVADAS` | `nos` | Rotações sem rigidez travadas no script do OpenSees, como o Reação faz, nos nós: {nos}. | Rotations without stiffness were locked in the OpenSees script, as Reação does, at nodes: {nos}. |
| `OPENSEES_PLANO_EM_3D` | — | Modelo plano exportado como espacial, com Uy, Rx e Rz impedidos em todos os nós; as propriedades fora do plano que faltam recebem valores que não influem no resultado. | Plane model exported as a space model with Uy, Rx and Rz restrained at every node; missing out-of-plane properties get values that do not affect the results. |
| `OPENSEES_APOIO_INCLINADO_PENALIDADE` | `nos`, `rigidez`, `fator` | Apoio inclinado nos nós {nos} representado por molas de rigidez {rigidez} nos eixos do apoio (penalidade, {fator} vezes a maior rigidez de referência do modelo): o resultado difere do apoio exato na ordem de 1/{fator}. | Inclined support at nodes {nos} represented by springs of stiffness {rigidez} in the support axes (penalty, {fator} times the largest reference stiffness of the model): results differ from the exact support by about 1/{fator}. |
| `OPENSEES_LIGACAO_PENALIDADE` | `barras`, `fator` | Ligações de ponta das barras {barras} (força normal, cortante ou torção liberada ou com mola, ou rótula com mola) representadas por nó duplicado e molas nos eixos da barra; os graus rígidos têm penalidade de {fator} vezes a maior rigidez de referência: o resultado difere da ligação exata na ordem de 10⁻⁸. | End connections of members {barras} (axial, shear or torsion released or with a spring, or a hinge with a spring) represented by a duplicated node and springs in the member axes; rigid degrees use a penalty of {fator} times the largest reference stiffness: results differ from the exact connection by about 1e-8. |
| `OPENSEES_TEMPO_ESGOTADO` | `segundos` | O OpenSees passou do tempo limite de {segundos} s e foi interrompido. | OpenSees exceeded the {segundos} s time limit and was stopped. |
| `OPENSEES_CANCELADO` | — | A execução do OpenSees foi cancelada. | The OpenSees run was canceled. |
| `OPENSEES_PROCESSO_FALHOU` | `codigo`, `saida` | O processo do OpenSees terminou com erro (código {codigo}): {saida} | The OpenSees process ended with an error (exit code {codigo}): {saida} |
| `OPENSEES_RESULTADO_AUSENTE` | — | O OpenSees terminou sem gravar o arquivo de resultados. | OpenSees finished without writing the results file. |
| `OPENSEES_RESULTADO_INVALIDO` | `detalhe` | O arquivo de resultados do OpenSees não pôde ser lido: {detalhe} | The OpenSees results file could not be read: {detalhe} |
| `OPENSEES_ANALISE_FALHOU` | `analise`, `detalhe` | O OpenSees não concluiu a análise "{analise}": {detalhe} | OpenSees did not complete analysis "{analise}": {detalhe} |
| `OPENSEES_AUTOVALORES_SOLVER_COMPLETO` | `analise` | Análise modal "{analise}": o solver de autovalores padrão do OpenSees não atendeu ao número de modos pedido e foi usado o solver completo (mais lento). | Modal analysis "{analise}": the default OpenSees eigensolver could not deliver the requested modes; the full solver (slower) was used. |
| `OPENSEES_MATRIZ_PRECISAO_REDUZIDA` | `analise` | Flambagem "{analise}": o executável do OpenSees não devolveu as matrizes com todos os algarismos (printA -ret); os fatores foram calculados das matrizes gravadas em arquivo, com a precisão que o programa gravou, e com a rigidez geométrica só da corda (P-Δ), sem o P-δ dentro da barra. | Buckling "{analise}": the OpenSees executable did not return the matrices with full precision (printA -ret); factors were computed from the matrices written to file, with the precision the program wrote, and with chord-only geometric stiffness (P-Δ), without P-δ within members. |
| `OPENSEES_MENSAGENS` | `saida` | O OpenSees escreveu mensagens durante a execução; confira se alguma afeta o resultado: {saida} | OpenSees wrote messages during the run; check whether any affects the results: {saida} |
| `OPENSEES_VERSAO_DIFERENTE` | `rodou`, `localizado` | O OpenSees que rodou ({rodou}) não é o que foi localizado ({localizado}). | The OpenSees that ran ({rodou}) is not the one that was located ({localizado}). |
| `OPENSEES_VERSAO_ANTIGA` | `rodou`, `validada` | O OpenSees que rodou ({rodou}) é anterior à versão validada ({validada}). Versões antigas podem errar sem avisar (a 3.4 aplica a carga de um trecho na barra inteira): atualize antes de confiar na comparação. | The OpenSees that ran ({rodou}) is older than the validated version ({validada}). Old versions may be silently wrong (3.4 applies a partial member load to the whole member): update before trusting the comparison. |
| `COMPARACAO_FORA_DA_TOLERANCIA` | `grandeza`, `analise`, `quantidade`, `maior` | {grandeza} em "{analise}": {quantidade} valor(es) fora da tolerância; maior diferença relativa {maior}. | {grandeza} in "{analise}": {quantidade} value(s) out of tolerance; largest relative difference {maior}. |
| `COMPARACAO_NAO_COMPARADO` | `analise`, `motivo` | Não comparado em "{analise}": {motivo} | Not compared in "{analise}": {motivo} |
| `COMPARACAO_MODOS_REPETIDOS` | `modos`, `analise` | Modos {modos} de "{analise}" têm períodos repetidos: as formas não foram comparadas uma a uma. | Modes {modos} of "{analise}" have repeated periods: shapes were not compared one by one. |

Argumentos e elementos:

- `recurso` e `motivo` (texto em português) dizem o que não tem equivalente e por quê; os elementos do diagnóstico
  são as barras, cascas, sólidos, nós ou apoios envolvidos. A lista dos recursos está em
  [correspondencia.md](correspondencia.md).
- `nos` e `modos` são listas de inteiros; os nós também vêm como elementos. `rigidez` e `fator` (apoio inclinado)
  são números: a rigidez das molas de penalidade e quantas vezes ela é maior que a maior rigidez de referência.
- `saida` e `detalhe` trazem o texto do OpenSees ou do Python, como veio.
- `grandeza` é o nome da grandeza comparada em português; `maior` é a maior diferença relativa.
