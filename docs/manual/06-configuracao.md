# 6. Configuração do projeto

A aba **Configuração** reúne o que vale para o projeto inteiro.

## Dados do projeto

Obra, cliente, local, responsável técnico, revisão e as normas adotadas. Vão para o cabeçalho do memorial.

![Dados do projeto](imagens/criterios-gerais.png)

## Ações e combinações

- **Ações e combinações**: norma (NBR 8681), coeficientes γ e ψ de cada caso e as opções da norma.
- **Equações**: as equações das combinações e as combinações geradas, com a origem de cada coeficiente.
- **Conferir critérios**: compara os critérios com a norma e lista erros e desvios no painel Mensagens.

![Ações e combinações](imagens/criterios-acoes.png)
![Equações](imagens/criterios-equacoes.png)

## Unidades, motor e cálculo

- **Unidades**: kN, tf ou kgf; m, cm ou mm. Só muda a exibição: o núcleo calcula em kN e m.
- **Motor e cálculo**: **Modelo** (espacial ou pórtico plano XZ), motor oficial (Reação ou OpenSees), P-Delta, modal e
  flambagem. Um pórtico desenhado todo no plano XZ precisa do modelo plano: no espacial ele não tem rigidez fora do
  plano, e o Verificar avisa.
  **Efeito construtivo** aplica a carga permanente pavimento a pavimento, como a obra sobe. Com P-Delta, a
  diferença para a carga de uma vez entra em 1ª ordem.
  **Nó viga–pilar (concreto)** tem duas opções, desligadas por padrão. O trecho rígido deixa a viga rígida dentro do pilar
  e diminui a flecha e o momento. A faixa efetiva, para a viga que chega na direção fina de um pilar alongado, conta só com
  a parte do pilar que trabalha com ela e aumenta o momento no vão.

## Biblioteca e materiais

- **Biblioteca**: perfis por fabricação, formato e série, com desenho e propriedades. Cadastre aqui os seus perfis.
- **Material**: aços e concretos com as propriedades.
- **Concreto**: configurações da NBR 6118, separadas das do aço.

![Biblioteca de perfis](imagens/configuracao-biblioteca.png)
![Materiais do modelo](imagens/materiais-do-modelo.png)
