# ADR 0164 — Ligações clássicas no gerador: escolha do usuário e dimensionamento automático

- Estado: aceita
- Data: 2026-12-21
- Frente: Ligações (v0.8)

## Contexto

João pediu (20/12 e 21/12) que o gerador de ligações conheça as ligações clássicas e as dimensione sozinho. As famílias são as de perfis laminados e soldados, de contraventamento e de perfis tubulares. O usuário só diz se quer parafuso ou solda e se a ligação é articulada ou rígida.

Como referência ele enviou:

- SCI P358 (*Simple joints to Eurocode 3*)
- SCI P398 (*Moment-resisting joints to Eurocode 3*)
- SCI P460 (*Column bases*)
- Hogan e Thomas, *Design of Structural Connections* (ASI, 4ª ed.)
- Tamboli, *Handbook of Structural Steel Connection Design and Details* (3ª ed.)
- AISC, *Connections in Steel Structures* IV e VI
- Pinheiro, *Estruturas metálicas* (Blucher)

Nenhum desses textos entra no repositório. As verificações seguem a NBR 8800:2024.

## Decisão

1. **Escolha do usuário.** O gerador recebe a escolha (`ConnectionPreference`: `Welded`, `Rigid`) e escolhe o tipo de cada encontro:
   - articulada com parafuso: chapa de cisalhamento ou duas cantoneiras;
   - articulada com solda: chapa de cisalhamento soldada no apoio e na alma da viga, como ligação genérica;
   - rígida: chapa de extremidade, que só vai em pilar; na viga principal fica a articulada.

   No topo do pilar continua a chapa de extremidade com o pilar prolongado.
2. **Dimensionamento automático.** Com os esforços, o gerador pega a cortante da combinação última que governa na ponta da viga e sobe uma escada de degraus a partir dos valores iniciais (`ConnectionSizing`). Para cada diâmetro de parafuso (16, 20, 22, 24 e 27 mm, os métricos da Tabela 14 da NBR 8800), testa as espessuras da chapa ou da cantoneira (9,5, 12,5, 16 e 19 mm, a partir da inicial), na ordem dos tipos aceitos. Fica o primeiro degrau que passa em `ConnectionChecks`. Se nenhum passar, fica o de menor aproveitamento.
3. **Grupos.** O agrupamento passa a considerar a espessura e o diâmetro: ligações dimensionadas de forma diferente caem em grupos diferentes.
4. **Próximas famílias.** As próximas entram uma por PR, cada uma com teste num exemplo resolvido do livro de origem. A ordem está no catálogo do projeto (`ligacoes/catalogo-ligacoes-classicas.md`):
   1. chapa de extremidade estendida (P398);
   2. viga soldada no pilar com enrijecedores, que precisa de solda entre barras no formato;
   3. contraventamento com cartela em cantoneira, U, barra chata e tubo (P358 cap. 8, Tamboli cap. 2);
   4. tubos (P358 cap. 6);
   5. emenda e base engastadas (P398, P460).

## Consequências

- A ligação rígida com parafuso na mesa do pilar é a chapa de extremidade estendida, montada como genérica (`ClassicTemplates`) e dimensionada pelos elementos finitos lineares na combinação de maior momento, como no fluxo de referência (ADR 0163). O método dos componentes do P398 fica como conferência futura. Na alma do pilar, a viga contínua vai nas chapas de continuidade (`ClassicTemplates.WebContinuity`, 02/01/2027) e a articulada, na ligação de cortante.
- Rígida com solda na mesa do pilar contínuo é a viga soldada direto (P398, apêndice F), com a barra como peça soldada e o enrijecedor de cima na continuação do pilar (formato 30, ADR 0254), filete dimensionado pelos elementos finitos. No topo do pilar segue a chapa estendida.
- Cantoneira de assento (com cantoneira de topo) e tê parafusado são modelos prontos genéricos verificados pelos elementos finitos. O assento entra no gerador quando a viga é baixa demais para a chapa de cisalhamento e as cantoneiras de alma.
- Com os esforços, emendas e bases sobem pela escada (parafusos, talas, chumbadores, placa) até passar na verificação com momento que já existe (Pfeil 9.4.2; NBR 8800 6.7).
- A furação (linhas, passo e distâncias) é a dos valores iniciais. A escada não muda o número de linhas.
