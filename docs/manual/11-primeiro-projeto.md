# 11. Primeiro projeto, passo a passo

Este capítulo segue dois projetos do começo ao memorial, só pelas telas: um galpão e um prédio pelos geradores, e um
pórtico desenhado à mão. Cada passo aponta o capítulo que detalha a tela.

## Antes de começar

**Arquivo > Novo** abre um projeto espacial (3D) com dois casos de carga prontos: **Peso próprio** (permanente, com o
peso das barras) e **Sobrecarga de uso** (variável, vazio). A natureza de cada caso decide os coeficientes das
combinações; veja o [capítulo 5](05-cargas.md).

## Galpão pelo gerador

1. **Modelo > Geradores**, escolha **Galpão**. Digite o vão, os módulos ao longo de Y (`5x6`), a altura dos pilares, a da
   cumeeira e os trechos entre terças. O esboço mostra o pórtico transversal.
2. Escolha as seções do pilar, da viga, da terça e do tirante e o apoio da base. Deixe ligada a opção **Panos de carga
   nas paredes e na cobertura**: é neles que o vento age.
3. **Gerar**. Tudo entra como um passo do desfazer (Ctrl+Z).

![Gerador de galpão](imagens/gerador-galpao.png)
![Galpão gerado](imagens/gerador-galpao-3d.png)

4. **Cargas > Vento NBR 6123**: informe V0 (ou clique no mapa), a categoria, a classe e o grupo do S3, e **Gerar**. Saem os casos
   de vento (direções × Cpi) num grupo alternativo, e as combinações da NBR 8681 são refeitas no mesmo passo.
5. Cargas acidentais na cobertura: escolha o caso **Sobrecarga de uso** no painel Projeto, aba Cargas, e use **Cargas > Pano** ([capítulo 5](05-cargas.md)).
6. **Análise > Verificar modelo** e depois **Calcular** (F5). Veja a seção [Calcular](#calcular-verificar-e-memorial).

## Prédio pelo gerador

1. **Modelo > Geradores**, escolha **Prédio (pórtico espacial)**. Digite os vãos em X (`3x6`), os vãos em Y (`2x5`) e as
   alturas dos pavimentos de baixo para cima (`3x3`).
2. Com **Panos de carga nos pisos, na cobertura e nas fachadas** ligada, cada vão de piso ganha um pano (para a
   sobrecarga) e cada vão de fachada também (para o vento). O vento fica só na cobertura e nas fachadas, nunca nos pisos
   internos.

![Gerador de prédio](imagens/gerador-predio.png)
![Prédio gerado com os panos](imagens/gerador-predio-3d.png)

3. Siga com o vento, as cargas e o cálculo como no galpão.

## Pórtico desenhado à mão

1. **Modelo > Barra**, digite os pontos na caixa de coordenadas: `0; 0; 0`, `0; 0; 4`, `6; 0; 4`, `6; 0; 0`. Esc termina.
2. Selecione os dois nós da base e use **Modelo > Apoio**.
3. O pórtico está todo no plano XZ, mas o projeto é espacial: fora do plano ele não tem rigidez. O **Verificar** avisa
   isso. Em **Configuração > Motor e cálculo**, campo **Modelo**, escolha **Pórtico plano XZ** ([capítulo 6](06-configuracao.md)).
4. Escolha o caso **Sobrecarga de uso** e aplique a carga na viga com **Cargas > Na barra**.

## Calcular, verificar e memorial

- **Análise > Verificar modelo** confere o modelo sem calcular. Clique numa mensagem com elementos: a vista enquadra o nó ou a
  barra e o marca, em laranja (aviso) ou vermelho (erro).

![Mensagem marcada no desenho](imagens/mensagem-marcada.png)

- **Calcular** (F5). Se o projeto ainda não tiver nenhuma combinação, o cálculo gera antes as da NBR 8681 e diz quantas
  na mensagem; elas ficam em **Cargas > Combinações** e saem com Ctrl+Z.
- **Resultados > Aço NBR 8800** mostra o aproveitamento de cada barra pela NBR 8800, com a combinação que governa. Para
  trocar o perfil de uma barra que não atende, use a troca de perfil da faixa de verificações
  ([capítulo 8](08-resultados.md)).
- **Arquivo > Memorial** monta o memorial com o modelo, as cargas e as verificações
  ([capítulo 10](10-assistente-e-arquivos.md)).
