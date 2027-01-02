# ADR 00200 — Vigota biapoiada na treliçada e na vigota (formato 54)

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-26
- Frente: motor, com Concreto (verificação da nervura) e Formato (número do formato)

## Contexto

A treliçada e a vigota em uma direção eram montadas como a nervurada: nervura engastada nas vigas de apoio e capa em casca
contínua sobre elas. Numa casa calculada também no Eberick, que calcula a vigota biapoiada, o momento positivo da vigota
saiu com 37% a 45% do do Eberick nas lajes de vão maior, com um negativo que pede armadura em cima da vigota. Quem lança
vigota pré-moldada e lê só a positiva fica com menos da metade da armadura. Num teste de dois vãos de 6 m (nervura a cada
0,5 m, q = 10 kN/m²), a nervura engastada dá M⁺ 12,8 e M⁻ 22,0 kN·m; a biapoiada, q·s·L²/8 = 22,5 kN·m e nada de M⁻.

## Decisões

1. **Campo `SlabSystem.PinnedRibs`** (`slabSystem.pinnedRibs`, formato 54), só na treliçada e na vigota (`Validate`
   recusa nos outros tipos). Gravado só quando verdadeiro: arquivo antigo e laje nova sem o campo ficam como antes.
2. **Nervura articulada no contorno.** Com o campo, a nervura fica com `EndConnection(Mx: 0, My: 0, Mz: 0)` nas pontas
   (a mesma da faixa da alveolar com capa, ADR 00199) e com a inércia T inteira.
3. **Capa só com a membrana.** Flexão e cortante da capa caem para 1/1000, como na alveolar (ADR 00199): a capa contínua
   levava negativo sobre a viga e carga às vigas paralelas às vigotas. A capa continua como diafragma e com o peso.
4. **Verificação.** `SlabChecks.Ribbed` usa o momento da nervura direto (sem o fator da capa). A pendência da vigota
   engastada é da frente Concreto e olha o campo.

## Consequências

- Como na faixa da alveolar, a capa quase sem flexão divide a carga entre as nervuras pela malha: junto a pilar, onde a
  malha é refinada, a nervura da borda leva até uns 15% a mais e a do meio a menos (a soma fecha). A verificação pega a maior.
- A nervura só é cortada no contorno da laje: viga que cruza a laje por dentro não vira apoio da vigota (lance uma laje por vão).
- O padrão dos arquivos existentes não muda. Deixar a vigota biapoiada por padrão nas lajes novas é decisão da interface.

## Revisão de 01/01/2027: a parte das vigas paralelas

A decisão 3 deixava as vigas paralelas às vigotas quase sem carga da laje, com uma pendência para somar a faixa à mão. Numa casa de
dois pavimentos eram 23 vigas pendentes para sempre. O modelo de análise passa a fazer a soma (`JoistEdgeShare`): a faixa da regra
(42 − 17λ) % entra nas paralelas como carga em linha e sai das vigas de apoio, metade de cada uma. A carga não sai da laje, porque a
vigota é dimensionada com ela inteira; sai das vigas de apoio, para a soma das reações não mudar. Na casa medida, as 23 pendências
somem, o aço das vigas cai 3 % e nenhuma viga passa a reprovar.
