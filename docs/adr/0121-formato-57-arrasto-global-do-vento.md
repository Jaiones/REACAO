# ADR 0121 — Formato 57: força de arrasto global do vento

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-27
- Frente: Vento (faixa 0120–0129). Pedido do coordenador, a partir da comparação com o prédio do livro do Araújo.

## Contexto

O gerador de vento ganhou a opção de força de arrasto global (NBR 6123:2023, 6.1.2) no PR #1495. Com ela, as paredes recebem
Ca·q na fachada de barlavento no lugar dos Ce das faces. O Ca pode ser informado ou lido da Figura 4. Faltava onde guardar a escolha
no arquivo, e sem isso a tela não podia oferecer a opção.

## Decisão

Campo `WindSettings.GlobalDrag` (record `WindGlobalDrag`, que passa do Codes para o Core), gravado como `wind.globalDrag`
só quando não é nulo:

- `alongX` e `alongY`: o Ca do vento em X (0° e 180°) e em Y (90° e 270°). Quando falta, o gerador lê o valor da Figura 4.
- `highTurbulence`: quem projeta declara a vizinhança do 6.1.3.1 b). É omitido quando falso.
- Nulo = vento pelas faces (Ce), que continua sendo o padrão.
- A leitura recusa um Ca fora do intervalo 0 < Ca < 5.
- O arquivo do formato 56 ou anterior abre com o vento pelas faces, isto é, com o resultado de antes.
- O formato 56 é da thread do concreto (laje apoiada); este vem depois dele.

## Consequências

- Tela: a aba Vento ganha a escolha "pelas faces (padrão)" ou "força de arrasto global", o Ca de cada direção (vazio = Figura 4) e a alta turbulência.
- IFC, CSV e DXF não levam o campo.
- Planta não retangular com a opção ligada: o gerador recusa com mensagem, e a tela mostra essa mensagem.
