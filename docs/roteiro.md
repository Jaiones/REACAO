# Roteiro do Reação

Uma fase de cada vez: a próxima só começa quando a anterior está testada, validada e publicada. Toda fase termina com testes automáticos, benchmarks de livro, registro do que foi feito e uma versão publicada.

| Versão | Fase | Conteúdo |
| --- | --- | --- |
| v0.1 | Núcleo | Fundação do projeto, modelo de barras, solver linear, resultados, testes |
| v0.2 | Interface e cargas | Janela, vistas, cargas, combinações NBR 8681, memorial básico |
| v0.3 | IA no lançamento | Servidor MCP, texto, voz e croqui, scripts; validada no lançamento |
| v0.4 | Aço e estabilidade | NBR 8800, P-Delta, γz, tipo de barra |
| v0.5 | Vento e organização | NBR 6123, layers, geradores, quantitativos |
| v0.6 | Formatos e desempenho | IFC, DXF, CSV, formados a frio, solver iterativo |
| v0.7 | Cascas e dinâmica | Lajes e paredes em casca, modal, sismo, flambagem |
| v0.8 | Ligações | Ligações de aço e rigidez de volta ao modelo |
| v0.9 | Túnel virtual | Lattice Boltzmann em GPU ligado às cargas |
| v1.0 | Revit e estável | Revit ida e volta, memorial completo, validação pública |

## Frente de concreto (paralela)

| Etapa | Conteúdo |
| --- | --- |
| C1 | Seções e critérios NBR 6118 |
| C2 | Vigas |
| C3 | Pilares |
| C4 | Lajes e fundações |
| C5 | Detalhamento de armaduras |

## v0.1 — andamento

- [x] Estrutura do repositório, convenções e testes automáticos
- [x] Modelo de nós e barras, apoios, molas e rótulas
- [x] Solver linear pelo método da rigidez direta
- [x] Resultados: deslocamentos, reações, esforços e diagramas
- [x] Verificação do modelo e detecção de mecanismos
- [x] Modelo único 3D: pórtico e treliça espaciais, com o plano XZ como caso particular (ADR 0004; benchmarks Logan 3.8, 4.5, 5.7 e 5.8)
- [x] Elemento completo: deformação por cortante (Timoshenko), liberações de força e momento, ligações semirrígidas, trechos rígidos, empenamento impedido por barra
- [x] Cargas na barra: trapezoidal e parcial, momento concentrado e distribuído
- [x] Apoios inclinados e recalques
- [x] Temperatura (uniforme e gradiente) e variação de comprimento imposta
- [x] Validação externa: 12 casos AFNOR SSLL (manual de verificação do Robot), 5 exemplos do Hibbeler e 3 problemas de Castillo (Ftool)
- [x] Base elástica de Winkler por barra, constante ou linear (AFNOR SSLL15 e SSLL16; estacas por Hetényi e Reese–Matlock)
- [x] Validação com fontes publicadas: AFNOR SSLL04, 10 e 13, Code_Aster, Kleinlogel e estacas
- [x] SAP2000 Analysis Verification Examples: 11 exemplos do grupo de barras
- [ ] Solver esparso
- [ ] Arquivo .reacao (JSON versionado)
- [ ] Benchmarks Hibbeler caps. 15 e 16
