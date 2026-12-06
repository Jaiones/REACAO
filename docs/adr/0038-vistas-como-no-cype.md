# ADR 0038 — Vistas como no CYPE 3D: por nível, por eixo, por pontos e da seleção

- Situação: aceita
- Data: 06/12/2026
- Frente: Interface (Reacao.App e Reacao.Editor)
- Relacionadas: ADR 0034 (faixa e vistas), issue #95 (vistas guardadas no `.reacao`, formato 9)

## Contexto

Na avaliação de 06/12, o João pediu três coisas:
- eixos e níveis na aba Vista, e camadas no começo da aba Modelo;
- plantas criadas sozinhas, uma por nível;
- um jeito de criar cortes e vistas 3D. O corte só pulava entre os planos que têm nós (de 0,5 em 0,5 m no exemplo), e não havia 3D de parte do modelo.

No CYPE 3D, a opção "Janela › Abrir nova" oferece:
- **vista 2D de um plano ortogonal a X, Y ou Z**, definida por duas linhas;
- **vista 2D de um plano** por três pontos não alinhados, útil para um pórtico, uma fachada ou uma água do telhado;
- **vista 3D de uma seleção**: os elementos escolhidos e os criados depois nela.

Numa vista 2D, só aparecem os elementos contidos no plano. Com níveis e eixos definidos, o CYPE dá ainda as vistas de cada nível e de cada eixo.

## Decisão

1. **Faixa:**
   - Eixos e Níveis vão para a aba Vista, num grupo Referências depois da navegação;
   - Camadas (com Geradores) abre a aba Modelo.
2. **Painel Projeto › Vistas**, montado do modelo a cada mudança:
   - o 3D;
   - **Plantas por nível**: uma por nível, com o nome e a cota;
   - **Elevações por eixo**: o eixo paralelo a X dá a elevação e o paralelo a Y dá o corte;
   - **Vistas criadas**.

   O clique abre a vista no plano certo ou traz para a frente a que já está aberta, sem duplicar.
3. **Nova vista** (aba Vista; o botão abre o corte e a seta ▾ dá as três opções):
   - **Corte por dois pontos:** a linha do corte clicada em planta define um plano vertical qualquer, não só paralelo a X ou a Y. A câmera olha de frente, com o primeiro ponto à esquerda.
   - **Plano por três pontos:** um plano qualquer (pórtico, fachada, água do telhado), com o primeiro eixo do primeiro para o segundo ponto.
   - **3D da seleção:** os elementos selecionados, com os nós das pontas, os apoios e as cargas deles. Barras, nós, lajes e panos criados depois (nesta vista ou em outra) também aparecem.

   Nas vistas por pontos só aparece o que está no plano. A barra que atravessa o plano aparece cortada, como já acontecia nas plantas.
4. **Estado só de tela.** As vistas criadas valem enquanto o arquivo está aberto (a regra da frente: estado de tela fica fora do modelo).

   Para gravá-las no `.reacao`, com nome e linha de corte, falta o formato 9: issue #95, com o consolidador.

## Consequências

- **Planos e filtro.** Os planos das vistas por pontos (`ViewPlanes`) e o filtro da cena (`SceneModel.Only`) ficam no Editor, com testes.
- **Ainda não existe:**
  - renomear uma vista criada;
  - corte com profundidade (faixa de espessura); o corte é um plano só;
  - plano ortogonal escolhido por duas linhas, como no CYPE. O corte por dois pontos cobre o caso vertical; o horizontal é a planta do nível.
- **Fechar uma vista criada** tira a aba; ela continua na lista "Vistas criadas" e volta com um clique.

## Fontes

- CYPE, "CYPE 3D — Work environment and options in the Window tab" (info.cype.com).
- CYPE 3D, manual do usuário, item 2.1, janelas e vistas.
