# ADR 0287 — Formato 63: barras de cima curtas da viga alavanca

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-31
- Frente: concreto, fundações.

## Contexto

Na sapata de divisa, a ancoragem junto à divisa costuma pedir bem mais barras de cima na viga alavanca do que a flexão. O formato 59 guarda uma
quantidade só ("viga superior"), e todas corriam até o pilar interno: no Beachlife, 111 dos 245 kg de aço das fundações.

## Decisão

- Posição nova em `foundations[].bars`, "viga superior curta", com `length`: distância em m da divisa à ponta reta da barra. As da
  posição "viga superior" seguem inteiras. A As de cima na seção mais solicitada é a soma das duas.
- `length` só existe nessa posição e é obrigatório nela; a leitura recusa os outros casos.
- A quantidade e o comprimento saem da cobertura do diagrama decalado (NBR 6118:2023, 17.4.2.2 c, 18.3.2.3.1 e 9.4.2.5), com ℓb além da face do pilar de divisa, duas barras ou
  mais até o pilar interno e corte só quando poupa 10 % do aço.

## Consequências

- Arquivo sem barras curtas continua valendo como está. Programa anterior recusa o formato 63.
- A verificação VIGA_ALAVANCA_BARRAS passa a conferir também a ancoragem no pilar interno.
