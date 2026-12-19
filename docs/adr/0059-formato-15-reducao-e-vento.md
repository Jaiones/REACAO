# ADR 0059 — Formato 15: uso dos pisos na redução da NBR 6120 e dados do vento

- Situação: rascunho (sem código; espera o pedido do Vento para o 5.1c)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`)

## Contexto

O consolidador reservou o formato 15 para dois pedidos, num PR só:

1. **Redução de cargas da NBR 6120 (4.1c).** A tela guarda o uso de cada piso (`FloorUse`: uso e redutível) só na
   memória, pela cota do piso. Fechar e abrir o arquivo perde a escolha.
2. **Vento (5.1c).** Gerar os casos de vento sobre os panos pede os parâmetros da NBR 6123 do projeto e, em cada caso
   gerado, de onde ele veio, para refazer os casos sem apagar os do usuário.

## Decisão proposta

1. **`loadReduction.floors`**: lista de `{ elevation, use, reducible }`, em ordem decrescente de cota.
   - `use` é o código estável da linha da Tabela 10 (`UseLoad.Id`) ou um texto livre do usuário. Nunca o rótulo
     traduzido da tela ("cobertura" vira um código, não o texto do idioma).
   - A chave só aparece quando há algum piso. A cota casa com a do piso dentro da tolerância de 1 mm; piso que não
     existe mais no modelo cai na gravação.
2. **`wind`** (a confirmar com o Vento): parâmetros do projeto, por exemplo V0 (m/s), S1, categoria e classe do S2,
   S3, Cpi e as direções analisadas. Omitido quando não há vento.
3. **Origem do caso de vento** (a confirmar): no caso de carga, `windSource: { direction, cpi }`. Os casos continuam
   casos comuns, com cargas nos panos; a origem só serve para o gerador saber quais casos são dele.
4. **Migração.** Arquivos até o 14 abrem com todos os pisos no uso padrão da tela e sem vento. Nada a converter.

## Consequências

- A tela da 4.1c lê e grava os usos pelo documento, com desfazer (Interface B).
- O gerador de vento (5.1c) troca só os casos com `windSource`.
- O código só entra quando o Vento confirmar os campos; o PR leva os dois pedidos juntos.
