# ADR 0060 — Seções de concreto paramétricas no catálogo

- **Situação:** proposta (aguarda a revisão do João)
- **Data:** 2026-12-03
- **Decisor:** João Ribeiro
- **Frente:** catálogo, antecipando a parte geométrica da etapa C1 da frente de concreto, a pedido da interface

## Contexto

A nova escolha de seção da interface separa por fabricação (laminado, soldado, formado a frio, concreto) e depois por formato, com o desenho do perfil (ADR 0014). A fabricação `Concrete` já existia no enum, mas sem nenhum formato: a interface teria de mostrar o concreto como "previsto" até a etapa C1.

As seções de concreto não vêm em séries de fabricante. O usuário escolhe o formato e digita as cotas. O catálogo, porém, já sabe calcular as propriedades de qualquer contorno pelas cotas, que é tudo o que o modelo de barras precisa da seção bruta.

## Decisão

1. **Cinco formatos de concreto** em `ProfileShape`: `ConcreteRectangle` (b, h), `ConcreteCircle` (d), `ConcreteTee` (bw, h, bf, hf), `ConcreteL` (bw, h, bf, hf; mesa para a direita da alma) e `ConcreteI` (bw, h, bfs, hfs, bfi, hfi). Cotas em milímetros, como no resto do catálogo. A seção é a bruta, com cantos vivos: área, centroide, inércias, produto de inércia, módulos elásticos e plásticos e contorno para o desenho. T, L e I usam a classe `FlangedConcreteSection`.
2. **Torção** pela decomposição em retângulos de Saint-Venant, valendo a maior das duas decomposições usuais (alma inteira mais os balanços, ou mesas inteiras mais a alma entre elas). Sem centro de cisalhamento nem constante de empenamento, desprezáveis numa seção cheia.
3. **Massa linear** com o concreto armado, 2.500 kg/m³ (ABNT NBR 6118:2023, item 8.2.2): `CatalogProfile.Density` passa a depender do formato.
4. **Paramétricos na biblioteca.** `LibraryShape` ganha `Parametric` (`ParametricShape`: chave, formato, fabricação, rótulo e lista de cotas com descrição). O grupo Concreto da `ProfileLibrary` lista os cinco formatos mesmo sem série; a tela pede as cotas e chama `Parametric.Create`. Os formatos de aço seguem como antes (`Parametric` nulo). `MissingShapes` não acusa os paramétricos.
5. **Designação gerada pelas cotas, em centímetros:** `Ret 20x50`, `Cir Ø40`, `T 20x60 mesa 80x12`, `L 20x60 mesa 50x12`, `I 20x100 mesas 60x15 40x20`. `ConcreteSections.TryParse` lê a designação de volta, e `ProfileCatalogs.FindAll` cai nela quando o nome não está em nenhum catálogo. Assim o documento guarda só o nome da seção, como faz com os perfis, e o desenho em perfil real encontra a forma. `Section.Profile` fica nulo, como já previsto para seção paramétrica.
6. **Catálogos com concreto:** os formatos também têm chave no JSON (`concreto-retangular`, `concreto-circular`, `concreto-T`, `concreto-L`, `concreto-I`), com fabricação Concreto por padrão. Um catálogo de vigas pré-moldadas, do usuário ou de fabricante, entra como série desse formato.

## Fora desta decisão (etapa C1 e seguintes)

Armadura, seção homogeneizada, estádios I e II, inércia fissurada, mísulas, seções vazadas e critérios da NBR 6118. O material concreto já está no catálogo (`Concrete.FromFck`, ADR 0013) e a ponte para o núcleo usa o módulo secante.

## Consequências

- A interface mostra o concreto já funcionando, com os cinco formatos e o desenho pelo contorno (`SectionProperties.Contour`).
- Para o desenho em perfil real, o `ProfileOutline.FromCatalog` do editor precisa de um caso para os formatos de concreto, ou usar `Properties.Contour`, que já vem pronto. Fica com a frente de interface.
- O cadastro de perfis do usuário (ADR 0022) pode oferecer os formatos de concreto pela mesma lista de cotas.
- A frente de concreto parte destas seções na C1 e numera as próximas ADRs a partir da 0061.

## Acréscimo de 04/12/2026 (catálogo, preparando a C1)

- Dois formatos vazados: `ConcreteHollowRectangle` (b, h, t; `Ret 60x120 vazada 15`) e `ConcreteHollowCircle` (d, t; `Cir Ø80 vazada 15`), pelas seções de tubo já existentes, com chaves `concreto-retangular-vazada` e `concreto-circular-vazada`.
- Aço de armadura: `ReinforcingSteel` e `ReinforcingSteels` (CA-25, CA-50, CA-60), só dados do material; γs, fyd e diagramas ficam com a frente de concreto.
- Mísulas não entram aqui: são seção variável ao longo da barra e dependem de decisão do motor.
