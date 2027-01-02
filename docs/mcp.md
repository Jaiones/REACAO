# Servidor MCP do Reação (v0.3)

O `Reacao.Mcp` é um servidor do Model Context Protocol que um cliente de IA inicia como processo filho e fala com ele pela entrada e saída padrão. Arquitetura e decisões na ADR 0090.

## O que esta versão faz

Lê o modelo (um arquivo `.reacao` salvo ou, sem caminho, o modelo aberto no aplicativo, com as alterações não salvas) e propõe alterações ao modelo aberto. Nenhuma ferramenta grava arquivo nem altera o modelo: a proposta só entra se o usuário aprovar na tela (ADR 0091). Os testes conferem isso (`tests/Reacao.Mcp.Tests` e `tests/Reacao.Editor.Tests/AssistantProposalTests.cs`).

## Texto e voz

O pedido chega pelo cliente de IA, por texto ou pela voz do cliente (ou pelo ditado do sistema, Win+H no Windows). O Reação não tem reconhecedor de voz nem modelo de linguagem próprio (ADR 0093). Ao conectar, o servidor manda ao cliente as regras do Reação: não produzir número de engenharia, só propor, perguntar o que faltar, usar m, kN e kN·m com Z para cima e, por voz, repetir os números entendidos antes de propor.

## Planta e croqui

Planta em DWG ou DXF: importe como máscara (aba Arquivo), confira escala e origem, e o assistente lê a planta com `reacao_ler_mascara` e propõe por coordenadas sobre ela. PDF vetorial: importe como máscara também e calibre a escala medindo uma cota conhecida. Croqui ou foto: o cliente lê a imagem, usa só as cotas escritas e confirma tudo com você antes de propor (ADR 0095).

## Ferramentas

| Ferramenta | Entrada | Devolve |
| --- | --- | --- |
| `reacao_ler_modelo` | caminho absoluto do `.reacao`, ou vazio para o modelo aberto | contagens de nós, barras, apoios, cascas, sólidos, placas, casos, combinações, níveis e camadas |
| `reacao_listar_casos` | caminho | casos de carga com natureza, ocorrência, classes γ e ψ e quantidade de cargas |
| `reacao_listar_combinacoes` | caminho | combinações com tipo e cada caso com seu fator |
| `reacao_mensagens_verificacao` | caminho | erros, avisos e observações da verificação, com os elementos citados |
| `reacao_resultados` | caminho e, opcional, o nome de um estado | sem estado: o maior deslocamento de cada caso, combinação e envoltória. Com estado (e `limite`, 40): os nós apoiados com as reações, a soma delas e os nós que mais se deslocam. Para a envoltória: máximo e mínimo dos que mais se deslocam de cada deslocamento |

| `reacao_propor` | justificativa e operações (`acrescentar_no`, `mover_no`, `trocar_secao`, `acrescentar_caso`, `acrescentar_carga_nodal`, `acrescentar_carga_barra`, `gerar_combinacoes`, `acrescentar_pano`, `carga_laje`, `abertura`, `cargas_parede`, `escada`, `remover_escada`, `armadura_laje`, `acrescentar_barra`, `definir_apoio`, `gerar_portico`, `gerar_galpao`, `gerar_trelica`, `gerar_portico_espacial`, `gerar_grelha`, `gerar_vento`, `alterar_barras`, `definir_imperfeicao`, `acrescentar_caso_sismico`, `importar_csv`, `acrescentar_placa`, `cor_caso`, `acrescentar_ligacao`, `tipo_laje`, `agrupar_barras`, `unir_peca`, `gerar_ligacoes`, `modelo_ligacao`, `fundacao`, `armadura`, `criterio_madeira`, `dimensionar_aco`, `vento_dinamico`, `vento_barras`, `choque_veiculo`, `empuxo_parede`; `gerar_vento` aceita latitude e longitude no lugar de V0, que vem das isopletas e aparece na diferença) | identificador, situação e a diferença de cada operação; fica pendente até a tela |
| `reacao_situacao_proposta` | identificador | Pendente, Aplicada, AplicadaEmParte (com os itens), Recusada ou Desatualizada |
| `reacao_analisar_proposta` | operações (formato de `reacao_propor`) e, opcional, o caminho | o solver calcula o modelo atual e o proposto numa cópia e compara, em cada caso, combinação e envoltória, o maior deslocamento, o maior esforço normal, cortante e momento nas barras e a maior reação de apoio; nada é alterado nem proposto. É a mesma conta do botão "Comparar antes e depois" do painel de propostas |
| `reacao_ler_mascara` | opcional: caminho, camadas (`*` = visíveis), região [xmin, ymin, xmax, ymax] em m, número da máscara, limite | sem camadas, o resumo de cada máscara e camada; com camadas, linhas, textos e contornos fechados (pilares, furos, mesmo encostados em outras linhas da camada, e salas de paredes que se cruzam, os menores primeiro: forma, centro e medidas) em m do modelo, pela escala, base e origem da máscara (ADR 0095) |
| `reacao_propor_cargas_paredes` | `justificativa`; opcionais `pavimentos`, `materiais` por tipo de parede, `revestimento` (0, 1 ou 2 cm por face) e `descontarAberturas` | propõe o peso das paredes do IFC de arquitetura nas vigas e lajes do modelo (NBR 6120, Tabelas 2 e 3), no caso "Paredes", uma operação `cargas_parede` por nível, como o botão da tela; devolve o material e o peso usados em cada tipo e os materiais possíveis. Propor de novo troca as cargas do nível (ADR 0282) |
| `reacao_interferencia_arquitetura` | opcionais `pavimentos`, `folga` (m, padrão 0,02) e `alturaLivre` (m, padrão 2,30) | só leitura: confere pilares e vigas com portas, janelas e paredes retas do IFC de arquitetura; devolve tipo, barra, pavimento, medida e ponto |
| `reacao_verificacoes` | opcional: caminho e o número de uma barra | o solver calcula o modelo e a norma do Reação (NBR 8800 ou NBR 14762, e NBR 7190 na madeira, pela fachada do roteiro 4.1a) verifica cada barra de aço, concreto e madeira nas combinações últimas, com os mesmos esforços da aba de verificações: aproveitamento, situação (atende, atende com pendência, não atende, não verificada; a pendência segue a mesma regra da tela e do memorial), verificação que governa com item da norma e combinação, e notas. Com a barra: todas as verificações dela, com a trilha de cálculo. `Fora` lista o que o modelo tem e estas verificações não cobrem: lajes, paredes, apoios sem fundação gravada, nós e bases de aço sem ligação gravada. A IA só repete esses números |
| `reacao_como_passar` | `barra`; opcionais `opcoes` (padrão 3) e caminho | "por que esta barra não passa e como faço passar?": a verificação da barra com a trilha e os perfis mais leves da mesma família do catálogo que atendem, conferidos com o cálculo refeito com o perfil novo (o perfil mais rígido pode puxar mais esforço), com kg/m, kg a mais na barra e a operação `trocar_secao` pronta para propor. Só aço com família no catálogo |
| `reacao_quantitativos` | opcional: caminho | quantitativos das barras pelo catálogo (5.3a), por seção e material: barras, comprimento, volume, volume de concreto, peso, massa e área de pintura, e os totais. A IA só repete esses números; e, com ligações no modelo, chapas por espessura, parafusos e chumbadores, solda e massa de aço das ligações |
| `reacao_estabilidade` | opcional: caminho | o solver calcula o modelo (com a imperfeição geométrica gravada, se houver) e o Reação dá, para cada combinação última e direção com força horizontal, o γz e a classificação (NBR 6118, 15.5), o α e o limite, o B2 máximo e a deslocabilidade da NBR 8800 (4.10.4), com a trilha: o mesmo cálculo da aba Estabilidade global (4.4d). A IA só repete esses números |
| `reacao_reducao_sobrecarga` | opcionais `caso`, caminho e `limite` | a consulta da tela Análise > Redução de sobrecarga (NBR 6120:2019, 6.12): usos dos pisos e, em cada trecho de pilar, N do caso pelo solver, multiplicador e N reduzida. O cálculo segue com a carga cheia; o uso dos pisos muda pela proposta `pisos_reducao` |
| `reacao_modal` | opcional: caminho | o solver roda a análise modal com as opções do modelo: período, frequência e fração da massa em X, Y e Z de cada modo, e as somas; para cada caso sísmico gravado, o cortante na base em X e Y e a reação vertical (máximos prováveis). A IA só repete esses números |
| `reacao_csv` | opcional: caminho e `resultados` | o modelo em CSV para planilha (ADR 0151): materiais, seções, nós, barras, apoios e cargas; com `resultados`, também deslocamentos, reações e esforços calculados pelo solver. Para trazer um CSV ao modelo, o assistente propõe `importar_csv` |
| `reacao_ligacoes` | opcional: caminho e `ligacao` (número, para a trilha) | as ligações de aço do modelo (formato 18, ADR 0242): tipo, nó, barras ligadas, face, chapa ou cantoneiras, parafusos e soldas, em mm, e a verificação do `ConnectionChecks` (combinação última que governa, V_Sd, aproveitamento, se atende, ou o motivo de não verificar) |
| `reacao_fundacoes` | opcional: caminho e `fundacao` (número, para as trilhas) | as fundações gravadas (formato 24, ADR 0248) com a verificação pela NBR 6118 do Reação nas reações de cada combinação, e as armaduras editadas das barras de concreto (formato 26) |
| `reacao_concreto` | opcional: caminho | quantitativo das vigas e pilares de concreto (volume, fôrma, aço por bitola e taxa), flexão das lajes maciças, punção e armadura das paredes, pelas mesmas contas da tela NBR 6118 |
| `reacao_elemento_concreto` | `tipo` (muro, consolo, dente_gerber, calice, furo_viga ou escada) e `dados` pelo nome (m, kN, kPa, graus, fck em MPa) | o cálculo do módulo Concreto (NBR 6118:2023): situação (atende, atende com pendência, não atende), verificações com o item, valores (momentos, armaduras em cm²) e `NaoVerificado`, o que a conta não cobre. Dado que falta volta como erro, para o assistente perguntar |
| `reacao_revisar_modelo` | opcional: caminho | revisão antes de entregar: cargas sem destino (fora do modelo, caso fora das combinações, carga de pano sem barra), nós soltos e partes sem apoio, panos sem vento, verificações omitidas (o que fica fora das verificações de barra, barras não verificadas e barras com pendência, com o que falta) e as demais mensagens de erro ou aviso; `Limpo` só sem nada disso. Na tela: Análise > Revisar modelo; e os achados de revisor ("confira o meu projeto"): sem apoio, sem peso próprio, sem vento, sem combinação, viga de aço sem travamento lateral e valor com cara de unidade trocada, cada um com os elementos e a tela do Reação onde se confere. Só leitura |
| `reacao_exportar` | `formato` (memorial, pdf, quantitativo, ifc, dxf ou csv), `pasta` absoluta indicada pelo usuário; opcionais `nome`, `substituir`, `resultados`, `nivel` (memorial: resumo, tecnico ou didatico) e caminho | grava as planilhas de quantitativo (as da tela de quantitativos e, com concreto, a da janela do Concreto), o memorial de cálculo em HTML ou PDF (o memorial completo do projeto, o mesmo da tela: barras de aço, concreto e madeira, ligações, fundações, lajes e punção, vento e sismo) ou o modelo em IFC4 (ADR 0150), DXF (ADR 0152) ou CSV (ADR 0151, com os resultados num segundo arquivo) só na pasta indicada; não substitui arquivo existente sem `substituir`; devolve os caminhos gravados e os avisos |

Todo resultado diz o arquivo e o motor que o gerou. Os números de `reacao_resultados` são do solver; a IA não calcula nem arredonda nada.

## Como conectar

São três peças, todas no mesmo computador:

1. O **cliente de IA** (Claude Desktop, Claude Code ou outro cliente MCP) inicia o `Reacao.Mcp` em segundo plano e fala com ele pela entrada e saída padrão. Nada passa pela internet nesse trecho.
2. O **servidor** lê arquivos `.reacao` salvos e, com o aplicativo aberto, fala com ele pelo canal local do usuário (ADR 0091).
3. O **aplicativo** mostra as propostas, e o usuário aprova ou recusa na tela.

### Gerar o servidor

Quem instalou o Reação pelo instalador já tem o servidor pronto; o caminho está em [instaladores.md](instaladores.md). Para gerar do código:

```bash
dotnet publish src/Reacao.Mcp -c Release -r win-x64 -o C:\Reacao\mcp
```

No Linux use `-r linux-x64` e, no macOS, `-r osx-arm64` ou `-r osx-x64`. O executável precisa do runtime do .NET 10 instalado (o mesmo do aplicativo).

### Registrar no Claude Desktop

No arquivo `claude_desktop_config.json` (no Windows, em `%APPDATA%\Claude\`; o caminho também aparece nas configurações de desenvolvedor do Claude Desktop):

```json
{
  "mcpServers": {
    "reacao": { "command": "C:\\Reacao\\mcp\\Reacao.Mcp.exe" }
  }
}
```

Reinicie o Claude Desktop. As ferramentas `reacao_*` aparecem na conversa.

### Registrar no Claude Code

```bash
claude mcp add reacao -- C:\Reacao\mcp\Reacao.Mcp.exe
```

### Testar pelo Visual Studio

A conexão é feita uma vez só; não precisa refazer a cada teste.

1. Gere o servidor com o `dotnet publish` acima e registre o `C:\Reacao\mcp\Reacao.Mcp.exe` no Claude Desktop.
2. No Visual Studio, rode o `Reacao.App` (F5) como sempre. O Claude Desktop não depende do Visual Studio: ele inicia o servidor sozinho quando abre.
3. Com os dois abertos, peça no Claude Desktop (por texto ou pelo ditado do Windows, Win+H). As propostas aparecem no painel "Propostas do assistente" do App em teste.

Use a cópia publicada, não o executável de `bin\Debug`: o Claude Desktop mantém o servidor aberto, e o Visual Studio não consegue sobrescrever o arquivo enquanto ele roda. O F5 do `Reacao.App` também não compila o `Reacao.Mcp`, que não é dependência dele. Só publique de novo quando o código do servidor ou do `Reacao.Editor.Assistant` mudar (depois de um `git pull` que os altere), com o Claude Desktop fechado pela bandeja do sistema.

### Observações

- O servidor é local (stdio). Clientes que rodam na nuvem ou no celular não o enxergam; para isso seria preciso um transporte HTTP, fora da v0.3 (ADR 0090).
- Sem o aplicativo aberto, as ferramentas leem só arquivos salvos: passe o caminho absoluto do `.reacao`.
- Ler o modelo aberto e propor exigem o aplicativo com o canal ligado (tela de propostas, issue #89).

## Limitações desta versão

- Oito tipos de operação, sem limite de tamanho, e um gerador (pórtico plano); novos tipos entram um de cada vez. Scripts em Python e C#: `docs/scripts.md`.
- O registro do que o assistente alterou é gravado no `.reacao` (formato 8, ADR 0092) como texto da diferença, para auditoria; não serve para refazer a proposta.
- Resultados de placas, cascas e sólidos saem como o solver os entrega; a leitura detalhada deles fica para depois.

Pedido cancelado pelo cliente no meio: o cálculo dos relatórios para, a resposta diz que nada mudou no modelo, e o pedido seguinte calcula normalmente. Número infinito (aproveitamento com resistência nula) vai como "Infinity".
