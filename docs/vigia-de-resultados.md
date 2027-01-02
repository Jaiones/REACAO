# Vigia de resultados

Os testes de livro dizem se uma conta está certa. Esta passada diz se um PR mudou o resultado de um projeto inteiro: o aproveitamento de cada verificação de cada barra, ligação, fundação, laje e punção, e a situação da peça (atende, atende com pendência, não atende, não verificado).

Ela acusa:

- a peça que muda de situação, como "atende" que vira "não atende";
- o número que passa de 1, para mais ou para menos;
- o número que muda mais de 5 % (e mais de 0,02), inclusive verificação que aparece ou some. Nas lajes entram também as áreas de aço.

## No PR

O CI calcula três modelos com o programa de antes e com o do PR: os dois galpões de exemplo e um sobrado inventado de concreto, com sapatas de divisa, vigas alavanca, lajes maciças e treliçadas e 2ª ordem. Se algo muda, a parte "galeria" falha e mostra a lista. Mudança de propósito: escreva na descrição do PR uma seção `## Resultados` com o que mudou e por quê, e repita a parte que falhou.

## Com modelos de fora do repositório

Modelo de cliente não entra no repositório. Para conferir uma mudança com ele, antes de abrir o PR:

```bash
scripts/resultados.sh origin/main pasta-com-os-modelos
```

O primeiro argumento é qualquer commit: com o de ontem, a lista mostra o que mudou desde ontem. Para achar o PR responsável, repita com o commit logo antes dele (`<commit do merge>^`). A pasta é copiada, e os arquivos dela ficam como estavam.

## O que fica de fora

Laje protendida, parede de concreto, incêndio e vibração não têm aproveitamento na passada, e os três modelos do CI não têm punção, ligação de barra de madeira nem bloco sobre estacas. O desenho das barras não é comparado, só as verificações.
