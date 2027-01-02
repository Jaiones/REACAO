using System.Text.Json;
using System.Text.Json.Serialization;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Core.IO;

/// <summary>
/// Arquivo de modelo do Reação (extensão <c>.reacao</c>): JSON em UTF-8 com o modelo completo — nós, materiais,
/// seções, barras, apoios, cascas, diafragmas e casos de carga. Não guarda resultados (são recalculados) nem
/// unidades (o núcleo trabalha com unidades consistentes; a interface grava as suas preferências à parte).
/// O campo <c>format</c> é a versão do formato: um arquivo de versão mais nova que a do programa é recusado.
/// <para>
/// Versão 2 (ADR 0038): natureza, ocorrência e classes de cada caso de carga, casos de imperfeição, grupos de
/// cargas, tipo e descrição das combinações e critérios de projeto. Arquivos da versão 1 são lidos e migrados na
/// memória; a gravação é sempre na versão atual. Use <see cref="FromJson(string, out FileMigration?)"/> para saber
/// o que a migração fez.
/// </para>
/// <para>
/// Versão 3 (ADR 0046): eixos estruturais e níveis com nome (só referência de desenho) e, em cada seção, o eixo
/// que ficou no y local e o perfil de catálogo de origem. Arquivos das versões 1 e 2 são migrados na memória.
/// </para>
/// <para>
/// Versão 4 (ADR 0047): dados gerais do projeto (<c>project</c>). Arquivos anteriores são migrados; o bloco
/// provisório <c>projeto</c> que a interface gravava até então (ADR 0021) é lido, passa para os dados do projeto e
/// some na próxima gravação.
/// </para>
/// <para>
/// Versão 9 (ADR 0039): vistas com nome (<c>vistas</c>): tipo, plano, linha de corte, pontos do plano, elementos e
/// câmera. Só desenho; o cálculo as ignora. Arquivos anteriores ficam sem vistas e a chave só aparece quando há alguma.
/// </para>
/// <para>
/// Versão 12 (ADR 0056): pares de contraventamento (<c>bracingPairs</c>, cada um com os números das duas barras) e
/// seções intermediárias da barra (<c>stations</c>: posição a partir do início, em m, e índice da seção), para
/// mísulas e altura variável por trechos. Arquivos anteriores ficam sem pares e sem seções intermediárias; as chaves
/// só aparecem quando há algum.
/// </para>
/// <para>
/// Versão 11 (ADR 0038, revisão de 08/12): seção composta. O <c>profile</c> da seção ganha a disposição
/// (<c>arrangement</c>), a forma de ligação (<c>connection</c>) e os dados adicionais (<c>data</c>, em mm), além do
/// perfil-base (<c>catalog</c> e <c>designation</c>). Arquivos anteriores ficam com perfis simples.
/// </para>
/// <para>
/// Versão 10 (ADR 0038, revisão de 06/12): máscaras DWG de lançamento (<c>mascaras</c>): caminho do desenho, escala,
/// base, origem, ligada e camadas escondidas. Só desenho. Arquivos anteriores ficam sem máscaras e a chave só aparece
/// quando há alguma.
/// </para>
/// <para>
/// Versão 13 (ADR 0057): máximo de iterações do P-Delta (<c>analysis.pDelta.maxIterations</c>), divisões por barra
/// (<c>analysis.memberDivisions</c>) e segundo perfil da seção composta (<c>profile.second</c>, designação). Arquivos
/// anteriores ficam com 50 iterações, barras inteiras e todas as peças com o perfil-base.
/// </para>
/// <para>
/// Versão 14 (ADR 0058): critérios de projeto por material e tipo de barra (<c>designCriteria</c>) e, na barra, o
/// critério com os campos próprios (<c>criterion</c>: nome, <c>own</c> e opções). Na migração, cada barra de aço passa a
/// herdar do critério do seu tipo, com tudo o que tinha de diferente como ajuste próprio: o projeto da barra não muda.
/// </para>
/// <para>
/// Versão 15 (ADR 0059): dados do vento pela NBR 6123 (<c>wind</c>), origem de cada caso de vento gerado
/// (<c>windOrigin</c>: direção e Cpi) e uso de cada piso na redução da NBR 6120 (<c>loadReductionFloors</c>: cota, uso e
/// redutível). Arquivos anteriores ficam sem vento e com os pisos no uso padrão da tela.
/// </para>
/// <para>
/// Versão 16 (ADR 0240): imperfeição geométrica por desaprumo no cálculo (<c>analysis.imperfection</c>: x, y e razão) e
/// casos sísmicos por espectro (<c>seismicCases</c>), com o espectro sempre por pontos e os parâmetros da norma em
/// <c>source</c>. Arquivos anteriores ficam sem imperfeição e sem casos sísmicos.
/// </para>
/// <para>
/// Versão 17 (ADR 0241): papel da placa (<c>plates[].kind</c>, parede) e cor do caso (<c>loadCases[].color</c>).
/// Versão 18 (ADR 0242): ligações de aço (<c>connections</c>, com o tipo em <c>type</c>). Arquivos anteriores ficam
/// sem ligações.
/// Versão 19 (ADR 0243): tipo de laje (<c>plates[].slabSystem</c>) e regiões da laje (<c>plates[].regions</c>).
/// Placa sem <c>slabSystem</c> é maciça, como antes.
/// Versão 20 (ADR 0244): ligação genérica (<c>type</c> "generic") com a lista ordenada <c>operations</c>, cada uma com
/// <c>op</c> = plate, bolts, weld ou cut.
/// Versão 21 (ADR 0245): <c>inertiaPerMeter</c>, <c>selfWeight</c> e <c>stripWidth</c> no <c>slabSystem</c> (alveolar e
/// steel deck), opcionais.
/// Versão 22 (ADR 0246): resultados do túnel virtual por direção (<c>windTunnel</c>), com os campos da janela do
/// escoamento em listas planas de números numa linha só.
/// Versão 23 (ADR 0247): base de pilar (<c>type</c> "columnBase", com <c>column</c>) e emenda ("splice", com
/// <c>memberA</c> e <c>memberB</c>), sem face; operações <c>hole</c>, <c>anchors</c> e <c>cope</c> na ligação genérica.
/// Versão 24 (ADR 0248): fundações do módulo Fundações (<c>foundations</c>: sapatas isolada, de divisa e associada e
/// bloco sobre estacas, com as armaduras adotadas).
/// </para>
/// <para>
/// Versão 25 (ADR 0249): propriedades por operação da ligação genérica (nome, ligada, chapa retangular, cantos,
/// "encostada a", face e lado), enrijecedor, relação de contato, bloco de concreto e modelo de cálculo por barra.
/// </para>
/// <para>
/// Versão 26 (ADR 0250): armaduras editadas das barras de concreto (<c>reinforcements</c>: inferior, superior,
/// estribos e barras do pilar; nulo = automática).
/// </para>
/// <para>
/// Versão 27 (ADR 0251): nas peças de parafusos, chumbadores e contato da ligação genérica a barra entra como −id; a
/// leitura dos formatos anteriores troca o sinal pela regra do 26 (chapa já criada na primeira vez, senão barra).
/// </para>
/// <para>
/// Versão 28 (ADR 0252): operação <c>extend</c> da ligação genérica (prolonga a barra além do nó, o "Ajustar barra").
/// </para>
/// <para>
/// Versão 29 (ADR 0253): grupos de barras do usuário (<c>memberGroups</c>) e peças definidas à mão (<c>pieces</c>, ADR
/// 00197), cada um com nome e barras; uma barra num grupo só e numa peça só. Corte da ligação pela face de uma peça
/// (<c>part</c> no <c>cut</c>).
/// </para>
/// <para>
/// Versão 30 (ADR 0254): a solda da ligação genérica aceita barra como peça soldada (<c>part</c> = −id), para a viga
/// soldada direto no pilar; enrijecedor com posição negativa na continuação do pilar.
/// </para>
/// <para>
/// Versão 31 (ADR 0255): peça da ligação em plano inclinado (<c>tilt</c> na posição: giro em torno do eixo u).
/// </para>
/// <para>
/// Versão 32 (ADR 0256): perfil adicional (<c>profile</c>), plano de referência (<c>plane</c>), prolongamento até uma
/// peça (<c>part</c> no <c>extend</c>) e abertura no perfil (<c>hole</c> na barra −id, com <c>width</c>/<c>height</c> e <c>face</c>), modelo pronto de origem da ligação genérica (<c>template</c>).
/// </para>
/// <para>
/// Versão 33 (ADR 0257): fator da rigidez à flexão da placa (<c>stiffnessFactor</c>, NBR 6118 15.7.3) e coeficiente de
/// atrito e excentricidade do vento (<c>wind.friction</c>, <c>wind.eccentric</c>).
/// </para>
/// <para>
/// Versão 34 (ADR 0258): armaduras adotadas das lajes (<c>slabReinforcements</c>: por placa, malhas inferior e superior
/// em x e y locais, com diâmetro e espaçamento).
/// </para>
/// <para>
/// Versão 35 (ADR 0259): cabos de pós-tração da laje (<c>plates[].tendons</c>: traçado, excentricidades, força no
/// macaco, caso de carga, perdas e dados do aço).
/// </para>
/// <para>
/// Versão 36 (ADR 0260): abertura dominante do vento (<c>wind.dominantOpening</c>: pano e razão de áreas), nula quando
/// não há.
/// </para>
/// <para>
/// Versão 37 (ADR 0261): perfis do usuário usados no modelo (<c>profiles</c>: designação, formato, cotas em mm, material
/// e classe da madeira), que valem no modelo sobre o cadastro do computador.
/// </para>
/// <para>
/// Versão 38 (ADR 0262): aterro sobre a fundação (<c>foundations[].fillHeight</c> em m e <c>fillUnitWeight</c> em kN/m³),
/// nulos quando não há.
/// </para>
/// <para>
/// Versão 39 (ADR 0263): efeito construtivo na análise (<c>analysis.constructionSequence</c>), omitido quando é falso.
/// </para>
/// <para>
/// Versão 40 (ADR 0264): peças compostas de madeira (<c>timberBuiltUps</c>, por barra) e ligações de madeira nos nós
/// (<c>timberJoints</c>: pinos ou entalhe), para a NBR 7190-1:2022.
/// </para>
/// <para>
/// Versão 41 (ADR 0265): edificações vizinhas (<c>neighborBuildings</c>: contorno da base em lista plana x, y, o z do
/// terreno e a altura), para o vento (NBR 6123 6.4.4) e o túnel virtual.
/// </para>
/// <para>
/// Versão 42 (ADR 0266): coeficiente de atrito base–solo da fundação (<c>foundations[].soilFriction</c>), nulo quando não
/// informado.
/// </para>
/// <para>
/// Versão 43 (ADR 0267): sapata piramidal (<c>foundations[].edgeHeight</c>, altura na borda, e <c>topMargin</c>, folga do
/// topo em volta do pilar); sem eles, a sapata tem altura constante.
/// </para>
/// <para>
/// Versão 44 (ADR 0268): estacas em grupo (<c>pileGroups</c>); sem a lista, as molas das estacas são independentes.
/// </para>
/// <para>
/// Versão 45 (ADR 0269): largura extra da barra só ao vento (<c>members[].windExtraWidth</c>, m), omitida quando zero.
/// </para>
/// <para>
/// Versão 46 (ADR 0270): atrito das coberturas isoladas (<c>wind.isolatedFriction</c>), nulo = o valor da edição.
/// </para>
/// <para>
/// Versão 47 (ADR 0271): furos na alma da barra (<c>members[].webOpenings</c>: posição, deslocamento no z local, largura,
/// altura, forma, raio do canto e reforço), omitidos quando não há.
/// </para>
/// <para>
/// Versão 48 (ADR 0272): resistência característica e classe do material (<c>materials[].fck</c> em kN/m² e
/// <c>materials[].grade</c>), omitidas quando nulas; sem elas a norma segue pela classe no nome.
/// </para>
/// <para>
/// Versão 49 (ADR 0273): redução das cargas variáveis de uso nos pilares (<c>analysis.loadReduction</c>, NBR 6120:2019,
/// 6.12), omitida quando é falsa; os pisos continuam em <c>loadReductionFloors</c> (formato 15).
/// </para>
/// <para>
/// Versão 50 (ADR 0274): nível das correções contra a segurança com que o projeto foi conferido (<c>fixLevel</c>),
/// omitido quando nulo; gravar repete o valor lido, nunca o nível atual.
/// </para>
/// <para>
/// Versão 52 (ADR 0276): posição do plano da placa na espessura (<c>plates[].alignment</c>: <c>Top</c> ou <c>Bottom</c>),
/// só para o desenho; omitida no meio (padrão).
/// </para>
/// <para>
/// Versão 64 (ADR 0288): estaca do bloco pela sondagem (<c>foundations[].pile</c>: <c>type</c>, <c>length</c> em m e <c>spt</c>, com <c>n</c> e
/// <c>soil</c> de cada metro), omitida quando só há a carga digitada.
/// </para>
/// <para>
/// Versão 65 (ADR 0122): faixas da carga do pano (<c>loadCases[].panelLoads[].bands</c>: <c>axis</c>, <c>steps</c> com
/// <c>from</c> e <c>value</c>, e <c>reference</c>), com que o gerador de vento leva as zonas das Tabelas 6 e 7 até as barras;
/// omitidas na carga uniforme.
/// </para>
/// <para>
/// Versão 66 (ADR 0289): perna do filete do pilar na placa de base (<c>weldLeg</c> na ligação "columnBase", m), omitida
/// quando é de 6 mm.
/// </para>
/// <para>
/// Versão 70 (ADR 0294): cálice do pilar pré-moldado (<c>foundations[].socket</c>: <c>embedment</c>, <c>wall</c> e <c>gap</c>, m, e
/// <c>interface</c>), omitido quando não há.
/// </para>
/// <para>
/// Versão 68 (ADR 0291): correções contra a segurança sem número que o projeto já tem (<c>fixes</c>, nomes), ao lado do
/// <c>fixLevel</c>; omitida quando não há.
/// </para>
/// <para>
/// Versão 67 (ADR 0290): pré-laje treliçada com capa (<c>slabSystem.type</c> <c>PrecastPlank</c>, com <c>direction</c>, <c>topping</c>,
/// <c>product</c> e <c>ribSpacing</c> = distância entre treliças).
/// </para>
/// <para>
/// Versão 72 (ADR 0295): quem segura as travessas da sapata corrida de divisa, em <c>stripFootings[].tie</c>: <c>innerNodes</c> (pilares) ou
/// <c>innerStrip</c> (outra sapata corrida), omitidos quando não informados.
/// </para>
/// <para>
/// Versão 69 (ADR 0293): sapatas corridas sob parede (<c>stripFootings</c>, com <c>wall</c> = número da parede de concreto do modelo ou
/// <c>dead</c> e <c>live</c> em kN/m), omitidas quando não há.
/// </para>
/// <para>
/// Versão 63 (ADR 0287): barras de cima curtas da viga alavanca, na posição "viga superior curta" de <c>foundations[].bars</c>, com
/// <c>length</c> (m, da divisa à ponta), omitido nas demais.
/// </para>
/// <para>
/// Versão 62 (ADR 0286): empuxo de terra ou de água na placa (<c>loadCases[].platePressures[].gradient</c>, kN/m³, e
/// <c>surface</c>, cota do nível em m), omitidos na carga uniforme.
/// </para>
/// <para>
/// Versão 61 (ADR 0283): escadas (<c>stairs</c>: <c>id</c>, <c>start</c>, <c>end</c>, <c>width</c>, <c>risers</c>, <c>thickness</c>,
/// patamares, cargas, fck e barra) e a carga delas nos casos (<c>loadCases[].stairLoads</c>: <c>stair</c>, <c>dead</c> e
/// <c>live</c>, fatores), omitidas quando não há.
/// </para>
/// <para>
/// Versão 60 (ADR 0282): carga em linha na placa (<c>loadCases[].plateLineLoads</c>: <c>plate</c>, <c>start</c> e <c>end</c>
/// em m, <c>value</c> em kN/m na vertical), omitida quando não há.
/// </para>
/// <para>
/// Versão 59 (ADR 0281): seção da viga alavanca da sapata de divisa (<c>foundations[].leverBeam</c>: <c>width</c> e
/// <c>height</c>, m), omitida quando nula, e as barras dela em <c>foundations[].bars</c>, nas posições que começam com "viga".
/// </para>
/// <para>
/// Versão 74 (ADR 0297): item da biblioteca de cargas que deu a carga (<c>source</c>: <c>item</c>, <c>name</c>, <c>weight</c>,
/// <c>unit</c> e <c>factor</c>) nas cargas de laje, de pano, em linha na laje e distribuídas em barra; omitido na carga digitada.
/// O cálculo não usa o campo.
/// </para>
/// <para>
/// Versão 73 (ADR 0296): produto de inércia da seção nos eixos locais (<c>sections[].productOfInertia</c>, m⁴), omitido quando
/// zero. Cantoneira e Z passam a fletir nos eixos principais; arquivo antigo tira o valor do catálogo no cálculo.
/// </para>
/// <para>
/// Versão 71 (ADR 0292): radier, laje sobre o solo: coeficiente de reação (<c>plates[].foundationModulus</c>, kN/m³) e tensão
/// admissível (<c>plates[].soilPressure</c>, kN/m²), omitidos quando nulos.
/// </para>
/// <para>
/// Versão 58 (ADR 0280): nó viga–pilar com dimensão na análise, trecho rígido (<c>analysis.rigidJoints</c>) e pilar alongado
/// (<c>analysis.flexibleWideColumns</c>), omitidos quando falsos (barras de eixo a eixo, como antes).
/// </para>
/// <para>
/// Versão 57 (ADR 0121): força de arrasto global do vento (<c>wind.globalDrag</c>: <c>alongX</c>, <c>alongY</c> e
/// <c>highTurbulence</c>; NBR 6123:2023, 6.1.2), omitida quando o vento é pelas faces (padrão).
/// </para>
/// <para>
/// Versão 56 (ADR 0279): laje apoiada nas vigas e paredes sem continuidade (<c>plates[].hinged</c>), gravado só quando
/// verdadeiro.
/// </para>
/// <para>
/// Versão 55 (ADR 0278): fator da rigidez à torção da casca da laje (<c>plates[].twistFactor</c>, de 0 exclusive a 1), omitido
/// quando é 1.
/// </para>
/// <para>
/// Versão 54 (ADR 00200): vigota biapoiada na treliçada e na vigota (<c>slabSystem.pinnedRibs</c>), omitida quando falsa
/// (nervura engastada na viga, como antes).
/// </para>
/// <para>
/// Versão 51 (ADR 0275): armadura negativa (<c>negativeRebar</c>, m²/m), cobrimento dela (<c>negativeCover</c>, m) e
/// armadura transversal (<c>transverseRebar</c>, m²/m) no <c>slabSystem</c>, para o momento negativo e a punção da laje
/// mista; omitidos quando nulos.
/// </para>
/// <para>
/// Versão 5 (ADR 0048): motor oficial da análise (<c>analysis.engine</c>: <c>reacao</c>, <c>opensees</c> ou
/// <c>comparacao</c>), omitido quando é o padrão. Arquivos anteriores ficam com o motor do Reação.
/// </para>
/// </summary>
public static class ModelFile
{
    /// <summary>Versão atual do formato.</summary>
    public const int FormatVersion = 74;

    /// <summary>Extensão dos arquivos de modelo.</summary>
    public const string Extension = ".reacao";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Save(StructuralModel model, string path) => File.WriteAllText(path, ToJson(model));

    /// <summary>A ligação como fica no arquivo (comparar ligações iguais sem conhecer cada tipo).</summary>
    public static string ConnectionJson(SteelConnection c) => JsonSerializer.Serialize(ConnectionDto.From(c), Options);

    public static StructuralModel Load(string path) => FromJson(File.ReadAllText(path));

    /// <summary>Lê o arquivo e informa a migração feita, se o arquivo era de versão anterior.</summary>
    public static StructuralModel Load(string path, out FileMigration? migration) => FromJson(File.ReadAllText(path), out migration);

    /// <summary>Modelo em texto JSON.</summary>
    public static string ToJson(StructuralModel model)
    {
        var materials = new List<Material>();
        var sections = new List<Section>();
        int Index<T>(List<T> list, T item) where T : class
        {
            var i = list.FindIndex(x => ReferenceEquals(x, item) || x.Equals(item));
            if (i < 0)
            {
                list.Add(item);
                i = list.Count - 1;
            }

            return i;
        }

        static double?[] Connection(EndConnection c) =>
            c.Stiffnesses.Select(k => double.IsPositiveInfinity(k) ? (double?)null : k).ToArray();
        static double[]? Vector(Vector3 v) => v.IsZero ? null : new[] { v.X, v.Y, v.Z };
        static double[] Full(Vector3 v) => new[] { v.X, v.Y, v.Z };

        var file = new FileDto
        {
            Format = FormatVersion,
            Space = model.Space,
            Nodes = model.Nodes.OrderBy(n => n.Id).Select(n => new NodeDto(n.Id, n.X, n.Y, n.Z)).ToList(),
            Members = model.Members.OrderBy(m => m.Id).Select(m => new MemberDto
            {
                Id = m.Id,
                Start = m.Start.Id,
                End = m.End.Id,
                Section = Index(sections, m.Section),
                Material = Index(materials, m.Material),
                Behavior = m.Behavior,
                RollAngle = m.RollAngle,
                ConnectionAtStart = m.ConnectionAtStart == EndConnection.Rigid ? null : Connection(m.ConnectionAtStart),
                ConnectionAtEnd = m.ConnectionAtEnd == EndConnection.Rigid ? null : Connection(m.ConnectionAtEnd),
                OffsetAtStart = Vector(m.OffsetAtStart),
                OffsetAtEnd = Vector(m.OffsetAtEnd),
                WarpingRestraint = m.WarpingRestraint,
                SectionAtEnd = m.SectionAtEnd is null ? null : Index(sections, m.SectionAtEnd),
                Stations = m.SectionStations is { Count: > 0 } st ? st.Select(x => new StationDto(x.Position, Index(sections, x.Section))).ToList() : null,
                InertiaVariation = m.InertiaVariation,
                AxialLimit = m.AxialLimit,
                Foundation = m.Foundation,
                Modifiers = m.Modifiers,
                Design = m.Design is { IsDefault: false } d ? d : null,
                Criterion = LinkDto(model, m.Criterion),
                Placement = PlacementDto.From(m.Placement),
                WindExtraWidth = m.WindExtraWidth > 0 ? m.WindExtraWidth : null,
                WebOpenings = m.WebOpenings.Count > 0 ? m.WebOpenings : null,
            }).ToList(),
            Supports = model.Supports.OrderBy(s => s.Node.Id).Select(s => new SupportDto
            {
                Node = s.Node.Id,
                Fixes = s.Fixes.ToArray(),
                Springs = s.Springs.Any(k => k != 0) ? s.Springs.ToArray() : null,
                Axes = s.Axes?.Cast<double>().ToArray(),
            }).ToList(),
            Shells = model.Shells.OrderBy(s => s.Id).Select(s => new ShellDto
            {
                Id = s.Id,
                Nodes = s.Nodes.Select(n => n.Id).ToArray(),
                Thickness = s.Thickness,
                Material = Index(materials, s.Material),
                ThinPlate = s.ThinPlate,
                BendingThickness = s.BendingThickness,
                Modifiers = s.Modifiers,
                FoundationModulus = s.FoundationModulus,
                FoundationContact = s.FoundationContact,
                Orthotropy = s.Orthotropy,
                MaterialDirection = s.MaterialDirection is { } d ? Full(d) : null,
            }).ToList(),
            Solids = model.Solids.OrderBy(x => x.Id)
                .Select(x => new SolidDto(x.Id, x.Nodes.Select(n => n.Id).ToArray(), Index(materials, x.Material))).ToList(),
            Diaphragms = model.Diaphragms.Select(d => new DiaphragmDto(d.Name, d.Nodes.Select(n => n.Id).ToArray())).ToList(),
            RigidBodies = model.RigidBodies.Select(d => new DiaphragmDto(d.Name, d.Nodes.Select(n => n.Id).ToArray())).ToList(),
            EqualConstraints = model.EqualConstraints
                .Select(d => new EqualDto(d.Name, d.Nodes.Select(n => n.Id).ToArray(), d.Dofs.ToArray())).ToList(),
            Combinations = model.Combinations.Select(c => new CombinationDto(
                c.Name,
                c.Terms.Select(t => new TermDto(IndexOfCase(model, t.Case, c.Name), t.Factor)).ToArray(),
                c.Kind,
                c.Description)).ToList(),
            Project = model.Project.IsEmpty ? null : new ProjectDto
            {
                Work = model.Project.Work,
                Client = model.Project.Client,
                Location = model.Project.Location,
                Engineer = model.Project.Engineer,
                Registration = model.Project.Registration,
                Revision = model.Project.Revision,
                Date = model.Project.Date,
                Description = model.Project.Description,
            },
            Analysis = model.Analysis.IsDefault ? null : AnalysisDto.From(model),
            Wind = model.Wind,
            SeismicCases = model.SeismicCases.Count == 0 ? null : model.SeismicCases.Select(SeismicDto.From).ToList(),
            WindTunnel = model.WindTunnel.Count == 0 ? null : model.WindTunnel.Select(TunnelDto.From).ToList(),
            NeighborBuildings = model.NeighborBuildings.Count == 0 ? null : model.NeighborBuildings.Select(NeighborDto.From).ToList(),
            Foundations = model.Foundations.Where(f => f.Nodes.All(id => model.FindNode(id) is not null)).ToList() is { Count: > 0 } foundations ? foundations : null,
            PileGroups = model.PileGroups.Where(g => g.Nodes.All(id => model.FindNode(id) is not null)).ToList() is { Count: > 0 } piles ? piles : null,
            StripFootings = model.StripFootings.Where(s => s.Wall is null || model.Plates.Any(p => p.Id == s.Wall && p.Kind == PlateKind.Wall)).ToList() is { Count: > 0 } strips ? strips : null,
            Reinforcements = model.Reinforcements.Where(r => model.FindMember(r.Member) is not null).ToList() is { Count: > 0 } bars ? bars : null,
            SlabReinforcements = model.SlabReinforcements.Where(r => model.FindPlate(r.Plate) is not null).ToList() is { Count: > 0 } meshes ? meshes : null,
            TimberBuiltUps = model.TimberBuiltUps.Where(t => model.FindMember(t.Member) is not null).ToList() is { Count: > 0 } builtUps ? builtUps : null,
            TimberJoints = model.TimberJoints.Where(j => model.FindNode(j.Node) is not null && j.Members.All(id => model.FindMember(id) is not null))
                .ToList() is { Count: > 0 } joints ? joints : null,
            Profiles = model.ProfileDefinitions.Count == 0 ? null : model.ProfileDefinitions.ToList(),
            Connections = model.Connections
                .Where(c => model.FindNode(c.Node) is not null && (c is ColumnBaseConnection || c.SupportingMember == 0 ? [c.SupportedMember] : new[] { c.SupportingMember, c.SupportedMember }).Concat((c as GenericConnection)?.OtherMembers ?? []).All(id => model.FindMember(id) is not null))
                .Select(ConnectionDto.From).ToList() is { Count: > 0 } connections ? connections : null,
            Stairs = model.Stairs.Count == 0 ? null : model.Stairs.Select(StairDto.From).ToList(),
            LoadReductionFloors = model.LoadReductionFloors.Count == 0 ? null : model.LoadReductionFloors.OrderByDescending(f => f.Elevation).ToList(),
            FixLevel = model.SavedFixLevel?.Level,
            Fixes = model.SavedFixLevel is { Later.Length: > 0 } fixes ? fixes.LaterNames.ToList() : null,
            Assistant = model.AssistantLog.Count == 0 ? null : model.AssistantLog.ToList(),
            BracingPairs = model.BracingPairs.Count == 0 ? null : model.BracingPairs.Select(p => new[] { p.MemberA, p.MemberB }).ToList(),
            DesignCriteria = model.DesignCriteria.Count == 0
                ? null
                : model.DesignCriteria.Select(c => c with { Options = Sorted(c.Options) }).ToList(),
            DeflectionGroups = model.DeflectionGroups.Select(g => g with { Members = g.Members.Where(id => model.FindMember(id) is not null).ToList() })
                .Where(g => g.Members.Count > 0).ToList() is { Count: > 0 } deflections ? deflections : null,
            MemberGroups = model.MemberGroups.Select(g => g with { Members = g.Members.Where(id => model.FindMember(id) is not null).ToList() })
                .Where(g => g.Members.Count > 0).ToList() is { Count: > 0 } memberGroups ? memberGroups : null,
            Pieces = model.Pieces.Select(x => x with { Members = x.Members.Where(id => model.FindMember(id) is not null).ToList() })
                .Where(x => x.Members.Count >= 2).ToList() is { Count: > 0 } pieces ? pieces : null,
            Plates = model.Plates.Count == 0 ? null : model.Plates.Select(x => new PlateDto
            {
                Id = x.Id,
                Name = x.Name,
                Outline = x.Outline.Select(Full).ToArray(),
                Openings = x.Openings?.Select(o => o.Select(Full).ToArray()).ToArray(),
                Thickness = x.Thickness,
                Material = Index(materials, x.Material),
                MeshSize = x.MeshSize,
                LocalAxisX = x.LocalAxisX is { } ax ? Full(ax) : null,
                Kind = x.Kind == PlateKind.Slab ? null : x.Kind,
                StiffnessFactor = x.StiffnessFactor == 1 ? null : x.StiffnessFactor,
                TwistFactor = x.TwistFactor == 1 ? null : x.TwistFactor,
                Hinged = x.Hinged ? true : null,
                FoundationModulus = x.FoundationModulus,
                SoilPressure = x.SoilPressure,
                Alignment = x.Alignment == PlateAlignment.Middle ? null : x.Alignment,
                Tendons = x.Tendons is { Count: > 0 } tendons
                    ? tendons.Select(t => new SlabTendonDto
                    {
                        Name = t.Name, Path = t.Path.Select(Full).ToArray(), Eccentricities = t.Eccentricities.ToArray(),
                        JackingForce = t.JackingForce, LoadCase = t.LoadCase, Friction = t.Friction, Wobble = t.Wobble,
                        AnchorSlip = t.AnchorSlip, ElasticShortening = t.ElasticShortening, LongTermLosses = t.LongTermLosses,
                        BothEnds = t.BothEnds ? true : null, Area = t.Area, Strands = t.Strands, Fptk = t.Fptk, Fpyk = t.Fpyk,
                        Ep = t.Ep == 195e6 ? null : t.Ep, Bonded = t.Bonded ? true : null,
                        Prestressing = t.Prestressing, TransferAge = t.TransferAge, Cover = t.Cover,
                    }).ToList()
                    : null,
                SlabSystem = x.System is { } sys ? new SlabSystemDto
                {
                    Type = sys.Type, Direction = sys.Direction is { } dir ? Full(dir) : null, TwoWay = sys.TwoWay ? true : null,
                    RibSpacing = sys.RibSpacing, RibWidth = sys.RibWidth, TotalHeight = sys.TotalHeight, Topping = sys.Topping,
                    Filler = sys.Filler, Product = sys.Product, Composite = sys.Composite ? true : null,
                    InertiaPerMeter = sys.InertiaPerMeter, SelfWeight = sys.SelfWeight, StripWidth = sys.StripWidth,
                    NegativeRebar = sys.NegativeRebar, NegativeCover = sys.NegativeCover, TransverseRebar = sys.TransverseRebar,
                    PinnedRibs = sys.PinnedRibs ? true : null,
                } : null,
                Regions = x.Regions is { Count: > 0 } regions
                    ? regions.Select(r => new SlabRegionDto { Kind = r.Kind, Outline = r.Outline.Select(Full).ToArray(), Thickness = r.Thickness, Offset = r.Offset }).ToList()
                    : null,
            }).ToList(),
            LoadPanels = model.LoadPanels.Count == 0 ? null : model.LoadPanels.Select(x => new PanelDto
            {
                Id = x.Id,
                Name = x.Name,
                Outline = x.Outline.Select(Full).ToArray(),
                Distribution = x.Distribution,
                SpanDirection = x.SpanDirection is { } sd ? Full(sd) : null,
                Members = x.Members?.ToArray(),
            }).ToList(),
            GridAxes = model.GridAxes.Count == 0
                ? null
                : model.GridAxes.Select(a => new GridAxisDto(a.Name, a.StartX, a.StartY, a.EndX, a.EndY, a.MinZ, a.MaxZ)).ToList(),
            Levels = model.Levels.Count == 0 ? null : model.Levels.ToList(),
            Layers = model.Layers.Count == 0 ? null : model.Layers.Select(l => LayerDto.From(model, l)).ToList(),
            Views = model.Views.Count == 0 ? null : model.Views.ToList(),
            Underlays = model.Underlays.Count == 0 ? null : model.Underlays.ToList(),
            LoadGroups = model.LoadGroups.Select(g => new GroupDto(
                g.Name, g.Relation, g.Cases.Select(c => IndexOfCase(model, c, g.Name)).ToArray())).ToList(),
            Criteria = model.Criteria is { } criteria
                ? new CriteriaDto
                {
                    Code = criteria.Code,
                    Level = criteria.Level,
                    Options = new SortedDictionary<string, string>(criteria.Options, StringComparer.Ordinal),
                    Overrides = criteria.Overrides.ToList(),
                }
                : null,
            LoadCases = model.LoadCases.Select(lc => new LoadCaseDto
            {
                Name = lc.Name,
                Description = string.IsNullOrEmpty(lc.Description) ? null : lc.Description,
                IncludeSelfWeight = lc.IncludeSelfWeight,
                SelfWeightFactor = lc.SelfWeightFactor,
                Nature = lc.Nature,
                Occurrence = lc.Occurrence,
                GammaClass = lc.GammaClass,
                PsiClass = lc.PsiClass,
                Imperfection = lc.Imperfection is { } imp
                    ? new ImperfectionDto(IndexOfCase(model, imp.Source, lc.Name), imp.Direction, imp.Angle)
                    : null,
                WindOrigin = lc.WindOrigin,
                Color = lc.Color,
                NodalLoads = lc.NodalLoads.Select(l => new NodalDto(l.Node.Id, new[] { l.Fx, l.Fy, l.Fz, l.Mx, l.My, l.Mz })).ToList(),
                UniformLoads = lc.UniformLoads.Select(l => new UniformDto(l.Member.Id, l.Direction, l.Value, l.Projected, l.Source)).ToList(),
                DistributedLoads = lc.DistributedLoads
                    .Select(l => new DistributedDto(l.Member.Id, l.Direction, l.StartValue, l.EndValue, l.StartPosition, l.EndPosition, l.Projected, l.Source)).ToList(),
                PointLoads = lc.PointLoads.Select(l => new PointDto(l.Member.Id, l.Direction, l.Value, l.Position)).ToList(),
                PointMoments = lc.PointMoments.Select(l => new PointDto(l.Member.Id, l.Direction, l.Value, l.Position)).ToList(),
                DistributedMoments = lc.DistributedMoments
                    .Select(l => new DistributedDto(l.Member.Id, l.Direction, l.StartValue, l.EndValue, l.StartPosition, l.EndPosition, false)).ToList(),
                SupportDisplacements = lc.SupportDisplacements.Select(l => new NodalDto(l.Node.Id, l.Values.ToArray())).ToList(),
                TemperatureLoads = lc.TemperatureLoads
                    .Select(l => new MemberTemperatureDto(l.Member.Id, l.Uniform, l.GradientY, l.GradientZ, l.UniformAtEnd)).ToList(),
                Elongations = lc.Elongations.Select(l => new ElongationDto(l.Member.Id, l.Value)).ToList(),
                ShellPressures = lc.ShellPressures
                    .Select(l => new ShellPressureDto(l.Shell.Id, l.Value, l.Direction, l.NodeValues?.ToArray(), l.Follower)).ToList(),
                ShellTemperatures = lc.ShellTemperatures.Select(l => new ShellTemperatureDto(l.Shell.Id, l.Uniform, l.Gradient)).ToList(),
                ShellPointLoads = lc.ShellPointLoads.Select(l => new ShellPointDto(l.Shell.Id, Full(l.Point), Full(l.Force))).ToList(),
                SolidFaceLoads = lc.SolidFaceLoads.Select(l => new SolidFaceDto(l.Solid.Id, l.Face, Full(l.Traction))).ToList(),
                SolidTemperatures = lc.SolidTemperatures.Select(l => new SolidTemperatureDto(l.Solid.Id, l.Uniform)).ToList(),
                SolidPressures = lc.SolidPressures.Select(l => new SolidPressureDto(l.Solid.Id, l.Face, l.Value, l.Follower)).ToList(),
                ShellEdgeLoads = lc.ShellEdgeLoads
                    .Select(l => new ShellEdgeDto(l.Shell.Id, l.Edge, Full(l.Force), l.ForceAtEnd is { } f ? Full(f) : null)).ToList(),
                PlatePressures = lc.PlatePressures.Where(l => model.FindPlate(l.Plate) is not null).ToList() is { Count: > 0 } pp ? pp : null,
                PlateLineLoads = lc.PlateLineLoads.Where(l => model.FindPlate(l.Plate) is not null)
                    .Select(l => new PlateLineDto(l.Plate, Full(l.Start), Full(l.End), l.Value, l.Source)).ToList() is { Count: > 0 } ll ? ll : null,
                PanelLoads = lc.PanelLoads.Where(l => model.FindLoadPanel(l.Panel) is not null).ToList() is { Count: > 0 } pl ? pl : null,
                StairLoads = lc.StairLoads.Where(l => model.Stairs.Any(s => s.Id == l.Stair)).ToList() is { Count: > 0 } sl ? sl : null,
            }).ToList(),
        };
        file.Materials = materials;
        file.Sections = sections;
        return JsonSerializer.Serialize(file, Options);
    }

    private static SortedDictionary<string, string>? Sorted(IReadOnlyDictionary<string, string>? options) =>
        options is { Count: > 0 } o ? new SortedDictionary<string, string>(o.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal) : null;

    /// <summary>Ligação ao critério como vai no arquivo: campos na ordem de <see cref="MemberDesign.Fields"/>; a ligação a um critério que saiu do modelo cai.</summary>
    private static CriterionLink? LinkDto(StructuralModel model, CriterionLink? link)
    {
        if (link is null || model.FindDesignCriterion(link.Name) is not { } c)
            return null;
        var own = MemberDesign.Fields.Where(f => link.Own?.Contains(f) == true).ToList();
        return new CriterionLink(c.Name) { Own = own.Count == 0 ? null : own, Options = Sorted(link.Options) };
    }

    /// <summary>Nome do critério de migração de uma barra de aço pelo tipo dela (formato 14).</summary>
    private static string SteelCriterionName(MemberRole role) => role switch
    {
        MemberRole.Column => "Aço, pilar",
        MemberRole.Beam => "Aço, viga",
        MemberRole.Brace => "Aço, contravento",
        MemberRole.Purlin => "Aço, terça ou longarina",
        MemberRole.Tie => "Aço, tirante",
        _ => "Aço, genérica",
    };

    /// <summary>Modelo a partir do texto JSON de um arquivo <c>.reacao</c>.</summary>
    public static StructuralModel FromJson(string json) => FromJson(json, out _);

    /// <summary>
    /// Modelo a partir do texto JSON de um arquivo <c>.reacao</c>. Quando o arquivo é de versão anterior,
    /// <paramref name="migration"/> descreve o que foi convertido; quando já é da versão atual, fica nulo.
    /// </summary>
    public static StructuralModel FromJson(string json, out FileMigration? migration)
    {
        migration = null;
        FileDto? file;
        try
        {
            file = JsonSerializer.Deserialize<FileDto>(json, Options);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException(Explain(json, e), e);
        }

        if (file is null || file.Format < 1)
        {
            throw new InvalidDataException("O arquivo não é um modelo do Reação (falta a versão do formato).");
        }

        if (file.Format > FormatVersion)
        {
            throw new InvalidDataException(
                $"O arquivo foi gravado por uma versão mais nova do Reação (formato {file.Format}; este programa lê até o formato {FormatVersion}).");
        }

        static Vector3 Vector(double[]? v) => v is null ? Vector3.Zero : new Vector3(v[0], v[1], v[2]);
        static EndConnection Connection(double?[]? c) => c is null
            ? EndConnection.Rigid
            : new EndConnection(
                c[0] ?? double.PositiveInfinity, c[1] ?? double.PositiveInfinity, c[2] ?? double.PositiveInfinity,
                c[3] ?? double.PositiveInfinity, c[4] ?? double.PositiveInfinity, c[5] ?? double.PositiveInfinity);

        // Lista gravada como null (arquivo editado à mão) é recusada com a lista nomeada, em vez de cair mais adiante.
        if (file.Sections is null || file.Nodes is null || file.Members is null || file.Materials is null)
            throw new InvalidDataException("O arquivo está danificado: falta a lista de nós, barras, seções ou materiais.");
        if (file.Sections.Any(x => x is null) || file.Materials.Any(x => x is null))
            throw new InvalidDataException("O arquivo está danificado: há seção ou material vazio na lista.");
        foreach (var mat in file.Materials)
        {
            if (mat.Fy is { } fy && !(fy > 0 && double.IsFinite(fy)) || mat.Fu is { } fu && !(fu > 0 && double.IsFinite(fu)))
                throw new InvalidDataException($"Material \"{mat.Name}\": f_y e f_u precisam ser maiores que zero.");
            if (mat.Fu < mat.Fy)
                throw new InvalidDataException($"Material \"{mat.Name}\": f_u não pode ser menor que f_y.");
            if (mat.Fck is { } fck && !(fck > 0 && double.IsFinite(fck)))
                throw new InvalidDataException($"Material \"{mat.Name}\": f_ck precisa ser maior que zero.");
            if (mat.Grade is { } grade && string.IsNullOrWhiteSpace(grade))
                throw new InvalidDataException($"Material \"{mat.Name}\": a classe está em branco.");
        }

        // Seção composta (formato 11): disposição e ligação vêm juntas, e os dados são finitos e não negativos.
        foreach (var s in file.Sections)
        {
            if (s.Profile is not { } r)
                continue;
            if ((r.Arrangement is null) != (r.Connection is null))
                throw new InvalidDataException($"Seção \"{s.Name}\": a disposição e a ligação vão juntas no perfil composto.");
            if (r.Second is not null && (r.Arrangement is null || string.IsNullOrWhiteSpace(r.Second)))
                throw new InvalidDataException($"Seção \"{s.Name}\": o segundo perfil só existe numa disposição composta e precisa da designação.");
            if (r.Data?.Any(kv => !double.IsFinite(kv.Value) || kv.Value < 0) == true)
                throw new InvalidDataException($"Seção \"{s.Name}\": dados da disposição inválidos.");
        }

        try
        {
            var model = new StructuralModel(file.Space);
            foreach (var n in file.Nodes)
            {
                model.AddNode(n.Id, n.X, n.Y, n.Z);
            }

            foreach (var c in file.DesignCriteria ?? new())
            {
                if (model.FindDesignCriterion(c.Name) is not null)
                    throw new InvalidDataException($"O critério de projeto \"{c.Name}\" está repetido.");
                model.SetDesignCriterion(c);
            }

            var linked = 0;
            foreach (var m in file.Members)
            {
                var link = m.Criterion;
                if (link is not null)
                {
                    if (model.FindDesignCriterion(link.Name) is null)
                        throw new InvalidDataException($"A barra {m.Id} aponta para o critério de projeto \"{link.Name}\", que não existe.");
                    if (link.Own?.FirstOrDefault(f => !MemberDesign.Fields.Contains(f)) is { } bad)
                        throw new InvalidDataException($"A barra {m.Id} ajusta o campo \"{bad}\", que não é do projeto da barra.");
                }
                else if (file.Format < 14 && file.Materials[m.Material].Kind == MaterialKind.Steel)
                {
                    // Migração: a barra herda do critério do tipo dela, com o que tinha de diferente como ajuste próprio.
                    var design = m.Design ?? MemberDesign.Default;
                    var criterion = model.FindDesignCriterion(SteelCriterionName(design.Role))
                        ?? model.SetDesignCriterion(new DesignCriterion(SteelCriterionName(design.Role), MaterialKind.Steel, MemberDesign.Default with { Role = design.Role }));
                    var own = criterion.Design.Differences(design);
                    link = new CriterionLink(criterion.Name) { Own = own.Count == 0 ? null : own };
                    linked++;
                }

                if (m.WindExtraWidth is { } extra && !(extra >= 0 && double.IsFinite(extra)))
                    throw new InvalidDataException($"Barra {m.Id}: a largura extra ao vento precisa ser um número maior ou igual a zero.");

                model.AddMember(new Member(
                    m.Id, model.GetNode(m.Start), model.GetNode(m.End), file.Sections[m.Section], file.Materials[m.Material], m.Behavior)
                {
                    RollAngle = m.RollAngle,
                    ConnectionAtStart = Connection(m.ConnectionAtStart),
                    ConnectionAtEnd = Connection(m.ConnectionAtEnd),
                    OffsetAtStart = Vector(m.OffsetAtStart),
                    OffsetAtEnd = Vector(m.OffsetAtEnd),
                    WarpingRestraint = m.WarpingRestraint,
                    SectionAtEnd = m.SectionAtEnd is { } s ? file.Sections[s] : null,
                    SectionStations = m.Stations?.Select(x => new SectionStation(x.Position, file.Sections[x.Section])).ToList(),
                    InertiaVariation = m.InertiaVariation,
                    AxialLimit = m.AxialLimit,
                    Foundation = m.Foundation,
                    Modifiers = m.Modifiers,
                    Design = m.Design,
                    Criterion = link,
                    Placement = m.Placement?.ToPlacement(),
                    WindExtraWidth = m.WindExtraWidth ?? 0,
                    WebOpenings = m.WebOpenings ?? [],
                });
                if (m.WebOpenings is { Count: > 0 } openings)
                {
                    var added = model.GetMember(m.Id);
                    foreach (var o in openings)
                        if (o?.Problem(added.Length, added.Section.Bounds) is { } problem)
                            throw new InvalidDataException($"Barra {m.Id}: {(o is null ? "furo vazio" : problem)}.");
                }
            }

            foreach (var s in file.Supports)
            {
                double[,]? axes = null;
                if (s.Axes is { } a)
                {
                    axes = new double[3, 3];
                    for (var i = 0; i < 9; i++)
                    {
                        axes[i / 3, i % 3] = a[i];
                    }
                }

                model.AddSupport(new Support(model.GetNode(s.Node), s.Fixes, s.Springs) { Axes = axes });
            }

            foreach (var s in file.Shells)
            {
                var n = s.Nodes.Select(model.GetNode).ToArray();
                var material = file.Materials[s.Material];
                var shell = n.Length == 3
                    ? new ShellElement(s.Id, n[0], n[1], n[2], s.Thickness, material)
                    {
                        ThinPlate = s.ThinPlate, BendingThickness = s.BendingThickness, Modifiers = s.Modifiers, FoundationModulus = s.FoundationModulus, FoundationContact = s.FoundationContact,
                        Orthotropy = s.Orthotropy, MaterialDirection = s.MaterialDirection is null ? null : Vector(s.MaterialDirection),
                    }
                    : new ShellElement(s.Id, n[0], n[1], n[2], n[3], s.Thickness, material)
                    {
                        ThinPlate = s.ThinPlate, BendingThickness = s.BendingThickness, Modifiers = s.Modifiers, FoundationModulus = s.FoundationModulus, FoundationContact = s.FoundationContact,
                        Orthotropy = s.Orthotropy, MaterialDirection = s.MaterialDirection is null ? null : Vector(s.MaterialDirection),
                    };
                model.AddShell(shell);
            }

            foreach (var x in file.Solids)
            {
                model.AddSolid(new SolidElement(x.Id, x.Nodes.Select(model.GetNode).ToArray(), file.Materials[x.Material]));
            }

            var walls = 0;
            foreach (var x in file.Plates ?? new())
            {
                if (x.StiffnessFactor is { } factor && !(factor > 0 && factor <= 1))
                    throw new InvalidDataException($"Placa {x.Id}: o fator de rigidez à flexão vai de 0 (exclusive) a 1.");
                if (x.TwistFactor is { } twist && !(twist > 0 && twist <= 1))
                    throw new InvalidDataException($"Placa {x.Id}: o fator de rigidez à torção vai de 0 (exclusive) a 1.");
                var outline = x.Outline.Select(Vector).ToList();
                // Antes do formato 17 a placa não tinha papel: a de plano vertical era a parede.
                var kind = x.Kind ?? (file.Format < 17 && outline.Count >= 3 && Plate.IsVertical(outline) ? PlateKind.Wall : PlateKind.Slab);
                walls += file.Format < 17 && kind == PlateKind.Wall ? 1 : 0;
                model.SetPlate(new Plate(x.Id, outline, x.Thickness, file.Materials[x.Material], x.MeshSize)
                {
                    Name = x.Name,
                    Openings = x.Openings?.Select(o => (IReadOnlyList<Vector3>)o.Select(Vector).ToList()).ToList(),
                    LocalAxisX = x.LocalAxisX is null ? null : Vector(x.LocalAxisX),
                    Kind = kind,
                    System = x.SlabSystem is { } sys ? new SlabSystem(sys.Type)
                    {
                        Direction = sys.Direction is null ? null : Vector(sys.Direction), TwoWay = sys.TwoWay ?? false,
                        RibSpacing = sys.RibSpacing, RibWidth = sys.RibWidth, TotalHeight = sys.TotalHeight, Topping = sys.Topping,
                        Filler = sys.Filler, Product = sys.Product, Composite = sys.Composite ?? false,
                        InertiaPerMeter = sys.InertiaPerMeter, SelfWeight = sys.SelfWeight, StripWidth = sys.StripWidth,
                    NegativeRebar = sys.NegativeRebar, NegativeCover = sys.NegativeCover, TransverseRebar = sys.TransverseRebar,
                    PinnedRibs = sys.PinnedRibs == true,
                    } : null,
                    Regions = x.Regions?.Select(r => new SlabRegion(r.Kind, r.Outline.Select(Vector).ToList()) { Thickness = r.Thickness, Offset = r.Offset }).ToList(),
                    StiffnessFactor = x.StiffnessFactor ?? 1,
                    TwistFactor = x.TwistFactor ?? 1,
                    Hinged = x.Hinged ?? false,
                    FoundationModulus = x.FoundationModulus,
                    SoilPressure = x.SoilPressure,
                    Alignment = x.Alignment ?? PlateAlignment.Middle,
                    Tendons = x.Tendons?.Select(t => new SlabTendon(t.Name ?? "", (t.Path ?? []).Select(Vector).ToList(), t.Eccentricities ?? [],
                        t.JackingForce, t.LoadCase ?? "")
                    {
                        Friction = t.Friction, Wobble = t.Wobble, AnchorSlip = t.AnchorSlip, ElasticShortening = t.ElasticShortening,
                        LongTermLosses = t.LongTermLosses, BothEnds = t.BothEnds ?? false, Area = t.Area, Strands = t.Strands,
                        Fptk = t.Fptk, Fpyk = t.Fpyk, Ep = t.Ep ?? 195e6, Bonded = t.Bonded ?? false, Prestressing = t.Prestressing,
                        TransferAge = t.TransferAge, Cover = t.Cover,
                    }).ToList(),
                });
            }

            model.Stairs = (file.Stairs ?? new()).Select(s => s.ToRun()).ToList();
            if (model.Stairs.SelectMany(s => s.Validate()).FirstOrDefault() is { } stairError)
                throw new InvalidDataException(stairError);
            if (model.Stairs.GroupBy(s => s.Id).FirstOrDefault(g => g.Count() > 1) is { } twin)
                throw new InvalidDataException($"A escada {twin.Key} aparece duas vezes.");

            foreach (var x in file.LoadPanels ?? new())
            {
                model.SetLoadPanel(new LoadPanel(x.Id, x.Outline.Select(Vector).ToList(), x.Distribution)
                {
                    Name = x.Name,
                    SpanDirection = x.SpanDirection is null ? null : Vector(x.SpanDirection),
                    Members = x.Members,
                });
            }

            foreach (var d in file.Diaphragms)
            {
                model.AddDiaphragm(d.Name, d.Nodes.Select(model.GetNode).ToArray());
            }

            foreach (var c in file.LoadCases)
            {
                var lc = new LoadCase(c.Name, c.IncludeSelfWeight)
                {
                    Description = c.Description ?? string.Empty,
                    SelfWeightFactor = c.SelfWeightFactor,
                    Nature = c.Nature,
                    Occurrence = c.Occurrence,
                    GammaClass = c.GammaClass,
                    PsiClass = c.PsiClass,
                    WindOrigin = c.WindOrigin,
                    Color = c.Color is null || StructuralModel.IsColor(c.Color)
                        ? c.Color
                        : throw new InvalidOperationException($"Caso \"{c.Name}\": cor \"{c.Color}\" inválida; use #RRGGBB."),
                };
                foreach (var l in c.NodalLoads)
                {
                    lc.Add(new NodalLoad(model.GetNode(l.Node), l.Values[0], l.Values[1], l.Values[2], l.Values[3], l.Values[4], l.Values[5]));
                }

                foreach (var l in c.UniformLoads)
                {
                    lc.Add(new MemberUniformLoad(model.GetMember(l.Member), l.Direction, l.Value, l.Projected) { Source = l.Source });
                }

                foreach (var l in c.DistributedLoads)
                {
                    lc.Add(new MemberDistributedLoad(
                        model.GetMember(l.Member), l.Direction, l.StartValue, l.EndValue, l.StartPosition, l.EndPosition, l.Projected) { Source = l.Source });
                }

                foreach (var l in c.PointLoads)
                {
                    lc.Add(new MemberPointLoad(model.GetMember(l.Member), l.Direction, l.Value, l.Position));
                }

                foreach (var l in c.PointMoments)
                {
                    lc.Add(new MemberPointMoment(model.GetMember(l.Member), l.Direction, l.Value, l.Position));
                }

                foreach (var l in c.DistributedMoments)
                {
                    lc.Add(new MemberDistributedMoment(
                        model.GetMember(l.Member), l.Direction, l.StartValue, l.EndValue, l.StartPosition, l.EndPosition));
                }

                foreach (var l in c.SupportDisplacements)
                {
                    lc.Add(new SupportDisplacement(
                        model.GetNode(l.Node), l.Values[0], l.Values[1], l.Values[2], l.Values[3], l.Values[4], l.Values[5]));
                }

                foreach (var l in c.TemperatureLoads)
                {
                    lc.Add(new MemberTemperatureLoad(model.GetMember(l.Member), l.Uniform, l.GradientY, l.GradientZ, l.UniformAtEnd));
                }

                foreach (var l in c.Elongations)
                {
                    lc.Add(new MemberElongation(model.GetMember(l.Member), l.Value));
                }

                foreach (var l in c.ShellPressures)
                {
                    lc.Add(new ShellPressure(model.GetShell(l.Shell), l.Value, l.Direction) { NodeValues = l.NodeValues, Follower = l.Follower });
                }

                foreach (var l in c.ShellTemperatures)
                {
                    lc.Add(new ShellTemperature(model.GetShell(l.Shell), l.Uniform, l.Gradient));
                }

                foreach (var l in c.ShellPointLoads)
                {
                    lc.Add(new ShellPointLoad(model.GetShell(l.Shell), Vector(l.Point), Vector(l.Force)));
                }

                foreach (var l in c.ShellEdgeLoads)
                {
                    lc.Add(new ShellEdgeLoad(model.GetShell(l.Shell), l.Edge, Vector(l.Force))
                    {
                        ForceAtEnd = l.ForceAtEnd is null ? null : Vector(l.ForceAtEnd),
                    });
                }

                foreach (var l in c.SolidFaceLoads)
                {
                    lc.Add(new SolidFaceLoad(model.GetSolid(l.Solid), l.Face, Vector(l.Traction)));
                }

                foreach (var l in c.SolidTemperatures)
                {
                    lc.Add(new SolidTemperature(model.GetSolid(l.Solid), l.Uniform));
                }

                foreach (var l in c.SolidPressures)
                {
                    lc.Add(new SolidPressure(model.GetSolid(l.Solid), l.Face, l.Value) { Follower = l.Follower });
                }

                foreach (var l in c.PlatePressures ?? new())
                {
                    if (l.Gradient is not null && l.Surface is null)
                        throw new InvalidDataException($"Caso \"{lc.Name}\": o empuxo na placa {l.Plate} não tem a cota do nível.");
                    lc.Add(l);
                }

                foreach (var l in c.PlateLineLoads ?? new())
                {
                    lc.Add(new PlateLineLoad(l.Plate, Vector(l.Start), Vector(l.End), l.Value) { Source = l.Source });
                }

                foreach (var l in c.StairLoads ?? new())
                {
                    if (model.Stairs.All(s => s.Id != l.Stair))
                        throw new InvalidDataException($"Caso \"{lc.Name}\": a escada {l.Stair} não existe.");
                    lc.Add(l);
                }

                foreach (var l in c.PanelLoads ?? new())
                {
                    if (l.Bands?.Error() is { } bandError)
                        throw new InvalidDataException($"Caso \"{lc.Name}\", pano {l.Panel}: {bandError}.");
                    lc.Add(l);
                }

                model.AddLoadCase(lc);
            }

            foreach (var d in file.RigidBodies)
            {
                model.AddRigidBody(d.Name, d.Nodes.Select(model.GetNode).ToArray());
            }

            foreach (var d in file.EqualConstraints)
            {
                model.AddEqualConstraint(d.Name, d.Dofs, d.Nodes.Select(model.GetNode).ToArray());
            }

            for (var i = 0; i < file.LoadCases.Count; i++)
            {
                if (file.LoadCases[i].Imperfection is { } imp)
                {
                    if (imp.Source == i)
                    {
                        throw new ArgumentException($"O caso de imperfeição \"{file.LoadCases[i].Name}\" aponta para ele mesmo.");
                    }

                    model.LoadCases[i].Imperfection = new ImperfectionLink(model.LoadCases[imp.Source], imp.Direction, imp.Angle);
                }
            }

            foreach (var c in file.Combinations)
            {
                model.AddCombination(new LoadCombination(c.Name, c.Terms.Select(t => (model.LoadCases[t.Case], t.Factor)).ToList())
                {
                    Kind = c.Kind,
                    Description = c.Description,
                });
            }

            var fromLegacyBlock = false;
            if (file.Project is { } project)
            {
                model.Project = project.ToInfo();
            }
            else if (file.Projeto is { } legacy)
            {
                model.Project = legacy.ToInfo();
                fromLegacyBlock = !model.Project.IsEmpty;
            }

            if (file.Analysis is { } analysis)
            {
                var engine = AnalysisEngine.Reacao;
                if (analysis.Engine is { } code && !AnalysisSettings.TryParse(code, out engine))
                {
                    throw new InvalidDataException(
                        $"Motor de análise \"{code}\" desconhecido (o Reação conhece reacao, opensees e comparacao).");
                }

                model.Analysis = analysis.ToSettings(model, engine);
                if (model.Analysis.Validate() is { Count: > 0 } errors)
                {
                    throw new InvalidDataException(errors[0]);
                }
            }

            if (file.SeismicCases is { } seismic)
            {
                if (seismic.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
                    throw new InvalidDataException($"O caso sísmico \"{twice.Key}\" está repetido.");
                model.SeismicCases = seismic.Select(c => c.ToCase()).ToList();
            }

            if (file.NeighborBuildings is { } neighbors)
            {
                model.NeighborBuildings = neighbors.Select(n => n.ToBuilding()).ToList();
                if (model.NeighborBuildings.SelectMany(n => n.Validate()).FirstOrDefault() is { } neighborError)
                    throw new InvalidDataException(neighborError);
            }

            if (file.WindTunnel is { } tunnel)
            {
                model.WindTunnel = tunnel.Select(t => t.ToDirection()).ToList();
                if (model.WindTunnel.SelectMany(t => t.Validate()).FirstOrDefault() is { } tunnelError)
                    throw new InvalidDataException(tunnelError);
                if (model.WindTunnel.GroupBy(t => t.Direction).FirstOrDefault(g => g.Count() > 1) is { } twiceDirection)
                    throw new InvalidDataException($"Túnel virtual: direção {twiceDirection.Key:0.##}° repetida.");
            }

            if (file.Foundations is { } footings)
            {
                if (footings.GroupBy(f => f.Id).FirstOrDefault(g => g.Count() > 1) is { } twiceFooting)
                    throw new InvalidDataException($"A fundação {twiceFooting.Key} está repetida.");
                foreach (var f in footings)
                {
                    if (f.Columns is null)
                        throw new InvalidDataException($"Fundação {f.Id}: faltam os pilares.");
                    if (f.Validate() is { Count: > 0 } footingErrors)
                        throw new InvalidDataException(footingErrors[0]);
                    foreach (var id in f.Nodes)
                        if (model.FindNode(id) is null)
                            throw new InvalidDataException($"Fundação {f.Id}: o nó {id} não existe.");
                }

                model.Foundations = footings;
            }

            if (file.PileGroups is { } pileGroups)
            {
                if (pileGroups.GroupBy(g => g.Id).FirstOrDefault(g => g.Count() > 1) is { } twiceGroup)
                    throw new InvalidDataException($"O grupo de estacas {twiceGroup.Key} está repetido.");
                foreach (var g in pileGroups)
                {
                    if (g.Validate() is { Count: > 0 } groupErrors)
                        throw new InvalidDataException(groupErrors[0]);
                    foreach (var id in g.Nodes)
                        if (model.FindNode(id) is null)
                            throw new InvalidDataException($"Grupo de estacas {g.Id}: o nó {id} não existe.");
                }

                model.PileGroups = pileGroups;
            }

            if (file.StripFootings is { } strips)
            {
                if (strips.GroupBy(s => s.Id).FirstOrDefault(g => g.Count() > 1) is { } twiceStrip)
                    throw new InvalidDataException($"A sapata corrida {twiceStrip.Key} está repetida.");
                foreach (var s in strips)
                {
                    if (s.Validate() is { Count: > 0 } stripErrors)
                        throw new InvalidDataException(stripErrors[0]);
                    if (s.Wall is { } wall && !model.Plates.Any(p => p.Id == wall && p.Kind == PlateKind.Wall))
                        throw new InvalidDataException($"Sapata corrida {s.Id}: a parede {wall} não existe.");
                }

                model.StripFootings = strips;
            }

            if (file.Reinforcements is { } reinforcements)
            {
                if (reinforcements.GroupBy(r => r.Member).FirstOrDefault(g => g.Count() > 1) is { } twiceBars)
                    throw new InvalidDataException($"A armadura da barra {twiceBars.Key} está repetida.");
                foreach (var r in reinforcements)
                {
                    if (model.FindMember(r.Member) is null)
                        throw new InvalidDataException($"Armadura: a barra {r.Member} não existe.");
                    if (r.Validate() is { Count: > 0 } barErrors)
                        throw new InvalidDataException(barErrors[0]);
                }

                model.Reinforcements = reinforcements;
            }

            if (file.SlabReinforcements is { } slabBars)
            {
                if (slabBars.GroupBy(r => r.Plate).FirstOrDefault(g => g.Count() > 1) is { } twicePlates)
                    throw new InvalidDataException($"A armadura da placa {twicePlates.Key} está repetida.");
                foreach (var r in slabBars)
                {
                    if (model.FindPlate(r.Plate) is null)
                        throw new InvalidDataException($"Armadura: a placa {r.Plate} não existe.");
                    if (r.Validate() is { Count: > 0 } slabErrors)
                        throw new InvalidDataException(slabErrors[0]);
                }

                model.SlabReinforcements = slabBars;
            }

            if (file.TimberBuiltUps is { } builtUps)
            {
                if (builtUps.GroupBy(t => t.Member).FirstOrDefault(g => g.Count() > 1) is { } twiceBuiltUp)
                    throw new InvalidDataException($"A peça composta da barra {twiceBuiltUp.Key} está repetida.");
                foreach (var t in builtUps)
                {
                    if (model.FindMember(t.Member) is null)
                        throw new InvalidDataException($"Peça composta de madeira: a barra {t.Member} não existe.");
                    if (t.Validate() is { Count: > 0 } builtUpErrors)
                        throw new InvalidDataException(builtUpErrors[0]);
                }

                model.TimberBuiltUps = builtUps;
            }

            if (file.TimberJoints is { } timberJoints)
            {
                if (timberJoints.GroupBy(j => j.Id).FirstOrDefault(g => g.Count() > 1) is { } twiceJoint)
                    throw new InvalidDataException($"A ligação de madeira {twiceJoint.Key} está repetida.");
                foreach (var j in timberJoints)
                {
                    if (model.FindNode(j.Node) is null)
                        throw new InvalidDataException($"Ligação de madeira {j.Id}: o nó {j.Node} não existe.");
                    if (j.Members?.FirstOrDefault(id => model.FindMember(id) is null) is { } missing && missing != 0)
                        throw new InvalidDataException($"Ligação de madeira {j.Id}: a barra {missing} não existe.");
                    if (j.Validate() is { Count: > 0 } jointErrors)
                        throw new InvalidDataException(jointErrors[0]);
                }

                model.TimberJoints = timberJoints;
            }

            if (file.Profiles is { } profiles)
            {
                if (profiles.GroupBy(x => x.Designation).FirstOrDefault(g => g.Count() > 1) is { } twiceProfile)
                    throw new InvalidDataException($"O perfil do usuário \"{twiceProfile.Key}\" está repetido.");
                if (profiles.SelectMany(x => x.Validate()).FirstOrDefault() is { } profileError)
                    throw new InvalidDataException(profileError);
                model.ProfileDefinitions = profiles;
            }

            if (file.Connections is { } links)
            {
                if (links.GroupBy(c => c.Id).FirstOrDefault(g => g.Count() > 1) is { } twice)
                    throw new InvalidDataException($"A ligação {twice.Key} está repetida.");
                foreach (var c in links)
                {
                    if (model.FindNode(c.Node) is null)
                        throw new InvalidDataException($"Ligação {c.Id}: o nó {c.Node} não existe.");
                    foreach (var member in c.Members())
                    {
                        if (model.FindMember(member) is null)
                            throw new InvalidDataException($"Ligação {c.Id}: a barra {member} não existe.");
                    }
                }

                if (file.Format < 27)
                    foreach (var c in links)
                        c.SignMemberParts();
                model.Connections = links.Select(c => c.ToConnection()).ToList();
            }

            if (file.Wind is { } wind)
            {
                if (wind.Validate() is { Count: > 0 } windErrors)
                    throw new InvalidDataException(windErrors[0]);
                model.Wind = wind;
            }

            if (file.LoadReductionFloors is { } floors)
            {
                if (floors.FirstOrDefault(f => !double.IsFinite(f.Elevation) || string.IsNullOrWhiteSpace(f.Use)) is { } bad)
                    throw new InvalidDataException($"Redução de cargas: o piso na cota {bad.Elevation} precisa de cota e uso.");
                if (floors.GroupBy(f => Math.Round(f.Elevation, 3)).FirstOrDefault(g => g.Count() > 1) is { } twice)
                    throw new InvalidDataException($"Redução de cargas: a cota {twice.Key} aparece duas vezes.");
                model.LoadReductionFloors = floors;
            }

            model.SavedFixLevel = file.FixLevel is not { } level ? null
                : level >= 0 ? new SafetyFixLevel(level, SafetyFixLevel.Join(file.Fixes ?? [])) : throw new InvalidDataException($"Nível de correções (fixLevel) negativo: {level}.");

            foreach (var p in file.BracingPairs ?? new())
            {
                if (p.Length != 2)
                    throw new InvalidDataException("Cada par de contraventamento tem exatamente duas barras.");
                var key = new BracingPair(Math.Min(p[0], p[1]), Math.Max(p[0], p[1]));
                if (model.BracingPairs.Contains(key))
                    throw new InvalidDataException($"O par de contraventamento {key.MemberA}-{key.MemberB} está repetido.");
                model.AddBracingPair(p[0], p[1]); // valida: barras existem, diferentes, treliça do mesmo sentido, sem outro par
            }

            foreach (var g in file.DeflectionGroups ?? new())
            {
                model.SetDeflectionGroup(g);
            }

            foreach (var g in file.MemberGroups ?? new())
            {
                if (g.Members?.FirstOrDefault(id => model.FindMember(id) is null) is { } missing and not 0)
                    throw new InvalidDataException($"Grupo de barras \"{g.Name}\": a barra {missing} não existe.");
                model.SetMemberGroup(g);
            }

            // Sem conferir a geometria (ADR 00197): barra movida depois da união não impede abrir; quem usa a peça confere.
            foreach (var x in file.Pieces ?? new())
            {
                if (x.Members?.FirstOrDefault(id => model.FindMember(id) is null) is { } missing and not 0)
                    throw new InvalidDataException($"Peça \"{x.Name}\": a barra {missing} não existe.");
                model.SetPiece(x);
            }

            foreach (var e in file.Assistant ?? new())
            {
                model.AddAssistantEntry(e);
            }

            foreach (var a in file.GridAxes ?? new())
            {
                model.AddGridAxis(new GridAxis(a.Name, a.StartX, a.StartY, a.EndX, a.EndY) { MinZ = a.MinZ, MaxZ = a.MaxZ });
            }

            foreach (var l in file.Levels ?? new())
            {
                model.AddLevel(l);
            }

            foreach (var l in file.Layers ?? new())
            {
                model.AddLayer(new Layer(l.Name, l.Color ?? Layer.DefaultColor, l.Visible ?? true));
                Assign(LayerTarget.Node, l.Nodes);
                Assign(LayerTarget.Member, l.Members);
                Assign(LayerTarget.Shell, l.Shells);
                Assign(LayerTarget.Support, l.Supports);
                Assign(LayerTarget.Plate, l.Plates);
                Assign(LayerTarget.LoadPanel, l.LoadPanels);

                void Assign(LayerTarget target, int[]? ids)
                {
                    foreach (var id in ids ?? Array.Empty<int>())
                    {
                        model.SetLayer(target, id, l.Name);
                    }
                }
            }

            foreach (var v in file.Views ?? new())
            {
                model.AddView(v);
            }

            foreach (var u in file.Underlays ?? new())
            {
                model.AddUnderlay(u);
            }

            foreach (var g in file.LoadGroups)
            {
                model.AddLoadGroup(g.Name, g.Relation, g.Cases.Select(i => model.LoadCases[i]).ToArray());
            }

            if (file.Criteria is { } criteria)
            {
                var target = new ProjectCriteria { Code = criteria.Code, Level = criteria.Level };
                foreach (var (key, value) in criteria.Options)
                {
                    target.Options[key] = value;
                }

                foreach (var o in criteria.Overrides)
                {
                    target.Overrides.Add(o);
                }

                model.Criteria = target;
            }

            if (file.Format < FormatVersion || fromLegacyBlock)
            {
                migration = Migrate(model, file.Format, fromLegacyBlock, linked, walls);
            }

            return model;
        }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException or IndexOutOfRangeException or NullReferenceException or ArgumentOutOfRangeException)
        {
            // As validações do próprio Reação já falam português; as do .NET (chave, índice, nulo) viram um texto genérico.
            throw new InvalidDataException(e is ArgumentException and not ArgumentOutOfRangeException && e.TargetSite?.DeclaringType?.Namespace?.StartsWith("Reacao", StringComparison.Ordinal) == true
                ? $"O arquivo de modelo está inconsistente: {e.Message}"
                : "O arquivo está danificado: um registro aponta para um nó, barra, seção, material ou caso que não existe, ou falta um dado obrigatório."
                  + (e is KeyNotFoundException && System.Text.RegularExpressions.Regex.Match(e.Message, "'([^']+)'") is { Success: true } key ? $" O número que falta é {key.Groups[1].Value}." : ""), e);
        }
    }

    // Nomes da tela para as listas do arquivo, para dizer onde está o defeito sem mostrar o caminho do JSON.
    private static readonly Dictionary<string, string> ListNames = new()
    {
        ["nodes"] = "nós", ["members"] = "barras", ["sections"] = "seções", ["materials"] = "materiais", ["supports"] = "apoios",
        ["loadCases"] = "casos de carga", ["combinations"] = "combinações", ["plates"] = "placas", ["shells"] = "cascas",
        ["solids"] = "sólidos", ["loadPanels"] = "panos de carga", ["connections"] = "ligações", ["foundations"] = "fundações", ["stripFootings"] = "sapatas corridas",
        ["seismicCases"] = "casos sísmicos", ["designCriteria"] = "critérios de projeto", ["levels"] = "níveis", ["gridAxes"] = "eixos",
    };

    /// <summary>
    /// Explica em português um erro de leitura do JSON: arquivo vazio, cortado no meio (cópia ou gravação interrompida) ou
    /// com valor inválido, dizendo a linha e a lista do modelo em que está.
    /// </summary>
    private static string Explain(string json, JsonException e)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "O arquivo está vazio.";
        if (!json.TrimStart().StartsWith('{'))
            return "O arquivo não é um modelo do Reação (o conteúdo não é o texto que o Reação grava).";

        var where = "";
        if (e.Path is { Length: > 1 } path)
        {
            var m = System.Text.RegularExpressions.Regex.Match(path, @"^\$\.(\w+)(?:\[(\d+)\])?");
            where = m.Success && ListNames.TryGetValue(m.Groups[1].Value, out var list)
                ? m.Groups[2].Success ? $" (em {list}, item {int.Parse(m.Groups[2].Value) + 1})" : $" (em {list})"
                : $" (campo {path[2..]})";
        }

        var line = (e.LineNumber ?? 0) + 1;
        // O leitor para no fim do texto quando ele acaba antes de fechar: é arquivo cortado.
        var bytes = System.Text.Encoding.UTF8.GetBytes(json.TrimEnd());
        var at = 0;
        for (var l = 0L; l < e.LineNumber && at < bytes.Length; at++)
            if (bytes[at] == (byte)'\n')
                l++;
        return at + (e.BytePositionInLine ?? 0) >= bytes.Length
            ? $"O arquivo está incompleto: o texto termina no meio, na linha {line}{where}. Ele pode ter sido cortado numa cópia ou numa gravação interrompida."
            : $"O arquivo tem um valor inválido na linha {line}, coluna {(e.BytePositionInLine ?? 0) + 1}{where}.";
    }

    /// <summary>
    /// Migração de um arquivo antigo para o formato atual, feita no modelo já lido. Da versão 1 para a 2: os casos
    /// não tinham natureza; os que geram peso próprio passam a permanentes (não há outra leitura possível) e os
    /// demais ficam sem natureza, para o usuário classificar. Combinações da versão 1 são todas do usuário. A
    /// análise não muda: natureza e critérios só servem à geração de combinações.
    /// </summary>
    private static FileMigration Migrate(StructuralModel model, int from, bool fromLegacyBlock, int linked, int walls)
    {
        var notes = new List<string>();
        if (from < 2)
        {
            foreach (var lc in model.LoadCases)
            {
                if (lc.IncludeSelfWeight)
                {
                    lc.Nature = LoadNature.Permanent;
                    notes.Add($"Caso \"{lc.Name}\": inclui peso próprio; classificado como ação permanente.");
                }
                else
                {
                    notes.Add($"Caso \"{lc.Name}\": sem natureza; classifique-o para que entre nas combinações geradas.");
                }
            }

            if (model.Combinations.Count > 0)
            {
                notes.Add($"{model.Combinations.Count} combinação(ões) mantida(s) como combinações do usuário, com os coeficientes originais.");
            }

            notes.Add("Sem critérios de projeto: escolha a norma de ações para gerar as combinações.");
        }

        if (from < 3)
        {
            if (model.Members.Count > 0)
            {
                notes.Add("A orientação dos perfis não era gravada: as seções ficam sem eixo definido no y local (a vista supõe perfil em pé). As inércias e o cálculo não mudam.");
            }

            notes.Add("Sem eixos estruturais nem níveis com nome: crie-os, se quiser, para desenhar e localizar o modelo.");
        }

        if (from < 6 && model.LoadCases.Any(c => c.IncludeSelfWeight))
        {
            notes.Add("Os materiais não tinham tipo (aço, concreto moldado no local, pré-moldado): o coeficiente do peso próprio segue a opção \"estrutura\" dos critérios até você informar o tipo de cada material.");
        }

        if (linked > 0)
        {
            notes.Add($"{linked} barra(s) de aço passaram a herdar dos critérios de projeto do seu tipo ({string.Join(", ", model.DesignCriteria.Select(c => c.Name))}); o que cada uma tinha de diferente ficou como ajuste só dela. O dimensionamento não muda.");
        }

        if (walls > 0)
        {
            notes.Add($"{walls} placa(s) em plano vertical passaram a ser parede(s). O cálculo não muda.");
        }

        if (fromLegacyBlock)
        {
            notes.Add("Os dados gerais do projeto estavam no bloco provisório \"projeto\" e passaram para os dados do projeto do modelo; o bloco sai na próxima gravação.");
        }

        return new FileMigration(Math.Min(from, FormatVersion), FormatVersion, notes);
    }

    private sealed class FileDto
    {
        public string Program { get; set; } = "Reação";
        public int Format { get; set; }
        public ModelSpace Space { get; set; }
        public List<Material> Materials { get; set; } = new();
        public List<Section> Sections { get; set; } = new();
        public List<NodeDto> Nodes { get; set; } = new();
        public List<MemberDto> Members { get; set; } = new();
        public List<SupportDto> Supports { get; set; } = new();
        public List<ShellDto> Shells { get; set; } = new();
        public List<SolidDto> Solids { get; set; } = new();
        public List<DiaphragmDto> Diaphragms { get; set; } = new();
        public List<DiaphragmDto> RigidBodies { get; set; } = new();
        public List<EqualDto> EqualConstraints { get; set; } = new();
        public List<CombinationDto> Combinations { get; set; } = new();
        public List<LoadCaseDto> LoadCases { get; set; } = new();
        public List<GroupDto> LoadGroups { get; set; } = new();
        public ProjectDto? Project { get; set; }

        public AnalysisDto? Analysis { get; set; }

        /// <summary>Casos sísmicos por espectro (formato 16).</summary>
        public List<SeismicDto>? SeismicCases { get; set; }

        /// <summary>Fundações (formato 24).</summary>
        public List<Foundation>? Foundations { get; set; }
        public List<PileGroup>? PileGroups { get; set; }

        /// <summary>Sapatas corridas sob parede (formato 69).</summary>
        public List<StripFooting>? StripFootings { get; set; }

        /// <summary>Armaduras editadas (formato 26).</summary>
        public List<MemberReinforcement>? Reinforcements { get; set; }

        /// <summary>Armaduras adotadas das lajes (formato 34).</summary>
        public List<SlabReinforcement>? SlabReinforcements { get; set; }

        /// <summary>Peças compostas de madeira (formato 40).</summary>
        public List<MemberTimberBuiltUp>? TimberBuiltUps { get; set; }

        /// <summary>Ligações de madeira (formato 40).</summary>
        public List<TimberJoint>? TimberJoints { get; set; }

        /// <summary>Perfis do usuário usados no modelo (formato 37).</summary>
        public List<ProfileDefinition>? Profiles { get; set; }

        /// <summary>Resultados do túnel virtual (formato 22).</summary>
        public List<TunnelDto>? WindTunnel { get; set; }

        /// <summary>Edificações vizinhas (formato 41).</summary>
        public List<NeighborDto>? NeighborBuildings { get; set; }

        /// <summary>Ligações de aço (formato 18).</summary>
        public List<ConnectionDto>? Connections { get; set; }

        /// <summary>Vento pela NBR 6123 (formato 15).</summary>
        public WindSettings? Wind { get; set; }

        /// <summary>Uso de cada piso na redução da NBR 6120 (formato 15).</summary>
        public List<LoadReductionFloor>? LoadReductionFloors { get; set; }
        public List<StairDto>? Stairs { get; set; }

        /// <summary>Nível das correções contra a segurança (formato 50); omitido quando nulo.</summary>
        public int? FixLevel { get; set; }

        /// <summary>Correções sem número que o projeto já tem (formato 68); omitido quando vazio.</summary>
        public List<string>? Fixes { get; set; }

        /// <summary>Bloco provisório da interface (ADR 0021), só lido; nunca gravado.</summary>
        public LegacyProjectDto? Projeto { get; set; }

        public List<GridAxisDto>? GridAxes { get; set; }
        public List<Level>? Levels { get; set; }
        public List<LayerDto>? Layers { get; set; }
        public List<DeflectionGroup>? DeflectionGroups { get; set; }
        public List<MemberGroup>? MemberGroups { get; set; }
        public List<MemberPiece>? Pieces { get; set; }

        /// <summary>Critérios de projeto por material e tipo de barra (formato 14).</summary>
        public List<DesignCriterion>? DesignCriteria { get; set; }

        /// <summary>Pares de contraventamento (formato 12): números das duas barras.</summary>
        public List<int[]>? BracingPairs { get; set; }

        /// <summary>Registro do assistente (formato 8, ADR 0092); nome da chave em português, como na ADR.</summary>
        [JsonPropertyName("assistente")]
        public List<AssistantEntry>? Assistant { get; set; }
        public List<PlateDto>? Plates { get; set; }

        /// <summary>Vistas com nome (formato 9, ADR 0039); nome da chave em português, como no issue #95.</summary>
        [JsonPropertyName("vistas")]
        public List<ModelView>? Views { get; set; }

        /// <summary>Máscaras DWG de lançamento (formato 10, ADR 0038).</summary>
        [JsonPropertyName("mascaras")]
        public List<ModelUnderlay>? Underlays { get; set; }
        public List<PanelDto>? LoadPanels { get; set; }
        public CriteriaDto? Criteria { get; set; }
    }

    private sealed class PlateDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public double[][] Outline { get; set; } = Array.Empty<double[]>();
        public double[][][]? Openings { get; set; }
        public double Thickness { get; set; }
        public int Material { get; set; }
        public double MeshSize { get; set; }
        public double[]? LocalAxisX { get; set; }

        /// <summary>Papel da placa (formato 17); nulo = laje.</summary>
        public PlateKind? Kind { get; set; }

        /// <summary>Tipo de laje (formato 19); nulo = maciça.</summary>
        public SlabSystemDto? SlabSystem { get; set; }

        /// <summary>Regiões da laje (formato 19).</summary>
        public List<SlabRegionDto>? Regions { get; set; }

        /// <summary>Fator da rigidez à flexão (formato 33); nulo = 1.</summary>
        public double? StiffnessFactor { get; set; }

        /// <summary>Fator da rigidez à torção (formato 55); nulo = 1.</summary>
        public double? TwistFactor { get; set; }

        /// <summary>Radier: coeficiente de reação do solo, kN/m³; nulo = sem solo.</summary>
        public double? FoundationModulus { get; set; }

        /// <summary>Radier: tensão admissível do solo, kN/m²; nulo = não informada.</summary>
        public double? SoilPressure { get; set; }

        /// <summary>Laje apoiada sem continuidade (formato 56); nulo = contínua.</summary>
        public bool? Hinged { get; set; }

        /// <summary>Cabos de pós-tração (formato 35).</summary>
        public List<SlabTendonDto>? Tendons { get; set; }

        /// <summary>Plano da placa na espessura, só desenho (formato 52); nulo = no meio.</summary>
        public PlateAlignment? Alignment { get; set; }
    }

    private sealed class SlabTendonDto
    {
        public string? Name { get; set; }
        public double[][]? Path { get; set; }
        public double[]? Eccentricities { get; set; }
        public double JackingForce { get; set; }
        public string? LoadCase { get; set; }
        public double Friction { get; set; }
        public double Wobble { get; set; }
        public double AnchorSlip { get; set; }
        public double ElasticShortening { get; set; }
        public double LongTermLosses { get; set; }
        public bool? BothEnds { get; set; }
        public double? Area { get; set; }
        public int? Strands { get; set; }
        public double? Fptk { get; set; }
        public double? Fpyk { get; set; }
        public double? Ep { get; set; }
        public bool? Bonded { get; set; }
        public PrestressLevel Prestressing { get; set; } = PrestressLevel.Partial;
        public double? TransferAge { get; set; }
        public double? Cover { get; set; }
    }

    private sealed class SlabSystemDto
    {
        public SlabType Type { get; set; }
        public double[]? Direction { get; set; }
        public bool? TwoWay { get; set; }
        public double? RibSpacing { get; set; }
        public double? RibWidth { get; set; }
        public double? TotalHeight { get; set; }
        public double? Topping { get; set; }
        public string? Filler { get; set; }
        public string? Product { get; set; }
        public bool? Composite { get; set; }
        public double? InertiaPerMeter { get; set; }
        public double? SelfWeight { get; set; }
        public double? StripWidth { get; set; }
        public double? NegativeRebar { get; set; }
        public double? NegativeCover { get; set; }
        public double? TransverseRebar { get; set; }
        public bool? PinnedRibs { get; set; }
    }

    private sealed class SlabRegionDto
    {
        public SlabRegionKind Kind { get; set; }
        public double[][] Outline { get; set; } = Array.Empty<double[]>();
        public double? Thickness { get; set; }
        public double? Offset { get; set; }
    }

    private sealed class PanelDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public double[][] Outline { get; set; } = Array.Empty<double[]>();
        public PanelDistribution Distribution { get; set; }
        public double[]? SpanDirection { get; set; }
        public int[]? Members { get; set; }
    }

    /// <summary>Disposição da seção (formato 7): ponto de inserção, deslocamentos e "considerar no cálculo".</summary>
    private sealed class PlacementDto
    {
        public InsertionPoint? Point { get; set; }
        public double[]? LocalOffsetAtStart { get; set; }
        public double[]? LocalOffsetAtEnd { get; set; }
        public double[]? GlobalOffsetAtStart { get; set; }
        public double[]? GlobalOffsetAtEnd { get; set; }
        public bool? AffectsAnalysis { get; set; }

        public static PlacementDto? From(SectionPlacement? p)
        {
            static double[]? V(Vector3 v) => v.IsZero ? null : new[] { v.X, v.Y, v.Z };
            return p is null || (p.IsNeutral && !p.AffectsAnalysis)
                ? null
                : new PlacementDto
                {
                    Point = p.Point == InsertionPoint.Centroid ? null : p.Point,
                    LocalOffsetAtStart = V(p.LocalOffsetAtStart),
                    LocalOffsetAtEnd = V(p.LocalOffsetAtEnd),
                    GlobalOffsetAtStart = V(p.GlobalOffsetAtStart),
                    GlobalOffsetAtEnd = V(p.GlobalOffsetAtEnd),
                    AffectsAnalysis = p.AffectsAnalysis ? true : null,
                };
        }

        public SectionPlacement ToPlacement()
        {
            static Vector3 V(double[]? v) => v is null ? Vector3.Zero : new Vector3(v[0], v[1], v[2]);
            return new SectionPlacement
            {
                Point = Point ?? InsertionPoint.Centroid,
                LocalOffsetAtStart = V(LocalOffsetAtStart),
                LocalOffsetAtEnd = V(LocalOffsetAtEnd),
                GlobalOffsetAtStart = V(GlobalOffsetAtStart),
                GlobalOffsetAtEnd = V(GlobalOffsetAtEnd),
                AffectsAnalysis = AffectsAnalysis ?? false,
            };
        }
    }

    /// <summary>
    /// Camada no arquivo (formato 6): nome, cor, visibilidade e os ids que pertencem a ela. Apoios são indicados pelo
    /// id do nó apoiado. Ids que não existem mais no modelo são descartados na gravação.
    /// </summary>
    private sealed class LayerDto
    {
        public string Name { get; set; } = string.Empty;
        public string? Color { get; set; }
        public bool? Visible { get; set; }
        public int[]? Nodes { get; set; }
        public int[]? Members { get; set; }
        public int[]? Shells { get; set; }
        public int[]? Supports { get; set; }
        public int[]? Plates { get; set; }
        public int[]? LoadPanels { get; set; }

        public static LayerDto From(StructuralModel model, Layer layer)
        {
            int[]? Ids(LayerTarget target, IEnumerable<int> existing)
            {
                var alive = existing.ToHashSet();
                var ids = model.LayerAssignments
                    .Where(a => a.Key.Target == target && alive.Contains(a.Key.Id)
                        && string.Equals(a.Value, layer.Name, StringComparison.OrdinalIgnoreCase))
                    .Select(a => a.Key.Id).OrderBy(i => i).ToArray();
                return ids.Length == 0 ? null : ids;
            }

            return new LayerDto
            {
                Name = layer.Name,
                Color = layer.Color == Layer.DefaultColor ? null : layer.Color,
                Visible = layer.Visible ? null : false,
                Nodes = Ids(LayerTarget.Node, model.Nodes.Select(n => n.Id)),
                Members = Ids(LayerTarget.Member, model.Members.Select(m => m.Id)),
                Shells = Ids(LayerTarget.Shell, model.Shells.Select(x => x.Id)),
                Supports = Ids(LayerTarget.Support, model.Supports.Select(x => x.Node.Id)),
                Plates = Ids(LayerTarget.Plate, model.Plates.Select(x => x.Id)),
                LoadPanels = Ids(LayerTarget.LoadPanel, model.LoadPanels.Select(x => x.Id)),
            };
        }
    }

    /// <summary>Escolhas de análise: motor (formato 5) e P-Delta, modal e flambagem (formato 7). Casos pelo índice.</summary>
    private sealed class AnalysisDto
    {
        public string? Engine { get; set; }
        public PDeltaSettings? PDelta { get; set; }
        public ModalDto? Modal { get; set; }
        public BucklingDto? Buckling { get; set; }

        /// <summary>Divisões por barra (formato 13); omitido quando é 1.</summary>
        public int? MemberDivisions { get; set; }

        /// <summary>Imperfeição geométrica por desaprumo (formato 16).</summary>
        public SwayImperfection? Imperfection { get; set; }

        /// <summary>Efeito construtivo (formato 39); omitido quando é falso.</summary>
        public bool? ConstructionSequence { get; set; }

        /// <summary>Redução das cargas de uso nos pilares (formato 49); omitida quando é falsa.</summary>
        public bool? LoadReduction { get; set; }

        /// <summary>Trecho rígido no nó viga–pilar (formato 58); omitido quando é falso.</summary>
        public bool? RigidJoints { get; set; }

        /// <summary>Pilar alongado com faixa efetiva (formato 58); omitido quando é falso.</summary>
        public bool? FlexibleWideColumns { get; set; }

        /// <summary>Mola lateral da telha nas terças, kN/m por metro; omitida sem mola (campo opcional, sem número de formato).</summary>
        public double? SheetingLateralStiffness { get; set; }

        public static AnalysisDto From(StructuralModel model)
        {
            var a = model.Analysis;
            int? Case(LoadCase? c)
            {
                if (c is null)
                {
                    return null;
                }

                for (var i = 0; i < model.LoadCases.Count; i++)
                {
                    if (ReferenceEquals(model.LoadCases[i], c))
                    {
                        return i;
                    }
                }

                return null; // caso que saiu do modelo: a referência cai
            }

            var defaults = AnalysisSettings.Default;
            return new AnalysisDto
            {
                Engine = a.Engine == AnalysisEngine.Reacao ? null : AnalysisSettings.Code(a.Engine),
                PDelta = a.PDelta == defaults.PDelta ? null : a.PDelta,
                Modal = a.Modal == defaults.Modal ? null : new ModalDto
                {
                    Modes = a.Modal.Modes,
                    Mass = a.Modal.Mass,
                    MaterialMass = a.Modal.MaterialMass,
                    RotaryInertia = a.Modal.RotaryInertia,
                    MassFromLoads = a.Modal.MassFromLoads.Count == 0
                        ? null
                        : a.Modal.MassFromLoads.Where(t => Case(t.Case) is not null).Select(t => new TermDto(Case(t.Case)!.Value, t.Factor)).ToArray(),
                    Gravity = a.Modal.Gravity,
                    StiffnessCase = Case(a.Modal.StiffnessCase),
                },
                Buckling = a.Buckling == defaults.Buckling ? null : new BucklingDto
                {
                    Modes = a.Buckling.Modes,
                    Case = Case(a.Buckling.Case),
                    Combination = a.Buckling.Combination,
                },
                MemberDivisions = a.MemberDivisions == defaults.MemberDivisions ? null : a.MemberDivisions,
                Imperfection = a.Imperfection,
                ConstructionSequence = a.ConstructionSequence ? true : null,
                LoadReduction = a.LoadReduction ? true : null,
                RigidJoints = a.RigidJoints ? true : null,
                FlexibleWideColumns = a.FlexibleWideColumns ? true : null,
                SheetingLateralStiffness = a.SheetingLateralStiffness,
            };
        }

        public AnalysisSettings ToSettings(StructuralModel model, AnalysisEngine engine)
        {
            LoadCase CaseAt(int i) => i >= 0 && i < model.LoadCases.Count
                ? model.LoadCases[i]
                : throw new InvalidDataException($"As configurações de análise apontam para o caso {i}, que não existe.");
            var settings = new AnalysisSettings
            {
                Engine = engine, MemberDivisions = MemberDivisions ?? 1, Imperfection = Imperfection, ConstructionSequence = ConstructionSequence ?? false,
                LoadReduction = LoadReduction ?? false,
                RigidJoints = RigidJoints ?? false, FlexibleWideColumns = FlexibleWideColumns ?? false,
                SheetingLateralStiffness = SheetingLateralStiffness,
            };
            if (PDelta is { } p)
            {
                settings = settings with { PDelta = p };
            }

            if (Modal is { } m)
            {
                settings = settings with
                {
                    Modal = new ModalSettings
                    {
                        Modes = m.Modes,
                        Mass = m.Mass,
                        MaterialMass = m.MaterialMass,
                        RotaryInertia = m.RotaryInertia,
                        MassFromLoads = (m.MassFromLoads ?? Array.Empty<TermDto>()).Select(t => new CaseFactor(CaseAt(t.Case), t.Factor)).ToList(),
                        Gravity = m.Gravity,
                        StiffnessCase = m.StiffnessCase is { } sc ? CaseAt(sc) : null,
                    },
                };
            }

            if (Buckling is { } b)
            {
                settings = settings with
                {
                    Buckling = new BucklingSettings { Modes = b.Modes, Case = b.Case is { } bc ? CaseAt(bc) : null, Combination = b.Combination },
                };
            }

            return settings;
        }
    }

    private sealed class ModalDto
    {
        public int Modes { get; set; } = 12;
        public ModalMassFormulation Mass { get; set; }
        public bool MaterialMass { get; set; } = true;
        public bool RotaryInertia { get; set; }
        public TermDto[]? MassFromLoads { get; set; }
        public double Gravity { get; set; } = 9.80665;
        public int? StiffnessCase { get; set; }
    }

    private sealed class BucklingDto
    {
        public int Modes { get; set; } = 1;
        public int? Case { get; set; }
        public string? Combination { get; set; }
    }

    /// <summary>Caso sísmico no arquivo (formato 16): espectro por pontos; padrões omitidos.</summary>
    /// <summary>
    /// Ligação de aço no arquivo (formato 18): <c>type</c> diz quais partes vêm. Erro de valor vira
    /// <see cref="InvalidDataException"/> com a mensagem da validação do núcleo.
    /// </summary>
    private sealed class ConnectionDto
    {
        public string Type { get; set; } = string.Empty;
        public int Id { get; set; }
        public int Node { get; set; }
        public int? SupportingMember { get; set; }
        public int? SupportedMember { get; set; }

        /// <summary>Face do apoio; nula na base de pilar e na emenda (formato 23).</summary>
        public SupportFace? Face { get; set; }

        /// <summary>Pilar da base (formato 23).</summary>
        public int? Column { get; set; }

        /// <summary>Barras da emenda (formato 23).</summary>
        public int? MemberA { get; set; }
        public int? MemberB { get; set; }
        public int? BaseType { get; set; }
        public int? Anchors { get; set; }
        public double? AnchorDiameter { get; set; }
        public double? A1 { get; set; }
        public double? A2 { get; set; }
        public double? AnchorArm { get; set; }
        public double? PlateThickness { get; set; }
        public string? PlateSteel { get; set; }
        public string? AnchorSteel { get; set; }
        public double? Fck { get; set; }
        public double? ConcreteAreaRatio { get; set; }
        public ShearLug? ShearLug { get; set; }

        /// <summary>Perna do filete do pilar na placa de base (formato 66); nula = 6 mm.</summary>
        public double? WeldLeg { get; set; }
        public ConnectionPlate? FlangePlate { get; set; }
        public BoltDto? FlangeBolts { get; set; }
        public ConnectionPlate? WebPlate { get; set; }
        public BoltDto? WebBolts { get; set; }
        public ConnectionPlate? Plate { get; set; }
        public AngleCleat? Angles { get; set; }
        public BoltDto? Bolts { get; set; }
        public BoltDto? BeamBolts { get; set; }
        public BoltDto? SupportBolts { get; set; }
        public FilletWeld? Weld { get; set; }
        public FilletWeld? FlangeWeld { get; set; }
        public FilletWeld? WebWeld { get; set; }

        /// <summary>Operações da ligação genérica (formato 20), na ordem.</summary>
        public List<OperationDto>? Operations { get; set; }
        public List<ConnectionMemberModel>? MemberModels { get; set; }

        /// <summary>Demais barras da ligação genérica (formato 31).</summary>
        public int[]? OtherMembers { get; set; }

        /// <summary>Modelo pronto de origem da ligação genérica (formato 32).</summary>
        public string? Template { get; set; }

        /// <summary>Direção e giro das barras na geração (formato 53, ADR 0277).</summary>
        public List<GeneratedMember>? GeneratedGeometry { get; set; }

        public static ConnectionDto From(SteelConnection c)
        {
            var dto = new ConnectionDto { Id = c.Id, Node = c.Node, SupportingMember = c.SupportingMember, SupportedMember = c.SupportedMember, Face = c.Face };
            switch (c)
            {
                case ShearPlateConnection s:
                    (dto.Type, dto.Plate, dto.Bolts, dto.Weld) = ("shearPlate", s.Plate, BoltDto.From(s.Bolts), s.Weld);
                    break;
                case DoubleAngleConnection d:
                    (dto.Type, dto.Angles, dto.BeamBolts, dto.SupportBolts) = ("doubleAngle", d.Angles, BoltDto.From(d.BeamBolts), BoltDto.From(d.SupportBolts));
                    break;
                case EndPlateConnection e:
                    (dto.Type, dto.Plate, dto.Bolts, dto.FlangeWeld, dto.WebWeld) = ("endPlate", e.Plate, BoltDto.From(e.Bolts), e.FlangeWeld, e.WebWeld);
                    break;
                case GenericConnection g:
                    (dto.Type, dto.Operations, dto.MemberModels, dto.OtherMembers, dto.Template) = ("generic", g.Operations.Select(OperationDto.From).ToList(), g.MemberModels?.ToList(), g.OtherMembers?.ToArray(), g.Template);
                    break;
                case ColumnBaseConnection b:
                    dto = new ConnectionDto
                    {
                        Type = "columnBase", Id = b.Id, Node = b.Node, Column = b.Column, BaseType = b.Type, Anchors = b.Anchors,
                        AnchorDiameter = b.AnchorDiameter, A1 = b.A1, A2 = b.A2, AnchorArm = b.AnchorArm, PlateThickness = b.PlateThickness,
                        PlateSteel = b.PlateSteel, AnchorSteel = b.AnchorSteel, Fck = b.Fck,
                        ConcreteAreaRatio = b.ConcreteAreaRatio == 1 ? null : b.ConcreteAreaRatio, ShearLug = b.ShearLug,
                        WeldLeg = b.WeldLeg == ColumnBaseConnection.DefaultWeldLeg ? null : b.WeldLeg,
                    };
                    break;
                case SpliceConnection s:
                    dto = new ConnectionDto
                    {
                        Type = "splice", Id = s.Id, Node = s.Node, MemberA = s.MemberA, MemberB = s.MemberB,
                        FlangePlate = s.FlangePlate, FlangeBolts = BoltDto.From(s.FlangeBolts), WebPlate = s.WebPlate, WebBolts = BoltDto.From(s.WebBolts),
                    };
                    break;
                default:
                    throw new NotSupportedException($"Ligação {c.Id}: tipo {c.GetType().Name} sem forma no arquivo.");
            }

            dto.GeneratedGeometry = c.Generated?.ToList();
            return dto;
        }

        /// <summary>
        /// Até o formato 26 a lista de peças usava o mesmo número para chapa e barra: o número de uma chapa já criada,
        /// na primeira vez, é a chapa; os demais viram barra (−id, formato 27).
        /// </summary>
        public void SignMemberParts()
        {
            var plates = new HashSet<int>();
            foreach (var o in Operations ?? [])
            {
                if (o.Op == "plate")
                    plates.Add(o.Id);
                else if (o.Op is "bolts" or "anchors" or "contact" && o.Parts is { } parts)
                {
                    var used = new HashSet<int>();
                    o.Parts = parts.Select(x => plates.Contains(x) && used.Add(x) ? x : -x).ToArray();
                }
            }
        }

        /// <summary>Barras a que a ligação se refere, para conferir que existem.</summary>
        public int[] Members() => Type switch
        {
            "columnBase" => [Column ?? 0],
            "splice" => [MemberA ?? 0, MemberB ?? 0],
            "generic" => [.. SupportingMember == 0 ? [] : new[] { SupportingMember ?? 0 }, SupportedMember ?? 0, .. OtherMembers ?? []],
            _ => [SupportingMember ?? 0, SupportedMember ?? 0],
        };

        public SteelConnection ToConnection()
        {
            T Need<T>(T? part, string name) where T : class =>
                part ?? throw new InvalidDataException($"Ligação {Id} ({Type}): falta \"{name}\".");
            T Value<T>(T? value, string name) where T : struct =>
                value ?? throw new InvalidDataException($"Ligação {Id} ({Type}): falta \"{name}\".");
            var (supporting, supported, face) = (SupportingMember ?? 0, SupportedMember ?? 0, Face ?? SupportFace.ColumnFlange);
            try
            {
                var c = Build();
                return GeneratedGeometry is { Count: > 0 } g ? c with { Generated = g } : c;
            }
            catch (ArgumentException e)
            {
                throw new InvalidDataException(e.Message, e);
            }

            SteelConnection Build()
            {
                return Type switch
                {
                    "columnBase" => new ColumnBaseConnection(Id, Node, Value(Column, "column"), Value(BaseType, "baseType"), Value(Anchors, "anchors"),
                        Value(AnchorDiameter, "anchorDiameter"), Value(A1, "a1"), Value(A2, "a2"), Value(PlateThickness, "plateThickness"),
                        Need(PlateSteel, "plateSteel"), Need(AnchorSteel, "anchorSteel"), Value(Fck, "fck"), ConcreteAreaRatio ?? 1)
                    {
                        AnchorArm = AnchorArm, ShearLug = ShearLug, WeldLeg = WeldLeg ?? ColumnBaseConnection.DefaultWeldLeg,
                    },
                    "splice" => new SpliceConnection(Id, Node, Value(MemberA, "memberA"), Value(MemberB, "memberB"),
                        Need(FlangePlate, "flangePlate"), Need(FlangeBolts, "flangeBolts").ToGroup(), Need(WebPlate, "webPlate"), Need(WebBolts, "webBolts").ToGroup()),
                    "shearPlate" => new ShearPlateConnection(Id, Node, supporting, supported, face,
                        Need(Plate, "plate"), Need(Bolts, "bolts").ToGroup(), Need(Weld, "weld")),
                    "doubleAngle" => new DoubleAngleConnection(Id, Node, supporting, supported, face,
                        Need(Angles, "angles"), Need(BeamBolts, "beamBolts").ToGroup(), Need(SupportBolts, "supportBolts").ToGroup()),
                    "endPlate" => new EndPlateConnection(Id, Node, supporting, supported, face,
                        Need(Plate, "plate"), Need(Bolts, "bolts").ToGroup(), Need(FlangeWeld, "flangeWeld"), Need(WebWeld, "webWeld")),
                    "generic" => new GenericConnection(Id, Node, supporting, supported, face,
                        Need(Operations, "operations").Select(o => o.ToOperation(Id)).ToList(), OtherMembers) { MemberModels = MemberModels, Template = Template },
                    _ => throw new InvalidDataException($"Ligação {Id}: tipo \"{Type}\" desconhecido (use shearPlate, doubleAngle, endPlate, generic, columnBase ou splice)."),
                };
            }
        }
    }

    /// <summary>Direção do túnel virtual no arquivo (formato 22): pontos, velocidades e Cp em listas planas.</summary>
    private sealed class TunnelDto
    {
        public double Direction { get; set; }
        public string Version { get; set; } = string.Empty;
        public double ReferenceSpeed { get; set; }
        public WindTunnelMesh Mesh { get; set; } = new(0, 0, 0, 0, 0);
        public List<WindTunnelPanel> Panels { get; set; } = new();
        public bool? Stable { get; set; }
        public List<string>? Messages { get; set; }
        public PlaneDto? Horizontal { get; set; }
        public PlaneDto? Vertical { get; set; }
        public SurfaceDto? Building { get; set; }

        public static TunnelDto From(WindTunnelDirection t) => new()
        {
            Direction = t.Direction, Version = t.Version, ReferenceSpeed = t.ReferenceSpeed, Mesh = t.Mesh, Panels = t.Panels.ToList(),
            Stable = t.Stable ? null : false, Messages = t.Messages is { Count: > 0 } m ? m.ToList() : null,
            Horizontal = PlaneDto.From(t.Horizontal), Vertical = PlaneDto.From(t.Vertical),
            Building = t.Building is { } b ? new SurfaceDto { Points = Flat(b.Points), Cp = b.Cp.ToArray() } : null,
        };

        public WindTunnelDirection ToDirection() => new(Direction, Version, ReferenceSpeed, Mesh, Panels)
        {
            Stable = Stable ?? true, Messages = Messages, Horizontal = Horizontal?.ToPlane(), Vertical = Vertical?.ToPlane(),
            Building = Building is { } b ? new WindTunnelSurface(Points(b.Points), b.Cp) : null,
        };

        internal static double[] Flat(IReadOnlyList<Vector3> v) => v.SelectMany(p => new[] { p.X, p.Y, p.Z }).ToArray();

        internal static List<Vector3> Points(double[] v) => v.Length % 3 == 0
            ? Enumerable.Range(0, v.Length / 3).Select(i => new Vector3(v[3 * i], v[3 * i + 1], v[3 * i + 2])).ToList()
            : throw new InvalidDataException("Túnel virtual: lista de pontos que não é múltipla de 3.");
    }

    private sealed class PlaneDto
    {
        [JsonConverter(typeof(CompactNumbers))]
        public double[] Points { get; set; } = Array.Empty<double>();

        [JsonConverter(typeof(CompactNumbers))]
        public double[] Velocities { get; set; } = Array.Empty<double>();

        public static PlaneDto? From(WindTunnelPlane? p) =>
            p is null ? null : new() { Points = TunnelDto.Flat(p.Points), Velocities = TunnelDto.Flat(p.Velocities) };

        public WindTunnelPlane ToPlane() => new(TunnelDto.Points(Points), TunnelDto.Points(Velocities));
    }

    private sealed class SurfaceDto
    {
        [JsonConverter(typeof(CompactNumbers))]
        public double[] Points { get; set; } = Array.Empty<double>();

        [JsonConverter(typeof(CompactNumbers))]
        public double[] Cp { get; set; } = Array.Empty<double>();
    }

    /// <summary>Lista de números numa linha só: os campos do túnel têm milhares de valores e o arquivo é indentado.</summary>
    private sealed class CompactNumbers : JsonConverter<double[]>
    {
        public override double[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<double[]>(ref reader) ?? Array.Empty<double>();

        public override void Write(Utf8JsonWriter writer, double[] value, JsonSerializerOptions options) =>
            writer.WriteRawValue("[" + string.Join(",", value.Select(x => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture))) + "]");
    }

    /// <summary>Operação da ligação genérica no arquivo (formato 20): <c>op</c> diz quais campos vêm.</summary>
    private sealed class OperationDto
    {
        public string Op { get; set; } = string.Empty;
        public int Id { get; set; }
        public double[][]? Outline { get; set; }
        public double? Thickness { get; set; }
        public string? Steel { get; set; }
        public PartAtDto? At { get; set; }
        public BoltDto? Layout { get; set; }
        public int[]? Parts { get; set; }
        public int? Part { get; set; }
        public int? Target { get; set; }
        public bool? TargetIsMember { get; set; }
        public FilletWeld? Weld { get; set; }
        public int? Member { get; set; }
        public double? Distance { get; set; }
        public double? U { get; set; }
        public double? V { get; set; }
        public double? Diameter { get; set; }
        public double? Embedment { get; set; }
        public double? Length { get; set; }
        public double? Depth { get; set; }
        public bool? Top { get; set; }

        public string? Name { get; set; }
        public bool? Enabled { get; set; }
        public double? Width { get; set; }
        public double? Height { get; set; }
        public List<PlateCorner>? Corners { get; set; }
        public double? Position { get; set; }
        public double? Chamfer { get; set; }
        public PartSide? Side { get; set; }
        public bool? BothSides { get; set; }
        public ContactKind? Kind { get; set; }
        public double? A { get; set; }
        public double? B { get; set; }
        public double? H { get; set; }
        public double? Fck { get; set; }
        public string? Profile { get; set; }
        public PartFace? Face { get; set; }

        public static OperationDto From(ConnectionOperation o)
        {
            var dto = Shape(o);
            (dto.Name, dto.Enabled) = (o.Name, o.Enabled ? null : false);
            return dto;
        }

        private static OperationDto Shape(ConnectionOperation o) => o switch
        {
            PlateOperation { Shape: PlateShape.Rectangular } p => new() { Op = "plate", Id = p.Id, Width = p.Width, Height = p.Height, Thickness = p.Thickness, Steel = p.Steel, At = PartAtDto.From(p.At), Corners = p.Corners?.ToList() },
            PlateOperation p => new() { Op = "plate", Id = p.Id, Outline = p.Outline.Select(v => new[] { v.U, v.V }).ToArray(), Thickness = p.Thickness, Steel = p.Steel, At = PartAtDto.From(p.At), Corners = p.Corners?.ToList() },
            StiffenerOperation st => new() { Op = "stiffener", Id = st.Id, Member = st.Member, Position = st.Position, Thickness = st.Thickness, Chamfer = st.Chamfer, Steel = st.Steel, Side = st.Side == PartSide.Front ? null : st.Side, BothSides = st.BothSides ? true : null },
            ContactOperation ct => new() { Op = "contact", Id = ct.Id, Parts = [ct.PartA, ct.PartB], Kind = ct.Kind },
            ConcreteBlockOperation cb => new() { Op = "concrete", Id = cb.Id, A = cb.A, B = cb.B, H = cb.H, Fck = cb.Fck },
            BoltOperation b => new() { Op = "bolts", Id = b.Id, Layout = BoltDto.From(b.Layout), At = PartAtDto.From(b.At), Parts = b.Parts.ToArray() },
            WeldOperation w => new() { Op = "weld", Id = w.Id, Part = w.Part, Target = w.Target, TargetIsMember = w.TargetIsMember ? true : null, Weld = w.Weld },
            CutOperation c => new() { Op = "cut", Id = c.Id, Member = c.Member, Distance = c.Distance, Part = c.Part },
            ExtendOperation e => new() { Op = "extend", Id = e.Id, Member = e.Member, Distance = e.Distance, Part = e.Part },
            HoleOperation { Width: not null } h => new() { Op = "hole", Id = h.Id, Part = h.Part, U = h.U, V = h.V, Width = h.Width, Height = h.Height, Face = h.Face },
            HoleOperation h => new() { Op = "hole", Id = h.Id, Part = h.Part, U = h.U, V = h.V, Diameter = h.Diameter, Face = h.Face },
            ProfileOperation pr => new() { Op = "profile", Id = pr.Id, Profile = pr.Profile, Steel = pr.Steel, Length = pr.Length, At = PartAtDto.From(pr.At) },
            ReferencePlaneOperation rp => new() { Op = "plane", Id = rp.Id, At = PartAtDto.From(rp.At) },
            AnchorOperation a => new() { Op = "anchors", Id = a.Id, Layout = BoltDto.From(a.Layout), At = PartAtDto.From(a.At), Parts = a.Parts.ToArray(), Embedment = a.Embedment },
            CopeOperation r => new() { Op = "cope", Id = r.Id, Member = r.Member, Length = r.Length, Depth = r.Depth, Top = r.Top ? true : null },
            _ => throw new NotSupportedException($"Operação {o.Id}: tipo {o.GetType().Name} sem forma no arquivo."),
        };

        public ConnectionOperation ToOperation(int connection) => Build(connection) with { Name = Name, Enabled = Enabled ?? true };

        private ConnectionOperation Build(int connection)
        {
            T Need<T>(T? value, string name) where T : class =>
                value ?? throw new InvalidDataException($"Ligação {connection}, operação {Id} ({Op}): falta \"{name}\".");
            T Value<T>(T? value, string name) where T : struct =>
                value ?? throw new InvalidDataException($"Ligação {connection}, operação {Id} ({Op}): falta \"{name}\".");
            return Op switch
            {
                "plate" when Outline is null && Width is not null => PlateOperation.Rectangle(Id, Value(Width, "width"), Value(Height, "height"),
                    Value(Thickness, "thickness"), Need(Steel, "steel"), Need(At, "at").ToPlacement()) with { Corners = Corners },
                "plate" => new PlateOperation(Id,
                    Need(Outline, "outline").Select(v => v.Length == 2 ? (v[0], v[1]) : throw new InvalidDataException($"Ligação {connection}, operação {Id}: cada vértice do contorno é um par [u, v].")).ToList(),
                    Value(Thickness, "thickness"), Need(Steel, "steel"), Need(At, "at").ToPlacement()) { Corners = Corners },
                "stiffener" => new StiffenerOperation(Id, Value(Member, "member"), Value(Position, "position"), Value(Thickness, "thickness"),
                    Chamfer ?? 0, Need(Steel, "steel"), Side ?? PartSide.Front, BothSides ?? false),
                "contact" => Need(Parts, "parts") is [var a, var b]
                    ? new ContactOperation(Id, a, b, Value(Kind, "kind"))
                    : throw new InvalidDataException($"Ligação {connection}, operação {Id}: o contato liga duas peças."),
                "concrete" => new ConcreteBlockOperation(Id, Value(A, "a"), Value(B, "b"), Value(H, "h"), Value(Fck, "fck")),
                "bolts" => new BoltOperation(Id, Need(Layout, "layout").ToGroup(), Need(At, "at").ToPlacement(), Need(Parts, "parts")),
                "weld" => new WeldOperation(Id, Value(Part, "part"), Value(Target, "target"), TargetIsMember ?? false, Need(Weld, "weld")),
                "cut" => new CutOperation(Id, Value(Member, "member"), Value(Distance, "distance")) { Part = Part },
                "extend" => new ExtendOperation(Id, Value(Member, "member"), Value(Distance, "distance")) { Part = Part },
                "hole" when Width is not null || Height is not null => new HoleOperation(Id, Value(Part, "part"), Value(U, "u"), Value(V, "v"), 0)
                    { Width = Value(Width, "width"), Height = Value(Height, "height"), Face = Face },
                "hole" => new HoleOperation(Id, Value(Part, "part"), Value(U, "u"), Value(V, "v"), Value(Diameter, "diameter")) { Face = Face },
                "profile" => new ProfileOperation(Id, Need(Profile, "profile"), Need(Steel, "steel"), Value(Length, "length"), Need(At, "at").ToPlacement()),
                "plane" => new ReferencePlaneOperation(Id, Need(At, "at").ToPlacement()),
                "anchors" => new AnchorOperation(Id, Need(Layout, "layout").ToGroup(), Need(At, "at").ToPlacement(), Need(Parts, "parts"), Value(Embedment, "embedment")),
                "cope" => new CopeOperation(Id, Value(Member, "member"), Value(Length, "length"), Value(Depth, "depth"), Top ?? false),
                _ => throw new InvalidDataException($"Ligação {connection}, operação {Id}: \"{Op}\" desconhecida (use plate, bolts, weld, cut, hole, anchors, cope, stiffener, contact, concrete, extend, profile ou plane)."),
            };
        }
    }

    private sealed class PartAtDto
    {
        public int Member { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public PartPlane Plane { get; set; }
        public double? Rotation { get; set; }
        public PartContact? Against { get; set; }
        public int? Part { get; set; }
        public PartFace? Face { get; set; }
        public PartSide? Side { get; set; }
        public double? Tilt { get; set; }

        public static PartAtDto From(PartPlacement a) => new()
        {
            Member = a.Member, X = a.X, Y = a.Y, Z = a.Z, Plane = a.Plane, Rotation = a.Rotation == 0 ? null : a.Rotation,
            Against = a.Against == PartContact.Free ? null : a.Against, Part = a.Part, Face = a.Face, Side = a.Side == PartSide.Front ? null : a.Side,
            Tilt = a.Tilt == 0 ? null : a.Tilt,
        };

        public PartPlacement ToPlacement() =>
            new(Member, X, Y, Z, Plane, Rotation ?? 0) { Against = Against ?? PartContact.Free, Part = Part, Face = Face, Side = Side ?? PartSide.Front, Tilt = Tilt ?? 0 };
    }

    /// <summary>Grupo de parafusos no arquivo: omite espaçamento e gabarito nulos (linha ou coluna única) e a rosca no plano de corte (padrão).</summary>
    private sealed class BoltDto
    {
        public double Diameter { get; set; }
        public string Grade { get; set; } = string.Empty;
        public int Rows { get; set; }
        public int Columns { get; set; }
        public double? Pitch { get; set; }
        public double? Gauge { get; set; }
        public double EdgeDistance { get; set; }
        public double EndDistance { get; set; }
        public bool? ThreadsInShearPlane { get; set; }

        public static BoltDto From(BoltGroup b) => new()
        {
            Diameter = b.Diameter, Grade = b.Grade, Rows = b.Rows, Columns = b.Columns,
            Pitch = b.Pitch == 0 ? null : b.Pitch, Gauge = b.Gauge == 0 ? null : b.Gauge, // sem perda: só o zero sai
            EdgeDistance = b.EdgeDistance, EndDistance = b.EndDistance,
            ThreadsInShearPlane = b.ThreadsInShearPlane ? null : false,
        };

        public BoltGroup ToGroup() => new(Diameter, Grade, Rows, Columns, Pitch ?? 0, Gauge ?? 0, EdgeDistance, EndDistance, ThreadsInShearPlane ?? true);
    }

    private sealed class SeismicDto
    {
        public string Name { get; set; } = string.Empty;
        public SpectrumDto Spectrum { get; set; } = new();
        public double? FactorX { get; set; }
        public double? FactorY { get; set; }
        public double? FactorZ { get; set; }
        public string? Directions { get; set; }
        public double? Damping { get; set; }

        public static SeismicDto From(SeismicCase c)
        {
            var t = TabulatedSpectrum.From(c.Spectrum);
            return new SeismicDto
            {
                Name = c.Name,
                Spectrum = new SpectrumDto
                {
                    Periods = t.Periods.ToArray(),
                    Accelerations = t.Accelerations.ToArray(),
                    Scale = t.Scale == 1 ? null : t.Scale,
                    Source = t.Source is { Count: > 0 } src ? new SortedDictionary<string, string>(src.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal) : null,
                },
                FactorX = c.FactorX == 1 ? null : c.FactorX,
                FactorY = c.FactorY == 1 ? null : c.FactorY,
                FactorZ = c.FactorZ == 0 ? null : c.FactorZ,
                Directions = c.Directions == DirectionCombination.Srss ? null : "percent30",
                Damping = c.Damping == 0.05 ? null : c.Damping,
            };
        }

        public SeismicCase ToCase()
        {
            if (string.IsNullOrWhiteSpace(Name))
                throw new InvalidDataException("O caso sísmico precisa de nome.");
            var directions = Directions switch
            {
                null or "srss" => DirectionCombination.Srss,
                "percent30" => DirectionCombination.Percent30,
                _ => throw new InvalidDataException($"Caso sísmico \"{Name}\": combinação das direções \"{Directions}\" desconhecida (srss ou percent30)."),
            };
            var c = new SeismicCase(Name, new TabulatedSpectrum(Spectrum.Periods, Spectrum.Accelerations, Spectrum.Scale ?? 1) { Source = Spectrum.Source })
            {
                FactorX = FactorX ?? 1, FactorY = FactorY ?? 1, FactorZ = FactorZ ?? 0, Directions = directions, Damping = Damping ?? 0.05,
            };
            if (c.Factors.Any(f => !double.IsFinite(f) || f < 0) || c.Factors.All(f => f == 0))
                throw new InvalidDataException($"Caso sísmico \"{Name}\": os fatores das direções são números não negativos, com ao menos um diferente de zero.");
            if (!(c.Damping > 0 && c.Damping < 1))
                throw new InvalidDataException($"Caso sísmico \"{Name}\": o amortecimento é uma fração entre 0 e 1.");
            return c;
        }
    }

    private sealed class SpectrumDto
    {
        public double[] Periods { get; set; } = Array.Empty<double>();
        public double[] Accelerations { get; set; } = Array.Empty<double>();
        public double? Scale { get; set; }
        public SortedDictionary<string, string>? Source { get; set; }
    }

    private sealed class ProjectDto
    {
        public string? Work { get; set; }
        public string? Client { get; set; }
        public string? Location { get; set; }
        public string? Engineer { get; set; }
        public string? Registration { get; set; }
        public string? Revision { get; set; }
        public string? Date { get; set; }
        public string? Description { get; set; }

        public ProjectInfo ToInfo() => new()
        {
            Work = Work ?? "", Client = Client ?? "", Location = Location ?? "", Engineer = Engineer ?? "",
            Registration = Registration ?? "", Revision = Revision ?? "", Date = Date ?? "", Description = Description ?? "",
        };
    }

    private sealed class LegacyProjectDto
    {
        public string? Obra { get; set; }
        public string? Cliente { get; set; }
        public string? Local { get; set; }
        public string? Responsavel { get; set; }
        public string? Registro { get; set; }
        public string? Revisao { get; set; }
        public string? Data { get; set; }
        public string? Descricao { get; set; }

        public ProjectInfo ToInfo() => new()
        {
            Work = Obra ?? "", Client = Cliente ?? "", Location = Local ?? "", Engineer = Responsavel ?? "",
            Registration = Registro ?? "", Revision = Revisao ?? "", Date = Data ?? "", Description = Descricao ?? "",
        };
    }

    private sealed record GridAxisDto(string Name, double StartX, double StartY, double EndX, double EndY, double? MinZ, double? MaxZ);

    private sealed record GroupDto(string Name, LoadGroupRelation Relation, int[] Cases);

    /// <summary>Edificação vizinha (formato 41): contorno em lista plana x, y numa linha, o z do terreno e a altura.</summary>
    private sealed class NeighborDto
    {
        public double[] Footprint { get; set; } = [];
        public double Z { get; set; }
        public double Height { get; set; }

        public static NeighborDto From(NeighborBuilding n) => new()
        {
            Footprint = n.Footprint.SelectMany(p => new[] { p.X, p.Y }).ToArray(),
            Z = n.Footprint.Count > 0 ? n.Footprint[0].Z : 0,
            Height = n.Height,
        };

        public NeighborBuilding ToBuilding() =>
            Footprint is null || Footprint.Length % 2 != 0
                ? throw new InvalidDataException("Edificação vizinha: o contorno precisa de pares x, y.")
                : new(Enumerable.Range(0, Footprint.Length / 2).Select(i => new Vector3(Footprint[2 * i], Footprint[2 * i + 1], Z)).ToList(), Height);
    }

    private sealed record ImperfectionDto(int Source, LoadDirection Direction, double Angle);

    private sealed class CriteriaDto
    {
        public string Code { get; set; } = string.Empty;
        public CriteriaLevel Level { get; set; }
        public SortedDictionary<string, string> Options { get; set; } = new(StringComparer.Ordinal);
        public List<CoefficientOverride> Overrides { get; set; } = new();
    }

    private sealed record NodeDto(int Id, double X, double Y, double Z);

    private sealed class MemberDto
    {
        public int Id { get; set; }
        public int Start { get; set; }
        public int End { get; set; }
        public int Section { get; set; }
        public int Material { get; set; }
        public MemberBehavior Behavior { get; set; }
        public double RollAngle { get; set; }
        public double?[]? ConnectionAtStart { get; set; }
        public double?[]? ConnectionAtEnd { get; set; }
        public double[]? OffsetAtStart { get; set; }
        public double[]? OffsetAtEnd { get; set; }
        public WarpingRestraint WarpingRestraint { get; set; }
        public int? SectionAtEnd { get; set; }

        /// <summary>Seções intermediárias (formato 12).</summary>
        public List<StationDto>? Stations { get; set; }
        public InertiaVariation InertiaVariation { get; set; } = InertiaVariation.Linear;
        public AxialLimit AxialLimit { get; set; }
        public ElasticFoundation? Foundation { get; set; }
        public StiffnessModifiers? Modifiers { get; set; }
        public MemberDesign? Design { get; set; }

        /// <summary>Critério de projeto e campos próprios (formato 14).</summary>
        public CriterionLink? Criterion { get; set; }
        public PlacementDto? Placement { get; set; }

        /// <summary>Largura extra só ao vento, em m (formato 45).</summary>
        public double? WindExtraWidth { get; set; }

        /// <summary>Furos na alma (formato 47).</summary>
        public IReadOnlyList<MemberWebOpening>? WebOpenings { get; set; }
    }

    private sealed record StationDto(double Position, int Section);

    private sealed class SupportDto
    {
        public int Node { get; set; }
        public bool[] Fixes { get; set; } = new bool[6];
        public double[]? Springs { get; set; }
        public double[]? Axes { get; set; }
    }

    private sealed class ShellDto
    {
        public int Id { get; set; }
        public int[] Nodes { get; set; } = Array.Empty<int>();
        public double Thickness { get; set; }
        public int Material { get; set; }
        public bool ThinPlate { get; set; }
        public double? BendingThickness { get; set; }
        public ShellModifiers? Modifiers { get; set; }
        public double FoundationModulus { get; set; }
        public FoundationContact FoundationContact { get; set; }
        public OrthotropicMaterial? Orthotropy { get; set; }
        public double[]? MaterialDirection { get; set; }
    }

    private sealed record DiaphragmDto(string Name, int[] Nodes);

    private sealed record SolidDto(int Id, int[] Nodes, int Material);

    private sealed record SolidFaceDto(int Solid, int Face, double[] Traction);
    private sealed record SolidTemperatureDto(int Solid, double Uniform);
    private sealed record SolidPressureDto(int Solid, int Face, double Value, bool Follower);

    private sealed record EqualDto(string Name, int[] Nodes, bool[] Dofs);

    private sealed record TermDto(int Case, double Factor);

    private sealed record CombinationDto(string Name, TermDto[] Terms, CombinationKind Kind = CombinationKind.User, string? Description = null);

    private static int IndexOfCase(StructuralModel model, LoadCase loadCase, string combination)
    {
        for (var i = 0; i < model.LoadCases.Count; i++)
        {
            if (ReferenceEquals(model.LoadCases[i], loadCase))
            {
                return i;
            }
        }

        throw new InvalidOperationException(
            $"A combinação \"{combination}\" usa o caso \"{loadCase.Name}\", que não está na lista de casos do modelo.").With("COMBINACAO_CASO_AUSENTE", ("combinacao", combination), ("caso", loadCase.Name));
    }

    private sealed class LoadCaseDto
    {
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public bool IncludeSelfWeight { get; set; }
        public double SelfWeightFactor { get; set; } = 1.0;
        public LoadNature Nature { get; set; }
        public LoadOccurrence Occurrence { get; set; }
        public string? GammaClass { get; set; }
        public string? PsiClass { get; set; }
        public ImperfectionDto? Imperfection { get; set; }

        /// <summary>Origem do caso de vento gerado (formato 15).</summary>
        public WindCaseOrigin? WindOrigin { get; set; }

        /// <summary>Cor do caso na tela, #RRGGBB (formato 17).</summary>
        public string? Color { get; set; }
        public List<NodalDto> NodalLoads { get; set; } = new();
        public List<UniformDto> UniformLoads { get; set; } = new();
        public List<DistributedDto> DistributedLoads { get; set; } = new();
        public List<PointDto> PointLoads { get; set; } = new();
        public List<PointDto> PointMoments { get; set; } = new();
        public List<DistributedDto> DistributedMoments { get; set; } = new();
        public List<NodalDto> SupportDisplacements { get; set; } = new();
        public List<MemberTemperatureDto> TemperatureLoads { get; set; } = new();
        public List<ElongationDto> Elongations { get; set; } = new();
        public List<ShellPressureDto> ShellPressures { get; set; } = new();
        public List<ShellTemperatureDto> ShellTemperatures { get; set; } = new();
        public List<ShellPointDto> ShellPointLoads { get; set; } = new();
        public List<ShellEdgeDto> ShellEdgeLoads { get; set; } = new();
        public List<SolidFaceDto> SolidFaceLoads { get; set; } = new();
        public List<SolidTemperatureDto> SolidTemperatures { get; set; } = new();
        public List<SolidPressureDto> SolidPressures { get; set; } = new();
        public List<PlatePressure>? PlatePressures { get; set; }
        public List<PlateLineDto>? PlateLineLoads { get; set; }
        public List<PanelLoad>? PanelLoads { get; set; }
        public List<StairLoad>? StairLoads { get; set; }
    }

    private sealed record StairDto(int Id, string? Name, double[] Start, double[] End, double Width, int Risers, double Thickness,
        double StartLanding, double EndLanding, double Finish, double Live, double Fck, double BarDiameter, bool OnGround)
    {
        public static StairDto From(StairRun s) => new(s.Id, s.Name.Length == 0 ? null : s.Name, [s.Start.X, s.Start.Y, s.Start.Z], [s.End.X, s.End.Y, s.End.Z],
            s.Width, s.Risers, s.Thickness, s.StartLanding, s.EndLanding, s.Finish, s.Live, s.Fck, s.BarDiameter, s.OnGround);

        public StairRun ToRun() => Start is not { Length: 3 } a || End is not { Length: 3 } b
            ? throw new InvalidDataException($"Escada {Id}: os apoios precisam das três coordenadas.")
            : new StairRun(Id, new Vector3(a[0], a[1], a[2]), new Vector3(b[0], b[1], b[2]), Width, Risers, Thickness)
            {
                Name = Name ?? "", StartLanding = StartLanding, EndLanding = EndLanding, Finish = Finish, Live = Live, Fck = Fck,
                BarDiameter = BarDiameter, OnGround = OnGround,
            };
    }

    private sealed record PlateLineDto(int Plate, double[] Start, double[] End, double Value, LoadSource? Source = null);

    private sealed record NodalDto(int Node, double[] Values);

    private sealed record UniformDto(int Member, LoadDirection Direction, double Value, bool Projected, LoadSource? Source = null);

    private sealed record DistributedDto(
        int Member, LoadDirection Direction, double StartValue, double EndValue, double StartPosition, double? EndPosition, bool Projected,
        LoadSource? Source = null);

    private sealed record PointDto(int Member, LoadDirection Direction, double Value, double Position);

    private sealed record MemberTemperatureDto(int Member, double Uniform, double GradientY, double GradientZ, double? UniformAtEnd);

    private sealed record ElongationDto(int Member, double Value);

    private sealed record ShellPressureDto(int Shell, double Value, ShellLoadDirection Direction, double[]? NodeValues, bool Follower = false);

    private sealed record ShellTemperatureDto(int Shell, double Uniform, double Gradient);

    private sealed record ShellPointDto(int Shell, double[] Point, double[] Force);

    private sealed record ShellEdgeDto(int Shell, int Edge, double[] Force, double[]? ForceAtEnd);
}

/// <summary>Resultado da migração de um arquivo <c>.reacao</c> de versão anterior.</summary>
/// <param name="FromVersion">Versão do arquivo lido.</param>
/// <param name="ToVersion">Versão para a qual o modelo foi convertido.</param>
/// <param name="Notes">O que foi convertido e o que o usuário precisa completar, em frases prontas para a tela.</param>
public sealed record FileMigration(int FromVersion, int ToVersion, IReadOnlyList<string> Notes);
