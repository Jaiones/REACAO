# ADR 0047 — Formato `.reacao` versão 4: dados gerais do projeto no núcleo

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-02
- Frente: normas, critérios e cargas (dona do formato, ADR 0015), a pedido da interface (issue #42)
- Relacionadas: ADR 0021 (bloco provisório "projeto"), ADR 0045 (memorial), ADR 0046 (formato 3)

## Contexto

A aba Critérios da interface tem os dados gerais do projeto: obra, cliente, local, responsável técnico, registro profissional (CREA/CAU), revisão, data e descrição. Eles vão para o memorial e precisam voltar quando o arquivo é aberto.

Como o núcleo não tinha lugar para eles, a ADR 0021 criou um bloco provisório `"projeto"` no topo do `.reacao`. A sessão do editor o gravava depois do `ModelFile` e o tirava antes da leitura. O tipo `ProjectInfo` morava no `Reacao.Editor`.

## Decisões

1. **`ProjectInfo` no núcleo** (`Reacao.Core.Model`): registro imutável com `Work`, `Client`, `Location`, `Engineer`, `Registration`, `Revision`, `Date` e `Description`, todos texto. A data também fica como o usuário digitou. `IsEmpty` diz se nada foi preenchido.
2. **`StructuralModel.Project`**, nunca nulo, em branco por padrão. Só serve ao memorial e ao cabeçalho: o solver não o lê.
3. **Formato 4.** O arquivo ganha o objeto `project`, com nomes em inglês como o resto do formato, omitido quando os dados estão em branco. Um modelo sem dados gerais grava o mesmo JSON de antes, mudando só o número do formato.
4. **Migração na leitura.**
   - Arquivos das versões 1 a 3 são lidos como antes, com os dados gerais em branco.
   - Se o arquivo traz o bloco provisório `"projeto"` (ADR 0021), os campos passam para `Project`, com uma nota de migração, e o bloco não volta na gravação. Campos que faltam no bloco ficam em branco.
   - Se o arquivo traz `project` e também o bloco provisório, vale o `project`.
5. **O `ProjectInfo` do editor sai; vale o do núcleo**, com os mesmos nomes de propriedade, então a interface não muda.
   - `ModelDocument.Project` passa a ser o do núcleo, e `ModelBridge` o leva nos dois sentidos.
   - O `CoreCopy` não precisa de cópia, porque o tipo é registro.
   - `CoreShapeGuardTests` trava a forma de `ProjectInfo` e a propriedade nova do modelo.
6. **A sessão do editor deixa de tratar o bloco.** `DocumentSession.Read` e `Write` só chamam o `ModelFile` pela ponte. Mantê-las gravando o bloco duplicaria os dados no arquivo.

## Consequências

- Um programa anterior recusa arquivos da versão 4 (regra da ADR 0009).
- **O que sobra do provisório para a interface apagar:**
  - os métodos estáticos `DocumentSession.Read` e `Write`, que agora só repassam ao núcleo;
  - o texto da ADR 0021 sobre o bloco;
  - as linhas de `docs/roteiro.md` e `docs/limitacoes.md` da interface que citam o bloco provisório e a issue #42.
- O exemplo embutido `galpao-20x18.reacao` foi regravado no formato 4; só o número do formato mudou.
