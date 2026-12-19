# ADR 0131 — Fundações como módulo auxiliar, como o de ligações

- **Situação:** aceita (diretriz do João, 19/12/2026)
- **Data:** 2026-12-19
- **Frente:** Concreto (faixa 0130–0149)

## Contexto

As verificações de fundação já estão em `Reacao.Codes/Concrete/Foundations` (PRs #346 e #360): sapata rígida, pressão no solo com e sem descolamento, tirantes, blocos por Blévot e reações das estacas com momento. Elas recebem números e devolvem números, sem modelo da fundação. Uma fundação tem muitas configurações próprias: tipo e geometria, solo, estacas, arranque, cotas, combinações de serviço e de ELU. Também tem itens de modelagem que o modelo de barras e cascas não tem. Em 19/12/2026 o João definiu que as fundações serão um módulo auxiliar, como o de ligações (ADR 0160).

## Decisão

1. **Módulo auxiliar em janela própria.** As fundações abrem numa janela separada do Reação, com configurações e ferramentas de modelagem específicas, como o módulo de ligações. O App só ganha o comando que abre a janela e mostra os resultados.
2. **Projeto próprio no futuro**, `Reacao.Foundations`, no molde do `Reacao.Connections`:
   - depende de `Reacao.Core` e `Reacao.Codes`, e nenhum deles depende dele;
   - não tem interface; a janela fica no App;
   - guarda o modelo da fundação em memória (sapata isolada, bloco sobre estacas e, mais tarde, sapata associada e de divisa), com um registro por tipo, só com números e nomes, para que um formato futuro leve esses registros ao `Reacao.Core` sem mudança;
   - as cargas vêm das reações de apoio do modelo, por nó e por combinação.
3. **`Reacao.Codes/Concrete/Foundations` continua sendo a camada de cálculo.** As verificações da NBR 6118 ficam ali, sem estado e sem modelo, e o módulo chama essas funções. O que for geotécnico (capacidade do solo, recalque, carga de estaca) entra no módulo como dado do usuário ou numa norma própria, e não mistura com a NBR 6118.
4. **Ordem de trabalho:**
   - primeiro, terminar as funções de cálculo que faltam em Codes (sapatas associadas e de divisa, bielas com estacas fora de polígono regular);
   - depois, abrir o projeto e a janela, quando o Consolidador liberar o trecho;
   - gravar a fundação no arquivo pede um número de formato (hoje o próximo livre é o 19), e quem cuida disso é a frente Formato.

## Consequências

- Nada muda no que já está no main: as funções de `Foundations` seguem como estão e ganham um consumidor.
- A janela, o modelo e o arquivo da fundação viram subdemandas novas no roadmap, a combinar com o Consolidador e com as frentes Interface e Formato.
- As ADRs do módulo de fundações usam a faixa da frente Concreto (0130–0149) enquanto o módulo não tiver frente própria.
