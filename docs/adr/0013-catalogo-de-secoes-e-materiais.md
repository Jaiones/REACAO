# ADR 0013 — Catálogo de seções e materiais (Reacao.Catalogs)

- **Situação:** aceita (decisão do João em 30/11/2026: o catálogo guarda só a geometria)
- **Data:** 30/11/2026

## Decisão

- Projeto próprio `Reacao.Catalogs`, que depende só do `Reacao.Core`. O solver não conhece o catálogo: ele continua recebendo `Section` e `Material` do núcleo, e a conversão fica em `CoreAdapters` (`ToCoreSection`, `ToCoreMaterial`).
- **O catálogo guarda só formato e cotas.** Cada perfil é uma designação, um formato (I, U, L, tubo, U dobrado...) e as cotas em milímetros. Todas as propriedades (área, inércias, módulos, raios de giração, torção, empenamento, centro de cisalhamento, massa) são calculadas pelo Reação. É o mesmo princípio do CYPE: entra a forma, o programa calcula o resto, e não há divergência entre tabelas de fabricantes.
- Cadastrar um perfil novo é acrescentar uma linha de cotas no JSON (ou carregar um catálogo do usuário com `ProfileCatalog.Load`). O guia está em `docs/catalogos.md`.
- Os valores impressos pelos fabricantes (tabela de propriedades da Gerdau, massas e áreas dos demais) ficam só nos dados de teste e servem de conferência do cálculo. Nenhum PDF de fabricante entra no repositório.
- Quando o catálogo não informa uma cota necessária, ela é adotada por norma e fica explícita no arquivo de dados, com a observação na família: raio interno de dobra dos formados a frio igual a t (1,5t acima de 6,3 mm, NBR 6355:2012, Anexo A), raio externo dos cantos dos tubos igual a 2t, espessura média da mesa dos perfis U e I padrão americano conforme a NBR 15980:2011.
- Eixos da seção: x horizontal e y vertical pelo centroide, como nos catálogos de perfis (X-X é a maior inércia de um I em pé). O modelo plano escolhe o eixo de flexão na conversão (`BendingAxis.X` por padrão).
- Seções paramétricas não têm unidade própria: as propriedades saem na unidade das dimensões informadas. Os perfis de catálogo montam a seção em metros.
- Materiais no sistema do núcleo (kN e m): tensões e módulos em kN/m², peso específico em kN/m³. Cada propriedade cita o item da norma. Concreto entra no solver com o módulo secante Ecs.

## Como o cálculo é feito

- **Área, centroide, inércias, produto de inércia e módulos elásticos:** contorno real da seção (polígonos com arcos discretizados de forma a conservar a área), pelas fórmulas de polígono. Vale para raios de concordância, mesas inclinadas e dobras.
- **Módulo plástico:** linha que divide a área ao meio, achada por bisseção, com recorte do contorno.
- **Torção J:** solução de Saint-Venant no retângulo; Bredt nos tubos; parede fina aberta (Σ b·t³/3, com a espessura variável nas mesas inclinadas e o comprimento desenvolvido nos dobrados); El Darwish e Johnston (1965) no I laminado de mesas paralelas.
- **Centro de cisalhamento e Cw:** área setorial na linha média para as seções de chapa única (U, U enrijecido, L, Z); fórmulas fechadas no I, no U laminado, no T e na cantoneira.

## Por quê

Um catálogo só de cotas é pequeno, fácil de conferir contra o catálogo impresso e fácil de ampliar. Calcular tudo internamente dá um critério único para todos os fabricantes e evita carregar erros de tabela (a da Gerdau tem duas esbeltezes trocadas; a de tubos da ArcelorMittal tem pesos fora da série). Manter o catálogo fora do núcleo deixa o `Reacao.Core` pequeno.

## Limites desta versão

- Cantoneiras laminadas e perfis U e I padrão americano: os catálogos e a NBR 15980 não informam os raios de laminação. As cotas `r1` e `r2` do arquivo de dados são raios equivalentes, calibrados pela massa tabelada (ver `docs/catalogos.md`); a geometria continua sendo o único dado guardado e a massa calculada fecha com a tabelada.
- J de parede fina subestima a torção dos perfis laminados de mesas inclinadas, porque não conta as junções alma-mesa.
- Cw do I de mesas inclinadas e do U laminado usa a espessura média da mesa. Tubos retangulares não têm Cw.
- Seções de parede fina ramificadas (I e T) usam fórmulas fechadas; não há ainda um solver setorial geral.
- Áreas de cisalhamento ainda não calculadas.
- O `Section` do núcleo só tem A e I; o modelo espacial vai precisar de Iy, J e orientação da seção.

## Próximos passos

Perfis soldados (CS, CVS, VS), Z e cartola formados a frio, cantoneiras de abas desiguais, raios de laminação pela NBR 15980, áreas de cisalhamento para o elemento de Timoshenko.
