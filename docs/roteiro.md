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
- [x] Catálogo de seções e materiais (`Reacao.Catalogs`): seções paramétricas, 5.258 perfis cadastrados só por formato e cotas (Gerdau, ArcelorMittal, Isoeste, Meincol, Aço Cearense e as séries das NBR 6355, 15980, 5884 e 15279), aços e concretos, ponte para o núcleo; biblioteca em três níveis, fabricação, formato e série (ADR 0004 e 0005, `docs/catalogos.md`)
- [ ] Pórtico espacial 3D e treliça espacial
- [ ] Solver esparso
- [ ] Arquivo .reacao (JSON versionado)
- [ ] Benchmarks Hibbeler caps. 15 e 16

### Catálogo — pendências para as próximas versões

- [ ] Conferir as séries CE, CVE e VE contra o texto da NBR 15279 (norma cancelada; cotas vindas do banco da Dlubal)
- [ ] Raios de laminação de fábrica para cantoneiras métricas e U e I padrão americano (hoje equivalentes, calibrados pela massa) e J com a contribuição das concordâncias
- [ ] Trilho: inclinação lateral do boleto e raios secundários (TR57 e TR68); torção pela seção real
- [ ] Séries para os formatos já prontos e sem dados: Z simples, cantoneira enrijecida e cartola de almas inclinadas (faltam tabelas de fabricante brasileiro)
- [ ] Série PSM e perfis soldados fora das tabelas (o formato `I-monossimetrico` já aceita mesas de larguras diferentes)
- [ ] Cantoneiras de abas desiguais; perfis T laminados (NBR 15980, Tabela A.6)
- [ ] Áreas de cisalhamento e solver setorial geral (seções ramificadas)
- [ ] Tela de cadastro de perfil do usuário (v0.2)
