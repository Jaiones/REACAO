# Add-in do Revit

Leva pilares, vigas, contraventamentos, níveis, eixos e apoios do Revit 2026 para o Reação e traz as barras de volta. As
decisões estão na [ADR 0180](adr/0180-integracao-com-o-revit.md) e o que falta, em [limitações](limitacoes.md).

## Instalar

1. Compile com `dotnet build src/Reacao.Revit -c Release` (ou use o zip pronto).
2. Em `%AppData%\Autodesk\Revit\Addins\2026`, ponha o `Reacao.addin` e, numa pasta `Reacao` ao lado dele, a
   `Reacao.Revit.dll`. No zip baixado da internet, antes de extrair, marque Desbloquear nas propriedades do arquivo.
3. Abra o Revit. Ele pergunta se carrega o add-in, que não é assinado. O painel Reação fica na aba Suplementos.

## Dentro de outro add-in

Quem já tem um add-in do Revit 2026, como o SardoAddin, não precisa do `Reacao.addin`:

1. Referencie `src/Reacao.Revit/Reacao.Revit.csproj` (ou a `Reacao.Revit.dll`) no projeto dele, em .NET 8, e entregue a
   DLL na mesma pasta.
2. No `OnStartup`, chame `Reacao.Revit.ReacaoRibbon.AddTo(painel)` com o painel onde os botões devem aparecer.
3. Remova o `Reacao.addin` avulso, se estiver instalado, para os botões não aparecerem duas vezes.

Antes de entregar esse add-in a terceiros, veja a parte de licença da ADR 0180.

## Usar

1. No Revit, **Enviar ao Reação** grava um pacote `.rvtreacao`. As barras ganham um número, guardado no elemento.
2. No Reação, **Arquivo > Importar do Revit** abre o pacote como projeto novo. A viga que passa por vários pilares é
   dividida nos nós e vira uma peça.
   Com o modelo já aberto no Reação, use **Arquivo > Atualizar pelo Revit**: posições, perfis, materiais, giro e barras
   novas vêm do Revit; cargas e critérios ficam. É um passo só do desfazer.
3. Depois de mudar perfis ou posições, **Arquivo > Exportar para o Revit** grava outro pacote.
4. No Revit, **Receber do Reação** mostra quantas barras serão criadas e atualizadas e só aplica com a sua confirmação.
   Nada é apagado, e Ctrl+Z desfaz tudo de uma vez.

O perfil precisa ter a família carregada no Revit. O nome casa sem diferenciar espaço, vírgula e ponto: "W 310 x 38,7" e
"W310X38.7" são o mesmo perfil.

## Conferir no primeiro teste

Estes pontos dependem do Revit e só foram compilados, não executados:

- O giro da seção de pilares e de vigas com rotação da seção transversal.
- A altura dos pilares pelos níveis de base e de topo.
- As propriedades dos materiais e os apoios e liberações do modelo analítico.
- A segunda ida e volta sem mudança: o resumo deve dizer zero barras a criar e zero a atualizar.
