# Manual do usuário do Reação

Passo a passo das telas do Reação, em português. A versão em inglês vem depois desta.

As imagens são capturas do próprio programa, geradas pelos testes da interface com o galpão de exemplo
(Arquivo > Exemplo). Para refazê-las depois de mudar uma tela, rode os testes da interface com a variável
`REACAO_SCREENSHOTS` apontando uma pasta (veja [Como refazer as imagens](#como-refazer-as-imagens)).

## Capítulos

1. [Primeiros passos](01-primeiros-passos.md): abrir o programa, a janela, o exemplo, tema e idioma.
2. [Referências do desenho](02-referencias.md): eixos, níveis, vistas e máscara DWG.
3. [Lançar a estrutura](03-lancar-estrutura.md): nós, barras, seções, apoios, liberações, geradores e edição.
4. [Lajes, paredes e panos de carga](04-superficies.md).
5. [Cargas e combinações](05-cargas.md): casos, cargas, vento, sismo e combinações.
6. [Configuração do projeto](06-configuracao.md): normas, coeficientes, unidades, biblioteca e materiais.
7. [Tipo de barra](07-tipo-de-barra.md): verificação, flambagem, flecha e disposição.
8. [Calcular e ver resultados](08-resultados.md): verificar, calcular, diagramas, tabelas e dimensionamento.
9. [Módulos auxiliares](09-modulos.md): Ligações, Fundações, Concreto e túnel virtual.
10. [Assistente, arquivos e memorial](10-assistente-e-arquivos.md).
11. [Primeiro projeto, passo a passo](11-primeiro-projeto.md): galpão e prédio pelos geradores, pórtico à mão, do vento ao memorial.
12. [Demonstração do assistente](12-demonstracao-do-assistente.md): galpão e prédio do pedido em português ao memorial em PDF.

## Convenções do manual

- **Negrito** é o nome de um botão, aba ou campo como aparece na tela.
- "Aba > Grupo > Botão" é o caminho na faixa de comandos do alto da janela.
- Unidades padrão do núcleo: kN e m. A exibição muda em Configuração > Unidades.
- Eixos e sinais: veja [docs/convencoes.md](../convencoes.md).

## Como refazer as imagens

```bash
REACAO_SCREENSHOTS=/tmp/capturas dotnet test tests/Reacao.App.Tests \
  --filter "FullyQualifiedName~HeadlessWindowTests|FullyQualifiedName~AssistantProposalsTests|FullyQualifiedName~ConnectionsWindowTests|FullyQualifiedName~Draws_a_sketch"
```

Depois copie para `docs/manual/imagens/` as que o manual usa, reduzidas a 1400 px de largura.
