# 8. Calcular e ver resultados

## Verificar o modelo

**Análise > Verificação > Verificar modelo** confere o modelo sem calcular: nós soltos, barras sem seção,
apoios faltando. Cada mensagem seleciona o elemento.

![Verificação](imagens/verificar-varredura.png)

## Calcular

- **Calcular**: todos os casos, as combinações e a envoltória (análise linear).
- **Modal**, **Flambagem** e **P-Delta**: com as configurações da aba Configuração.
- **γz**: γz e α (NBR 6118) e B2 com a classificação de deslocabilidade (NBR 8800).
- **Motores** escolhe Reação, OpenSees ou Comparação; **Comparação** mostra a diferença entre os dois.

![Motores](imagens/motores.png)
![Comparação Reação × OpenSees](imagens/comparacao.png)

## Ver resultados

Na aba **Resultados**, escolha o caso, a combinação ou a envoltória na barra de resultados e ligue:

- **Deformada** (ampliada), **Reações**, **Diagramas** (N, V, M) e **Mapas** nas cascas;
- **Sonda**: esforços e deslocamentos sob o cursor;
- **Tabelas** e **Exportar** (CSV);
- **Extremos**: máximo e mínimo, selecionando as barras.

![Deformada com cores e sonda](imagens/resultados-deformada-cores-sonda.png)
![Momento fletor](imagens/resultados-fletor.png)

## Dimensionamento

- **Aço NBR 8800**: aproveitamento de cada barra, a verificação e a combinação que governam. A faixa de baixo
  lista as barras, pinta o 3D por faixa de aproveitamento e permite trocar o perfil.
- **Concreto NBR 6118**: armaduras de vigas e pilares; **Detalhar concreto** abre o módulo Concreto.
- **Ligações**: aproveitamento das ligações do modelo.

![Resultados por tipo](imagens/resultados-por-tipo.png)
