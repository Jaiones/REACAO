# ADR 0046 — Formato `.reacao` versão 3: eixos, níveis e orientação do perfil

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-02
- Frente: normas, critérios e cargas (dona do formato, ADR 0015), a pedido da interface (issues #28 e #25)

## Contexto

A interface precisa guardar dados do projeto que não entram no cálculo:

- os eixos estruturais (A, B, 1, 2…) e os níveis com nome (Térreo, Cobertura…), que o engenheiro cria e espera rever ao abrir o arquivo (issue #28);
- a orientação do perfil, para desenhar a barra em pé ou deitada (issue #25, parte 2). `CoreAdapters.ToCoreSection` já sabia pôr o perfil deitado, mas a `Section` guardava só as propriedades.

No PR #26, um campo novo do núcleo que a ponte do editor não conhecia sumia ao desfazer e salvar. Por isso a ponte e o teste de forma entram no mesmo PR.

## Decisões

1. **Eixos e níveis no `StructuralModel`.**
   - `GridAxis`: nome, ponto inicial e final no plano XY e faixa opcional em Z (`MinZ`, `MaxZ`).
   - `Level`: nome e cota Z.
   - Nomes únicos, sem diferenciar maiúsculas. O eixo exige dois pontos distintos e, havendo faixa, `MinZ < MaxZ`.
   - São só referência de desenho: o solver não os lê e nenhum resultado muda com eles.
2. **Orientação na `Section`, como propriedades `init`** (não entram no construtor, para não quebrar quem já cria seções).
   - `AxisOnLocalY` (`SectionAxis.X` em pé, `Y` deitado, nulo = desconhecido) diz qual eixo do perfil, como o catálogo o nomeia, ficou em torno do y local.
   - `Profile` (`CatalogReference`: catálogo e designação) diz de onde o perfil saiu; nulo para seção digitada ou paramétrica.
   - O cálculo continua usando só as inércias já atribuídas aos eixos locais.
   - Como a `Section` é registro, a mesma geometria em pé e deitada são seções diferentes, como devem ser.
3. **`CoreAdapters.ToCoreSection` preenche os dois campos.** A referência só é preenchida para perfil de catálogo, achado pela própria instância em `ProfileCatalogs.All`.
4. **Formato 3.** O arquivo ganha `gridAxes` e `levels`, omitidos quando vazios, e os campos novos da seção, omitidos quando nulos. Um modelo sem eixos, sem níveis e sem orientação grava o mesmo JSON de antes, mudando só o número do formato.
5. **Migração da 2 (e da 1) na leitura.** Não há o que inferir: eixos e níveis ficam vazios e a orientação fica desconhecida. As notas da migração avisam que a vista supõe perfil em pé.
6. **Ponte do editor.**
   - `ModelDocument` ganha `GridAxes` e `Levels` (listas imutáveis), e `ModelBridge` os leva nos dois sentidos.
   - A seção passa inteira com a barra, por ser registro.
   - `CoreCopy.WithSection` troca propriedades geométricas sem perder a orientação e a referência; `new Section(...)` as perderia.
   - `CoreShapeGuardTests` passa a travar a forma de `Section`, `CatalogReference`, `GridAxis`, `Level` e as coleções do modelo.
   - Testes de ida e volta cobrem a ponte, o texto do arquivo e a sequência editar, salvar, desfazer e salvar na sessão.

## Consequências

- Um programa anterior recusa arquivos da versão 3 (regra da ADR 0009).
- O exemplo embutido `galpao-20x18.reacao` foi regravado na versão 3; só o número do formato mudou.
- A interface ainda precisa desenhar os eixos e níveis e usar a orientação na vista 3D. As linhas das issues #28 e #25 em `docs/limitacoes.md` dizem isso.
- A parte 1 da issue #25 (contorno público das seções no catálogo) não faz parte desta decisão.
