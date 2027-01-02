# 3. Lançar a estrutura

## Gerador de pórtico

**Modelo > Organização > Geradores** monta um pórtico plano por vãos e alturas, com esboço ao vivo.
O pórtico entra como um passo do desfazer; depois copie-o com **Matriz** para formar o galpão.

![Gerador de pórtico](imagens/gerador-portico.png)
![Pórticos gerados em 3D](imagens/gerador-portico-3d.png)

Na mesma janela, **Galpão** monta o galpão de duas águas de uma vez: vão, módulos ao longo de Y (como nos eixos,
`5x6`), altura dos pilares e da cumeeira e quantos trechos entre terças cada água tem. Saem os pórticos, as terças e o
contraventamento em X dos módulos das pontas, com os apoios na base.

**Prédio (pórtico espacial)** monta pilares em cada cruzamento de eixos e vigas nas duas direções em cada pavimento:
digite os vãos em X (`3x6`), os vãos em Y (`2x5`) e as alturas dos pavimentos (`3x3`), de baixo para cima. A opção de panos de carga, ligada por padrão, põe um pano por vão
em cada piso, na cobertura e nas fachadas: é neles que entram a sobrecarga e o vento.

Opções do galpão:

- **Linhas de corrente por módulo**: as terças se dividem nas correntes (barra redonda, só à tração) e a mesa
  superior fica travada nelas.
- **Longarinas por parede** e **pilaretes nos oitões**, cada um com a sua seção. A seção escolhida fica guardada
  quando você troca de tipo de gerador.
- **Naves** lado a lado, **mezanino** (largura e altura; 0 desliga) e **telha de aço** na cobertura e nas paredes.

No **Prédio**, a opção de estrutura de aço troca as lajes por steel deck: digite as vigas secundárias por vão, a
altura da fôrma, a capa de concreto e o fck. Pilares, vigas principais, secundárias e contraventamento têm cada um a sua
seção.

## Nós e barras

- **Modelo > Desenhar > Nó**: clique na vista (snap na grade, nos nós e no meio das barras) ou digite as coordenadas.
- **Modelo > Desenhar > Barra**: clique ponto a ponto; as barras saem encadeadas e reaproveitam os nós que já existem.
  Enquanto desenha, digite o comprimento e o ângulo na cota que acompanha o cursor e confirme com Enter.

![Ferramenta Nó](imagens/ferramenta-no.png)
![Ferramenta Barra](imagens/ferramenta-barra.png)
![Comprimento digitado na cota](imagens/cota-dinamica-digitando.png)

A seção e o material da barra nova vêm das opções da ferramenta, no painel Propriedades.

## Seção

Selecione as barras e, em **Propriedades**, clique na seção. A janela mostra fabricação, formato, série e perfil,
com o desenho e as propriedades. Na aba de disposição escolha a rotação, perfil deitado e ponto de inserção.

**Considerar no cálculo** leva o afastamento do perfil para a análise. Na viga sob laje entra só o afastamento no plano da
laje; a altura fica de fora, com aviso, para a laje não virar mesa da viga.

![Escolha da seção](imagens/escolha-secao.png)
![Disposição da seção](imagens/secao-disposicao.png)

## Apoios e liberações

- **Modelo > Desenhar > Apoio**: escolha o tipo (engaste, rótula, apoio móvel, engaste deslizante, molas…) e clique nos nós.
- **Liberações** (em Propriedades da barra): rígido, livre ou mola em cada grau de liberdade das duas pontas.

![Apoios](imagens/apoios.png)
![Liberações](imagens/liberacoes.png)

## Selecionar e editar

- Clique num elemento para selecioná-lo. Arrastar da esquerda para a direita pega o que fica inteiro dentro da
  janela; da direita para a esquerda pega também o que a janela cruza.
- **Modelo > Seleção**: Tudo (Ctrl+A), Inverter, Mesma seção, Limpar (Esc).
- Com várias barras selecionadas, o painel Propriedades edita todas de uma vez; campos com valores diferentes mostram "vários".
- **Modelo > Editar**: Mover, Copiar, Espelhar, Matriz, Medir e Excluir (Delete).
- **Alinhar vigas** acha as vigas de concreto que seguem uma da outra com um desvio pequeno em planta, mostra o antes e o depois e deixa a linha reta, para as barras passarem de um vão ao outro. Nós e pilares não saem do lugar.
- **Unir em peça** junta barras alinhadas numa peça verificada inteira (flambagem e Lb). Barras unidas aparecem em negrito.
- **Agrupar** liga barras: mudar a seção, o material, as liberações ou o tipo de uma muda as do grupo.
- **Madeira**: numa barra de madeira, o painel Propriedades mostra a peça composta (lâminas, tipo e ligação entre
  elas); num nó, a ligação de madeira (por pinos, com o tipo, o diâmetro e o número de pinos, ou por entalhe). Valores impossíveis são recusados antes de gravar.

![Seleção por janela](imagens/selecao-janela-arrastando.png)
![Edição em lote](imagens/inspetor-em-lote.png)
