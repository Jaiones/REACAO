# ADR 0166 — O gerador de ligações segue as liberações das barras

- Estado: aceita (decisão do João)
- Data: 2026-12-22
- Frente: Ligações (v0.8)
- Altera: ADR 0164 (escolha articulada/rígida do usuário)

## Contexto

Até aqui o gerador fazia todas as ligações articuladas ou todas rígidas, conforme a escolha do usuário. No galpão, a escolha articulada deixava articulados os joelhos que o cálculo tratou como contínuos e não punha ligação na cumeeira. A ligação desmentia o modelo que deu os esforços (`ConnectionGenerator.Mismatches` lista esses casos).

## Decisão

A rigidez da ponta da barra apoiada no nó decide, no eixo forte (My com a seção em pé, Mz deitada):

- contínua (rigidez infinita): ligação rígida (estendida ou soldada na mesa do pilar, joelho, cumeeira, emenda rígida);
- liberada (zero): ligação articulada;
- semirrígida (mola): vale a escolha articulada/rígida do usuário.

A rígida continua só em pilar: viga apoiada na alma de outra viga fica articulada. Parafuso ou solda segue sendo escolha do usuário. Contraventamentos, terças e tubos não mudam.

## Consequências

- A ligação gerada concorda com o cálculo; `Mismatches` passa a acusar só ligação feita à mão ou liberação mudada depois de gerar.
- Quem quer viga articulada precisa rotular a ponta no modelo (o que também muda os esforços), em vez de só escolher na janela.
- A caixa articulada/rígida da janela (Interface A) vale só para ponta semirrígida; o texto da tela deve dizer isso.
