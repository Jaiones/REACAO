# ADR 0160 — Frente de ligações: projeto e modelo da ligação

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-19
- Frente: ligações (v0.8, roteiro 8.x)

## Contexto

A v0.8 monta ligações de aço completas e devolve a rigidez ao modelo. As verificações por componente (parafuso,
solda, pressão de contato, rasgamento, efeito alavanca) já estão em `Reacao.Codes` (ADR 0055) e recebem a geometria e
os esforços de um componente. Falta quem descreva uma ligação inteira, distribua os esforços entre os componentes e
chame essas verificações. Também falta gravar a ligação no arquivo (8.1), que é trabalho da frente Formato.

## Decisão

1. **Projeto novo `Reacao.Connections`**, que depende de `Reacao.Core`, `Reacao.Codes` e `Reacao.Catalogs`. Nenhum
   deles depende dele. Sem interface. O desenho 3D da ligação (8.4) fica no App.
2. **Modelo da ligação em memória (`Reacao.Connections.Model`)**, com um registro por tipo:
   - `ShearPlateConnection`: chapa de cisalhamento soldada no apoio e parafusada na alma da viga;
   - `DoubleAngleConnection`: duas cantoneiras de alma, parafusadas na viga e no apoio;
   - `EndPlateConnection`: chapa de extremidade soldada na viga e parafusada no apoio.
   As partes são registros comuns: `ConnectionPlate`, `AngleCleat`, `BoltGroup` e `FilletWeld`. Toda ligação diz a
   barra que apoia, a barra apoiada, a face do apoio (mesa ou alma do pilar, alma da viga) e o nó.
3. **Só números e nomes, sem tipos do `Reacao.Codes`.** O aço vai pelo nome do catálogo (`SteelGrades.Find`), o
   parafuso pelo nome do material de 6.3 (`ConnectionMaterials`). Assim o formato 18 (8.1) pode levar estes registros
   ao `Reacao.Core` sem mudança, e o `Reacao.Connections` passa a usá-los de lá.
4. **Unidades do núcleo:** m, kN e kN/m². Furos padrão (Tabela 14); furos alargados e alongados ficam para depois.
5. **Verificação montada (8.2a em diante) em classes por tipo**, que recebem a ligação, as dimensões das barras e os
   esforços na ligação, e devolvem a lista de verificações com a trilha (ADR 0019), cada uma citando o item da NBR
   8800:2024. Cada tipo entra com teste de exemplo de livro.
6. **Numeração:** ADRs 0160 a 0169.

## Consequências

- A ligação existe só em memória até o formato 18; a frente Formato combina o arquivo com esta frente.
- A rigidez de volta ao modelo (8.3) usa a classificação de 6.1.2, que já está em `Nbr8800Connections.Classify`.
- Emendas (8.2b) e bases de pilar (8.2c, sobre `Nbr8800ColumnBase`) entram como tipos novos do mesmo modelo.

## Revisão de 19/12/2026: módulo auxiliar no jeito do CYPE Connect

O João pediu que as ligações sigam a forma de trabalho do CYPE Connect, como inspiração, sem copiar marca nem visual.
Também pediu que fiquem num módulo auxiliar separado, que abre em janela própria, com configurações e ferramentas de
modelagem só da ligação. O que o CYPE Connect faz, pelo que a CYPE publica:

- Cria a ligação escolhendo as barras que chegam a um nó. Também pode gerar e agrupar as ligações do modelo inteiro.
- Os esforços vêm das combinações do modelo, ou são digitados.
- A ligação é montada em 3D sobre os perfis, com peças e operações: chapas, enrijecedores, parafusos, chumbadores,
  soldas e cortes. As peças são posicionadas nos eixos locais das barras.
- A ligação é calculada por elementos finitos, com o OpenSees, e verificada pela norma.
- Mostra o aproveitamento de cada peça em cores, tensões e deformações, e a rigidez à rotação. Gera o memorial.

Decisões que mudam ou se somam às de cima:

7. **Módulo auxiliar em janela própria.** "Ligações" abre numa janela separada do aplicativo, a partir de um nó ou
   de uma seleção de barras. A janela tem vista 3D, a lista de peças e operações, as configurações da ligação (norma,
   coeficientes, limites) e as abas Modelo, Cálculo e Memorial. Fecha sem mexer no resto do modelo. A janela fica
   em `src/Reacao.App/Modules/Ligacoes/`, no molde dos módulos auxiliares que a Interface A define numa ADR da faixa
   0100–0109. A Interface A faz a janela, os comandos e a vista 3D (`ModelViewport`/`FrameBuilder`). Esta frente faz o
   modelo de operações e a API que a janela chama: gerar as peças como polígonos 3D em metros, com o número da peça,
   aplicar e desfazer operações, e verificar. O cálculo continua no `Reacao.Connections`, sem interface. Textos em
   `Strings/ligacoes.*.json`.
8. **Ligação genérica por peças e operações.** O modelo passa a descrever a ligação como os trechos das barras que
   chegam ao nó, mais uma lista ordenada de operações:
   - peças: chapa (contorno poligonal), enrijecedor e cantoneira;
   - fixações: grupo de parafusos (linhas e colunas, ou coordenadas), chumbador e solda (filete ou penetração entre
     duas peças);
   - cortes: corte reto da barra, recorte de mesa e furo.
   Cada operação se posiciona nos eixos locais de uma barra ou de uma peça já criada. A chapa de cisalhamento, as
   cantoneiras de alma e a chapa de extremidade (decisão 2) viram modelos prontos, que geram essas operações e ainda
   podem ser editados peça a peça. O arquivo muda num formato novo, combinado com a frente Formato.
9. **Dois níveis de cálculo.**
   - Método dos componentes da NBR 8800:2024 (o que já existe): rápido, para os modelos prontos, com a trilha item por
     item.
   - Elementos finitos da ligação, pela ponte OpenSees que o Reação já tem (ADRs 0082–0089): chapas e almas em casca,
     parafusos como molas, soldas e contato. Sai o aproveitamento de cada peça e a rigidez à rotação, que volta ao
     modelo (8.3).
   O limite de deformação plástica das chapas é uma configuração da ligação, a decidir numa ADR própria.
10. **Esforços de todas as combinações últimas** nas pontas das barras que chegam ao nó, ou digitados na janela.
11. **Sem pranchas de fabricação** (regra fixa do projeto): sai o memorial, não o desenho de oficina nem arquivos de
    corte.

## Roteiro revisto

- 8.2a parte 2: chapa de cisalhamento e chapa de extremidade pelo método dos componentes.
- 8.5: modelo genérico de peças e operações (formato novo), com os modelos prontos gerando as operações.
- 8.4: janela "Ligações" (com a Interface A): vista 3D, lista de operações, configurações, esforços e resultados.
- 8.6: elementos finitos da ligação pela ponte OpenSees, com aproveitamento por peça.
- 8.3: rigidez da ligação de volta ao modelo, pelo 8.6 ou pela classificação de 6.1.2.
- 8.2b e 8.2c: emendas e bases como modelos prontos.
