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
- [x] Catálogo de seções e materiais (`Reacao.Catalogs`): seções paramétricas, 2.487 perfis cadastrados só por formato e cotas (Gerdau, ArcelorMittal, Isoeste, Meincol e as séries das NBR 6355, 15980 e 5884), aços e concretos, ponte para o núcleo (ADR 0004, `docs/catalogos.md`)
- [ ] Pórtico espacial 3D e treliça espacial
- [ ] Solver esparso
- [ ] Arquivo .reacao (JSON versionado)
- [ ] Benchmarks Hibbeler caps. 15 e 16

### Catálogo — pendências para as próximas versões

- [ ] Formato da série VSM (monossimétrica) da NBR 5884; conferir as séries com a edição 2013 da norma
- [ ] Decidir se os eletrossoldados CE, CVE e VE da NBR 15279 (norma cancelada) entram no catálogo
- [ ] Raios de laminação de cantoneiras, U e I (a NBR 15980 não informa)
- [ ] NBR 7007:2022: conferir o fy do AR 350 (a NBR 8800:2024 mantém 350 MPa)
- [ ] Cantoneiras de abas desiguais; perfis T laminados (NBR 15980, Tabela A.6)
- [ ] Áreas de cisalhamento e solver setorial geral (seções ramificadas)
- [ ] Tela de cadastro de perfil do usuário (v0.2)
