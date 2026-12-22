# 5. Cargas e combinações

## Casos de carga

**Cargas > Casos > Casos** abre o gerenciador: crie cada caso já com a natureza (permanente, variável, vento,
sismo…), veja a cor de cada um e escolha o caso ativo. As cargas que você lança vão sempre para o caso ativo,
que aparece também no rodapé do painel Projeto.

![Casos de carga](imagens/casos-de-carga.png)

## Lançar cargas

Em **Cargas > Aplicar**:

- **Nodal**: força nos nós clicados.
- **Na barra**: carga distribuída uniforme nas barras clicadas.
- **Superfície**: pressão em kN/m² em lajes e paredes.

![Carga na barra](imagens/carga-barra.png)

## Vento (NBR 6123)

**Cargas > Gerar > Vento NBR 6123** abre a tela guiada:

1. Clique no mapa do Brasil para pegar o V0 pelas isopletas (ou digite).
2. Escolha S1, a categoria de rugosidade, a classe (ou automática) e o grupo do S3.
3. Escolha os Cpi e as direções.
4. **Gerar** cria um caso por direção e por Cpi sobre os panos de carga. Telhados de várias águas, beirais,
   vizinhança e atrito entram sozinhos; os avisos aparecem no resumo.

## Sismo (NBR 15421)

**Cargas > Gerar > Sismo NBR 15421**: zona, classe do terreno, I, R e Cd, ou um espectro digitado. Os casos sísmicos
são calculados por espectro de resposta.

## Combinações

**Cargas > Casos > Combinações** abre a tabela: escreva as combinações à mão ou gere pela NBR 8681 com os
coeficientes da aba Configuração.

![Combinações](imagens/tabela-combinacoes.png)
