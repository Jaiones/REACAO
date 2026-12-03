# ADR 0019 — Trilha de cálculo e apostila do cálculo

- **Situação:** aceita (decisão do João em 02/12/2026)
- **Data:** 02/12/2026
- **Frente:** consolidação; vale para toda frente que calcula (motor, normas, aço, concreto, ligações, vento, OpenSees)

## Contexto

O Reação é um programa de aprendizado. O memorial que se quer não é uma lista de tabelas: é quase uma **apostila** que mostra como a estrutura foi calculada, passo a passo, com a fórmula, os números substituídos, o resultado e a origem de cada coisa — a norma com o item e o livro com autor, edição, capítulo e página. Quem estuda a norma, um livro, o motor do Reação ou o do OpenSees deve conseguir acompanhar cada conta.

Referência de mercado: os relatórios de estados-limite últimos do CYPE 3D citam a norma e o artigo de cada verificação e dizem quais não atendem. Mas não citam bibliografia, e os documentos ficam longos e repetitivos (o relatório de um pilar passa de 20 páginas; um galpão tem 120 combinações numeradas por estado-limite e páginas de cargas barra a barra).

A frente de normas já entrega os dados do memorial com a origem de cada coeficiente (`MemorialBuilder`, `Coefficient`, `NormReference`; ADR 0045). O dimensionamento ainda não começou (v0.4 e frente de concreto).

## Decisão

### 1. A peça central é a trilha de cálculo

Toda conta que o Reação apresenta ao usuário registra passos estruturados. Cada passo tem:

| Campo | Exemplo |
| --- | --- |
| Identificador estável | `nbr8800.tracao.escoamento` |
| Título | Força axial resistente de tração, escoamento da seção bruta |
| Fórmula simbólica, em notação própria | N_t,Rd = A_g · f_y / γ_a1 |
| Símbolos | significado, unidade e de onde vem o valor de cada um (outro passo, dado do modelo, coeficiente da norma) |
| Valores substituídos e resultado | 49,9 cm² · 34,5 kN/cm² / 1,10 = 1565 kN |
| Referências | norma (`NormReference`: norma, edição, item, tabela ou equação) e livro (autor, título, edição, capítulo, página, equação) |
| Comentário didático (opcional) | por que a verificação existe e o que ela representa |
| Conclusão (quando é verificação) | atende ou não atende e o aproveitamento |

Os passos formam uma árvore: uma verificação tem subpassos, e um símbolo aponta para o passo que o calculou. A trilha é dado; ela não sabe se vai virar tela, HTML ou PDF.

### 2. Tudo sai da mesma trilha

A apostila, o memorial resumido e a explicação na tela de resultados são formas diferentes de mostrar a mesma trilha. Nenhum número é calculado de novo para o documento.

### 3. Três níveis de documento

| Nível | Para quem | Conteúdo |
| --- | --- | --- |
| **Resumido** | Cliente, prefeitura | Dados, critérios e quadro de aproveitamentos |
| **Técnico** | Engenheiro revisor | As contas da combinação e da seção que governam, com as referências |
| **Apostila** | Estudante, quem estuda o motor | Tudo, mais os comentários didáticos e a análise passo a passo |

### 4. Estrutura da apostila

1. Dados, hipóteses e critérios.
2. Ações e combinações, com a origem de cada γ e ψ (ADR 0045).
3. A análise explicada **uma vez**, com uma barra de exemplo escolhida pelo usuário: matriz de rigidez local, transformação, montagem, condições de contorno, solução, esforços nas pontas e conferência do equilíbrio. Mostra como o motor pensa sem repetir o processo para cada barra.
4. Cada elemento: a combinação e a seção que governam cada verificação, por extenso. As demais combinações e seções ficam num quadro-resumo de uma linha por barra. Nada de dezenas de combinações por extenso.
5. Verificação cruzada com o OpenSees, quando feita (ADR 0017).
6. Bibliografia completa, só com o que foi citado.

O documento sai em HTML (navegável, com os passos que se abrem e fecham) e em PDF, em PT-BR e EN-US.

### 5. Bibliografia com cadastro único

Livros e normas citados ficam num cadastro único, legível por máquina, ao lado de `docs/referencias.md`. Cada passo cita pelo identificador, para que a mesma fonte apareça sempre igual. A `NormReference` da frente de normas é a forma da referência a norma; a referência a livro segue o mesmo modelo.

### 6. Direitos autorais (CLAUDE.md, regras 4 e 5)

- As fórmulas são reescritas em notação própria, com o item da norma ou a equação do livro de onde vêm.
- Nenhum texto de norma ABNT ou de livro é copiado para o repositório, para a trilha ou para a apostila. Citar autor, capítulo, página e número de equação pode; transcrever, não.
- Os comentários didáticos são escritos com palavras próprias.

### 7. Obrigatória para o dimensionamento desde o começo

O dimensionamento (v0.4 em diante e frente de concreto) nasce gravando a trilha: nenhuma verificação nova entra sem os passos completos e um teste que confere o resultado e as referências. A infraestrutura da trilha (tipos, cadastro de bibliografia e montagem da árvore) é o primeiro item da v0.4. Fazer depois significaria reescrever o dimensionamento inteiro.

## Fases

- **v0.2:** só este conceito. O "memorial básico" sai da v0.2; os dados do memorial da ADR 0045 ficam como estão e serão a seção de ações e combinações da apostila.
- **v0.4:** infraestrutura da trilha, junto com a primeira verificação da NBR 8800. Os coeficientes e as combinações da frente de normas passam a gerar passos da trilha.
- **Antes da v1.0:** o modo didático do motor (a barra de exemplo do item 4.3) e a montagem dos documentos nos três níveis, em HTML e PDF.

## Consequências

- O memorial completo da v1.0 no roteiro passa a ser a apostila desta ADR.
- O código de dimensionamento fica um pouco mais trabalhoso de escrever, porque cada conta registra o passo. Em troca, a mesma conta serve à tela, ao documento e aos testes.
- O que não estiver na trilha não aparece no documento: a trilha é também a prova de que a conta foi feita como descrita.
