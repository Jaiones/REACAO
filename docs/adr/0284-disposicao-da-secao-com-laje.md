# ADR 0284 — Disposição da seção no cálculo com laje no plano dos nós

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-28
- Frente: motor, concreto.

## Contexto

Numa casa com lajes treliçadas, as vigas têm o topo no nó e 3 cm de recuo para o lado. Com "Considerar no cálculo" ligado, o P-Delta parava em
todas as combinações (`PDELTA_PERDA_DE_RIGIDEZ`, em nós da malha da laje). Em 1ª ordem calculava, mas vigas que tinham 2 a 6 kN de força normal
passavam a 45 a 287 kN, com o momento no apoio caindo à metade. São duas causas:

1. **A laje virava mesa da viga.** A laje fica no plano dos nós; a viga descia h/2 por um trecho rígido. As duas juntas formam uma viga T: parte
   do momento vira binário entre a viga e a capa. No apoio, a capa fica tracionada e nenhuma verificação arma essa tração; a viga pede menos aço.
   Na obra o topo da laje e o da viga coincidem, então a distância entre os eixos é menor que a do modelo.
2. **A capa flambava sozinha.** Nas lajes de vigota biapoiada, alveolares e steel deck, a flexão está nas barras e a casca da capa fica com 1/1000
   da flexão dela, só para prender os nós (ADR 00199 e 00200). A rigidez geométrica usava a força inteira da capa contra essa fração: a "carga
   crítica" da capa ficava mil vezes menor que a real. Sem a rigidez geométrica dela, as mesmas combinações calculam.

## Decisão

1. A barra com laje no plano dos nós, encostada em parte do comprimento, leva ao cálculo só o deslocamento da disposição no plano da laje. A parte
   normal sai, com nota que lista as barras. Paredes não contam. O trecho rígido digitado na barra continua inteiro: é o caminho para a viga T.
2. A casca da capa é marcada no modelo de análise (`ShellModifiers.Topping`, fora do arquivo). A rigidez geométrica dela só vale no plano da laje.

## Consequências

- Na casa, com o recuo de 3 cm no cálculo, todas as combinações da amostra (12 de 428) calculam em 2ª ordem, e nenhuma viga muda mais de 1 kN·m no momento.
- A carga lançada na viga age no eixo do cálculo, então a carga horizontal nela perde o braço da altura até o plano da laje.
- Quem usou a opção com laje precisa calcular, verificar e refazer as barras: nível 113 das correções.
- A flambagem do piso inteiro por força no plano da capa não é avaliada (em `docs/limitacoes.md`).

## Testes

`ToppingStabilityTests`: viga de 4 m com o topo no nó volta a M = q·4/2·4²/8, sem normal; viga T de propósito tem a mesma resposta em 1ª e 2ª ordem.
