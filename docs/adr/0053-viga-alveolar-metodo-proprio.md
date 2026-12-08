# ADR 0053 — Viga alveolar por método próprio

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-08
- Frente: normas, a pedido do consolidador (v0.4)

## Contexto

A NBR 8800:2024 não traz as expressões de vigas casteladas nem celulares. O Anexo F (F.2) pede que aberturas na alma sejam calculadas por procedimento baseado em princípios reconhecidos da engenharia e cita, na bibliografia, o AISC Design Guide 2 (Darwin), o SCI P355 (Lawson e Hicks) e Veríssimo, Fakury e Ribeiro (2006). Para aberturas circulares isoladas sem reforço, F.3 dá regras de geometria, mas não o caso de aberturas em série.

O consolidador pediu um método próprio documentado em ADR.

## Decisão

`Reacao.Codes.Methods.CastellatedBeam` verifica cada abertura de uma viga alveolar de perfil I duplamente simétrico, hexagonal (castelada) ou circular (celular), com os esforços de cálculo no centro da abertura. As resistências usam f_y/γ_a1 e a curva χ da NBR 8800 (5.3.3). São cinco verificações:

| # | Verificação | Modelo | Fonte |
| --- | --- | --- | --- |
| 1 | Flexão global | Os dois tês formam um binário: N_t = M/z ≤ A_t·f_y/γ_a1, com z entre os centros dos tês | Darwin DG2 |
| 2 | Cortante | Alma dos dois tês: 2·0,60·f_y·t_w·h_t/γ_a1 (V_pl de 5.4.3.1 com a altura do tê, alma admitida compacta) | NBR 8800, 5.4.3.1 |
| 3 | Vierendeel | Cada tê leva V/2 e o momento secundário (V/2)·(a/2); interação linear com a força axial: N_t/N_t,Rd + M_v/M_pl,t,Rd ≤ 1. O comprimento a é o trecho reto a_0 na hexagonal e 0,45·D na celular (abertura retangular equivalente) | Darwin DG2; SCI P355 |
| 4 | Cisalhamento horizontal do montante | V_h = V·s/z ≤ 0,60·f_y·t_w·w/γ_a1, com w a largura mínima do montante | Darwin DG2 |
| 5 | Flambagem do montante | Escora de largura w e espessura t_w, comprimento L_e = 0,5·√(w² + h_o²), resistência χ·t_w·w·f_y/γ_a1 sob V_h | SCI P355; Kerdal e Nethercot (1984) |

### Por que assim

- **Simples e a favor da segurança:** a interação linear no tê ignora a folga da interação plástica, e o montante como escora dispensa as expressões empíricas de cada referência.
- **Conferível à mão:** cada verificação é uma conta de resistência dos materiais, então o estudante acompanha a trilha sem tabelas de terceiros.
- **Alinhado à norma brasileira:** γ_a1 e a curva χ são os da NBR 8800, como pede F.2.

### Limites

- Só perfil I duplamente simétrico, sem reforço de abertura e sem laje (viga alveolar mista fica para depois).
- A flambagem lateral com torção sai de `CastellatedBeam.LateralTorsional`, que passa a seção líquida (dois tês, `CastellatedSection.NetSection`) ao `Nbr8800Flexure`. A flambagem do montante com momento (Darwin DG2, com fórmulas próprias para almas muito esbeltas) não entra.
- Não há exemplo de livro com a mesma combinação de verificações; o teste confere cada número com cálculo à mão a partir das fórmulas acima. Quando houver um exemplo publicado (Veríssimo et al. 2006 ou ensaio), entra como benchmark em `docs/benchmarks.md`.

## Consequências

- O passo raiz da trilha cita NBR 8800:2024, F.2, e os livros do cadastro (`darwin-dg2`, `sci-p355`, `kerdal-nethercot-1984`).
- Trocar o modelo (por exemplo, interação plástica no tê ou a fórmula do montante do DG2) é mudança desta ADR, não do código só.
