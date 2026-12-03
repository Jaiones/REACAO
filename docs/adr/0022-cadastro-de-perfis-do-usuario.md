# ADR 0022 — Cadastro de perfis do usuário

- Situação: aceita
- Data: 02/12/2026
- Frente: Interface (Reacao.App)
- Relacionadas: ADR 0014 (biblioteca de perfis), ADR 0020 (escolhas técnicas da interface), `docs/catalogos.md`

## Contexto

O roteiro do catálogo deixou para a v0.2 a "Tela de cadastro de perfil do usuário". O `Reacao.Catalogs` já calcula todas as propriedades a partir das cotas, lê um catálogo próprio com `ProfileCatalog.Load(stream)` e monta a biblioteca com quaisquer catálogos (`new ProfileLibrary(catálogos)`). Faltavam a tela, o lugar onde guardar os perfis e o caminho até a escolha de seção, a ferramenta Barra e o desenho em perfil real.

## Decisão

1. **O cadastro grava um catálogo JSON no formato dos embutidos** (`docs/catalogos.md`): catálogo "Perfis do usuário", fabricante "Usuário", uma família por formato, com o campo `formato` e as `cotas` na ordem do catálogo. O Reação lê esse arquivo com o mesmo `ProfileCatalog.Load`. Assim as propriedades saem exatamente das mesmas classes de seção dos catálogos dos fabricantes, sem cálculo novo e sem mudança em `Reacao.Catalogs`. O arquivo pode ser copiado para outra máquina ou escrito à mão.
2. **O arquivo é do usuário, fora do modelo**: `perfis-usuario.json`, na mesma pasta de `settings.json` (`%APPDATA%/Reacao` ou equivalente). O modelo continua guardando as propriedades da seção da barra (área, inércias, J, Cw). Por isso um `.reacao` com perfil do usuário abre em qualquer máquina; lá só falta o desenho em perfil real até o arquivo ser copiado.
3. **Registro de perfis do usuário no editor** (`Reacao.Editor/Catalog/UserProfiles.cs`): a lista em uso, o catálogo montado e a biblioteca com os embutidos mais o do usuário. A escolha de seção, a ferramenta Barra e o contorno das vistas consultam esse registro; o contorno refaz o cache quando a lista muda.
4. **A designação não pode repetir** a de um perfil embutido nem a de outro perfil do usuário (sem diferença de maiúsculas), porque a seção do núcleo é procurada pelo nome.
5. **Formatos da tela**: os 18 formatos do catálogo com cotas simples. O trilho (13 cotas) e as variantes do Z (abas desiguais, enrijecedor a 45°) ficam só pelo arquivo. Raio interno de dobra e raio dos cantos de tubos retangulares vêm sugeridos pelas mesmas convenções dos catálogos embutidos (ri = t até 6,3 mm e 1,5t acima, ABNT NBR 6355:2012, Anexo A; r = 2t nos tubos) e entram com esse valor quando a caixa fica em branco.
6. **Documento "Perfis do usuário"** ao lado das vistas, pelo comando de mesmo nome na aba Modelo (grupo Atributos): lista dos cadastrados, formulário com formato, designação e cotas em mm, e a prévia com o contorno e as propriedades (A, massa por metro, Ix, Iy, Wx, Wy, J e Cw) recalculada a cada tecla. Gravar, Duplicar (para cadastrar uma série variando uma cota) e Excluir.

## Consequências

- O cadastro não passa pelo desfazer do modelo: é um arquivo do usuário, como as preferências.
- Excluir ou mudar um perfil não altera os modelos que já o usam. Para trocar as propriedades de barras existentes, o usuário escolhe a seção de novo no inspetor.
- Só aço por enquanto (massa com 7850 kg/m³). Madeira, alumínio e concreto entram quando o catálogo tiver formatos para eles.
