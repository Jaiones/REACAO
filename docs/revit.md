# Add-in do Revit

Leva pilares, vigas, contraventamentos, níveis, eixos e apoios do Revit 2026 para o Reação e traz as barras de volta. As
decisões estão na [ADR 0180](adr/0180-integracao-com-o-revit.md) e o que falta, em [limitações](limitacoes.md).

## Instalar

1. Compile com `dotnet build src/Reacao.Revit -c Release` (ou use o zip pronto).
2. Em `%AppData%\Autodesk\Revit\Addins\2026`, ponha o `Reacao.addin` e, numa pasta `Reacao` ao lado dele, a
   `Reacao.Revit.dll`. No zip baixado da internet, antes de extrair, marque Desbloquear nas propriedades do arquivo.
3. Abra o Revit. Ele pergunta se carrega o add-in, que não é assinado. O painel Reação fica na aba Suplementos.

## Dentro de outro add-in

Quem já tem um add-in do Revit 2026, como o SardoAddin, não precisa do `Reacao.addin`:

1. Referencie `src/Reacao.Revit/Reacao.Revit.csproj` (ou a `Reacao.Revit.dll`) no projeto dele, em .NET 8, e entregue a
   DLL na mesma pasta.
2. No `OnStartup`, chame `Reacao.Revit.ReacaoRibbon.AddTo(painel)` com o painel onde os botões devem aparecer.
3. Remova o `Reacao.addin` avulso, se estiver instalado, para os botões não aparecerem duas vezes.

Antes de entregar esse add-in a terceiros, veja a parte de licença da ADR 0180.

## Usar

1. No Revit, **Enviar ao Reação** grava um pacote `.rvtreacao`. As barras ganham um número, guardado no elemento.
2. No Reação, **Arquivo > Importar do Revit** abre o pacote como projeto novo. A viga que passa por vários pilares é
   dividida nos nós e vira uma peça.
   Com o modelo já aberto no Reação, use **Arquivo > Atualizar pelo Revit**: posições, perfis, materiais, giro e barras
   novas vêm do Revit; cargas e critérios ficam. É um passo só do desfazer.
3. Depois de mudar perfis ou posições, **Arquivo > Exportar para o Revit** grava outro pacote.
4. No Revit, **Receber do Reação** mostra quantas barras serão criadas e atualizadas e só aplica com a sua confirmação.
   Nada é apagado, e Ctrl+Z desfaz tudo de uma vez.

O perfil precisa ter a família carregada no Revit. O nome casa sem diferenciar espaço, vírgula e ponto: "W 310 x 38,7" e
"W310X38.7" são o mesmo perfil. Falta só o tipo? O add-in o cria, duplicando outro da mesma família, e avisa antes de aplicar:

- Concreto retangular ou circular: qualquer família de concreto da mesma forma com os parâmetros `b` e `h` (só `b` na de
  pilar quadrado e na redonda). O tipo novo se chama "300 x 450 mm". Sem família de pilar retangular no projeto, o add-in carrega a da
  biblioteca do Revit ("Concreto-Retangular-Coluna").
- Perfis formados a frio U, C, Z enrijecido, U duplo em caixão e cantoneira de abas iguais: as famílias do template do
  Supermercado Dubairro ("Perfil Tipo U - Simples", "Cantoneira - Simples" e as outras), com raios e centroide do catálogo.

Na volta, o tipo do Revit que o catálogo não tem ("U190x50x2.65", "W14x109") vira perfil do usuário no arquivo, com as cotas, e
o caixão ("▢") e a cantoneira dupla ("└ ┘") entram como seção dupla.
O Reação avisa quais criou e os tipos desenhados com cotas ou área a mais de 3 % das do perfil.

- Perfil W e barra redonda: copia o tipo carregado de tamanho mais próximo e muda as medidas e as propriedades de seção.
- O U, o Ue e a cantoneira do template abrem para o lado contrário ao do Reação, e o Revit centra a caixa da seção, não o centroide: o add-in gira e desloca essas
  barras. No projeto entregue antes de 26/12/2026 elas aparecem como atualização na próxima entrega, e as ligações delas precisam ser refeitas.
- Seção dupla que nenhuma família faz, como dois Ue costas com costas: o add-in cria a família pelo contorno, no modelo de família de vigas do Revit.

Tubos precisam do tipo carregado.

A cartela que fica perpendicular ao apoio (a da mão-francesa dentro do U, soldada na alma) não tem ligação padrão no Revit, que põe a chapa sempre no plano
das duas barras. Ela vai como chapa, parafusos e solda de aço do próprio Revit, com a forma do cálculo, e entra nas listas; se você mover a barra, apague
essas peças e receba de novo.
As chapas que prolongam as abas do banzo U nos nós da treliça também vão soltas, com a forma e o aço do cálculo e a marca "Chapa do nó"; a solda delas fica
só no memorial.
A cartela da cantoneira sai com a largura e o comprimento do cálculo; se o Revit montar outra medida, o resumo da entrega diz qual. A diagonal soldada
no pilar é cortada na face dele, só quando é criada: se ela mudar de lugar depois, confira a ponta. O volume da laje nervurada na tabela da forma desconta
os vazios; o da treliçada, da alveolar e da steel deck sai zero, com aviso.

Vergalhão sem tipo na bitola e no aço do cálculo ganha um, copiado do mais próximo do mesmo aço, com o pino da Tabela 9.1 da NBR 6118 e um aviso. A
classe do aço nunca muda sozinha: a lista de aço lê o nome do tipo.

## Conferir no Revit

A troca de barras e a armação do pilar como Rebar foram testadas no Revit 2026 em 22/12/2026. O exemplo
`docs/exemplos/pilar-revit.rvtreacao` é um pilar de 30 × 30 cm em dois lances de 3 m, com esforços só de demonstração, e
precisa de uma família de pilar de concreto quadrado ou retangular. Estes pontos ainda não foram conferidos dentro dele:

`docs/exemplos/ligacoes-revit.rvtreacao` traz oito ligações de aço para conferir a criação das ligações nativas.

- O giro da seção de pilares e de vigas com rotação da seção transversal.
- Os apoios e liberações do modelo analítico.
- A criação dos tipos W e de barra redonda copiados de outro tamanho e da família pelo contorno, e a cantoneira dupla ("└ ┘ L 50,80 x 4,76") com o
  afastamento corrigido. No Revit as abas verticais dela ficam por fora, e não costas com costas como o Reação lê.
- O pilar tubular com concreto, que precisa chegar com o diâmetro externo e a espessura.
- O botão "Folha de armação", que cria a folha de cada pilar ou viga selecionado, e a escala menor para pilar alto ou largo.
- As ligações de terça com a terça em cima da viga (as 56 dos modelos prontos foram criadas em 26/12/2026, e 31 saíram com todas as peças no lugar).
- O botão "Folhas de aço": as cotas pelo plano do eixo de cada família, a etiqueta só com a marca e o lugar dos desenhos.

Selecione vigas, pilares ou fundações e clique em **Folha de armação**: as peças vão juntas, com quantas couberem em cada folha. Cada peça tem um título só
(V37), cuja linha pega todo o desenho dela; as vistas levam títulos pequenos. As peças iguais (mesma seção, medidas e barras, com até 5 mm de
diferença) saem num desenho só, com o título "V37 = V45". As barras são numeradas em sequência na folha (N1, N2...), com o mesmo número nas iguais, e
a **Relação do aço** e o **Resumo do aço** à direita somam todas as peças da folha, também as iguais que não têm desenho próprio: as barras delas levam
a folha no parâmetro de projeto "Folha do Reação". O resumo sai com os comprimentos; o peso com 10 % é um valor
calculado, que a API do Revit não cria. Para tê-lo, faça no projeto ou no template uma tabela de vergalhões chamada **Resumo do aço**, com esse campo e
com **Filtrar por folha** ligado: as folhas criadas depois saem dela.

A viga ou o lance de pilar que no Reação está numa peça ou num grupo com nome de prancha (uma ou duas letras e um número: V12, P3, V101) chega ao Revit com
essa marca, e as folhas usam esse nome; se a marca se repete em outro pavimento, vai o nível junto ("V1 2º pavimento").

O botão **Folhas de aço** cria as folhas da estrutura metálica: locação dos pilares e bases, planta de cobertura, elevação frontal e lateral, vista
3D, uma elevação para cada treliça diferente, o detalhe de cada mão-francesa num pórtico, cada base diferente em planta e vista (1:10), a lista de peças com perfil, quantidade, comprimento e peso, e as listas de chapas, parafusos e chumbadores das ligações. O add-in acha a função de cada barra
pelo que ela toca e dá a marca: P (pilar), V (viga), BS e BI (banzos), M (montante), D (diagonal), TR (terça), AG (corrente), MF (mão-francesa) e CV
(contraventamento). Peças de mesma função, perfil e comprimento levam a mesma marca, e treliças iguais, também as espelhadas, saem num desenho só, como "Treliça TS1 (5x)". A
marca que você já deu à peça fica. O comprimento e o peso são de eixo a eixo, sem perdas nem ligações, em parâmetros de projeto que a tabela lê e que são refeitos ao receber um pacote. Dos eixos e níveis
do projeto aparecem os eixos que passam pelos pilares da estrutura e, nas elevações, os níveis em que chega alguma peça. As cotas saem em milímetros.

O botão **Planta de forma** cria uma folha por pavimento com viga ou laje: planta com as vigas e os pilares etiquetados, cotas de face a face
dos pilares e das vigas, por fora e por dentro (entre os eixos, se o Revit não aceita as faces), as tabelas de vigas, de pilares e de lajes, com a seção em cm, o nível do topo, o volume e a área de forma de cada peça e o total.
Embaixo da planta ou ao lado dela, onde o desenho sai maior, vai um corte do pavimento, na mesma escala. O pilar que morre sai cheio e o que passa, com hachura; o que nasce fica vazio e tem tabela
própria. Quando a viga passa por cima do pilar, uma segunda planta só com os pilares vai por cima da primeira, fixada no mesmo lugar, para o preenchimento aparecer. A viga fica inteira e a laje perde o encontro, como na folha de armação, e os volumes seguem isso. A situação e a área de forma ficam nos parâmetros de projeto "Topo do pilar", "Base do pilar", "Nível do topo", "Elevação do topo" e "Área de forma", gravados ao criar a folha e
refeitos ao receber um pacote. A área de forma soma os lados e o fundo da viga, sem as pontas nem o encontro com a laje, os lados do pilar e o fundo da laje maciça. Entram só as vigas e pilares com número do Reação e, se o nível tem
concreto, só os de concreto; a laje estrutural lançada no Revit em cima deles entra também, com aviso. A marca do Revit recebe o nome da peça (V7, P3) quando está vazia. A laje sem marca
recebe L1, L2..., e o tipo sem marca de tipo recebe a seção em cm (15x45). A planta usa, entre as etiquetas do projeto e as famílias `Reação Viga.rfa` e
`Reação Pilar.rfa` (na laje, `Reação Laje Forma.rfa`) postas ao lado da `Reacao.Revit.dll`, a que mostra o nome e a seção; se nenhuma mostra o nome, sai a ativa do Revit, com aviso. As folhas
entram na coleção de folhas que tem ESTRUTURA no nome; sem ela, o add-in cria a "PROJETO ESTRUTURAL".

O mesmo botão, sem seleção ou com uma fundação selecionada, cria a **planta de locação** das fundações com pilar de concreto: os eixos cotados, cada
fundação cotada a partir do eixo, a distância do pilar ao eixo quando ele está fora, os nomes e uma tabela do Revit com o centro do pilar medido do ponto
base do projeto (o cabeçalho diz em que cruzamento de eixos ele está), os esforços e as medidas da fundação (h0 na borda, h1 no total e o nível do fundo). Os esforços são os extremos das combinações de
serviço no topo da fundação, com a compressão positiva e o momento em torno de cada eixo pela regra da mão direita; vêm no pacote do modelo calculado e
ficam em parâmetros de projeto, refeitos ao receber outro pacote.

A folha do pilar é feita só de elementos do Revit ligados ao modelo, a partir de uma montagem do pilar com os vergalhões: seção
em 1:20, Vista H e Vista B em 1:25, detalhe de dobra e etiqueta de cada posição, anotação das faixas de estribo, cotas em cm e
cotas de nível. Conferido no Revit 2026 em cópias de teste: mudando a bitola, a quantidade, o espaçamento ou a altura do
pilar, vistas, detalhes de dobra, faixas, etiquetas, cotas e tabela acompanham sem gerar a folha de novo, inclusive pelo Editar montagem e ao desfazer.
Falta conferir vergalhão acrescentado depois da folha. As chamadas usam a família de etiqueta "Reação Vergalhão", que o
add-in carrega do arquivo `Reação Vergalhão.rfa` ao lado da `Reacao.Revit.dll`; sem ela, saem com a etiqueta padrão do projeto.
A família não vai no repositório, porque foi feita a partir da biblioteca do Revit.

A folha da viga segue a mesma regra, no arranjo escolhido pelo João: elevação da viga em 1:50 com as barras de cima destacadas
acima e as de baixo abaixo, faixas de estribo cotadas, seção em 1:25 com o estribo embaixo. As barras iguais e
igualmente espaçadas vão ao Revit como um conjunto, e a etiqueta mostra a quantidade dele e a camada
("2 N3 ø25.0 C=744 (1c)"; a camada vai nos Comentários do vergalhão). Os trechos com a mesma marca (V101) na mesma reta saem num desenho só, com um
corte para cada seção e bitola de estribo, e as barras são numeradas na viga inteira. Só para viga reta e
horizontal; os pilares de apoio não aparecem, porque a vista mostra só a montagem. O exemplo `docs/exemplos/viga-revit.rvtreacao`
é uma viga de 20 × 50 cm com dois vãos de 6 m, com carga só de demonstração. Conferido no Revit 2026 em cópias de teste: as barras ficam a menos de 1 mm do pacote, e
mudando a quantidade ou o espaçamento a folha acompanha, também ao desfazer.

Sapatas e blocos sobre estacas gravados no Reação vão ao Revit como laje de fundação, com a espessura e o concreto deles, e as
estacas usam a família de estaca do projeto. A armadura adotada vai junto; as esperas do pilar, só com o modelo calculado. A folha
segue o arranjo das vigas e dos pilares, com várias fundações, as iguais num desenho só (S1 = S2, sapata; B3, bloco), planta com as malhas anotadas e
cortes com as barras destacadas. O exemplo
`docs/exemplos/fundacao-revit.rvtreacao` tem uma sapata e um bloco de duas estacas, com carga só de demonstração.
A sapata piramidal vai pela família "Sapata distribuída - Cônica", que o add-in carrega da biblioteca em português do Revit, com a
altura da borda e o topo plano do Reação, e o corte da folha cota as duas alturas. `docs/exemplos/sapata-piramidal-revit.rvtreacao`
tem uma, e `sapata-piramidal-mudada-revit.rvtreacao` é a mesma com outras medidas, para ver a atualização.
Pilar de aço sobre aterro com pilarete (ver `docs/limitacoes.md`) leva o pilarete ao Revit como pilar de concreto, do topo da sapata à placa de base,
com os estribos dentro dele. Ele sai na folha da fundação, com as medidas cotadas, e na locação das bases; não conta como barra do Reação na volta.

As lajes de concreto na horizontal vão como piso estrutural, com as aberturas e a marca L1, L2...; a nervurada, a treliçada, a alveolar e a steel deck,
como piso de duas camadas, a capa e o que fica embaixo dela. Vão também as malhas e os
negativos do módulo de concreto: as malhas gravadas ou, com o modelo calculado, as do dimensionamento. Na nervurada calculada vão as barras das nervuras, os negativos, a malha da capa e o reforço das regiões maciças. As barras iguais de um pavimento
têm a mesma posição. Com uma laje selecionada, **Folha de armação** cria uma folha só para todas as do nível: uma planta com a armadura
inferior, outra com a superior, as barras numeradas em sequência e a relação e o resumo do aço, na maior escala que couber (de 1:25 a 1:200). `docs/exemplos/laje-revit.rvtreacao` tem duas lajes, uma com abertura.

Para mudar a armadura depois da folha: selecione a peça, **Editar montagem**, mude os vergalhões e clique em **Concluir**. Fora
desse modo o Revit deixa as propriedades das barras da montagem só para leitura.

As folhas ocupam só o campo livre do carimbo: o add-in lê as linhas da família dele e usa o maior retângulo vazio, sem a moldura e sem os quadros.
Na folha do bloco, os cortes ficam lado a lado ou, se faltar largura, um embaixo do outro, na maior escala que couber (de 1:25 a 1:100).
No fim, o add-in mede cada vista, título e tabela como o Revit os desenhou e afasta o que encosta no carimbo ou em outro desenho; se não couber, refaz
a folha em escala menor. Dentro das vistas, a etiqueta que cai sobre um texto de cota, uma marca de corte ou outra etiqueta corre ao longo da barra
até ficar livre. Ao criar a folha da viga, a laje unida deixa de cortá-la: o concreto do encontro passa da laje para a viga, também no quantitativo. Se nem assim couber, sai o aviso para usar um carimbo maior.

Ao receber um pacote numa peça já armada, a barra apagada passa o detalhe de dobra e a etiqueta para a nova da mesma marca. Se a marca
deixou de existir, o resto entra normalmente e o aviso diz a peça e a marca. O vergalhão que o Revit acusa fora do hospedeiro é
conferido no fim do recebimento: o aviso só sai, com a peça e a marca, se ele terminou mesmo fora. A barra de cima
da viga cai na faixa que a laje unida a ela recorta: o Revit a acusa, mas ela está no concreto, e o aviso não sai.

A tabela de ferros é do Revit, que faz as somas. O Revit 2026, porém, só redesenha a cópia que está na folha quando a tabela ou o
arquivo é aberto; o add-in a refaz a cada mudança de armadura. Num computador sem o add-in, reabra o arquivo antes de imprimir.

As ligações padrão lançadas no Revit também voltam: ao enviar, as que ligam barras numeradas vão no pacote, e o Reação põe no nó o
modelo pronto do mesmo tipo, com as medidas iniciais dele. As medidas mudadas no Revit não voltam: confira-as em Ligações. Ligação que o
Reação já tem fica como está; tipo sem modelo pronto para as barras fica de fora, com aviso. Voltam também as de três ou mais barras: vigas dos dois lados, cartelas com até três diagonais, chapa no meio do X e terças. A viga presa por
uma ligação de terça, ou com o uso estrutural "Terça" no Revit, entra como terça.

Já conferidos nele: o material que falta criado com as propriedades do Reação (com escoamento e ruptura do aço) e as oito ligações do exemplo. As ligações nascem com as
medidas padrão do Revit e, quando ele termina de montar as peças (alguns segundos com o programa parado), o add-in grava as do Reação: chapas, parafusos,
chumbadores e soldas da placa de base, da chapa de topo, da cartela de uma diagonal e das duas ligações de terça, com o aço da chapa e o parafuso A325. A lista de parafusos da folha traz o aço do cálculo, também no A307, que o catálogo do Revit não tem nesses diâmetros. Compare o pacote de novo para ver quantas foram e quais
ficaram com as padrão. A ligação que já estava no projeto não muda: para levar as medidas de um cálculo novo, apague-a no Revit e receba de novo.
