using Reacao.Connections.Design;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Solver;
using MemberEndForces = Reacao.Connections.Design.MemberEndForces;
using SectionForces = Reacao.Codes.Design.SectionForces;

namespace Reacao.Connections.Model;

/// <summary>Força e momento (globais, kN e kN·m) que a barra <paramref name="Member"/> aplica na ligação, no nó.</summary>
public sealed record MemberLoad(int Member, Vector3 Force, Vector3 Moment)
{
    /// <summary>
    /// Parte de <see cref="Force"/> que outras barras (a diagonal no pé do pilar) aplicam na barra, com a distância do nó
    /// (m): o trecho acima delas não a leva. Vazia, tudo entra pela ponta de longe do trecho.
    /// </summary>
    public IReadOnlyList<(double Height, Vector3 Force)> Feet { get; init; } = [];
}

/// <summary>Maior tensão de von Mises de uma peça e o aproveitamento σ_vM/f_y.</summary>
/// <param name="Part">Mesmo número das <see cref="PartSolid"/>: id da chapa ou −id da barra.</param>
public sealed record FemPart(int Part, double MaxVonMises, double Fy, double Utilization);

/// <summary>Malha, resultado e tensões por peça da análise de elementos finitos da ligação.</summary>
/// <param name="Mesh">Modelo só de cascas, barras dos parafusos e elos das soldas.</param>
/// <param name="ShellPart">Peça de cada casca (id da casca → Part).</param>
/// <param name="EndNodes">Nó mestre da ponta de cada barra carregada (id da barra → id do nó na malha).</param>
public sealed record ConnectionFemResult(StructuralModel Mesh, AnalysisResult Result, IReadOnlyDictionary<int, int> ShellPart, IReadOnlyList<FemPart> Parts,
    IReadOnlyDictionary<int, int> EndNodes)
{
    /// <summary>Barras da malha que fazem cada parafuso ou chumbador, uma por plano de corte entre duas peças.</summary>
    public IReadOnlyList<FemBoltLink> BoltLinks { get; init; } = Array.Empty<FemBoltLink>();

    /// <summary>Elos da malha que fazem cada solda.</summary>
    public IReadOnlyList<FemWeldLink> WeldLinks { get; init; } = Array.Empty<FemWeldLink>();

    /// <summary>Maior pressão da placa de base no concreto (kN/m²): força da mola do nó pela área dele; 0 sem concreto.</summary>
    public double ConcretePressure { get; init; }

    /// <summary>As cargas desta análise, já nos nós mestres da malha.</summary>
    public required LoadCase Load { get; init; }
}

/// <summary>Trecho de um parafuso entre duas peças (um plano de corte).</summary>
/// <param name="Operation">Operação de parafusos ou chumbadores.</param>
/// <param name="Bolt">Parafuso dentro do grupo (linha·colunas + coluna).</param>
/// <param name="Member">Barra da malha.</param>
/// <param name="PartA">Peça de um lado (0 = concreto).</param>
/// <param name="ThicknessA">Espessura dela onde o parafuso apoia (m; 0 no concreto).</param>
public sealed record FemBoltLink(int Operation, int Bolt, int Member, int PartA, double ThicknessA, int PartB, double ThicknessB);

/// <summary>Elo de solda: a barra da malha e o ponto médio dele.</summary>
public sealed record FemWeldLink(int Operation, int Member, Vector3 Point);

/// <summary>Uma peça na análise elastoplástica: maior deformação plástica equivalente e maior von Mises.</summary>
/// <param name="Ok">ε̄p ≤ 5% (EN 1993-1-5, anexo C, como no CYPE Connect).</param>
public sealed record FemPlasticPart(int Part, double PlasticStrain, double MaxVonMises, double Fy, bool Ok);

/// <summary>Resultado da análise elastoplástica da ligação.</summary>
/// <param name="Converged">A análise convergiu até o fator de carga 1 ou até alguma peça passar de 5% (aí não atende e
/// <paramref name="Problem"/> diz o fator); falso = não convergiu antes disso (inconclusivo).</param>
/// <param name="Problem">Mensagem do solver quando não convergiu, ou o fator em que parou ao passar de 5%.</param>
/// <param name="Linear">A análise linear de onde saíram a malha e o contato.</param>
/// <param name="Step">Último passo convergido, com ε̄p e von Mises por casca; nulo se não convergiu.</param>
public sealed record FemPlasticResult(bool Converged, IReadOnlyList<FemPlasticPart> Parts, string? Problem, ConnectionFemResult Linear, LayeredShellStep? Step)
{
    /// <summary>A ligação atende: convergiu e nenhuma peça passa de 5%.</summary>
    public bool Ok => Converged && Parts.All(p => p.Ok);
}

/// <summary>Flambagem linear da ligação: fatores críticos das cargas e formas dos modos, sobre a malha da análise linear.</summary>
/// <param name="Buckling">Modos em ordem crescente do fator; quanto menor o primeiro, mais perto a ligação está de ficar instável.</param>
public sealed record FemBucklingResult(BucklingResult Buckling, ConnectionFemResult Linear);

/// <summary>Rigidez à rotação da ligação pelos elementos finitos e a classificação da NBR 8800 (6.1.2).</summary>
/// <param name="Initial">S_j,ini (kN·m/rad).</param>
public sealed record FemStiffness(double Initial, Codes.Nbr.ConnectionRigidity Rigidity);

/// <summary>
/// Elementos finitos de casca da ligação genérica (8.6a, ADR 0162), no solver do Reação, análise linear elástica.
/// <para>
/// Chapas e um trecho de cada barra (mesas e alma pela superfície média, de comprimento max(2·d; 0,3 m) por padrão, a partir do
/// corte) viram quadriláteros; os parafusos são barras elásticas entre corpos rígidos com os nós de cada peça em volta
/// do furo; as soldas são elos curtos e rígidos dos nós da chapa encostados na outra peça ao nó mais próximo dela. Na
/// ponta de cada barra um corpo rígido recebe a carga (barras apoiadas) ou fica preso (a barra que apoia); na base, os
/// chumbadores ficam presos.
/// </para>
/// </summary>
public static partial class ConnectionFem
{
    private const double SteelE = 200e6;
    private const double SteelG = SteelE / 2.6;

    /// <summary>E do concreto do bloco quando não informado (kN/m²): da ordem do E_cs de um C25 (NBR 6118, 8.2.8).</summary>
    public const double DefaultConcreteModulus = 24e6;

    /// <summary>
    /// As cargas das barras apoiadas a partir dos esforços de uma combinação (<see cref="ConnectionForces.At"/> ou as
    /// linhas digitadas na janela): a força e o momento globais que cada barra apoiada (e cada adicional) aplica no nó. A barra que apoia (e a
    /// continuação do pilar) fica de fora, porque nos elementos finitos ela é presa.
    /// </summary>
    public static IReadOnlyList<MemberLoad> LoadsFrom(StructuralModel model, SteelConnection c, IEnumerable<MemberEndForces> ends)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(ends);
        var models = (c as GenericConnection)?.MemberModels;
        var loaded = (c as GenericConnection)?.OtherMembers?.Append(c.SupportedMember).ToHashSet() ?? new HashSet<int> { c.SupportedMember };
        return ends.Where(e => loaded.Contains(e.Member))
            .Select(e => models?.FirstOrDefault(x => x.Member == e.Member) is { } mm
                ? e with { Forces = Keep(e.Forces, mm.Forces), After = e.After is { } a ? Keep(a, mm.Forces) : null }
                : e)
            .Select(e => At(model, c.Node, e))
            .ToList();
    }

    /// <summary>Do corte da barra até o ponto de aplicação da carga do modelo de cálculo dela (0 sem modelo).</summary>
    private static double LoadReach(StructuralModel model, GenericConnection c, int member) =>
        c.MemberModels?.FirstOrDefault(x => x.Member == member)?.LoadDistance is { } l and > 0
            ? l - ConnectionOperations.Start(model, c, member)
            : 0;

    /// <summary>
    /// Até onde vão as chapas soldadas ou parafusadas na barra, medido da ponta dela, mais uma altura <paramref name="d"/>:
    /// a carga entra longe da última peça presa (na ponta da mísula, as soldas dela saíam o triplo; achado da ponte OpenSees).
    /// </summary>
    private static double PartReach(StructuralModel model, GenericConnection c, int member, double d)
    {
        var parts = c.Operations.OfType<WeldOperation>().Where(w => w.TargetIsMember && w.Target == member).Select(w => w.Part)
            .Concat(c.Operations.OfType<BoltOperation>().Where(b => b.Parts.Contains(-member)).SelectMany(b => b.Parts.Where(x => x > 0)))
            .ToHashSet();
        if (parts.Count == 0)
        {
            return 0;
        }

        var f = ConnectionGeometry.Frame(model, c.Node, new PartPlacement(member, ConnectionOperations.Start(model, c, member), 0, 0, PartPlane.YZ));
        return ConnectionGeometry.Plates(model, c).Where(p => parts.Contains(p.Part)).SelectMany(p => p.Faces.SelectMany(x => x))
            .Select(v => Vector3.Dot(v - f.Origin, f.N)).DefaultIfEmpty(0).Max() + d;
    }

    /// <summary>Só os esforços do modelo de cálculo da barra (formato 25, como o N-Vy-Mz do fluxo de referência); os outros zeram.</summary>
    private static SectionForces Keep(SectionForces s, ForceComponents k) => s with
    {
        N = k.HasFlag(ForceComponents.N) ? s.N : 0,
        Vy = k.HasFlag(ForceComponents.Vy) ? s.Vy : 0,
        Vz = k.HasFlag(ForceComponents.Vz) ? s.Vz : 0,
        T = k.HasFlag(ForceComponents.Mx) ? s.T : 0,
        My = k.HasFlag(ForceComponents.My) ? s.My : 0,
        Mz = k.HasFlag(ForceComponents.Mz) ? s.Mz : 0,
    };

    /// <summary>
    /// O que a barra aplica no nó. Na face de normal +x do trecho à esquerda da seção, o resto da barra aplica
    /// (N, −Vy, −Vz) e (T, −My, Mz) nos eixos locais (convenção de <see cref="InternalForces"/>, Martha). No nó inicial
    /// é isso; no final, o oposto; na barra que passa pelo nó, a diferença entre a seção depois e a de antes.
    /// </summary>
    internal static MemberLoad At(StructuralModel model, int node, MemberEndForces e)
    {
        var m = model.Members.First(x => x.Id == e.Member);
        var r = m.LocalAxes();
        var (x, y, z) = (new Vector3(r[0, 0], r[0, 1], r[0, 2]), new Vector3(r[1, 0], r[1, 1], r[1, 2]), new Vector3(r[2, 0], r[2, 1], r[2, 2]));
        (Vector3 F, Vector3 M) Face(SectionForces s) =>
            (x * s.N - y * s.Vy - z * s.Vz, x * s.T - y * s.My + z * s.Mz);
        var (f, mo) = Face(e.Forces);
        if (e.After is { } after)
        {
            var (fa, ma) = Face(after);
            (f, mo) = (fa - f, ma - mo);
        }
        else if (m.End.Id == node)
        {
            (f, mo) = (f * -1, mo * -1);
        }

        return new MemberLoad(m.Id, f, mo) { Feet = e.Feet };
    }

    /// <summary>Monta e resolve; <paramref name="meshSize"/> é o lado máximo dos elementos (m) e <paramref name="depths"/> o comprimento do trecho de cada barra, em alturas do perfil (mínimo 0,3 m).</summary>
    /// <param name="concreteModulus">E do concreto do bloco (kN/m²), para o apoio da placa de base (só na base de pilar).</param>
    public static ConnectionFemResult Analyze(StructuralModel model, GenericConnection c, IReadOnlyList<MemberLoad> loads, double meshSize = 0.025, double depths = 2,
        double concreteModulus = DefaultConcreteModulus)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(loads);
        return AnalyzeEach(model, c, [loads], meshSize, depths, concreteModulus).Single();
    }

    /// <summary>
    /// <see cref="Analyze"/> para várias combinações na mesma ligação: a malha é montada uma vez, e as rigidezes das cascas
    /// e as fatorações servem a todas. Preguiçoso: a malha é a mesma, com o contato da vez, então cada resultado só vale
    /// até pedir o seguinte.
    /// </summary>
    internal static IEnumerable<ConnectionFemResult> AnalyzeEach(StructuralModel model, GenericConnection c, IEnumerable<IReadOnlyList<MemberLoad>> loadSets, double meshSize,
        double depths = 2, double concreteModulus = DefaultConcreteModulus)
    {
        if (!(meshSize > 0) || !(depths > 0) || !(concreteModulus > 0))
        {
            throw new ArgumentException("O tamanho dos elementos, o comprimento das barras e o E do concreto precisam ser positivos.");
        }

        var b = new Builder(model, ConnectionOperations.Prepared(model, c), meshSize, depths, concreteModulus);
        var mesh = b.Build();
        var bars = b.Contacts.ToDictionary(id => id, mesh.GetMember);
        var factors = new LinearStaticAnalysis.FactorCache();
        // Contato por conjunto ativo: as barras de contato que tracionam saem; as retiradas cujos nós se aproximam voltam;
        // repete até o conjunto parar de mudar. Cada combinação parte de todas encostadas, e a previsão com a fatoração delas
        // dá o conjunto que a rodada seguinte confirma: sem ela eram umas cinco fatorações por combinação.
        var off = new HashSet<int>();
        ContactPrediction? prediction = null;
        var predicted = false;
        foreach (var loads in loadSets)
        {
            Close(off.ToList());
            var load = b.Load(loads);
            AnalysisResult result;
            for (var pass = 0; ; pass++)
            {
                result = LinearStaticAnalysis.Run(mesh, load, factors);
                var r = result;
                var open = bars.Keys.Where(id => !off.Contains(id) && r.MemberEnd(id).FxJ > 1e-9).ToList();
                var close = off.Where(id => Closing(r, bars[id])).ToList();
                if ((open.Count == 0 && close.Count == 0) || pass == 20)
                {
                    break;
                }

                if (pass == 0)
                {
                    if (!predicted)
                    {
                        // Com milhares de contatos a flexibilidade entre todos custa mais que as poucas fatorações que ela poupa.
                        (prediction, predicted) = (bars.Count > 600 ? null : ContactPrediction.Of(mesh, load, [.. bars.Values], factors), true);
                    }

                    open = prediction?.Open(result)?.ToList() ?? open;
                }

                open.ForEach(id => mesh.RemoveMember(id));
                off.UnionWith(open);
                Close(close);
            }

            var parts = b.ShellPart
                .GroupBy(p => p.Value)
                .Select(g =>
                {
                    var s = g.Max(p => result.ShellStress(p.Key).MaxVonMises);
                    var fy = b.Fy(g.Key);
                    return new FemPart(g.Key, s, fy, s / fy);
                })
                .OrderBy(p => p.Part)
                .ToList();
            yield return new ConnectionFemResult(mesh, result, b.ShellPart, parts, b.EndNodes)
            {
                Load = load,
                BoltLinks = b.BoltLinks,
                WeldLinks = b.WeldLinks,
                ConcretePressure = b.ConcreteAreas.Where(x => !off.Contains(x.Key)).Select(x => Math.Max(-result.MemberEnd(x.Key).FxJ, 0) / x.Value).DefaultIfEmpty(0).Max(),
            };
        }

        void Close(List<int> contacts)
        {
            contacts.ForEach(id => mesh.AddMember(bars[id]));
            off.ExceptWith(contacts);
        }
    }

    /// <summary>
    /// S_j,ini no eixo forte da barra apoiada: momento de 1 kN·m na ponta do trecho da viga (análise linear), rotação
    /// do nó mestre menos a flexão do próprio trecho (M·L/(E·I), com o I das cascas pela superfície média); a parte do
    /// pilar dentro do trecho entra na ligação, como o painel da alma no método dos componentes. Classificação pela
    /// NBR 8800, 6.1.2, com o vão da viga no modelo. A NBR pede S_i a 2/3 do momento resistente; no regime linear é a
    /// inicial.
    /// </summary>
    public static FemStiffness RotationalStiffness(StructuralModel model, GenericConnection c, double meshSize = 0.025, double depths = 2)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var (beam, axis, inertia, length, _) = BeamBending(model, c, depths);
        var fem = Analyze(model, c, new[] { new MemberLoad(beam.Id, Vector3.Zero, axis) }, meshSize, depths);
        var u = fem.Result.Displacement(fem.EndNodes[beam.Id]);
        var phi = Vector3.Dot(new Vector3(u.Rx, u.Ry, u.Rz), axis) - length / (SteelE * inertia);
        var s = 1 / Math.Abs(phi);
        return new FemStiffness(s, Classify(beam, s, inertia));
    }

    private static Codes.Nbr.ConnectionRigidity Classify(Member beam, double s, double inertia)
    {
        var span = (new Vector3(beam.End.X, beam.End.Y, beam.End.Z) - new Vector3(beam.Start.X, beam.Start.Y, beam.Start.Z)).Length;
        return Codes.Nbr.Nbr8800Connections.Classify(s, SteelE, inertia, span);
    }

    /// <summary>
    /// Viga apoiada em flexão no eixo forte, pela superfície média das cascas: eixo do momento (global), I e Z da seção
    /// média (h_m = (d − t_f)/2) e comprimento do trecho na malha.
    /// </summary>
    private static (Member Beam, Vector3 Axis, double Inertia, double Length, double PlasticModulus) BeamBending(StructuralModel model, GenericConnection c, double depths)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var beam = model.Members.First(m => m.Id == c.SupportedMember);
        double D(string n) => ConnectionChecks.Dimension(beam, n)
            ?? throw new ArgumentException($"Ligação {c.Id}: a barra {beam.Id} precisa de perfil I de catálogo.");
        var (d, bf, tw, tf) = (D("d"), D("bf"), D("tw"), D("tf"));
        var r = beam.LocalAxes();
        var axis = beam.Section.AxisOnLocalY == SectionAxis.Y ? new Vector3(r[2, 0], r[2, 1], r[2, 2]) : new Vector3(r[1, 0], r[1, 1], r[1, 2]);
        var hm = (d - tf) / 2;
        var inertia = tw * Math.Pow(2 * hm, 3) / 12 + 2 * bf * tf * hm * hm;
        return (beam, axis, inertia, new[] { depths * d, 0.3, LoadReach(model, c, beam.Id), PartReach(model, c, beam.Id, d) }.Max(), bf * tf * 2 * hm + tw * hm * hm);
    }

    /// <summary>
    /// Flambagem linear (8.6d): a malha e o contato da análise linear (<see cref="Analyze"/>), com a rigidez geométrica
    /// das tensões de membrana das cascas (<see cref="BucklingAnalysis"/>). Como no CYPE Connect, devolve só os fatores
    /// e os modos, sem limite: quem projeta julga o primeiro fator.
    /// A ponta de cada barra carregada fica presa para o lado (y local) e na torção (x local), como o resto da barra a
    /// prende na estrutura; sem isso o primeiro modo da articulada é o trecho tombando de lado, preso só pelas
    /// cantoneiras ou pela chapa (fator espúrio, achado da conferência de 22/12). Na base nada muda. <paramref name="holdEnds"/>
    /// falso deixa a malha livre.
    /// </summary>
    public static FemBucklingResult Buckling(StructuralModel model, GenericConnection c, IReadOnlyList<MemberLoad> loads, int modes = 3, double meshSize = 0.025,
        double depths = 2, double concreteModulus = DefaultConcreteModulus, bool holdEnds = true)
    {
        var linear = Analyze(model, c, loads, meshSize, depths, concreteModulus);
        if (holdEnds && c.SupportingMember != 0) // na base o pilar já sai soldado na placa: nada a segurar
        {
            foreach (var (id, master) in linear.EndNodes)
            {
                var axes = model.Members.First(m => m.Id == id).LocalAxes();
                double Along(int row, Vector3 v) => axes[row, 0] * v.X + axes[row, 1] * v.Y + axes[row, 2] * v.Z;
                var mine = loads.Where(l => l.Member == id).ToList();
                // shortcut: com força lateral ou torção na ponta, prender levaria a carga direto ao apoio; fica livre.
                if (mine.Any(l => Math.Abs(Along(1, l.Force)) > 1e-9 || Math.Abs(Along(0, l.Moment)) > 1e-9))
                {
                    continue;
                }

                linear.Mesh.AddSupport(new Support(linear.Mesh.GetNode(master), [false, true, false, true, false, false]) { Axes = axes });
            }
        }

        return new FemBucklingResult(BucklingAnalysis.Run(linear.Mesh, linear.Load, modes), linear);
    }

    /// <summary>Limite da deformação plástica equivalente (EN 1993-1-5, anexo C.8, nota 1).</summary>
    public const double PlasticLimit = 0.05;

    /// <summary>
    /// Análise elastoplástica (8.6b): a malha e o contato da análise linear (<see cref="Analyze"/>), com as cascas em
    /// camadas de von Mises bilinear (f_y de cada peça, inclinação E/1000 depois do escoamento, ν = 0,3, 5 camadas) pela
    /// <see cref="LayeredShellAnalysis"/>, em <paramref name="steps"/> passos até a carga. Parafusos, soldas e contato
    /// seguem lineares.
    /// </summary>
    public static FemPlasticResult Plastic(StructuralModel model, GenericConnection c, IReadOnlyList<MemberLoad> loads, double meshSize = 0.025, double depths = 2, int steps = 10,
        double concreteModulus = DefaultConcreteModulus) =>
        PlasticFrom(Analyze(model, c, loads, meshSize, depths, concreteModulus), steps);

    /// <summary>A elastoplástica a partir da análise linear já feita.</summary>
    internal static FemPlasticResult PlasticFrom(ConnectionFemResult linear, int steps = 10)
    {
        var fy = linear.Parts.ToDictionary(p => p.Part, p => p.Fy);
        var sections = Sections(linear);
        try
        {
            // Até 1/8 do passo: acima da resistência a análise só rasteja (passos de 1/64 com dez iterações cada). E para
            // no primeiro trecho em que alguma peça passa de 5%: daí em diante a resposta é "não atende" de qualquer jeito
            // (a chapa vira mecanismo e só o encruamento E/1000 segura; achado da ponte OpenSees).
            // Enquanto nada escoa a resposta é a linear, que já se conhece: os passos até 90% do começo do escoamento vão num só.
            var yields = linear.Parts.Select(p => p.MaxVonMises / p.Fy).DefaultIfEmpty(0).Max();
            var elastic = Math.Clamp((int)(0.9 * steps / Math.Max(yields, 1e-9)), 1, steps);
            var path = Enumerable.Range(elastic, steps - elastic + 1).Select(i => (double)i / steps).ToList();
            var last = LayeredShellAnalysis.Run(linear.Mesh, linear.Load, sections,
                new LayeredShellOptions { Path = path, Steps = 1, MaxHalvings = 3, StopAtPlasticStrain = PlasticLimit })[^1];
            var parts = linear.ShellPart.GroupBy(p => p.Value).Select(g =>
            {
                var ep = g.Max(p => last.PlasticStrain.GetValueOrDefault(p.Key));
                return new FemPlasticPart(g.Key, ep, g.Max(p => last.VonMises.GetValueOrDefault(p.Key)), fy[g.Key], ep <= PlasticLimit);
            }).OrderBy(p => p.Part).ToList();
            var stopped = last.LoadFactor < 1 - 1e-9
                ? $"Parou no fator de carga {last.LoadFactor:0.###}: a deformação plástica já passou de {PlasticLimit:P0}."
                : null;
            return new FemPlasticResult(true, parts, stopped, linear, last);
        }
        catch (InvalidOperationException e)
        {
            return new FemPlasticResult(false, Array.Empty<FemPlasticPart>(), e.Message, linear, null);
        }
    }

    /// <summary>
    /// Inclinação do trecho plástico do aço na tração uniaxial, E/1000, como no memorial de cálculo do fluxo de
    /// referência (ADR 0163, 8.8b). O material pede o módulo plástico H, e a inclinação é E·H/(E + H): H = E/999 dá E/1000.
    /// </summary>
    public const double Hardening = SteelE / 999;

    /// <summary>Cascas em camadas de von Mises bilinear (f_y de cada peça, <see cref="Hardening"/>, ν = 0,3, 5 camadas).</summary>
    private static Dictionary<ShellElement, LayeredSection> Sections(ConnectionFemResult linear)
    {
        var fy = linear.Parts.ToDictionary(p => p.Part, p => p.Fy);
        return linear.Mesh.Shells.ToDictionary(
            s => s,
            s => LayeredSection.Uniform(s.Thickness, LayerMaterial.VonMises(SteelE, 0.3, fy[linear.ShellPart[s.Id]], Hardening), 5));
    }

    /// <summary>Os dois nós de uma barra de contato retirada se aproximam (penetrariam).</summary>
    private static bool Closing(AnalysisResult r, Member contact)
    {
        var (from, to) = (contact.Start, contact.End);
        var (a, b) = (r.Displacement(from.Id), r.Displacement(to.Id));
        var d = new Vector3(to.X - from.X, to.Y - from.Y, to.Z - from.Z).Normalized();
        return Vector3.Dot(new Vector3(b.Ux - a.Ux, b.Uy - a.Uy, b.Uz - a.Uz), d) < -1e-12;
    }

    /// <summary>
    /// E_cs do concreto (kN/m²) pelo f_ck (kN/m²): E_ci = α_E·5600·√f_ck até C50 (21,5·10³·α_E·(f_ck/10 + 1,25)^⅓ acima) e α_i = 0,8 + 0,2·f_ck/80 ≤ 1, em MPa,
    /// com α_E = 1 (NBR 6118:2023, 8.2.8).
    /// </summary>
    internal static double SecantModulus(double fck)
    {
        var mpa = fck / 1000;
        var eci = mpa <= 50 ? 5600 * Math.Sqrt(mpa) : 21.5e3 * Math.Cbrt(mpa / 10 + 1.25);
        return Math.Min(0.8 + 0.2 * mpa / 80, 1) * eci * 1000;
    }

    /// <summary>Aço da chapa ou do enrijecedor de número <paramref name="part"/>.</summary>
    internal static string PartSteel(GenericConnection c, int part) => c.Operations.First(o => o.Id == part) switch
    {
        PlateOperation p => p.Steel,
        StiffenerOperation s => s.Steel,
        var o => throw new ArgumentException($"Ligação {c.Id}: a operação {o.Id} não é uma peça de aço."),
    };

    private sealed class Builder(StructuralModel model, GenericConnection c, double size, double depths, double concrete)
    {
        private readonly StructuralModel _mesh = new();
        private readonly Dictionary<int, List<Node>> _partNodes = new();
        private readonly Dictionary<int, List<ShellElement>> _partShells = new();
        private readonly Dictionary<int, (Node Master, Vector3 Node)> _ends = new();
        private readonly Dictionary<int, List<(double At, List<Node> Ring)>> _sections = new();
        private bool _lug;

        /// <summary>Corte da barra (face do apoio) e os eixos locais de momento liberados no nó (ponta rotulada no cálculo).</summary>
        private readonly Dictionary<int, (Vector3 Face, Vector3[] Released)> _pins = new();
        private readonly HashSet<Node> _tied = new();
        private readonly HashSet<int> _fixed = new();
        private readonly List<(Vector3 Point, Vector3 Axis, IReadOnlyList<int> Parts)> _bolts = new();
        private readonly Dictionary<(long, long, long), Node> _aux = new();

        private static (long, long, long) Key(Vector3 p) => ((long)Math.Round(p.X * 1e6), (long)Math.Round(p.Y * 1e6), (long)Math.Round(p.Z * 1e6));
        private readonly Dictionary<(long, long, long), Node> _stubNodes = new();
        private readonly Material _steel = new("aço", SteelE, ShearModulus: SteelG);
        private int _node;
        private int _shell;
        private int _member;

        public Dictionary<int, int> ShellPart { get; } = new();

        public List<FemBoltLink> BoltLinks { get; } = new();

        public List<FemWeldLink> WeldLinks { get; } = new();

        /// <summary>Barras de contato da malha, que só trabalham à compressão (<see cref="AnalyzeEach"/>).</summary>
        public List<int> Contacts { get; } = new();

        /// <summary>Molas do concreto (barra da malha → área da placa que ela representa).</summary>
        public Dictionary<int, double> ConcreteAreas { get; } = new();

        private readonly Dictionary<int, double> _lengths = new();

        private double Depth(int id) => ConnectionChecks.Dimension(model.Members.First(m => m.Id == id), "d")!.Value;

        public Dictionary<int, int> EndNodes => _ends.ToDictionary(e => e.Key, e => e.Value.Master.Id);

        /// <summary>
        /// Trecho da barra na malha: max(depths·d; 0,3 m), estendido até o ponto de aplicação da carga do modelo de cálculo da
        /// barra e até uma altura além da última chapa presa nela.
        /// </summary>
        public double Length(int id) => _lengths.TryGetValue(id, out var l) ? l : _lengths[id] = new[]
            {
                depths * Depth(id), 0.3, LoadReach(model, c, id), PartReach(model, c, id, Depth(id)),
                Stiffeners(id).Select(x => x.Position + 2 * size).DefaultIfEmpty(0).Max(),
            }.Max();

        public double Fy(int part)
        {
            if (part > 0)
            {
                return ConnectionMaterials.Steel(PartSteel(c, part)).Fy;
            }

            var m = model.Members.First(x => x.Id == -part);
            // shortcut: aço da barra pelo nome do material; sem catálogo, f_y de 250 MPa (MR250), até a barra guardar o aço.
            return Catalogs.Materials.SteelGrades.Of(m.Material)?.Fy ?? 250e3;
        }

        public StructuralModel Build()
        {
            // shortcut: perfil adicional (formato 32) só na vista; malhá-lo como alma e mesas quando uma ligação pronta usar.
            if (c.Operations.OfType<ProfileOperation>().FirstOrDefault() is { } profile)
            {
                throw new ArgumentException($"Ligação {c.Id}: o perfil adicional {profile.Id} ainda não entra nos elementos finitos.");
            }

            var bolts = BoltPoints().ToList();
            _bolts.AddRange(bolts.Select(b => (b.Point, b.Axis, b.Parts)));
            _fixed.Add(c.SupportingMember);
            if (Continuation() is { } through)
            {
                _fixed.Add(through);
            }

            // Barras adicionais (formato 31) entram soltas e carregadas como a apoiada; só as de perfil I de catálogo.
            var others = (c.OtherMembers ?? []).Where(id => ConnectionChecks.Dimension(model.Members.First(m => m.Id == id), "d") is not null);
            foreach (var id in new[] { c.SupportingMember, c.SupportedMember }.Concat(_fixed).Concat(others).Where(x => x != 0).Distinct())
            {
                Stub(id, bolts);
            }

            foreach (var p in c.Operations.OfType<PlateOperation>())
            {
                Plate(p, bolts);
            }

            foreach (var w in c.Operations.OfType<WeldOperation>())
            {
                Weld(w.Id, w.Part, w.TargetIsMember ? -w.Target : w.Target);
            }

            foreach (var x in c.Operations.OfType<ContactOperation>().Where(x => x.Kind == ContactKind.Welded))
            {
                Weld(x.Id, x.PartA, x.PartB);
            }

            Contact();
            if (c.SupportingMember == 0)
            {
                Bearing();
            }

            foreach (var (op, index, point, axis, parts, layout) in bolts)
            {
                Bolt(op, index, point, axis, parts, layout);
            }

            return _mesh;
        }

        /// <summary>As cargas das barras, levadas aos nós mestres das pontas, num caso novo da malha.</summary>
        public LoadCase Load(IReadOnlyList<MemberLoad> loads)
        {
            var load = new LoadCase("ligação");
            foreach (var (id, (master, node)) in _ends)
            {
                var l = loads.FirstOrDefault(x => x.Member == id);
                if (l is null)
                {
                    continue;
                }

                // Leva a carga do nó para a ponta do trecho sem mudar a resultante em relação ao nó.
                var arm = new Vector3(master.X, master.Y, master.Z) - node;
                var (force, m) = (l.Force, l.Moment - Vector3.Cross(arm, l.Force));
                // A diagonal do pé empurra o pilar na altura dela, não na ponta do trecho: a cortante dela vezes a altura do
                // trecho virava momento que o pilar não tem. Repartida por igual na seção, que é simétrica.
                foreach (var (height, foot) in l.Feet)
                {
                    var (at, ring) = _sections[id].MinBy(s => Math.Abs(s.At - height));
                    foreach (var n in ring)
                    {
                        load.Add(new NodalLoad(n, foot.X / ring.Count, foot.Y / ring.Count, foot.Z / ring.Count, 0, 0, 0));
                    }

                    force -= foot;
                    m += Vector3.Cross(arm - arm.Normalized() * at, foot);
                }

                // Ponta rotulada no cálculo: a rótula do modelo de barras fica no eixo do apoio, mas a da ligação é na face
                // dele. Com a resultante no nó, a cortante vezes meia altura do pilar (e mais) virava momento na ligação
                // articulada (varredura de 26/12: tê, cantoneira de assento e chapa de cisalhamento reprovavam com
                // parafusos tracionados sob cortante pura). Momento liberado nulo na face.
                if (_pins.TryGetValue(id, out var pin))
                {
                    var atFace = l.Moment - Vector3.Cross(pin.Face - node, l.Force);
                    foreach (var axis in pin.Released)
                    {
                        atFace -= axis * Vector3.Dot(atFace, axis);
                    }

                    m = atFace - Vector3.Cross(new Vector3(master.X, master.Y, master.Z) - pin.Face, l.Force);
                }
                load.Add(new NodalLoad(master, force.X, force.Y, force.Z, m.X, m.Y, m.Z));
            }

            _mesh.AddLoadCase(load);
            return load;
        }

        private int? Continuation() => ConnectionGeometry.Continuation(model, c);

        /// <summary>
        /// Enrijecedores no trecho da barra, com a posição medida da ponta dela: na continuação do pilar entram os de
        /// posição negativa da barra que apoia (formato 30, ADR 0254), com o sinal trocado.
        /// </summary>
        private IEnumerable<StiffenerOperation> Stiffeners(int id)
        {
            var through = id != c.SupportingMember && id == Continuation();
            return c.Operations.OfType<StiffenerOperation>()
                .Where(o => o.Member == id ? o.Position >= 0 : through && o.Member == c.SupportingMember && o.Position < 0)
                .Select(o => o.Member == id ? o : o with { Member = id, Position = -o.Position });
        }

        /// <summary>Cada parafuso (ou chumbador): ponto no plano da operação, eixo (normal), peças e grupo.</summary>
        private IEnumerable<(int Op, int Index, Vector3 Point, Vector3 Axis, IReadOnlyList<int> Parts, BoltGroup Layout)> BoltPoints()
        {
            foreach (var op in c.Operations)
            {
                var (layout, at, parts) = op switch
                {
                    BoltOperation b => (b.Layout, b.At, b.Parts),
                    AnchorOperation a => (a.Layout, a.At, a.Parts),
                    _ => (null!, null!, null!),
                };
                if (layout is null)
                {
                    continue;
                }

                var f = ConnectionGeometry.Frame(model, c.Node, at);
                // Chapa pelo número da operação; barra como −id, como em PartSolid (formato 27, ADR 0251).
                var resolved = parts.ToList();
                if (op is AnchorOperation)
                {
                    resolved.Add(0);
                }

                for (var i = 0; i < layout.Rows; i++)
                {
                    for (var j = 0; j < layout.Columns; j++)
                    {
                        var (u, v) = ((j - (layout.Columns - 1) / 2.0) * layout.Gauge, (i - (layout.Rows - 1) / 2.0) * layout.Pitch);
                        yield return (op.Id, i * layout.Columns + j, f.Origin + f.U * u + f.V * v, f.N, resolved, layout);
                    }
                }
            }
        }

        private void Stub(int id, IReadOnlyList<(int Op, int Index, Vector3 Point, Vector3 Axis, IReadOnlyList<int> Parts, BoltGroup Layout)> bolts)
        {
            var m = model.Members.First(x => x.Id == id);
            double D(string n) => ConnectionChecks.Dimension(m, n)
                ?? throw new ArgumentException($"Ligação {c.Id}: a barra {id} precisa de perfil I de catálogo para os elementos finitos.");
            var (d, bf, tw, tf) = (D("d"), D("bf"), D("tw"), D("tf"));
            var start = ConnectionOperations.Start(model, c, id);
            var ends = ConnectionOperations.Ends(model, c, id);
            var length = Length(id);
            var lying = m.Section.AxisOnLocalY == SectionAxis.Y ? Math.PI / 2 : 0;
            // u = largura (y local), v = altura (z local), n = ao longo da barra.
            var f = ConnectionGeometry.Frame(model, c.Node, new PartPlacement(id, start, 0, 0, PartPlane.YZ, lying));
            var hm = (d - tf) / 2;
            var mine = bolts.Where(b => b.Parts.Contains(-id)).Select(b => Local(f, b.Point)).ToList();
            // Recorte junto ao nó, com o comprimento medido da ponta da barra (depois dos cortes) e a altura da face do
            // perfil: sai a mesa do lado recortado e a alma além da altura.
            var copes = c.Operations.OfType<CopeOperation>().Where(o => o.Member == id).ToList();
            bool Coped(double n, double v) => copes.Any(o => n < o.Length && (o.Top ? v > d / 2 - o.Depth : v < o.Depth - d / 2));
            var stiffeners = Stiffeners(id).ToList();
            // Chapa de topo rente à ponta (superfície média a meia espessura dela) vai para a própria ponta na malha: a sobra
            // de meia espessura viraria uma tira fina de cascas que escoa primeiro e trava a análise plástica.
            double Station(StiffenerOperation o) => o.Position <= o.Thickness / 2 + 1e-9 ? 0 : o.Position;
            var along = Lines(0, length, mine.Select(p => p.N).Concat(copes.Select(o => o.Length)).Concat(stiffeners.Select(Station)));
            var across = Lines(-bf / 2, bf / 2, mine.Select(p => p.U).Append(0));
            var up = Lines(-hm, hm, mine.Select(p => p.V).Concat(copes.Select(o => o.Top ? d / 2 - o.Depth : o.Depth - d / 2)));
            var nodes = new Dictionary<(int, long, long), Node>();
            Node At(int k, double u, double v)
            {
                var key = (k, (long)Math.Round(u * 1e6), (long)Math.Round(v * 1e6));
                if (!nodes.TryGetValue(key, out var n))
                {
                    // Os trechos das duas barras do pilar contínuo começam na mesma seção: o nó é um só.
                    // Corte pela chapa (plano inclinado): cada fibra começa na própria ponta, e o desvio some até a ponta de longe.
                    var off = ends(u, v) - start;
                    var p = f.Origin + f.U * u + f.V * v + f.N * (along[k] + off * (1 - along[k] / along[^1]));
                    var at = ((long)Math.Round(p.X * 1e6), (long)Math.Round(p.Y * 1e6), (long)Math.Round(p.Z * 1e6));
                    if (!_stubNodes.TryGetValue(at, out n))
                    {
                        _stubNodes[at] = n = Add(-id, p);
                    }

                    nodes[key] = n;
                }

                return n;
            }

            for (var k = 0; k + 1 < along.Count; k++)
            {
                var middle = (along[k] + along[k + 1]) / 2;
                for (var i = 0; i + 1 < up.Count; i++)
                {
                    if (Coped(middle, (up[i] + up[i + 1]) / 2))
                    {
                        continue;
                    }

                    Quad(-id, tw, At(k, 0, up[i]), At(k + 1, 0, up[i]), At(k + 1, 0, up[i + 1]), At(k, 0, up[i + 1]));
                }

                foreach (var v in new[] { -hm, hm }.Where(v => !Coped(middle, v)))
                {
                    for (var i = 0; i + 1 < across.Count; i++)
                    {
                        Quad(-id, tf, At(k, across[i], v), At(k + 1, across[i], v), At(k + 1, across[i + 1], v), At(k, across[i + 1], v));
                    }
                }
            }

            // Enrijecedor pela superfície média: da alma (u = 0) à borda da mesa, entre as mesas, com os nós do perfil.
            // shortcut: sem os chanfros dos cantos na malha (só na vista 3D); cortá-los quando a malha do trecho for por triângulos.
            foreach (var o in stiffeners)
            {
                var k = along.FindIndex(x => Math.Abs(x - Station(o)) < 1e-6);
                if (k < 0)
                {
                    throw new ArgumentException($"Ligação {c.Id}: o enrijecedor {o.Id} fica fora do trecho da barra {id} (posição {o.Position} m).");
                }

                var own = _partNodes.TryGetValue(o.Id, out var l) ? l : _partNodes[o.Id] = new List<Node>();
                foreach (var side in o.BothSides ? new[] { 1, -1 } : new[] { o.Side == PartSide.Front ? 1 : -1 })
                {
                    var us = across.Where(u => side * u >= -1e-9).ToList();
                    for (var i = 0; i + 1 < us.Count; i++)
                    {
                        for (var j = 0; j + 1 < up.Count; j++)
                        {
                            var q = new[] { At(k, us[i], up[j]), At(k, us[i + 1], up[j]), At(k, us[i + 1], up[j + 1]), At(k, us[i], up[j + 1]) };
                            own.AddRange(q.Except(own));
                            Quad(o.Id, o.Thickness, q[0], q[1], q[2], q[3]);
                        }
                    }
                }
            }

            var last = along.Count - 1;
            var ring = nodes.Where(x => x.Key.Item1 == last).Select(x => x.Value).ToList();
            var center = f.Origin + f.N * along[last];
            _tied.UnionWith(ring);
            if (_fixed.Contains(id))
            {
                // Preso nos próprios nós: a reação sai das cascas (um corpo rígido sem elemento no nó mestre não devolve reação).
                foreach (var n in ring)
                {
                    _mesh.AddSupport(new Support(n, new[] { true, true, true, true, true, true }));
                }

                return;
            }

            var master = Add(int.MinValue, center);
            _mesh.AddRigidBody($"ponta {id}", ring.Prepend(master).ToArray());
            _sections[id] = [.. nodes.Where(x => x.Key.Item1 < last).GroupBy(x => x.Key.Item1).Select(g => (along[g.Key], g.Select(x => x.Value).ToList()))];
            var node = model.Nodes.First(n => n.Id == c.Node);
            _ends[id] = (master, new Vector3(node.X, node.Y, node.Z));
            var member = model.Members.First(x => x.Id == id);
            var end = member.Start.Id == c.Node ? member.ConnectionAtStart : member.End.Id == c.Node ? member.ConnectionAtEnd : null;
            if (end is not null && (end.My == 0 || end.Mz == 0))
            {
                var r = member.LocalAxes();
                _pins[id] = (f.Origin, [.. new[] { (end.My == 0, new Vector3(r[1, 0], r[1, 1], r[1, 2])), (end.Mz == 0, new Vector3(r[2, 0], r[2, 1], r[2, 2])) }.Where(x => x.Item1).Select(x => x.Item2)]);
            }
        }

        private void Plate(PlateOperation p, IReadOnlyList<(int Op, int Index, Vector3 Point, Vector3 Axis, IReadOnlyList<int> Parts, BoltGroup Layout)> bolts)
        {
            var us = p.Outline.Select(q => q.U).Distinct().ToList();
            var vs = p.Outline.Select(q => q.V).Distinct().ToList();
            var f = ConnectionGeometry.Frame(model, c.Node, p.At);
            var mine = bolts.Where(b => b.Parts.Contains(p.Id)).Select(b => Local(f, b.Point)).ToList();
            var holes = c.Operations.OfType<HoleOperation>().Where(h => h.Part == p.Id).ToList();
            if (p.Outline.Count != 4 || us.Count != 2 || vs.Count != 2 || holes.Count > 0)
            {
                Polygon(p, f, mine, holes);
                return;
            }

            var (wu, wv) = Seams(p, f);
            var u = Lines(us.Min(), us.Max(), mine.Select(q => q.U).Concat(wu));
            var v = Lines(vs.Min(), vs.Max(), mine.Select(q => q.V).Concat(wv));
            var grid = new Node[u.Count, v.Count];
            for (var i = 0; i < u.Count; i++)
            {
                for (var j = 0; j < v.Count; j++)
                {
                    grid[i, j] = Add(p.Id, f.Origin + f.U * u[i] + f.V * v[j] + f.N * (p.Thickness / 2));
                }
            }

            for (var i = 0; i + 1 < u.Count; i++)
            {
                for (var j = 0; j + 1 < v.Count; j++)
                {
                    Quad(p.Id, p.Thickness, grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]);
                }
            }
        }

        /// <summary>
        /// Linhas da malha da chapa onde encosta, de topo, outra chapa soldada nela (a alma da mísula no eixo da mesa): sem
        /// fila de nós ali, a alma se liga a nós fora do eixo e as soldas saem 18 a 29% diferentes (achado da ponte OpenSees).
        /// </summary>
        private (List<double> U, List<double> V) Seams(PlateOperation p, (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f)
        {
            _solids ??= ConnectionGeometry.Plates(model, c).ToDictionary(x => x.Part);
            var (us, vs) = (new List<double>(), new List<double>());
            var others = c.Operations.OfType<WeldOperation>().Where(w => !w.TargetIsMember && (w.Part == p.Id || w.Target == p.Id))
                .Select(w => w.Part == p.Id ? w.Target : w.Part).Distinct();
            foreach (var q in others)
            {
                if (!_solids.TryGetValue(q, out var solid) || c.Operations.OfType<PlateOperation>().FirstOrDefault(o => o.Id == q) is not { } plate)
                {
                    continue;
                }

                var local = solid.Faces.SelectMany(x => x).Select(x => Local(f, x)).ToList();
                if (local.Max(x => x.U) - local.Min(x => x.U) <= plate.Thickness * 1.01)
                {
                    us.Add((local.Max(x => x.U) + local.Min(x => x.U)) / 2);
                }

                if (local.Max(x => x.V) - local.Min(x => x.V) <= plate.Thickness * 1.01)
                {
                    vs.Add((local.Max(x => x.V) + local.Min(x => x.V)) / 2);
                }
            }

            return (us, vs);
        }

        private Dictionary<int, PartSolid>? _solids;

        /// <summary>
        /// Chapa recortada, cartela ou chapa com furos: malha de triângulos do contorno (<see cref="PanelMesher.Polygon"/>),
        /// com os furos (octógonos inscritos no círculo) como aberturas e nós nos parafusos.
        /// </summary>
        private void Polygon(PlateOperation p, (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, IReadOnlyList<(double U, double V, double N)> mine,
            IReadOnlyList<HoleOperation> holes)
        {
            Vector3 At(double u, double v) => f.Origin + f.U * u + f.V * v + f.N * (p.Thickness / 2);
            var openings = holes
                .Select(h => (IReadOnlyList<Vector3>)Enumerable.Range(0, 8)
                    .Select(k => At(h.U + h.Diameter / 2 * Math.Cos(k * Math.PI / 4), h.V + h.Diameter / 2 * Math.Sin(k * Math.PI / 4))).ToList())
                .ToList();
            var through = mine
                .Where(b => !holes.Any(h => Math.Pow(b.U - h.U, 2) + Math.Pow(b.V - h.V, 2) < Math.Pow(h.Diameter / 2, 2)))
                .Select(b => At(b.U, b.V))
                .ToList();
            var mesh = PanelMesher.Polygon(_mesh, p.Outline.Select(q => At(q.U, q.V)).ToList(), size, new PanelProperties(p.Thickness, _steel), openings, through);
            _node = _mesh.Nodes.Max(n => n.Id);
            _shell = _mesh.Shells.Max(x => x.Id);
            (_partNodes.TryGetValue(p.Id, out var nodes) ? nodes : _partNodes[p.Id] = new List<Node>()).AddRange(mesh.Nodes);
            foreach (var shell in mesh.Shells)
            {
                ShellPart[shell.Id] = p.Id;
                (_partShells.TryGetValue(p.Id, out var l) ? l : _partShells[p.Id] = new List<ShellElement>()).Add(shell);
            }
        }

        /// <summary>Elo rígido de cada nó da chapa que encosta na outra peça (até meia espessura de cada uma) ao nó mais próximo dela.</summary>
        private void Weld(int op, int part, int target)
        {
            if (target == 0 || !_partShells.ContainsKey(target) || !_partShells.ContainsKey(part))
            {
                return;
            }

            // Nos dois sentidos: nós da chapa sobre a outra peça e nós da outra peça sobre a chapa (a ponta da viga na chapa
            // de extremidade). Num só sentido a solda some quando nenhuma linha da malha cai sobre a alma.
            var done = new HashSet<(int, int)>();
            Tie(part, target);
            Tie(target, part);

            // O pilar contínuo é uma peça só para a solda: as duas barras (senão a chapa só solda na metade de baixo).
            List<Node> Nodes(int part) => part == -c.SupportingMember ? _fixed.Where(x => x != 0).SelectMany(x => _partNodes.GetValueOrDefault(-x) ?? new List<Node>()).ToList() : _partNodes[part];
            List<ShellElement> Shells(int part) => part == -c.SupportingMember ? _fixed.Where(x => x != 0).SelectMany(x => _partShells.GetValueOrDefault(-x) ?? new List<ShellElement>()).ToList() : _partShells[part];

            void Tie(int from, int to)
            {
                var (shells, nodes) = (Shells(to), Nodes(to));
                // Normal da casca de cada nó: na peça inclinada até 30° fora da perpendicular (viga inclinada na chapa), a
                // fileira de nós mais perto da chapa pode ficar até uma malha·sen θ além da meia espessura (achado da ponte
                // OpenSees, 22/12: a mesa de cima da cumeeira a 10% ficava sem solda na malha de 25 mm).
                var normals = new Dictionary<int, Vector3>();
                foreach (var e in Shells(from))
                {
                    var z = NormalOf(e);
                    foreach (var q in e.Nodes)
                    {
                        normals.TryAdd(q.Id, z);
                    }
                }

                double Slant(Node n, ShellElement s) => normals.TryGetValue(n.Id, out var z) && Math.Abs(Vector3.Dot(z, NormalOf(s))) is var c && c < 0.5 ? size * c : 0;
                foreach (var n in Nodes(from))
                {
                    var p = new Vector3(n.X, n.Y, n.Z);
                    if (!shells.Any(s => Touches(s, p, (_partShells[from][0].Thickness + s.Thickness) / 2 + 0.1 * size + Slant(n, s))))
                    {
                        continue;
                    }

                    var other = nodes.MinBy(x => (new Vector3(x.X, x.Y, x.Z) - p).Length)!;
                    if (done.Add((Math.Min(n.Id, other.Id), Math.Max(n.Id, other.Id))))
                    {
                        Link(n, other, 1e-2);
                        WeldLinks.Add(new FemWeldLink(op, _member, (p + new Vector3(other.X, other.Y, other.Z)) * 0.5));
                    }
                }
            }
        }

        private void Bolt(int op, int index, Vector3 point, Vector3 axis, IReadOnlyList<int> parts, BoltGroup layout)
        {
            var diameter = layout.Diameter;
            var masters = new List<(double S, Node Node, int Part, double T)>();
            foreach (var part in parts)
            {
                if (part == 0)
                {
                    // Chumbador: o nó da ponta no concreto fica preso, a L_b = 8·d abaixo (comprimento que alonga, EN 1993-1-8,
                    // tabela 6.11, componente 16; sem graute, arruela e porca).
                    var tip = Add(int.MinValue, point - axis * (8 * diameter));
                    _mesh.AddSupport(new Support(tip, new[] { true, true, true, true, true, true }));
                    masters.Add((-8 * diameter, tip, 0, 0));
                    continue;
                }

                // O pilar contínuo é uma peça só para o parafuso: as duas barras.
                var pool = part == -c.SupportingMember ? _fixed.Where(x => x != 0).SelectMany(x => _partNodes.GetValueOrDefault(-x) ?? new List<Node>()).ToList() : _partNodes[part];
                var shells = _partShells[part].Concat(_fixed.Where(x => part == -c.SupportingMember && x != 0).SelectMany(x => _partShells.GetValueOrDefault(-x) ?? new List<ShellElement>())).ToList();
                // Só nós das cascas da própria peça: os do enrijecedor fora da alma também nascem na barra.
                var own = shells.SelectMany(x => x.Nodes).ToHashSet();
                pool = pool.Where(own.Contains).ToList();
                // O furo e os nós vizinhos (a cruz da malha em volta): um nó só deixaria a chapa articulada no parafuso.
                var radius = Math.Max(1.5 * diameter, 1.05 * size);
                // Só a face da peça mais perto do plano do grupo (a outra mesa do pilar fica de fora) e nós ainda livres.
                // Cada nó vai só para o parafuso mais perto da mesma peça, e o nó a meio caminho de dois fica livre: sem isso o
                // primeiro parafuso leva o anel inteiro, os seguintes as sobras, e o cortante se divide pela ordem da lista.
                var others = _bolts.Where(o => o.Point != point && o.Parts.Contains(part)).ToList();
                var near = pool.Where(n => Distance(n, point, axis) <= radius && !_tied.Contains(n)
                    && !others.Any(o => Distance(n, o.Point, o.Axis) <= Distance(n, point, axis) + 1e-9)).ToList();
                if (near.Count == 0)
                {
                    near.Add(pool.Where(n => !_tied.Contains(n)).MinBy(n => Distance(n, point, axis))!);
                }

                var face = near.Select(Axial).MinBy(Math.Abs);
                var ring = near.Where(n => Math.Abs(Axial(n) - face) < 1e-4).ToList();
                _tied.UnionWith(ring);
                double Axial(Node n) => Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - point, axis);

                var s = ring.Average(n => Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - point, axis));
                // O ponto do contato bem em frente ao furo cai no mesmo lugar do nó mestre: o mesmo nó serve aos dois.
                var master = _aux.GetValueOrDefault(Key(point + axis * s)) ?? Add(int.MinValue, point + axis * s);
                _mesh.AddRigidBody($"parafuso {op} em {part}", ring.Prepend(master).ToArray());
                masters.Add((s, master, part, shells.First(x => x.Nodes.Any(ring.Contains)).Thickness));
            }

            masters.Sort((a, b) => a.S.CompareTo(b.S));
            var grip = masters.Sum(m => m.T) + diameter;
            for (var i = 0; i + 1 < masters.Count; i++)
            {
                if (masters[i].Part == 0 || masters[i + 1].Part == 0)
                {
                    Link(masters[i].Node, masters[i + 1].Node, Math.PI * diameter * diameter / 4, truss: _lug);
                }
                else
                {
                    // Molas do parafuso como no relatório de cálculo do CYPE Connect (EN 1993-1-8, tabela 6.11; Rugarli,
                    // Steel Connection Analysis, 2018, 7.5): tração E·A_s/L_b (A_s = 0,75·A_b, L_b = pega + d, cabeça,
                    // porca e arruelas aproximadas), repartida entre os planos em série; cortante 8·d²·f_ub/d_M16 em
                    // série com a pressão de contato 22,5·t·d·f_u/d_M16 em cada peça.
                    const double m16 = 0.016;
                    var fub = ConnectionMaterials.Bolt(layout.Grade).Fub;
                    var tension = SteelE * 0.75 * Math.PI * diameter * diameter / 4 / grip * (masters.Count - 1);
                    double Bearing(int part, double t) => 22.5 * t * diameter * Fu(part) / m16;
                    var shear = 1 / (m16 / (8 * diameter * diameter * fub) + 1 / Bearing(masters[i].Part, masters[i].T) + 1 / Bearing(masters[i + 1].Part, masters[i + 1].T));
                    Spring(masters[i].Node, masters[i + 1].Node, tension, shear);
                }

                BoltLinks.Add(new FemBoltLink(op, index, _member, masters[i].Part, masters[i].T, masters[i + 1].Part, masters[i + 1].T));
            }
        }

        /// <summary>Barra curta com rigidez axial e transversal dadas (kN/m): A = k_a·L/E, I = k_v·L³/(12·E).</summary>
        private void Spring(Node a, Node b, double axial, double transverse)
        {
            var length = Math.Max((new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z)).Length, 1e-4);
            var inertia = transverse * Math.Pow(length, 3) / (12 * SteelE);
            _mesh.AddMember(new Member(++_member, a, b, new Section("parafuso", axial * length / SteelE, inertia, inertia, 2 * inertia), _steel));
        }

        /// <summary>f_u da peça (kN/m²).</summary>
        private double Fu(int part) => part > 0
            ? ConnectionMaterials.Steel(PartSteel(c, part)).Fu
            : (Catalogs.Materials.SteelGrades.Of(model.Members.First(x => x.Id == -part).Material) ?? Catalogs.Materials.SteelGrades.MR250).Fu;

        private void Link(Node a, Node b, double area, bool truss = false)
        {
            var r = Math.Sqrt(area / Math.PI);
            // Elo curto: o I do círculo daria 12·E·I/L³ ~ 10¹⁰ e estragaria o pivô das análises; A·L²/12 deixa a rigidez
            // à flexão igual à axial (E·A/L), ainda rígida diante das cascas.
            var length = (new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z)).Length;
            var inertia = Math.Min(Math.PI * Math.Pow(r, 4) / 4, area * length * length / 12);
            _mesh.AddMember(new Member(++_member, a, b, new Section("elo", area, inertia, inertia, 2 * inertia), _steel, truss ? MemberBehavior.Truss : MemberBehavior.Frame));
        }

        /// <summary>
        /// Contato sem atrito entre faces paralelas encostadas (chapa no pilar, tala na mesa): cada nó da chapa que cai
        /// sobre a outra peça, a até meia espessura de cada uma, ganha uma barra articulada até o nó mais próximo dela; o
        /// <see cref="Analyze"/> retira as que tracionam.
        /// </summary>
        private void Contact()
        {
            var plates = c.Operations.OfType<PlateOperation>().Select(p => p.Id).ToList();
            foreach (var p in plates)
            {
                var t = _partShells[p][0].Thickness;
                var normal = _partShells[p][0].LocalAxes().Z;
                foreach (var q in _partShells.Keys.Where(q => (q < 0 || q > p) && Touching(p, q)))
                {
                    var facing = _partShells[q].Where(s => Math.Abs(Vector3.Dot(NormalOf(s), normal)) > 0.99).ToList();
                    if (facing.Count == 0)
                    {
                        continue;
                    }

                    foreach (var n in _partNodes[p])
                    {
                        var at = new Vector3(n.X, n.Y, n.Z);
                        if (!facing.Any(s => Touches(s, at, (t + s.Thickness) / 2 + 1e-4, 1e-3)))
                        {
                            continue;
                        }

                        var other = _partNodes[q].MinBy(x => (new Vector3(x.X, x.Y, x.Z) - at).Length)!;
                        // A barra de contato vai na normal, até o ponto da outra peça bem em frente, preso ao nó mais
                        // próximo dela por um elo rígido no plano: inclinada entre malhas que não casam, ela levaria força no
                        // plano das chapas, um cortante falso que tira carga dos parafusos.
                        var d = new Vector3(other.X, other.Y, other.Z) - at;
                        var facingPoint = at + normal * Vector3.Dot(d, normal);
                        var target = other;
                        // Quase em frente (desvio até 10% da folga) vai direto; elo curto e grosso estragaria o sistema.
                        if ((d - normal * Vector3.Dot(d, normal)).Length > 0.1 * Math.Abs(Vector3.Dot(d, normal)))
                        {
                            var existing = _mesh.Nodes.FirstOrDefault(x => (new Vector3(x.X, x.Y, x.Z) - facingPoint).Length < 1e-6);
                            if (existing is not null)
                            {
                                target = existing;
                            }
                            else
                            {
                                target = Add(int.MinValue, facingPoint);
                                Link(other, target, size * t);
                                _aux[Key(facingPoint)] = target;
                            }
                        }

                        // Perfil trocado depois da ligação gerada: a chapa fica dentro da peça nova, e não encostada nela.
                        if ((new Vector3(target.X, target.Y, target.Z) - at).Length < 1e-6)
                        {
                            throw new ArgumentException($"a chapa {p} fica dentro {(q < 0 ? $"da barra {-q}" : $"da chapa {q}")}: gere a ligação de novo com os perfis atuais.");
                        }

                        Link(n, target, size * t, truss: true);
                        Contacts.Add(_member);
                    }
                }
            }
        }

        /// <summary>O par encosta, salvo quando uma operação de contato diz que não se toca ou que é soldado.</summary>
        private bool Touching(int a, int b) => c.Operations.OfType<ContactOperation>()
            .FirstOrDefault(x => (x.PartA == a && x.PartB == b) || (x.PartA == b && x.PartB == a))?.Kind is not (ContactKind.NoContact or ContactKind.Welded);

        /// <summary>
        /// Apoio da placa de base no concreto, só compressão: cada nó da placa mais baixa (normal ao longo do pilar) ganha
        /// uma barra articulada até um nó preso abaixo; o <see cref="Analyze"/> retira as que tracionam. Rigidez total
        /// E_c·√A/1,275 (placa rígida sobre o meio elástico, EN 1993-1-8, tabela 6.11, componente 13), repartida pela
        /// área de influência de cada nó.
        /// </summary>
        private void Bearing()
        {
            var column = model.Members.First(m => m.Id == c.SupportedMember);
            var node = model.Nodes.First(n => n.Id == c.Node);
            var far = column.Start.Id == c.Node ? column.End : column.Start;
            var origin = new Vector3(node.X, node.Y, node.Z);
            var axis = (new Vector3(far.X, far.Y, far.Z) - origin).Normalized();
            var plates = c.Operations.OfType<PlateOperation>()
                .Where(p => _partShells.ContainsKey(p.Id) && Math.Abs(Vector3.Dot(_partShells[p.Id][0].LocalAxes().Z, axis)) > 0.99)
                .ToList();
            if (plates.Count == 0)
            {
                return;
            }

            // shortcut: toda a área da placa mais baixa na rigidez; a área efetiva do T-stub comprimido (c = t·√(f_y/3f_jd)) quando a 8.6d pedir.
            var plate = plates.MinBy(p => Vector3.Dot(_partShells[p.Id][0].LocalAxes().Center - origin, axis))!;
            var shells = _partShells[plate.Id];
            var share = new Dictionary<Node, double>();
            foreach (var s in shells)
            {
                foreach (var n in s.Nodes)
                {
                    share[n] = share.GetValueOrDefault(n) + s.Area / s.Nodes.Count;
                }
            }

            var total = share.Values.Sum();
            // Com o bloco de concreto da ligação, E_cs pelo f_ck (NBR 6118:2023, 8.2.8, α_E = 1 de granito e gnaisse).
            var ec = c.Operations.OfType<ConcreteBlockOperation>().FirstOrDefault() is { } block ? SecantModulus(block.Fck) : concrete;
            var stiffness = ec * Math.Sqrt(total) / 1.275;
            // Barra longa e de área pequena (mesma rigidez E·A/L): a rigidez geométrica −N/L, que soltaria a placa de lado na
            // flambagem, fica desprezível.
            const double length = 1;
            foreach (var (n, a) in share.OrderBy(x => x.Key.Id))
            {
                var ground = Add(int.MinValue, P(n) - axis * (plate.Thickness / 2 + length));
                _mesh.AddSupport(new Support(ground, new[] { true, true, true, true, true, true }));
                Link(n, ground, stiffness * a / total * length / SteelE, truss: true);
                Contacts.Add(_member);
                ConcreteAreas[_member] = a;
            }

            // Dente de cisalhamento: o concreto do bloco segura de lado a parte abaixo da argamassa (6.7.2.4), com a mesma
            // rigidez do meio elástico, na face e na borda; os chumbadores ficam só com a tração. Sem isto a cortante que o
            // dente leva na conta fechada caía toda nos chumbadores.
            var under = Vector3.Dot(_partShells[plate.Id][0].LocalAxes().Center - origin, axis) - plate.Thickness / 2;
            foreach (var lug in c.Operations.OfType<PlateOperation>().Where(p => _partShells.ContainsKey(p.Id)
                && Math.Abs(Vector3.Dot(_partShells[p.Id][0].LocalAxes().Z, axis)) < 0.01 && _partNodes[p.Id].All(n => Vector3.Dot(P(n) - origin, axis) <= under + 1e-6)))
            {
                _lug = true;
                var held = _partNodes[lug.Id].Where(n => Vector3.Dot(P(n) - origin, axis) < under - ColumnBaseDesign.Grout + 1e-6).ToList();
                var face = _partShells[lug.Id][0].LocalAxes().Z;
                var edge = Vector3.Cross(face, axis).Normalized();
                var depth = held.Max(n => -Vector3.Dot(P(n) - origin, axis)) + under - ColumnBaseDesign.Grout;
                var width = held.Max(n => Vector3.Dot(P(n), edge)) - held.Min(n => Vector3.Dot(P(n), edge));
                foreach (var (direction, area) in new[] { (face, depth * width), (edge, depth * lug.Thickness) })
                {
                    foreach (var n in held)
                    {
                        var ground = Add(int.MinValue, P(n) + direction * length);
                        _mesh.AddSupport(new Support(ground, new[] { true, true, true, true, true, true }));
                        Link(n, ground, ec * Math.Sqrt(area) / 1.275 / held.Count * length / SteelE, truss: true);
                    }
                }
            }

            static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        }

        private Node Add(int part, Vector3 p)
        {
            var n = _mesh.AddNode(++_node, p.X, p.Y, p.Z);
            if (part != int.MinValue)
            {
                (_partNodes.TryGetValue(part, out var l) ? l : _partNodes[part] = new List<Node>()).Add(n);
            }

            return n;
        }

        private void Quad(int part, double t, Node a, Node b, Node c2, Node d)
        {
            var s = _mesh.AddShell(new ShellElement(++_shell, a, b, c2, d, t, _steel));
            ShellPart[s.Id] = part;
            (_partShells.TryGetValue(part, out var l) ? l : _partShells[part] = new List<ShellElement>()).Add(s);
        }

        /// <summary>Divisões de <paramref name="a"/> a <paramref name="b"/> passando pelos valores dados, com vão máximo igual ao tamanho.</summary>
        private List<double> Lines(double a, double b, IEnumerable<double> through)
        {
            var keys = through.Where(x => x > a + 1e-6 && x < b - 1e-6).Append(a).Append(b).Order().ToList();
            var lines = new List<double> { keys[0] };
            for (var i = 1; i < keys.Count; i++)
            {
                var gap = keys[i] - lines[^1];
                if (gap < 1e-6)
                {
                    continue;
                }

                var n = (int)Math.Ceiling(gap / size - 1e-9);
                var start = lines[^1];
                for (var k = 1; k <= n; k++)
                {
                    lines.Add(start + gap * k / n);
                }
            }

            return lines;
        }

        private static (double U, double V, double N) Local((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, Vector3 p)
        {
            var r = p - f.Origin;
            return (Vector3.Dot(r, f.U), Vector3.Dot(r, f.V), Vector3.Dot(r, f.N));
        }

        private static double Distance(Node n, Vector3 point, Vector3 axis)
        {
            var r = new Vector3(n.X, n.Y, n.Z) - point;
            return (r - axis * Vector3.Dot(r, axis)).Length;
        }

        /// <summary>O ponto está a até <paramref name="gap"/> do plano da casca e cai dentro dela, com a mesma folga nas bordas.</summary>
        private static bool Touches(ShellElement s, Vector3 p, double gap) => Touches(s, p, gap, gap);

        private static bool Touches(ShellElement s, Vector3 p, double gap, double edge)
        {
            var f = Frames.GetValue(s, Frame.Of);
            var r = p - f.Center;
            if (Math.Abs(Vector3.Dot(r, f.Z)) > gap || r.Length > f.Radius + Math.Sqrt(2 * edge * edge + gap * gap))
            {
                return false;
            }

            var (u, v) = (Vector3.Dot(r, f.X), Vector3.Dot(r, f.Y));
            return u >= f.U0 - edge && u <= f.U1 + edge && v >= f.V0 - edge && v <= f.V1 + edge;
        }

        /// <summary>Eixos e retângulo de cada casca, calculados uma vez: a solda testa cada nó contra todas as cascas da peça.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShellElement, Frame> Frames = new();

        private static Vector3 NormalOf(ShellElement s) => Frames.GetValue(s, Frame.Of).Z;

        private sealed record Frame(Vector3 X, Vector3 Y, Vector3 Z, Vector3 Center, double U0, double U1, double V0, double V1, double Radius)
        {
            public static Frame Of(ShellElement s)
            {
                var (x, y, z, center) = s.LocalAxes();
                var pts = s.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z) - center).ToList();
                var (u0, u1, v0, v1) = (pts.Min(q => Vector3.Dot(q, x)), pts.Max(q => Vector3.Dot(q, x)), pts.Min(q => Vector3.Dot(q, y)), pts.Max(q => Vector3.Dot(q, y)));
                // Raio do canto mais longe do retângulo: fora dele (mais a folga) o ponto não encosta.
                return new Frame(x, y, z, center, u0, u1, v0, v1, Math.Sqrt(Math.Pow(Math.Max(-u0, u1), 2) + Math.Pow(Math.Max(-v0, v1), 2)));
            }
        }
    }
}
