# ADR 0004 — Catálogo de seções e materiais (Reacao.Catalogs)

- **Situação:** proposta (aguarda revisão do João)
- **Data:** 30/11/2026

## Decisão

- Projeto próprio `Reacao.Catalogs`, que depende só do `Reacao.Core`. O solver não conhece o catálogo: ele continua recebendo `Section` e `Material` do núcleo, e a conversão fica em `CoreAdapters` (`ToCoreSection`, `ToCoreMaterial`).
- Eixos da seção: x horizontal e y vertical pelo centroide, como nos catálogos de perfis (X-X é a maior inércia de um I em pé). O modelo plano escolhe o eixo de flexão na conversão (`BendingAxis.X` por padrão).
- Seções paramétricas não têm unidade própria: as propriedades saem na unidade das dimensões informadas. Para o solver, informar em metros.
- Perfis de catálogo guardam os valores do fabricante na unidade do catálogo (mm, cm², cm⁴...) e entregam `Properties` em metros. **Vale o valor tabelado**, não o calculado: é o que o engenheiro confere no catálogo.
- A geometria calculada serve de conferência: um teste recalcula todas as bitolas pela seção I paramétrica (com raio de concordância) e compara com a tabela.
- Dados de catálogo ficam em JSON embutido (`src/Reacao.Catalogs/Data`), um perfil por linha, com a fonte e a revisão no cabeçalho. Só entram números (dimensões e propriedades); o PDF do fabricante não entra no repositório.
- Materiais no sistema do núcleo (kN e m): tensões e módulos em kN/m², peso específico em kN/m³. Cada propriedade cita o item da norma.
- Concreto entra no solver com o módulo secante Ecs.

## Por quê

Manter o catálogo fora do núcleo deixa o `Reacao.Core` pequeno e permite acrescentar fabricantes e normas sem tocar no solver. Usar o valor tabelado evita diferença entre o memorial do Reação e o catálogo; recalcular tudo em teste pega erro de transcrição e valida as fórmulas das seções paramétricas.

## Limites desta versão

- Seções U, L, T, Z e tubo retangular com cantos vivos (sem raios de laminação ou de dobra).
- Constante de torção de seções abertas por parede fina (Σ b·t³/3), exceto o I laminado, que usa El Darwish e Johnston (1965).
- Constante de empenamento Cw só para I e seções circulares. Centro de cisalhamento e áreas de cisalhamento ainda não calculados.
- O `Section` do núcleo só tem A e I; o modelo espacial vai precisar de Iy, J e orientação da seção.

## Próximos passos

Cantoneiras, perfis U e tubos de catálogo; perfis soldados (CS, CVS, VS); formados a frio (NBR 6355); áreas de cisalhamento para o elemento de Timoshenko; arquivo de catálogo do usuário.
