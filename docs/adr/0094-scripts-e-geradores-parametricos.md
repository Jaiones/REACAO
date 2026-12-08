# ADR 0094 — Scripts (C# e Python) e geradores paramétricos

- **Situação:** proposta (aguarda aceite do João)
- **Data:** 06/12/2026
- **Frente:** IA (v0.3, mapa mental galho 14); completa o item 7 da ADR 0090

## Contexto

O engenheiro quer automatizar a montagem do modelo: um pórtico pelos vãos e alturas, uma série de barras lida de uma planilha, uma variação de seções. Isso pede uma API em C# e uma em Python, e geradores paramétricos que montem geometria a partir de poucas medidas. Nada disso pode abrir uma porta para alterar o modelo aberto sem aprovação, nem para a IA produzir número de engenharia.

## Decisão

### 1. Geradores no Editor

- Os geradores ficam em `Reacao.Editor/Editing/GeneratorEdits.cs`, como as demais edições: recebem medidas e devolvem um `EditCommand`. Só geometria e apoios; nenhuma carga, combinação ou dimensionamento.
- Primeiro gerador: **pórtico plano** com vários vãos e pavimentos, ao longo de X ou de Y, com seção de pilar, seção de viga, material e apoio da base. Usa `DrawEdits.AddMember`, então nós coincidentes se unem ao que já existe. Pilares saem com a função pilar e vigas com a função viga. Sem limite de barras (revisão de 08/12/2026; antes, 1000).
- Novos geradores (treliça, grelha, galpão) entram um a um, com teste por contagem de conta fechada.
- **Uma regra só para todos (combinado com a Interface, 06/12/2026):** o botão "Geradores" da aba Modelo (planejado para a v0.5) usa estes mesmos `GeneratorEdits`. A Interface faz só a janela e o botão; a geometria, a validação e os limites ficam aqui. Assim tela, IA e scripts geram o mesmo pórtico.

### 2. Operações por coordenadas

Quem gera geometria não sabe o número dos nós que ainda vão nascer. Por isso as operações novas da proposta (ADR 0091) usam coordenadas:

| Tipo | Campos |
| --- | --- |
| `acrescentar_barra` | xi, yi, zi, xf, yf, zf (m), secao, material |
| `definir_apoio` | pontos [[x, y, z]], apoio (engaste, rotula, livre) |
| `gerar_portico` | vaos, alturas (m), secaoPilar, secaoViga, material, apoio, direcao (X ou Y), x, y, z |

Material: um já usado no modelo, um aço do catálogo (`SteelGrades`) ou concreto pela classe (`C30`, pelo `Concrete.FromFck`; `C30 pré-moldado` ou `C30 pm` para pré-moldado, só o tipo muda, ADR 0049). No modelo, o material é achado pelo rótulo: "C30" não acha o C30 pré-moldado. Madeira só se já estiver no modelo, até o catálogo ter as classes. Seção: uma do modelo ou do catálogo.

Revisão de 08/12/2026 (pedido do João depois do teste com o galpão treliçado): `acrescentar_barra` aceita, opcionais, o **tipo de barra** (portico, trelica, contraventamento, escora, pelo `MemberKinds`), a **função** (generica, pilar ou poste, viga, diagonal, terca, tirante) e a **rotação do perfil em graus** em torno do eixo da barra; e a operação `alterar_barras` muda seção, material, tipo, função e rotação de barras existentes pelo número, só nos campos informados.

Revisão de 08/12/2026 (pedido do consolidador): `trocar_secao`, `acrescentar_barra` e `alterar_barras` aceitam **seção composta** no campo `composta` (perfil-base, disposição, ligação, dados em mm e segundo perfil), no lugar de `secao`; `gerar_portico`, em `compostaPilar` e `compostaViga`. A proposta leva só esses dados; quem monta, valida e calcula as propriedades é o `CompositeSection` do catálogo, com a mesma validação da tela. Disposição e ligação aceitam o rótulo do catálogo ou o nome do código; a ligação pode faltar quando a disposição só tem uma. Além do que o catálogo valida, a proposta recusa dado que a disposição não usa (o catálogo o ignoraria em silêncio) e lista os dados aceitos.

### 3. Python: cliente do canal, só biblioteca padrão

- `scripts/python/reacao.py` fala com o App aberto pelo mesmo canal do servidor MCP (named pipe no Windows; no Linux e no macOS, o socket que o .NET cria em `$TMPDIR/CoreFxPipe_<nome>`).
- Funções: `documento()`, `propor()`, `situacao()` e as operações (`portico`, `barra`, `apoio`, `no`, `mover_no`, `trocar_secao`, `carga_nodal`).
- **Tudo vira proposta**: aparece na tela com a diferença e só entra se o usuário aprovar, como um passo do desfazer. O histórico mostra o cliente como "script Python: <arquivo>".
- Sem pacote para instalar, sem pythonnet: o script não carrega o núcleo, então não depende da versão do .NET nem do sistema.

### 4. C#: script de arquivo único do .NET 10

- `dotnet run scripts/csharp/portico.cs -- <arquivo.reacao>`, com `#:project` apontando para o `Reacao.Editor`. A API é a do próprio Editor: `ModelDocument`, as edições (incluindo os geradores), `ModelFile` e `ModelBridge`.
- Exige o SDK do .NET 10, que é o público de quem escreve C#. `#:property PublishAot=false` é obrigatório, porque o `.reacao` é gravado com JSON por reflexão.
- O exemplo grava um **arquivo novo** e se recusa a sobrescrever. Para mexer no modelo aberto, o script em C# usa o mesmo canal (`AssistantChannel.SendAsync`), e passa pela aprovação.

### 5. Regras que não mudam

- Script e gerador montam dados de entrada. Resultado e verificação continuam só no solver.
- No modelo aberto, nada entra sem aprovação, venha da IA, do Python ou do C#.

## Fora desta ADR

- Console de scripts dentro do aplicativo (rodar Python ou C# pela tela).
- Pacote publicado (PyPI ou NuGet) para a API: só depois de a API estabilizar, e com conta do João. Desde 08/12/2026 o cliente Python instala do repositório com pip (`scripts/python/pyproject.toml`) e é testado no Windows na integração contínua.
- Entrada por croqui ou planta (PDF e DWG): ADR própria.

## Consequências

- Uma única porta de escrita no modelo aberto, a proposta, para IA, Python e C#.
- O cliente Python é testado de ponta a ponta contra o canal real (`PythonClientTests`, pulado sem python3). O caminho do Windows (named pipe) não é testado na integração contínua do Linux.
