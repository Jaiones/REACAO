using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>
/// Estados-limites de serviço de uma laje maciça (19.3.1 e 19.3.2), por faixa de 1 m. Flecha em m: a elástica do cálculo
/// (maior deslocamento vertical dos nós da laje na quase permanente), corrigida pela rigidez de Branson e pela fluência.
/// Abertura de fissuras em m, na direção de maior momento positivo da frequente. Momentos em kN·m/m.
/// </summary>
public sealed record SlabServiceRow(int Plate, string Name, double Lx, double ElasticDeflection, double StiffnessFactor, double CreepFactor,
    double Deflection, double DeflectionLimit, double MaQuasiPermanent, double MaFrequent, double Diameter, double Wk, double WkLimit, string? Error)
{
    public bool Ok => Error is null && Deflection <= DeflectionLimit + 1e-12 && Wk <= WkLimit + 1e-12;
}

public static partial class SlabChecks
{
    /// <summary>
    /// Flecha (17.3.2.1, limite ℓx/250 da Tabela 13.3, aceitabilidade sensorial) e fissuração (17.3.3.2, limite da Tabela
    /// 13.4 pela agressividade) das lajes maciças, com as malhas adotadas (gravadas ou automáticas pela As das combinações
    /// últimas). Exige combinações quase permanente e frequente calculadas.
    /// A flecha é o deslocamento dos nós menos o dos pilares em volta (plano pelos topos dos pilares da laje), sem o
    /// encurtamento dos pilares abaixo; inclui a das vigas de apoio. Laje com uma borda só apoiada é balanço: ℓ = 2 vezes o
    /// comprimento (Tabela 13.3).
    /// shortcut: uma faixa de 1 m na direção de maior momento governa a correção da flecha inteira.
    /// </summary>
    public static IReadOnlyList<SlabServiceRow> Serviceability(StructuralModel document, ResultSet set)
    {
        var ultimate = Flexure(document, set).ToDictionary(r => r.Plate);
        var beams = BeamCorrections(document, set, null);
        return Reinforced(document).Select(p => ServiceOf(document, set, p, ultimate.GetValueOrDefault(p.Id), beams)).ToList();
    }

    private static SlabServiceRow ServiceOf(StructuralModel document, ResultSet set, Plate plate, SlabFlexureRow? flexure, Func<int, double?> beams)
    {
        var name = plate.Name ?? "";
        SlabServiceRow Fail(string error) => new(plate.Id, name, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, error);
        if (flexure is not { Ok: true } || Fck(plate.Material) is not { } fck)
            return Fail(flexure?.Error ?? "Sem resultados.");
        // Todas as quase permanentes e frequentes calculadas: governa a de maior flecha e a de maior fissura, não a primeira.
        IReadOnlyList<Reacao.Solver.IResultState> States(CombinationKind kind) => [.. document.Combinations.Where(c => c.Kind == kind)
            .Select(c => set.States.FirstOrDefault(s => s.Name == c.Name)?.State).OfType<Reacao.Solver.IResultState>()];
        var (qpStates, frStates) = (States(CombinationKind.ServiceQuasiPermanent), States(CombinationKind.ServiceFrequent));
        if (qpStates.Count == 0 || frStates.Count == 0)
            return Fail("Faltam as combinações quase permanente e frequente calculadas: gere as combinações de serviço e calcule de novo.");
        var rows = qpStates.SelectMany(q => frStates.Select(f => ServiceOf(document, plate, flexure, fck, set, q, f, beams))).ToList();
        if (rows.FirstOrDefault(r => r.Error is not null) is { } failed)
            return failed;
        var (flecha, fissura) = (rows.MaxBy(r => r.Deflection)!, rows.MaxBy(r => r.Wk)!);
        return flecha with { MaFrequent = fissura.MaFrequent, Diameter = fissura.Diameter, Wk = fissura.Wk };
    }

    private static SlabServiceRow ServiceOf(StructuralModel document, Plate plate, SlabFlexureRow flexure, double fck, ResultSet set,
        Reacao.Solver.IResultState qpState, Reacao.Solver.IResultState frState, Func<int, double?> beams)
    {
        var name = plate.Name ?? "";
        SlabServiceRow Fail(string error) => new(plate.Id, name, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, error);

        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        var shells = set.Model!.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
        // Nas direções das barras. Laje sem nenhum lado paralelo a elas: a torção entra como em Wood e Armer, porque o maior
        // momento cai entre as duas direções.
        var (axisX, axisY, _) = plate.DesignAxes();
        var skew = !plate.Outline.Where((p, i) => (plate.Outline[(i + 1) % plate.Outline.Count] - p) is var side
            && Math.Min(Math.Abs(Vector3.Dot(side, axisX)), Math.Abs(Vector3.Dot(side, axisY))) <= 0.01 * side.Length).Any();
        double MaxPositive(Reacao.Solver.IResultState state, bool x) =>
            shells.Select(s => Along(state.Shell(s.Id), s, axisX)).Select(f => (x ? f.Mx : f.My) + (skew ? Math.Abs(f.Mxy) : 0)).DefaultIfEmpty(0).Max();
        var (qx, qy, fx, fy) = (MaxPositive(qpState, true), MaxPositive(qpState, false), MaxPositive(frState, true), MaxPositive(frState, false));
        var support = SupportPlane(document, plate, qpState);
        var parts = Integral(document, plate, shells.SelectMany(s => s.Nodes).Distinct().ToList(), n => Math.Abs(qpState.Displacement(n.Id).Uz - support(n.X, n.Y)));

        var (bx, by, _, _) = ConcreteMemberDesigner.SlabLayers(document, plate.Id, (flexure.AsBottomX, flexure.AsBottomY, flexure.AsTopX, flexure.AsTopY));
        if (bx is null || by is null)
            return Fail("Laje sem malha inferior adotada.");
        var criteria = Criteria(document);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var h = plate.Thickness;
        var concrete = new ConcreteDesignParameters(fck);
        var ecs = plate.Material.ElasticModulus;
        // Direção x por baixo (d maior), y por cima; governa a de maior momento quase permanente.
        var (layer, d, ma, mf) = qx >= qy ? (bx, h - cover - bx.Diameter / 2, qx, fx) : (by, h - cover - bx.Diameter - by.Diameter / 2, qy, fy);
        var stiffness = BeamDeflection.Stiffness(1, h, d, layer.AreaPerMeter, ma, concrete, ecs);
        var factor = ecs * stiffness.Ic / stiffness.EI;
        var creep = BeamDeflection.CreepFactor(criteria.LoadingAge / 30.0);
        var outline = plate.Outline;
        var lx = CantileverLength(document, plate) is { } overhang ? 2 * overhang
            : Math.Min(outline.Max(p => p.X) - outline.Min(p => p.X), outline.Max(p => p.Y) - outline.Min(p => p.Y));

        // Fissuras na direção de maior momento frequente; Acr até 7,5φ do eixo, sem passar da metade da altura (Figura 17.4).
        var (fl, fd, fm) = fx >= fy ? (bx, h - cover - bx.Diameter / 2, fx) : (by, h - cover - bx.Diameter - by.Diameter / 2, fy);
        var acr = Math.Min(h - fd + 7.5 * fl.Diameter, h / 2);
        var wk = fm <= 0 ? 0 : BeamCracking.Width(fl.Diameter, BeamCracking.SteelStress(1, fd, fl.AreaPerMeter, fm), fl.AreaPerMeter / acr, concrete).Wk;
        return new SlabServiceRow(plate.Id, name, lx, parts.Slab + parts.Beam, factor, creep, Total(parts, factor, creep, beams), lx / 250,
            Math.Max(qx, qy), Math.Max(fx, fy), fl.Diameter, wk, BeamCracking.Limit(criteria.Exposure), null);
    }

    /// <summary>Texto curto da flecha e da fissura, com os limites (tela e memorial).</summary>
    public static string ServiceText(SlabServiceRow r) => string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
        $"Flecha {r.Deflection * 1000:0.0} mm (limite {r.DeflectionLimit * 1000:0.0}, 17.3.2.1); fissura {r.Wk * 1000:0.00} mm (limite {r.WkLimit * 1000:0.0}, 17.3.3.2).");

    /// <summary>
    /// Flecha (17.3.2.1, ℓx/250) e fissuras (17.3.3.2) das lajes nervuradas, treliçadas e de vigota, pela nervura mais
    /// solicitada como viga T (mesa = entre-eixo × capa): rigidez de Branson com Ma da quase permanente e α = 1,2
    /// (<see cref="BeamDeflection.TeeStiffness"/>), fluência e a As positiva da nervura; fissura com a frequente. A flecha
    /// elástica é a dos nós da laje (casca equivalente ou grelha) menos o plano dos topos dos pilares, como na maciça, de
    /// todas as quase permanentes e frequentes. Vai em RibbedSlabRow.Service.
    /// shortcut: a nervura mais solicitada governa a correção da flecha inteira; As = a necessária no ELU (sem armadura adotada da nervura).
    /// </summary>
    private static SlabServiceRow RibbedServiceOf(StructuralModel document, ResultSet set, Plate plate, RibbedSlabRow row, IReadOnlyList<int>? ribIds,
        StructuralModel? ribModel, double topping, Func<int, double?> beams)
    {
        var name = plate.Name ?? "";
        SlabServiceRow Fail(string error) => new(plate.Id, name, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, error);
        if (Fck(plate.Material) is not { } fck || plate.System is not { RibSpacing: { } s, RibWidth: { } bw, TotalHeight: { } h, Topping: { } hf })
            return Fail("Laje sem os dados da nervura.");
        IReadOnlyList<(string Name, Reacao.Solver.IResultState State)> States(CombinationKind kind) => [.. document.Combinations.Where(c => c.Kind == kind)
            .Select(c => (c.Name, State: set.States.FirstOrDefault(x => x.Name == c.Name)?.State)).Where(x => x.State is not null).Select(x => (x.Name, x.State!))];
        var (qps, frs) = (States(CombinationKind.ServiceQuasiPermanent), States(CombinationKind.ServiceFrequent));
        if (qps.Count == 0 || frs.Count == 0)
            return Fail("Faltam as combinações quase permanente e frequente calculadas: gere as combinações de serviço e calcule de novo.");

        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        var shells = set.Model!.Shells.Where(x => x.Id > first && x.Id <= first + AnalysisModel.PlateShellBlock).ToList();
        var ribs = (plate with { LocalAxisX = plate.System.Direction ?? plate.LocalAxisX ?? plate.Outline[1] - plate.Outline[0] }).DesignAxes().X;
        var forces = new ResultDesignForces(set);
        var gridNodes = ribIds is { Count: > 0 } && ribModel is not null
            ? ribIds.SelectMany(id => new[] { ribModel.GetMember(id).Start.Id, ribModel.GetMember(id).End.Id }).Distinct().ToList() : [];
        // Maior momento positivo de uma nervura: grelha pelas estações das nervuras; casca equivalente por metro × entre-eixo.
        double MaxPositive(string combination, Reacao.Solver.IResultState state) => gridNodes.Count > 0
            ? ribIds!.SelectMany(id => forces.Stations(id, combination)).Select(f => topping * f.My).DefaultIfEmpty(0).Max()
            : shells.Select(x => Along(state.Shell(x.Id), x, ribs)).Select(f => Math.Max(f.Mx, f.My) * s).DefaultIfEmpty(0).Max();
        try
        {
            var concrete = new ConcreteDesignParameters(fck);
            var ecs = plate.Material.ElasticModulus;
            var criteria = Criteria(document);
            var d = row.D;
            var asPos = Math.Max(row.AsPositive, 1e-6);
            var creep = BeamDeflection.CreepFactor(criteria.LoadingAge / 30.0);
            // Nervuras numa direção (grelha): o vão é o comprimento ao longo delas, não o menor lado.
            var alongRibs = plate.Outline.Max(p => Vector3.Dot(p, ribs)) - plate.Outline.Min(p => Vector3.Dot(p, ribs));
            var lx = CantileverLength(document, plate) is { } overhang ? 2 * overhang
                : gridNodes.Count > 0 ? alongRibs
                : Math.Min(plate.Outline.Max(p => p.X) - plate.Outline.Min(p => p.X), plate.Outline.Max(p => p.Y) - plate.Outline.Min(p => p.Y));
            // Nós da casca (a capa, na grelha; a casca equivalente, na bidirecional) e as pontas das nervuras.
            var nodeIds = shells.SelectMany(x => x.Nodes).Select(n => n.Id).Concat(gridNodes).Distinct().ToList();
            var nodes = nodeIds.Select(id => set.Model.GetNode(id)).ToList();

            SlabServiceRow? worstDeflection = null;
            foreach (var (qpName, qp) in qps)
            {
                var support = SupportPlane(document, plate, qp);
                var parts = Integral(document, plate, nodes, n => Math.Abs(qp.Displacement(n.Id).Uz - support(n.X, n.Y)));
                var elastic = parts.Slab + parts.Beam;
                var ma = MaxPositive(qpName, qp);
                var st = BeamDeflection.TeeStiffness(s, hf, bw, h, d, asPos, Math.Max(ma, 1e-9), concrete, ecs, flangeCompressed: true);
                var factor = ecs * st.Ic / st.EI;
                var total = Total(parts, factor, creep, beams);
                if (worstDeflection is null || total > worstDeflection.Deflection)
                    worstDeflection = new SlabServiceRow(plate.Id, name, lx, elastic, factor, creep, total, lx / 250, ma, 0, 0, 0, 0, null);
            }

            // Fissura na nervura: σs no estádio II com a mesa comprimida; Acr = bw × (h − d + 7,5φ), sem passar da metade da altura.
            var (mf, wk) = (0.0, 0.0);
            foreach (var (frName, fr) in frs)
            {
                var m = MaxPositive(frName, fr);
                if (m <= mf)
                    continue;
                var sigma = BeamCracking.SteelStress(s, d, asPos, m);
                var acr = bw * Math.Min(h - d + 7.5 * Bar, h / 2);
                (mf, wk) = (m, BeamCracking.Width(Bar, sigma, asPos / acr, concrete).Wk);
            }

            return worstDeflection! with { MaFrequent = mf, Diameter = Bar, Wk = wk, WkLimit = BeamCracking.Limit(criteria.Exposure) };
        }
        catch (Exception e) when (e is ArgumentException or KeyNotFoundException or NotSupportedException)
        {
            return Fail("Flecha e fissuras da nervura não calculadas: " + e.Message);
        }
    }

    // Deslocamento vertical dos apoios sob a laje: plano de mínimos quadrados pelos topos dos pilares (barras verticais que
    // chegam ao nível da laje, até 0,5 m fora do contorno); média com um ou dois pilares; zero sem pilar.
    /// <summary>
    /// Flecha elástica na rigidez integral (antes de Branson, senão a fissuração conta duas vezes), em duas parcelas: a das
    /// vigas de apoio, que é a maior flecha nos nós sobre uma viga do nível (com o fator de 15.7.3 da própria viga desfeito),
    /// e a da laje, o resto (com o fator da laje desfeito). Tirar da laje a borda mais funda leva parcela à viga: a favor
    /// da segurança quando a viga fissura mais que a laje.
    /// </summary>
    private static (double Slab, double Beam, int? BeamId) Integral(StructuralModel document, Plate plate, IReadOnlyList<Node> nodes, Func<Node, double> w)
    {
        var peak = nodes.Select(w).DefaultIfEmpty(0).Max();
        var z = plate.Outline.Average(p => p.Z);
        var beams = document.Members.Where(m => Math.Abs(m.Start.Z - z) < 0.5 && Math.Abs(m.End.Z - z) < 0.5
            && Math.Abs(m.Start.X - m.End.X) + Math.Abs(m.Start.Y - m.End.Y) > 1e-6).ToList();
        Member? BeamOf(Node n) => beams.FirstOrDefault(m =>
        {
            var (ab, an) = (new Vector3(m.End.X - m.Start.X, m.End.Y - m.Start.Y, 0), new Vector3(n.X - m.Start.X, n.Y - m.Start.Y, 0));
            var t = Math.Clamp(Vector3.Dot(an, ab) / Vector3.Dot(ab, ab), 0, 1);
            return (an - ab * t).Length < 1e-3;
        });
        var (edge, beam) = nodes.Select(n => (W: w(n), Beam: BeamOf(n))).Where(x => x.Beam is not null).DefaultIfEmpty((W: 0.0, Beam: (Member?)null)).MaxBy(x => x.W);
        edge = Math.Min(edge, peak);
        var slabFactor = Math.Min(plate.StiffnessFactor, 1);
        var beamFactor = beam?.Modifiers?.BendingY is > 0 and < 1 ? beam.Modifiers.BendingY : 1;
        return ((peak - edge) * slabFactor, edge * beamFactor, beam?.Id);
    }

    /// <summary>
    /// Flecha total (17.3.2.1): a parcela da laje com a fissuração (Branson) e a fluência da laje; a das vigas com a correção
    /// da própria viga (Branson e fluência dela, lidas da verificação de flecha da viga). Antes as duas levavam a fissuração
    /// da laje, que na vigota chega a 3 vezes e não é a da viga. Sem a verificação da viga, fica a da laje.
    /// </summary>
    private static double Total((double Slab, double Beam, int? BeamId) parts, double factor, double creep, Func<int, double?> beams) =>
        parts.Slab * factor * (1 + creep) + parts.Beam * (parts.BeamId is { } id && beams(id) is { } own ? own : factor * (1 + creep));

    /// <summary>
    /// δ/δel da verificação de flecha da viga de concreto (17.3.2.1: Branson ponderado e fluência dela), por barra, calculada
    /// uma vez; nulo quando a viga não tem essa verificação.
    /// </summary>
    internal static Func<int, double?> BeamCorrections(StructuralModel document, ResultSet set, ResultDesignForces? forces)
    {
        var cache = new Dictionary<int, double?>();
        return id =>
        {
            if (cache.TryGetValue(id, out var known))
                return known;
            double? ratio = null;
            try
            {
                forces ??= new ResultDesignForces(set);
                var trail = new ConcreteMemberDesigner().Check(document, forces, [id]).FirstOrDefault()?.Checks.FirstOrDefault(c => c.Id == "FLECHA")?.Trail;
                var symbols = trail is null ? [] : Flatten(trail).SelectMany(t => t.Symbols).ToList();
                if (symbols.FirstOrDefault(x => x.Name == "δel")?.Value is > 0 and var el && symbols.FirstOrDefault(x => x.Name == "δ")?.Value is { } total)
                    ratio = total / el;
            }
            catch (Exception e) when (e is ArgumentException or KeyNotFoundException or InvalidOperationException)
            {
            }

            return cache[id] = ratio;
        };

        static IEnumerable<Reacao.Codes.Trail.CalcStep> Flatten(Reacao.Codes.Trail.CalcStep step) => step.Steps.SelectMany(Flatten).Prepend(step);
    }

    private static Func<double, double, double> SupportPlane(StructuralModel document, Plate plate, Reacao.Solver.IResultState state)
    {
        var o = plate.Outline;
        var z = o.Average(p => p.Z);
        var (x0, x1, y0, y1) = (o.Min(p => p.X) - 0.5, o.Max(p => p.X) + 0.5, o.Min(p => p.Y) - 0.5, o.Max(p => p.Y) + 0.5);
        var tops = document.Members.Where(m => Math.Abs(m.End.Z - m.Start.Z) > 0.9 * m.Length)
            .Select(m => m.Start.Z > m.End.Z ? m.Start : m.End)
            .Where(n => Math.Abs(n.Z - z) < 0.01 && n.X >= x0 && n.X <= x1 && n.Y >= y0 && n.Y <= y1)
            .DistinctBy(n => n.Id).Select(n => (n.X, n.Y, W: state.Displacement(n.Id).Uz)).ToList();
        if (tops.Count == 0)
            return (_, _) => 0;
        var mean = tops.Average(t => t.W);
        if (tops.Count < 3)
            return (_, _) => mean;
        // w = a + b·(x − x̄) + c·(y − ȳ)
        var (xm, ym) = (tops.Average(t => t.X), tops.Average(t => t.Y));
        double sxx = 0, sxy = 0, syy = 0, sxw = 0, syw = 0;
        foreach (var t in tops)
        {
            var (dx, dy, dw) = (t.X - xm, t.Y - ym, t.W - mean);
            (sxx, sxy, syy, sxw, syw) = (sxx + dx * dx, sxy + dx * dy, syy + dy * dy, sxw + dx * dw, syw + dy * dw);
        }

        var det = sxx * syy - sxy * sxy;
        if (Math.Abs(det) < 1e-9 * Math.Max(1, sxx * syy))
            return (_, _) => mean;  // pilares alinhados
        var (b, c) = ((sxw * syy - syw * sxy) / det, (syw * sxx - sxw * sxy) / det);
        return (x, y) => mean + b * (x - xm) + c * (y - ym);
    }

    // Balanço: só uma borda do contorno tem viga (barra horizontal sobre ela) sem ponta livre (viga em balanço não apoia);
    // devolve a maior distância do contorno a essa borda. Nulo com duas ou mais bordas apoiadas ou nenhuma.
    private static double? CantileverLength(StructuralModel document, Plate plate)
    {
        var o = plate.Outline;
        var beams = document.Members.Where(m => Math.Abs(m.End.Z - m.Start.Z) < 0.01 && Math.Abs(m.Start.Z - o[0].Z) < 0.01).ToList();
        var supports = document.Supports.Select(x => x.Node.Id).ToHashSet();
        var free = document.Members.SelectMany(m => new[] { m.Start, m.End }).GroupBy(n => n.Id).Where(g => g.Count() == 1 && !supports.Contains(g.Key))
            .Select(g => g.First()).Where(n => Math.Abs(n.Z - o[0].Z) < 0.01).ToList();
        bool Free(Vector3 v) => free.Any(n => Math.Abs(n.X - v.X) < 0.01 && Math.Abs(n.Y - v.Y) < 0.01);
        var supported = new List<(Vector3 P, Vector3 Q)>();
        for (var i = 0; i < o.Count; i++)
        {
            var (p, q) = (o[i], o[(i + 1) % o.Count]);
            var length = Distance2(p, q);
            if (length < 1e-6 || Free(p) || Free(q))
                continue;
            double Off(double x, double y) => Math.Abs((q.X - p.X) * (y - p.Y) - (q.Y - p.Y) * (x - p.X)) / length;
            double Along(double x, double y) => ((x - p.X) * (q.X - p.X) + (y - p.Y) * (q.Y - p.Y)) / length;
            // Viga sobre a borda: as duas pontas a menos de 1 cm da reta e trecho em comum maior que metade da borda.
            if (beams.Any(m => Off(m.Start.X, m.Start.Y) < 0.01 && Off(m.End.X, m.End.Y) < 0.01
                    && Math.Min(length, Math.Max(Along(m.Start.X, m.Start.Y), Along(m.End.X, m.End.Y)))
                     - Math.Max(0, Math.Min(Along(m.Start.X, m.Start.Y), Along(m.End.X, m.End.Y))) > 0.01))
                supported.Add((p, q));
        }

        if (supported.Count != 1)
            return null;
        var (a, e) = supported[0];
        var len = Distance2(a, e);
        return o.Max(v => Math.Abs((e.X - a.X) * (v.Y - a.Y) - (e.Y - a.Y) * (v.X - a.X)) / len);
    }

    private static double Distance2(Vector3 a, Vector3 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
