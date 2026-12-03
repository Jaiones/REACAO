# ADR 0048 — Formato `.reacao` versão 5: motor oficial da análise no projeto

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-02
- Frente: normas, critérios e cargas (dona do formato, ADR 0015), a pedido da interface (issue #55, ao fazer o #46)
- Relacionadas: ADR 0017 (dois motores), ADR 0045 (memorial), ADR 0047 (formato 4)

## Contexto

A ADR 0017 diz que o projeto escolhe o motor oficial (Reação, OpenSees ou Comparação) e que o memorial diz qual motor gerou os números. O núcleo não tinha lugar para essa escolha. Por isso a interface a guardava nas preferências do usuário, e o motor virava uma escolha da máquina, não do projeto.

## Decisões

1. **`AnalysisSettings` no núcleo**, em `StructuralModel.Analysis`: registro imutável, nunca nulo, hoje só com `Engine` (`AnalysisEngine.Reacao`, `OpenSees` ou `Comparison`). O padrão é o Reação. Um registro próprio deixa lugar para outras escolhas de análise do projeto sem mudar o modelo de novo.
2. **Só a escolha do projeto vai para o modelo.** Caminho do Python, versão instalada do OpenSees, aceite dos termos e demais dados da máquina continuam nas preferências do usuário.
3. **Formato 5.**
   - O arquivo grava `"analysis": { "engine": "opensees" }`, com os códigos `reacao`, `opensees` e `comparacao`, os mesmos da issue.
   - O bloco é omitido quando o motor é o padrão. Um projeto com o motor do Reação grava o mesmo JSON de antes, mudando só o número do formato.
   - Código desconhecido é recusado com mensagem (`InvalidDataException`), sem trocar o motor em silêncio.
4. **Migração na leitura.** Arquivos das versões 1 a 4 ficam com o motor do Reação, o padrão da ADR 0017; não há nota, porque não há o que o usuário precise fazer.
5. **Memorial.** `MemorialData` ganha `Analysis` (`MemorialAnalysis`: motor, código e uma frase pronta em PT-BR), para o documento dizer com que motor os números foram obtidos.
6. **Ponte do editor.**
   - `ModelDocument.Analysis` é o do núcleo, e `ModelBridge` o leva nos dois sentidos.
   - O `CoreCopy` não precisa de cópia, porque o tipo é registro; o comentário foi atualizado.
   - `CoreShapeGuardTests` trava a forma de `AnalysisSettings` e a propriedade nova do modelo.
   - Um teste cobre a ida e volta pela ponte e a sequência editar, salvar, desfazer e salvar na sessão, para OpenSees e Comparação.

## Consequências

- Um programa anterior recusa arquivos da versão 5 (regra da ADR 0009).
- A interface pode ler e gravar o motor no documento, com desfazer, e deixar de usar as preferências para isso. Falta o comando de edição, que é da interface, como o `CriteriaEdits.SetProject` dos dados gerais.
- O exemplo embutido `galpao-20x18.reacao` foi regravado no formato 5; só o número do formato mudou.
