# ADR 0295 — Formato 72: fundação interna das travessas

- Situação: proposta (aguarda revisão do João)
- Data: 2027-01-02
- Frente: fundações.

## Contexto

A sapata corrida de divisa com travessas (ADR 0293) puxa a fundação interna para cima, e nada no arquivo dizia qual era essa fundação. A alvenaria não
tem posição no modelo, então a geometria não a encontra. A sapata saía com pendência, e a fundação interna não via a força.

## Decisão

- `stripFootings[].tie` ganha `innerNodes` (nós de pilares com fundação) ou `innerStrip` (número de outra sapata corrida), um ou outro, opcionais.
- O alívio é ΔN = (N·e + |M|)/(ℓ − e), o mesmo que aumenta a reação na divisa; a carga a mais, (|M| − N·e)/(ℓ − e), como na viga alavanca.
- Pilar: recebe a faixa de uma travessa (s/L da parede), ou uma parte igual quando há menos pilares do que faixas.
- Sapata corrida: recebe o total no comprimento dela; se for mais comprida que a de divisa, o alívio por metro não se dilui.
- As combinações sem as travessas continuam, e as com elas se somam, com o nome da combinação seguido de "(alívio das travessas)" ou
  "(carga das travessas)". Com carga digitada na interna, o alívio age só com a permanente dela. Combinação que existe só de um lado usa o maior valor
  do mesmo estado limite.
- Sem quem segure, ou se a fundação indicada sumir, volta a pendência `TRAVESSA_REACAO`.

## Consequências

- Programa anterior recusa o formato 72.
- A flecha da travessa continua a conferir à mão.
