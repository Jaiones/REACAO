# Benchmarks de validação

Cada teste automático compara o Reação com uma solução conhecida. Livros e normas não ficam no repositório; os testes citam a fonte.

| Teste | Fonte | O que confere |
| --- | --- | --- |
| Viga em balanço com carga na ponta | Gere, cap. 9 | Flecha PL³/3EI, rotação, reação, momento no engaste |
| Viga biapoiada com carga uniforme | Gere, cap. 9 | Reações, M = wL²/8, cortante, rotação no apoio |
| Flecha no meio do vão | Gere, cap. 9 | 5wL⁴/384EI com nó intermediário |
| Viga biengastada com carga uniforme | Martha, cap. 4.4.3 | Momentos wL²/12 e wL²/24 |
| Viga engastada e apoiada | Gere, cap. 10 | Reação 3wL/8, momento wL²/8, máximo 9wL²/128 |
| Carga concentrada em viga biengastada | Martha, cap. 4.4.3 | Momentos Pab²/L² e Pa²b/L² |
| Treliça de dois membros | Hibbeler, 8ª ed., Exemplo 14.3, p. 414–415 | Deslocamentos, esforços nas barras, reações |
| Viga Gerber (rótula interna) | Estática | Momento nulo na rótula, reações |
| Barra axial com mola | Solução fechada | u = P/(EA/L + k) |
| Pórtico com carga lateral | Equilíbrio | Soma das cortantes, antissimetria |
| Peso próprio e carga projetada | Estática | Resultantes e reações |
| Mecanismo e nós coincidentes | Verificação do modelo | Erros detectados antes ou durante o cálculo |

## Próximos benchmarks

- Hibbeler, cap. 15 (vigas) e cap. 16 (pórtico plano) pelo método da rigidez.
- Martha, cap. 6 (exemplos de viga contínua e pórticos simples).
- Silva Castillo (2017), 10 problemas comparados com o Ftool.
