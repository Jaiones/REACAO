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
- [x] Catálogo de seções e materiais (`Reacao.Catalogs`): seções paramétricas, 1.542 perfis de catálogo cadastrados só por formato e cotas (Gerdau, ArcelorMittal, Isoeste, Meincol), aços e concretos, ponte para o núcleo (ADR 0004, `docs/catalogos.md`)
- [ ] Pórtico espacial 3D e treliça espacial
- [ ] Solver esparso
- [ ] Arquivo .reacao (JSON versionado)
- [ ] Benchmarks Hibbeler caps. 15 e 16

### Catálogo — pendências para as próximas versões

- [ ] Conferir no texto das normas (o projeto não tem os PDFs): NBR 15980 (mesa e raios dos perfis U e I), NBR 7007:2022 (fy do AR 350), NBR 6118:2023 item 8.2.5 (fct,m de C55 a C90), NBR 8800:2024 (numeração dos itens), NBR 6355 (raio de dobra)
- [ ] Perfis soldados (CS, CVS, VS, NBR 5884); Z45 e cartola formados a frio; cantoneiras de abas desiguais
- [ ] Áreas de cisalhamento e solver setorial geral (seções ramificadas)
- [ ] Tela de cadastro de perfil do usuário (v0.2)
