# ADR 0081 — Ponte OpenSees: cascas, sólidos, flambagem, apoio inclinado, rótula com carga e executável Tcl

- **Situação:** proposta (aguarda revisão do João)
- **Data:** 03/12/2026
- **Frente:** Ponte OpenSees (v0.2); completa a ADR 0080 e substitui a decisão 14 dela

## Contexto

A ADR 0080 deixou bloqueados cascas, sólidos, flambagem linear, rótula com carga concentrada ou parcial, apoio
inclinado e barra de um só sentido, e o executável do OpenSees (Tcl) só informava a versão. As escolhas abaixo saíram
de experimentos com o OpenSeesPy 3.8.0.0, comparando elemento a elemento com o Reação, e estão cobertas por testes
(`PendingFeaturesBridgeTests`, `TclBridgeTests`). `Reacao.Core` e `Reacao.Solver` não foram alterados.

## Decisões

1. **Cascas como `ASDShellQ4`** com `ElasticMembranePlateSection`. Nenhuma casca do OpenSees 3.8 é igual ao
   quadrilátero do Reação (membrana QM6, flexão MITC4, drilling de Hughes–Brezzi). Comparadas na placa plana e na
   chapa dobrada de malha distorcida, a `ASDShellQ4` ficou mais perto (10⁻⁴ nos deslocamentos e períodos; até 2% na
   divisão da reação entre os nós de um engaste, com a mesma resultante) que a `ShellMITC4` (membrana bilinear) e a
   `ShellDKGQ` (placa fina, 5%). A diferença vai para o catálogo ("casca") e a comparação a explica; não é bloqueio.
   Triângulo, placa fina, material ortotrópico, espessuras ou fatores separados, massa consistente e cargas de
   temperatura, concentrada e de borda na casca continuam bloqueados.

2. **Cargas de casca e de sólido como cargas nodais equivalentes calculadas pela ponte** com a mesma integração do
   Reação. Assim a carga é a mesma nos dois motores, e o que sobra de diferença é da rigidez.

3. **Sólidos: só o tetraedro de 4 nós** (`FourNodeTetrahedron`, a mesma ordem de nós; igual em todos os algarismos).
   O `TenNodeTetrahedron` difere 1,5% com cargas nodais e não aceita massa (`Node::setMass`); o hexaedro com modos
   incompatíveis não tem equivalente: os dois bloqueiam. Nó só de sólidos vai com `-ndf 3`; nó comum a sólido e barra
   ganha um gêmeo de 3 graus ligado por `equalDOF 1 2 3`. A massa dos nós de 3 graus é escrita com o construtor de
   modelo em `-ndf 3`, porque o comando `mass` lê tantos valores quanto o ndf do construtor.

4. **Flambagem com as matrizes do OpenSees e os autovalores no Reação.** O OpenSees não tem a análise de autovalores
   de flambagem. A ponte monta o modelo com a transformação `Linear` e com a `PDelta`, faz um passo linear com o caso
   de carga (o `printA` só pode vir depois de `analyze`, e devolve a rigidez do estado atual), lê as duas matrizes com
   `system('FullGeneral')` e `printA('-ret')` e resolve (K + λ·Kg)·φ = 0 com Kg = K(PDelta) − K(Linear), por Cholesky
   e tridiagonalização (`BucklingEigen`). A Kg do OpenSees só tem o P-Δ da corda: na treliça os fatores coincidem em
   10⁻¹³; no pilar com um elemento o OpenSees superestima a carga crítica em 21,6%, diferença explicada no catálogo
   ("flambagem"). Matriz densa, até 3000 equações. Executável sem `printA -ret`: matriz lida do arquivo do `-file`,
   com aviso de precisão reduzida.

5. **Apoio inclinado por molas de penalidade** nos eixos do apoio (`zeroLength` com `-orient`, rigidez 10¹⁰ vezes a
   maior rigidez de referência do modelo), ligadas a um nó de terreno. O OpenSees não tem `fix` em eixos inclinados, e
   uma restrição por transformação nesses eixos não existe para nó isolado. A reação é recalculada pelo equilíbrio,
   depois de tirar o elemento de penalidade (`remove` + `reactions()`), porque k·δ perde algarismos. Aviso
   `OPENSEES_APOIO_INCLINADO_PENALIDADE`; o desvio esperado é da ordem de 10⁻¹⁰.

6. **Rótula com carga concentrada ou parcial por nó duplicado.** O OpenSees 3.8 não libera os momentos de
   engastamento dessas cargas na barra com `-releasey/-releasez`. A ponta rotulada vai para um nó duplicado ligado ao
   nó da estrutura por `equalDOF` em todos os graus menos a rotação liberada (eixos globais; por isso a barra fora dos
   eixos com rótula num eixo só bloqueia). Com o tratamento `Transformation`, a reação de um nó dependente não passa
   ao nó de referência: a ponte soma as duas.

7. **Treliça de um só sentido como material bilinear** (`uniaxialMaterial Elastic E 0 Eneg`, com Eneg = 0 ou E = 0)
   e Newton. Só na estática de 1ª ordem; em 2ª ordem, modal ou flambagem o estado das barras frouxas é de uma análise
   não linear e bloqueia. Barra de pórtico de um só sentido bloqueia.

8. **Executável do OpenSees (Tcl) roda os modelos** (substitui a decisão 14 da ADR 0080). O exportador escreve o
   script em Python ou em Tcl a partir do mesmo modelo de comandos, com os mesmos números; a linguagem segue a
   instalação localizada. O resultado volta no mesmo JSON (formato 2, que traz a versão do Tcl). A instalação
   automática continua só para o OpenSeesPy (`OPENSEES_INSTALACAO_SO_PYTHON`).

9. **Teste do caminho Tcl com um executável simulado** (`tests/Reacao.OpenSees.Tests/Tcl/opensees_tcl.py`): um
   interpretador Tcl de verdade (o do tkinter) com os comandos do OpenSees ligados ao OpenSeesPy. Ele testa o script
   Tcl, a execução e a leitura, não o binário oficial. `REACAO_OPENSEES_TCL` aponta um executável real quando houver;
   o job semanal usa o simulado.

10. **Tirante em 2ª ordem como `Truss` bilinear, sem rigidez geométrica** (06/12/2026, issue #101, item 3). A
    `corotTruss`, única treliça do OpenSees com rigidez geométrica, é de grandes deslocamentos: misturada com
    pórticos de transformação PDelta, a análise fica inconsistente e, no galpão de exemplo, a força nos tirantes
    saiu 3 a 4 vezes maior. Com tudo corrotacional o OpenSees coincide com a análise de grandes deslocamentos do
    Reação (teste `Galpao_com_tirantes_em_grandes_deslocamentos`). Com a `Truss`, falta só o P-Δ do próprio tirante, pequeno e enrijecedor; a
    diferença vai para o catálogo ("tirante-segunda-ordem"). A escora (só compressão) continua bloqueada em 2ª ordem,
    porque nela a rigidez geométrica que falta desestabiliza. O peso próprio e a carga uniforme da barra de um só
    sentido vão aos nós (q·L/2) e as forças de engastamento voltam às pontas da barra que trabalha, como na barra
    biarticulada do Reação (1ª ordem igual em 10⁻¹³).

## Fora desta entrega

- O OpenSees.exe oficial não foi rodado: falta o teste do João no Windows com o executável baixado do site.
- Triângulo, placa fina, tetraedro de 10 nós, hexaedro e as cargas de casca e sólido ainda bloqueadas.
- Flambagem com cascas ou sólidos (os elementos exportados não têm rigidez geométrica no OpenSees).

## Consequências

- Os seis itens da "Ponte OpenSees" do roteiro da v0.2 ficam feitos.
- Nas cascas, a comparação nunca dá "coincide" em malha distorcida: o relatório mostra a diferença e o catálogo a
  explica. Quem quiser conferir uma casca com precisão de arredondamento precisa de um elemento igual, que o OpenSees
  não tem.
- O formato do arquivo de resultados passou a 2; o leitor recusa o formato 1.
