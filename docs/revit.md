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
"W310X38.7" são o mesmo perfil. Falta só o tipo? O add-in o cria, duplicando outro da mesma família, e avisa antes de aplicar:

- Concreto retangular ou circular: qualquer família de concreto da mesma forma com os parâmetros `b` e `h` (só `b` na de
  pilar quadrado e na redonda). O tipo novo se chama "300 x 450 mm".
- Perfis formados a frio U, C, Z enrijecido, U duplo em caixão e cantoneira de abas iguais: as famílias do template do
  Supermercado Dubairro ("Perfil Tipo U - Simples", "Cantoneira - Simples" e as outras), com raios e centroide do catálogo.

Perfis W, tubos e barras redondas precisam do tipo carregado, porque as famílias deles não têm cotas editáveis.

## Conferir no Revit

A troca de barras e a armação do pilar como Rebar foram testadas no Revit 2026 em 22/12/2026. O exemplo
`docs/exemplos/pilar-revit.rvtreacao` é um pilar de 30 × 30 cm em dois lances de 3 m, com esforços só de demonstração, e
precisa de uma família de pilar de concreto quadrado ou retangular. Estes pontos ainda não foram conferidos dentro dele:

`docs/exemplos/ligacoes-revit.rvtreacao` traz oito ligações de aço para conferir a criação das ligações nativas.

- O giro da seção de pilares e de vigas com rotação da seção transversal.
- Os apoios e liberações do modelo analítico, e o escoamento e a ruptura do aço nos materiais criados.
- A criação dos tipos de perfil que faltam.
- O botão "Folha do pilar", que cria a folha de armação de cada pilar selecionado, e a escala menor para pilar alto ou largo.
- As ligações além das oito de `docs/exemplos/ligacoes-revit.rvtreacao`.

A folha do pilar segue o padrão do João: seção em 1:20 com os estribos e grampos desdobrados ao lado, Vista H e Vista B em
1:25, a barra longitudinal por fora com os comprimentos, as faixas de estribo cotadas e os níveis tracejados, tudo em cm. As
vistas, os vergalhões e as cotas acompanham o modelo; os desdobramentos, as chamadas e os níveis são linhas e textos da folha.
As cores e os traços ficam nos estilos de linha "Reação Contorno", "Reação Armadura" e "Reação Nível" e na cota "Reação cm",
que o projeto pode mudar.

Já conferidos nele: o material que falta criado com as propriedades do Reação e as oito ligações do exemplo. As ligações saem com as
medidas padrão do Revit: acerte chapas e parafusos pelo memorial.
