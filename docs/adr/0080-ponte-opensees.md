# ADR 0080 — Ponte OpenSees: como o modelo é exportado, rodado, lido e comparado

- **Situação:** proposta (aguarda revisão do João)
- **Data:** 02/12/2026
- **Frente:** Ponte OpenSees (v0.2); implementa a ADR 0017

## Contexto

A ADR 0017 decidiu os dois motores, os três modos e que o OpenSees fica fora do repositório. Faltava decidir como
fazer. As escolhas abaixo saíram de experimentos com o OpenSeesPy 3.8.0.0 e estão cobertas por testes que resolvem o
mesmo modelo nos dois motores (`tests/Reacao.OpenSees.Tests`). Fatos que pesaram:

- `AnalysisResult` tem construtor interno: a ponte não consegue devolver os resultados do OpenSees nesse tipo sem
  mexer no `Reacao.Solver`, que está congelado (ADR 0016).
- O tratamento `Transformation` do OpenSees aceita uma restrição por nó dependente e erra em cadeias (nó dependente de
  um nó que também depende de outro); os multiplicadores de Lagrange não servem à análise modal (`eigen` devolve
  valores sem sentido). A forma usual de pôr uma mola de ponta no OpenSees (nó duplicado, `zeroLength` e `equalDOF`)
  cria exatamente essas cadeias quando o nó já está preso a um piso: é o caso dos pórticos SMF.
- No OpenSeesPy 3.8, algumas cargas de barra são aceitas e ignoradas ou tratadas pela metade (lista em
  `docs/opensees/README.md`).

## Decisões

1. **Projeto `Reacao.OpenSees`**, dependente só de `Reacao.Core` e `Reacao.Solver`, sem nenhuma referência a pacote.
   Entrada única: `OpenSeesBridge.RunAsync` (modo OpenSees) e `OpenSeesBridge.CompareAsync` (modo Comparação).

2. **Resultados em tipos próprios, com os registros públicos do motor.** `EngineResults` leva `NodeDisplacement`,
   `SupportReaction` e `MemberEndForces` do `Reacao.Solver`, períodos, formas e fatores, sempre com o `EngineInfo` do
   motor (nome e versão). O `ReacaoEngine` põe os resultados do motor próprio na mesma forma. Diagramas ao longo da
   barra e demais consultas do `AnalysisResult` ficam para depois de um issue ao motor.

3. **O modelo vai sempre como espacial**, com os eixos globais e locais do Reação (o vetor do plano x–z do
   `geomTransf` é o z local da barra). O modelo plano é o caso particular com Uy, Rx e Rz impedidos. Um caminho só,
   sem troca de sinais na leitura.

4. **Tabela de correspondência pública e bloqueio** (`docs/opensees/correspondencia.md`). O que não tem equivalente
   exato bloqueia o modo OpenSees com a lista do que faltou. Entram também na lista os casos em que o OpenSees aceita o
   comando e dá resultado diferente do pedido. Um teste confere que a tabela cita os comandos que o exportador gera.

5. **Ligação semirrígida por elemento formulado em forças**, com um ponto de integração na ponta que só tem a
   flexibilidade da mola. É exata, não cria nó nem restrição e por isso convive com as igualdades de piso.

6. **Restrições pelo tratamento `Transformation`**, sem cadeias: nó dependente de duas restrições ou restrição
   encadeada bloqueia.

7. **Esforços de extremidade lidos do `globalForce`** e levados aos eixos locais da barra indeformada, no fim do
   trecho rígido. É a convenção do Reação também em 2ª ordem (o `localForce` do OpenSees com a transformação `PDelta`
   dá o cortante na corda deformada). **Reações só nos graus fixos do apoio**, mais a força das molas.

8. **Newton em toda análise estática**, com tolerância de 10⁻¹² do tamanho do modelo: o elemento formulado em forças
   só equilibra a carga de barra depois da primeira atualização de estado.

9. **Processo separado, um arquivo de script e um de resultados** (JSON). Tempo limite de 10 minutos por padrão,
   cancelamento que mata a árvore do processo, erro de uma análise que não derruba as outras e a saída de erro do
   OpenSees levada aos diagnósticos (`OPENSEES_MENSAGENS`), porque é lá que ele avisa o que ignorou.

10. **Diagnósticos no formato do núcleo, com tabela própria** (`docs/opensees/diagnosticos.md`), fora de
    `docs/diagnosticos.md`, que o teste do motor confere contra `Reacao.Core` e `Reacao.Solver`.

11. **Comparação por grandeza e por análise.** A diferença relativa que a tolerância julga é em relação ao maior valor
    da grandeza naquela análise (padrão 10⁻⁶, configurável por grandeza); a diferença relativa ao próprio valor também
    é informada. Formas de modo pelo MAC; modos de período repetido não são comparados um a um. Só se compara o que os
    dois motores resolveram.

12. **Catálogo das diferenças de formulação no código** (`FormulationCatalog`) e em
    `docs/opensees/diferencas-de-formulacao.md`. Referências com identificador estável; as que não foram conferidas no
    exemplar ficam marcadas (`Verified = false`) e sem página, em vez de página inventada.

13. **Termos de uso sem copiar a licença.** O repositório guarda o endereço oficial e um resumo com palavras próprias;
    o texto oficial é baixado na hora para a tela. O instalador só roda o `pip` com um `TermsAcceptance`, que só
    nasce de `OpenSeesLicense.Accept`.

14. **Executável do OpenSees (Tcl): só a versão, por ora.** O localizador confere o executável indicado e lê a
    versão; rodar modelos por ele pede um segundo gerador de script (Tcl) e fica para depois
    (`OPENSEES_EXECUTAVEL_SEM_EXECUCAO`). Não foi testado com um executável real.

15. **Testes em duas categorias.** `Category=OpenSees` precisa do OpenSeesPy e é pulada sem ele; o resto roda sempre.
    O job semanal `opensees-semanal.yml` instala a versão mais recente, exige a categoria
    (`REACAO_OPENSEES_OBRIGATORIO=1`) e abre issue se falhar.

16. **Dados da "Verificação cruzada"** (`CrossCheck.From`): motores e versões, tolerância, quadro por grandeza, maiores
    desvios, explicações e bibliografia, com identificadores estáveis (`opensees.comparacao.*`, `opensees.diferenca.*`)
    para a trilha de cálculo da ADR 0019.

## Fora desta entrega

Cascas e sólidos; flambagem linear no OpenSees (ele não tem a análise; uma saída é extrair K e Kg do OpenSees e
resolver o autovalor fora, a avaliar); espectro, histórico no tempo, fibras e etapas; execução pelo executável Tcl;
apoio inclinado; rótula com carga concentrada (pede o caminho do nó duplicado, onde não houver restrição no nó).
Situação de cada item em `docs/limitacoes.md`.

## Consequências

- A interface chama `OpenSeesLocator`, `OpenSeesLicense`/`OpenSeesInstaller` e `OpenSeesBridge`; o seletor de motor e a
  tela de comparação vão por issue à frente de interface.
- A comparação passa a achar erros que nenhum motor acusa sozinho. Nesta entrega achou limites do OpenSeesPy 3.8 (lista
  em `docs/opensees/README.md`) e um do Reação (mola de ponta muito rígida na condensação; issue para a frente do motor).
- Cada versão nova do OpenSeesPy é conferida pelo job semanal; a tabela de correspondência registra a versão testada.
