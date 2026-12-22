# ADR 0180 — Integração com o Revit: add-in e pacote de troca

- Situação: proposta (aguarda revisão do João)
- Data: 22/12/2026
- Frente: Revit (faixa 0180–0189). Roteiro: 10.1
- Relacionadas: ADR 0001 (desktop .NET), ADR 0150 (IFC), ADR 00197 e 0253 (peças de barras alinhadas), ADR 0256 (modelo de origem da ligação)

## Contexto

O João quer conversa nativa com o Revit: levar pilares, vigas, contraventamentos, níveis e, depois, as ligações padrão
de um programa para o outro e de volta, sem redesenhar. Ele usa o Revit 2026.

Três fatos definiram o desenho:

1. **O add-in roda dentro do Revit, no .NET dele.** O Revit 2025 e o 2026 usam .NET 8; o 2027, .NET 10. O núcleo do
   Reação é .NET 10 (ADR 0018) e não carrega no processo do Revit 2026. A Autodesk anunciou em 30/04/2026 a migração do
   2025 e do 2026 para .NET 10, sem data final na publicação.
2. **O Revit tem uma barra por elemento físico**: a viga contínua sobre três pilares é um elemento. O Reação precisa de
   um nó em cada encontro, então a mesma viga são duas barras.
3. **A volta precisa achar o elemento de origem**, senão cada ida e volta duplicaria o modelo.

## Decisões

1. **Troca por pacote.** O add-in e o Reação conversam por um arquivo JSON (`.rvtreacao`, `RevitPackage`), em metros, kN e
   radianos, com versão própria. O add-in só lê e escreve o Revit; o mapeamento fica em `Reacao.Interop/Revit`, em .NET 10, testado no CI
   sem o Revit. O arquivo do contrato (`RevitPackage.cs`) usa só a biblioteca padrão e é compilado nos dois lados.
2. **Add-in em `src/Reacao.Revit`, fora da solução**, em `net8.0-windows` para o Revit 2026, compilado contra os pacotes
   de referência da API publicados no NuGet (`Nice3point.Revit.Api.*`), que não vão junto na distribuição.
3. **Identidade pelo número da barra.** Ao exportar, o add-in grava no elemento do Revit (Extensible Storage) o número da
   barra no Reação, e o Reação respeita esse número. O formato `.reacao` não muda.
   Os números novos do Revit começam acima do maior que o Reação já usou, com folga para os trechos e as barras que ele
   criar (`RevitNumbering`); a cópia de um elemento recebe número próprio.
4. **Barra física dividida nos nós.** Na leitura, as pontas a menos de 5 mm viram um nó, a barra é dividida nos nós que
   caem sobre ela e os trechos viram uma peça (`MemberPiece`). O primeiro trecho guarda o número do elemento; os outros
   recebem números acima de todos. Na escrita, a peça de seção, material e giro iguais volta a ser uma barra, com o menor número.
5. **Direção da altura da seção em vez de ângulo.** O pacote leva o vetor da alma, e cada lado o converte para o seu
   ângulo. As convenções de giro dos dois programas são diferentes, sobretudo em pilar.
6. **Seções e materiais pelo nome, com reserva.** Perfil: catálogo do Reação ("W310X38.7" acha o "W 310 x 38,7"); senão, cotas do
   retângulo ou do círculo; senão, as propriedades do tipo de família. Material: aço da biblioteca pelo nome, concreto pelo
   fck, senão E e G do Revit. Sem isso a barra é pulada com aviso; nada é presumido.
7. **A volta nunca apaga.** O add-in compara o pacote com o projeto (`RevitPlan`), mostra o resumo e só então cria e
   atualiza. Barra que só existe no Revit é listada; tipo de família não carregado também, sem trocar por parecido.
8. **Torção solta nas duas pontas** (o "Pinned" do Revit) fica presa no início, porque a barra giraria no próprio eixo.

## Alternativas

- **Compilar o núcleo também em .NET 8** e carregá-lo no Revit: prende o núcleo à versão do Revit e arrisca conflito de
  bibliotecas dentro do processo.
- **Só IFC (ADR 0150):** já existe para o modelo analítico, mas não atualiza os elementos do Revit nem leva as ligações dele.
- **Canal ao vivo entre os dois programas:** pode vir depois, com o mesmo pacote. O arquivo funciona com um dos programas fechado.

## Próximas etapas

1. Contrato, mapeamento e comandos na aba Arquivo (feito).
2. Add-in do Revit 2026 (feito, falta testar no Revit).
3. Atualizar o modelo aberto no Reação pelo pacote, sem perder cargas e critérios.
4. Ligações padrão do Revit nos dois sentidos.

O teste dentro do Revit depende do computador do João.

## Fontes

- Autodesk Platform Services, "Call for preview testing: Revit 2026/2025 migration to .NET 10", 30/04/2026
  (<https://aps.autodesk.com/blog/call-preview-testing-revit-20262025-migration-net-10>).
- Autodesk, Revit 2027, "Migrating Revit to .NET 10"
  (<https://help.autodesk.com/cloudhelp/2027/ENU/Revit-WhatsNew/files/GUID-8D7A4715-EAF8-4BD1-BE78-061F900D0BCE.htm>).
- Autodesk, Revit 2026, "Standard Connections": 131 ligações
  (<https://help.autodesk.com/cloudhelp/2026/ENU/Revit-StructEng/files/GUID-FA242186-6216-40BA-9DC9-C2A347BE244D.htm>).
