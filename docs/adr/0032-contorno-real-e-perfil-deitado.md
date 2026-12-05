# ADR 0032 — Contorno real das seções e perfil deitado na tela

- Situação: aceita
- Data: 04/12/2026
- Frente: Interface (Reacao.Editor)
- Relacionadas: ADR 0020, ADR 0046 (formato 3: eixo no y local e perfil de catálogo), ADR 0050 (formato 7: `Section.Bounds`), ADR 0060 (seções de concreto paramétricas), issue #25

## Contexto

As vistas desenhavam o perfil em perfil real a partir das cotas do catálogo, num contorno simplificado:

- sem raios de laminação ou de dobra;
- mesas inclinadas como paralelas;
- o trilho como um I;
- sempre em pé, embora o `Section` do núcleo já guarde o eixo no y local (formato 3).

O catálogo passou a dar o contorno real (`SectionProperties.Contour`, PR #52) para os perfis de catálogo e para as seções de concreto paramétricas (#80). Também passou a gravar o retângulo envolvente em `Section.Bounds` (#78), com um sentido de giro escolhido para o perfil deitado.

## Decisão

1. **Contorno real.** `ProfileOutline.FromCatalog` usa o `Properties.Contour` do perfil quando ele existe, com arcos discretizados e furos. Sem o contorno real, o desenho volta a ser montado pelas cotas, como antes (perfis do usuário sem contorno).

   A busca continua pelo nome da seção (`ProfileCatalogs.FindAll`, que também acha as seções de concreto paramétricas pela designação).
2. **Perfil deitado no mesmo giro do catálogo.** Com `Section.AxisOnLocalY = Y`, o contorno é girado de (u, v) para (−v, u): o x da seção vai no z local e o y da seção no −y local. É o giro que o catálogo usa no `Section.Bounds`, anotado em `docs/limitacoes.md`, "Disposição da seção".

   O cache do contorno distingue em pé e deitado.
3. **Seções sem catálogo** (digitadas) continuam como linha.

## Consequências

- Nenhuma mudança no núcleo, no catálogo ou nas normas.
- O desenho fica igual ao contorno de onde saem as propriedades. A área do contorno desenhado é a área do catálogo.
- O número de faces por barra cresce com os raios discretizados. Para os modelos de algumas centenas de barras isso não pesa; a limitação do desenho só em Skia continua valendo.
- A tela ainda não deixa escolher o perfil deitado: ele vem do arquivo ou de outra frente. A disposição da seção (ponto de inserção, deslocamentos) também ainda não muda o desenho.
- Testes em `RealContourTests` (Editor):
  - a envolvente do contorno desenhado é igual ao `Section.Bounds` do catálogo, em pé e deitado, para W, U, cantoneira, T e caixão de concreto paramétricos;
  - o contorno real tem raios e furos, com a área do catálogo;
  - o U deitado leva a alma para baixo;
  - seção digitada fica sem contorno.
- Captura sem tela com terças em U deitadas: `docs/interface/contorno-real-e-deitado.png`.
