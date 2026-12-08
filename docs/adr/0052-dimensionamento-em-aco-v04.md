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
  - Cantoneira simples conectada por uma aba (5.3.5.4): comprimento equivalente de treliça plana ou espacial, com o acréscimo e o mínimo da aba menor conectada; com b/t acima de 0,71·√(E/fy), soma a flexo-torção pelo eixo de simetria (só abas iguais; abas desiguais nesse caso pedem a cúbica de 5.3.5.3 com as propriedades principais).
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
- Método da seção efetiva (9.7.2-b) opcional, com k_ℓ informado (Tabela 9 ou 10, ou análise).
- Seção assimétrica (9.7.2.3) pela mesma cúbica da NBR 8800.
- Flambagem distorcional (9.7.3): N_dist é dado de entrada, porque a norma pede análise de estabilidade elástica (faixas finitas, por exemplo); a Tabela 11 (dispensa para U e Z enrijecidos) está no código com interpolação dupla.

### 4. Flexão e cortante pela NBR 8800:2024 (`Nbr8800Flexure`)

- Perfil I duplamente simétrico, laminado ou soldado: FLT, FLM e FLA pelo Anexo D, com C_b de 5.4.2.3, tensão residual de 30 % de f_y e o teto de 1,5·W·f_y/γ_a1 (5.4.2.2).
- Cortante por 5.4.3.1, com k_v de alma sem enrijecedor ou com enrijecedores a a/h.
- Alma esbelta pelo Anexo E (perfil I soldado duplamente simétrico): escoamento da mesa tracionada, FLT e FLM com k_pg, e o limite de h/tw de E.5.3. Como no Anexo L, o PDF imprime os títulos como E.5 e E.6; o código cita a numeração impressa.

### 4b. Demais seções do Anexo D (`Nbr8800FlexureShapes`)

- **I monossimétrico:** FLT por D.2.8-b, com r_yTc do T comprimido, β1, β2, β3 e C_w próprios, nos limites de D.2.8-i. FLM pela mesa comprimida. FLA com o λ_p em função de h_c/h_p.
- **Eixo de menor inércia (D.2.8-c e d):** FLM de I, H e U. No U com a alma comprimida, FLA com W_ef de 5.3.4.2 (χ = 1).
- **Perfil U em relação a x:** pelo próprio `Nbr8800Flexure`, com `ISection.Channel`, que troca C_w e o λ da FLM. Vale para U carregado pelo centro de cisalhamento, como exige a Tabela D.1.
- **T (D.2.3) e dupla cantoneira em T (D.2.4):** a extremidade livre da alma, comprimida ou tracionada, decide quais estados-limite entram.
- **Sólidas (D.2.5 e Tabela D.1), tubo circular (D.2.6) e tubo retangular e caixão (D.2.7 e Tabela D.1).**
- **Teto de 5.4.2.2 (1,5·W·f_y/γ_a1) em todas.** Na seção sólida circular ele governa sobre M_pl, porque Z/W = 1,70.
- **Contenção de torção de vigas** (4.12.3.6 e 4.12.3.7) em `Nbr8800.TorsionalBracing`. Devolve M_br e S_Tb; S_Tb fica infinito quando a alma sem enrijecedor não tem rigidez à distorção suficiente.

### 4c. Quarta parte: o que ainda faltava

- **Alma esbelta (Anexo E):** também no I monossimétrico e no caixão/tubo retangular (E.6.4, k_c = 4). O núcleo do Anexo E foi generalizado para mesas e módulos diferentes.
- **Flambagem lateral com M_cr de análise de estabilidade (D.2.8-k):** a FLT usa o procedimento alternativo de D.2.1 (χ_FLT), no I e no monossimétrico.
- **Cantoneira de abas desiguais com b/t alto:** flexo-torção pela cúbica de 5.3.5.3, com as propriedades principais calculadas pelas chapas e o centro de cisalhamento no encontro das abas.
- **Cortante em todas as seções de 5.4.3** (`Nbr8800Shear`). Também a verificação dos enrijecedores transversais (5.4.3.1.3).
- **Torção (5.5.2):** tubos circulares e retangulares, interação com N, M e V, e verificação por tensões de seção qualquer.
- **Área líquida (5.2.4)** pelas cadeias de furos, com s²/(4g).
- **NBR 14762:** k_ℓ pela Tabela 9.
- **Viga mista:**
  - M_cr da distorção pelo mecanismo U invertido (L.6.5.3 a L.6.5.6), com λ_dist = √(M_Rk⁻/M_cr) e χ_dist = 1 até 0,4;
  - flecha da biapoiada com I_ef (L.5.2.3);
  - treliça mista (L.6.3.1.1.1-d e L.5.2.2.2);
  - laje alveolar (R_g = 0,90 e disposições de L.6.8) e pré-laje (L.6.7);
  - largura mínima da nervura com mais de um pino (L.6.6.1-c).
- **O que fica fora, por não caber num cálculo fechado:**
  - N_dist da NBR 14762, que pede análise de estabilidade;
  - 5.3.6.4, que também pede análise de estabilidade;
  - tensões de empenamento de seção aberta com torção;
  - ligações mistas do Anexo O, que são da frente de ligações.

### 4d. Sexta parte: NBR 14762 além da compressão, forças localizadas e seção variável

- **NBR 14762:**
  - tração (9.6.2, com os C_t e a área líquida);
  - flexão pelo MSE (9.8.2.1 a 9.8.2.3), com M_ℓ pela Tabela 12 ou por faixas finitas sob flexão e M_e de 9.8.2.2;
  - dispensa da distorcional pela Tabela 14;
  - cortante (9.8.3), interação (9.8.4) e I_ef (9.8.5);
  - ligação de dois U em I (9.8.6) e flexão composta (9.9).
- **Faixas finitas:** aceitam tensão variável na seção. A flexão usa tensão 1 na fibra comprimida e M = σ_cr·W_c. O mínimo local bate com a Tabela 12 a menos de 5 %.
- **NBR 8800, 5.7:** flexão local da mesa, escoamento local da alma, enrugamento, flambagem lateral da alma, instabilidade por par de forças, painel de alma e enrijecedores (5.7.9.4 e 5.7.9.5).
- **NBR 8800, Anexo G:**
  - tração e compressão pela seção de menor altura, com N_ex e N_ez de análise racional;
  - flexão com os parâmetros de esbeltez da maior seção (G.8.2). Como as mesas são constantes, o momento na seção verificada é o da maior seção vezes W_x,verificada/W_x,maior. É a mesma tensão-limite na mesa comprimida; trata-se de uma leitura nossa de G.8, que a norma não detalha.

### 4e. Sétima parte

- **NBR 14762, MLE na flexão:** `Nbr14762EffectiveWidth` para U e Z pela linha média.
  - Alma pela Tabela 5 sob gradiente.
  - Mesa comprimida com enrijecedor de borda (9.2.3, I_s/I_a, k e d_s) ou livre (Tabela 6).
  - Linha neutra efetiva por iteração.
  - A FLT usa σ = χ_FLT·f_y na fibra comprimida.
  - Conferência: o MLE fica a menos de 5 % do MSE com a Tabela 12 num U enrijecido típico.
- **NBR 14762, casos especiais:**
  - shear lag pela Tabela 7;
  - terças com painel (Anexo F), com R da Tabela F.1 e as condições geométricas;
  - vigas mistas de perfis formados a frio (Anexo G da 14762): elástico com a seção homogeneizada da NBR 8800 e a alma com b_ef = b; λ_dist ≤ 0,561 no momento negativo.
- **NBR 8800:**
  - conector em perfil U laminado ou formado a frio (L.8.2.2);
  - fadiga (Anexo H): Tabela H.1 por categoria, C' e C'', parafusos, dispensas de H.6.5 e H.6.6 e o limite de H.6.2.

### 4a. Tração e flexocompressão (`Nbr8800Tension`, `Nbr8800Combined`)

- Tração (5.2.2): escoamento da seção bruta e ruptura da líquida efetiva. C_t pelos casos de 5.2.5 da 2024 (soldas transversais, seção aberta com o mínimo A_c/A_g, chapa com soldas longitudinais e tubos). Barra redonda rosqueada (5.2.7 com a área efetiva de 0,75·A_b de 6.3.2.2) e chapa ligada por pino (5.2.6.1, sem a pressão de contato, que é de ligações).
- Flexocompressão e flexo-tração: as duas equações de interação de 5.5.1.2. Os momentos de segunda ordem vêm da análise (P-Delta do motor); a classe só combina os esforços com os resistentes.

### 5. Viga mista pela NBR 8800:2024, Anexo L (`Nbr8800CompositeBeam`)

- **Escopo:** perfil I duplamente simétrico de alma cheia, compacta (plástico) ou semicompacta (elástico, L.6.3.1.2), laje maciça ou com fôrma de aço, conectores pino com cabeça. Vigas contínuas e semicontínuas pelo trecho: `EquivalentSpan` dá a distância entre pontos de momento nulo de L.6.2.2 e β_vm é propriedade da viga.
- **Numeração do anexo:** no PDF de 2024 os títulos do Anexo L são impressos como L.5 a L.8, mas o próprio texto remete a eles como L.1 a L.4. O código e a trilha citam a numeração impressa (por exemplo, L.6.3.1.1.1 para o momento resistente). Quando a errata corrigir, muda só o texto das referências.
- **Conteúdo:**
  - largura efetiva (L.6.2.1.1);
  - Q_Rd do conector com R_g e R_p (L.8.2.1);
  - momento resistente nos casos a), b) e c) (L.6.3.1.1.1), com β_vm = 1;
  - grau mínimo de interação com c_p, c_r, η0 e η_lim (L.6.3.1.1.2);
  - I_ef de curta e longa duração (L.5.2.2.1, com α_E triplicado);
  - tensão em serviço na construção não escorada (L.6.3.2-b);
  - disposição dos conectores (L.8.3.3, L.8.3.4 e L.8.4.1), com as regras da fôrma de aço;
  - alma semicompacta: M_Rd elástico pela seção homogeneizada sem concreto tracionado, o menor entre α_E e 3·α_E (fluência), e a construção não escorada de L.6.3.2-c;
  - momento negativo (L.6.4: armadura mais perfil, limites de b/t e h_p/t_w, conectores ΣQ_Rd ≥ T_ds) e flambagem lateral com distorção pelo λ_dist simplificado de L.6.5.7, com C_dist informado das Tabelas L.1 a L.3;
  - fôrma de aço: R_g e R_p de L.8.2.1.2 e L.8.2.1.3, limites de L.6.6.1; o concreto das nervuras é desprezado também com nervuras paralelas (a favor da segurança);
  - cisalhamento longitudinal da laje (L.5.3.4 a L.5.3.6), pelas seções a-a ou e-e prontas ou por uma superfície informada.
- **Fora do escopo:** flechas (a trilha entrega I_ef para a frente de análise), M_cr da distorção por análise (L.6.5.3; só o caminho simplificado), lajes alveolares e treliças mistas.

## Consequências

- A interface ainda não chama nada disto: o dimensionamento por barra entra na tela quando a frente de interface montar a aba de verificações. Até lá, a API e a trilha estão prontas e testadas.
- Os testes usam Pfeil, 8. ed. (Problemas 5.8.9a e 10.5.1). O livro segue a edição de 2008, então os testes dizem onde a 2024 muda o número: χ sem arredondamento de tabela e Q_Rd limitado por R_p = 0,75.
- Cada verificação nova da v0.4 segue o mesmo molde: passo raiz com a conclusão, subpassos com o item da norma e teste com a fonte.
