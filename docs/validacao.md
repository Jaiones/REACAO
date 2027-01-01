# Validação do Reação para a versão 1.0

Este documento junta as comparações do Reação com exemplos resolvidos de livros, normas, apostilas e outros programas. Para cada uma, diz a fonte, o valor publicado, o do Reação e a causa de cada diferença. Os detalhes, as tabelas completas e as soluções fechadas do motor de cálculo estão em [benchmarks.md](benchmarks.md). Os casos que rodam a cada PR estão em [validacao-publica.md](validacao-publica.md).

Livros, normas e PDFs com direitos autorais não entram no repositório. Cada teste cita a fonte (autor, edição, exemplo e página) e guarda só os números necessários para a comparação.

Como ler a coluna "Causa":

- **Edição**: a fonte usa outra edição da norma.
- **Método**: a fonte e o Reação seguem caminhos de cálculo diferentes, ambos aceitos.
- **Arredondamento**: a fonte arredonda um valor intermediário.
- **Falta no Reação**: o Reação deixa de verificar algo ou calcula com um dado errado. Uma falta contra a segurança vai à frente dona e fica registrada aqui até ser corrigida.

## Resumo

Quadro único do que já foi comparado com número publicado por outra pessoa. "Maior diferença" é a do Reação contra a fonte com os mesmos dados; erro da fonte fica nas tabelas de cada seção. Atualizado em 26/12/2026.

| Assunto | Fonte | Maior diferença | Causa | Erro do Reação achado, contra a segurança |
|---|---|---|---|---|
| Análise (barras, cascas, sólidos, dinâmica, não linear) | McKenzie, Martha, Hibbeler, Logan, Timoshenko e Gere, AFNOR SSLL, SAP2000, Advance Design, Code_Aster e outras | Iguais ou dentro do arredondamento publicado | Arredondamento | Um, no Martha 10.7 (cortante junto ao apoio da linha de influência), corrigido |
| Pórticos de aço em 2ª ordem | Ziemian e Ziemian, 22 pórticos | P-Delta 3,4% | Método: barra sem dividir perto da carga crítica | Nenhum |
| Estabilidade global (γz e P-Delta) | Timoshenko e Gere 1.2; Paiva (UFRJ, 2023); Cunha (UFMG, 2017) | γz igual; P-Delta 5% acima no 1º andar | Método: a fonte não conta a curvatura do pilar carregado (P-δ) | Nenhum |
| Vento em galpão (zonas, q) | Pinheiro; Calil e Molina; PUC Goiás; galpões da UFRJ (2012) e da UFMG (2017) | Coeficientes iguais nas duas águas; q 6% e, na UFMG, 10% abaixo | A fonte lê o q numa altura maior que a real | Um no gerador (h do oitão), corrigido |
| Vento em telhado múltiplo | Gomes (UFMG, 2017) | 3ª água −0,6 contra −0,4 | Decisão do Reação depois do túnel virtual (ADR 0120, 20) | Nenhum (lado seguro) |
| Vento dinâmico | Santos (UTFPR, 2019), 21 pavimentos | q(z) e resposta iguais com o mesmo ξ | Edição: ξ 1,53 na de 1988 e cerca de 3,6 na de 2023 | Nenhum |
| Concreto: vigas (flexão e cortante) | Bastos (UNESP); Trajano (UFRJ, 2009); Paiva (UFRJ, 2023) | 0,05 cm² | Arredondamento | Nenhum |
| Concreto: pilares em flexão oblíqua | Bastos; Trajano (UFRJ, 2009), com CYPECAD | 0,1% em Bastos; 3 cm² contra o ábaco ou o CYPECAD | Leitura de ábaco; o CYPECAD arredonda para barras comerciais | Nenhum |
| Concreto: lajes maciças e nervuradas | Trajano (UFRJ, 2009), com SAP2000; Paiva (UFRJ, 2023) | 3% no apoio, 1% no vão (malha de 0,5 m) | Malha | **Sim**: a armadura negativa lia o centro da casca, 26% abaixo com malha de 0,5 m e 47% com 1 m; e a laje fina que pede armadura de compressão saía "atende"; corrigidos |
| Concreto: flecha de laje maciça | Arruda (UFMG, 2018); Pinto (UFMG, 2015), com a flecha medida na obra; MacGregor 9-5 (ACI 318, só a parte comum) | 1% na rigidez e na flecha elástica; 2,5% na total | Arredondamento da fonte | Contra a medida, 2,5 para 3,5 cm numa laje e 10,4 para 5,0 cm na outra (ver a sexta rodada) |
| Concreto: prédio inteiro (cargas nos pilares e vigas) | Trajano (UFRJ, 2009), 16 pavimentos, SAP2000 e CYPECAD | 6% na carga dos pilares; 5% na viga | Método: as três ferramentas divergem entre si em até 5% | Nenhum |
| Lajes protendidas por faixas (momentos e tensões) | Faria (UFMG, 2004), ADAPT-Floor | 5% no momento, 9% na face interna do 1º pilar; 0,7 MPa na tensão | Método: pilar como ponto, sem a zona rígida de 60 × 60 cm (confirmado) | Nenhum. A armadura usa o pico sobre o pilar, maior que o publicado na face; a flecha sai 18% maior (lado seguro) |
| Reservatório: placas das paredes, da tampa e do fundo | Pacheco (UFRJ, 2005), tabelas de lajes e SAP2000 | 5% nos apoios; no vão do fundo e da tampa, 10% acima | A tabela da fonte dá o momento no centro da placa, e o maior fica fora dele | **Sim**, na parede do módulo Concreto: a cortante não era comparada com VRd1; corrigido |
| Viga-parede | Silva (UFMG, 2024), bielas e tirantes e Eberick | Não se aplica: o Reação não dimensiona | Método: viga esbelta | **Sim**: saía "atende" com 9,0 cm² contra 11,5 a 16,6; agora sai não verificada |
| Sismo NBR 15421 | Carvalho (UFRJ, 2009), prédio de 3 andares; Lopes (UFMG, 2017), galpão | 0,1% com a rigidez que a fonte usou | A fonte multiplica o espectro duas vezes por g | Nenhum |
| Punção | Amâncio (UFMG, 2015); Vicente (UFMG, 2018); Meireles (UFRJ, 2014) | 12% a menos na resistência das lajes finas | Edição: a de 2023 limita o efeito de escala a 2 | Nenhum |
| Sapatas e blocos sobre estacas | Bastos; Oliveira (UFMG, 2025); Costa (UFMG, 2018) | Iguais com os dados da fonte | Bielas pelo nó da NBR 6118, abaixo do limite de Blévot | Nenhum |
| Aço NBR 8800: barras | CYPE 3D (W 250 × 44,8); Pfeil; Silva (UFMG, 2011); Gomes (UFMG, 2017), STRAP | 5% na compressão (raio de giração); até 17% no momento | Edição: na de 2024 o C_b entra em λ_r e M_cr, e não multiplica o momento | Nenhum |
| Galpão com ponte rolante (reações) | Gomes (UFMG, 2017), STRAP: 24 pilares, vento, ponte e frenagem | 4% no pior pilar com vento; 3,5 kN·m de 135 com a ponte | Rigidez de barras que a fonte não informa | Nenhum |
| Formados a frio NBR 14762 | Calculista de Aço, aula 5; Maia (UFMG) | 1%; faixas finitas 2% a 4% abaixo | Método: linha média sem os cantos | Nenhum |
| Vigas mistas | Pfeil 10.5.1; TCC da UFPB (2023); Paula Junior (UFMG, 2016) | Iguais com os dados da fonte | Nenhuma | Nenhum |
| Ligações de cisalhamento e tubos | SCI P358, exemplos 1, 3, 4 e 5; Barbosa (UFMG, 2016) | Diferenças de norma explicadas | Eurocode 3 contra NBR 8800 | **Sim**: contato na alma da viga sem a borda da ponta (411 contra 291 kN); corrigido (#836) |
| Bases de pilar | SCI P460, exemplo 1 | Placa 6% mais grossa | Eurocode 3 contra NBR 8800 | Nenhum |
| Ligações de momento | SCI P398, exemplo C.1 | Linha 1 a 1,20 no M_j,Rd do livro | Método: malha de elementos finitos | Nenhum (lado seguro) |
| Seção composta de perfis do usuário | Projetos completos de acesso aberto | Não se aplica | Barra apontava para um catálogo inexistente | **Sim**: saía "não verificada"; corrigido |
| Madeira NBR 7190:2022 | Gonçalves (UFRJ Macaé, 2023), ponte em arco | Iguais depois da correção | Nenhuma | **Sim**: madeira colada sem o k_mod3 de 6.7.4.9 (5% a mais); corrigido |

### Assuntos ainda sem nenhuma comparação

Estes itens têm testes com conta fechada ou de coerência interna, mas nenhum número de projeto ou livro resolvido por outra pessoa pela norma em questão. É onde um erro de interpretação passaria despercebido. A ordem é a do risco.

1. **Radier sobre estacas e recalque de grupo.** Só o memorial da árvore de Natal, no projeto, sem fonte pública.
2. **Laje mista com fôrma de aço (NBR 8800, anexo Q):** o trabalho encontrado usa a tabela do fabricante.
3. **Pilar misto e ligação mista.**
4. **Consolos (NBR 9062), furos em vigas, pilar-parede e viga de divisa com alavanca.** Não achei, nos repositórios da UFMG e da UFRJ, consolo com a conta completa; o consolo tinha só uma conta própria, passo a passo (quinta rodada). Na décima segunda rodada, consolo e dente Gerber foram comparados com o livro de Silva e Giongo.
5. **Muros de arrimo e escadas:** conferidos só em conta própria, passo a passo (quinta rodada). Os trabalhos encontrados na UFMG e na UFRJ dão a carga ou a estabilidade, sem as medidas e a armadura.
6. **Viga de rolamento:** fadiga, enrugamento da alma e contato do trilho. O galpão com ponte compara as reações e os pilares, não a viga.
7. **Vibração de pisos e fadiga (NBR 8800, anexos).**
8. **Vento em pontes, vórtices, muros, torres e barras isoladas (NBR 6123, seções 8, 10 e 11).** O túnel virtual cobre parte dos prédios, não estes.
9. **Alumínio e redução de cargas da NBR 6120.**
10. **Envoltória de vento da viga de prédio alto com paredes:** tentada com o prédio de 16 pavimentos, não conclusiva: os dois programas da fonte divergem 3 vezes entre si.


## Concreto armado (NBR 6118:2023)

Fonte: notas de aula do prof. Paulo S. Bastos (UNESP Bauru), públicas em wwwp.feb.unesp.br/pbastos: "Flexão normal simples – vigas" (out/2023), "Dimensionamento de vigas de concreto armado à força cortante" (mar/2025), "Sapatas de fundação" (out/2023) e "Pilares de concreto armado" (mai/2017). Teste: `BastosExamplesTests`.

| Elemento | Publicado | Reação | Causa |
|---|---|---|---|
| Viga, flexão (1º exemplo, C20) | x = 18,1 cm; As = 8,10 cm² | 18,1; 8,10 | Nenhuma |
| Viga, flexão (3º exemplo, C25) | x = 16,2 cm; As = 9,95 cm² | 16,2; 9,95 | Nenhuma |
| Viga, cortante, modelo I | VRd2 = 279,5 kN; Asw/s = 5,73 cm²/m | 279,5; 5,73 | Nenhuma |
| Viga, cortante, modelo II (θ = 30°) | VRd2 = 242,0 kN; Asw/s = 4,17 cm²/m | 242,0; 4,17 | Nenhuma |
| Sapata rígida (bielas) | T = 444,7 kN; τSd = 1,35 MPa | 444,7; 1,31 | Método: o Reação desconta a reação do solo sob o pilar |
| Pilar intermediário | Md,tot = 40,08 kN·m; As = 12,49 cm² | 40,08; aproveitamento 0,98 com 12,49 cm² | Método: o Reação usa a seção por fibras e a fonte, o ábaco |
| Pilar de extremidade | Md,tot = 56,43 kN·m | 56,49 | Arredondamento: a fonte usa ν = 0,78 em vez de 0,777. Quanto à edição, a nota é de 2014, mas o pilar-padrão não mudou |
| Pilar de canto | Md,tot = 41,42 e 34,44 kN·m | 41,5; 34,44 | Arredondamento, o mesmo do pilar de extremidade |

### Peças com contas fechadas (laje, viga, pilar e sapata)

Enquanto não há um prédio resolvido em livro para comparar, o concreto é conferido por um modelo pequeno em que cada peça
tem vínculos que permitem a conta à mão. O modelo é calculado inteiro pelo Reação (análise, verificação e detalhamento) e
cada número sai igual à conta abaixo. O teste é `tests/Reacao.Editor.Tests/HandCheckedBuildingTests.cs`.

Materiais: C30 (C25 na sapata), CA-50. fcd = 30/1,4 = 21,43 MPa; 0,85·fcd = 18,21 MPa; fyd = 434,8 MPa. Uma
carga Q com γ = 1,4 no ELU e 1,0 no serviço.

#### Laje L1: 4 × 4 m, h = 12 cm, apoiada nas quatro bordas, q = 5 kN/m²

| Passo | Conta | Reação |
|---|---|---|
| qd | 1,4 · 5 = 7 kN/m² | — |
| Md no centro | placa apoiada (Timoshenko, Tabela 8): 0,0368 · (1 + 0,2) · 7 · 4² = 4,946 kN·m/m | 4,918 (centro do elemento a 0,125 m do centro, −0,6 %) |
| d | 12 − 2,5 − 0,5 = 9,0 cm | 9,0 cm |
| As (17.2.2) | y = d·[1 − √(1 − 2·Md/(0,85·fcd·b·d²))] = 0,305 cm; As = 0,85·fcd·b·y/fyd | 1,2785 cm²/m |

#### Viga V1: 20 × 50, biapoiada, ℓ = 5 m, g = 20 kN/m

| Passo | Conta | Reação |
|---|---|---|
| Md | 28 · 5² / 8 = 87,5 kN·m | 87,5 |
| d | 45,5 cm | 45,5 cm |
| x/d | 0,155 (domínio 2/3) | 0,155 |
| As (17.2.2) | bloco retangular com λ = 0,8 | 4,715 cm² |
| VSd | 28 · 5 / 2 = 70 kN | 70 |
| VRd2 (17.4.2.2) | 0,27 · (1 − 30/250) · fcd · bw · d = 463,3 kN | 463,3 |
| Vc | 0,6 · fctd · bw · d, fctd = 0,7 · 0,3 · 30^(2/3) / 1,4 = 1,448 MPa → 79,07 kN | 79,07 |
| Asw/s | Vc > VSd → mínima 0,2 · fct,m / fywk · bw (17.4.1.1.1) = 2,317 cm²/m | 2,317 |

#### Pilar P1: 30 × 30, 3 m, engastado na base e travado no topo, Nk = 500 kN

| Passo | Conta | Reação |
|---|---|---|
| Nd | 1,4 · 500 = 700 kN | 700 |
| λ | 3 · √12 / 0,30 = 34,6 < λ1 = 35 (15.8.2): sem 2ª ordem | 34,6 |
| M1d,mín (11.3.3.4.3) | 700 · (0,015 + 0,03 · 0,30) = 16,8 kN·m nas duas direções | 16,8 e 16,8 |
| As (17.3.5.3.1) | máx(0,15 · Nd / fyd = 2,42; 0,4 % · Ac = 3,60) = 3,60 cm² | 3,60 |
| η | integração de fibras independente (parábola-retângulo, 8 barras), 16,8 nas duas direções ao mesmo tempo: 0,379 | 0,383 (+1 %) |

O Reação aplica o momento mínimo nas duas direções ao mesmo tempo, o que fica a favor da segurança em relação à
envoltória mínima de 11.3.3.4.3.

#### Sapata S1: 160 × 160 × 45 cm, C25, d = 39 cm, σadm = 300 kPa

| Passo | Conta | Reação |
|---|---|---|
| Peso | 1,6² · 0,45 · 25 = 28,8 kN | 28,8 |
| σ (serviço) | (500 + 28,8) / 2,56 = 206,6 kPa ≤ 300 | 206,6 |
| τSd junto ao pilar (22.6.2.2) | 700 · (1 − 0,09/2,56) / (4 · 0,30 · 0,39) = 1443 kPa | 1443 |
| τRd2 (19.5.3.1) | 0,27 · (1 − 25/250) · 25/1,4 = 4339 kPa | 4339 |
| Tirante (22.6.3) | T = Nd · (a − ap) / (8·d) = 700 · 1,30 / 3,12 = 291,7 kN → As = 6,71 cm² por direção | 6,71 |

### Pórtico de 2 pavimentos com contas fechadas

Teste: `tests/Reacao.Editor.Tests/HandCheckedFrameTests.cs`. As mesmas peças, agora ligadas: 4 pilares 30 × 30 de 3 m
engastados em sapatas 120 × 120 × 40, vigas 20 × 50, uma laje de 5 × 4 m em cada pavimento armada na direção de 4 m,
C30, g + q = 10 kN/m², γf = 1,4. Os momentos e os deslocamentos são conferidos pelo método dos deslocamentos clássico
(Sussekind, v. 3, cap. 1; Martha, 2. ed., cap. 5), que despreza a deformação axial e a de cortante: daí as tolerâncias
de 1 % nas vigas e de 3 % nos pilares.

#### A carga descendo da laje à sapata

| Nível | Conta | Reação |
| --- | --- | --- |
| Laje → viga (14.7.6.1) | 14 kN/m² · 4/2 = 28 kN/m em cada viga de 5 m | 28 kN/m |
| Viga → pilar | 28 · 5/2 = 70 kN em cada ponta | 70 |
| Pilar do 2º andar | 70 kN | 70 |
| Pilar do 1º andar | 70 + 70 = 140 kN | 140 |
| Sapata (serviço) | 140/1,4 = 100 kN | 100 |

#### Momentos nos nós (carga vertical, sem deslocabilidade)

kv = 2EIv/L, kp = 2EIp/h, F = qL²/12 = 58,3 kN·m. Nó do 1º pavimento: (kv + 4kp)·θ1 + kp·θ2 = F; nó do 2º:
kp·θ1 + (kv + 2kp)·θ2 = F.

| Grandeza | À mão | Reação |
| --- | --- | --- |
| Viga do 1º pavimento, apoio / vão | 44,03 / 43,47 kN·m | 43,99 / 43,51 |
| Viga do 2º pavimento, apoio / vão | 34,00 / 53,50 | 33,83 / 53,67 |
| Pilar do 1º andar, topo / base | 15,45 / 7,72 | 15,64 / 7,89 |
| Pilar do 2º andar, base / topo | 28,59 / 34,00 | 28,35 / 33,83 |
| Equilíbrio do nó: 15,64 + 28,35 | 43,99 | 43,99 |

A viga do 1º pavimento tem 12,9 kN de tração (o pilar de baixo empurra o nó para fora). O programa a dimensiona à
flexo-tração: Ms = Md − Nd·(d − h/2), As = As(Ms) + Nd/fyd = 2,447 cm², contra 2,292 cm² sem a tração. Com x/d = 0,071
a NBR deixaria reduzir o momento do apoio até δ = 0,75 (14.6.4.3); o Reação dimensiona sem redistribuir, a favor da
segurança. Pilares: λ = 34,6 < 35 (sem 2ª ordem local), Md,tot = MA no plano do pórtico e M1d,mín = Nd·(0,015 + 0,03h)
fora dele. Sapata com momento: Mbase = M + V·h, σmáx = (N + W)/A + 6·Mbase/a³ = 106,8 kPa e Nd,eq = σmáx,d·A − 0,9·W
= 195,2 kN para a punção e o tirante.

#### Segunda ordem global (γz)

Vento de 10 kN em cada nó de uma face, nos dois pavimentos. Incógnitas θ1, θ2, Δ1/h, Δ2/h, com o equilíbrio dos dois
nós e dos cortantes dos dois andares. Cada pórtico, sem laje rígida, leva 140 kN e 14 kN por pavimento.

| Grandeza | À mão | Reação |
| --- | --- | --- |
| Deslocamento do 1º pavimento | 2,356 mm | 2,367 |
| Deslocamento do 2º pavimento | 4,109 mm | 4,146 |
| γz = 1/(1 − ΣP·u / ΣH·z) (15.5.3) | 1,0072 | 1,0073 |

A diferença dos deslocamentos (0,5 % e 0,9 %) é a deformação axial dos pilares, que a conta à mão despreza.

#### O que esta validação não cobre

Flecha e fissuração, laje como placa sobre vigas flexíveis (ver `ConcreteBuildingTests`) e pórtico com γz acima de 1,1
(majoração 0,95·γz). Esses itens têm testes próprios com fontes citadas; um prédio resolvido em livro ainda é o
próximo passo da validação.

## Aço (NBR 8800)

Fonte: relatório de verificação do CYPE 3D publicado em calculistadeaco.com.br (2017, NBR 8800:2008). Barra W 250 × 44,8 em A572 Gr.50, com 2 m de comprimento e mesas destravadas em 4 m. Teste: `CypeSteelComparisonTests`.

| Verificação | CYPE 3D | Reação | Causa |
|---|---|---|---|
| Compressão (flambagem por torção) | χ = 0,711; N_c,Rd = 130,93 tf | 0,711; 130,96 | Nenhuma (C_w 0,1% acima) |
| FLT | M_Rd = 13,849 tf·m | 13,852 | Nenhuma |
| FLM e FLA | 19,062 tf·m | 19,061 | Nenhuma |
| Cortante | V_Rd = 38,78 tf; λp = 59,22 | 38,78; λp = 61,21 | Edição: k_v = 5,34 na NBR 8800:2024 e 5,0 na de 2008. Sem efeito no V_Rd |
| Flexocompressão | 1,219 (não passa) | 1,219 | Nenhuma |

## Perfis formados a frio (NBR 14762:2010)

Fonte: aula 5 de "Dimensionamento de perfis formados a frio" (calculistadeaco.com.br, 2017). Ue 200 × 75 × 25 × 3,00 em CF26, com N = 42 kN e M_x = 800 kN·cm. Teste: `ColdFormedLectureComparisonTests`.

| Verificação | Publicado | Reação | Causa |
|---|---|---|---|
| N_dist (faixas finitas) | 434,37 kN | 424,1 | Método: o Reação usa a linha média sem os cantos arredondados (−2,4%, a favor da segurança) |
| M_dist (faixas finitas) | 5573 kN·cm | 5345 | Mesmo método (−4%, a favor da segurança) |
| k_ℓ da compressão (Tabela 11) | 5,59 | 5,60 | Nenhuma |
| N_c,Rd distorcional | 214,14 kN | 213,1 | Arredondamento: a fonte usa λ_dist = 0,82 |
| M_Rd (governa a FLT) | 1475,56 kN·cm | 1486,4 | A fonte usa χ_FLT = 0,899. Pelo item 9.8.2.2, com λ0 = 0,814, dá 0,906 (+0,7%) |
| k_ℓ da flexão (Tabela 12) | 25,92 | 27,01 (faixas finitas: 28,3) | A fonte lê a tabela de outra forma. Sem efeito aqui, porque a alma é compacta |
| Interação | 0,928 | 0,924 | Vem do M_Rd |

## Ligações e bases

Detalhes em [benchmarks.md](benchmarks.md), nas seções "Ligações simples: SCI P358", "Bases de pilar: SCI P460" e "Ligações de momento: SCI P398". Testes: `P358ComparisonTests`, `ConnectionsTests.Base_do_exemplo_1_do_SCI_P460_pede_placa_mais_grossa_que_o_eurocodigo`, `P398ComparisonTests`, `BracingDesignTests` e `TubeBaseDesignTests`.

Falta contra a segurança em aberto: na chapa de cisalhamento, a pressão de contato na alma da viga apoiada não considera a borda da ponta da viga (411 kN no Reação contra 291 kN no P358). Também faltam a verificação da alma da viga apoiada ao cisalhamento e a solda pela resistência total. Os três pontos estão com a frente Ligações.

## Vento (NBR 6123)

Detalhes em [benchmarks.md](benchmarks.md), na seção "Vento: exemplos resolvidos de livro". Teste: `WindTextbookTests`. As diferenças de até 6% vêm do q que o livro adota (S2 abaixo de 3 m e cota de referência). A comparação achou um erro no gerador: a altura h considerava o topo do oitão. Já foi corrigido.

## Estabilidade global

Teste: `GlobalStabilityTests`. Os casos são γz de três pavimentos e do pilar em balanço, comparado com a solução fechada u = H·h³/(3·EI), α com o pilar equivalente e B2 com a classificação da NBR 8800:2024. O P-Delta confere com o fator k/(k − ΣP/h) (ver "Estabilidade e dinâmica" em [benchmarks.md](benchmarks.md)). As comparações com γz e P-Delta publicados estão no prédio residencial de concreto e na segunda rodada de projetos de acesso aberto, abaixo.

## Projetos completos de acesso aberto

Três trabalhos acadêmicos com todos os números, escolhidos por serem bem diferentes entre si, foram refeitos no Reação do carregamento à verificação. Cada um é um teste do CI; a tolerância de cada número está no teste. Aqui ficam só os números necessários à comparação.

### Galpão de perfis formados a frio

Fonte: J. M. Maia, monografia de especialização, UFMG (repositorio.ufmg.br). Pórtico em dois Ue em caixão, NBR 14762:2010. Teste: `OpenAccessShedTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Análise elástica da 1ª iteração | reação 2,56 / 34,25 / 12,82 kN | iguais | Nenhuma |
| 2ª ordem em FD1 (kN·m) | 81,97 e 83,90 | 80,97 e 82,60 | Método: B1 e B2 lá, P-Delta aqui (até 2%) |
| M_Rd (kN·m) e χ | 146,26 e 0,669 | 145,92 e 0,669 | Arredondamento: inércia até 0,25% menor, com os cantos arredondados |
| Flecha e deslocamento lateral (mm) | 39,46 e 12,83 | 39,55 e 12,86 | Arredondamento |
| N_c,Rd do pilar (kN) | 391,25 | 592 | Erro da fonte: divide por π, e não por π², na força elástica N_ℓ (a favor da segurança) |
| Momento em FD2 (kN·m) | 138,33 | 125,99 | Erro da fonte: B2 maior que 1 com os pilares tracionados (a favor da segurança) |
| Estrutura deslocável na 2ª iteração | reação de 34,25 kN | 32,93 kN | Erro da fonte: usa a reação da iteração anterior (4%) |
| Cortante resistente (kN) | 120,52 | o dobro | Erro da fonte: conta uma das duas almas (a favor da segurança) |
| Interação N + M | soma dos quadrados | soma linear (9.9) | Erro da fonte, contra a segurança: 0,95 vira 0,98, ainda atende |

### Prédio de aço de dois pavimentos

Fonte: W. G. F. da Silva, monografia de especialização, UFMG, 2011 (repositorio.ufmg.br). Pórtico de 12 m com tesoura, NBR 8800:2008. Teste: `OpenAccessSteelBuildingTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Momentos em 5 combinações | 40 valores | média abaixo de 2%, pior 4,1% | A rigidez da tesoura não foi publicada |
| 2ª ordem em C6 (kN·m) | 293,57; 522,01; 650,12 | até 0,5% | Método: MAES lá, P-Delta aqui |
| Tesoura | 6 forças | até 0,2% | Arredondamento |
| Dupla cantoneira (kN) | 106,93 e 20,85 | 108,45 e 20,98 | Arredondamento do catálogo (até 1,6%) |
| Seções da análise | W 250 × 62 e PS 550 × 64 | as mesmas, para comparar | Erro da fonte: dimensiona W 310 × 79 e PS 600 × 111 com esforços das seções preliminares; com as finais o momento no vão sobe 4% a 5% |
| Normal do pilar em C10 (kN) | 473,86 | 408 | Erro da fonte: repete o valor de C4 (a favor da segurança) |
| Compressão do pilar | Q = 2,00 | Q = 1 | Erro da fonte, contra a segurança: dobra a resistência |
| M_Rd do pilar (kN·m) | 376 | 338,2 | Erro da fonte, contra a segurança: C_b multiplica também a flambagem da mesa. A interação passa de 0,81 a 0,95, ainda atende |
| Viga sem travamento, C_b | 2,39 | 1,27 | Erro da fonte, contra a segurança: C_b tirado das pontas. A viga só atende (0,70) com a trava das vigas secundárias a cada 3 m |

### Prédio residencial de concreto

Fonte: R. F. Paiva, trabalho de conclusão de curso, UFRJ Macaé, 2023 (pantheon.ufrj.br/handle/11422/20060). Nove níveis, C25, pórticos nas duas direções, NBR 6118:2014. Teste: `OpenAccessConcreteBuildingTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Deslocamento do topo com 1 kN (mm) | 0,0790 e 0,1166 | 0,0789 e 0,1166 | Nenhuma |
| Vento frequente, 18 valores (cm) | 0,06 a 0,60 | iguais na casa publicada | Nenhuma |
| γz (x e y) | 1,07 e 1,10 | 1,070 e 1,098 com o módulo da edição de 2014 | Edição: em 2014 os fatores 0,4 e 0,8 valem sobre E_ci. Em 2023 valem sobre E_cs, que pode crescer 10% (15.5.1): y passa a 1,103, ou 1,114 sem os 10%, e deixa de ser de nós fixos |
| Vento no pilar P2 e na viga V1 | 57,04 e 50,10 kN·m; 17,89 kN | até 0,5% | A fonte põe a fundação 0,50 m abaixo do térreo nesta conta e não no γz |
| V1, carga vertical (kN·m) | 24,34 no vão; 38,57 no apoio | iguais com os pilares da fonte | Erro da fonte: usa a inércia fraca dos pilares, mas a planta tem 50 cm no plano. Com a certa, o momento da ponta vai de 10,4 a 24,0, contra a segurança, e o do vão cai a 18,8 |
| Flecha da V1 (mm) | 0,4222 e 0,1581 nos dois vãos | 0,437 e 0,164 | A fonte calcula esta flecha com E = 25 000 MPa, e não com os 24 150 que declara; com 25 000 o Reação dá 0,4222 e 0,1581 |
| V1, armaduras (cm²) | 1,87 e 5,62; V_Rd2 477,32 kN | iguais | Nenhuma |
| Laje nervurada, M e flecha | 19,18 e 14,95 kN·m/m; 0,705 cm | até 1% | Método: tabela de placa lá, elementos finitos aqui |
| Laje nervurada, armadura (cm²/nervura) | 1,67 e 1,29 | iguais | Nenhuma |
| Laje em balanço | 14,16 kN·m/m; 7,74 cm²/m | iguais com os dados da fonte | Erro da fonte, contra a segurança: esquece o γn = 1,45 dos balanços de 10 cm (13.2.4.1). Também aplica 2,0 em vez de 1,1 kN·m/m na borda. Com os dois acertos, 10 cm não bastam com armadura simples |
| P2, menor dimensão (kN·m) | 48,2 | 51,8 | Erro da fonte: a excentricidade de 2ª ordem dela dá 1,39 cm, e não 1,1 cm. Precisaria de 18,5 cm², e não 16,4; os 6 φ 20 adotados (18,85 cm²) atendem |
| P2, maior dimensão (kN·m) | 44,91 | 79,86 | Erro da fonte, contra a segurança: deixa de fora o momento do vento na base. Os 6 φ 20 atendem |

## Análise: casos de referência publicados (cascas, dinâmica, não linear, flambagem)

Casos clássicos de teste de elementos finitos, com valor de referência publicado e aberto. Cada linha tem um teste.

| Caso | Fonte | Referência | Reação | Teste |
|---|---|---|---|---|
| Cilindro beliscado com diafragmas rígidos (R = 300, L = 600, t = 3, E = 3×10⁶, ν = 0,3, P = 1), um oitavo com simetria | MacNeal e Harder (1985), Finite Elements in Analysis and Design 1, p. 3–20 | Deslocamento radial sob a carga 1,8248×10⁻⁵ | 0,753 (8×8), 0,932 (16×16), 0,973 (24×24) da referência, convergindo por baixo, como os quadriláteros de 4 nós da literatura | `PinchedCylinderTests` |

## Ligações, fundações, vigas mistas e madeira de acesso aberto

Cinco trabalhos acadêmicos com as contas abertas, um por assunto, em `OpenAccessConnectionsTests`, `OpenAccessFoundationsTests`, `OpenAccessCompositeBeamTests` e `OpenAccessTimberTests`.

### Ligações parafusadas e soldadas e base de pilar

Fonte: J. A. P. Barbosa, monografia de especialização, UFMG, 2016, p. 10 a 56 (repositorio.ufmg.br). NBR 8800:2008, aço A36, parafusos A325.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Pressão de contato, tração, cisalhamento do enrijecedor, dois rasgamentos e filete | 10 valores | iguais até 0,2% | Nenhuma |
| Cortante do parafuso (kN) | 98,3 e 185,8 | 110,6 e 209,0 | Edição: 0,45·f_ub na de 2024, contra 0,40 (12,5%). No nó 13 a fonte imprime 982,96, dez vezes mais |
| Rasgamento da cantoneira da V1 (kN) | 211,56 | 230,8 | Erro de conta da fonte (a favor da segurança) |
| Solda da cantoneira, aproveitamento | 0,184 | 0,134 | Método: centro instantâneo aqui, elástico lá. A fonte erra o centroide do grupo (28,8 em vez de 13,2 mm), contra a segurança; atende com folga |
| Chapa de topo (mm) | 25 | 15,3 sem alavanca, 11,8 com | Método: a fonte usa f_y e o braço inteiro. A chapa de 11 mm não passa em nenhuma conta |
| Base: tração nos chumbadores (kN) | 111,42 | 111,7 | Com a tensão no concreto da edição de 2024: 104,6 |
| Base: espessura mínima da placa (mm) | 51 | 68,3 (74,5 com a de 2024) | Erro da fonte, contra a segurança: esquece o balanço lateral de 22,8 cm. A placa de 60 mm adotada não atende |

### Sapata com flexão nos dois eixos e blocos sobre estacas

Fontes, as duas da UFMG (repositorio.ufmg.br): D. M. L. de Oliveira, 2025, quadros 4 a 6 (sapata de 1,80 m, N = 34,5 tf), e T. A. R. Costa, 2018, p. 34 a 43 (estacas de 30 cm a cada 90 cm, C30).

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Tensão máxima no solo, 4 hipóteses (kgf/cm²) | 1,888; 2,787; 3,07; 3,292 | 1,888; 2,784; 3,073; 3,292 | Nenhuma |
| Área em contato, 5 hipóteses | 100; 92; 72,5; 67,8; 65,8% | 100; 91,6; 72,6; 67,8; 65,8% | Nenhuma |
| Blocos: ângulo e tensões nas bielas (kgf/cm²) | 53,13° e 52,96°; 30,70, 78,16, 68,78 e 116,76 | iguais | Nenhuma |
| Bloco de 2 estacas, tirante (cm²) | 5,0 | 5,98 | Erro da fonte, contra a segurança: armadura sem o γ_f = 1,4. A fonte ainda soma os 15% de Blévot, que a NBR 6118 não pede |
| Bloco de 3 estacas, tirante por lado (cm²) | 5,27 | 5,17 | Arredondamento: f_yk de 5000 kgf/cm² (490 MPa) na fonte |
| Bloco de 3 estacas, biela junto à estaca | 11,45 de 33,1 MPa, passa | 11,45 de 11,31 MPa, reprova por 1,2% | Método: a fonte usa o limite de ensaio de Blévot (1,75·0,9·f_cd) e o Reação, o do nó com dois tirantes da NBR 6118 (22.3.2) |

### Vigas mistas com fôrma de aço

Fonte: E. D. de Paula Junior, monografia de especialização, UFMG, 2016 (repositorio.ufmg.br). PS 350 em 8 m e PS 600 em 9 m, fôrma de 75 mm, NBR 8800:2008.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| M_Rd com interação completa (kN·m) | 453,49 e 1148,33 | 453,50 e 1148,33 | Nenhuma |
| M_Rd com interação parcial (kN·m) | 357,00 e 1002,99 | 357,01 e 1003,03 | Nenhuma |
| Inércia homogeneizada e efetiva, longa duração (cm⁴) | 33 430 e 26 272; 119 726 e 99 728 | iguais | Nenhuma |
| Flechas da PS 350 (cm) | 3,56; 0,46; 0,43; 0,37 | 3,56; 0,46; 0,44; 0,37 | A de curta duração fica 2,6% maior; a fonte não mostra a inércia dela |
| Resistência de um conector (kN) | 70,97 e 94,63 | 70,6 | Edição: R_p = 0,75 também na viga paralela às nervuras em 2024, contra 1,0. Pedem-se mais conectores na PS 600 |
| Costura da laje (cm²/m) | 0,57 (adota o mínimo, 1,5) | o mínimo também governa | Método: o Reação desconta a laje sobre a mesa. A armadura informada é a soma dos dois lados |

A laje mista da fonte foi escolhida pela tabela de cargas do fabricante, sem conta, e o pilar misto é parcialmente revestido, que o Reação não calcula: os dois ficaram fora.

### Madeira lamelada colada

Fonte: L. G. Gonçalves, trabalho de conclusão de curso, UFRJ Macaé, 2023, seções 2.3.2 e 5.2 (pantheon.ufrj.br/handle/11422/21674). Ponte em arco, C30, NBR 7190-1:2022.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| f_m,d, f_t0,d, f_c0,d e f_v0,d (MPa) | 11,4; 6,84; 8,74; 1,18 | iguais; antes 12,0; 7,2; 9,2; 1,24 | Falta no Reação, contra a segurança: k_mod3 = 0,95 das emendas dentadas (6.7.4.9). Corrigido |
| Arco 70 × 140, estabilidade e cisalhamento | 108% e 47% | 108% e 47% | Nenhuma |
| Arco 70 × 140, flexocompressão | 104% | 77% | Erro de conta da fonte: os números dela dão 77% |
| Arco 80 × 160, estabilidade, flexocompressão e cisalhamento | 73; 53; 38% | 73; 53; 38% | Nenhuma |
| Transversina, cisalhamento | 86% | 86% | Nenhuma |
| Transversina, flexão | 85% | 65% | Erro da fonte (a favor da segurança): usa f_c0,d no lugar de f_m,d |

## Segunda rodada de projetos de acesso aberto

Prédio alto, γz e P-Delta, punção, galpão com ponte rolante e vento por zonas. Mesma regra: só os números necessários à comparação.

### Prédio de concreto de 16 pavimentos

Fonte: E. S. Trajano, projeto de graduação, UFRJ, 2009 (pantheon.ufrj.br/bitstream/11422/9690/1/monopoli10007046.pdf). 18 × 30 m, C30, SAP2000, CYPECAD e conta manual, NBR 6118:2003. Teste: `OpenAccessTallConcreteBuildingTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Carga de 11 pilares, N_d (kN) | 1333 a 6064 (SAP2000) | 1% a 6% abaixo | Método: com o CYPECAD a diferença cai para 1% a 5% na maioria. A soma das cargas é a mesma |
| Laje L12, momento no vão (kN·m/m) | 2,95; 1,76; 2,35 | 2,95; 1,75; 2,33 | Nenhuma |
| Laje L12, momento no apoio, malha de 0,5 m | −5,30; −3,29; −4,39 | −5,44; −3,30; −4,40; antes −3,94 no primeiro | **Falta no Reação, contra a segurança:** lia o centro da casca, e não a linha da viga. Corrigido |
| Viga V6 no 2º nível, malha de 0,5 m (kN·m e kN) | −39,72; 26,63; −36,54; 40,01 | −38,8; 27,0; −38,5; 40,2 | Malha e encurtamento dos pilares (até 5%) |
| Armadura de 6 seções de laje e 6 de viga | 1,57 a 6,52 cm² | iguais (0,05) | Nenhuma |
| Cortante da V6 | V_Rd2 585,51 e V_c 99,92 kN | iguais | Nenhuma |
| Pilares P1, P2, P5, P8 e P7 (cm²) | ábaco 14,98; 12,49; 13,46; 10,57; 43,57 | 15,0; 12,9; 12,2; 8,9; 46,5 | Leitura do ábaco. No P7 o CYPECAD dá 46,42 |
| Pilar P6 (cm²) | ábaco 30,75; CYPECAD 49,1 | 49,4 | Erro da fonte na leitura do ábaco, contra a segurança |
| Laje, momento negativo adotado (cm²/m) | precisa de 6,21; adota 5,92 | 6,21 | Erro da fonte, contra a segurança (5%) |
| Momentos do vento nos pilares e na V6 | 18,58 (SAP2000) e 58,35 kN·m (CYPECAD) no P18 | 75 | **Não fechou.** Os dois programas da fonte divergem 3 vezes entre si, e o modelo das paredes da escada não está descrito |

### γz e P-Delta

Fonte: A. M. Cunha, monografia de especialização, UFMG, 2017 (repositorio.ufmg.br). Pórtico de quatro níveis e dois vãos. Teste: `OpenAccessTallConcreteBuildingTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Deslocamentos de 1ª ordem, 4 níveis (m) | 0,045827 a 0,111729 | iguais, com as vigas rígidas da fonte | A rigidez vem do 1º nível, porque a fonte não informa o módulo |
| γz com 40, 60 e 80 tf por nível | 1,09; 1,14; 1,19 | iguais | Nenhuma |
| P-Delta, 1º e 4º níveis (m) | 0,057961 e 0,133611 | até 6% acima | Método: a fonte só conta a carga no andar deslocado (P-Δ). O Reação soma a curvatura do pilar comprimido (P-δ) e bate com a solução exata a 0,2%. A conta da fonte fica contra a segurança |

### Punção

Fontes: G. H. L. Amâncio (2015) e G. S. Vicente (2018), monografias de especialização, UFMG; J. N. M. Meireles, UFRJ, 2014 (pantheon.ufrj.br/handle/11422/11926). Teste: `OpenAccessPunchingTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Tensões em C e C', pilares internos (Amâncio) | 1,54 e 0,90 MPa, entre outras | iguais; C' até 2,5% | Arredondamento |
| Força máxima sem armadura, 6 lajes (Vicente) | 6 valores | 0,5% com a edição de 2014; 12% a menos com a de 2023 | Edição: a de 2023 limita o efeito de escala k_e a 2 |
| Pilar de canto, tensão em C | 4,02 MPa | 1,73 MPa | Interpretação: a fonte reduz o perímetro também junto à face, como a EN 1992-1-1. A NBR 6118:2023, 19.5.3.1, usa o contorno C inteiro e só reduz em C' (Figuras 19.3 e 19.4) |
| Laje lisa de Meireles | dispensa armadura | 1,48 e 1,74 vez o limite | Erro da fonte, contra a segurança: a tensão da tabela 6 divide só pelo perímetro e esquece a altura útil |

### Galpão de duas naves com pontes rolantes

Fonte: E. C. Gomes, monografia de especialização, UFMG, 2017 (repositorio.ufmg.br). Duas naves de 16 m, 8 eixos, duas pontes de 12 t, STRAP, NBR 8800:2008. Testes: `OpenAccessCraneShedTests` e `OpenAccessWindTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Reações dos 24 pilares, sobrecarga | até 25,7 kN e 42,7 kN·m | 0,1 kN e 0,6 kN·m | Arredondamento |
| Vento transversal | até 33,1 kN e 147 kN·m | 0,7 kN e 1,7 kN·m | Arredondamento |
| Vento longitudinal | até 151,9 kN | 5,9 kN no B4 (4%) | Rigidez dos contraventamentos, não informada |
| Uma e duas pontes, com força transversal | até 379 kN e 135 kN·m | 2,7 kN e 3,4 kN·m | Altura do consolo, lida nas figuras |
| Frenagem | 28,7 kN | 2,1 kN (7%) | Rigidez dos contraventamentos |
| Carga permanente | soma 1603,7 kN | soma 1202,1 kN com as cargas do texto | Dado da fonte: as cargas descritas não somam o total publicado (ver "Terceira rodada") |
| W 360 × 44,6, cortante (kN) | 457,06 | 457,06 | Nenhuma |
| W 360 × 44,6, compressão (kN) | 1231,14 e 707,47 | 1262,4 e 741,0 | Raio de giração do catálogo (até 5%) |
| W 360 × 44,6, momento (kN·m) | 245,98; 238,54; 245,98 | 223,1; 217,1; 203,4 | Edição: em 2008 o C_b multiplica o momento. Com essa regra o Reação repete a fonte (3%); com a de 2024 o momento cai até 17%, e a interação da tesoura vai de 0,54 a 0,62 |
| Vento transversal nas quatro águas | −0,9; −0,6; −0,4; −0,3 | −0,94; −0,6; −0,6; −0,44 | Interpolação do ângulo e decisão 20 da ADR 0120 na 3ª água |

### Vento por zonas num galpão de 40 × 80 m

Fonte: "Projeto de um galpão temporário em aço com 40 metros de vão livre", projeto de graduação, UFRJ, 2012 (pantheon.ufrj.br/handle/11422/9654). Águas a 18°, V0 = 33 m/s, categoria I. Teste: `OpenAccessWindTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Paredes e telhado, vento a 0°, três zonas | −0,8; −0,4; −0,2 e −0,74; −0,6; −0,2 | iguais | Nenhuma |
| Paredes e telhado, vento a 90° | +0,7; −0,5 e −0,64; −0,4 | iguais | Nenhuma |
| q (kN/m²) | 0,839 em tudo | 0,795 no telhado e 0,722 nas paredes | A fonte lê S2 na linha de 15 m, para 10,5 m de altura |

## Terceira rodada de projetos de acesso aberto

Sismo, laje protendida, a carga permanente que não tinha fechado e a malha das lajes com borda livre, em L e com abertura.

### Sismo pela NBR 15421

Fontes: C. V. de Carvalho, projeto de graduação, UFRJ, 2009, prédio de três andares em Rio Branco (zona 3, terreno E), analisado no SALT; C. C. da S. Lopes, UFMG, 2017, galpão de aço. Teste: `OpenAccessSeismicTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Três períodos, base fixa e base com molas (s) | 0,565; 0,201; 0,139 e 0,631; 0,209; 0,140 | iguais (0,05%), com a rigidez 18% menor que a do texto | Com o E declarado (25 GPa) os períodos saem 10% menores. Um só ajuste acerta os seis |
| Cortante e momento na base, deslocamentos | 31.833 kN e 285.189 kN·m, divididos por 9,81 | iguais (0,1%) | Erro da fonte, a favor da segurança: a força é 5,6 vezes o peso do prédio, porque o espectro entrou multiplicado duas vezes por g |
| Limite do período, C_up | 1,4 | 1,6 | Erro da fonte: a tabela que ela transcreve dá 1,6 na zona 3 |
| Galpão, força horizontal equivalente | 90 kN | 90 com R = 3; 77 com o R da norma | A fonte usa o R de pórtico de concreto usual; a norma dá 3,5 ao de aço usual |

As forças modais do galpão ficam cerca de 1,2 vez acima das que a massa de 600 kN dá. O trabalho não traz o dado que explicaria a diferença.

### Laje lisa protendida de 28,4 × 28,4 m

Fonte: E. L. Faria, dissertação, UFMG, 2004 (repositorio.ufmg.br), exemplo 01, tabelas 8.1 a 8.8: 16 pilares, 19 cm, cordoalhas não aderentes, ADAPT-Floor. Teste: `OpenAccessPrestressedSlabTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Momento de cálculo, 24 seções das quatro faixas (kN·m) | −447 a 333 | até 5%; na face interna do primeiro pilar, 7% a 9% a menos | Confirmada na quarta rodada: no Reação o pilar é um ponto, sem a zona rígida. O trecho reto do cabo concentrado também não é informado (adotado ℓ/10) |
| Tensões em serviço, 48 valores (MPa) | −5,3 a 1,8 | até 0,7 de diferença | Idem |
| Flecha (mm) | 6,6 | 7,8 | A mesma causa. A favor da segurança |

O dimensionamento por faixas usa esses mesmos momentos: o teste soma as cascas à parte e chega ao mesmo Md em todas as linhas. O exemplo da UFRJ (Majul) não serve de comparação, porque o próprio autor avisa que os cabos não correspondem ao projeto.

### Carga permanente do galpão com pontes rolantes

Parcela por parcela, as cargas descritas no texto somam 1202,1 kN e as reações publicadas, 1603,7. Ajustando só o valor de cada parcela, as 24 reações fecham a 1,4 kN e 1,1 kN·m quando a viga de rolamento pesa cerca de 2,15 vezes os 2,2 kN/m descritos, a cobertura cerca de 0,31 kN/m² em vez de 0,16, e o fechamento lateral sai. Com a viga de rolamento do texto, o erro num pilar chega a 36 kN. A leitura mais provável é que o modelo do trabalho não usou as cargas do texto. Não falta carga no Reação.

### Lajes com borda livre, em L e com abertura

Procura por parentes do erro de 26% da armadura negativa. Referências: solução fechada para a borda livre e a própria malha refinada até 6,25 cm.

| Caso | Malha de 0,5 m | Conclusão |
|---|---|---|
| Borda livre, três lados apoiados | 2% a 3% abaixo de 0,112·q·a² | Confere (`SlabChecksTests`) |
| Laje em L contínua sobre viga no canto | igual em todas as malhas | Confere |
| Abertura de 2 × 2 m em laje de 6 × 6 m, média numa faixa de 1 m junto à borda | 1% abaixo da malha refinada | Confere |
| O mesmo caso, no ponto do meio da borda da abertura | 8% abaixo | Pico local, coberto pela armadura de borda |
| Canto reentrante, pico | cresce sem limite ao refinar | Singularidade: vale a média numa faixa, que a malha de 0,5 m cobre |

O estudo achou outro erro, contra a segurança: quando a espessura é pouca e a seção pede armadura de compressão, a laje saía "atende" só com a armadura tracionada. O mesmo valia para muro de arrimo, escada, parede de reservatório e viga de alavanca. Agora são reprovados com o motivo.

## Quarta rodada de projetos de acesso aberto

A causa que faltava na laje protendida, o efeito da malha nova junto aos pilares, e as peças avulsas de concreto: reservatório, viga-parede, muro, escada e consolo.

### Laje protendida: a causa junto ao primeiro pilar

Com um trecho rígido de 60 × 60 cm no lugar do ponto e malha de 0,2 m, o mesmo modelo muda assim (kN·m na faixa):

| Grandeza | Publicado | Pilar como ponto | Pilar rígido |
|---|---|---|---|
| Face interna do 1º pilar, faixa x de borda e y de borda | −277 e −290 | −252 e −263 | −272 e −286 |
| Face do 2º pilar, faixa x de borda | −352 | −350 | −317 |
| Flecha (mm) | 6,6 | 8,2 | 4,8 |

O publicado fica entre os dois. A armadura não sai menor: o dimensionamento não usa o valor da face, e sim o maior da fileira de cascas, que fica sobre o pilar e passa do publicado (o teste confere nas quatro faixas). A tensão de serviço nessa face fica até 0,7 MPa menor, mas não é ela que governa: ver a quinta rodada.

### Malha refinada junto aos pilares (#1228)

O prédio de 16 pavimentos, reduzido a dois, com a laje lançada como placa:

| Malha pedida (m) | 2 | 1 | 0,5 | 0,25 |
|---|---|---|---|---|
| Cortante na ponta da viga, antes (kN) | 8,5 | 25,2 | 37,5 | 41,4 |
| Cortante na ponta da viga, agora (kN) | 43,5 | 43,5 | 43,2 | 43,8 |
| Armadura negativa da laje em y, agora (cm²/m) | 2,90 | 3,29 | 3,34 | 3,37 |

A viga deixa de depender da malha. A laje quase não muda, e com malha de 2 m (um terço do vão) a negativa ainda fica 13% abaixo.

### Reservatório enterrado

Fonte: C. O. Pacheco, projeto de graduação, UFRJ, 2005 (pantheon.ufrj.br, 11422/9660): duas células de 10,20 × 5,20 m, 3,97 m de altura, C20, calculadas como placas isoladas por tabela e no SAP2000. Teste: `OpenAccessTankTests`.

| Grandeza | Publicado | Reação | Causa |
|---|---|---|---|
| Momentos nos apoios, oito placas (kN·m/m) | 8,6 a 52,7 | até 5% | Tabela arredondada |
| Momento no vão curto do fundo e da tampa, cheio | 25,4 e 10,2 (SAP2000: 27,0 e 8,0) | 28,1 e 11,3 | A tabela dá o centro da placa. O maior momento fica fora dele, 11% acima, o que uma conta por diferenças finitas confirma. Contra a segurança na fonte |
| Armadura de flexão, seis seções (cm²/m) | 3,5 a 8,2 | iguais (0,1) | Arredondamento |
| Armadura para wk ≤ 0,1 mm na seção mais armada (cm²/m) | não verificada | 12,8 contra 8,2 da flexão | A fonte não confere a fissuração, que governa em reservatório |

### Viga-parede

Fonte: R. B. G. da Silva, trabalho de especialização, UFMG, 2024 (repositorio.ufmg.br), itens 6.1 e 6.2: vão de 2 m, b = 30 cm, bielas e tirantes contra o Eberick. Teste: `ConcreteMemberDesignerTests.DeepBeamIsNotCheckedAsASlenderBeam`.

| Viga | Bielas e tirantes | Eberick | Reação antes | Reação agora |
|---|---|---|---|---|
| h = 2,00 m (ℓ/h = 1), Md = 500 kN·m | 11,5 cm² (16,6 com γn = 1,44) | 8,6 | 9,0, "atende" | não verificada, com o motivo |
| h = 0,80 m (ℓ/h = 2,5), Md = 250 kN·m | 8,4 cm² (12,1 com γn) | 7,4 | viga comum | viga comum, como a norma manda (limite 2) |

### Muro, escada e consolo

Sem exemplo completo nas duas universidades, a conferência foi refazer cada conta por equilíbrio. Saíram quatro erros contra a segurança, corrigidos e com teste:

| Peça | O que faltava | Efeito |
|---|---|---|
| Escada | A flecha não levava o comprimento inclinado do lance (1/cos α) | 15% a 18% a menos |
| Consolo e dente Gerber | O contato sob o aparelho de apoio, Fd/(b·ℓp), não era comparado com fcd3; e a inclinação da biela ignorava a força horizontal | Aparelho curto podia passar; tensão 2% a 8% a menos |
| Muro de arrimo | A pressão na base não contava a sobrecarga sobre o talão | Importa no muro de talão comprido e sem ponta |
| Ponta e talão do muro | No ELU os pesos entravam só majorados; o peso segura o tombamento e também entra com γg = 1,0 (NBR 8681) | Momento da ponta até 16% maior nos muros estáveis sorteados |
| Parede de reservatório | A cortante aparecia na tela sem veredito | Parede fina e alta podia passar despercebida |

## Quinta rodada: contas próprias

### Laje protendida: o que o pilar como ponto muda nas verificações

A mesma laje de Faria (UFMG, 2004), com três vãos, e uma variante com um vão só, com malha de 0,2 m, calculadas com o pilar como ponto e com um trecho rígido de 60 × 60 cm. O pilar real fica entre os dois. Os valores são os que o Reação leva à verificação:

| Verificação | Três vãos: ponto | Três vãos: rígido | Um vão: ponto | Um vão: rígido |
|---|---|---|---|---|
| Armadura de cima, faixa de pilar da borda, x e y (cm²/m) | 7,52 e 7,12 | 3,78 e 2,42 | 5,23 e 4,02 | 3,55 e 2,28 |
| Armadura de baixo, faixa central, y (cm²/m) | 3,13 | 2,33 | 3,89 | 2,26 |
| Maior tração na frequente (MPa) | 2,84 | 2,62 | 2,79 | 2,58 |
| Aproveitamento das tensões, ato e frequente | 0,81 e 0,94 | 0,77 e 0,86 | 0,82 e 0,92 | 0,77 e 0,85 |
| Flecha elástica na quase permanente (mm) | 5,3 | 3,3 | 7,4 | 3,5 |

O ponto dá valores maiores em tudo que governa. Duas exceções, sem efeito nesses casos: a tração na face interna do primeiro pilar é 0,3 a 0,7 MPa menor, abaixo da que governa em outra seção, e a armadura de cima da faixa central em alguns trechos sai 0,02 a 0,7 cm²/m menor, toda abaixo de 2 cm²/m. A abertura de fissuras não é calculada na laje lisa com protensão parcial, em que a norma se contenta com a formação (Tabela 13.4, nota 2); por isso a tensão é o que protege. São duas geometrias, não uma prova geral.

### Muro, consolo e escada à mão

**Conta própria, e não memorial de terceiros.** Não achei exemplo completo dessas peças na UFMG nem na UFRJ. Um caso de cada foi calculado à mão, pela NBR 6118:2023, pela NBR 6122:2019 e pela estática, e depois comparado com o Reação. Quem refez a conta é o mesmo autor da comparação: um exemplo de livro ainda vale mais. Teste: `HandCheckedElementsTests`.

#### Muro de arrimo

Fuste de 4,00 × 0,30 m, ponta de 0,80, talão de 1,90, base de 3,00 × 0,45 m; solo com γ = 18 kN/m³, φ = 30°, μ = 0,55, σadm = 200 kPa; sobrecarga de 10 kPa; C25, d = espessura − 4,5 cm.

| Passo | Conta | À mão | Reação |
|---|---|---|---|
| Empuxo ativo | Ka = tg²(45° − 30°/2) | 0,333 | 0,333 |
| Empuxos em H = 4,45 m | 0,333·18·4,45²/2 e 0,333·10·4,45 | 59,41 e 14,83 kN/m | |
| Momento de tombamento | 59,41·4,45/3 + 14,83·4,45/2 | 121,13 kN·m/m | |
| Pesos | fuste 30,00; base 33,75; terra 136,80 | 200,55 kN/m | |
| Momento estabilizante | 30·0,95 + 33,75·1,50 + 136,8·2,05 | 359,56 kN·m/m | |
| Tombamento | 359,56/121,13 ≥ 2,0 | 2,97 | 2,97 |
| Deslizamento | 0,55·200,55/74,24 ≥ 1,5 | 1,486, não passa | 1,486, não passa |
| Excentricidade | 1,50 − (359,56 − 121,13)/200,55 ≤ 3,00/6 | 0,311 m, base toda comprimida | |
| Pressão na base | 200,55/3·(1 ± 6·0,311/3) | 108,4 e 25,3 kPa | 108,4 |
| Fuste, Md | 1,4·(6·4³/6 + 3,33·4²/2) | 126,9 kN·m/m | 126,9 |
| Fuste, As | d = 0,255 m, x/d = 0,173 | 12,30 cm²/m | 12,30 |
| Base no ELU, empuxo × 1,4 | pesos × 1,4 e sobrecarga no talão × 1,4: ΣV = 307,4 kN/m, e = 0,237 m | 150,9 a 54,0 kPa | |
| Base no ELU, pesos favoráveis | pesos × 1,0, sem a sobrecarga no talão: ΣV = 200,55 kN/m, e = 0,553 > 0,50 m, contato de 2,84 m | 141,1 kPa a zero | |
| Ponta, Md, pesos × 1,4 | pressão de 150,9 a 125,1 menos 15,75 | 40,5 kN·m/m | 40,5 |
| Talão, Md, pesos × 1,0 | 83,25 menos a pressão de 86,5 a zero | 106,5 kN·m/m | 106,5 |
| Cortantes, fuste, ponta e talão | na face do fuste, o pior dos quatro casos | 85,9; 97,8; 87,1 kN/m | iguais |
| Fuste, VRd1 | item 19.4.1, k = 1,345 | 153,2 kN/m | 153,2 |

A primeira versão desta conta dava 127,4 kN·m/m no talão, porque punha a sobrecarga como carga sobre o talão e a tirava da pressão embaixo dele. Os quatro casos do ELU são pesos × 1,4 ou × 1,0 (ação favorável, NBR 8681), com e sem a sobrecarga sobre o talão nos dois lados da conta.

Fissuração, com a carga toda como frequente e cobrimento de 4 cm: com φ12,5 c/10 no fuste a tensão no aço dá 325 MPa e a fissura, 0,26 mm, abaixo de 0,3 mm. O Reação passou a escolher as barras e a conferir a fissura e a ancoragem:

| Parte | Momento de serviço | Barras do Reação | Fissura à mão | Reação |
|---|---|---|---|---|
| Fuste | 126,93/1,4 = 90,67 kN·m/m | φ16 c/15 | 0,288 mm | 0,288 mm |
| Ponta | pressão de 108,4 a 86,3 menos 11,25: 28,7 kN·m/m | φ12,5 c/18, pela mínima | 0,031 mm | 0,031 mm |
| Talão | 83,25 menos a pressão de 78,0 a 25,3: 72,9 kN·m/m | φ12,5 c/18, pela mínima | 0,200 mm | 0,200 mm |

A φ16 do fuste desce 41 cm na base, mais que os 0,7·60,3·0,93 = 39 cm da barra com gancho (9.4.2.5).

#### Consolo

Fd = 300 kN a 25 cm da face, Hd = 60 kN, seção de 30 × 50 cm com d = 45 cm, aparelho de 15 cm, C30, a/d = 0,56 (consolo curto). Sem o γn = 1,2, que o programa agora aplica por padrão.

| Passo | Conta | À mão | Reação |
|---|---|---|---|
| Limites dos nós | 0,85 e 0,72·(1 − 30/250)·fcd | 16,0 e 13,6 MPa | 13,6 |
| Tirante | (T − 60)·(0,45 − T/(2·0,30·16029)) = 300·0,25 + 60·0,05, equação do 2º grau | 243,7 kN | 243,7 |
| Braço | 0,45 − 243,7/(2·0,30·16029) | 0,425 m | 0,425 |
| Inclinação da biela | 0,425/(0,25 + 0,2·0,05), entre 0,57 e 2 | 1,633 (58,5°) | 1,633 |
| Tensão na biela sob o aparelho | 351,8/(0,30·0,180) | 6,51 MPa | |
| Contato sob o aparelho | 300/(0,30·0,15), governa | 6,67 MPa | 6,67 |
| Tirante, As | 243,7/43,48, acima do mínimo de 3,24 | 5,60 cm² | 5,60 |
| Costura | 40% do tirante | 2,24 cm² | 2,24 |

#### Escada

Lance de 2,80 m na horizontal, com espelho de 17,5 e piso de 28 cm, e patamar de 1,20 m, biapoiada em 4,00 m; h = 14 cm, revestimento de 1,0 e uso de 3,0 kN/m², C25, d = 11 cm.

| Passo | Conta | À mão | Reação |
|---|---|---|---|
| Carga no lance | 25·0,14/0,848 + 25·0,175/2 + 1 + 3 | 10,31 kN/m² | 10,31 |
| Carga no patamar | 25·0,14 + 1 + 3 | 7,50 kN/m² | |
| Reações | equilíbrio | 20,12 e 17,76 kN/m | |
| Momento máximo, em 1,95 m | 20,12·1,951/2, com γf = 1,4 | 27,48 kN·m/m | 27,48 |
| Armadura | 17.2.2 | 6,26 cm²/m | 6,26 |
| Cortante contra VRd1 | 19.4.1 | 28,2 contra 75,0 kN/m | iguais |
| Rigidez fissurada, φ10 c/10 | Branson, Mr = 12,57 e M = 15,43 kN·m/m | 0,646·Ic | |
| Flecha total | integral de M·m/EI, com o comprimento inclinado só no lance, vezes 2,32 da fluência | 19,2 mm, acima do limite de 16 | 19,8 mm, não passa |
| Fissura na frequente | σs = 212 MPa | 0,089 mm | 0,089 |

A flecha do Reação fica 3% acima porque ele toma a inclinação também no patamar. A armadura passa no estado-limite último e a peça reprova na flecha: a espessura de 14 cm não basta.

### Sapata: área comprimida da base

A conta à mão do muro pediu uma verificação que o Reação não fazia: pelo menos dois terços da base comprimidos com as cargas características (NBR 6122:2019, item 7.6.2, como citado por D. M. L. de Oliveira, UFMG, 2025, capítulo 6). A norma em si não foi lida, só a citação. A sapata isolada, a de divisa e a associada podiam sair "atende" com menos de dois terços em contato, desde que a pressão passasse. Agora saem com a verificação `AREA_COMPRIMIDA`. No muro ela não acrescenta nada: em 2.250 geometrias, nenhuma com tombamento, deslizamento e pressão em ordem ficou abaixo de dois terços.

## Sexta rodada: exercícios de livro refeitos em 26/12/2026

### Barras pelo caminho do usuário

Os exercícios de livro do motor (Hibbeler, McKenzie, Martha, Pfeil, Logan, AFNOR, SAP2000, Castillo e Advance Design) rodam duas vezes nos testes: em `Reacao.Solver.Tests`, direto no motor, e em `Reacao.Exercicios.Tests`, pelo caminho do usuário. Nele cada modelo vira projeto, é salvo num `.reacao`, aberto de novo e calculado como no botão Calcular, com o caso e a combinação 1,0 × caso, que têm de dar o mesmo. São os mesmos arquivos de teste, com os mesmos gabaritos. Resultado na versão de 26/12: 383 testes no motor e 311 pelo caminho do usuário, todos dentro da tolerância de cada um. Os que usam outra análise (colapso plástico, carga de Euler, cargas móveis e alguns de casca) rodam só no motor.

### Flecha de laje maciça contra a conta publicada e a medida na obra

`FlechaConcretoTests`. As duas lajes foram tomadas pelas fontes como apoiadas nas quatro bordas; carga quase permanente, carga aos 15 dias (αf = 1,46).

| Laje | Grandeza | Publicado | Reação |
|---|---|---|---|
| L3, 9,60 × 8,50 m, h = 15 cm (Pinto, 2015) | Flecha elástica (cm) | 2,18 | 2,18 |
| | Ma (kN·m/m) | 23,5 | 23,3 |
| | (EI)eq/EI, com o d da fonte | 0,50 | 0,505 |
| | Flecha total, seção mais solicitada na laje inteira (cm) | 10,7 | 10,4 |
| | Flecha total, trecho a trecho, o padrão (cm) | | 6,2 |
| | Medida na obra (cm) | 5,0 | |
| L14, 9,64 × 9,14 m, h = 22 cm (Arruda, 2018) | Flecha elástica (cm) | 1,02 | 1,01 |
| | (EI)eq/EI, com o Ma da fonte | 0,51 | 0,515 |
| | Flecha total (cm) | 4,92 | 2,35 com 30 dias; 2,48 com 15 |
| | TQS, grelha não linear (cm) | 3,64 | |
| | Medida na obra (cm) | 3,5 | |

- **L14.** A fonte usa Ma = 48,3 kN·m/m na quase permanente. O valor coincide com o momento de cálculo, 1,4·(g + q); em serviço o momento é 32, abaixo do Mr de 35, e a laje não fissura pela conta.
- **L3.** A rigidez da seção mais solicitada, aplicada à laje inteira, dá o dobro da flecha medida, na fonte e no Reação. Desde 26/12 o Reação soma a fissuração trecho a trecho, com os momentos do cálculo, e dá 6,2 cm; a conta da fonte fica como opção do critério. Uma placa ortótropa por diferenças finitas, fora do repositório, com o Branson em cada ponto e direção, dá 5,9 cm na L3 e 2,5 cm na L14; com 60% da rigidez à torção, 8,1 e 3,0 cm.
- **Fator de torção da laje (formato 55).** No Reação, a flecha total da L3 e da L14 dá 6,2 e 2,5 cm com torção inteira, 9,1 e 3,0 cm com 0,6, e 14,7 e 4,1 cm com 0,25. A medida é 5,0 e 3,5 cm: nenhum fator serve às duas, e o padrão fica em 1. A flecha elástica e o momento da placa apoiada com fatores 1, 0,6 e 0,25 conferem com a série da placa ortótropa a 2% e 3% (`SlabTwistTests`).
- **Fração do momento de fissuração** (`concrete.slab.crackingMoment`). Com 0,75 e 2/3 de Mr (o ACI 318-19, 24.2.3.5, usa 2/3), trecho a trecho, a L3 dá 8,1 e 9,0 cm e a L14, 2,6 e 2,9 cm. A L14 só passa da medida com cerca de 0,55, e aí a L3 dá o dobro da dela. O padrão segue 1, a conta da norma, com aviso: a L14 atende com 2,5 cm e a verificação mostra que ela iria a 4,7 cm se fissurasse antes.
- A flecha medida depende também da deformação das vigas, do escoramento e da carga real, que as fontes não informam.

### Vigas de aço e de madeira

`FlechaVigasTests`: Pfeil 6.5.4 (W 360 × 44, 7,5 m) 2,54 cm nos dois; terça de Calil e Molina em flexão oblíqua, 0,70 e 0,75 cm nos dois.

## Sétima rodada: prédio de concreto do livro de Araújo (26/12/2026)

J. M. de Araújo, *Projeto Estrutural de Edifícios de Concreto Armado*, 4ª ed., Editora Dunas, 2021: nove pavimentos, C25, CA-50, NBR 6118:2014. Testes `EdificioAraujoTests` (peças e pórticos) e `EdificioAraujoInteiroTests` (prédio com lajes, pelo caminho do usuário).

| Etapa | Livro | Reação |
|---|---|---|
| Pórticos: rigidez, deslocamentos, momentos e normais do vento | mais de 380 valores | todos dentro do arredondamento, menos o deslocamento médio do pórtico y no ELU (+4%) |
| Vigas V222, V226 e viga de 5 + 3 m: reações e momentos | 13 valores | iguais |
| Armaduras da V226 e da V202 (cm²) | 0,72; 2,17; 2,53; 0,72; 1,15; 10,81; 6,90 | 0,72; 2,18; 2,52; 0,72; 1,15; 10,81; 6,90 |
| V226: σs (MPa) e abertura de fissura (mm) | 278; 0,19 | 290; 0,19 |
| V226: flecha fissurada com fluência (cm) | 0,86 | 0,86 com a rigidez do vão; 0,88 com a ponderada |
| Lajes isoladas: momentos (kN·m/m) | L207: 4,95 e 4,22 | 4,85 e 4,24; nas cinco lajes, até 2% |
| Pilar P5: Md,tot (kN·m) | 51,44; 46,83; 42,26 | 51,44; 46,92; 42,19 |
| Pilar P5: As (cm²) | 16,02; 10,71; 5,57 | até 0,8 a mais |
| Carga por pavimento, metade do prédio (kN) | 1070 | 1070 |
| γz em x e em y | 1,08 e 1,07 | 1,07 e 1,08 |
| Estacas do P3, serviço e ELU (kN) | 332; 465 e 169 | 332; 465 e 169 |
| Viga de equilíbrio, As para M = 466 kN·m (cm²) | 23,52 | 23,53 |

Diferenças que não são erro:

- **Divisão da carga entre os pilares** (P4 −16%, P1 +11%). O livro calcula cada viga sozinha, com a viga de apoio como apoio fixo. Uma grelha só com as vigas e as cargas do livro já leva o P4 de 170,6 para 150 kN; a continuidade com pilares e lajes faz o resto.
- **As do P5.** O livro usa o diagrama retangular; o Reação, a parábola-retângulo. A conta à parte com o retângulo dá os valores do livro.
- **P2 na direção x** (171,95 contra 165,2 kN·m). O livro soma ℓe/400 = 0,7 cm ao momento do extremo, o que o Reação não faz quando o momento mínimo já está atendido.
- **σs** com αe = 15 (17.3.3.2), a favor da segurança.

O que a comparação achou no Reação está em [limitacoes.md](limitacoes.md), na seção do concreto.

## Oitava rodada: galpão do livro de Pinheiro (27/12/2026)

A. C. F. B. Pinheiro, *Estruturas metálicas: cálculos, detalhes, exercícios e projetos*, 2ª ed., Blucher, 2005, cap. 11 (p. 155 a 213): galpão de 20 × 30 m com tesoura treliçada, NBR 8800:1986. Teste `GalpaoPinheiroTests`; o vento já estava em `WindTextbookTests`.

| Item | Livro | Reação | Motivo da diferença |
|---|---|---|---|
| Tesoura, banzo de cima DE (peso próprio / vento 1) | −39,46 / +40,24 kN | −39,52 / +40,30 kN | Ângulos arredondados no livro |
| Tesoura, reações no vento 1 (H, VA, VB) | 1,231 / 23,60 / 17,51 kN | 1,231 / 23,62 / 17,48 kN | Idem |
| Reação horizontal no vento 2 | 2,415 kN | 1,879 kN | A do livro não fecha com as cargas dele |
| Terça, M_x e flecha | 4,87 kN·m; 16,3 mm | 4,87 kN·m; 16,7 mm | E de 205 contra 200 GPa |
| Terça, interação | 0,60 | 0,51 | M_y resistente da edição atual |
| Banzo de cima 2L 76,2 × 6,35, N_c,Rd | 181 kN | 220 kN | Curva única e γ_a1 da edição atual |
| Montante 2L 31,75 × 6,35 pelo vértice, N_c,Rd | 30,1 kN | 26,4 kN | Deformação das presilhas, que o livro não conta |
| Contraventamento, diagonais | 7,58 / 5,42 / 3,25 / 1,08 kN | iguais | |
| Coluna 2 U 203 × 17,1, momento na base | 44,9 kN·m | 44,9 kN·m | |
| Coluna, interação | 0,40 | 0,88 | O livro conta as duas peças em dobro; sem isso, 0,73. O resto é a FLT de cada U sozinho, a favor da segurança |
| Chumbador, tração | 89 kN | 52,5 kN | O livro não desconta a compressão |

A comparação achou a esbeltez de 2L em Z e pelos vértices medida nos eixos geométricos (128 em vez de 190 no montante de 2L 31,75), corrigida; a compressão já usava o eixo principal.

## Nona rodada: cursos de Araújo (27/12/2026)

J. M. de Araújo, Editora Dunas: *Curso de Concreto Armado*, 4ª ed., 2014, vol. 1 e 2, e *Programas para Dimensionamento e Verificação de Concreto Armado*, 1ª ed., 2018, todos pela NBR 6118:2014. Teste `CursoAraujoTests`. Esses três livros não trazem fundações.

| Item | Livro | Reação | Motivo da diferença |
|---|---|---|---|
| Flexão, retangular 15 × 40, C20, M_k 70 (*Programas*, p. 27) | 7,46 + 2,04 cm² | igual | |
| Flexão, T, C20, M_k 178,57 (*Programas*, p. 50) | 18,49 + 2,09 cm² | igual | |
| Momento de ruína de seções e pilares, C20 e C30 (*Programas*, p. 70, 113 e 141) | 107,0 a 180,1 kN·m | até 1 % | |
| O mesmo, C50 a C90 | 167,1 a 202,6 kN·m | até 8 % menor | η_c da edição de 2023 (8.2.10.1) |
| Cortante com armadura calculada (*Programas*, p. 84) | 1,74 a 3,92 cm²/m | igual | |
| Torção, A_90 e A_sl (*Programas*, p. 174) | 2,84 cm²/m; 2,78 cm² | iguais | |
| Estribo com torção e cortante (*Programas*, p. 174) | 5,68 cm²/m | 8,44, agora 6,23 | A mínima entrava três vezes; o resto é o cobrimento |
| Laje sem estribo, V_Rd1 (vol. 1, p. 249) | 39,8 kN/m | 39,2 | Arredondamento |
| Ancoragem, sete casos (vol. 1, p. 278 a 282) | 18 a 60 cm | até 2 % | |
| Flecha inicial e total (vol. 2, p. 307 e 308) | 1,11 e 2,51 cm | 1,07 e 2,43 cm | E_s de 200 contra 210 GPa |
| Abertura de fissura (vol. 2, p. 351) | 0,38 e 0,25 mm | até 5 % | |
| Duas lajes contínuas, seis vãos (vol. 2, p. 151) | M_e 3,78 a 4,70 kN·m/m | positivos até 4 % maiores; M_e 3 a 5 % menor | O negativo no apoio converge com a malha (12 % menor com 15 cm, 5 % com 5 cm) |
| Laje em L, quatro larguras (vol. 2, p. 148) | 5,34 a 6,03 kN·m/m | até 8 % maior | Já convergido no Reação; o livro não diz a malha |
| Lajes sobre vigas flexíveis (vol. 2, p. 159) | M_e 0,96 a 2,61 kN·m/m | até 5 % | |
| Viga contínua 5 + 4 m, 1º vão (vol. 2, p. 231 a 245) | 3φ12,5; 4φ12,5; φ5 c/ 16 | iguais | |
| A mesma, 2º vão | 22,5 kN·m; 1,84 cm² | 18,0, agora 22,5; 1,81 cm² | Faltava o positivo mínimo de 14.6.6.1 a |

## Décima rodada: volumes 3 e 4 do curso de Araújo (27/12/2026)

J. M. de Araújo, *Curso de Concreto Armado*, 3ª ed., Editora Dunas, 2010, vol. 3 e 4, pela NBR 6118:2003. Teste `CursoAraujoVol3e4Tests`. As figuras do livro são valores de cálculo ou de serviço conforme o exemplo.

| Item | Livro | Reação | Motivo da diferença |
|---|---|---|---|
| Pilar curto 20 × 40, C20 a C40, duas e quatro camadas | 9,00 a 24,95 cm² | até 2 % | |
| O mesmo, C50 | 8,03 e 10,93 cm² | 8,44 e 11,86 cm² | η_c da edição de 2023 (8.2.10.1) |
| Flexão oblíqua, quatro casos | 13,69 a 20,48 cm² | 3 a 6 % menor | O livro usa 0,80·f_cd na oblíqua |
| Pilar em balanço de 8 m: λ, M_d, A_s com fluência | 69; 104,5 kN·m; 24,75 cm² | 69,3; 105,3; 25,18 | |
| Pilar intermediário de edifício, A_s com fluência | 25,67 cm² | 26,55 cm² | O livro soma a fluência com λ > 50; a norma só pede com λ > 90, e o programa a deixa fora |
| Pilar de extremidade com momentos reversos, e_1 + e_2 | 5,04 cm | 3,92, agora 5,09 cm | Faltava a envoltória mínima com 2ª ordem quando λ > 90 e no pilar-parede; no caminho usual já existia |
| Pilar-parede: α_x, α_y e ℓ_e das lâminas | 0,45; 1,06; 100 e 285 cm | iguais | |
| Rigidez equivalente de pórtico, duas cargas | 27,34 e 21,90 × 10⁶ kN·m² | iguais | |
| Flexo-tração, três casos | 6,85 a 18,48 cm² | até 2 % | |
| Viga-parede ℓ/h 1,5 e 1,9, tirante | 0,91 e 2,20 cm² | 0,91 e 1,77, agora 2,20 | O braço de alavanca não tinha o teto do CEB |
| Viga-parede ℓ/h 1,1, tirante | 0,69 cm² | 0,77 cm² | Biela limitada a tg θ = 2 (22.3.1) |
| Consolo com a/d 0,4, tirante | 2,42 cm² | 1,84 cm² | Consolo muito curto por atrito-cisalhamento (NBR 9062); o livro usa bielas e tirantes |
| Cinco reservatórios em cascas, fundo e meio das paredes | 0,68 a 10,55 kN·m/m | até 2 % | |
| Os mesmos, momentos nas arestas | 0,83 a 13,69 kN·m/m | 3 a 14 % maior | Malha do livro mais aberta; no Reação, 10 e 5 cm dão o mesmo |
| Laje nervurada como placa de espessura equivalente | 30,19 e 21,47 kN·m/m; 0,82 cm | 30,00 e 21,55; 0,82 | |
| A mesma, como laje nervurada do programa | idem | 47,3 e 34,1 kN·m/m | O Reação só conta a torção da mesa e das almas. Por nervura, 3,55 e 2,64 cm² (antes 3,55 nas duas) contra 2,25 e 1,59; sem torção nenhuma, o equilíbrio pede 30,8 kN·m por nervura nas duas direções, e o livro arma para 25,4 e 18,0 mais o aço de canto |
| Laje lisa 21 × 12 m, reação do pilar e momento no vão | 326,9 kN; 30 kN·m/m | 325,9; 30,5 | |
| Punção em pilar interno, τ_Sd e A_sw | 0,64 MPa; 2,40 cm² | 0,64; 2,16 | Arredondamento do livro e f_ywd de 300 MPa |
| Sapata associada, momento e cortante | 69,8 kN·m; 360,4 kN | 70,2; 360,1 | |
| Sapata isolada, A_s,a | 5,92 cm² | 5,92 nas bielas; 5,00 no programa | Rígida no livro e flexível na NBR 6118 (22.6.1) |

O resultado de 3,92 cm vale para o cálculo direto de `ColumnSecondOrder`: no programa, o pilar do livro (λ 69) já saía com a envoltória, por outro caminho.

A caixa inteira da aba Reservatórios (`WaterTankBoxTests`, 30/12/2026) refaz o reservatório do exemplo do cap. 5 com as paredes ligadas entre si, em vez de presas nas arestas: 10,5 contra 10,55 kN·m/m no vão curto do fundo, 5,0 contra 4,43 no longo, e as arestas de 7 a 12 % acima das do livro. A caixa comprida e aberta fecha com o balanço (13,28 contra 13,33 kN·m/m) e com a força do pé da parede no fundo (20,6 contra 20 kN/m).

## Décima primeira rodada: conceitos de análise do livro de Kimura (27/12/2026)

A. Kimura, *Informática Aplicada em Estruturas de Concreto Armado*, PINI, 2007, pela NBR 6118:2003. Teste `KimuraTests`. A maior parte dos exemplos do livro usa modelos prontos sem dar vãos nem cargas; entram na tabela os que dá para refazer.

| Item | Livro | Reação | Motivo da diferença |
|---|---|---|---|
| Barra engastada de 5 m, 1ª ordem: deslocamento e momento | 22 cm; 50 tf·m | 21,6; 50 | Arredondamento do livro |
| γz com rigidez integral, 0,7·E·I e γf/γf3 | 1,14; 1,21; 1,191 | 1,138; 1,209; 1,187 | |
| α e α1 | 0,514; 0,3 | 0,509; 0,3 | |
| Momento final por 0,95·γz e por P-Delta | 56,55 e 59,9 tf·m | 56,4 e 59,7 | |
| Pilar 60 × 30, 16 φ20, N = 150 tf: M_Rd e E·I_sec | 24,6 tf·m; 1.791 tf·m² | 25,4; 1.855 | |
| O mesmo, N = 300 tf | 13,6; 2.171 | 15,0; 2.302 | Perto do limite da seção, 5 % na normal muda 10 % no momento |
| O mesmo com φ25, N = 300 tf | 24,6; 2.684 | 26,1; 2.796 | |
| Laje 4 × 4 m em vigas de 20 × 80 e 20 × 40, momento na viga | 3,5 e 2,7 tf·m | 3,4 e 2,1 | Grelha no livro, placa contínua com a viga aqui; nos dois a viga rígida leva mais |
| Viga entre pilares de 150 cm, momento no apoio, de eixo a eixo e com trecho rígido | 6,71 e 4,26 tf·m | 6,63 e 4,16 | O trecho rígido automático não existia. Vão e carga deduzidos do próprio exemplo |
| A mesma, flecha com e sem trecho rígido | 0,42 vez | 0,47 vez | Altura do pilar não informada |
| Viga na ponta de pilar alongado | 10,07 para 4,24 tf·m, sem vão | 6 a 21 % a mais que a malha de casca com o pilar inteiro, até 5 % com a faixa efetiva | A faixa efetiva não existia |
| Efeito construtivo em prédio alto | conceito | perdia-se com P-Delta ligado; agora entra | |

Seguem o livro, conferidos no código: combinações, majoração das ações horizontais por 0,95·γz só até 1,3, 15.7.3, torção das vigas a 15 %, redistribuição δ e distribuição da carga da laje pela rigidez.

## Décima segunda rodada: livro de bielas e tirantes de Silva e Giongo (27/12/2026)

R. C. da Silva e J. S. Giongo, *Modelos de Bielas e Tirantes Aplicados a Estruturas de Concreto Armado*, EESC-USP, 2000, pelo projeto de revisão da NBR 6118 de 2000, pelo CEB-FIP MC 1990 e pela NBR 9062:1985. Teste `GiongoTests`. O livro não trata de blocos nem de sapatas.

| Item | Livro | Reação | Motivo da diferença |
|---|---|---|---|
| 3.1, viga 12 × 40, estribos pelos modelos I e II | 1,19 e 0,87 cm²/m | 1,19 e 0,88 | |
| 3.2, viga de transição 60 × 180, estribos pelos modelos I e II | 37,9 e 27,5 cm²/m | 37,9 e 27,5 | |
| 4.1, viga-parede biapoiada, tirante | 69,3 kN; 1,60 cm² | 70,9; 1,63 | Braço de alavanca do CEB |
| 6.1, consolo 80 × 80, tirante sem γn | 17,3 cm² (fórmula da NBR 9062) | 16,1 | Bielas e tirantes; a fórmula é valor inicial (NBR 9062, 7.3.5.3) |
| O mesmo, com γn = 1,2 da NBR 6118:2023 | não tem | 19,6 cm² | O coeficiente faltava no Reação |
| 6.2, dente Gerber, tirante | 106,3 kN; 2,5 cm² | 96,2; 2,2 | Braço de 12 cm arbitrado no livro, 13,2 cm pelo nó comprimido aqui |
| 6.3, viga com abertura de 40 × 20 cm: força nos banzos | 126 kN | 142,8 | Braço entre os eixos dos banzos, 35 cm; no livro, 45 e 30 cm até as duas camadas de tração |
| O mesmo, aço do banzo de baixo | 2,90 cm² | 4,42 | Entra o momento V·a/2 nas pontas do banzo, que muda de face de uma ponta à outra |
| O mesmo, estribos ao lado da abertura | 0,42 cm² | 0,77 | 2·V nos dois; o livro toma V no meio da abertura e sem o 1,4 |

O dente Gerber estava errado: a biela ia só até a face da viga, e no exemplo 6.2 o tirante sairia com 52 kN. Pela NBR 6118:2023, 22.5.2.2 a, ela vai até a armadura de suspensão, dentro da viga. A viga-parede contínua (exemplo 4.2) entrou em 30/12: reações iguais e, com o braço de 0,9·h do livro, os mesmos 100 e 120 kN nos tirantes; com o do CEB, 0,69·h, saem 30 % maiores. Não comparados: nós de pórtico (capítulo 5), que ele não verifica.

## Décima terceira rodada: volume 2 de Carvalho e Pinheiro (29/12/2026)

R. C. Carvalho e L. M. Pinheiro, *Cálculo e detalhamento de estruturas usuais de concreto armado*, vol. 2, 1ª ed., PINI, 2009, pela NBR 6118:2003. Teste `CarvalhoPinheiroTests`.

| Item | Livro | Reação | Motivo da diferença |
|---|---|---|---|
| 1.1 e 1.2, nervuras: As e τRd1 | 1,76 a 5,44 cm²; 587 kN/m² | até 0,6 % | |
| 1.3, nervurada em duas direções pela grelha: momento e flecha | 31,7 kN·m; 6,38 mm | 32,7; 6,78 | A flecha saía 5,51 mm: a casca tinha o Poisson de uma maciça |
| 2.1 a 2.4, laje lisa: reações e As | 270 a 651 kN; 2,4 a 14,5 cm²/m | até 4 % e 2 % | Faixas no livro, cascas aqui |
| 2.7, punção com pilar Ø 50: τSd em C e em C' | 2.960 e 1.152 kN/m² | 2.960 e 1.153 | O Reação tomava o pilar como quadrado de lado D |
| 2.8, punção com momento: τRd1 | 854 kN/m² | 773 | Fator de altura limitado a 2 na edição de 2023 |
| 3.2, pressão do vento a 3,10 m | 0,552 kN/m² | 0,614 | O livro extrapola S2 abaixo de 5 m |
| 3.6 e 3.7, α e γz | 0,38; 1,04 | 0,381; 1,043 | |
| 4.4 a 4.11, flexão composta normal e oblíqua: As | 5,9 a 48,5 cm² | até 7 % ou 0,9 cm² | Ábacos no livro; em 4.5, x/d ≤ 0,45 pede armadura dupla |
| 5.8 a 5.13, pilares: e2 e As | 1,52 a 3,75 cm; 16,3 a 32 cm² | 0,2 %; até 8 % | Ábacos no livro |
| 6.1, 6.4 e 6.5, sapata: As | 9,49; 9,62; 13,28 cm² | 10,2; 10,9; 16,3 | Bielas com a pressão máxima em toda a base, a favor da segurança |
| 6.6, viga alavanca: R1, V e M | 1.382,5; 758 kN; 522 kN·m | iguais | O estribo do livro esquece o 0,9 do braço: 19,8 contra 22,0 cm²/m |
| 7.2 e 7.4, blocos: tensão na estaca | 14,1; 10,56 MPa | 13,1; 9,56 | Braço 0,9·d no livro, d aqui |

O que estava errado no Reação, contra a segurança: o pilar circular entrava como quadrado de lado D na punção, na sapata e no bloco (tensão junto ao pilar até 22 % menor), e a nervurada em duas direções tinha flecha uns 15 % menor e, em painel 1:1,5, momento do vão menor uns 6 % menor. Outros erros do livro: os momentos da figura 3.15 equilibram o dobro das forças indicadas, o deslocamento do 1º nível no exemplo 3.7 não segue os outros e o exemplo 6.2 usa a força errada no cortante.

## Décima quarta rodada: Wight e MacGregor, do modelo às barras (29/12/2026)

J. K. Wight e J. G. MacGregor, *Reinforced Concrete: Mechanics and Design*, 6ª ed., 2012, pelo ACI 318. Teste `MacGregorTests`. O aço do livro é multiplicado por φ·fy/fyd, para comparar forças e não normas. Os exemplos foram escolhidos pelo trecho entre a conta e as barras, onde estava parte dos defeitos anteriores.

| Exemplo | Livro | Reação | Observação |
|---|---|---|---|
| 6-4, suspensão de 90 kip de vigas de 21 pol. em viga de 30 | 63 kip | 63 kip | A força batia; os estribos automáticos não a levavam. Corrigido |
| 5-1, pórtico de três vãos com a sobrecarga alternada: positivo do vão da ponta | 142 kN·m | 138 kN·m | Com ela em todos os vãos o positivo do meio cai mais de 5 %, e o programa não avisava. Corrigido |
| 5-1, positivo do vão do meio | 77 kN·m | 88 kN·m | O livro usa trecho rígido no pilar, que o modelo do teste não tem |
| 7-2, torção: estribo de um ramo com a cortante | 6,72 cm²/m | 6,39 cm²/m | Vc e θ de cada norma |
| 7-2, As do momento | 14,5 cm² | 14,5 cm² | |
| 15-5, sapata associada: cortante e momento negativo | 2.220 kN e 2.847 kN·m | 2.219 kN e 2.863 kN·m | |
| 15-5, As de cima | 74,6 cm² | 76,4 cm² | |
| 17-2, viga-parede: tirante | 1.966 kN | 2.562 kN | Braço do CEB, menor que o do livro: 30 % a favor da segurança. As barras saíam pela viga esbelta (48 cm² contra 59 pedidos). Corrigido |
| 17-3, viga-parede contínua: tirantes embaixo e no apoio | 2.482 e 2.745 kN | 3.679 e 3.427 kN | Braço do CEB, 78 pol. contra 96 do livro, que o estado plano de tensões confirma. Com o braço do livro, o do apoio daria 2.785 kN. A deformação por cortante passa momento do apoio para o vão. As barras saem automáticas |
| 17-4, consolo: tirante | 587 kN | 573 kN | Com γn 1,2 (NBR 6118, 22.2) |
| 17-6, dente Gerber: tirante | 342 kN | 383 kN | O γn 1,2 responde pela diferença |

## Décima quinta rodada: fundações profundas e pré-moldado (29/12/2026)

U. R. Alonso, *Dimensionamento de fundações profundas*, 1989 (teste `AlonsoTests`), e M. K. El Debs, *Concreto pré-moldado: fundamentos e aplicações*, 2000 (testes `ElDebsTests` e `CorbelTests`), lidos por inteiro.

| Exemplo | Livro | Reação | Observação |
|---|---|---|---|
| Alonso 1.7, pares N e M da estaca Ø 60 cm | tabela da p. 27 | 3,5 % até 1.285 kN | Acima disso a tabela passa de 4 a 20 % do valor exato, que é o do Reação (integração em poucas faixas no livro) |
| Alonso 2.2 e 2.6, bloco rígido com estacas inclinadas | cargas nas estacas | iguais | Modelo de barras |
| Alonso 4.1 a 4.5, estaca com força horizontal | deslocamentos e momentos | 3 % | Molas lineares |
| Alonso 4.4, topo engastado | 236 kN·m | 243,5 kN·m | A própria conta impressa dá 243,5 |
| El Debs, Anexo C, viga com ligação deformável nas pontas | momentos de bloqueio | iguais | Molas diferentes em cada ponta |
| El Debs, p. 142, consolo muito curto | o maior entre atrito-cisalhamento e bielas | igual | O Reação usava só o atrito e dava até uns 10 % menos aço com força horizontal alta. Corrigido |
| Elliott, *Precast Concrete Structures*, 2002, 6.4: momento nos nós do pilar pela reação excêntrica (`ElliottTests`) | 59,3 e 24,0 kN·m | iguais | Com a excentricidade dada na ponta da viga. Com a rótula no eixo o momento sumia sem aviso; agora sai a pendência |

R. Eligehausen, R. Mallée e J. F. Silva, *Anchorage in Concrete Construction*, 2006, também lido por inteiro, não traz exemplo resolvido. A comparação dos modos de ruptura mostrou quatro que as bases não verificavam: arrancamento da cabeça do chumbador, rompimento lateral junto à borda, quebra da borda na frente do dente de cisalhamento e, nas bases de tubo, cantoneira e escada, quebra da borda pela cortante dos chumbadores. Entraram pelo ACI 318-19 (17.6.3, 17.6.4, 17.11.3, 17.7.2 e 17.8.3), com contas à mão em `ColumnBaseDesignTests`.

## Viga com capa em duas etapas (01/01/2027)

Exemplo 5.3 de K. S. Elliott, *Precast Concrete Structures*, 2002, p. 128-131 (BS 8110): peça de 30 × 40 cm com 20 cm de capa, vão de 6 m, 20,88 kN/m na montagem (`PrecastStageTests`).

| Grandeza | Livro | Reação | Observação |
|---|---|---|---|
| Aço da montagem, M = 131,5 kN·m | 10,30 cm² | a menos de 0,35 cm² | Com o mesmo momento de cálculo; no Reação o peso leva 1,3 (Tabela 11.1, construção), e não 1,4 |
| Aço total | 10,30 + 11,46 cm² | o da seção inteira com o momento total | A NBR 9062, 6.3.2, permite o cálculo monolítico no ELU, com o da montagem como mínimo; o BS 8110 soma as duas etapas |
| Flecha da montagem | 12,4 mm | entra só o que passa da flecha do mesmo peso na seção completa | Parcela conferida pela solução fechada 5·q·ℓ⁴/384 |

O contato entre os concretos confere com as Equações 1 e 2 e a Tabela 10 da NBR 9062 feitas à mão. Elliott (ex. 5.8) usa o dobro da tensão média na ponta do vão e toda a força no aço; a NBR usa a média com a parcela do concreto.

## Pré-laje (01/01/2027)

Altura útil do exemplo 4.13 de Elliott, 2002, p. 106-108 (placa de 5 cm, capa de 11 cm, φ 16, cobrimento de 25 mm): 127 mm, igual ao livro (`PrecastPlankTests`). Numa faixa biapoiada de 4 m com 10 kN/m², calculada no solver, a tensão no contato fica a menos de 10 % de q·L/4/(0,9·d), a da NBR 9062:2017, 6.3.3, com av = L/2 (`SlabChecksTests`). O exemplo soma as armaduras da montagem e do uso (BS 8110); aqui a seção inteira leva o total no ELU, como permite a NBR 9062, 6.3.2.

## Escoras da laje treliçada na concretagem (01/01/2027)

Distância entre linhas de escoras pela treliça da vigota sozinha (`LatticeShoringTests`), contra a tabela 1 do catálogo Laje Fácil da Termotécnica (TTCA-TEC003, 2007), entre-eixo de 60 cm com EPS. A tabela não diz as cargas nem o coeficiente de flambagem da diagonal: o K = 0,8 das diagonais foi escolhido por ela, e a comparação é de ajuste, não prova independente. Nas 11 linhas o Reação fica entre 25 % abaixo e 10 % acima. Um caso (TR 12645, vão de 3,00 m) foi conferido à mão: uma linha de escoras no meio, aproveitamento de 0,99 no banzo superior.

## Laje em balanço com γn (30/12/2026)

Balanço de 1,2 m com 10 kN/m² e 1,4 no ELU, sobre viga de 20 cm (conta própria pela estática, na face da viga: M = γn·1,4·10·1,1²/2). O teste aceita 12 % pela malha.

| h | γn (Tabela 13.2) | Momento à mão | Situação no Reação |
|---|---|---|---|
| 9 cm | 1,45, o do limite | 12,3 kN·m/m | não atende: mínimo de 10 cm |
| 10 cm | 1,45 | 12,3 kN·m/m | atende |
| 12 cm | 1,35 | 11,4 kN·m/m | atende |
| 20 cm | 1,00 | 8,5 kN·m/m | atende |

No prédio da Paiva (UFRJ, 2023), as sacadas L3 e L9 de 12 cm passam a levar γn = 1,35: até 7,5 cm²/m em cima. Todas as lajes maciças seguem atendendo.

## Armadura mínima da viga T com a mesa tracionada (30/12/2026)

Conta própria pela NBR 6118:2023, 17.3.5.2.1 (Md,mín = 0,8·W0·fctk,sup, com o W0 da seção bruta na fibra mais tracionada). T 20 × 60 com mesa de 80 × 12 cm, C25, d = 55,5 cm: W0 de cima = 29 897 cm³, Md,mín = 79,75 kN·m.

| | À mão | Reação antes | Reação |
|---|---|---|---|
| As,mín de cima | 3,46 cm² | 1,80 | 3,46 |

O ACI 318 dispensa esse aumento na viga contínua e o pede na isostática; a NBR não separa os casos.

## Cortante e torção do pilar circular (30/12/2026)

Conta própria: Ø 40 cm, C30, V = 250 kN e T = 20 kN·m, estribo com 33,5 cm de diâmetro no eixo e barras a 4,5 cm da face. Teste `CircularColumnTests`.

| | À mão e no Reação |
|---|---|
| Vc e VRd2 com bw = D e d = 0,8·D | 111,2 e 651,7 kN |
| Asw/s (dois ramos) | 12,13 cm²/m |
| TRd2, A90/s e Asl | 66,6 kN·m, 3,25 cm²/m e 3,07 cm² |

## Giro em planta em 2ª ordem (30/12/2026)

Wight e MacGregor, *Reinforced Concrete*, 6ª ed., 12-9, p. 627. Oito pilares num piso rígido a 4 m, quatro engastados a (±c; ±c) do centro e quatro articulados a (±6; ±6), com P em cada topo; α = K_θ·h/ΣP·r² (`TwistStabilityTests`).

| Caso | À mão | Reação |
|---|---|---|
| c = 1 m, P = 500 kN | 0,507 (instável) | dentro de 0,5 % |
| c = 5 m, P = 500 kN | 7,68 (avisa) | dentro de 0,5 % |
| c = 5 m, P = 100 kN | 38,4 (sem aviso) | dentro de 0,5 % |
| Quatro andares, contra o 1º modo de flambagem do modelo | – | até 5 % acima |

Em dois prédios completos, o fator que multiplica o giro sai 1,06 (casa) e 1,07 (nove pavimentos), sem aviso.

## Parede do modelo (30/12/2026)

Faixa de 1 m em conta fechada contra as cascas do modelo (malha de 0,25 m), em `WallDesignTests`.

| Caso | Conta fechada | Reação |
|---|---|---|
| Cortina de 3 m em balanço com água, 25 cm | 1,4·γ·H³/6 = 63,0 kN·m/m no pé | 67,5 |
| A mesma, 20 cm, apoiada na laje de cima | 1,4·γ·H³/15 = 25,2 no pé e 1,4·γ·H³/33,5 = 11,3 no vão | entre 22 e 26,5; entre 8 e 12,5 |
| Parede de 15 cm com 700 kN/m, entre lajes | seção com as barras adotadas no momento mínimo mais 2ª ordem | aproveitamento de 0,80 a 1,02 |

## Omissões silenciosas

Varredura de 22/12/2026: casos em que o Reação mostrava "atende" sem a verificação que a norma pede, ou perdia carga, barra ou ligação sem aviso. Cada caso tem um teste de regressão em `tests/Reacao.Mcp.Tests/OmissionRegressionTests.cs`. O teste falha se a barra sair "atende" sem a verificação ou sem a nota de pendência. Os casos que esperam a correção da frente dona estão com `Skip`, e o `Skip` é tirado quando a correção entra no main.

| Omissão | Frente | Teste | Estado |
|---|---|---|---|
| Torção ignorada no aço laminado, formado a frio e madeira (W 200 com T = 4 kN·m saía "atende") | Normas | `Torcao` | corrigido (verificação por barra) |
| Formado a frio com KL/r > 200 saía "atende" | Normas | `Esbeltez_do_formado_a_frio` | corrigido (verificação por barra) |
| Flecha de aço e madeira sem limite nos critérios: nem verificação nem nota | Normas | `Flecha_do_aco_sem_limite` | corrigido (verificação por barra) |
| Vibração de piso não verificada e sem nota | Normas | sem teste | nota `VIBRACAO_NAO_VERIFICADA` na viga (verificação ainda pendente) |
| Caso de carga fora das combinações perdido sem aviso | Motor | `Caso_fora_das_combinacoes` | resolvido: aviso `CASO_FORA_DAS_COMBINACOES` (#818) |
| Pilar de concreto não marcado, comprimido, verificado só à flexão simples | Concreto | `Pilar_de_concreto_nao_marcado` | resolvido com nota (passa) |
| Viga de concreto tracionada verificada como flexão simples, sem nota | Concreto | `Viga_de_concreto_tracionada` | resolvido: verificada à flexo-tração (#821) |
| Viga de concreto em flexão oblíqua | Concreto | `Viga_de_concreto_em_flexao_obliqua` | resolvido: a viga sai "não verificada" (#821) |
| Fundação com `SEM_SERVICO` ou `SEM_ELU` sai "atende"; deslizamento e tombamento da sapata não verificados | Concreto | `FoundationDesignerTests.MissingCombinationsLeaveTheFoundationNotCheckedAndHorizontalForceIsNoted` (Codes) | resolvido (#821): sem combinação a fundação fica não verificada; força horizontal gera a nota `DESLIZAMENTO`; tombamento aparece como aproveitamento infinito do solo (resultante fora da base) |
| B2 de galpão sem diafragma pela soma do galpão e com a abertura do pórtico pela carga vertical (pórtico mais carregado saía 1,111 contra 1,292 real) | Motor | `StoreyBuilderTests.Heavier_frame_governs_the_B2_without_diaphragm` (Editor) | resolvido: B2 por pórtico (#846) |
| Chapa de cisalhamento: contato na ponta da viga, alma da viga, garganta mínima e alma do apoio não conferidos (SCI P358) | Ligações | `PlateDesignTests.Chapa_de_cisalhamento_confere_a_ponta_da_viga_do_exemplo_1_do_P358` (Connections) | resolvido (#836) |
| Ligação articulada de registro com momento de eixo forte na ponta saía "atende" só pela cortante; emenda e base com momento de eixo fraco | Ligações | `Articulada_com_momento_na_ponta_nao_atende` | resolvido (#862) |
| Laje protendida por faixas: na faixa sem cabo o hiperestático entrava sem perdas progressivas (Md 3,4% baixo) | Concreto/OpenSees | `SlabChecksTests.Long_term_losses_also_reduce_the_hyperstatic_moment_of_strips_without_tendons` (Editor) | aguardando o #841 |
| Viga mista contava os conectores de meio vão também com o momento máximo no terço | Normas | `SteelMemberDesignerTests.Viga_mista_com_momento_maximo_no_terco_conta_os_conectores_ate_o_terco` (Codes) | resolvido (#838) |
| Cumeeira paralela ao lado menor: com vento ao longo da cumeeira a zona IJ da Tabela 7 dava −0,20/−0,40 contra −0,56 a −0,64 no túnel (#848) | Vento | `Cumeeira_paralela_ao_lado_menor_nao_alivia_a_agua` | resolvido: água inteira com o Ce de EG (#871) |
| Viga de aço só com combinação última: flecha sem verificação e sem nota (a nota `FLECHA_NAO_VERIFICADA` só sai quando há combinação de serviço) | Normas | `Flecha_sem_combinacao_de_servico` | resolvido (#882) |
| Viga mista saía "atende" sem o cisalhamento longitudinal da laje e sem a fase de construção (notas explicativas fora de `PendingChecks`) | IA/Normas | `SteelMemberDesignerTests.Viga_mista_pelo_criterio_resiste_ao_momento_positivo_com_a_laje` (Codes) | resolvido: "atende com pendência" (`VIGA_MISTA_OMISSOES`); a fase de construção virou a verificação `nbr8800.mista.construcao` |
| Viga que só atende com o par de enrijecedores (5.7) e ligação de madeira por pinos sem espaçamentos e bordas | Normas | notas `ENRIJECEDOR_NECESSARIO` (#913) e `MADEIRA_LIGACAO_ESPACAMENTOS` (#922) | códigos já em `PendingChecks`; saem com pendência quando os PRs entrarem |
| Joelho e cumeeira só pelo momento (sem o normal acima de 5% de N_pl nem a cortante nos parafusos); malha só na combinação de maior momento | Ligações | passos `ligacao.momento.normal` e `ligacao.momento.cortante` (#939) | resolvido (#939) |
| Calculadoras avulsas do módulo Concreto: muro sem o cortante do fuste e da base, escada sem flecha nem fissuração, consolo e dente Gerber com Hd = 0 sem aviso | Concreto | `ConcreteElementToolsTests` (Mcp) cobre o assistente | assistente resolvido (lista em `NaoVerificado`); tela avisada à frente Concreto |
| Lajes, paredes, apoios sem fundação, nós e bases de aço sem ligação fora das verificações de barra | IA | `EndToEndHandTests.Verificacoes_dizem_o_que_ficou_de_fora_das_barras` | resolvido: `Fora` no `reacao_verificacoes` (#817) |
| Memorial sem os avisos do cálculo e sem dizer o que ficou sem verificar | Interface B | sem teste (aguarda o estado "não verificado" na tela e no memorial) | pendente |

Verificados sem omissão: seção sem verificação sai "não verificada" com nota; ligação genérica de momento sem verificação sai com problema, não "atende"; a base de pilar confere N, M e V; carga de pano sem barra gera nota.

## Pendências

- Madeira (NBR 7190:2022), flexocompressão: as fontes públicas encontradas usam a edição de 1997 ou não trazem o exemplo resolvido completo. Um livro pela edição de 2022 fecharia este item.
- As de pilar de canto: o valor do ábaco fica fora da cópia pública da nota de Bastos.
