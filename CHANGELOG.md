# Versões do Reação

Registro das versões publicadas. O roteiro está em [docs/roteiro.md](docs/roteiro.md).

## Não publicado (v0.3)

Nada ainda.

## V0.2.0 — Interface e cargas (04/12/2026)

Segunda versão: o Reação ganha **interface gráfica**, **normas de ações e combinações** e um **segundo motor de cálculo** para conferência (OpenSees). Ainda sem dimensionamento.

> **Aviso técnico.** Ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto.

### Interface (`Reacao.App` e `Reacao.Editor`)

- Programa desktop em Avalonia, .NET 10, em PT-BR e EN-US: faixa de abas pelo fluxo de trabalho, painéis acopláveis, temas claro e escuro, busca de comandos (Ctrl+K).
- Abrir e salvar `.reacao`, desfazer e refazer, exemplo de galpão 20 × 18 m embutido (aba Arquivo → Exemplo).
- Vista 3D com os perfis do catálogo extrudados pelas cotas, planta, elevação, cortes, várias vistas e cubo de vista; eixos e níveis com nome.
- Seleção por janela, cruzada e filtro; snap, ortogonal, grade e entrada de coordenadas; criar e editar nós, barras, apoios e cargas; mover, copiar, espelhar, matriz e medir.
- Inspetor do modelo, propriedades com edição em lote, tabelas editáveis, escolha de seção pelo catálogo e cadastro de perfis do usuário.
- Aba Configuração (antes Critérios): dados gerais do projeto, unidades de exibição, norma e nível dos critérios, coeficientes de cada caso e combinações geradas.
- Melhorias da avaliação de 03/12 (ADR 0024): escolha de seção por fabricação, formato e série; carga em barra visual com cor por caso; apoios por botões e apoio personalizado; símbolos de ligação nas pontas das barras; gerador de eixos e níveis.
- Calcular (F5), em segundo plano: deformada, reações e diagramas por caso, combinação ou envoltória, com extremos e sondas; mensagens da verificação e do cálculo apontando os elementos na tela.

### Normas, critérios e cargas (`Reacao.Codes`)

- Norma plugável; natureza, ocorrência e grupos dos casos de carga.
- Geração das combinações da NBR 8681:2025: ELU normal, especial ou de construção e excepcional; ELS quase permanente, frequente e rara.
- γ e ψ da NBR 8681 e cargas de uso, pesos de materiais e componentes da NBR 6120:2019 como dados, cada valor com o item e a tabela de origem (sem texto da norma).
- Imperfeições globais como casos de carga; perfis de critérios em três níveis com aviso de desvio da norma; importação de cargas por CSV; dados do memorial com a origem de cada coeficiente.
- Formato `.reacao` evoluiu da versão 1 à 7 (natureza e grupos, eixos e níveis, orientação do perfil, dados do projeto, motor oficial, tipo do material, descrição do caso, camadas, projeto da barra, placas e panos de carga), com migração automática.
- γg do peso próprio pelo tipo de cada material (aço, moldado no local, pré-moldado, madeira etc.), com a opção do projeto como sobrescrita; sem tipo informado, vale o maior coeficiente, como antes, e nenhum projeto existente muda de número.
- Ajuda em PT-BR e EN-US de cada opção e coeficiente da NBR 8681, em redação própria, para o botão "?".

### Dois motores (`Reacao.OpenSees`)

- Modos Reação, OpenSees e Comparação; o motor oficial fica gravado no projeto.
- O OpenSees é externo (licença da Universidade da Califórnia): o usuário instala o OpenSeesPy, e o Reação gera o script, roda em processo separado, lê os resultados e compara deslocamentos, reações, esforços, modos e flambagem, com tolerância por grandeza.
- Catálogo das diferenças de formulação entre os dois motores, com explicação e 14 referências conferidas.

### Núcleo e catálogo

- Diagnósticos com código, argumentos e elementos citados; cancelamento e progresso nas análises longas; resultado montado a partir de outro motor.
- Correções do motor: análise modal com massa concentrada (de minutos para segundos), mola muito rígida em ligação semirrígida, carga que cita elemento de outro modelo.
- Seções de concreto paramétricas no catálogo (retangular, circular, T, L e I; ADR 0060) e malha de contorno qualquer reaproveitando os nós da borda.
- Contorno real das seções (raios de laminação e de dobra, mesas inclinadas, furos) em todos os 5.258 perfis do catálogo e orientação do perfil gravada na seção; a tela passa a usá-los na próxima versão.

### Entrou depois do fechamento de 03/12 (PRs #66 a #80)

- Interface: deformada em cores, camadas, janela Tipo de barra, materiais do modelo, varredura do Verificar, cargas pela seleção (momentos, recalque, alongamento), placas pela tela, panos de carga e modelo de análise no Calcular (PRs #66, #67, #69, #71, #73, #76, #77, #79).
- Formato `.reacao` versão 7: projeto da barra, disposição da seção, configurações de análise, placas e panos de carga (ADR 0050, PR #72).
- Núcleo: panos de carga e lista de verificações (#70), barras carregadas divididas nos nós (#74), revisão do motor gráfico (#75).
- Catálogo: tipo do material (#68), `Section.Bounds` (#78), concreto vazado e aço de armadura (#80).

### Decisões

ADRs 0015 a 0031 (frentes, escopo do motor congelado, dois motores, .NET 10, trilha de cálculo e apostila, interface), 0040 a 0050 (normas e formatos 2 a 7), 0060 (seções de concreto) e 0080 e 0081 (ponte OpenSees).

### Validação

1.372 testes automáticos (motor 752, catálogo 171, editor 183, interface 144, normas 78, ponte OpenSees 44), mais 62 que rodam quando o OpenSees está instalado. Projeto em .NET 10.

### Ainda não tem

Dimensionamento (aço na v0.4, concreto na frente paralela), apostila do cálculo (ADR 0019), vento (v0.5) e assistente de IA (v0.3). A redução de cargas variáveis em pilares e fundações fica para a v0.4. O programa ainda não foi testado em uso real no Windows e no macOS.

## V0.1.0 — Núcleo de cálculo (01/12/2026)

Primeira versão: o núcleo de cálculo, sem interface. Para usar, é preciso programar em C# (.NET 8).

> **Aviso técnico.** Ferramenta em desenvolvimento, de caráter educacional. Os resultados devem ser verificados por profissional legalmente habilitado antes de qualquer uso em projeto.

### O que tem

- **Modelo único 3D:** barras (pórtico e treliça, Timoshenko, liberações, ligações semirrígidas, trechos rígidos, seção variável, só tração ou só compressão, cabos), cascas planas (quadrilátero MITC4 e triângulo) e sólidos (hexaedro e tetraedros). O plano XZ é um caso particular.
- **Apoios e restrições:** fixos, molas, inclinados, recalques, base elástica (com descolamento), diafragma rígido, igualdade de graus de liberdade e corpo rígido.
- **Cargas:** nodais, na barra (uniforme, trapezoidal, parcial, concentrada, momentos), temperatura, deformação imposta, peso próprio, cargas em casca e em sólido, protensão por cargas equivalentes e cargas móveis.
- **Análises:** linear, P-Delta, flambagem, modal, espectro de resposta, histórico no tempo (linear e não linear), regime harmônico, grandes deslocamentos, rótulas plásticas, fibras, cascas em camadas, ligações não lineares, construção em etapas, fluência e retração.
- **Combinações e envoltórias, cortes de esforços, linhas e superfícies de influência.**
- **Catálogo:** 5.258 perfis brasileiros e internacionais cadastrados só por formato e cotas, com as propriedades calculadas; aços e concretos C20 a C90.
- **Arquivo `.reacao`** (JSON versionado), verificação do modelo e conferência de equilíbrio em todo cálculo.

### Validação

819 testes automáticos e cerca de 300 casos publicados (AFNOR, SAP2000, GRAITEC, McKenzie, Martha, Hibbeler, Farshad, Pfeil, Logan, Cook e Ftool). Lista em `docs/benchmarks.md`; limitações em `docs/limitacoes.md`.

### O que não tem

Interface gráfica, normas (combinações da NBR 8681, NBR 6120, 6123 etc.) e dimensionamento. Ficam para a v0.2 em diante (`docs/roteiro.md`).
