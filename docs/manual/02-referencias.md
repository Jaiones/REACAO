# 2. Referências do desenho

## Eixos e níveis

**Vista > Referências > Eixos** e **Níveis** abrem a mesma janela.

- Eixos: escreva os espaçamentos como `3x6 5` (três vãos de 6 m e um de 5 m) e escolha a nomenclatura (A, B, C… ou 1, 2, 3…).
- Níveis: nome e cota de cada um (Térreo, Pav 2…). Com um IFC importado em Máscaras (ou lido ali mesmo, em **Abrir IFC…**),
  a tela lista os níveis dele com a cota: marque os que quer gerar e, se preciso, mude o nome.

![Eixos](imagens/eixos.png)
![Níveis](imagens/niveis.png)
![Níveis escolhidos do IFC](imagens/niveis-ifc.png)

Os eixos e níveis servem de snap e dão nome às vistas de planta e elevação.

![Elevação com os níveis](imagens/elevacao-com-niveis.png)

## Vistas

**Vista > Vistas > Nova vista** cria uma vista nova:

- **3D**, **Planta de um nível**, **Elevação de um eixo**;
- **Corte por dois pontos**: clique dois pontos em planta; a linha do corte aparece nas outras vistas;
- **Plano por três pontos**: um pórtico ou uma fachada inclinada;
- **3D da seleção**: só o que está selecionado.

![Menu Nova vista](imagens/nova-vista-menu.png)
![Corte por dois pontos](imagens/vista-corte-dois-pontos.png)

**Vista > Disposição > Lado a lado** abre uma segunda vista ao lado da atual. As duas mostram a mesma seleção.

![Duas vistas lado a lado](imagens/vistas-lado-a-lado.png)

## Camadas

**Modelo > Organização > Camadas** agrupa barras, nós e apoios para mostrar, esconder e colorir. O cálculo
ignora as camadas.

![Gerenciador de camadas](imagens/camadas-gerenciador.png)

## Plantas em PDF

**Arquivo > Plantas em PDF** grava uma folha por nível, em escala: nomes, seções e cargas das vigas, pilares, lajes pelo
tipo e eixos. As setas de carga e a máscara saem se estiverem ligadas na barra de status. A obra e o responsável do
carimbo vêm dos dados do projeto.

## Máscara DWG

**Arquivo > Importar > Máscara DWG** importa um DWG ou DXF como desenho de fundo para lançar por cima:
escolha o nível, ajuste a escala medindo um elemento conhecido e use os pontos do desenho como snap.

![Máscara em planta](imagens/mascara-planta.png)

### Interferência com a arquitetura

Com o IFC de arquitetura importado em Máscaras e a estrutura já lançada, **Conferir interferência** (painel Máscaras)
aponta, por pavimento: viga que desce no vão de porta ou janela, pilar no vão, viga com pouca altura livre fora das
paredes, pilar que não encosta em parede e peça que passa da face da parede. **Mostrar** seleciona a peça na vista. A
conferência não muda o modelo. Pavimentos do IFC a menos de 1,5 m um do outro (piso, osso, forro) contam como um andar só;
abertura sem porta nem janela só conta quando dá passagem. Escadas, forros e instalações do IFC não entram.
