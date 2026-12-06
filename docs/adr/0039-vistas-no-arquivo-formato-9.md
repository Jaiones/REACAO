# ADR 0039 — Vistas com nome guardadas no `.reacao` (formato 9)

- Situação: aceita
- Data: 06/12/2026
- Frente: Interface, com autorização do consolidador para mexer no `Reacao.Core` (só o `ModelFile` 9, o tipo das vistas e a validação delas)
- Relacionadas: issue #95, ADR 0038 (vistas como no CYPE 3D), ADR 0092 (formato 8), ADR 0049 (camadas)

## Contexto

A regra da frente de Interface deixa o estado só de tela (câmera, vistas, tema) fora do modelo. Na avaliação de 05/12 (itens 6 e 8), o João pediu as vistas com nome guardadas **no próprio arquivo**: "não quero que quando salve crie vários arquivos, gostaria de tudo centralizado em apenas 1". O CYPE 3D e o Eberick fazem assim. Antes de começar, conferi que ninguém tinha outro formato em andamento; o `main` estava no 8.

## Decisão

1. **Exceção à regra.** As vistas com nome entram no `.reacao`. A câmera e as abas abertas que não foram salvas continuam fora do arquivo.
2. **Formato 9.** Uma lista `vistas`. Os nomes das chaves são os do issue, em português, como o `assistente` do formato 8:
   - `nome`: único, sem diferenciar maiúsculas;
   - `tipo`: `3d`, `planta`, `elevacao`, `corte` ou `plano`;
   - `plano`: cota da planta, Y da elevação ou X do corte; ausente = todos os planos;
   - `linhaDeCorte`: `x1`, `y1`, `x2`, `y2` e `profundidade`, para o corte em qualquer direção desenhado na planta;
   - `pontos`: três pontos (x, y, z), no tipo `plano` (pórtico, fachada, água do telhado; ADR 0038);
   - `elementos`: `nos`, `barras`, `lajes` e `panos`, na vista 3D da seleção (ADR 0038);
   - `camera`: `alvo` (x, y, z), `azimute` e `elevacao` em graus, `altura` visível em m e `perspectiva`;
   - `profundidade`: nas vistas 2D sem linha de corte (planta de um nível, elevação, corte num plano, plano por três pontos). No corte por linha vale a `profundidade` da própria linha.

   Os campos `pontos` e `elementos` não estavam no issue: são as vistas criadas na ADR 0038, que precisam ser guardadas do mesmo jeito.
3. **Migração e chave.** Arquivo do formato 8 abre com a lista vazia. Arquivo sem vistas é gravado sem a chave.
4. **Validação.** O núcleo (`StructuralModel.AddView`) confere só:
   - nome não vazio e único;
   - tipo válido;
   - números finitos;
   - três pontos de três números no tipo `plano`;
   - alvo da câmera com três números.

   Nada além disso: as vistas não entram no cálculo.
5. **Edição no Editor** (`ViewEdits`): salvar (acrescenta, ou troca a vista de mesmo nome), renomear e apagar, cada uma com desfazer, no padrão das camadas. A vista passa inteira pela ponte (`ModelDocument.Views`), porque é um registro imutável.

6. **Tela** (parte 2 do #95):
   - **Corte por dois pontos, plano por três e 3D da seleção** (ADR 0038) viram vista guardada assim que são criados, com nome livre ("Corte 1", "Plano 1", "3D seleção 1") e desfazer. O corte desenhado na planta grava a `linhaDeCorte`.
   - **Propriedades, sem seleção:** bloco "Vista ativa", com o nome, "Salvar vista" e "Apagar vista". Salvar guarda o plano e a câmera de agora. Com outro nome, renomeia; com o mesmo nome, atualiza. Apagar tira a vista do arquivo e deixa a aba aberta.
   - **Projeto › Vistas › Vistas salvas:** abre a vista guardada no plano e com a câmera dela; se a aba já está aberta, traz para a frente.
   - **Abrir ou criar um projeto:** as abas do projeto anterior fecham (o 3D fica) e as vistas salvas do arquivo abrem sozinhas, cada uma na sua aba, com o 3D na frente.
   - **Profundidade** em toda vista 2D de um plano só (corte por linha, plano por três pontos, planta de um nível, elevação ou corte num eixo): o bloco "Vista ativa" mostra o campo. Além do plano, aparece o que está até essa distância atrás dele, longe do olho (como a faixa de vista do Revit). Zero mostra só o plano. Salvar guarda a profundidade.
   - **Item 8:** a planta a partir do nível já está em "Plantas por nível" e pode ser salva com nome; as linhas dos níveis com nome nas elevações já existiam (ADR 0034).

## Consequências

- O arquivo passa a carregar estado de desenho além do modelo. É a mesma escolha das camadas: o cálculo ignora as duas.
- A vista 3D da seleção guarda só os elementos escolhidos. Os criados depois aparecem enquanto o arquivo está aberto, mas não entram na vista ao reabrir; para isso, é preciso salvar a vista de novo.
- O intervalo de ADRs da Interface (0020 a 0039) acaba aqui. As próximas decisões da frente precisam de uma faixa nova, a combinar com o consolidador.

## Revisão de 06/12

O bloco "Vista ativa" saiu das Propriedades e virou a barra da vista, dentro da própria vista (nome, guardar, apagar, profundidade e sentido do corte). Ver ADR 0038, revisão da tarde de 06/12.
