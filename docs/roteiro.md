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
- [x] Modelo plano de nós e barras, apoios, molas e rótulas
- [x] Solver linear de pórtico plano e treliça (rigidez direta)
- [x] Resultados: deslocamentos, reações, esforços e diagramas
- [x] Verificação do modelo e detecção de mecanismos
- [x] Catálogo de seções e materiais (`Reacao.Catalogs`): seções paramétricas, perfis W e HP Gerdau, aços e concretos, ponte para o núcleo (ADR 0004)
- [ ] Pórtico espacial 3D e treliça espacial
- [ ] Solver esparso
- [ ] Arquivo .reacao (JSON versionado)
- [ ] Benchmarks Hibbeler caps. 15 e 16

### Catálogo — pendências para as próximas versões

- [ ] Cantoneiras, perfis U e tubos de catálogo (ArcelorMittal, Gerdau), com raios de laminação
- [ ] Perfis soldados (CS, CVS, VS) e formados a frio (NBR 6355)
- [ ] Cw, centro de cisalhamento e áreas de cisalhamento para as seções abertas
- [ ] Catálogo do usuário em arquivo
