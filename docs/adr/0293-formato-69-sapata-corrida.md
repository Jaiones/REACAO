# ADR 0293 — Formato 69: sapata corrida sob parede

- Situação: proposta (aguarda revisão do João)
- Data: 2027-01-02
- Frente: fundações.

## Contexto

Parede de concreto e de alvenaria ficava sem fundação no Reação: a única saída era uma sapata isolada em cada nó de apoio da parede. A alvenaria de casa,
o caso mais comum, nem aparece no modelo.

## Decisão

- Lista nova `stripFootings`, à parte de `foundations`: a fundação do pilar se liga a nós, e a sapata corrida se liga a uma parede (`wall`, número da
  placa) ou a nada, com a carga digitada por metro (`dead` e `live`, com o peso da parede). Números próprios, com o prefixo SC.
- Com `wall`, as cargas saem das reações dos nós da base da parede, em cada combinação. O nó de canto divide a reação por igual entre as paredes que
  chegam nele. O nó com fundação própria não entra. Espessura e comprimento são os da parede, e não os gravados.
- Com carga digitada, valem G + Q no solo e 1,4·(G + Q) no concreto.
- A conta é por metro. Rígida (NBR 6118:2023, 22.6.1): bielas e tirante, N·(B − b)/(8·d). Flexível: momento no eixo da parede, N·(B − b)/8, e força
  cortante a d/2 da face (Bastos, *Sapatas de fundação*, UNESP, 2023, exemplos 6 e 7). A mesma fórmula vale para parede de concreto e de alvenaria.
- O dimensionamento parte de 40 cm de largura por 20 cm de altura: o mínimo de 60 cm da NBR 6122:2019, 7.7.1, é da sapata isolada e do bloco.
- A parede fica no centro da sapata ou rente a uma borda (`edge`, esquerda ou direita de quem olha ao longo da base dela). Deslocamento qualquer não há:
  ou é divisa, ou é centrada.
- Na borda, sem travessas, o solo e o peso equilibram N·e sozinhos, com a base descolando até o limite de 2/3 da NBR 6122:2019, 7.6.2. Com travessas
  (`tie`: espaçamento, distância à fundação interna, seção e barras), a pressão fica uniforme na largura. A travessa é a viga alavanca da sapata de
  divisa do pilar, com a mesma conta e as mesmas barras, para a faixa de parede de um espaçamento. Entre travessas, a sapata leva o torçor
  (N·e + |M|)·s/2 em estribo fechado (17.5), e a cortante fica com o concreto.
- O momento da parede entra sempre contra a segurança na travessa, como na viga alavanca.

## Consequências

- Programa anterior recusa o formato 69. Projeto sem sapata corrida sai como antes, fora o número do formato.
- Apagar a parede apaga a sapata corrida dela, e "Gerar sapatas em todos os apoios" deixa de fora os apoios que ela já atende.
- Ficam para depois: momento levado pela própria parede de concreto até a laje de cima, armadura na face de cima, arranque da parede, Revit e IFC físico (lista em `docs/limitacoes.md`).
