# Convenções do Reação

Estas convenções valem para todo o código. Elas seguem o livro *Métodos Básicos da Análise de Estruturas* (Luiz Fernando Martha, PUC-Rio), o mesmo autor do Ftool e do LESM.

## Unidades

- O núcleo de cálculo **não converte unidades**. Use um sistema consistente.
- Padrão do projeto e dos testes: **kN e m** (E em kN/m², I em m⁴, γ em kN/m³, momentos em kN·m).
- A conversão para unidades de exibição será responsabilidade da interface (v0.2).

## Eixos globais (modelo plano, v0.1)

- X horizontal, positivo para a direita.
- Y vertical, positivo para cima. A gravidade atua em −Y.
- Rotações e momentos: positivos no sentido anti-horário.
- Graus de liberdade por nó: Ux, Uy, Rz.

> No modelo espacial (versões futuras), Z passará a ser o eixo vertical. O plano XY do modelo plano corresponde ao plano XZ do modelo espacial.

## Eixos locais da barra

- x local: do nó inicial (I) para o nó final (J).
- y local: x local girado 90° no sentido anti-horário.

## Eixos da seção transversal (catálogo)

- x horizontal e y vertical, passando pelo centroide, como nos catálogos de perfis: num perfil I em pé, X-X é o eixo de maior inércia.
- No modelo plano, a barra flete em torno do eixo x da seção por padrão; para deitar o perfil, converta com `BendingAxis.Y`.
- Ângulo dos eixos principais medido do eixo x, positivo no sentido anti-horário.
- Seções paramétricas saem na unidade das dimensões informadas. Os perfis de catálogo guardam as cotas em milímetros e calculam as propriedades em metros.

## Esforços de extremidade (convenção do método da rigidez)

Forças positivas no sentido dos eixos locais e momentos positivos no sentido anti-horário, atuando **sobre a barra**. Ordem: Ni, Vi, Mi, Nj, Vj, Mj.

## Esforços internos (convenção de engenharia, Martha apêndice A)

- Normal N: positivo = tração.
- Cortante V: obtido pelo equilíbrio do trecho entre o nó inicial e a seção, positivo no sentido +y local na face da esquerda.
- Momento M: positivo quando traciona a face do lado −y local. Numa viga horizontal desenhada da esquerda para a direita, momento positivo traciona a face de baixo.

## Reações

Força que o apoio exerce sobre a estrutura, nos eixos globais. Molas entram como reação (−k·u).

## Rótulas

As rótulas ficam sempre nas **extremidades das barras** (liberação de momento), nunca no nó. Um nó ligado só a extremidades rotuladas tem a rotação travada automaticamente, e o resultado registra isso nas observações.
