# ADR 0024 — Melhorias de usabilidade da avaliação de 03/12

- Situação: aceita
- Data: 03/12/2026
- Frente: Interface (Reacao.App, Reacao.Editor)
- Relacionadas: ADR 0020, ADR 0022, ADR 0023

## Contexto

O João avaliou a interface com o galpão de exemplo e listou 22 itens. Ele usou o CYPE 3D como referência visual, sem pedir uma cópia. Alguns itens dependem de outras frentes; as mensagens com esses pedidos foram para os chats de Normas, Motor e Catálogo:

- camadas, descrição do caso, disposição da seção e propriedades da análise: formato do arquivo;
- gerador de malha para lajes: motor;
- seções de concreto: catálogo;
- material por barra para o γ do peso próprio: Normas.

## Decisão

1. **Classificação fica no editor.** `Classification` responde a três perguntas, e o painel, o desenho e a seleção usam essa mesma resposta:
   - tipo de ligação de cada ponta de barra, olhando só My e Mz: engastada, rotulada ou semirrígida;
   - grupo do nó: o semirrígido vence o rotulado, que vence o engastado;
   - tipo de apoio e o que está sobre um eixo ou num nível.
2. **Os desenhos da interface são feitos em código** (contornos de perfis, ícones de carga, direção e apoio), sem imagens de terceiros. Os contornos de perfil vêm do `ProfileOutline`, o mesmo do desenho em perfil real.
3. **Descrições de carga e apoio no editor.**
   - A carga em barra é descrita por `MemberLoadSpec`: tipo, eixos, eixo, sentido, valores positivos e trecho. O `Build` cria as cargas do núcleo; nenhum tipo de carga novo.
   - Os apoios prontos ficam em `SupportPresets`; o apoio personalizado usa `SetSupportsCustom`, com restrições e molas.
4. **Cores dos casos.** Dez cores fixas, pela ordem do caso (`CasePalette`): nas setas da vista, na janela de carga, no painel Projeto e no gerenciador. A cor não vai para o arquivo.
5. **Unidades de exibição.** São uma preferência do usuário (`DisplayUnits`) e só convertem o que a tela mostra. O núcleo e o arquivo continuam em kN e m (CLAUDE.md, decisões fixas). Por ora, as caixas de entrada ficam em kN e m.
6. **A aba Critérios vira Configuração.** Ganha as páginas Unidades, Análise, Aço, Concreto, Materiais, Perfis do usuário e Biblioteca. Os botões Material e Perfis do usuário saem da aba Modelo. O balão "?" mostra um texto da interface, escrito com palavras próprias, até a frente de Normas mandar a ajuda oficial com o item da norma.
7. **Gerador de eixos e níveis.**
   - Espaçamentos no formato "3x6 5 2x4,5", nomenclatura (letras, números ou prefixo) e uma só edição com desfazer (`ReferenceGenerator.SetReferences`).
   - Os eixos aparecem nas vistas e os cruzamentos atraem o cursor.
   - As plantas mostram o nome do nível; as elevações e os cortes, o nome do eixo.
8. **Orto em 3D.** O orto trava na direção global X, Y ou Z cuja imagem na tela passa mais perto do cursor, a partir do último ponto. Direções vistas de ponta ficam de fora.

## Consequências

- Os modos de usar mudam: Material e Perfis do usuário estão em Configuração, e o gerenciador de casos fica na aba Cargas.
- As pendências que dependem de outras frentes estão em `docs/limitacoes.md` e nas mensagens enviadas pelo João.
