# ADR 0049 — Formato `.reacao` versão 6: tipo do material, descrição do caso, camadas e ajuda das normas

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-03
- Frente: normas, critérios e cargas (dona do formato, ADR 0015), a pedido da interface (avaliação do João de 03/12)
- Relacionadas: ADR 0042 (combinações), ADR 0045 (critérios e memorial), ADR 0046 a 0048 (formatos 3 a 5)

## Contexto

A interface trouxe três pedidos da avaliação do João:

1. A opção "Material da estrutura, para o peso próprio" vale para o projeto inteiro, mas um modelo pode misturar aço e concreto. Proposta: o γg do peso próprio sai do material de cada barra ou casca, e a opção do projeto vira só sobrescrita.
2. O botão "?" da tela de critérios precisa de um texto curto, em PT e EN, para cada opção e cada coeficiente: o que define, o que muda no cálculo e o item da norma. O texto é parafraseado, nunca copiado da ABNT.
3. Formato 6, com quatro itens:
   - a) descrição livre do caso;
   - b) camadas;
   - c) disposição da seção por barra;
   - d) configurações de análise além do motor.

## Decisões

1. **Tipo do material no núcleo.**
   - `Material` ganha `Kind` (`MaterialKind`): `Steel`, `CastInPlaceConcrete`, `PrecastConcrete`, `Timber`, `Aluminum`, `Masonry`, `Other` ou `Unspecified`. O padrão é `Unspecified`.
   - O tipo não muda a rigidez, o peso nem a massa; só serve às normas.
   - É uma propriedade `init` do registro: material com outro tipo é outro material.
2. **γg do peso próprio pelo material, com a opção do projeto como sobrescrita.**
   - A opção `estrutura` ganha o valor `pelo-material`, que passa a ser o padrão. Os valores `metalica`, `pre-moldada-ou-madeira` e `moldada-no-local` continuam e impõem a linha ao modelo inteiro.
   - O antigo padrão `nao-informada` dos arquivos até o formato 5 é aceito e lido como `pelo-material`.
   - Pelo material, a linha da Tabela 1 (NBR 8681:2025, 5.1.4.1) sai do tipo dos materiais das barras, cascas e sólidos com peso específico maior que zero:

     | Tipo do material | Linha da Tabela 1 |
     | --- | --- |
     | Aço, alumínio | estrutura metálica |
     | Pré-moldado, madeira | pré-moldada ou de madeira |
     | Moldado no local | moldada no local |
     | Alvenaria | elementos construtivos em geral |
3. **Modelo misto: o maior coeficiente, com observação.**
   - O solver gera o peso próprio como um caso só, sem separar por material. Por isso um coeficiente por elemento exigiria mudar o solver.
   - Com tipos diferentes, vale a linha de maior γg desfavorável, com a observação `PP_MATERIAIS_MISTOS`. A observação diz como separar: um caso permanente por material, com a classe dele.
   - Elemento com peso e sem tipo leva à linha de maior coeficiente (elementos construtivos em geral), com `PP_SEM_TIPO`. É o mesmo resultado do antigo `nao-informada`, então nenhum projeto existente muda de número.
   - Proposta para o motor (issue a abrir): peso próprio separado por material. Com ela, o Reação pode gerar um caso de peso próprio por tipo e aplicar o γg certo a cada um.
4. **Ajuda das normas como dado.**
   - `HelpText(Pt, En, Source)` fica em `CriteriaOption.Help` e em `Coefficient.Help`. Este só é preenchido nos descritores de `OverridableCoefficients`; os coeficientes das combinações saem sem ajuda.
   - Os textos ficam no JSON da norma (seção `ajuda`). Cada opção tem PT, EN e item. Os coeficientes usam um modelo de texto por tipo (γg, γq, ψ0, ψ1, ψ2), preenchido com a descrição da linha da tabela.
   - As linhas das Tabelas 1 a 6 e as classes excepcionais ganham `descricaoEn`, exposta em `ActionClass.DescriptionEn`.
   - Só o limite de combinações, que é do programa, fica sem item da norma.
   - Os textos são redação própria. O teste confere que existem nos dois idiomas e citam o item; não confere o conteúdo.
5. **Formato 6.**
   - **Tipo do material:** gravado como `"kind": "Steel"` e omitido quando não informado. Arquivo sem tipos fica igual, mudando só o número do formato.
   - **Descrição do caso:** `LoadCase.Description` é texto livre, gravado só quando escrito. Vai para a tela e para `MemorialCase.Description`.
   - **Camadas:**
     - Ficam em `StructuralModel.Layers`, cada uma com nome único (sem diferenciar maiúsculas), cor `#RRGGBB` (padrão `#808080`) e visibilidade.
     - A ligação de cada nó, barra, casca e apoio fica em `LayerAssignments`, à parte das entidades. O apoio é indicado pelo id do nó apoiado.
     - No arquivo, cada camada leva as listas de ids; cor padrão e visível são omitidas.
     - Ids que não existem mais saem na gravação. Apagar uma camada tira os objetos dela.
     - O solver ignora as camadas.
   - **Migração da versão 5:** sem tipos, descrições nem camadas. Se algum caso tem peso próprio, uma nota pede para informar o tipo dos materiais.
6. **Ponte do editor.**
   - `ModelDocument` recebe `Layers` e `LayerAssignments`, e `LoadCaseEntry` recebe `Description`. O `ModelBridge` leva tudo nos dois sentidos.
   - Material e camada são registros e passam inteiros.
   - A camada fica fora da entidade porque o editor recria nós e barras ao mover. Se ficasse na entidade, cada edição tiraria o objeto da camada.
   - `CoreShapeGuardTests` trava as formas de `Material`, `Layer`, `LoadCase` e do modelo.
   - Um teste cobre a ida e volta e a sequência editar, salvar, desfazer e salvar.
7. **Ficam para o formato 7** os itens 3c e 3d, para não gravar no arquivo dados que o motor ainda não sabe usar:
   - **3c, disposição da seção.** O ponto de inserção (1 a 9) precisa das dimensões externas da seção, que hoje só o catálogo tem (`Outline`); a `Section` do núcleo não as guarda. Além disso, "considerar no cálculo" precisa decidir como inserção e deslocamentos se somam aos `OffsetAtStart/End` que o motor já lê.
   - **3d, configurações de análise.** Falta a lista de parâmetros do motor. O que se vê hoje no código:
     - o P-Delta aceita tolerância, mas o número de iterações é fixo em 50;
     - não há discretização de barras;
     - o modal aceita modos, massa consistente ou concentrada, massa do material, massas nodais e origem das massas por casos e fatores;
     - a flambagem aceita caso e número de modos;
     - os casos são referidos pelo objeto, e os nomes não são únicos, então o arquivo precisa de outra referência estável.

## Consequências

- Um programa anterior recusa arquivos da versão 6 (regra da ADR 0009).
- O exemplo embutido `galpao-20x18.reacao` foi regravado no formato 6; só o número do formato mudou.
- Pendências fora desta frente:
  - **Catálogo:** o `CoreAdapters.ToCoreMaterial` do `Reacao.Catalogs` deve preencher o tipo (aço → `Steel`; concreto → `CastInPlaceConcrete`, que o usuário troca para pré-moldado). Até lá, materiais do catálogo saem sem tipo e o peso próprio fica como antes. Vai em PR próprio, pela regra da frente.
  - **Interface:**
    - comandos de edição para tipo do material, descrição do caso e camadas;
    - limpar as ligações de camada ao apagar objetos no editor, porque um nó novo com o número de um apagado herdaria a camada até a gravação;
    - mostrar a ajuda pelo botão "?".
  - **Motor:**
    - peso próprio por material;
    - a lista de parâmetros para o 3d.
