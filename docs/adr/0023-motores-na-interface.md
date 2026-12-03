# ADR 0023 — Motores de cálculo na interface: seletor, OpenSees e comparação

- Situação: aceita; a decisão 7 foi revista com o formato 5 (ADR 0048): o motor está no documento
- Data: 02/12/2026
- Frente: Interface (Reacao.App)
- Relacionadas: ADR 0017 (dois motores), ADR 0080 (ponte OpenSees), issue #46, issue #48 (`AnalysisResult.FromEngine`), issue #55

## Contexto

A ponte com o OpenSees (`Reacao.OpenSees`, PR #45) entrega a localização e a instalação do OpenSeesPy, a execução, a leitura dos resultados e a comparação. O #48 acrescentou `AnalysisResult.FromEngine`, que monta um resultado do motor a partir dos deslocamentos, das reações e dos esforços de extremidade de outro motor. O #46 pede à interface o seletor de motor, o painel do OpenSees, os resultados nas vistas e a tela de comparação.

## Decisão

1. **O `Reacao.Editor` passa a referenciar o `Reacao.OpenSees`.** O caminho até a tela fica fora das views e é testável (`Results/EngineRuns.cs`). A execução entra por um delegado, para que os testes usem um dublê. Na interface, o delegado é um serviço (`IOpenSeesService`) que chama a ponte.
2. **O mesmo pedido nos dois motores.** A interface pede uma análise estática linear para cada caso e para cada combinação; a combinação vai como um caso com as cargas somadas (`LoadCase.FromCombination`). A verificação do modelo é a mesma do modo Reação (`AnalysisRunner.Prepare`). Um modelo inválido não chega ao OpenSees.
3. **Os resultados do OpenSees viram um `ResultSet` comum** por `AnalysisResult.FromEngine`, com a envoltória das combinações. Deformada, reações, diagramas, sondas e extremos funcionam sem código novo nas vistas. O `ResultSet` passa a dizer o motor que gerou os números, e a barra de status mostra o motor com a versão.
4. **Comparação: as vistas mostram o Reação**, que é a referência. O relatório vai para um documento próprio:
   - os dois motores com as versões;
   - o veredito;
   - o quadro por grandeza e análise;
   - os maiores desvios, que selecionam o elemento ao clicar;
   - a tolerância padrão e a de cada grandeza, que comparam de novo sem rodar os motores (`EngineComparer.Compare`);
   - as diferenças de formulação que se aplicam ("Por que difere?").

   Os diagnósticos da ponte e da comparação vão para o painel Mensagens, com o texto da tabela da ponte no idioma da tela (`BridgeDiagnostics.Text`).
5. **Modo bloqueado.** Quando a exportação recusa o modelo, não há resultados do OpenSees. A tela lista cada recurso sem equivalente, como erro e com os elementos a selecionar. Na comparação, as vistas continuam com o Reação.
6. **Instalação só depois do aceite.** O botão "Instalar ou atualizar" busca os termos e mostra três coisas: o resumo, o endereço oficial e, havendo rede, o texto oficial. Só o botão "Li e aceito" cria o `TermsAcceptance` com os termos mostrados e chama o pip. Recusar não instala nada.
7. **O motor é do projeto** (revisto com o formato 5, ADR 0048, issue #55). O seletor troca `ModelDocument.Analysis.Engine` por uma edição com desfazer (`CriteriaEdits.SetEngine`); abrir, desfazer e refazer atualizam o seletor sem criar outra edição, e o Calcular usa o motor do documento. O caminho do Python continua nas preferências, porque é da máquina. *Até o formato 5, o motor ficava nas preferências.*

## Consequências

- O F5 calcula pelo motor escolhido. Sem o OpenSees pronto, nada roda: a tela abre o documento Motores de cálculo com a situação da instalação.
- O cancelamento do Calcular vale para os três modos; no OpenSees, ele encerra o processo (ADR 0080, decisão 9).
- Modal, P-Delta e flambagem pela ponte entram quando essas análises tiverem botão na interface.
