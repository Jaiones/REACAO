# ADR 0034 — Janela Tipo de barra em abas, com desenho

- Situação: aceita
- Data: 05/12/2026
- Frente: Interface (Reacao.App)
- Relacionadas: ADR 0030 (janela Tipo de barra), ADR 0050 (formato 7: projeto da barra e disposição da seção), ADR 0033 (avaliação de 05/12)

## Contexto

Na avaliação de 05/12 (item 10), o João achou a janela Tipo de barra contraintuitiva: muita informação numa tela só e nenhum desenho que mostre o que cada campo configura. Ele pediu subjanelas, acesso direto pela aba Modelo e, na disposição, algo como o "Descrever disposição" do CYPE 3D. Os esboços foram aprovados na conversa:

- abas com desenho;
- disposição com o perfil, as linhas de referência e uma cruz em cada ponto;
- botões de giro com o desenho do próprio perfil.

## Decisão

1. **Cinco abas à esquerda:** Verificação, Flambagem, Flambagem lateral, Flecha limite e Disposição da seção. Um "Aplicar" vale para todas, numa edição com desfazer.
2. **Desenho em cada aba** (`MemberSketch`). É um esquema para entender o dado, não um resultado de cálculo:
   - Flambagem: a barra com a forma flambada de cada eixo, meia onda em K·L, com K e Lfl.
   - Flambagem lateral: as duas mesas com os travamentos e o maior Lb.
   - Flecha: a barra deformada com o limite L/n e/ou o absoluto.

   O desenho muda conforme o que se digita. Um Lfl digitado vira K = Lfl/L.
3. **Disposição como no CYPE 3D** (`PlacementSketch`):
   - **Perfil real:** a seção aparece vista do nó inicial para o final, com o z local para cima e o y local para a esquerda, e girada pelo giro da barra.
   - **Linhas e cruzes:** as linhas de referência (traço e ponto) passam pelas bordas e pelo meio do retângulo envolvente. Há uma cruz em cada um dos 9 pontos e no centroide; clicar numa cruz escolhe o ponto, que mostra os eixos y e z.
   - **Ângulo de giro:** três botões com o desenho do perfil da barra: em pé (0°), deitado (90°) e α livre, que gira o desenho conforme o valor. O giro vai no mesmo passo do desfazer que a disposição.
   - **Deslocamentos:** nos eixos locais (y, z) e nos globais (X, Y, Z), cada grupo "iguais nas duas pontas" ou "diferentes em cada ponta". Com "iguais", o fim copia o início.
   - **Análise:** "Considerar as excentricidades no cálculo" (`SectionPlacement.AffectsAnalysis`).

   Tudo já existia no formato 7: `SectionPlacement` com os deslocamentos globais e `Member.RollAngle`. Não houve mudança no núcleo.
4. **Acesso direto.** O botão "Tipo de barra" da aba Modelo ganha uma seta ▾ com as cinco abas, que abre a janela direto na aba escolhida. A faixa passa a aceitar menu em qualquer botão (`AppCommand.Menu`).
5. **Listas lidas por índice trocadas de uma vez.** Os deslocamentos são lidos por índice na tela, como as opções (correção do PR #94).

## Consequências

- O perfil deitado vindo do arquivo (formato 3) continua aceito, e o desenho já o mostra deitado. Pela tela, "deitado" é o giro de 90°, que dá a mesma geometria.
- Seção sem contorno (digitada) fica sem o desenho da disposição; os campos continuam valendo.
- Os desenhos são esquemáticos. A forma flambada com K diferente de 0,5, 0,7, 1 e 2 é só ilustrativa.
