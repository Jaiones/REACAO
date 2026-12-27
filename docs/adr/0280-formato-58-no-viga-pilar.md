# ADR 0280 — Formato 58: nó viga–pilar com dimensão

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-27
- Frente: livros de concreto. A faixa 0270–0279 da frente Formato acabou; esta abre a 0280–0289.

## Contexto

O pórtico ligava viga e pilar de eixo a eixo. A. Kimura (*Informática Aplicada em Estruturas de Concreto Armado*, PINI, 2007, p. 256 a
267) mostra dois casos em que isso erra bastante:

- Pilar comprido na direção da viga: sem o trecho rígido da região comum, o momento no apoio passa de 4,26 para 6,71 tf·m e a flecha de
  0,14 para 0,33 cm. A NBR 6118:2023 permite o trecho rígido (14.6.2.1).
- Pilar alongado na direção fina: a viga só mobiliza uma faixa dele. Com o pilar inteiro, o engaste sai maior que o real e o momento no
  vão, menor, contra a segurança no vão.

O trecho rígido só existia digitado barra por barra.

## Decisão

Dois campos em `analysis`, gravados só quando verdadeiros, na tela em Configuração > Análise:

- `rigidJoints`: a viga de concreto fica bem mais rígida (400 vezes por metro de trecho) do eixo do pilar até a face menos 0,3·h da viga. É um trecho da barra, e
  não um deslocamento da ponta, para a carga, a laje e a verificação continuarem na barra inteira.
- `flexibleWideColumns`: mola na ponta da viga que dá ao pilar só a faixa de largura b da viga mais 1/4 do pé-direito de cada lado. A
  regra foi calibrada com malha de sólidos do nó (valores em `BeamColumnJoints`). Não é regra de norma.

Desligados por padrão: o arquivo anterior abre com o resultado de antes. Com a faixa desligada, o cálculo avisa quando a viga mobiliza
menos de 60 % do pilar (nota `PILAR_ALONGADO`).

## Consequências

- Medido com o trecho rígido ligado: no prédio de Paiva (trechos de 7 cm), deslocamento do vento 6 % menor e momentos no meio dos vãos
  2 % menores; no prédio de nove pavimentos do Araújo, 9 % e 7 %.
- A viga ganha um nó no fim de cada trecho rígido, no modelo de análise. O documento não muda.
- DXF, CSV e IFC não levam as opções.
- Fora: trecho rígido no pilar, pilar em casca e viga que continua do outro lado do pilar alongado.
