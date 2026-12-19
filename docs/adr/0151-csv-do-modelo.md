# ADR 0151 — CSV do modelo e dos resultados (ida e volta)

- Situação: aceita
- Data: 2026-12-19
- Frente: Interop (6.3), feita pela frente IA

## Contexto

O roteiro 6.3 pede nós, barras, cargas e resultados em CSV, ida e volta, seguindo a tabela de cargas (ADR 0043). O
aplicativo já exporta resultados em CSV (5.4f) e importa cargas, mas não há modelo em planilha, nem leitura dos
resultados.

## Decisão

1. **Um arquivo, várias tabelas.** Cada tabela começa numa linha `# título` seguida do cabeçalho, como o CSV de
   resultados: materiais, seções, nós, barras, apoios e cargas. Ponto e vírgula, decimal com vírgula, unidades do núcleo.
2. **Cargas pela tabela do `LoadTableCsv`.** `LoadTableCsv.Export` escreve o que `Import` lê; carga nodal e recalque
   com várias componentes viram uma linha por componente.
3. **Seção pelas propriedades.** A seção vai com área, inércias, torção e áreas de cisalhamento, e o material com E, G,
   peso, dilatação e densidade. Assim o arquivo se basta. Quem lê pode trocar seção e material pelo nome (o catálogo).
4. **Leitura monta modelo novo e é tudo ou nada.** `ModelCsv.Read` devolve o modelo ou os erros com a linha. Juntar a
   um modelo aberto, com desfazer, é da Interface.
5. **Resultados: leitura das tabelas exportadas.** `ResultTableCsv.Read` lê deslocamentos, reações e esforços no
   formato da exportação, para conferir ou comparar com outro programa.
6. Tudo em `Reacao.Core/IO/Csv`, sem dependência nova.

## Consequências

- O CSV leva só o fio (limitações em `docs/limitacoes.md`); o `.reacao` continua sendo o arquivo completo.
- Os menus Importar/Exportar ficam para a Interface.
