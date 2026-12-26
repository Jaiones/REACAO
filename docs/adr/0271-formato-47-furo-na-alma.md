# ADR 0271 — Formato 47: furos na alma da barra

- Status: aceita
- Data: 25/12/2026
- Frente: Formato (pedido do coordenador; campos combinados com as frentes Concreto e Normas)

## Contexto

Vigas de concreto e de aço recebem furos na alma para passar tubulações. A verificação do concreto (NBR 6118:2023,
13.2.5.1, `BeamHole`) e a da viga de aço com abertura (AISC Design Guide 2, SCI P355) precisavam da posição e das
medidas do furo, mas o modelo não as guardava: só havia a calculadora avulsa.

## Decisão

`Member.WebOpenings`, lista de `MemberWebOpening`, gravada como `members[].webOpenings` só quando não está vazia. Medidas em m:

- `position`: distância do início da barra deformável ao centro do furo (como `SectionStations`);
- `offset`: centro do furo em relação ao eixo, no z local (positivo para cima na viga em pé);
- `width` ao longo da barra e `height` na altura da seção; `shape` `Circle` (largura = altura = diâmetro) ou `Rectangle`;
- `cornerRadius` (opcional, só no retângulo; 0 = canto vivo, omitido);
- `reinforcement` (opcional): barras chatas acima e abaixo do furo com `width`, `thickness`, `extension` além da
  borda de cada lado e `bothSides`.

O furo atravessa a alma (na viga de concreto, na direção da largura). Não muda rigidez nem peso na análise.

A leitura recusa medida que não seja positiva, furo redondo com largura diferente da altura, raio maior que metade da menor
medida, furo fora da barra e, quando a seção tem limites (`Section.Bounds`), furo mais alto que a seção. A distância do furo
às mesas depende do perfil e fica com a verificação.

Dividir a barra (pelas placas, pelos nós ou no cálculo) leva cada furo ao trecho onde está o centro dele, com a posição
medida no trecho. Compartilhar propriedades num grupo não leva os furos: eles são da posição em cada barra.

## Consequências

- Enquanto a norma da barra não verifica o furo, a barra que atende sai com a pendência `FURO_NA_ALMA_NAO_VERIFICADO`
  (`PendingChecks`, posta no percurso comum das fachadas), e não "atende" limpo. A fachada que passar a verificar o furo
  dá à verificação um código começado por `FURO`, e a pendência some sozinha.
- Concreto liga o `BeamHole` à verificação da viga; Normas faz a viga de aço com abertura.
- IFC analítico leva os furos em `Pset_ReacaoMember.WebOpenings` (só para a volta ao Reação); IFC físico corta a alma com
  `IfcOpeningElement`. CSV e DXF não levam o campo.
- A tela para desenhar o furo fica com a Interface A.
