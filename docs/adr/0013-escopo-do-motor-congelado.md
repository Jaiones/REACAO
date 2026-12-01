# ADR 0013 — Escopo do motor congelado na v0.1

- Situação: aceita
- Data: 2026-12-01

## Contexto

A ADR 0012 atacou as limitações do motor em cinco rodadas (decisões 1 a 87). Cada rodada resolveu os itens médios e
pesados da vez e abriu outros: a fissura fixa trouxe a girante, a girante trouxe o esmagamento, o esmagamento trouxe a
interação tração–compressão e o confinamento. Isso é próprio da não linearidade do material e acontece também nos
programas comerciais, cujos manuais têm as suas listas de limitações; a lista nunca chega a zero.

Comparado aos programas de referência, o motor já cobre o que se usa no projeto corrente (análise linear e de 2ª ordem,
modal e espectral, combinações, flambagem, etapas construtivas, fluência, cascas, ligações não lineares) e, nos sólidos
de concreto com fissura distribuída, entrou no campo dos programas de pesquisa e de análise avançada. O que ainda separa
o Reação de um programa de uso diário não é formulação, e sim interface, dimensionamento pelas normas, memorial,
desempenho em modelos grandes e um manual de verificação amplo.

## Decisões

1. **O escopo do motor de cálculo fica congelado na v0.1.** Nova formulação (elemento, modelo constitutivo, tipo de
   análise) só entra com nova ADR e por um destes motivos:
   - erro ou resultado errado em recurso existente (sempre entra, como pendência prática);
   - necessidade de um módulo do roteiro (dimensionamento NBR 6118 e NBR 8800, interface, memorial, IA);
   - necessidade de um projeto real, registrada no pedido.
2. **A validação continua.** Rodar exemplos e problemas de livro e manuais contra o motor não é ampliar o escopo: o
   banco de validação segue crescendo em toda conversa de módulo, e o que ele achar de errado vira pendência prática.
3. **A lista de limitações se divide em duas.** Em `docs/limitacoes.md`:
   - **Pendências:** o que bloqueia o uso em projeto (as práticas, e o que a validação ou os módulos acharem);
   - **Lista de pesquisa:** os itens médios e pesados de análise avançada, sem prazo e sem bloquear nada. Um item sai
     dela para as pendências só pelos motivos da decisão 1.
4. **O trabalho segue o roteiro.** Próximos passos: revisão e incorporação do PR #3, publicação da v0.1; depois a v0.2
   (interface, cargas, combinações NBR 8681, memorial básico) e a frente de concreto (C1, seções e critérios da
   NBR 6118).

## Consequências

- As conversas de módulo deixam de abrir rodadas de limitações por conta própria; a pergunta passa a ser se o item
  impede um uso previsto no roteiro.
- O motor continua aberto a correções e a validação; o custo de cada nova formulação passa a ser pesado contra o de
  interface e dimensionamento.
- A lista de pesquisa guarda o conhecimento acumulado (o que falta e por quê) para quando um projeto ou um colaborador
  precisar dele.
