# ADR 0152 — DXF do modelo (o fio, ida e volta)

- Situação: aceita
- Data: 2026-12-19
- Frente: Interop (6.2), feita pela frente IA

## Contexto

O roteiro 6.2 pede exportar e importar o fio do modelo em DXF. O Editor já lê DWG e DXF com o ACadSharp (MIT) para a
máscara de lançamento (ADR 0038), e o projeto `Reacao.Interop` (ADR 0150) concentra a troca com outros programas.

## Decisão

1. **`Reacao.Interop/Dxf/DxfModel`**, com o ACadSharp na mesma versão do Editor (3.8.67).
2. **Exportar:** cada barra vira uma LINE 3D em metros (`$INSUNITS` = metros), numa camada com o nome da seção, com os
   caracteres que o DXF proíbe trocados por `_`. Barra de treliça leva " (trelica)" no fim da camada.
3. **Importar:** LINE, LWPOLYLINE (na elevação dela) e POLYLINE 3D viram barras. Pontas a menos de 1 mm viram o
   mesmo nó. A unidade vem de `$INSUNITS` (mm, cm, m, pol, pé); sem unidade, lê em metros e avisa.
4. **A camada diz a seção** pelo resolvedor de quem lê (o catálogo, por exemplo), e o material é um só. Linhas de
   camada sem seção, de comprimento nulo ou repetidas são puladas, com aviso.
5. **Só geometria e camada.** Apoios, cargas, liberações e propriedades ficam fora; para isso há o `.reacao`, o IFC
   (ADR 0150) e o CSV (ADR 0151).

## Consequências

- A importação monta um modelo novo; juntar a um modelo aberto e os menus Importar/Exportar ficam para a Interface.
- Arcos de polilinha e ARC no plano XY viram barras retas de até 15° com os nós sobre a circunferência (revisão de 19/12), porque barra é reta; arco em outro plano é pulado, com aviso.
