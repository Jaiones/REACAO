# Passarela gerada com P-Delta ligada (02/01/2027)

- O gerador de passarela liga a P-Delta, como o de galpão. Antes, sem apoio lateral que desse B₂, todas as barras da passarela da galeria saíam com a pendência ESFORCOS_SEM_2A_ORDEM no memorial.
- O sorteio de passarelas (`LatticePropertyTests.Passarela_sorteada`) fica em 1ª ordem: os perfis sorteados não são dimensionados e algumas Warren sem montantes flambam de verdade no plano (o Motor mediu fator 0,3 a 0,38 na semente 48; a verificação linear já reprovava o banzo a 397–528 %).
- Testes de ligações da passarela passam a usar o modelo do documento, como a tela de ligações: a P-Delta divide barras no modelo dos resultados.
