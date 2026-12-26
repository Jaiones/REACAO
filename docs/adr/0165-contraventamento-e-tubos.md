# ADR 0165 — Contraventamento com cartela e ligações de tubos no gerador

- Estado: aceita
- Data: 2026-12-21
- Frente: Ligações (v0.8), itens 4 e 5 do catálogo de ligações clássicas (ADR 0164)

## Contexto

O João pediu que o gerador monte e dimensione sozinho as ligações clássicas de contraventamento e de tubos, com o usuário escolhendo só parafuso ou solda e articulada ou rígida. As referências são o SCI P358 (*Simple joints to Eurocode 3*, 2014), cap. 6.8 (emenda de tubo circular com chapa de topo) e cap. 8 (contraventamento e cartela), e o Tamboli (*Handbook of Structural Steel Connection Design and Details*, 3ª ed.), cap. 2. Nenhum texto desses livros entra no repositório; as verificações são as da NBR 8800:2024.

## Decisão

1. **Sem formato novo.** As ligações são montadas como `GenericConnection` por `BracingTemplates` (corte da diagonal, cartela, soldas, parafusos, chapa no rasgo do tubo, chapas de topo). A verificação lê as operações de volta (`BracingTemplates.Read` e `ReadSplice`): a cartela é a chapa soldada na barra de apoio, a chapa do tubo é a outra chapa soldada na diagonal.
2. **Tipos.**
   - Diagonal em cantoneira, U ou barra chata sobreposta à cartela: parafusada (uma linha de parafusos ao longo da diagonal) ou soldada (dois cordões).
   - Diagonal tubular (CHS ou RHS): soldada, com a cartela no rasgo do tubo (quatro cordões); parafusada, com uma chapa soldada no rasgo e parafusada na cartela.
   - Emenda de tubo circular: duas chapas de topo e parafusos em círculo (P358 6.8). Na escolha soldada também sai a parafusada, porque o formato não tem solda entre duas barras.
   - A escolha rígida não se aplica: contraventamento é articulado.
3. **Cartela.** Fica no plano que contém a diagonal e a barra de apoio, soldada nesta por um lado com filete duplo ao longo da face (P358 8.4: resultante no cordão). O apoio preferido é a viga I, depois o pilar I, depois qualquer barra que não seja diagonal. A largura é a maior entre a peça ligada + 40 mm e a largura de Whitmore.
4. **Verificações (`BracingDesign.Check`).** Diagonal à tração com C_t (5.2 e 5.2.5); parafusos ao corte, pressão de contato e espaçamentos (6.3); rasgamento da aba da cantoneira (6.5.6); cartela à tração na largura de Whitmore (6.5.3). Cartela à compressão: com sobreposição excêntrica, pelas linhas de plastificação do P358 8.5 (k_amp = 1,2, cartela apoiada numa borda; perfil sobreposto direto com β = 1 só na cartela); concêntrica (tubo com rasgo), como elemento comprimido (6.5.4) com K = 1,2 no comprimento livre (ver o adendo da cartela comprimida). Filetes (6.2.5) e cisalhamento da parede do tubo junto à solda (6.5.5). Emenda de tubo pelas verificações 2 a 5 do P358 6.8 com as resistências da NBR 8800 (chapa com γ_a1, parafusos por 6.3.3.1).
5. **Dimensionamento.** Com os esforços, a ligação sobe uma escada: parafusada, diâmetro (16 a 25 mm), número de parafusos (2 a 8), espessura da cartela (8 a 19 mm) e, no tubo, o comprimento do rasgo; soldada, cartela, comprimento dos cordões e perna. Fica o primeiro degrau que passa na tração e na compressão máximas das combinações últimas na ponta da diagonal.
6. **Ganchos.** `ConnectionGenerator.GeneratePreferred` acrescenta, depois das ligações de viga, as de `BracingTemplates.Generate` (diagonais marcadas como contraventamento ou tirante, ou inclinadas entre 25° e 65°, e emendas de tubo quando pedidas). `ConnectionChecks.Run` manda essas genéricas para `BracingDesign.Governing`.

## Consequências

- O rasgo do tubo não aparece na vista 3D (o formato não tem essa operação) e a chapa no rasgo atravessa o tubo no desenho.
- A cartela fica do lado de trás do elemento ligado sem olhar para que lado o catálogo vira a aba de fora; no tubo retangular, o lado h fica no plano da cartela.
- Não se verifica a barra de apoio sob a cartela nem o momento da excentricidade no apoio e no pilar (P358 8.4, figuras 8.8 e 8.9).
- Só uma linha de parafusos; a distância lateral do furo à borda da cartela não é conferida.
- A emenda de tubo retangular não existe ainda (o P358 6.8 trata só do circular).
- O teste da emenda confere o exemplo 5 do P358 (item 6.9); a flambagem da cartela e o resto ficam com contas fechadas, porque o Tamboli e o Pinheiro estão na pasta do João e não puderam ser lidos daqui.

## Adendo (21/12): placa de base de tubo

Pé de pilar tubular (CHS ou RHS) sozinho num apoio ganha placa de base articulada com quatro chumbadores (`BracingTemplates.TubeBase`), verificada pela área efetiva do SCI P358 cap. 7 (verificações 1 a 4) com a pressão de contato do concreto da NBR 8800 6.6.5 e γ_a1 na espessura (`TubeBaseDesign`). O teste confere os exemplos 3 (RHS) e 4 (CHS) do P358.

Desde 24/12, a base também sai com diagonais ou escora no mesmo apoio: ela é a do pilar e leva a soma das forças de todas as barras do nó. No arrancamento, a espessura da placa vem da maior de duas linhas de flexão, a reta do caso T1 da NBR 8800 6.7.2.2 e a tangente ao tubo em frente a cada chumbador, com a carga espraiada a 45°. O filete leva a tração junto com a cortante, e o chumbador, a interação de 6.3.3.4.

## Adendo (21/12): chapas sanduíche

No tubo parafusado, a escada tenta, para o mesmo número de parafusos, duas chapas soldadas no rasgo, uma de cada lado da cartela, antes de aumentar a furação. Os parafusos passam a corte duplo, cada chapa leva metade da força, o rasgo corta o tubo em quatro pontos, e a compressão da cartela, agora centrada, segue a regra do tubo soldado (Whitmore, K = 1,2 desde o adendo da cartela comprimida). A leitura reconhece o sanduíche por duas chapas soldadas no tubo e presas pelos mesmos parafusos.

## Adendo (21/12): várias diagonais numa cartela

Com o formato 31 (`GenericConnection.OtherMembers`), as diagonais que chegam ao mesmo apoio, no mesmo plano e do mesmo lado dele dividem uma cartela. A primeira é a barra apoiada; as outras vão nas barras adicionais. A cartela é o contorno convexo das cartelas de cada diagonal, com a maior espessura e a maior perna de solda, e a solda no apoio cobre a borda toda. Cada diagonal é verificada como se chegasse sozinha, e a solda comum leva a soma das maiores forças de cada diagonal, mesmo que venham de combinações diferentes, o que fica a favor da segurança. Diagonais de lados opostos do apoio continuam com cartelas separadas.

No cruzamento em X (só quatro diagonais no nó, em duas retas), as quatro metades vão numa chapa central sem solda em barra. A primeira diagonal fica como barra de apoio da ligação, a segunda como apoiada e as outras nas barras adicionais. Cada diagonal para fora da faixa ocupada pela outra reta, do eixo à ponta da aba.

## Adendo (21/12): terças na chapa de apoio

Terça com papel de terça e perfil formado a frio (U, U enrijecido, Z, Z enrijecido) que chega a uma barra I quase perpendicular ganha uma chapa de apoio vertical, no plano da alma da terça, soldada na mesa de cima. Duas terças em linha dividem a chapa (a segunda nas barras adicionais). Parafusos comuns (A307) e alma da terça seguem a NBR 14762 10.3 até 4,75 mm, e a NBR 8800 acima disso. A chapa é verificada à flexão fora do plano pela cortante lateral na altura dos parafusos, e a solda leva esse momento como binário entre os dois filetes. A terça continua no eixo do nó, como no modelo de barras, e a chapa e os parafusos ficam acima da mesa.

## Adendo (21/12): emenda de tubo retangular

Duas barras de tubo retangular iguais e em linha num nó sem apoio, com emendas pedidas, ganham chapas de topo com duas linhas de parafusos por fora das faces de altura h (SCI P358 item 6.7). A chapa com os parafusos é conferida pelo T-stub com efeito de alavanca do P358, com f_y/γ_a1; parafusos, tubo e solda seguem a NBR 8800. Como no P358, a solda conta só as duas faces junto aos parafusos, mas vai em todo o contorno.

## Adendo (22/12): diagonal em perfil I

Perfil I só entra como diagonal quando a barra está marcada como contraventamento ou tirante, para não confundir vigas e pilares inclinados. A alma fica no plano da cartela e para antes dela; duas chapas de emenda, uma de cada lado, prendem a cartela e a alma com uma linha de parafusos em corte duplo em cada uma. O C_t da tração usa o centroide de meio perfil até o plano da alma (5.2.5-c).

## Adendo (22/12): montante de guarda-corpo

Tubo vertical que nasce num nó de viga I deitada (inteira ou contínua, sem outra barra) ganha uma placa quadrada soldada na ponta e quatro parafusos na mesa de cima. O momento na base vai para os parafusos como binário entre as duas linhas, a placa é conferida à flexão na face do montante e a solda em volta do tubo como linha (perímetro e módulo da linha). Os nomes de modelo pronto (formato 32) seguem o nome do método: RailPost.

## Adendo (22/12): tabela para as ligações padrão do Revit

Para a integração nativa (ADR 0180), `RevitConnections.Map` leva cada ligação ao nome da ligação padrão do Revit, com as barras do Reação na ordem dele (apoio primeiro), o nó, e as medidas em chaves neutras (plate.*, bolt.*, weld.*, anchor.*, em m). A tradução para os parâmetros do Revit fica no add-in. O que não tem correspondente sai com o motivo. A chave é o nome da ligação clássica ou o `Template`; o tipo é refinado pela ligação (número de diagonais, pé do pilar, apoio vertical, solda, face). Os nomes seguem a lista do Revit 2024 e serão conferidos no Revit 2026.

## Adendo (22/12): revisão da geração nos exemplos

Gerar as ligações do galpão com mezanino e revisá-las peça por peça levou a quatro correções:
- A cartela de diagonal fora do plano da alma de um perfil I agora é soldada na face da alma. Isso vale para o contravento de cobertura na viga e para o de parede na alma do pilar. Antes ela parava na ponta das mesas, solta.
- O apoio da cartela agora é a barra cujo plano com a diagonal contém outra barra do nó, ou seja, o painel do contraventamento. Antes, a diagonal de parede no beiral ia para a viga.
- O pé de pilar com diagonal de parede agora ganha a placa de base.
- Quando a cortante na base passa do atrito (NBR 8800, 6.7.2.3), a mesma placa recebe um dente de cisalhamento verificado por 6.7.2.4. Antes, a placa subia até o fim da escada e a base ainda não passava.

A área líquida da diagonal tubular usa o rasgo e o C_t de 5.2.5-d. Para isso, `NetSectionData` ganhou o sinalizador `Tube`.

## Adendo (22/12): beiral e cumeeira montáveis, verificação de interferência

Gerar o galpão de 30 × 72 m e conferir as chapas de ligações vizinhas levou a três mudanças:
- Quando o apoio da cartela termina no nó encostado em outra barra I de pórtico (viga no pilar do beiral, tesoura contra tesoura na cumeeira), a cartela só encosta no apoio depois da face dessa barra e da maior chapa de extremidade da escada (31,5 mm), mais a folga. A diagonal começa depois desse ponto e a solda no apoio tem pelo menos 100 mm. Medidas em `GussetPlane.Back`, `BracingTemplates.EndPlateAllowance`.
- A chapa de apoio da terça de beiral, que entrava na chapa de topo do pilar, sobe até a face de cima dela (`PurlinTemplates.Clear`, chamada pelo gerador depois das ligações de viga). Os parafusos ficam onde estavam; a verificação segue com o braço da altura cheia, a favor da segurança.
- `ConnectionInterference.Find` confere, nó a nó, cada par de chapas de ligações diferentes pelo teorema do eixo separador (normais das faces e produtos das arestas, cada corpo convexo separado). Encosto abaixo de 1 mm não conta. `ConnectionChecks.Run` acrescenta o passo "Interferência", que reprova as duas ligações e diz qual peça cruza qual.

No galpão de 30 × 72 m (259 ligações) e no galpão com mezanino (56), a geração sai sem interferência e todas as verificações passam.

## Adendo (22/12): escora de beiral em tubo e terça de U laminado

- Um tubo deitado que não é pilar nem terça, num nó onde chega diagonal de contraventamento, é tratado como escora. Ele vai para a cartela como as diagonais, só com esforço normal. É o caso da escora de beiral.
- Quando a diagonal ou a escora fica quase perpendicular a um apoio que termina na face de outra barra, esse apoio é recusado, porque a cartela cairia dentro da outra barra. A escora de beiral, por exemplo, não vai para a viga que encosta no pilar.
- O pilar é a barra que fica no nó. Por isso a viga que encosta na mesa dele não recua a cartela que vai no pilar.
- O U laminado (NBR 15980) entra como terça na chapa de apoio. A alma e as abas são tratadas como retângulos, sem os raios. A alma é verificada pela NBR 8800 qualquer que seja a espessura (`PurlinSection.HotRolled`).
- No exemplo do galpão com mezanino, as terças U 152 passam a ter papel de terça, com o critério "Aço, terça". Antes eram vigas.

## Adendo (22/12): treliça em cantoneira dupla e base que cresce em planta

Gerar e revisar um galpão treliçado, um prédio de aço com X e chevron e uma cobertura em tubos levou a estas mudanças:
- **Cantoneira dupla.** A 2L costas com costas (perfil composto `DoubleTee`) passa a ser uma forma própria, `BraceShape.DoubleAngle`. A cartela fica entre as duas cantoneiras e a ligação é centrada. Os parafusos trabalham em corte duplo. A pressão de contato e o rasgamento são verificados em cada cantoneira, com metade da força. A cartela comprimida é tratada como elemento centrado (K = 1,2 desde o adendo da cartela comprimida). As outras disposições compostas ficam sem cartela; antes eram lidas como uma cantoneira só.
- **Banzo em 2L.** A cartela da treliça, no plano das abas verticais, entra entre as cantoneiras até o eixo do banzo. Fora desse plano, como no contravento da cobertura, ela fica na face do banzo.
- **Banzo que chega ao pilar.** O banzo de cantoneira que termina no nó, sem continuar do outro lado, vai para a cartela como uma diagonal.
- **Terça sobre banzo de cantoneira.** A terça também apoia em banzo de cantoneira. A chapa de apoio vai na face de cima, pelo retângulo envolvente da seção.
- **Base de pilar.** A escada da base passa a aumentar a placa em planta (a_1 até +100 mm) depois de esgotar chumbadores e espessuras. É o que resolve o contato no concreto (NBR 8800, 6.7.1.5-d). O aproveitamento da base agora inclui σ_c/σ_c,Rd; antes, uma base reprovada pelo contato aparecia com 0,69.

O galpão treliçado (180 ligações) sai sem interferência e com todas as verificações passando. No prédio, sobram dois casos do topo de pilar da cobertura, passados à frente de Ligações: as chapas de topo duplicadas das duas vigas e a viga perpendicular sem ligação. A cobertura em tubos ainda não tem nó soldado de tubo em tubo (próximo item).

## Adendo (22/12): nó soldado de treliça em tubo circular

- **Nó de tubo em tubo.** Onde um banzo de tubo circular (CHS) continua e chegam diagonais de tubo circular de diâmetro até o do banzo, o gerador solda cada diagonal direto no banzo, sem chapa (`BracingTemplates.TubeJoint`). Duas diagonais do mesmo lado formam um nó K/N com afastamento; as demais saem como nós T/Y.
- **Verificação.** `TubeJointDesign` segue a EN 1993-1-8:2005, 7.4: tabela 7.1 para o domínio de validade e tabela 7.2 para a plastificação da face do banzo e a punção. É a mesma família de equações da NBR 16239, com γ_a1 = 1,10. O k_p usa a maior compressão do banzo, sem descontar as componentes das diagonais, o que fica a favor da segurança. O filete em volta da diagonal é verificado com comprimento π·d. Diagonais sobrepostas (g < t₁ + t₂) reprovam pelo domínio, com o motivo.
- **Banzo de tubo no pilar.** O banzo CHS que termina no nó vai para a cartela como uma diagonal, quando a barra tem diagonal de tubo circular em algum dos seus nós.
- **Terça sobre tubo.** A terça também apoia em banzo tubular, com a chapa de apoio na face de cima.

Resultado na cobertura em tubos (3 tesouras Warren de 15 m, 66 ligações): tudo ligado e zero interferência. O que reprova tem motivo: com banzo Ø 114,3 × 4,75, a face do banzo plastifica (até 1,65); com 6,35 a face passa e sobra a solda de duas diagonais Ø 60,3 × 3,0, que já estão acima da própria resistência ao escoamento.

## Adendo (22/12): canto de tesoura, terça de tubo e nó KT

- **Montante de ponta sobre pilar mais baixo.** O montante tubular que segue em linha com o pilar tubular, com outra seção, assenta numa chapa de topo do pilar (`TubeCap`). A chapa é rente ao maior tubo, para a cartela do banzo passar ao lado dela. A compressão passa por contato. A tração e a cortante vão pelos filetes, e a tração também rasga a chapa em volta do montante (NBR 8800, 6.5.5).
- **Canto da tesoura.** Onde o banzo de tubo circular termina sem pilar, as outras barras são soldadas nele como nó T/Y ou K. O banzo é prolongado meia largura do pé da diagonal mais o raio dele, e leva uma tampa de 6 mm.
- **Terça de tubo retangular sobre banzo circular.** A terça é soldada direto (`TubePurlin`). A reação entra na parede do banzo como chapa longitudinal, pela EN 1993-1-8, tabela 7.5, com η = largura da terça/d₀.
- **Nó KT.** Três diagonais do mesmo lado formam um nó só, pela EN 1993-1-8, tabela 7.3. O d₁/d₀ do nó K é trocado pela média das três e o afastamento é o maior. As componentes normais de mesmo sinal somam, com as envoltórias de tração e de compressão de cada diagonal. Os afastamentos vêm da posição dos pés ao longo do banzo.

## Adendo (22/12): nós de treliça em tubo quadrado e retangular

- **Quando sai nó soldado.** O nó de tubo em tubo agora vale para todo nó em que as barras, fora as terças, são tubos, com banzo contínuo que não é pilar. Em banzo circular só entram diagonais circulares (EN 1993-1-8, 7.4). Em banzo retangular entram diagonais retangulares ou circulares (7.5). A diagonal não pode ser mais larga que o banzo. O pilar contínuo nunca faz papel de banzo: a barra que chega nele vai para a cartela.
- **Verificação** (`RhsJointDesign`), pela EN 1993-1-8:2005, 7.5, com γ_a1 = 1,10:
  - Tabela 7.8: domínio de validade, incluindo o afastamento entre 0,5·(1 − β)·b₀ e 1,5·(1 − β)·b₀.
  - Tabela 7.10, nó K/N com afastamento: plastificação da face com k_n, cisalhamento do banzo no afastamento, ruptura da diagonal com b_eff e punção.
  - Tabela 7.11, nó T/Y com β ≤ 0,85: plastificação da face.
  - Diagonal circular: b = h = d, e as resistências são multiplicadas por π/4, menos o cisalhamento do banzo.
  - Nó KT em banzo retangular: sai reprovado com o motivo, porque ainda não é verificado.
- **Solda.** O filete em volta do pé da diagonal retangular tem 2·h/sen θ + 2·b.

## Adendo (22/12): linhas de corrente, pilarete de oitão e cumeeira com terças

Conferido num galpão completo do gerador (20 × 24 m, 2 correntes por módulo, longarinas em 3 trechos e oitões com pilaretes).

- **Linha de corrente** (`PurlinTemplates.SagRod`, `SagRodDesign`). Barra redonda de catálogo que chega a uma terça ou longarina, quase perpendicular a ela. A ligação é um furo na alma (d + 1,5 mm) com porca e arruela de cada lado. A terça contínua no nó vai nas barras adicionais. A verificação confere:
  - cada barra à tração na rosca (NBR 8800:2024, 6.3.3.1, com o limite A_b·f_y/γ_a1);
  - a alma ao rasgamento sob a arruela de 2·d, pela maior tração (NBR 14762:2010, 10.5.3.2, por analogia com o parafuso com arruela, γ = 2,00).
- **Topo do pilarete de oitão.** Pilar I que acaba embaixo de duas vigas do pórtico, seja na viga contínua ou na cumeeira. Leva a chapa de cisalhamento clássica: soldada na mesa de baixo da viga, parafusada na alma do pilarete e verificada pelo cortante na alma (o vento no oitão). O pilarete não recebe carga vertical da viga: na prática os furos são oblongos.
- **Cumeeira com terças ou diagonais no nó.** A junta das vigas (mísula na cumeeira ou junta no bissetor) passa a sair também quando há terças, diagonais, correntes ou pilarete no nó. Só uma ligação entre duas vigas ocupa o nó.
- **Chapa de apoio da terça sobre outra chapa.** Quando a chapa de apoio cruza o topo do pilar do joelho ou a chapa de extremidade da cumeeira e não sobra distância à borda abaixo dos parafusos, a chapa e os parafusos sobem juntos. Antes a ligação ficava como estava e acusava interferência.
- **Terça de tubo retangular sobre viga I.** A terça de tubo retangular que se apoia na mesa de uma viga I é soldada direto nela (`TubePurlin`), com dois filetes ao longo da largura da mesa. Antes, ligação desse tipo só existia sobre banzo de tubo circular, e as terças de tubo do exemplo do mezanino ficavam sem ligação.
- **Exemplo do galpão 20 × 18.** Os perfis U 152 passam a ter o papel de terça. Antes eram tratados como viga e ficavam sem ligação.
- **Cartela com várias diagonais.** Antes de montar a envoltória, os cantos são arredondados a 1 nm. Cantos na mesma face vindos de diagonais diferentes diferiam no último dígito, e a cadeia monótona perdia o canto de baixo. No beiral do mezanino, isso deixava 4 mm de solda da cartela no pilar; agora são 156 mm.

## Adendo (22/12): treliças Howe, Pratt e Warren ligadas por completo

Conferido nas treliças do gerador (16 m, 8 painéis, 2 m no meio, alturas de 0 e 1 m no apoio), em 2L 63,5 × 6,35 com diagonais L 50,8 × 4,76, tubo Ø 114,3 com Ø 60,3 e tubo 100 × 100 com 50 × 50, apoiadas no topo de pilares W 250 de 6 m. Todas as barras saem ligadas, sem colisão, e a treliça de cantoneiras passa em todas as verificações.

- **Barra de treliça na cartela.** Barra rotulada (comportamento de treliça) que termina no nó vai para a cartela como diagonal, seja qual for a inclinação; antes, o montante vertical e a diagonal rasa ficavam de fora. A cartela aceita diagonal a partir de 10° do apoio (antes 15°).
- **Banzo com dobra.** O banzo segue contínuo no nó com até 20° de dobra (banzo curvo ou poligonal das treliças com alturas diferentes). Acima disso, as duas pontas vão para a cartela.
- **Chapa de nó.** Nó sem barra de apoio, com duas ou mais barras no mesmo plano (canto da treliça: ponta do banzo, montante e diagonal), sai como o cruzamento (`Crossing`): cada barra na chapa central, parada antes da faixa da barra mais perpendicular a ela.
- **Apoio no pilar.** O montante de ponta em linha com o pilar (tubo, cantoneira ou 2L sobre pilar tubular ou I) assenta na chapa de topo (`TubeCap`, agora também com pilar I e montante de cantoneira: filete em volta do perfil I e das abas). O banzo e a diagonal do nó vão para a cartela na face do pilar.
- **Afastamento pelo nó excêntrico.** Diagonais de tubo que se sobrepõem com os eixos no eixo do banzo são afastadas até o afastamento mínimo (t₁ + t₂ no circular; também 0,5·(1 − β)·b₀ no retangular). Os eixos passam a cruzar a uma distância e do eixo do banzo, arredondada ao milímetro, e o domínio de validade confere −0,55·d₀ ≤ e ≤ 0,25·d₀ (EN 1993-1-8, 5.1.5(5)). Antes o nó reprovava com 99.
- **Nó KT em tubo retangular.** Pela EN 1993-1-8, tabela 7.13: a resistência do nó K com (b₁ + b₂ + b₃ + h₁ + h₂ + h₃)/(6·b₀), as componentes normais de mesmo sinal somadas contra cada diagonal, e o maior afastamento. Antes reprovava sem verificação.
- **Emenda dos banzos** (`BracingTemplates.ChordSplices`, com a opção de emendas). A linha de banzo de tubo, cantoneira ou 2L que passa de 12 m é dividida em ⌈L/12⌉ peças iguais, com a emenda no nó mais perto de cada divisão. Em cantoneira, as duas pontas vão para a chapa de nó. Em tubo, a outra ponta é soldada de topo no banzo, com penetração total, e verificada pela seção bruta (NBR 8800, 6.2.5.1, tabela 8).
- **O que ainda reprova.** Na treliça de tubo, diagonal com menos de 30° do banzo (perto do apoio da treliça baixa) e afastamento que pediria e acima de 0,25·h₀ (diagonais 50 × 50 em banzo 100 × 100, que pedem 25 mm de afastamento). As duas reprovam com o motivo escrito.

## Adendo (22/12): torre treliçada de cantoneiras

Conferido numa torre quadrada de 2 m × 12 m (6 painéis), pernas L 101,6 × 7,94 com o vértice no canto e as abas para dentro, horizontais e diagonais L 50,8 × 4,76, contraventamento em X e em K, vento nos nós.

- **Chapa de nó na perna.** A perna de cantoneira simples (papel de pilar) não é mais diagonal, e a chapa não é mais soldada na ponta da aba. Em cada face de cada nó, a chapa encosta na face interna da aba que está no plano dela e é aparafusada nessa aba por uma linha de parafusos ao longo da perna (`BracingTemplates.LegLap`, operação "Parafusos da chapa na perna"). No topo e no pé, onde a perna termina, a linha entra na perna. A chapa começa depois da espessura da outra aba e da chapa da outra face, com 2 mm de folga, e por isso as duas chapas do nó não se tocam.
- **Parafusos na perna.** São dimensionados pela maior resultante, no plano da chapa, das forças das barras da face, com cada barra tracionada ou comprimida (`BracingDesign.Resultant`). Usam diâmetro de 16 a 25 mm que caiba na metade da faixa livre da aba, de 2 a 8 parafusos, passo 3d e borda 2d. São verificados ao corte simples, no espaçamento e na pressão de contato na chapa e na aba da perna (NBR 8800, 6.3.3.2 e 6.3.3.3).
- **Excentricidade nas barras.** Com a ligação gravada, o nó com barras em mais de um plano marca a diagonal como de treliça espacial (`NetSectionData.SpaceTruss`). A cantoneira comprimida usa então o comprimento equivalente de 5.3.5.4.3, que é como a NBR 8800 leva em conta a excentricidade da ligação por uma aba. A perna (cantoneira com papel de pilar) recebe a força pelas duas abas e é verificada à flambagem por flexão e flexo-torção nos eixos principais (5.3.2 e 5.3.5.3), com o comprimento entre nós. A perna tracionada desconta um furo de cada face na área líquida.

## Adendo (22/12): cartela comprimida com K = 1,2

A cartela comprimida centrada (tubo soldado, sanduíche, cantoneira dupla e diagonal I emendada) era verificada na largura de Whitmore com K = 0,65, o valor de Thornton para cartela presa nas duas bordas. A cartela daqui é soldada numa borda só, e a ponta desloca de lado junto com a diagonal. A ponte com o OpenSees (cascas J2, grandes deslocamentos, desvio inicial livre/200) deu colapsos de 7% a 56% abaixo do que o K = 0,65 permitia. Passa a valer K = 1,2 (`BracingDesign.WhitmoreK`), o mesmo k_amp do P358 8.5 usado na sobreposição excêntrica, que fica de 6% abaixo a 7% acima do OpenSees nas quatro cartelas conferidas (ASTM A36). Com o apoio inclinado o erro do 0,65 era menor (até 15%), mas o K = 1,2 vale para todas.

## Adendo (22/12): X de barra redonda na cobertura

A barra redonda que chega inclinada ao nó de uma viga I (tesoura), sem seguir a direção dela, atravessa a alma dessa viga por um furo (d + 1,5 mm) e fecha com arruela (biselada do lado inclinado) e porca. Usa o mesmo modelo pronto da linha de corrente (`PurlinTemplates.SagRod`), agora com a viga como barra atravessada. A verificação também é a da corrente: tração na rosca (NBR 8800, 6.3.3.1) e alma sob a arruela, com a tração inteira contra a alma, a favor da segurança. A corrente, paralela à tesoura, continua na terça. O esticador fica no meio da barra, fora do nó, e não é gerado. No X de parede, sem viga no nó, a barra atravessa a alma do pilar; ela precisa chegar com componente na normal da alma, senão passaria rente a ela.

## Adendo (22/12): mão-francesa da terça na tesoura

Onde a terça apoia numa tesoura I que segue pelo nó (fora do joelho e da cumeeira, onde a mísula já está na mesa inferior) e a tesoura tem momento negativo no nó (mesa inferior comprimida, perto do joelho ou na sucção do vento), o gerador põe uma mão-francesa em cada terça do nó (`PurlinTemplates.FlyBrace`). A mão-francesa é uma cantoneira a 45° no plano da alma da terça, aparafusada nela e, embaixo, numa chapa soldada na alma e na mesa inferior da tesoura.

- **Verificação** (`FlyBraceDesign`). A contenção nodal segue a AISC 360-22, Apêndice 6, 6.3.2a, porque a NBR 8800 não dá a força e a rigidez do travamento. A força é P_br = 0,02·M_r/h_o, levada ao longo da cantoneira. A rigidez exigida, β_br = 10·M_r/(0,75·L_br·h_o), é comparada com a rigidez axial da cantoneira projetada. A cantoneira comprimida é verificada pela NBR 8800 5.3.5.4.2, o parafuso ao corte e a pressão de contato na cantoneira, na alma da terça e na chapa. A cantoneira vai de L 38 a L 76, a menor que passa.
- **Flambagem lateral.** As ligações passam a informar ao dimensionamento das barras onde a mesa inferior está travada (`IFlangeBraces`, implementado por `ConnectionNetSections`). Na tesoura definida como peça, cada nó de dentro com mão-francesa vira um travamento da mesa inferior. Isso encurta o L_b dos trechos com momento negativo e aparece na nota MAO_FRANCESA.

## Adendo (22/12): guarda-corpo de escada

O montante tubular (`BracingTemplates.RailPost`) passa a sair também no banzo inclinado da escada, até 60°. A placa ou o corte do montante seguem o plano da mesa: a peça gira até a direção do banzo em planta e inclina com ele (`PartPlacement.Tilt`, formato 31). A placa de quatro parafusos só sai quando cabe na largura da mesa. Senão, o montante é cortado pelo plano da mesa (plano de referência do formato 32, que agora também corta a barra como uma chapa sem espessura) e soldado direto nela; só a solda é verificada, como linha (NBR 8800:2024, 6.2.5). Montante mais largo que a mesa (banzo de perfil U) fica sem modelo pronto.

Barra inclinada com papel de viga (banzo de escada) deixou de ser tomada como diagonal pela inclinação: antes, um banzo U recebia cartela ou cruzamento junto com o montante.

O pé do banzo de escada no apoio (`BracingTemplates.StairBase`, `StairBaseDesign`) é uma placa horizontal sob o nó, com a face de cima na cota do nó. O banzo, I ou U em pé subindo de 25° a 60°, é cortado por ela e soldado em volta, e há quatro chumbadores nos cantos. A placa é a do banzo girada até deitar (formato 31). No banzo U, o montante do guarda-corpo não vai para a cartela como diagonal, porque ele leva momento.

O montante no banzo U (`BracingTemplates.RailPostSide`, `RailingDesign.SideLadder`) fica de lado, na alma: placa quadrada no plano da alma, encostada nas costas do U, com o montante soldado em volta e quatro parafusos na alma, entre as mesas. A verificação é a do montante na mesa (cortante e momento do guarda-corpo no grupo de quatro parafusos, braço entre linhas) com a pressão de contato na alma do banzo. Sai quando o montante não cabe na mesa e o lado da placa, com bordas, cabe no trecho reto da alma.

Varredura dos geradores (11 galpões e o prédio de aço, com vãos, inclinações e perfis variados): a mão-francesa deixou de sair no nó onde chega diagonal de perfil (colidia com a cartela, até 8 mm); o rasgamento na alma da terça passou a usar d/2 até a mesa (a borda da cantoneira reprovava o galpão de 30 m); a diagonal tubular vertical deixou de ser tomada como montante; e sem combinação última com resultado as ligações saem com o problema, em vez de "atende" com esforço zero.

Esforço que a ligação não lê: a cartela, o cruzamento, a diagonal direto na mesa e as emendas de tubo são verificados só pela força normal. Quando a diagonal chega sem rótula, ou trabalha à flexão, o momento, a cortante ou a torção da ponta passavam calados. Agora entram num passo "Esforços não verificados" que reprova (`BracingDesign.AxialOnly`). Os limites são altos o bastante para o peso próprio de diagonal e o cortante de banzo de treliça entre nós não reprovarem: cortante até 0,2·N_ref muda a resultante nos parafusos em menos de 2%. Conferido sem acusação falsa nas treliças Howe, Pratt e Warren, na torre, no prédio de aço e nos galpões com diagonais de cantoneira e tubo. Diagonal sem nenhum esforço na análise sai com o problema "sem esforços nas diagonais".

Varredura do prédio de aço, das torres e das treliças (20 modelos: prédios de 2 a 8 pavimentos com X, V e Λ de perfil I, cantoneira e tubo; torres em X e K de cantoneira e tubo; treliças Pratt, Howe e Warren de 12 a 30 m em 2L e tubo): nenhuma colisão nem barra sem ligação. A cartela no pé do pilar era dimensionada inteira e cortada depois no nível do nó, e a solda no pilar, só com o trecho de cima, reprovava no prédio pesado; agora a geração confere a ligação já cortada e aumenta a perna e a espessura até a solda passar (`BracingTemplates.WeldAtBase`). Os nós soldados de tubo das treliças de 18 e 30 m reprovam por capacidade e domínio de validade, como já descrito nas limitações (o gerador não troca para cartela).

Saída para o nó soldado de tubo que reprova: a verificação acrescenta o passo "Saída proposta" com a cartela soldada no banzo (`BracingTemplates.GussetInstead`, diagonais pela escada) e o banzo de parede mais grossa do mesmo catálogo (mesmo diâmetro ou mesmas faces), as duas verificadas, a recomendada primeiro, e diz o porquê; nada muda no modelo. Quando nenhuma passa, o passo diz o que reprova em cada tentativa. O aproveitamento do nó vem de um cálculo só, `BracingDesign.TubeJointTrail`, exposto em `TubeJoints.Check` para a troca pelo mais leve (frente Catálogo). A cartela soldada num tubo (banzo ou pilar) passou a conferir a parede dele (EN 1993-1-8, tabela 7.5 com M_ip,Rd = h₁·N_Rd; tabela 7.12): antes passava sem essa verificação.

Cartela na face de tubo cuja parede reprova: o gerador alonga a cartela ao longo do tubo, de 25 em 25 mm, até a parede passar (`BracingTemplates.LongerOnTube`, `Gusset(..., minFace)`), no máximo 4 vezes a face e metade da barra; no apoio que termina no nó ela só cresce para o lado da barra. Se nem a mais longa passa, a verificação acrescenta "Saída proposta" (`TubeJoints.WallProposal`): chapa de reforço na face do tubo retangular, pela tabela 7.12 com t_p, b_p = b₀ − 2·t₀ e f_yp no lugar de t₀, b₀ e f_y0 e com as regras de tamanho da tabela 7.14 (t_p ≥ 2·t₁, l_p ≥ h₁ + √(b_p·(b_p − t₁))), e tubo de parede mais grossa do mesmo catálogo, as duas verificadas, sem mudar o modelo. Chapa passante não é proposta porque a EN 1993-1-8:2005 não tem regra para ela; tubo circular não tem reforço pelo mesmo motivo. A citação da chapa longitudinal em tubo retangular foi corrigida de tabela 7.13 para 7.12.


## Adendo (25/12): terça em cantoneira ou chapa dobrada parafusada na tesoura

A chapa de apoio da terça (`PurlinTemplates.Cleat`) ganha o apoio parafusado (`PurlinLayout.Seat`): cantoneira ou chapa dobrada em L, com a aba em pé recebendo a alma da terça como antes e a aba deitada presa à mesa da tesoura por dois parafusos numa linha ao longo da terça, no meio da aba livre. Correspondem a "Single purlin angle" e "Single purlin folded plate" do Revit (com duas terças, "Double purlin splice angle/folded plate connection", leitura dos nomes a conferir no Revit 2026).

- **Verificação** (`PurlinDesign.Check`). O lado da terça e a aba em pé seguem como na chapa soldada. Na mesa, o momento V_lat·h vira tração na aba em pé com braço g até os parafusos (a favor da segurança, a menor distância), somada à cortante da alma como arrancamento. A aba deitada vai pelo T equivalente da cantoneira de mesa da EN 1993-1-8:2005, 6.2.6.6 (ℓ_eff = 0,5·b_a, modos da Tabela 6.2, método 1, m = g − 0,8·r com r = t), porque a NBR 8800 não traz o efeito de alavanca. Os parafusos da mesa vão pela NBR 8800 (corte, tração, interação e pressão de contato na aba). Teste em conta fechada em `PurlinDesignTests`.
- **Leitura.** Sem solda no apoio, a leitura acha a aba deitada pelos parafusos na barra de apoio e a aba em pé pelo contato soldado entre as duas; a chapa dobrada se distingue da cantoneira pelo nome da aba.
- **Fora daqui.** Tê, transpasse direto parafusado, cumeeira de terça (hip), chapa vertical e cantoneira personalizada esperam captura do Revit 2026, porque a ajuda da Autodesk só traz os nomes.

## Adendo (25/12): paredes laterais sob a chapa de reforço

A conferência da ponte OpenSees (cascas J2, grandes deslocamentos) mostrou que a face reforçada pela tabela 7.12 da EN 1993-1-8 vale até uns 12,5 mm de chapa: daí para cima a resistência cresce com t_p², mas quem cede são as paredes laterais do pilar (25 mm: 23% contra a segurança). A parede sob a cartela com reforço (`BracingDesign.ChordWall`, chapa com `plateLength`) passa a tomar o menor entre a face reforçada e as paredes laterais, pela linha de β = 1 da tabela 7.11 (N = f_b·t₀·(2·ℓ_p + 10·t₀)/γ_a1) e da 7.14 (M_ip = 0,5·f_b·t₀·(ℓ_p + 5·t₀)²/γ_a1), com o comprimento da chapa de reforço no lugar de h₁. f_b = χ·f_y0 com a esbeltez da tabela 7.11 e a curva c, também na tração, a favor da segurança. A proposta de reforço (`TubeJoints.WallProposal`) já usa essa verificação. Teste em conta fechada em `TubeTrussTests`.

## Adendo (25/12): varredura dos galpões de naves e da árvore de Natal

Na varredura do galpão de 3 naves com treliça, três ajustes no gerador. Com o pilar seguindo pelo nó, o banzo em linha dos dois lados deixa de ser tomado como contínuo: cada lado termina na face do pilar e vai para a cartela dele (eram 14 nós sem ligação). A cartela de contravento na viga que encosta no pilar contínuo recua da face dele e da chapa de extremidade, mesmo com outra viga alinhada do outro lado (36 colisões de 8 mm com a chapa de extremidade). Na cumeeira com o banzo emendado e contravento de cobertura, a chapa de nó leva só as barras do plano da treliça, e o contravento vai em cartela no banzo (eram 12 nós sem nenhuma ligação). Ficaram 10 encontros de 5 mm entre duas cartelas no mesmo banzo em planos diferentes, no topo do pilar.

No galpão 10 × 20 (treliça de banzo U formado a frio), as pontas sem ligação caíram de 113 para 20. A terça pode apoiar no banzo U, com a chapa de apoio engastada e soldada só na largura do apoio ao longo da terça. A mão-francesa de cantoneira modelada entre terça e tesoura vai parafusada direto na alma da terça quando no nó só há terças. A barra redonda da cobertura atravessa a aba vertical do banzo U deitado e, sem tesoura no nó, a alma da terça mesmo inclinada no plano da cobertura. Falta o banzo U deitado no pilar W com a escora do beiral.

## Adendo (25/12): face do banzo no nó K retangular

A ponte OpenSees mostrou que, dentro do domínio da tabela 7.8 da EN 1993-1-8, com β < 0,6 e b₀/t₀ > 15, a plastificação da face da tabela 7.10 passa da carga com 3% de b₀ de afundamento (até 1/0,76). Os ensaios de Fleischer (KIT, 2014) confirmam o sentido, mas estão fora do domínio. Decisão do João (25/12, cartão): nessa faixa a resistência da face é o menor entre a tabela 7.10 e (N_7.10 + 2·N_7.11)/3, com a do nó T/Y da tabela 7.11. A média simples, escolhida primeiro, ainda deixava casos de canto com colapso a 0,88 da resistência; com 1/3 e 2/3 todos os casos conferidos ficam em 0,97 ou mais (segundo cartão do João, 25/12). Essa calibração é do Reação, não da norma, e a trilha diz isso no passo `RhsJointDesign.WarningId`. Na tela a ligação sai "atende, com aviso". A troca pelo mais leve e as saídas propostas (banzo mais espesso, cartela) usam a mesma conta.
