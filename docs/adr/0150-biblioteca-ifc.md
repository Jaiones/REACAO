# ADR 0150 — Biblioteca IFC: GeometryGymIFC (MIT) para o modelo analítico

- **Situação:** proposta (aguarda revisão do João)
- **Data:** 19/12/2026
- **Frente:** Interop (faixa 0150–0159). Roteiro: 6.1a; a 6.1b (exportar e importar) depende desta.

## Contexto

O roteiro da v0.6 pede troca de modelo por IFC: primeiro o modelo analítico (domínio estrutural do IFC:
`IfcStructuralAnalysisModel` com nós, barras, apoios e cargas), depois o físico. Ler e escrever IFC à mão (arquivo STEP
ISO 10303-21 com o esquema EXPRESS do IFC) é trabalho grande e sujeito a erro; o caminho usual é uma biblioteca. O
Reação é AGPL-3.0-or-later (ADR 0002), em .NET 10, e a biblioteca precisa poder ser distribuída junto com ele.

Candidatas, conferidas em 19/12/2026 nos pacotes publicados no NuGet (metadados `.nuspec` da última versão):

| Biblioteca | Pacote e versão | Licença | Plataforma | Observação |
| --- | --- | --- | --- | --- |
| GeometryGymIFC | `GeometryGymIFC_Core` 26.11.30 | MIT | net10.0 (também net6–8 e netstandard2.0), sem dependências | Um assembly (1,7 MB); IFC2x3, IFC4 e IFC4.3 ao mesmo tempo; tem todas as classes do domínio estrutural (`IfcStructuralAnalysisModel`, `IfcStructuralPointConnection`, `IfcStructuralCurveMember`, `IfcStructuralLoadCase`, `IfcStructuralPointAction`, `IfcStructuralLinearAction`, `IfcStructuralLoadSingleForce`, `IfcStructuralLoadLinearForce`, `IfcStructuralLoadTemperature` etc.) |
| xBIM Essentials | `Xbim.Essentials` 6.1.605 (`Xbim.Common`, `Xbim.Ifc4`, `Xbim.Ifc2x3`, `Xbim.Ifc4x3`, `Xbim.IO.*`) | CDDL-1.0 | netstandard2.0/2.1 e net8/net10 | Vários pacotes; depende de `Microsoft.Extensions.*`; armazenamento Esent só no Windows |
| IfcOpenShell | (C++ e Python) | LGPL-3.0 | sem pacote .NET mantido | Exigiria biblioteca nativa por plataforma ou processo Python à parte |
| Escrita própria | — | — | — | Meses para cobrir leitura STEP e o esquema; sem ganho para o usuário |

Fatos de licença que pesaram:

- **MIT** é permissiva e compatível com a GPL e a AGPL: o binário pode ir junto do Reação mantendo o aviso de
  copyright e a licença (a mesma situação do ACadSharp, ADR 0038, e do PdfPig, ADR 0095).
- **CDDL-1.0** é copyleft fraco por arquivo. A Free Software Foundation a classifica como licença livre, porém
  incompatível com a GNU GPL (lista de licenças da FSF, verbete "Common Development and Distribution License"); o mesmo
  raciocínio vale para a AGPL, que tem as mesmas condições de redistribuição da GPL v3 mais a do uso em rede. Distribuir
  o Reação ligado ao xBIM exigiria uma exceção de ligação na licença do Reação ou o consentimento dos autores do xBIM,
  o que não cabe num projeto aberto com CLA (ADR 0002) sem consulta jurídica.
- **LGPL-3.0** seria compatível, mas o IfcOpenShell não tem ligação .NET mantida; usá-lo seria uma ponte por processo
  externo em Python, como a do OpenSees, só para ler e escrever arquivo.

## Decisões

1. **Biblioteca: `GeometryGymIFC_Core`, MIT, versão fixa** (26.11.30 na primeira implementação; atualizações por PR,
   conferindo a licença no `.nuspec` a cada troca). Nenhuma biblioteca CDDL entra no Reação.
2. **Só no projeto novo `src/Reacao.Interop`**, pasta `Ifc/`. `Reacao.Core` e `Reacao.Solver` não referenciam a
   biblioteca (ADR 0001: núcleo sem dependência externa); o Interop converte entre o `StructuralModel` e as classes do
   IFC. O mesmo projeto recebe o DXF (6.2), da frente IA; quem chegar primeiro cria o projeto.
3. **Esquema padrão IFC4 (ADD2 TC1)**, que é o que os programas de cálculo exportam e leem com mais segurança no
   domínio estrutural. IFC2x3 só se aparecer pedido de usuário; IFC4.3 não traz nada novo para o modelo analítico de
   edifícios.
4. **Mapeamento do modelo analítico (6.1b)**, ida e volta:
   - nó → `IfcStructuralPointConnection` (vértice); apoio e mola → `IfcBoundaryNodeCondition` (rigidezes ou
     travamento por grau);
   - barra → `IfcStructuralCurveMember` (aresta entre dois nós, eixo de orientação pelo y local), seção e material
     pelas associações de perfil e material do IFC; rótulas e ligações semirrígidas por `IfcRelConnectsStructuralMember`
     com `IfcBoundaryNodeCondition`;
   - caso de carga → `IfcStructuralLoadCase` dentro do `IfcStructuralAnalysisModel`; carga nodal →
     `IfcStructuralPointAction` com `IfcStructuralLoadSingleForce`; carga distribuída na barra →
     `IfcStructuralCurveAction` com `IfcStructuralLoadLinearForce`; carga concentrada na barra →
     `IfcStructuralCurveAction` do tipo DISCRETE com a posição; temperatura → `IfcStructuralLoadTemperature`;
   - unidades: o arquivo vai em SI (N, m, Pa, kg), como a biblioteca declara; na leitura, converte pelos prefixos SI
     de comprimento e de força declarados no arquivo;
   - barra de treliça, tirante e escora pelo `PredefinedType` do membro (`PIN_JOINED_MEMBER`, `TENSION_MEMBER`,
     `COMPRESSION_MEMBER`); natureza do caso pelo `ActionType` e, exata, pelo `Purpose`.

   O que não tiver equivalente no IFC fica de fora com aviso na exportação (combinações, cascas, gradiente de
   temperatura, seção variável etc.); só o peso específico do material, sem propriedade padrão, vai num conjunto
   próprio (`Pset_ReacaoMaterial`). Cada caso fica numa linha de `docs/limitacoes.md`.
5. **Teste de ida e volta**: exportar, ler de volta e comparar o modelo e a análise do motor (mesmos deslocamentos e
   esforços); e ler um arquivo IFC4 do domínio estrutural gerado por outro programa, quando houver um de licença livre
   para guardar nos testes.
6. **Aviso de terceiros**: o pacote entra no `THIRD-PARTY-NOTICES.md` com versão, licença e uso.

## Consequências

- Uma dependência nova, MIT, sem dependências transitivas, só no Interop.
- O formato `.reacao` não muda: o IFC é importação e exportação, não formato de gravação.
- Se a GeometryGym mudar de licença numa versão futura, a versão fixa continua MIT; a troca de versão confere isso.
- O modelo físico (pilares, vigas e lajes como `IfcColumn`, `IfcBeam`, `IfcSlab`) fica para depois do analítico, na
  mesma biblioteca.

## Fontes

- NuGet, `GeometryGymIFC_Core` 26.11.30: licença `MIT`, projeto <https://github.com/GeometryGym/GeometryGymIFC>
  (<https://www.nuget.org/packages/GeometryGymIFC_Core>).
- NuGet, `Xbim.Ifc4` e `Xbim.Common` 6.1.605: licença `CDDL-1.0`, projeto <https://github.com/xBimTeam/XbimEssentials>
  (<https://www.nuget.org/packages/Xbim.Essentials>).
- Free Software Foundation, "Various Licenses and Comments about Them", verbete CDDL
  (<https://www.gnu.org/licenses/license-list.html#CDDL>).
- buildingSMART, IFC4 ADD2 TC1, domínio estrutural (`IfcStructuralAnalysisDomain`)
  (<https://standards.buildingsmart.org/IFC/RELEASE/IFC4/ADD2_TC1/HTML/>).
