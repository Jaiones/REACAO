# ADR 0202 — Verificação de barras de madeira pela NBR 7190-1:2022

- Situação: aceita
- Data: 22/12/2026
- Frente: Normas

## Contexto

O programa já tinha as classes de madeira (D20 a D60 da Tabela 2 e C14 a C50 da Tabela 3) e os critérios de madeira na Configuração, mas nenhuma barra de madeira era verificada: a tela de verificação filtra a madeira para fora.

## Decisão

1. `Reacao.Codes.Timber.TimberMemberDesigner` implementa `IMemberDesigner` e verifica as barras com `MaterialKind.Timber`. A classe sai do nome do material (`TimberClasses.Find`).
2. As expressões da NBR 7190-1:2022 ficam em `Nbr7190`, com o item citado em cada passo da trilha: k_mod (5.8.4), γ_w (5.8.5), tração (6.3.2), compressão (6.3.3), flexão (6.3.4 e 6.3.5), flexotração (6.3.6), flexocompressão (6.3.7), cisalhamento (6.4.2), esbeltez (6.5.3 e 6.5.4), estabilidade (6.5.5) e estabilidade lateral da viga retangular (6.5.6, β_M com β_E = 4 e γ_f = 1,4, igual à Tabela 8).
3. Nas classes da Tabela 2, f_t0,d = f_m,d = f_c0,d (6.2.2 e 6.3.4) e E_0,05 = 0,7·E_0,med (5.8.7). Nas coníferas, f_m,k, f_t0,k e E_0,05 vêm da Tabela 3, guardados em `Nbr7190` porque `TimberClass` não os tem. Se o Catálogo os acrescentar a `TimberClass`, a tabela sai de `Nbr7190`.
4. O critério de madeira ganha três opções próprias (`TimberCriteriaKeys`): classe de carregamento 1 a 5 (padrão 2, longa duração), classe de umidade 1 a 4 (padrão 1) e madeira colada (βc = 0,1; serrada ou roliça βc = 0,2). Desde 25/12/2026 a colada leva também o k_mod3 de 6.7.4.9 nas resistências (padrão 0,95; `timber.kmod3`), e não no E_0,ef. Os campos estão em `TimberCriteriaFields`, no mesmo contrato do aço e do concreto. Gravá-los usa as `options` do critério (formato 14), sem formato novo.
5. A seção é reconhecida pelas propriedades: retângulo quando b·h = A, com h = √(12·I_y/A) e b = √(12·I_z/A), e círculo quando I_y = I_z = π·d⁴/64. Assim valem a seção do catálogo, a paramétrica e a digitada.

## Consequências

- A Interface liga a tela de verificação e os campos da aba Madeira (`TimberCriteriaFields`).
- Uma única classe de carregamento vale para todas as combinações. Tirar a classe da ação variável principal de cada combinação pede a duração no caso de carga (formato novo).
- Ficam para depois: flecha com k_def, compressão normal às fibras, entalhes, torção, peças compostas (6.7 e 6.8) e ligações (seção 7).
