# 10. Assistente, arquivos e memorial

## Assistente

**Modelo > Assistente** mostra as propostas do assistente de IA. Cada item mostra a diferença no modelo; aprove tudo,
parte ou recuse. Nada entra no modelo sem a sua aprovação, e o assistente nunca produz número de engenharia:
quem calcula é o solver.

Pelo assistente dá para ir do gerador ao memorial numa conversa: gerar um galpão ou um prédio (de concreto ou de aço
com laje mista), gerar o vento pelo local da obra (V0 pelas isopletas), lançar cargas nos pisos, trocar os perfis pelo
mais leve que atende e pedir o memorial, em HTML ou em PDF. O roteiro de demonstração está no
[capítulo 12](12-demonstracao-do-assistente.md). Cada passo chega como proposta; **Comparar antes e depois**, no cartão da
proposta, mostra os maiores valores calculados pelo solver com e sem ela, sem mudar o modelo. Aprovar
uma proposta é um passo só do desfazer.

**Análise > Revisar modelo** mostra, sem o assistente, a mesma lista que ele usa: cargas sem destino, nós soltos,
panos sem vento e verificações que ficaram de fora.

![Propostas do assistente](imagens/assistente-propostas.png)

## Importar e exportar

Em **Arquivo > Importar**: IFC, CSV e DXF entram como projeto novo; o modelo sai em IFC, CSV e DXF.
O que um formato não leva aparece nos avisos. Só o `.reacao` guarda tudo; use os outros para trocar com outros
programas ou com a planilha.

| | IFC | CSV | DXF |
|---|---|---|---|
| Nós e barras | sim | sim | sim (só o fio) |
| Seção | propriedades e nome | propriedades e nome | nome da camada (procurado no catálogo) |
| Material | sim (com tipo, f_y e f_u) | sim | não (volta como A572-50) |
| Giro da barra, treliça | sim | sim | sim (giro nos dados estendidos da linha) |
| Tirante/escora | sim | sim | sim (dados estendidos da linha) |
| Liberações e molas nas pontas | sim | sim | sim (dados estendidos da linha) |
| Apoios e molas de apoio | sim | sim | não |
| Casos e peso próprio | sim | sim | não |
| Cargas de nó e de barra | sim (gradiente de temperatura vira só a parte uniforme) | sim | não |
| Cargas de casca, placa, pano e sólido | pressão de placa; pano repartido nas barras (o pano e a carga de escada só na volta ao Reação) | pressão e temperatura de casca, pressão de placa e carga de pano | não |
| Combinações | sim | sim | não |
| Cascas, placas e panos | placas (lajes e paredes, com aberturas; tipo de laje, regiões e cabos só na volta ao Reação) | sim (sem aberturas, tipo de laje, regiões e cabos) | não |
| Critérios de projeto, níveis e eixos | sim (só na volta ao Reação) | não | não |
| Ligações | sim (só na volta ao Reação) | não | não |
| Sólidos, vínculos entre nós | não | não | não |
| Vento, vizinhança e túnel | sim (só na volta ao Reação) | não | não |
| Fundações, escadas, armaduras, madeira, grupos e sismo | sim (só na volta ao Reação) | não | não |

Ao exportar, a barra de mensagens conta o que ficou só no `.reacao` (por exemplo "76 ligação(ões), 1 fundação(ões)"),
nos três formatos. No IFC, o que vai "só na volta ao Reação" fica num conjunto próprio que outros programas não
leem, e a exportação conta esses itens num aviso à parte ("Só o Reação lê de volta…").

**Arquivo > Exportar IFC físico** grava outro arquivo (`<nome>-fisico.ifc`), para compatibilizar com arquitetura e
instalações: cada barra vira pilar, viga ou barra inclinada com o perfil real do catálogo, cortada onde a ligação
corta; as lajes e paredes viram sólidos na espessura (com aberturas, nervuras, capitéis e rebaixos); as sapatas e
blocos viram caixas sob o pilar (a sapata piramidal sai com a rampa até o topo sobre o pilar), com as estacas; e cada ligação vira um conjunto com as chapas, os parafusos, os
chumbadores e as soldas. Cada peça leva nome e material. As estacas saem só com o primeiro metro, porque o modelo não
guarda o comprimento delas. Ele não leva cargas nem apoios e não volta para o Reação; para trocar o modelo de cálculo, use o IFC normal.

Tempos medidos num pórtico de 17.600 nós e 47.200 barras: IFC grava em 4,5 s e lê em 8 s (38 MB); CSV grava em
0,1 s e lê em 0,4 s (3,6 MB); DXF grava e lê em 1 s (7 MB). O `.reacao` do mesmo modelo grava e abre em menos de
0,3 s.

## Memorial

**Arquivo > Relatório > Memorial** gera o memorial em HTML (resumo, técnico ou apostila) com as verificações de aço
e concreto. Imprima em PDF pelo navegador.

## Salvar

**Salvar** grava o `.reacao`; o programa mantém uma cópia automática e a lista de recentes. Antes de gravar, o
programa confere se o arquivo abriria de volta: se não abriria, nada é gravado, o arquivo anterior fica como estava
e a mensagem diz o que impediu.

Se o programa cair ou faltar luz, a cópia automática (a cada 5 minutos) fica guardada: ao abrir de novo, a barra de
mensagens avisa, e **Arquivo > Recuperar** abre a cópia como projeto não salvo. Salve-o onde quiser; a cópia some
depois de salvar ou de fechar o programa normalmente. Num pórtico de 47.200 barras, a cópia (13 MB) leva 0,3 s para gravar e 0,5 s para recuperar,
e desfazer ou refazer 30 passos é imediato.
