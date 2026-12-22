# 1. Primeiros passos

## Abrir o programa

O Reação abre na aba **Arquivo**. As outras abas ficam travadas até você escolher um projeto:

- **Novo**: projeto vazio, já com os casos Peso próprio e Sobrecarga de uso.
- **Abrir**: um arquivo `.reacao`.
- **Recentes**: reabre o último projeto; a seta ▾ lista os outros.
- **Exemplo**: um galpão de 20 × 18 m com 3 casos de carga, bom para conhecer o programa.

![Aba Arquivo com o exemplo aberto](imagens/janela-exemplo-arquivo.png)

## A janela

![Janela com o modelo de exemplo](imagens/janela-exemplo-modelo.png)

1. **Faixa de comandos** no alto, com as abas Arquivo, Modelo, Cargas, Análise, Resultados, Vista e Configuração.
   Passe o mouse sobre um botão para ver o que ele faz.
2. **Painel Projeto** à esquerda: casos de carga, camadas, vistas e o caso ativo no rodapé. O olho ao lado de
   cada tipo mostra ou esconde os elementos desse tipo.
3. **Vista** no centro (3D, planta, elevação ou corte). Roda do mouse aproxima; botão do meio arrasta; duplo clique
   com o botão do meio enquadra. O cubo no canto gira a vista.
4. **Propriedades** à direita: os dados do que está selecionado, editáveis.
5. **Mensagens** embaixo: avisos e erros da verificação e do cálculo. Clicar numa mensagem seleciona o elemento.
6. **Barra de status**: coordenadas do cursor, snap e, nos resultados, a sonda.

**Esc** sempre sai da ferramenta ativa e volta à seleção; um segundo Esc limpa a seleção.

## Tema e idioma

Em **Arquivo > Preferências**:

- **Tema claro/escuro** alterna o tema.
- **Idioma** alterna entre português (Brasil) e inglês (EUA). Todos os textos da tela mudam na hora.
- **Vista OpenGL** desenha pela placa de vídeo. Desligada, o desenho volta ao modo de software.

![Tema claro](imagens/janela-modelo-claro.png)

## Desfazer

**Ctrl+Z** desfaz e **Ctrl+Y** refaz. Cada comando que muda o modelo (inclusive geradores e o assistente) é um passo só.
