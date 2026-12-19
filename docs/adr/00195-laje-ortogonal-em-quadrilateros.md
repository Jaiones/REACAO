# ADR 00195 — Laje-objeto de contorno ortogonal e com aberturas em quadriláteros

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-19
- Frente: motor, roteiro v0.7, item 7.1a

## Contexto

Desde a issue #98, a laje-objeto de quatro cantos sem aberturas sai em quadriláteros no modelo de análise (`AnalysisModel.QuadMesh`). O retângulo usa uma grade que passa pelos nós do modelo, e o quadrilátero convexo usa uma malha mapeada. As outras lajes caíam na malha de triângulos (`PanelMesher.Polygon`), inclusive os casos mais comuns de edifício: laje com abertura retangular (shaft, escada) e laje em L, T ou U. O quadrilátero MITC4 do motor dá melhores momentos que o triângulo com a mesma malha, e o `PanelMesher.Rectilinear` já malhava contornos ortogonais com aberturas retangulares, mas não estava ligado à laje-objeto.

## Decisões

1. **Ordem das malhas no modelo de análise:** (a) a de quatro cantos sem aberturas, como antes, sem mudar nenhum resultado; (b) se o contorno e todas as aberturas tiverem lados paralelos ou perpendiculares ao primeiro lado do contorno, a grade ortogonal do `PanelMesher.Rectilinear`; (c) senão, os triângulos.
2. **Nós por onde a grade passa:** os do modelo que estão no plano da laje, dentro dela ou sobre os lados do contorno e das aberturas (pilares, vigas de borda, bordas de abertura). As barras que recebem nós da malha continuam sendo divididas como antes.
3. **Sem mudança no formato nem na tela.** A escolha é automática no cálculo.

## Consequências

- Lajes com abertura retangular ou de contorno em L, T e U passam a ser calculadas com quadriláteros. Os resultados dessas lajes mudam (para melhor); as demais não mudam.
- Muitos nós próximos dentro da laje continuam gerando faixas estreitas de elementos, como no retângulo da issue #98.
- Ficam em triângulos: lado inclinado ou curvo e quadrilátero não retangular com nó do modelo dentro dele ou sobre os lados.

## Testes

`OrthogonalSlabMeshTests`: quadrado apoiado lançado com 8 vértices confere com a flecha de Navier, 0,00406·q·a⁴/D (Timoshenko e Woinowsky-Krieger, *Theory of Plates and Shells*, 2ª ed., art. 30, tabela 8), em 1%; laje em L com abertura sai só com quadriláteros, com a área exata e as reações fechando q·área. O elemento quadrilátero já está validado nos exemplos de casca do SAP2000 do `benchmarks.md` (2-001, 2-002, 2-005 e 2-006, em `ShellTests`).
