# Scripts e geradores paramétricos

Arquitetura e decisões na ADR 0094. Unidades m, kN e kN·m; eixos com Z para cima (`docs/convencoes.md`).

## Python

Precisa só do Python 3, sem dependência. Instale o cliente direto do repositório:

```bash
pip install "git+https://github.com/Jaiones/REACAO#subdirectory=scripts/python"
```

ou copie `scripts/python/reacao.py` para junto do seu script. Deixe o Reação aberto.

Os pacotes (roteiro 10.5) já se montam: o fluxo `Pacotes` do GitHub Actions, rodado à mão, gera o `reacao` do PyPI e os NuGet da API (`Reacao.Core`, `Reacao.Solver`, `Reacao.Catalogs`, `Reacao.Codes`, `Reacao.Connections`) como artefato. A publicação só acontece com uma tag `V1.*` e os segredos `NUGET_API_KEY` e `PYPI_API_TOKEN` do mantenedor; até lá, use o `pip install` acima ou referencie os projetos.

```python
import reacao

pid, alteracoes = reacao.propor(
    "pórtico de dois vãos",
    [reacao.portico([5, 4], [3, 3], "W 200 x 26,6", "W 250 x 32,7", "MR250", apoio="engaste")],
)
print(reacao.situacao(pid))   # Pendente, até você aprovar na tela
```

Tudo o que o script manda vira **proposta**: aparece no painel "Propostas do assistente" com a diferença e só entra no modelo se você aprovar. Exemplo completo: `scripts/python/exemplo_portico.py`. Os relatórios de leitura (dicionários com os nomes das ferramentas MCP, como `total`, `linhas` e `modos`) não mudam nada no modelo; exemplo: `scripts/python/exemplo_relatorios.py`.

| Função | O que faz |
| --- | --- |
| `documento()` | o modelo aberto (com alterações não salvas), como o dicionário do `.reacao` |
| `propor(justificativa, operacoes)` | manda a proposta; devolve o identificador e a diferença |
| `situacao(id)` | Pendente, Aplicada, AplicadaEmParte, Recusada ou Desatualizada |
| `verificacoes(barra)` | relatório de verificação das barras de aço (o mesmo de `reacao_verificacoes`); com a barra, todas as dela e a trilha. Só leitura |
| `quantitativos()` | quantitativos das barras por seção e material, com os totais (o mesmo de `reacao_quantitativos`). Só leitura |
| `estabilidade()` | γz, α e B2 por combinação última e direção (o mesmo de `reacao_estabilidade`). Só leitura |
| `modal()` | períodos, massas participantes e cortante na base dos casos sísmicos (o mesmo de `reacao_modal`). Só leitura |
| `csv(resultados)` | o modelo em CSV (ADR 0151) e, com `resultados=True`, os resultados calculados; devolve `(modelo, resultados)`. Só leitura |
| `portico(vaos, alturas, secao_pilar, secao_viga, material, apoio, direcao, origem)` | gerador de pórtico plano |
| `galpao(vao, modulos, altura_pilar, altura_cumeeira, tercas, secao_pilar, secao_viga, secao_terca, secao_contraventamento, material, apoio, origem)` | gerador de galpão de duas águas: pórticos ao longo de X, módulos ao longo de Y, terças e contraventamento em X nos módulos das pontas |
| `trelica(modelo, vao, paineis, altura_apoio, altura_meio, secao_banzo, secao_diagonal, material, direcao, origem)` | gerador de treliça plana Pratt, Howe ou Warren, de banzos paralelos, curvo ou triangular, biapoiada |
| `portico_espacial(vaos_x, vaos_y, alturas, secao_pilar, secao_viga, material, apoio, origem)` | gerador de pórtico espacial de vários andares |
| `grelha(vaos_x, vaos_y, secao_viga, material, apoio, origem)` | gerador de grelha horizontal, com o apoio em todo o contorno |
| `vento(v0, cpi, s1, categoria, classe, grupo_s3, direcoes, panos, edicao, atrito, excentricidade)` | casos de vento da NBR 6123 sobre os panos de carga, um por direção e Cpi; grava os dados do vento no modelo |
| `imperfeicao(direcao, razao)` | imperfeição geométrica por desaprumo h/razão do cálculo (+X, -X, +Y, -Y ou nenhuma) |
| `caso_sismico(nome, periodos, aceleracoes, espectro_de, fator_x, fator_y, fator_z, direcoes, amortecimento, ag_g, classe_terreno, categoria, sistema)` | caso sísmico por espectro de resposta: pela NBR 15421 (ag/g, classe do terreno, categoria de utilização e sistema da Tabela 6, com escala I/R), pelo espectro de outro caso ou pelos pontos que o usuário der |
| `importar_csv(texto)` | proposta de trazer um modelo em CSV (o formato de `csv()`) para um modelo vazio |
| `placa(contorno, espessura, material, malha, elemento)` | laje ou parede (`elemento="parede"`, num plano vertical) pelo contorno |
| `cor_caso(caso, cor)` | cor do caso de carga em `#RRGGBB`; `None` volta à automática |
| `ligacao(ligacao, no, apoio, apoiada, face, **pecas)` | ligação de aço (chapa de cisalhamento, cantoneiras ou chapa de extremidade) com as peças em m |
| `ligacoes()` | as ligações de aço do modelo aberto, com as peças em mm |
| `fundacoes()` | as fundações do modelo aberto com a verificação e as armaduras editadas |
| `concreto()` | quantitativo do concreto, flexão das lajes e punção do modelo aberto |
| `tipo_laje(laje, sistema, direcao, **dados)` | tipo da laje (maciça, nervurada, treliçada, vigota, alveolar, steel deck, protendida) com os nomes do catálogo de lajes |
| `agrupar_barras(nome, barras)` | grupo de barras: mudar uma muda as outras |
| `unir_peca(barras, nome)` | barras alinhadas viram uma peça verificada como um elemento só |
| `gerar_ligacoes(soldada, rigida, nos, emendas)` | ligações clássicas que faltam, pelo gerador da janela de Ligações |
| `modelo_ligacao(modelo, ligacao, no, apoio, apoiada, face)` | modelo pronto da biblioteca de Ligações pelo nome |
| `fundacao(elemento, pilares, a, b, altura, fck, **dados)` | sapata, divisa, associada ou bloco sobre estacas, como a janela de Fundações grava |
| `armadura(barra, inferior, superior, longitudinal, estribos)` | armadura adotada da viga ou do pilar de concreto |
| `criterio_madeira(barras, carregamento, umidade, colada)` | classes de carregamento e umidade e madeira colada (NBR 7190-1) nas barras de madeira |
| `barra(inicio, fim, secao, material, tipo_barra, funcao, rotacao)` | barra entre dois pontos; usa os nós que já existem. Material: do modelo, aço (MR250) ou concreto (C30, ou "C30 pré-moldado") ou madeira com o G do engenheiro ("D30 G=750 MPa"). Tipo: portico, trelica, contraventamento, escora. Função: pilar (ou poste), viga, diagonal, terca, tirante. Rotação do perfil em graus |
| `composta(perfil, disposicao, ligacao, dados, segundo_perfil)` | seção composta montada pelo catálogo (dados em mm, nomes do catálogo como `separation`); vai no lugar da seção em `barra()`, `trocar_secao()`, `alterar_barras()` e nas seções de pilar e viga de `portico()`. As propriedades são do catálogo |
| `alterar_barras(barras, secao, material, tipo_barra, funcao, rotacao)` | muda barras existentes pelo número; só o que for informado |
| `apoio(pontos, tipo)` | engaste, rotula ou livre nos nós dos pontos |
| `no`, `mover_no`, `trocar_secao`, `carga_nodal` | as demais operações da proposta |
| `caso(nome, natureza, peso_proprio)`, `carga_barra(caso, barras, valor, direcao)`, `combinacoes()` | caso de carga, carga distribuída em barras e combinações da NBR 8681 |
| `pano(contorno, vao, caso, valor)`, `carga_laje(caso, lajes, valor)`, `abertura(contorno)` | pano de carga (recebe o vento gerado), carga por área nas lajes e abertura na laje |
| `armadura_laje(laje, inferior_x, inferior_y, superior_x, superior_y)` | malha adotada da laje de concreto, cada uma (diâmetro, espaçamento) em m |

Erros (App fechado, seção desconhecida, nó inexistente) saem como `reacao.ErroReacao`, com o motivo.

## C#

Precisa do SDK do .NET 10. Na pasta do repositório:

```bash
dotnet run scripts/csharp/portico.cs -- C:\projetos\portico.reacao
```

O script usa o `Reacao.Editor` direto (`#:project`), monta o pórtico com `GeneratorEdits.PlaneFrame` e grava um arquivo novo; não sobrescreve arquivo existente. Copie o exemplo e troque as medidas. Para mexer no modelo aberto, use `AssistantChannel.SendAsync` com um pedido `propor`, que passa pela aprovação na tela.

## Geradores

| Gerador | Medidas | Monta |
| --- | --- | --- |
| Pórtico plano | vãos e alturas dos pavimentos, direção X ou Y, origem | (n + 1)·p pilares, n·p vigas e apoio nos n + 1 nós da base |

Os geradores só montam geometria e apoios. Cargas, combinações e verificações ficam com você e com o solver.
