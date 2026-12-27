# ADR 0278 — Formato 55: fator da rigidez à torção da laje

- Status: aceita
- Data: 26/12/2026
- Frente: Concreto, com o acordo do coordenador (a frente Formato estava parada)

## Contexto

O concreto fissurado perde rigidez à torção antes de perder à flexão, e os programas de grelha deixam o usuário reduzir a da laje. No Reação só a nervurada em duas direções tinha esse ajuste, pela geometria dela. A maciça usava sempre a torção de placa inteira, sem opção.

## Decisão

- `Plate.TwistFactor` (`plates[].twistFactor`): entre 0 (exclusive) e 1, padrão 1, omitido quando vale 1. Multiplica só o termo de Mxy da casca, além do `stiffnessFactor`.
- O cálculo usa o `ShellModifiers.Twist`, que já existia. Não vale na laje de nervuras em barras nem na nervurada em duas direções, que já tem a torção dela; as regiões maciças da nervurada usam o fator.
- A janela Concreto > Configurações > Análise grava o mesmo fator em todas as lajes de concreto, e a laje nova herda o das existentes.
- **O padrão fica em 1.** Nas duas lajes publicadas com flecha medida na obra, nenhum fator serve às duas: com 0,6, a L14 vai de 2,5 para 3,0 cm (medida 3,5) e a L3 de 6,2 para 9,1 cm (medida 5,0). Ver `docs/validacao.md`, sexta rodada.

## Consequências

- Arquivo antigo abre com 1 e o resultado não muda.
- O IFC analítico leva o fator. O CSV e o DXF não levam lajes ou não levam o campo. A ponte do OpenSees recusa a casca com torção reduzida, como já fazia.
- Elemento triangular prende a torção e quase não sente o fator: o cálculo avisa.
