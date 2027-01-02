# Instruções para o Claude — Projeto Reação

Leia este arquivo antes de qualquer trabalho no repositório. Ele vale para todas as conversas, uma por módulo.

## O projeto

Software aberto de análise estrutural, inspirado no Autodesk React Structures. Mantenedor: João Ribeiro (Sardo Engenharia, Belém-PA). Projeto pessoal aberto ao público, voltado a engenheiros, estudantes e entusiastas, com normas brasileiras.

## Decisões fixas (não mudar sem nova ADR)

- Licença AGPL-3.0-or-later com CLA (`docs/adr/0002-licenca-agpl.md`).
- Aplicativo desktop em .NET 10 com Avalonia (ADR 0018); núcleo de cálculo em C# sem dependência de interface (`docs/adr/0001-plataforma-desktop-dotnet.md`).
- Idiomas PT-BR e EN-US. Código, nomes de tipos e commits podem ser em inglês ou português; documentação e mensagens ao usuário em PT-BR primeiro.
- Unidades consistentes no núcleo (padrão kN e m), eixos e sinais conforme `docs/convencoes.md` (Martha).
- Sem geração de pranchas (DWG de formas/detalhamento). Memoriais e relatórios sim.
- Integração com o Revit só na v1.0. IA (servidor MCP) na v0.3, validada no lançamento.
- A IA nunca produz número de engenharia: quem calcula é o solver. Ações do assistente são propostas e só entram no modelo após aprovação.

## Onde está cada coisa

- Roteiro e andamento da fase atual: `docs/roteiro.md`.
- Decisões: `docs/adr/`.
- Convenções: `docs/convencoes.md`.
- Benchmarks e fontes: `docs/benchmarks.md`.
- Limitações e pendências (práticas, médias e pesadas): `docs/limitacoes.md`.
- Bibliografia e capítulos por módulo: `docs/referencias.md`.
- Catálogos de perfis (formato dos arquivos e como cadastrar): `docs/catalogos.md`.
- Mapa mental completo (203 itens com caixas de marcar) e pesquisa de referência: dossiê "Reação — Dossiê de Referência" no Claude (link em `docs/referencias.md`).

## Regras de trabalho

1. Trabalhe num branch a partir do `main` e abra pull request. Nada vai para o `main` sem revisão do João.
2. Commit ou push só quando o João pedir.
3. Todo cálculo novo entra com teste: solução fechada ou exemplo de livro, com a fonte citada no teste (autor, edição, exemplo, página).
4. Verificação normativa cita o item da norma. Nunca copie texto de norma ABNT nem trechos de livros para o repositório.
5. Livros, normas e PDFs com direitos autorais nunca entram neste repositório (ele é público).
6. Rode `dotnet build` e `dotnet test` antes de entregar; os testes precisam passar.
7. Ao fim de cada conversa de módulo: atualize `docs/roteiro.md` e `docs/limitacoes.md` e, se houve decisão que cruza módulos, crie uma ADR.
8. Fale com o João em português do Brasil.
9. O CI calcula três modelos antes e depois de cada PR. Se o aproveitamento de alguma peça mudar de propósito, ponha na descrição do PR uma seção `## Resultados` com o que mudou e por quê, e repita só a parte que falhou. Se não era para mudar, corrija (`docs/vigia-de-resultados.md`).

## Comandos

```bash
dotnet build
dotnet test
```
