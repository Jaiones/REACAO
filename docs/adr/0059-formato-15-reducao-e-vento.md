# ADR 0059 — Formato 15: uso dos pisos na redução da NBR 6120 e dados do vento

- Situação: proposta (aguarda revisão do João e do consolidador)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`)

## Contexto

O consolidador reservou o formato 15 para dois pedidos, num PR só:

1. **Redução de cargas da NBR 6120 (4.1c).** A tela guarda o uso de cada piso (`FloorUse`: uso e redutível) só na
   memória, pela cota do piso. Fechar e abrir o arquivo perde a escolha.
2. **Vento (5.1c).** Gerar os casos de vento sobre os panos pede os parâmetros da NBR 6123 do projeto e, em cada caso
   gerado, de onde ele veio, para refazer os casos sem apagar os do usuário. A frente Vento passou os campos em 19/12.

O `Reacao.Core` não depende do `Reacao.Codes`, então os tipos moram no Core e o Vento os usa.

## Decisão

1. **Formato 15.** Um PR de formato aberto por vez.
2. **`wind`** (`StructuralModel.Wind`, tipo `WindSettings`; omitido quando o projeto não tem vento):
   `edition` ("NBR6123:2023"), `v0` (m/s), `s1`, `category` ("I" a "V"), `buildingClass` ("A", "B", "C" ou nulo =
   automático), `s3Group` (1 a 5), `cpi` (lista; cada valor gera um caso por direção), `directions` (graus a partir
   de +X, anti-horário visto de +Z; padrão 0, 90, 180, 270) e `panels` (números dos panos; nulo = todos). A leitura
   confere V0 e S1 positivos, categoria, classe, grupo do S3 e ao menos uma direção.
3. **`windOrigin`** no caso de carga (`LoadCase.WindOrigin`, tipo `WindCaseOrigin`: `direction` e `cpi`). Caso com
   origem foi gerado e o gerador pode trocá-lo; caso sem origem é do usuário e nunca é apagado. Os casos continuam
   casos comuns, com `PanelLoad` na normal do pano. Duplicar um caso na tela tira a origem da cópia.
4. **`loadReductionFloors`** (`StructuralModel.LoadReductionFloors`, tipo `LoadReductionFloor`): `{ elevation, use,
   reducible }`, gravados de cima para baixo. `use` é o código estável do uso (`UseLoad.Id` da Tabela 10) ou um texto
   do usuário, nunca o rótulo traduzido da tela. A leitura recusa piso sem uso e cota repetida (1 mm).
5. **Migração.** Arquivos até o 14 abrem sem vento, com todos os casos do usuário e sem usos gravados. Nada a converter.
6. **Editor.** O documento leva os três dados pelo `ModelBridge`.

## Consequências

- O gerador de vento (5.1c) troca só os casos com `windOrigin` e lê `StructuralModel.Wind`.
- A tela da 4.1c (Interface B) lê e grava os usos pelo documento, com desfazer, e troca o rótulo traduzido pelo código.
- Um piso cuja cota sumiu do modelo continua gravado; a tela da redução decide se o mostra.
- O próximo campo de formato espera o formato 16.
