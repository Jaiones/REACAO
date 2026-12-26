# ADR 0272 — Formato 48: f_ck e classe do material

- Status: aceita
- Data: 25/12/2026
- Frente: Formato (pedido da frente Catálogo, combinado com a Normas)

## Contexto

O concreto e a madeira eram reconhecidos só pela classe escrita no nome do material ("C30", "D40"). Um nome livre
("Concreto do bloco") deixava a verificação sem resistência, e o catálogo de materiais e o cadastro do usuário não
tinham onde gravar a resistência. O aço já tinha `Fy`/`Fu` desde o formato 37 (ADR 0261).

## Decisão

Dois campos opcionais no `Material` do núcleo, no molde do `Fy`/`Fu`:

- `Fck` (double?, kN/m²), gravado como `materials[].fck`: resistência característica à compressão do concreto, ou
  f_c0,k da madeira. A leitura recusa valor não positivo ou não finito.
- `Grade` (string?), gravado como `materials[].grade`: a classe como texto ("C30", "D40"). A leitura recusa texto em branco.

Regras:

- Nulos não vão para o arquivo. Arquivo do formato 47 ou anterior abre com os dois nulos, e a norma segue pelo nome,
  como antes: nenhum resultado muda.
- A Normas lê os campos antes do nome; o Catálogo grava os campos pelo catálogo de materiais e pelo cadastro.
- O IFC leva os dois no conjunto `Reacao_Material` (`Fck` em pressão, `Grade` como texto) e o CSV nas colunas `fck` e
  `classe` da tabela de materiais; CSV antigo sem as colunas segue lendo.

## Consequências

- `Material` é registro: dois materiais iguais no resto e com f_ck diferente passam a ser materiais diferentes.
- Coerência entre o f_ck e a classe (por exemplo "C30" com 25 MPa) não é conferida na leitura: fica com a norma.
