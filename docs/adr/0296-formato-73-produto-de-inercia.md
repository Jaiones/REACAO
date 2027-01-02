# ADR 0296 — Formato 73: produto de inércia da seção

- Status: aceita
- Data: 02/01/2027

## Contexto

A seção do núcleo não tinha produto de inércia. Cantoneira e Z fletiam nos eixos da seção, e não nos principais: com carga no eixo da aba, a flecha real sai 1,5 a 1,8 vez a do modelo na cantoneira e 2,2 a 2,4 no Z (biapoiada, perfis do catálogo), contra a segurança.

## Decisão

- `Section.ProductOfInertia` (Iyz = ∫y·z dA nos eixos locais, m⁴) vai ao arquivo em `sections[].productOfInertia`, omitido quando zero. `ToCoreSection` o preenche pelo Ixy do catálogo (em pé, Iyz = Ixy; deitado, −Ixy).
- A barra prismática de pórtico com Iyz monta a flexão nos eixos principais e gira a matriz para os eixos locais (K = Rᵀ·K'·R). Os esforços e deslocamentos continuam nos eixos locais, então a verificação das normas lê os mesmos eixos de antes.
- Terça (papel `Purlin`) fica nos eixos da seção: a telha trava a mesa e ela flete no eixo da alma.
- Arquivo antigo, sem o campo, ganha o valor no cálculo pelo perfil ligado à seção (`AnalysisRunner.WithShearAreas`). Os projetos antigos com cantoneira ou Z em barra de pórtico recebem o aviso ao abrir.

## Alternativas

- Campo fora do arquivo, só do catálogo: o modelo de análise é copiado por JSON, e o valor se perderia no meio do cálculo.
- Campo sem número de formato: um programa anterior abriria o arquivo em silêncio e calcularia a flecha menor sem aviso. Com o número, ele avisa que o arquivo é de versão mais nova.

## Consequências

- O formato 72 (Fundações, PR 1869) estava aberto. Quem entrar depois junta a versão corrente em 73.
- Ficam desacoplados: áreas de cisalhamento, curvatura livre de temperatura, P-δ dentro do vão, seção variável, grandes deslocamentos, fibras e pushover (`docs/limitacoes.md`). O centro de torção fora do centroide continua sem acoplar a torção.
