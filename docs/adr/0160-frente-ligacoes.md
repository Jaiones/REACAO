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
