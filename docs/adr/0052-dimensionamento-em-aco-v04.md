# ADR 0052 — Dimensionamento em aço da v0.4: trilha, barras compostas, flexão e viga mista

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-08
- Frente: normas, a pedido do consolidador (v0.4)

## Contexto

O consolidador pediu a verificação de barras compostas comprimidas pela NBR 8800 e pela NBR 14762, a viga mista com laje (anexo de vigas mistas da NBR 8800) e a viga alveolar (ADR 0053). É a primeira verificação de resistência do Reação, então traz junto a infraestrutura da trilha de cálculo (ADR 0019).

Edições usadas: **ABNT NBR 8800:2024** (com a errata 1 de 2025) e **ABNT NBR 14762:2010**, que segue vigente. A ADR 0051 citava a edição de 2008 por engano e foi revista junto.

## Decisões

### 1. Trilha de cálculo (`Reacao.Codes.Trail`)

- `CalcStep` é o passo da ADR 0019. Tem identificador estável, título, fórmula em notação própria, símbolos (`TrailSymbol`, com unidade, significado e o passo de origem), valor, unidade, `NormReference`, livros (`BookReference`), comentário e conclusão (`TrailVerdict`, com o aproveitamento). Os passos formam árvore (`Add`, `Find`, `All`, `ToText`).
- A trilha fica no `Reacao.Codes`, e não no núcleo, porque só o dimensionamento a usa por enquanto. Se o motor precisar dela (modo didático da ADR 0019, item 4.3), o tipo desce para o núcleo sem mudar a forma.
- **Bibliografia:** o cadastro único é `src/Reacao.Codes/Data/bibliografia.json`, embutido na biblioteca (`Bibliography.Find`). A ADR 0019 o punha ao lado de `docs/referencias.md`; ele fica no código porque a trilha precisa ler o cadastro em tempo de execução. `docs/referencias.md` aponta para ele. Um teste confere que todo livro citado na trilha existe no cadastro.

### 2. Compressão pela NBR 8800:2024 (`Nbr8800Compression`)

- **Resistência:** N_c,Rd = χ·A_ef·f_y/γ_a1 (5.3.2), com χ de 5.3.3, área efetiva dos elementos planos pelas Tabelas 4 e 5 (5.3.4.2) e dos tubos circulares por 5.3.4.3.
- **Força de flambagem (5.3.5):** com os comprimentos destravados, sem K, como na edição de 2024.
  - Dupla simetria: menor entre as duas flexões e a torção.
  - Monossimetria: flexão no eixo que não é de simetria e flexo-torção (5.3.5.2).
  - Seção assimétrica: menor raiz da cúbica de 5.3.5.3, por bisseção.
  - A cantoneira simples (5.3.5.4) fica para depois.
- **Barra composta (5.3.6):**
  - ℓ/r_min ≤ 3/4·(L/r)0, com pelo menos duas ligações intermediárias uniformemente espaçadas (5.3.6.1); ligações de extremidade soldadas ou com parafusos protendidos (5.3.6.2).
  - Esbeltez modificada N_e,m (5.3.6.3): a) parafusos só apertados; b) soldadas ou protendidas, com o patamar de ℓ/r_min ≤ 40 e K_i = 0,50 (dupla cantoneira em T), 0,75 (dois perfis U em I) ou 0,86 (os demais).
  - N_e,m substitui a flexão no eixo perpendicular às presilhas e entra também na flexo-torção da dupla cantoneira.
- **Presilhas:** nenhuma das duas normas dá uma força para dimensionar a presilha. A verificação das presilhas é a quantidade, o espaçamento uniforme, o limite de ℓ/r_min e o tipo das ligações de extremidade. A ligação da presilha em si fica com a frente de ligações.
- **Seções:** `BuiltUpSections.DoubleAngleT` monta a dupla cantoneira em T a partir de uma cantoneira e da espessura da chapa (abas como grupo AL3 da Tabela 4).

### 3. Compressão pela NBR 14762:2010 (`Nbr14762`)

- N_c,Rd = χ·A_ef·f_y/γ com γ = 1,20 e a mesma curva χ (9.7.2). N_e por 9.7.2.1 e 9.7.2.2 com os comprimentos efetivos K·L, que a 14762 mantém.
- A_ef pelo método da largura efetiva (9.2.2.1) com σ = χ·f_y; k = 4,0 para elemento AA e 0,43 para AL uniformemente comprimido. O método da seção efetiva (9.7.2-b) não entra.
- Limites: KL/r ≤ 200 (9.7.4); barra composta com presilhas, cada perfil abaixo da metade da esbeltez máxima do conjunto, e com travejamento em treliça, abaixo da máxima, com o travejamento abaixo de 140 (9.7.5); tração, L/r ≤ 300 também por perfil (9.6.3).
- A flambagem distorcional (9.7.3) não é verificada. A seção assimétrica (9.7.2.3) recusa com `NotSupportedException`.

### 4. Flexão e cortante pela NBR 8800:2024 (`Nbr8800Flexure`)

- Perfil I duplamente simétrico, laminado ou soldado: FLT, FLM e FLA pelo Anexo D, com C_b de 5.4.2.3, tensão residual de 30 % de f_y e o teto de 1,5·W·f_y/γ_a1 (5.4.2.2).
- Cortante por 5.4.3.1, com k_v de alma sem enrijecedor ou com enrijecedores a a/h.
- Alma esbelta (Anexo E) recusa com `NotSupportedException`. A flexão serve à fase de construção da viga mista e à flambagem lateral da viga alveolar.

### 5. Viga mista pela NBR 8800:2024, Anexo L (`Nbr8800CompositeBeam`)

- **Escopo:** viga biapoiada, perfil I duplamente simétrico de alma compacta (h/tw ≤ 3,76·√(E/fy)), laje maciça ou com altura de fôrma h_F, conectores pino com cabeça.
- **Numeração do anexo:** no PDF de 2024 os títulos do Anexo L são impressos como L.5 a L.8, mas o próprio texto remete a eles como L.1 a L.4. O código e a trilha citam a numeração impressa (por exemplo, L.6.3.1.1.1 para o momento resistente). Quando a errata corrigir, muda só o texto das referências.
- **Conteúdo:**
  - largura efetiva (L.6.2.1.1);
  - Q_Rd do conector com R_g e R_p (L.8.2.1);
  - momento resistente nos casos a), b) e c) (L.6.3.1.1.1), com β_vm = 1;
  - grau mínimo de interação com c_p, c_r, η0 e η_lim (L.6.3.1.1.2);
  - I_ef de curta e longa duração (L.5.2.2.1, com α_E triplicado);
  - tensão em serviço na construção não escorada (L.6.3.2-b);
  - disposição dos conectores (L.8.3.3, L.8.3.4 e L.8.4.1).
- **Fora do escopo:**
  - alma semicompacta (L.6.3.1.2);
  - vigas contínuas e momento negativo;
  - fôrma de aço com nervuras (R_g e R_p ficam como dados de entrada);
  - cisalhamento longitudinal da laje (L.5.3.4);
  - flechas (a trilha entrega I_ef para a frente de análise).

## Consequências

- A interface ainda não chama nada disto: o dimensionamento por barra entra na tela quando a frente de interface montar a aba de verificações. Até lá, a API e a trilha estão prontas e testadas.
- Os testes usam Pfeil, 8. ed. (Problemas 5.8.9a e 10.5.1). O livro segue a edição de 2008, então os testes dizem onde a 2024 muda o número: χ sem arredondamento de tabela e Q_Rd limitado por R_p = 0,75.
- Cada verificação nova da v0.4 segue o mesmo molde: passo raiz com a conclusão, subpassos com o item da norma e teste com a fonte.
