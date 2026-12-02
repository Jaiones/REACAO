# ADR 0017 — Dois motores: Reação e OpenSees, com comparação

- **Situação:** aceita (decisão do João em 02/12/2026)
- **Data:** 02/12/2026
- **Frente:** consolidação; implementação pela frente "Ponte OpenSees"

## Contexto

O Reação é um programa de aprendizado. Ver o mesmo modelo resolvido por dois motores independentes, e entender por que os números diferem quando diferem, ensina mais do que um resultado só. Também dá ao engenheiro uma conferência independente do motor próprio.

A validação com o OpenSees (PR #11, `tools/opensees-smf`, `OpenSeesSmfTests`) já mostrou o valor disso: os dez pórticos SMF de Elkady e Lignos conferiram até a quarta casa nos períodos, e a comparação achou erros de conversão do modelo que nenhum dos dois motores acusaria sozinho.

O OpenSees tem licença própria da Universidade da Califórnia (`opensees.berkeley.edu/OpenSees/copyright.php`):

- **parte (a):** entidades educacionais, de pesquisa e sem fins lucrativos podem usar, copiar, modificar e distribuir, só para fins não comerciais;
- **parte (b):** as demais entidades podem usar, copiar e modificar, só para uso interno;
- incluir o programa em produto distribuído comercialmente pede autorização do Office of Technology Licensing da universidade. Há relato de usuário de que, desde agosto de 2022, a licença comercial da universidade cobre também o uso por projeto.

Essa licença não é compatível com a AGPL (ADR 0002): o Reação não pode embutir, compilar junto nem distribuir o OpenSees. Trocar a licença do Reação não resolve, porque o direito de redistribuir depende de quem distribui, não de haver venda.

## Decisão

### 1. Dois motores e três modos

| Modo | O que faz |
| --- | --- |
| **Reação** | Motor próprio. Padrão, sempre disponível. |
| **OpenSees** | Resolve o mesmo modelo no OpenSees e mostra os resultados dele. |
| **Comparação** | Resolve nos dois e mostra lado a lado, com as diferenças. |

O projeto escolhe o **motor oficial** (padrão: Reação). O memorial diz sempre qual motor gerou os números apresentados.

### 2. O OpenSees é externo

- Nada do OpenSees entra no repositório, no build, no CI de distribuição nem no instalador: nem código, nem binário, nem submódulo do git.
- O usuário instala o OpenSeesPy publicado no PyPI. O Reação oferece um botão "Instalar/Atualizar OpenSees" que mostra os termos de uso do OpenSees e, depois do aceite, roda `python -m pip install --upgrade openseespy` na máquina do usuário. Também aceita o caminho de um executável do OpenSees já instalado.
- O Reação gera um script Python determinístico com o modelo, roda o OpenSees como processo separado e lê os resultados de arquivos (JSON). Não há ligação de código entre os dois programas.

### 3. Projeto `Reacao.OpenSees`

- **Exportador:** modelo do Reação → script do OpenSees, por uma tabela de correspondência explícita (barra, casca, sólido, apoio, mola, liberação, carga, massa, análise).
- **Executor:** localiza Python e OpenSeesPy, informa a versão, roda com tempo limite e captura erros.
- **Leitor:** resultados do OpenSees → as mesmas grandezas e convenções de sinais do Reação (`docs/convencoes.md`).
- **Comparador:** deslocamentos, reações, esforços nas pontas das barras, períodos e modos, fatores de flambagem; diferença absoluta e relativa, tolerância configurável, destaque dos maiores desvios.
- Depende de `Reacao.Core` e `Reacao.Solver`; não depende da interface. O `Reacao.Editor` e o `Reacao.App` (ADR 0020) o chamam.
- **Sem aproximação silenciosa:** recurso sem equivalente no OpenSees bloqueia o modo OpenSees para aquele modelo, com a lista do que não pôde ser traduzido. A comparação só mostra o que os dois resolveram.

### 4. Diferenças de formulação explicadas

O comparador mantém um catálogo das diferenças conhecidas (Timoshenko × Euler-Bernoulli, transformação P-Delta × corrotacional, casca MITC4 × DKT, integração das fibras, massa consistente × concentrada) com a explicação de cada uma e a referência. Quando um desvio vem de uma delas, a tela e o memorial dizem qual. É a parte didática da comparação.

### 5. Rastreabilidade

Todo resultado, toda comparação e todo memorial registram a versão do Reação e a do OpenSees usadas. O memorial ganha a seção "Verificação cruzada" quando a comparação foi feita: tabela de diferenças, tolerância e explicações.

### 6. Sempre na versão mais recente, sem quebrar em silêncio

- O Reação mostra a versão instalada do OpenSees e avisa quando há uma mais nova no PyPI.
- Um job semanal do CI instala o OpenSeesPy mais recente e roda os testes do `Reacao.OpenSees`, incluindo os pórticos SMF e os exemplos de Gu e Huang. Se uma versão nova mudar resultados ou a forma de chamar, o job falha e abre um issue. Rodar o OpenSees no CI para testar é uso, não distribuição.
- A documentação registra a última versão do OpenSees testada.

### 7. Licença e responsabilidade

- O Reação continua AGPL-3.0. Quem ativa o OpenSees aceita os termos do OpenSees, e o Reação mostra esses termos antes da instalação.
- A documentação avisa que o uso do OpenSees em projetos pagos pode exigir licença da Universidade da Califórnia e que o Reação não concede nenhum direito sobre o OpenSees.
- A regra da IA não muda: os dois motores são solvers; o assistente da v0.3 nunca produz número de engenharia.

## Fase e organização

- A frente "Ponte OpenSees" abre quando a interface tiver o esqueleto (documento, comandos e execução da análise do `Reacao.Editor`), ainda na v0.2 ou no início da v0.3.
- ADRs da frente: 0080 a 0089. Branches: `v0.2/opensees-<assunto>` (ou `v0.3/...`).
- O exportador pode partir dos scripts de `tools/opensees-smf`, que fazem o caminho inverso.

## Consequências

- O item "Validação cruzada" do mapa mental sai da v1.0 e passa a esta frente, com o OpenSees primeiro; Ftool, LESM, CYPE e SAP2000 continuam como benchmarks publicados.
- A interface ganha o seletor de motor e a tela de comparação; a frente de normas ganha a seção "Verificação cruzada" nos dados do memorial.
- O modo OpenSees cobre menos recursos que o Reação; a tabela de correspondência é pública em `docs/`.
