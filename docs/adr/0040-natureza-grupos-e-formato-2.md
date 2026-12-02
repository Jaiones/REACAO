# ADR 0040 — Natureza dos casos, grupos de cargas, critérios e formato `.reacao` versão 2

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-01
- Frente: normas, critérios e cargas (ADR 0015)

## Contexto

O motor combina casos com coeficientes do usuário (ADR 0010). Para gerar combinações por norma, o modelo precisa dizer o que cada caso é e como os casos se relacionam, e o arquivo precisa guardar isso.

## Decisões

1. **Natureza no caso de carga** (`LoadCase.Nature`): sem natureza, permanente, variável, vento, temperatura, excepcional, sismo. O motor não usa a natureza; só a camada de normas.
2. **Ocorrência** (`LoadCase.Occurrence`): normal, ou especial ou de construção. Uma ação especial só entra nas combinações especiais, como ação principal.
3. **Classes por chave de texto** (`GammaClass`, `PsiClass`): a chave é da norma do projeto (`pp-metalica`, `uso-sem-predominancia`). O núcleo guarda o texto e não conhece as classes; nulo quer dizer "a norma escolhe". Assim outra norma traz as próprias chaves sem mudar o núcleo.
4. **Grupo de cargas** (`LoadGroup`) = uma ação feita de vários casos: *atuam juntos* ou *um de cada vez* (vento por direção). Casos de um grupo têm a mesma natureza e a mesma ocorrência; um caso fica em um grupo só.
5. **Combinação com tipo** (`LoadCombination.Kind`, `Description`): do usuário ou gerada (ELU normal, especial, excepcional; ELS quase permanente, frequente, rara). Gerar de novo troca só as geradas.
6. **Critérios no modelo** (`StructuralModel.Criteria`): norma, nível do perfil, opções por chave e coeficientes trocados. O núcleo só guarda; quem interpreta é a norma (ADR 0045).
7. **Formato 2** do `.reacao`: acrescenta os itens acima e o vínculo dos casos de imperfeição (ADR 0044). Nomes de campo em inglês, como na versão 1.
8. **Migração da versão 1** na leitura: caso com peso próprio vira permanente (não há outra leitura); os demais ficam sem natureza; combinações continuam do usuário; sem critérios. `ModelFile.FromJson(json, out migration)` devolve as notas para a tela. A gravação é sempre na versão atual. A análise não muda com a migração.

## Consequências

- A interface precisa oferecer a classificação dos casos sem natureza depois de abrir um arquivo antigo.
- Um programa da v0.1 recusa arquivos da versão 2 (regra da ADR 0009).
