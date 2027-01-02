using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.Editor.Catalog;

/// <summary>Grupo de barras que recebe um perfil só (pilares, vigas, terças ou um grupo do usuário).</summary>
public sealed record OptimizeGroup(string Name, IReadOnlyList<int> Members);

/// <summary>
/// Resultado de um grupo: perfil antes e depois, massa do grupo antes e depois (kg) e o maior aproveitamento com os
/// esforços finais. <see cref="Ok"/> falso quando nenhum perfil da família atende (fica o atual).
/// </summary>
public sealed record GroupChoice(string Name, IReadOnlyList<int> Members, string Before, string After, double MassBefore, double MassAfter,
    double Utilization, bool Ok)
{
    /// <summary>Seção proposta (o perfil escolhido, no mesmo eixo da barra).</summary>
    public required Section Section { get; init; }

    /// <summary>
    /// Com <see cref="Ok"/> falso, por que nenhum perfil atendeu: o que reprova no mais pesado da família, com os esforços
    /// da última análise, e em qual barra; ou que o cálculo não fechou.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>Com <see cref="Ok"/> falso, as terças que nenhum perfil da família atende sozinhas (a do beiral com vento forte).</summary>
    internal IReadOnlyList<int> Unmet { get; init; } = [];
}

/// <summary>Proposta da troca pelo mais leve: um passo de desfazer em <see cref="Edit"/>.</summary>
public sealed record OptimizeResult(IReadOnlyList<GroupChoice> Groups, int Analyses, bool Converged, EditCommand Edit, IReadOnlyList<string> Skipped)
{
    /// <summary>
    /// Maior deslocamento horizontal do topo dos pilares em relação à base, sobre o limite H/n pedido, nas combinações
    /// de serviço da última análise (atende até 1); nulo sem limite ou sem deslocamentos.
    /// </summary>
    public double? Drift { get; init; }

    /// <summary>Por que o cálculo parou no meio da troca (memória insuficiente, por exemplo); nulo se todos fecharam.</summary>
    public string? Blocked { get; init; }

    /// <summary>A última análise da troca foi a P-Delta (com secondOrder e as combinações todas convergindo).</summary>
    public bool SecondOrder { get; init; }

    /// <summary>
    /// Ligações do modelo que atendiam antes da troca e não atendem com os perfis propostos (ids). A troca olha só as
    /// barras: num nó soldado de tubos quem governa costuma ser a parede do banzo, então o aviso pede conferir os nós.
    /// </summary>
    public IReadOnlyList<int> ConnectionsLost { get; init; } = [];

    /// <summary>
    /// Grupos de tubo que a troca não deixou afinar tanto quanto as barras permitiam, para os nós soldados atenderem
    /// (<see cref="TubeJoints.Check"/>).
    /// </summary>
    public IReadOnlyList<string> JointGroups { get; init; } = [];

    public double MassBefore => Groups.Sum(g => g.MassBefore);

    public double MassAfter => Groups.Sum(g => g.MassAfter);
}

/// <summary>
/// Troca pelo mais leve no modelo inteiro: cada grupo recebe o perfil mais leve da família do catálogo que atende a todas
/// as barras do grupo; a estrutura é calculada de novo com os perfis novos (a rigidez muda os esforços) até que nenhum
/// grupo mude. Nada entra no documento: a proposta volta com o peso antes e depois e um passo só de desfazer.
/// </summary>
public static class GroupOptimizer
{
    /// <summary>
    /// Grupos pelo tipo da barra (pilar, viga, terça...) e pela família do perfil: barras do mesmo tipo em famílias
    /// diferentes (W e U, por exemplo) ficam em grupos separados. Barras giradas em torno do eixo (pilarete de oitão,
    /// longarina) ficam separadas das em pé, e barras ligadas a critérios de projeto diferentes (mezanino e pórtico, por
    /// exemplo) também. Barras sem perfil de catálogo ficam de fora.
    /// </summary>
    public static IReadOnlyList<OptimizeGroup> ByRole(ModelDocument document) => document.Members.Values
        .Select(m => (m, Family: ProfileFamilies.Of(m.Section)))
        .Where(x => x.Family is not null)
        .GroupBy(x => (Role: x.m.Design?.Role ?? MemberRole.Generic, x.Family!.Value.Current.Family, x.Family.Value.Axis,
            // Sem tipo, cada seção atual é um grupo: pilar e viga do mesmo W não viram um perfil só.
            // Tubo: também cada seção atual (banzo, transversina e montante da treliça têm papéis diferentes no nó soldado).
            Section: (x.m.Design?.Role ?? MemberRole.Generic) == MemberRole.Generic || Tube(x.Family.Value.Current) ? x.m.Section.Name : null, x.m.Section.Profile?.Arrangement,
            // Girado = deitado (longarina, pilarete); a terça inclinada pela água não conta.
            Rolled: Math.Abs(Math.Sin(x.m.RollAngle)) > 0.5, Criterion: x.m.Criterion?.Name))
        .Select(g => new OptimizeGroup((g.Key.Section is { } name && g.Key.Role != MemberRole.Generic ? $"{g.Key.Role} · {name}" : g.Key.Section ?? $"{g.Key.Role} · {g.Key.Family}") + (g.Key.Rolled ? " · girado" : "")
            + (g.Key.Criterion is { } c ? $" · {c}" : ""), g.Select(x => x.m.Id).ToList()))
        .ToList();

    private static bool Tube(CatalogProfile p) => p.Shape is ProfileShape.CircularTube or ProfileShape.RectangularTube;

    /// <summary>Largura externa do tubo (d do circular, b do retangular), em mm; nulo se não for tubo.</summary>
    private static double? Outer(CatalogProfile p) => p.Shape switch
    {
        ProfileShape.CircularTube => p.Dimensions.GetValueOrDefault("d"),
        ProfileShape.RectangularTube => p.Dimensions.GetValueOrDefault("b"),
        _ => null,
    };

    /// <summary>As medidas de fora do tubo (diâmetro, ou largura e altura), em mm.</summary>
    private static (double, double) Faces(CatalogProfile p) =>
        (Outer(p) ?? 0, p.Dimensions.TryGetValue("h", out var h) ? h : p.Dimensions.GetValueOrDefault("d"));

    /// <summary>
    /// Perfil de tubo dentro do domínio do nó soldado (EN 1993-1-8, tabelas 7.1 e 7.8): banzo d₀/t₀ ≤ 50 no circular e
    /// b₀/t₀ ≤ 35 no retangular, e a mesma esbeltez na diagonal. Só vale para o grupo que é banzo ou diagonal de treliça de tubo;
    /// a troca não escolhe parede fina que tiraria o nó soldado do domínio (o gerador passaria a fazer cartela).
    /// </summary>
    private static bool InJointDomain(CatalogProfile p, bool truss) =>
        !truss || p.Shape switch
        {
            ProfileShape.CircularTube => p.Dimensions.GetValueOrDefault("d") <= 50 * p.Dimensions.GetValueOrDefault("t"),
            ProfileShape.RectangularTube => p.Dimensions.GetValueOrDefault("b") <= 35 * p.Dimensions.GetValueOrDefault("t"),
            _ => true,
        };

    /// <summary>O grupo é banzo (Beam) ou diagonal (Brace) com tubo do outro papel em algum nó: nó soldado de treliça.</summary>
    private static bool InTubeTruss(ModelDocument d, IReadOnlyCollection<int> group)
    {
        static bool IsTube(Member m) => ProfileFamilies.Of(m.Section)?.Current is { } p && Tube(p);
        return group.Select(id => d.Members[id]).Where(m => m.Design?.Role is MemberRole.Beam or MemberRole.Brace && IsTube(m)).Any(m =>
            d.Members.Values.Any(o => o.Id != m.Id && (o.Start.Id == m.Start.Id || o.Start.Id == m.End.Id || o.End.Id == m.Start.Id || o.End.Id == m.End.Id)
                && IsTube(o) && o.Design?.Role is MemberRole.Beam or MemberRole.Brace && o.Design.Role != m.Design!.Role));
    }

    /// <summary>
    /// Maior largura que a diagonal de tubo do grupo pode ter: a do banzo de tubo mais estreito nos nós dela (EN 1993-1-8,
    /// tabelas 7.1 e 7.8: d_i ≤ d₀, b_i ≤ b₀). Diagonal mais larga que o banzo não forma nó soldado. Nulo sem banzo de tubo.
    /// </summary>
    private static double? Cap(ModelDocument d, IReadOnlyCollection<int> group) => Chords(d, group) is { Count: > 0 } c ? c.Min(x => x.Outer) : null;

    /// <summary>
    /// Os banzos de tubo onde as diagonais do grupo soldam: nos nós delas, as barras Beam que seguem retas pelo nó (um par
    /// oposto). A transversina, que chega de um lado só, não é banzo da diagonal.
    /// </summary>
    private static List<(int Member, double Outer)> Chords(ModelDocument d, IReadOnlyCollection<int> group)
    {
        static System.Numerics.Vector3 Dir(Member m, int node) => (m.Start.Id == node ? m.End : m.Start) is var o && (m.Start.Id == node ? m.Start : m.End) is var n
            ? System.Numerics.Vector3.Normalize(new System.Numerics.Vector3((float)(o.X - n.X), (float)(o.Y - n.Y), (float)(o.Z - n.Z))) : default;
        var found = new List<(int, double)>();
        foreach (var n in group.Select(id => d.Members[id]).Where(m => m.Design?.Role == MemberRole.Brace).SelectMany(m => new[] { m.Start.Id, m.End.Id }).Distinct())
        {
            var beams = d.Members.Values.Where(c => (c.Start.Id == n || c.End.Id == n) && !group.Contains(c.Id) && c.Design?.Role == MemberRole.Beam).ToList();
            foreach (var c in beams.Where(c => beams.Any(o => o != c && System.Numerics.Vector3.Dot(Dir(c, n), Dir(o, n)) < -0.99)))
                if (ProfileFamilies.Of(c.Section)?.Current is { } p && Outer(p) is { } w)
                    found.Add((c.Id, w));
        }

        return found;
    }

    /// <summary>
    /// Espessura mínima da alma (mm) das terças do grupo para as correntes (barras redondas) que as furam não rasgarem a alma
    /// sob a arruela (<see cref="SagRodDesign.MinimumWeb"/>): a ligação é gerada depois, e sem esse piso a troca escolhia a
    /// terça de 2,00 mm que a corrente rasga (tesoura de 28 m do sorteio). Zero fora das terças.
    /// </summary>
    private static double MinimumWeb(StructuralModel model, IReadOnlyCollection<int> group, IDesignForces forces)
    {
        var need = 0.0;
        foreach (var m in model.Members.Where(m => group.Contains(m.Id) && m.Design?.Role == MemberRole.Purlin))
        {
            var fu = Reacao.Connections.Model.ConnectionMaterials.Steel(m.Material).Fu;
            foreach (var node in new[] { m.Start.Id, m.End.Id })
            {
                var here = model.Members.Where(r => r.Id != m.Id && (r.Start.Id == node || r.End.Id == node)).ToList();
                // No nó da viga I (tesoura) o X de barra redonda da cobertura atravessa a alma dela, não a da terça, como na
                // ligação gerada (BracingTemplates): contá-lo aqui engrossava a terça da galeria de 2,65 para 4,25 mm.
                var beamWeb = here.Any(o => o.Design?.Role is not (MemberRole.Purlin or MemberRole.Brace or MemberRole.Tie or MemberRole.Column)
                    && ConnectionChecks.Dimension(o, "tw") is not null && ConnectionChecks.Dimension(o, "tf") is not null);
                foreach (var r in here)
                    if (!beamWeb && SagRodDesign.Diameter(r) is { } d && BracingDesign.GoverningAxial(forces, r, node).Tension is var t and > 0)
                        need = Math.Max(need, SagRodDesign.MinimumWeb(d, t, fu) * 1000);
            }
        }

        return need;
    }

    private static double Web(CatalogProfile p) =>
        p.Dimensions.TryGetValue("tw", out var tw) ? tw : p.Dimensions.TryGetValue("t", out var t) ? t : double.PositiveInfinity;

    /// <summary>Grupos de barras definidos pelo usuário (formato 29).</summary>
    public static IReadOnlyList<OptimizeGroup> ByUserGroups(ModelDocument document) =>
        document.MemberGroups.Select(g => new OptimizeGroup(g.Name, g.Members.Where(document.Members.ContainsKey).ToList())).ToList();

    /// <summary>Cálculo padrão: o mesmo do botão Calcular; nulo quando o modelo não calcula.</summary>
    public static IDesignForces? Analyze(ModelDocument document, bool secondOrder = false) =>
        AnalysisRunner.Run(document, 0, secondOrder: secondOrder) is { Model: { } model } set
        // A P-Delta que perde a rigidez numa combinação a deixa de fora: sem ela a troca acharia o perfil leve demais.
        && (!secondOrder || set.States.Count(s => s.Kind == ResultKind.Combination) >= model.Combinations.Count)
            ? new ResultDesignForces(set) : null;

    /// <summary>Verificação padrão (NBR 8800 ou NBR 14762, com a área líquida das ligações).</summary>
    public static IMemberDesigner Steel(StructuralModel model) => new SteelMemberDesigner(new ConnectionNetSections(model));

    // A W de onde a troca parte (a mesma terça do módulo longo); a família vai a I_y que nenhuma Ue do catálogo alcança (até uns 360 cm⁴).
    private const string PurlinW = "W 150 x 22,5";

    public static OptimizeResult Run(ModelDocument document, IReadOnlyList<OptimizeGroup> groups,
        Func<ModelDocument, IDesignForces?>? analyze = null, Func<StructuralModel, IMemberDesigner>? designer = null,
        int maxAnalyses = 6, IProgress<string>? progress = null, CancellationToken cancellationToken = default, double? driftRatio = null,
        bool secondOrder = false)
    {
        var result = Solve(document, groups, analyze, designer, maxAnalyses, progress, cancellationToken, driftRatio, secondOrder);
        // Terça Ue que nenhuma do catálogo atende em poucas linhas (o beiral com vento forte leva a parede no eixo fraco): só
        // essas linhas passam a W, e as outras seguem na Ue. Com ligação já gravada nelas, fica a recusa com o motivo.
        using var profileScope = ProfileScope.For(document);
        var bolted = document.Connections.SelectMany(c => new[] { c.SupportedMember, c.SupportingMember }.Concat((c as GenericConnection)?.OtherMembers ?? [])).ToHashSet();
        var lines = result.Groups.Where(g => g.Unmet.Count > 0).Select(g => (Group: g, Lines: Aligned(document, g.Members, g.Unmet)))
            .Where(x => x.Lines.Count < x.Group.Members.Count && !x.Lines.Any(bolted.Contains)).ToList();
        if (result.Blocked is not null || lines.Count == 0 || !ProfileCatalogs.Gerdau.TryFind(PurlinW, out var w))
            return result;
        var start = lines.Aggregate(document, (d, x) => Apply(d, x.Lines, w, BendingAxis.X));
        var split = groups.SelectMany(g => lines.Find(x => x.Group.Name == g.Name && x.Group.Members.SequenceEqual(g.Members)) is { Lines: { } moved }
            ? new[] { new OptimizeGroup(g.Name, g.Members.Except(moved).ToList()), new OptimizeGroup($"{g.Name} · linhas em W", moved) } : [g]).ToList();
        var mixed = Solve(start, split, analyze, designer, maxAnalyses, progress, cancellationToken, driftRatio, secondOrder);
        if (mixed.Blocked is not null || mixed.Groups.Count(g => !g.Ok) >= result.Groups.Count(g => !g.Ok))
            return result;
        // O antes é o do documento, não o da W posta para começar.
        var choices = mixed.Groups.Select(g => lines.Any(x => x.Lines.SequenceEqual(g.Members))
            ? g with { Before = MixedName(document, new OptimizeGroup(g.Name, g.Members)), MassBefore = Mass(document, g.Members) } : g).ToList();
        return mixed with { Groups = choices, Analyses = result.Analyses + mixed.Analyses, Edit = Accept(choices.Where(g => g.Ok && g.Before != g.After).ToList()) };
    }

    /// <summary>As barras do grupo nas mesmas retas de <paramref name="seeds"/>: a terça inteira, de ponta a ponta do galpão.</summary>
    private static IReadOnlyList<int> Aligned(ModelDocument d, IReadOnlyList<int> group, IReadOnlyList<int> seeds)
    {
        static Vector3 At(Node n) => new(n.X, n.Y, n.Z);
        var axes = seeds.Select(id => d.Members[id]).Select(m => (P: At(m.Start), U: (At(m.End) - At(m.Start)).Normalized())).ToList();
        return group.Where(id => axes.Any(a => new[] { d.Members[id].Start, d.Members[id].End }.All(n => Vector3.Cross(At(n) - a.P, a.U).Length < 1e-3))).ToList();
    }

    private static OptimizeResult Solve(ModelDocument document, IReadOnlyList<OptimizeGroup> groups,
        Func<ModelDocument, IDesignForces?>? analyze, Func<StructuralModel, IMemberDesigner>? designer,
        int maxAnalyses, IProgress<string>? progress, CancellationToken cancellationToken, double? driftRatio, bool secondOrder)
    {
        using var profileScope = ProfileScope.For(document);
        // Com secondOrder, cada análise é a P-Delta: o perfil mais leve é escolhido com os efeitos de 2ª ordem (a verificação
        // não os amplifica: ESFORCOS_DA_ANALISE).
        // Perfis iniciais fracos podem perder a rigidez na P-Delta: enquanto nenhuma P-Delta fechou, o passo usa a 1ª ordem
        // para chegar perto, e a troca só termina numa análise de 2ª ordem.
        Func<ModelDocument, IDesignForces?>? firstOrder = analyze is null && secondOrder ? d => Analyze(d) : null;
        analyze ??= d => Analyze(d, secondOrder);
        designer ??= Steel;
        var skipped = new List<string>();
        var work = new List<(OptimizeGroup Group, IReadOnlyList<CatalogProfile> Profiles, BendingAxis Axis, CatalogProfile Before)>();
        foreach (var g in groups.Where(g => g.Members.Count > 0))
        {
            var sections = g.Members.Select(id => document.Members[id].Section).Distinct().ToList();
            // Composta (U de capa, dupla, caixão...) troca o perfil-base e mantém a disposição, o segundo perfil e os dados.
            var composite = sections[0].Profile?.Arrangement is not null;
            if (ProfileFamilies.Of(sections[0]) is not { } family
                || composite && (CompositeReferences.Build(sections[0].Profile) is null || sections.Any(s => s.Profile != sections[0].Profile))
                || sections.Any(s => ProfileFamilies.Of(s) is not { } f || f.Current.Family != family.Current.Family))
            {
                // shortcut: grupos de famílias misturadas e compostas que não reabrem ficam fora.
                skipped.Add(g.Name);
                continue;
            }

            var heaviest = sections.Select(s => ProfileFamilies.Of(s)!.Value.Current).MaxBy(p => p.MassPerMeter)!;
            work.Add((g, family.Profiles.OrderBy(p => p.MassPerMeter).ToList(), composite ? BendingAxis.X : family.Axis, heaviest));
        }

        var current = document;
        var chosen = work.Select(w => w.Before).ToArray();
        var seen = new List<string>();
        // Perfil que reprovou num cálculo completo: anotado em failed; ao detectar vai e volta (a troca alternava entre
        // diagonal e banzo na passarela), os anotados passam a rejected e não voltam mais.
        var rejected = work.Select(_ => new HashSet<string>()).ToArray();
        var failed = work.Select(_ => new HashSet<string>()).ToArray();
        var cycleBroken = false;
        // Largura mínima do banzo de tubo: a da diagonal que precisa ser mais larga do que ele é hoje (d_i ≤ d₀).
        var minOuter = new double[work.Count];
        var analyses = 0;
        var converged = false;
        var utilization = new double[work.Count];
        var ok = new bool[work.Count];
        // Barra que governa em cada grupo: o perfil candidato é testado nela primeiro e só passa às demais se atender.
        var leads = work.Select(w => w.Group.Members[0]).ToArray();
        // Grupos do pórtico (pilares e vigas em pé): a rigidez deles governa o deslocamento do topo.
        // Só pilares e vigas engastadas nas duas pontas seguram o deslocamento lateral: viga rotulada (mezanino, rolamento) fica fora.
        var frame = work.Select(w => w.Group.Members.All(id => document.Members[id] is { RollAngle: 0 } m && (m.Design?.Role == MemberRole.Column
            || m.Design?.Role == MemberRole.Beam && m.ConnectionAtStart.My != 0 && m.ConnectionAtEnd.My != 0))).ToArray();
        var minInertia = new double[work.Count];
        // Grande deslocabilidade (NBR 8800:2024, 4.10.4): a diagonal atende à força e mesmo assim deixa o prédio mole. Quem
        // segura cada direção são as diagonais dela; sem diagonal, o pórtico.
        var minArea = new double[work.Count];
        var bracing = work.Select(w => w.Group.Members.Select(id => document.Members[id]).ToList()).Select(g => new[] { 0, 1 }.Select(axis => g.Any(m =>
            (m.Design?.Role == MemberRole.Brace || m.AxialLimit == AxialLimit.TensionOnly) && Math.Abs(m.End.Z - m.Start.Z) > 0.2 * m.Length
            && Math.Abs(axis == 0 ? m.End.X - m.Start.X : m.End.Y - m.Start.Y) > 0.2 * m.Length)).ToArray()).ToArray();
        // Viga que não passa entre as mesas do pilar, ou mais alta que a viga que a apoia, fica sem ligação: os encontros dizem
        // que perfis cabem juntos (num prédio de 6 pavimentos, 120 ligações ficavam sem modelo pronto).
        var tight = ConnectionGenerator.TightJunctions(ModelBridge.ToModel(document)).Select(j => (Beam: Index(j.Beam), Support: Index(j.Support), j.Face))
            .Where(j => j.Beam >= 0 && j.Support >= 0 && j.Beam != j.Support).Distinct().ToList();
        int Index(int member) => work.FindIndex(w => w.Group.Members.Contains(member));
        static double Size(CatalogProfile p, string name) => p.Dimensions.TryGetValue(name, out var v) ? v : double.NaN;
        // Medida ausente (perfil que não é I) não recusa nada.
        static bool Room(CatalogProfile beam, CatalogProfile support, SupportFace face) =>
            new[] { Size(beam, "d"), Size(beam, "bf"), Size(support, "d"), Size(support, "tf") }.Any(double.IsNaN)
            || ConnectionGenerator.Fits(n => Size(beam, n), n => Size(support, n), face);
        // Quem se ajusta é a viga (uma alma mais estreita custa pouco); o pilar só cresce pela viga que não achou perfil que caiba.
        var stuck = new bool[work.Count];
        // Consolo da viga de rolamento: a mesa precisa caber os parafusos do assento, mesmo sobrando resistência.
        var brackets = ConnectionGenerator.RunwayBrackets(ModelBridge.ToModel(document));
        var minFlange = work.Select(w => w.Group.Members.Any(brackets.Contains) ? RunwaySeatDesign.MinimumFlange() * 1000 : 0).ToArray();
        bool Beside(CatalogProfile p, int i, CatalogProfile[] others) => !(Size(p, "bf") < minFlange[i] - 1e-6) && tight.All(j => j.Beam == i ? Room(p, others[j.Support], j.Face) : j.Support != i || !stuck[j.Beam] || Room(others[j.Beam], p, j.Face));
        // Piso de massa por grupo vindo dos nós soldados de tubo: o banzo não afina além da parede que o nó pede.
        var tubes = work.Any(w => w.Before.Shape is ProfileShape.CircularTube or ProfileShape.RectangularTube);
        Dictionary<(int Node, int Brace), TubeJointResult>? passingJoints = null;
        IDesignForces? lastForces = null;
        double? drift = null;
        var (pDeltaClosed, firstOrderStep, lastClosed) = (false, false, false);
        IDesignForces? firstForces = null;
        // Cálculo recusado por falta de memória volta sem combinação nenhuma: antes isso passava por resultado, nenhum grupo
        // atendia e a tela dizia "perfis estáveis" (galpão com ponte rolante, 6.000 combinações). Solta o cálculo anterior, que
        // ocupa o mesmo tanto, e tenta de novo; se ainda não der, para e diz o motivo.
        string? blocked = null;
        Func<ModelDocument, IDesignForces?> Whole(Func<ModelDocument, IDesignForces?> run) => d =>
        {
            bool Empty(IDesignForces? f) => f is { Combinations.Count: 0 } && d.Combinations.Count > 0;
            var found = run(d);
            if (!Empty(found))
                return found;
            if (!ReferenceEquals(lastForces, firstForces))
                (lastForces as CachedDesignForces)?.Release();
            lastForces = null;
            found = run(d);
            if (!Empty(found))
                return found;
            blocked = (found as ResultDesignForces)?.Set.Messages.FirstOrDefault(m => m.Severity == MessageSeverity.Error)?.Text ?? "O cálculo não devolveu combinações.";
            return null;
        };
        analyze = Whole(analyze);
        firstOrder = firstOrder is null ? null : Whole(firstOrder);
        while (analyses < maxAnalyses)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"{analyses + 1}");
            var raw = analyze(current);
            analyses++;
            firstOrderStep = raw is null && firstOrder is not null && !pDeltaClosed;
            lastClosed = raw is not null;
            pDeltaClosed |= lastClosed;
            if (firstOrderStep)
                raw = firstOrder!(current);
            if (raw is null)
                break;
            var forces = new CachedDesignForces(raw);
            // Só a conferência das ligações usa o primeiro cálculo; sem ligações, guardá-lo dobrava a memória.
            if (document.Connections.Count > 0)
                firstForces ??= forces;
            var model = ModelBridge.ToModel(current);
            drift = driftRatio is { } n ? Drift(model, raw, n, DriftCombinations(model)) : null;
            var stiffer = raw is ResultDesignForces solved ? MaterialImperfection.StiffnessNeeded(solved.Set) : null;
            raw = null; // só o forces segura o cálculo daqui em diante, e ele se solta (Whole)
            for (var i = 0; i < work.Count; i++)
                // shortcut: deslocamento ∝ 1/I com pilares e vigas mudando juntos; a análise seguinte confere.
                minInertia[i] = frame[i] && drift is { } r ? Make(chosen[i], work[i].Axis, document.Members[work[i].Group.Members[0]].Section)!.InertiaY * r : 0;
            for (var i = 0; i < work.Count; i++)
            {
                minArea[i] = 0;
                for (var axis = 0; stiffer is not null && axis < 2; axis++)
                {
                    var own = Make(chosen[i], work[i].Axis, document.Members[work[i].Group.Members[0]].Section)!;
                    if (bracing[i][axis])
                        minArea[i] = Math.Max(minArea[i], own.Area * stiffer[axis]);
                    else if (frame[i] && !bracing.Any(b => b[axis]))
                        minInertia[i] = Math.Max(minInertia[i], own.InertiaY * stiffer[axis]);
                }
            }

            lastForces = forces;
            // Nós soldados de tubo que atendem com os perfis de antes: a troca não pode fazê-los reprovar.
            passingJoints ??= tubes ? TubeJoints.Check(model, forces, remedies: false).Where(j => j.Calculated <= 1).SelectMany(j => j.Braces.Select(b => (Key: (j.Node, b), Joint: j))).DistinctBy(x => x.Key).ToDictionary(x => x.Key, x => x.Joint) : [];
            var next = chosen.ToArray();
            for (var i = 0; i < work.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (group, profiles, axis, _) = work[i];
                var like = document.Members[group.Members[0]].Section;
                var demand = Demand(current, model, group.Members, forces);
                var cap = Cap(current, group.Members);
                var truss = InTubeTruss(current, group.Members);
                var web = MinimumWeb(model, group.Members, forces);
                next[i] = chosen[i];
                ok[i] = false;
                // Do mais leve ao mais pesado, em lotes paralelos; vale o mais leve do primeiro lote com algum que atende.
                var batch = Math.Max(4, 2 * Environment.ProcessorCount);
                // Primeiro os que cabem nos encontros com os outros grupos; sem nenhum, todos.
                var fitting = profiles.Where(p => Beside(p, i, next)).ToList();
                var pool = fitting.Count < profiles.Count ? [.. fitting, .. profiles.Except(fitting)] : profiles;
                for (var k = 0; k < pool.Count && !ok[i]; k += batch)
                {
                    var tried = pool.Skip(k).Take(batch).Where(p => !rejected[i].Contains(p.Designation) && demand.Fits(p, axis, like) && !(Outer(p) > cap + 1e-6)
                            && !(Outer(p) < minOuter[i] - 1e-6) && InJointDomain(p, truss) && Web(p) >= web - 1e-9 && Make(p, axis, like) is { } t && t.InertiaY >= minInertia[i] * (1 - 1e-9) && t.Area >= minArea[i] * (1 - 1e-9))
                        .AsParallel().AsOrdered().WithCancellation(cancellationToken)
                        .Select(p => (p, Results: Screened(current, group.Members, p, axis, forces, designer, leads, i, cancellationToken)))
                        .Select(x => (x.p, x.Results, Ok: x.Results.Count == group.Members.Count && x.Results.All(Passes))).ToList();
                    var found = tried.FirstOrDefault(x => x.Ok);
                    if (!firstOrderStep)
                        failed[i].UnionWith(tried.TakeWhile(x => !x.Ok).Select(x => x.p.Designation));
                    if (found.p is not null)
                        (next[i], ok[i], utilization[i]) = (found.p, true, found.Results.Max(r => r.Utilization));
                }

                stuck[i] |= analyses > 1 && ok[i] && tight.Any(j => j.Beam == i && !Room(next[i], next[j.Support], j.Face));

                // Diagonal sem perfil por causa da largura do banzo: o banzo passa a ter pelo menos a largura da que atende.
                if (!ok[i] && cap is not null && truss)
                {
                    var wide = profiles.Where(p => !rejected[i].Contains(p.Designation) && demand.Fits(p, axis, like) && InJointDomain(p, truss) && Outer(p) > cap)
                        .FirstOrDefault(p => Screened(current, group.Members, p, axis, forces, designer, leads, i, cancellationToken) is var r
                            && r.Count == group.Members.Count && r.All(Passes));
                    if (wide is not null && Outer(wide) is { } need)
                        foreach (var c in Chords(current, group.Members).Select(c => work.FindIndex(w => w.Group.Members.Contains(c.Member))).Where(j => j >= 0).Distinct())
                            minOuter[c] = Math.Max(minOuter[c], need);
                }
            }

            var key = string.Join("|", next.Select(p => p.Designation));
            if (next.SequenceEqual(chosen) && analyses > 1 && !firstOrderStep)
            {
                converged = true;
                break;
            }

            if (!firstOrderStep && seen.Contains(key) && !cycleBroken)
            {
                cycleBroken = true;
                for (var i = 0; i < work.Count; i++)
                    rejected[i].UnionWith(failed[i]);
                seen.Clear();
                chosen = next;
                current = ApplyAll(document, work, chosen);
                continue;
            }

            if (!firstOrderStep && seen.Contains(key))
            {
                // Vai e volta entre dois arranjos: fica o mais pesado de cada grupo, que atendeu com os esforços de um deles.
                for (var i = 0; i < work.Count; i++)
                    chosen[i] = next[i].MassPerMeter >= chosen[i].MassPerMeter ? next[i] : chosen[i];
                current = ApplyAll(document, work, chosen);
                break;
            }

            if (!firstOrderStep)
                seen.Add(key);
            chosen = next;
            current = ApplyAll(document, work, chosen);
        }

        var jointGroups = passingJoints is { Count: > 0 } && lastForces is not null
            ? KeepJoints(document, work, chosen, ok, utilization, passingJoints, lastForces, designer, leads, cancellationToken) : [];
        // Banzo ou pilar de tubo que recebe cartela de travamento: a parede sobe, com o mesmo diâmetro ou as mesmas faces (os nós
        // soldados não mudam de forma), até aguentar a cartela; sem nenhuma, fica a da troca, e a verificação mostra.
        // shortcut: esforços da última análise, como nos nós de tubo; a análise abaixo confirma.
        if (tubes && lastForces is not null)
        {
            var thin = TubeJoints.ThinWalls(ModelBridge.ToModel(ApplyAll(document, work, chosen)), lastForces);
            for (var i = 0; i < work.Count; i++)
            {
                var at = thin.Where(x => work[i].Group.Members.Contains(x.Tube)).Select(x => x.Node).ToHashSet();
                if (!ok[i] || at.Count == 0)
                    continue;
                var (now, face) = (chosen[i], Faces(chosen[i]));
                foreach (var p in work[i].Profiles.Where(p => p.Shape == now.Shape && Faces(p) == face && Web(p) > Web(now)).OrderBy(Web))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var trial = chosen.ToArray();
                    trial[i] = p;
                    if (TubeJoints.ThinWalls(ModelBridge.ToModel(ApplyAll(document, work, trial)), lastForces, at).Any(x => work[i].Group.Members.Contains(x.Tube)))
                        continue;
                    var results = Screened(ApplyAll(document, work, chosen), work[i].Group.Members, p, work[i].Axis, lastForces, designer, leads, i, cancellationToken);
                    if (results.Count != work[i].Group.Members.Count || !results.All(Passes))
                        continue;
                    (chosen[i], utilization[i]) = (p, results.Max(r => r.Utilization));
                    jointGroups.Add(i);
                    break;
                }
            }
        }

        // Viga com a diagonal presa nela junto ao pilar: a ligação dela passa a força das duas, e a viga baixa não tem alma
        // para os parafusos. Sobe até o mais leve em que a ligação atende; sem nenhum, fica a da troca, e a verificação mostra.
        // shortcut: esforços da última análise, como nos nós de tubo; a análise abaixo confirma.
        for (var i = 0; i < work.Count && lastForces is not null; i++)
        {
            if (!ok[i] || document.Members[work[i].Group.Members[0]].Design?.Role != MemberRole.Beam)
                continue;
            var beams = work[i].Group.Members.ToHashSet();
            IReadOnlyList<(int Node, int Beam)> Overloaded(CatalogProfile p, IReadOnlySet<int>? at = null)
            {
                var trial = chosen.ToArray();
                trial[i] = p;
                return ConnectionGenerator.OverloadedByBraces(ModelBridge.ToModel(ApplyAll(document, work, trial)), lastForces!, beams, at);
            }

            if (Overloaded(chosen[i]) is not { Count: > 0 } over)
                continue;
            var at = over.Select(x => x.Node).ToHashSet();
            foreach (var p in work[i].Profiles.Where(p => p.MassPerMeter > chosen[i].MassPerMeter && Beside(p, i, chosen)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Overloaded(p, at).Count > 0)
                    continue;
                var results = Screened(ApplyAll(document, work, chosen), work[i].Group.Members, p, work[i].Axis, lastForces, designer, leads, i, cancellationToken);
                if (results.Count != work[i].Group.Members.Count || !results.All(Passes))
                    continue;
                (chosen[i], utilization[i]) = (p, results.Max(r => r.Utilization));
                jointGroups.Add(i);
                break;
            }
        }

        current = ApplyAll(document, work, chosen);
        // Os grupos que subiram pelos nós mudam a rigidez: a última análise já não vale para os outros (na Warren o banzo ia de
        // 96 % a 109 % na P-Delta refeita). Calcula de novo e sobe o grupo que deixar de atender, até a análise confirmar.
        // Sem convergir (vai e volta, ou o limite de análises), o arranjo final também nunca foi calculado junto: no galpão da
        // galeria com P-Delta o pilar ficava em W 310 x 38,7, escolhido com a viga antiga, e o painel da alma reprovava a 115 %.
        var confirm = jointGroups.Count > 0 || !converged;
        for (var extra = 0; confirm && extra < 3; extra++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A P-Delta que vale no aviso é a do arranjo final: a do laço principal era de um arranjo anterior (no galpão de
            // tesoura da galeria, ela perdia combinações e a tela dizia que o modelo não estava pronto, mas o final fechava todas).
            var second = analyze(current);
            lastClosed = second is not null;
            var again = second ?? firstOrder?.Invoke(current);
            if (again is null)
                break;
            analyses++;
            var forces = new CachedDesignForces(again);
            var raised = false;
            for (var i = 0; i < work.Count; i++)
            {
                if (!ok[i])
                    continue;
                var results = Trial(current, work[i].Group.Members, chosen[i], work[i].Axis, forces, designer, cancellationToken);
                if (results.All(Passes))
                {
                    utilization[i] = results.Max(r => r.Utilization);
                    continue;
                }

                var up = work[i].Profiles.Where(p => p.MassPerMeter > chosen[i].MassPerMeter).OrderBy(p => Beside(p, i, chosen) ? 0 : 1)
                    .Select(p => (p, R: Trial(current, work[i].Group.Members, p, work[i].Axis, forces, designer, cancellationToken)))
                    .FirstOrDefault(t => t.R.All(Passes));
                if (up.p is null)
                {
                    // Fica como estava, também no modelo em que os outros grupos são conferidos; a volta muda a rigidez, então
                    // a análise é refeita (antes o perfil reprovado seguia no modelo conferido, e a troca entregava outro).
                    (chosen[i], ok[i], raised) = (work[i].Before, false, true);
                    continue;
                }

                (chosen[i], utilization[i], raised) = (up.p, up.R.Max(r => r.Utilization), true);
            }

            // O perfil que subiu também puxa momento para os nós soldados: o montante mais rígido da passarela dobrava o da transversina,
            // e a parede do banzo que atendia passava a reprovar. Os nós entram na mesma confirmação.
            if (jointGroups.Count > 0)
            {
                var earlier = chosen.ToArray();
                jointGroups.UnionWith(KeepJoints(document, work, chosen, ok, utilization, passingJoints!, forces, designer, leads, cancellationToken));
                raised |= !earlier.SequenceEqual(chosen);
            }

            current = ApplyAll(document, work, chosen);
            if (!raised)
                break;
        }

        // Grupo sem perfil que atenda fica como está (antes = depois), sem entrar na troca.
        var choices = work.Select((w, i) => ok[i]
            ? new GroupChoice(w.Group.Name, w.Group.Members, MixedName(document, w.Group), chosen[i].Designation,
                Mass(document, w.Group.Members), Mass(current, w.Group.Members), utilization[i], true) { Section = Make(chosen[i], w.Axis, document.Members[w.Group.Members[0]].Section)! }
            : new GroupChoice(w.Group.Name, w.Group.Members, MixedName(document, w.Group), MixedName(document, w.Group),
                Mass(document, w.Group.Members), Mass(document, w.Group.Members), 0, false)
            {
                Section = document.Members[w.Group.Members[0]].Section,
                Reason = blocked ?? Why(current, w.Group.Members, w.Profiles[^1], w.Axis, lastForces, designer, cancellationToken),
                // Só a terça Ue em pé: a longarina deitada tem o eixo forte no vento.
                Unmet = blocked is null && lastForces is { } f && w.Before.Shape == ProfileShape.ColdFormedLippedChannel && w.Axis == BendingAxis.X
                    && w.Group.Members.All(id => document.Members[id] is { Design.Role: MemberRole.Purlin } m && Math.Abs(Math.Sin(m.RollAngle)) <= 0.5)
                    ? w.Group.Members.Except(w.Profiles.AsParallel().WithCancellation(cancellationToken)
                        .SelectMany(p => Trial(current, w.Group.Members, p, w.Axis, f, designer, cancellationToken).Where(Passes).Select(x => x.MemberId))).ToList() : [],
            }).ToList();
        var changed = choices.Where(g => g.Ok && g.Before != g.After).ToList();
        var edit = Accept(changed);
        return new OptimizeResult(choices, analyses, converged, edit, skipped)
        {
            Blocked = blocked, Drift = drift, SecondOrder = secondOrder && lastClosed, ConnectionsLost = changed.Count > 0 ? ConnectionsLost(document, edit, firstForces, analyze) : [],
            JointGroups = jointGroups.Where(i => ok[i]).Select(i => work[i].Group.Name).ToList(),
        };
    }

    /// <summary>
    /// Troca dos grupos escolhidos num passo só de desfazer. Aceitar só parte dos grupos muda a rigidez que valeu na
    /// proposta: calcular e verificar de novo depois.
    /// </summary>
    public static EditCommand Accept(IReadOnlyCollection<GroupChoice> groups) =>
        new("edit.optimizeGroups", d =>
        {
            foreach (var g in groups)
                d = PropertyEdits.SetMembers(g.Members.ToList(), new MemberChanges { Section = g.Section }).Apply(d);
            return d;
        }, groups.Count);

    private static IReadOnlyList<MemberCheckResult> Trial(ModelDocument current, IReadOnlyList<int> members, CatalogProfile p, BendingAxis axis,
        IDesignForces forces, Func<StructuralModel, IMemberDesigner> designer, CancellationToken cancellationToken, IReadOnlyCollection<int>? check = null)
    {
        if (Make(p, axis, current.Members[members[0]].Section) is not { } trial)
            return [];
        var model = ModelBridge.ToModel(Apply(current, members, p, axis));
        // A flecha medida é a do perfil calculado: no perfil em teste ela cresce na razão das inércias (das áreas, na barra
        // de treliça, que só tem esforço normal).
        var scaled = new ScaledDeflections(forces, members.ToDictionary(id => id, id => current.Members[id] is { Behavior: MemberBehavior.Truss } t
            ? t.Section.Area / trial.Area
            : current.Members[id].Section.InertiaY / trial.InertiaY),
            members.ToDictionary(id => id, id => current.Members[id] is { Behavior: MemberBehavior.Truss } t
                ? t.Section.Area / trial.Area
                : current.Members[id].Section.InertiaZ / trial.InertiaZ));
        return designer(model).Check(model, scaled, check ?? members, cancellationToken);
    }

    /// <summary>Flecha das barras do grupo multiplicada pelo fator de cada uma; o resto passa direto.</summary>
    private sealed class ScaledDeflections(IDesignForces inner, IReadOnlyDictionary<int, double> factors, IReadOnlyDictionary<int, double> lateral) : IDesignForces
    {
        public object Analysis => inner.Analysis;

        public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => inner.Stations(memberId, combination);

        public SectionForces? ForcesAt(int memberId, string combination, double x) => inner.ForcesAt(memberId, combination, x);

        public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) => inner.CaseForcesAt(memberId, loadCase, x);

        // A flecha total soma a vertical (cresce com I_y) e a horizontal (com I_z): escalar tudo por I_y errava a viga de
        // rolamento, em que a horizontal governa (perfil estreito parecia atender e a troca ia e voltava).
        public double? Deflection(int memberId, string combination)
        {
            var f = factors.TryGetValue(memberId, out var a) ? a : 1;
            if (inner.Deflection(memberId, combination) is not { } total)
                return null;
            if (inner.DeflectionLocal(memberId, combination) is not { } d || d.Z * d.Z + d.Y * d.Y < 1e-30)
                return total * f;
            var g = lateral.TryGetValue(memberId, out var b) ? b : 1;
            return total * Math.Sqrt((d.Z * d.Z * f * f + d.Y * d.Y * g * g) / (d.Z * d.Z + d.Y * d.Y));
        }

        public double DeflectionSpanFactor(int memberId) => inner.DeflectionSpanFactor(memberId);

        // O fator é o do perfil calculado, que está na flecha lida.
        public double CompositeStiffness(int memberId) => inner.CompositeStiffness(memberId);

        // Sem NodeDisplacement: o topo do pilar depende da estrutura inteira, não do perfil em teste; quem o limita é driftRatio.

        // Na flecha separada, a vertical cresce com I_y e a horizontal com I_z do perfil em teste.
        public (double Z, double Y)? DeflectionLocal(int memberId, string combination) =>
            inner.DeflectionLocal(memberId, combination) is { } d
                ? (d.Z * (factors.TryGetValue(memberId, out var f) ? f : 1), d.Y * (lateral.TryGetValue(memberId, out var g) ? g : 1))
                : null;
    }

    /// <summary>
    /// Combinações de serviço do deslocamento do topo, as mesmas da verificação (<c>ColumnDrift</c>): a Tabela B.1 não
    /// fixa qual; fechamento em telha é estado-limite reversível (ABNT NBR 8800:2024, B.2.3, e 4.8.7.3) e vale a frequente;
    /// com a chave <c>deflection.columnTopRare</c> num pilar (alvenaria, B.2.4), todas as de serviço. Sem combinação
    /// frequente gerada, todas (nulo).
    /// </summary>
    private static IReadOnlySet<string>? DriftCombinations(StructuralModel model)
    {
        if (model.Members.Any(m => model.EffectiveDesign(m).Role == MemberRole.Column
            && model.EffectiveDesignOptions(m).TryGetValue(DeflectionKeys.ColumnTopRare, out var t) && bool.TryParse(t, out var rare) && rare))
            return null;
        var names = model.Combinations.Where(c => c.Kind == CombinationKind.ServiceFrequent).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        return names.Count > 0 ? names : null;
    }

    /// <summary>
    /// Maior razão entre o deslocamento horizontal do topo de cada pilar (peça ou barra sozinha) em relação à base e o
    /// limite H/n, nas combinações de serviço (ABNT NBR 8800:2024, Tabela B.1: H/300 no topo dos pilares de galpão, H/500 no nível da viga de rolamento).
    /// </summary>
    private static double? Drift(StructuralModel model, IDesignForces forces, double n, IReadOnlySet<string>? only)
    {
        if (forces is not ResultDesignForces result)
            return null;
        var columns = model.Members.Where(m => m.Design?.Role == MemberRole.Column && m.RollAngle == 0).ToList();
        var chains = columns.Select(m => model.PieceOf(m.Id) is { } piece ? piece.Members : (IReadOnlyList<int>)[m.Id]).DistinctBy(c => string.Join(",", c.Order()));
        var byId = columns.ToDictionary(m => m.Id);
        var cranes = ColumnDrift.CraneLevels(model);
        double? worst = null;
        foreach (var chain in chains)
        {
            var nodes = chain.Where(byId.ContainsKey).SelectMany(id => new[] { byId[id].Start, byId[id].End }).ToList();
            if (nodes.Count == 0)
                continue;
            var bottom = nodes.MinBy(x => x.Z)!;
            var top = nodes.MaxBy(x => x.Z)!;
            var h = top.Z - bottom.Z;
            if (h <= 0)
                continue;
            foreach (var c in result.Combinations.Where(c => !c.Ultimate && (only is null || only.Contains(c.Name))))
                foreach (var (node, limit) in nodes.DistinctBy(x => x.Id).Where(x => x.Z > bottom.Z && cranes.ContainsKey(x.Id))
                    .Select(x => (x, Math.Min((x.Z - bottom.Z) / ColumnDrift.CraneRatio, ColumnDrift.CraneCap(cranes[x.Id])))).Prepend((top, h / n)))
                    if (result.NodeDisplacement(node.Id, c.Name) is { } ut && result.NodeDisplacement(bottom.Id, c.Name) is { } ub)
                        worst = Math.Max(worst ?? 0, Math.Sqrt(Math.Pow(ut.X - ub.X, 2) + Math.Pow(ut.Y - ub.Y, 2)) / limit);
        }

        return worst;
    }

    /// <summary>
    /// Nós soldados de tubo que atendiam com os perfis de antes (<paramref name="passing"/>) e reprovam com os escolhidos
    /// (<see cref="TubeJoints.Check"/>, o cálculo único do nó): o grupo das diagonais e depois o do banzo sobem, do perfil
    /// escolhido para os mais pesados, até o mais leve que atende nas barras e devolve os nós; sem nenhum, volta ao de antes.
    /// Devolve os grupos que subiram.
    /// </summary>
    private static HashSet<int> KeepJoints(ModelDocument document,
        List<(OptimizeGroup Group, IReadOnlyList<CatalogProfile> Profiles, BendingAxis Axis, CatalogProfile Before)> work, CatalogProfile[] chosen,
        bool[] ok, double[] utilization, Dictionary<(int Node, int Brace), TubeJointResult> passing, IDesignForces forces, Func<StructuralModel, IMemberDesigner> designer, int[] leads,
        CancellationToken cancellationToken)
    {
        // shortcut: esforços da última análise com os perfis subidos (a rigidez muda pouco); a verificação depois confere.
        // O nó que deixa de sair soldado (o gerador passa à cartela, com o banzo fino ou a diagonal larga demais) também reprova.
        // Só os nós que atendiam, e na troca de um grupo só os que têm barra dele: refazer as ligações do galpão inteiro a cada
        // perfil testado passava de 5 min no galpão de 10 × 20 m.
        IReadOnlyList<TubeJointResult> Failing(ModelDocument d, IReadOnlySet<int> nodes)
        {
            var now = TubeJoints.Check(ModelBridge.ToModel(d), forces, remedies: false, nodes);
            // A que some conta por barra, e não por nó: no mesmo nó do banzo a diagonal e a transversina são ligações separadas.
            return now.Where(j => j.Calculated > 1)
                .Concat(passing.Where(p => nodes.Contains(p.Key.Node) && !now.Any(j => j.Node == p.Key.Node && j.Braces.Contains(p.Key.Brace))).Select(p => p.Value).Distinct()).ToList();
        }
        int Group(int member) => work.FindIndex(w => w.Group.Members.Contains(member));
        var raised = new HashSet<int>();
        var at = passing.Keys.Select(k => k.Node).ToHashSet();
        var failing = Failing(ApplyAll(document, work, chosen), at);
        // Diagonais primeiro (a parede fina delas sai do domínio de validade), depois o banzo.
        var order = failing.SelectMany(j => j.Braces).Select(Group).Concat(failing.Select(j => Group(j.Chord))).Where(i => i >= 0 && ok[i]).Distinct().ToList();
        foreach (var i in order)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var nodes = failing.Where(j => work[i].Group.Members.Contains(j.Chord) || j.Braces.Any(work[i].Group.Members.Contains)).Select(j => j.Node).ToHashSet();
            if (nodes.Count == 0)
                continue;
            var touched = work[i].Group.Members.Select(id => document.Members[id]).SelectMany(m => new[] { m.Start.Id, m.End.Id }).Where(at.Contains).ToHashSet();
            var start = chosen[i];
            var applied = ApplyAll(document, work, chosen);
            var (cap, truss) = (Cap(applied, work[i].Group.Members), InTubeTruss(applied, work[i].Group.Members));
            foreach (var p in work[i].Profiles.Where(p => p.MassPerMeter > start.MassPerMeter && !(Outer(p) > cap + 1e-6) && InJointDomain(p, truss)).Append(work[i].Before))
            {
                var results = Screened(ApplyAll(document, work, chosen), work[i].Group.Members, p, work[i].Axis, forces, designer, leads, i, cancellationToken);
                if (results.Count != work[i].Group.Members.Count || !results.All(Passes))
                    continue;
                var trial = chosen.ToArray();
                trial[i] = p;
                var left = Failing(ApplyAll(document, work, trial), touched).Concat(failing.Where(f => !touched.Contains(f.Node))).ToList();
                // Nem os nós do grupo, nem outro que atendia: a diagonal mais larga acertava a ponta e tirava os nós K do domínio.
                if (left.Any(j => nodes.Contains(j.Node) || !failing.Any(f => f.Node == j.Node)) && p != work[i].Before)
                    continue;
                (chosen[i], utilization[i]) = (p, results.Max(r => r.Utilization));
                raised.Add(i);
                failing = left;
                break;
            }
        }

        return raised;
    }

    /// <summary>
    /// Atende, ou não tem esforço em nenhuma combinação (SEM_ESFORCOS: o tirante que nunca traciona, por exemplo), caso em
    /// que qualquer perfil serve e a barra não segura o grupo.
    /// </summary>
    // Ligações que atendiam com os perfis de antes e não atendem com os propostos (uma análise a mais, só com ligações).

    private static IReadOnlyList<int> ConnectionsLost(ModelDocument before, EditCommand edit, IDesignForces? beforeForces,
        Func<ModelDocument, IDesignForces?> analyze)
    {
        if (before.Connections.Count == 0 || beforeForces is null)
            return [];
        var after = edit.Apply(before);
        if (analyze(after) is not { } afterForces)
            return [];
        static HashSet<int> Failing(ModelDocument d, IDesignForces f) => ConnectionChecks.Run(ModelBridge.ToModel(d), f)
            .Where(r => r.Trail?.All().Select(s => s.Verdict).OfType<Reacao.Codes.Trail.TrailVerdict>().Any(v => !v.Ok) == true)
            .Select(r => r.Connection.Id).ToHashSet();
        var was = Failing(before, beforeForces);
        return Failing(after, afterForces).Where(id => !was.Contains(id)).Order().ToList();
    }

    /// <summary>Motivo de nenhum perfil atender: a verificação que mais reprova no mais pesado da família (Reason).</summary>
    private static string Why(ModelDocument current, IReadOnlyList<int> members, CatalogProfile heaviest, BendingAxis axis, IDesignForces? forces,
        Func<StructuralModel, IMemberDesigner> designer, CancellationToken cancellationToken)
    {
        if (forces is null)
            return "o cálculo não fechou com os perfis em teste";
        var failing = Trial(current, members, heaviest, axis, forces, designer, cancellationToken).Where(r => !Passes(r)).ToList();
        if (failing.Count == 0)
            return $"o mais pesado da família ({heaviest.Designation}) atende com os esforços da última análise, mas não com os dos outros grupos trocados: aplique o que atende e rode de novo";
        var worst = failing.MaxBy(r => r.Utilization)!;
        return worst.Checks.Where(c => !c.Ok).MaxBy(c => c.Utilization) is { } c
            ? $"nem o mais pesado da família ({heaviest.Designation}) atende: {c.Title} a {c.Utilization * 100:0} % na barra {worst.MemberId}"
            : $"o mais pesado da família ({heaviest.Designation}) não é verificado na barra {worst.MemberId}: {worst.Notes.FirstOrDefault()?.Message ?? "sem motivo dado"}";
    }

    private static bool Passes(MemberCheckResult r) =>
        r.Status == CheckStatus.Ok || (r.Status == CheckStatus.NotChecked && r.Notes.Count > 0 && r.Notes.All(n => n.Id == "SEM_ESFORCOS"));

    /// <summary>
    /// Mesmo resultado que <see cref="Trial"/> no aceite (todas as barras verificadas), mas o perfil que não atende na barra
    /// que governa é recusado sem verificar as outras. A barra que governa passa a ser a pior da última verificação completa.
    /// </summary>
    private static IReadOnlyList<MemberCheckResult> Screened(ModelDocument current, IReadOnlyList<int> members, CatalogProfile p, BendingAxis axis,
        IDesignForces forces, Func<StructuralModel, IMemberDesigner> designer, int[] leads, int group, CancellationToken cancellationToken)
    {
        var lead = leads[group];
        if (members.Count > 1)
        {
            var first = Trial(current, members, p, axis, forces, designer, cancellationToken, [lead]);
            if (first.Count != 1 || !Passes(first[0]))
                return first;
        }

        var all = Trial(current, members, p, axis, forces, designer, cancellationToken);
        if (all.Count > 0)
            leads[group] = (all.Where(r => !Passes(r)).MaxBy(r => r.Utilization) ?? all.MaxBy(r => r.Utilization)!).MemberId;
        return all;
    }

    private static ModelDocument ApplyAll(ModelDocument d, IReadOnlyList<(OptimizeGroup Group, IReadOnlyList<CatalogProfile>, BendingAxis Axis, CatalogProfile)> work,
        IReadOnlyList<CatalogProfile> chosen)
    {
        for (var i = 0; i < work.Count; i++)
            d = Apply(d, work[i].Group.Members, chosen[i], work[i].Axis);
        return d;
    }

    private static ModelDocument Apply(ModelDocument d, IReadOnlyList<int> members, CatalogProfile profile, BendingAxis axis) =>
        PropertyEdits.SetMembers(members.ToList(), new MemberChanges { Section = Make(profile, axis, d.Members[members[0]].Section) }).Apply(d);

    /// <summary>
    /// Maiores |N|, |M_y| e |M_z| do grupo nas combinações últimas, com o f_y do aço (o maior entre o do material e o do
    /// nome). A resistência nunca passa de A·f_y nem de Z·f_y (sem γ, sem flambagem, sem área líquida), então o perfil
    /// que não passa nisso reprova de qualquer jeito: <see cref="Fits"/> o recusa antes da verificação, que é cara nos
    /// formados a frio (faixas finitas). Não muda o resultado da troca.
    /// </summary>
    /// <param name="Rod">
    /// Tirante só de tração: o maior γ·q·L²/8 do peso próprio por área de seção (biapoiado, trecho horizontal). A verificação não
    /// leva essa flexão, mas a barra fina demais escoaria só de se segurar. Com o momento da análise, que é o da bitola atual e
    /// cresce na P-Delta, a troca ia e voltava até Ø 114 mm num tirante a 16 % da resistência.
    /// </param>
    private readonly record struct GroupDemand(double N, double My, double Mz, double Fy, double Rod = 0)
    {
        public bool Fits(CatalogProfile p, BendingAxis axis, Section like)
        {
            // Composta: a resistência é a da seção montada, não a do perfil-base.
            if (Fy <= 0 || like.Profile?.Arrangement is not null)
                return true;
            var pr = p.Properties;
            var (zy, zz) = axis == BendingAxis.Y ? (pr.Zy, pr.Zx) : (pr.Zx, pr.Zy);
            const double slack = 1 + 1e-6;
            return N <= pr.Area * Fy * slack && My <= zy * Fy * slack && Mz <= zz * Fy * slack
                && Rod * pr.Area <= Math.Min(zy, zz) * Fy * slack;
        }
    }

    private static GroupDemand Demand(ModelDocument document, StructuralModel model, IReadOnlyList<int> members, IDesignForces forces)
    {
        double n = 0, my = 0, mz = 0, rod = 0, fy = double.PositiveInfinity;
        foreach (var id in members)
        {
            var m = document.Members[id];
            // Viga ou pilar misto: a laje ou o concreto somam resistência além de Z·f_y do aço.
            if (model.FindMember(id) is { } sm && model.EffectiveDesignOptions(sm) is var o
                && (Filled(o, CompositeBeamKeys.SlabThickness) || Filled(o, CompositeColumnKeys.Fck)))
                return default;
            var grade = SteelGrades.Of(m.Material);
            var f = Math.Max(m.Material.Fy ?? 0, grade?.Fy ?? 0);
            if (f <= 0 || m.Material.Kind is not (MaterialKind.Steel or MaterialKind.Unspecified))
                return default;
            fy = Math.Min(fy, f);
            var tensionOnly = m.AxialLimit == AxialLimit.TensionOnly;
            if (tensionOnly)
                rod = Math.Max(rod, 1.25 * m.Material.UnitWeight * m.Length * double.Hypot(m.End.X - m.Start.X, m.End.Y - m.Start.Y) / 8);
            foreach (var c in forces.Combinations.Where(c => c.Ultimate))
                foreach (var st in forces.Stations(id, c.Name))
                {
                    // Tirante só de tração: a compressão da análise vira zero na verificação.
                    n = Math.Max(n, tensionOnly ? Math.Max(0, st.N) : Math.Abs(st.N));
                    if (tensionOnly)
                        continue; // a flexão dele é a do peso próprio, que muda com a bitola: vai em rod
                    my = Math.Max(my, Math.Abs(st.My));
                    mz = Math.Max(mz, Math.Abs(st.Mz));
                }
        }

        return new GroupDemand(n, my, mz, double.IsFinite(fy) ? fy : 0, rod);

        static bool Filled(IReadOnlyDictionary<string, string> o, string key) =>
            o.TryGetValue(key, out var t) && !string.IsNullOrWhiteSpace(t) && t.Trim() is not ("0" or "0.0");
    }

    /// <summary>
    /// Seção do núcleo com <paramref name="profile"/> no lugar do perfil de <paramref name="like"/>: na composta, a mesma
    /// disposição, ligação, dados e segundo perfil; nula se a composta não se monta com ele (U de capa mais estreito que a
    /// mesa, por exemplo).
    /// </summary>
    private static Section? Make(CatalogProfile profile, BendingAxis axis, Section like)
    {
        if (like.Profile?.Arrangement is null || CompositeReferences.Build(like.Profile) is not { } c)
            return profile.ToCoreSection(axis);
        try
        {
            return CompositeReferences.ToSection(new CompositeSection(profile, c.Arrangement, c.Connection, c.Data, c.Second));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    // Massa das barras do grupo em kg (área × comprimento × massa específica do material).
    private static double Mass(ModelDocument d, IReadOnlyList<int> members) =>
        Catalogs.Quantities.Quantities.Of(members.Select(id => d.Members[id])).Sum(l => l.Mass);

    private static string MixedName(ModelDocument d, OptimizeGroup g) =>
        string.Join(" / ", g.Members.Select(id => d.Members[id].Section.Name).Distinct());
}
