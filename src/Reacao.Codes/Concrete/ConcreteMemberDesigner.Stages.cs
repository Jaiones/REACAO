using System.Globalization;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Viga pré-moldada com capa moldada no local (NBR 9062:2017, 6.3): a seção completa é monolítica no ELU se a superfície de
// contato resiste ao deslizamento, e a parte pré-moldada leva sozinha o peso próprio e a obra quando não há escora.
public sealed partial class ConcreteMemberDesigner
{
    private static readonly NormReference Precast = new("ABNT NBR 9062", "2017");

    /// <summary>
    /// Vão da viga na montagem, biapoiado: o momento do peso próprio na análise, menos a reta entre os momentos das pontas,
    /// que só existem depois que a capa endurece.
    /// </summary>
    private sealed record ErectionSpan(IReadOnlyList<(Member Member, double From, bool Along)> Pieces, double Length, IReadOnlyList<(LoadCase Case, double Start, double End)> Weights,
        IDesignForces Forces)
    {
        public double? At(int member, double x) => Pieces.Where(p => p.Member.Id == member).Select(p => (double?)(p.From + (p.Along ? x : p.Member.Length - x))).FirstOrDefault();

        // Reta entre os momentos das pontas do vão, somada com o fator de cada caso, e a inclinação dela no sentido da barra.
        public (double M, double V) Chord(int member, double x, Func<LoadCase, double> factor)
        {
            if (Pieces.FirstOrDefault(p => p.Member.Id == member) is not { Member: not null } piece)
                return default;
            var (s, sense) = (At(member, x)!.Value, piece.Along ? 1 : -1);
            return (Weights.Sum(w => factor(w.Case) * (w.Start + (w.End - w.Start) * s / Length)), Weights.Sum(w => factor(w.Case) * (w.End - w.Start) / Length * sense));
        }

        // Peso próprio característico: na análise e na peça biapoiada.
        public double Analysed(int member, double x) => Weights.Sum(w => Forces.CaseForcesAt(member, w.Case.Name, x)?.My ?? 0);

        public double Simple(int member, double x) => Analysed(member, x) - Chord(member, x, _ => 1).M;

        // Combinação de construção (NBR 6118:2023, Tabela 11.1): 1,3 no peso e 1,2 na sobrecarga de obra q, kN/m.
        public (double M, double V) Design(int member, double x, double q)
        {
            var s = At(member, x)!.Value;
            var shear = Weights.Sum(w => Forces.CaseForcesAt(member, w.Case.Name, x)?.Vz ?? 0) - Chord(member, x, _ => 1).V;
            return (1.3 * Simple(member, x) + 1.2 * q * s * (Length - s) / 2, 1.3 * Math.Abs(shear) + 1.2 * q * Math.Abs(Length / 2 - s));
        }
    }

    /// <summary>Vão da montagem da barra; nulo sem apoio nas duas pontas, no balanço ou sem caso com o peso próprio.</summary>
    private static ErectionSpan? Erection(StructuralModel model, Member m, IDesignForces forces)
    {
        if (SpanOf(model, m) is not { FreeEnd: false } span)
            return null;
        var pieces = PiecesOf(model, m, span);
        var (first, last) = (pieces[0], pieces[^1]);
        var weights = new List<(LoadCase, double, double)>();
        foreach (var c in model.LoadCases.Where(c => c.IncludeSelfWeight))
            if (forces.CaseForcesAt(first.Member.Id, c.Name, first.Along ? 0 : first.Member.Length) is { } a && forces.CaseForcesAt(last.Member.Id, c.Name, last.Along ? last.Member.Length : 0) is { } b)
                weights.Add((c, a.My, b.My));
        return weights.Count == 0 ? null : new(pieces, span.Length, weights, forces);
    }

    // Barras do vão em ordem, do apoio From ao To, com a posição do começo e o sentido de cada uma.
    private static List<(Member Member, double From, bool Along)> PiecesOf(StructuralModel model, Member m, BeamSpan span)
    {
        var (pieces, node, at) = (new List<(Member, double, bool)>(), span.From, 0.0);
        // Do apoio From, a barra que segue para dentro do vão: anda de m até ele e volta.
        var current = m;
        for (var n = m.Start; !ReferenceEquals(n, span.From);)
        {
            current = model.GetMember(ContinuesAt(model, current, n)!.Value);
            n = current.Start == n ? current.End : current.Start;
        }

        while (true)
        {
            var along = current.Start == node;
            pieces.Add((current, at, along));
            at += current.Length;
            node = along ? current.End : current.Start;
            if (ReferenceEquals(node, span.To))
                return pieces;
            current = model.GetMember(ContinuesAt(model, current, node)!.Value);
        }
    }

    /// <summary>
    /// Esforços a mais da viga sem escora, na mesma combinação: o peso próprio não ganha continuidade (o positivo sobe do que a
    /// análise pôs no negativo, que fica como está), e o positivo não é menor que o que pede, na altura toda, o aço da montagem.
    /// </summary>
    private static List<(string Combination, IReadOnlyList<SectionForces> Stations)> UnshoredStations(StructuralModel model, Member m, IDesignForces forces,
        List<(string Combination, IReadOnlyList<SectionForces> Stations)> lists, ConcreteCriteria criteria)
    {
        if (criteria.Precast is not { Shored: false } part || WebOf(m) is not var (b, h) || part.Height >= h || Fck(m.Material) is not (>= 20 and <= 90 and var fck)
            || Erection(model, m, forces) is not { } span)
            return [];
        var concrete = new ConcreteDesignParameters(fck);
        var flange = FlangeOf(m);
        var edge = StageEdge(model, m, forces, criteria);
        var floors = new Dictionary<double, double>();
        double Floor(double x)
        {
            if (!floors.TryGetValue(x, out var value))
                floors[x] = value = span.Design(m.Id, x, part.ConstructionLoad ?? 0) is { M: > 1e-9 } at ? Equivalent(at.M) : 0;
            return value;
        }

        // Momento que pede, na seção completa, o aço que a peça sozinha pede com o dela.
        double Equivalent(double md)
        {
            double need;
            try { need = RectangularBeamFlexure.Design(b, part.Height, part.Height - edge, edge, md, concrete).AsRequired; }
            catch (ArgumentException) { return 0; } // a peça sozinha não resiste: reprova em MONTAGEM
            var (low, high) = (md, Math.Max(md, need * Nbr6118.Fyd(500_000) * (h - edge)));
            for (var i = 0; i < 40; i++)
                (low, high) = (low + high) / 2 is var mid && Enough(mid) ? (low, mid) : (mid, high);
            return high;

            bool Enough(double my)
            {
                try { return FlangedFlexure(flange, true, b, h, h - edge, edge, my, concrete).AsRequired >= need; }
                catch (ArgumentException) { return true; }
            }
        }

        var extra = new List<(string, IReadOnlyList<SectionForces>)>();
        foreach (var (combination, stations) in lists)
        {
            var factors = model.Combinations.FirstOrDefault(c => c.Name == combination)?.Terms.GroupBy(t => t.Case).ToDictionary(g => g.Key, g => g.Sum(t => t.Factor)) ?? [];
            var moved = stations.Select(f => span.Chord(m.Id, f.X, c => factors.GetValueOrDefault(c)) is var chord && Math.Max(f.My - chord.M, Floor(f.X)) is var my && my > Math.Max(0, f.My) + 1e-6
                ? f with { My = my, Vz = f.Vz - chord.V } : f).ToList();
            if (!moved.SequenceEqual(stations))
                extra.Add((combination, moved));
        }

        return extra;
    }

    // Da face ao centro das barras, como em CheckMember.
    private static double StageEdge(StructuralModel model, Member m, IDesignForces forces, ConcreteCriteria criteria) =>
        criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015 + (CrossOffsets(model, m, forces) is var (low, up) ? Math.Max(low, up) : 0);

    /// <summary>Momentos de serviço da viga sem escora: na montagem o aço trabalha com a altura da peça, e a tensão dele fica (6.3.1).</summary>
    private static IEnumerable<SectionForces> ServiceWithErection(StructuralModel model, Member m, IDesignForces forces, ConcreteCriteria criteria, IReadOnlyList<SectionForces> stations)
    {
        if (criteria.Precast is not { Shored: false } part || WebOf(m) is not var (_, h) || part.Height >= h || Erection(model, m, forces) is not { } span)
            return stations;
        var edge = StageEdge(model, m, forces, criteria);
        return part.Height <= edge ? stations : stations.Concat(stations.Select(f => f with { My = f.My - span.Analysed(m.Id, f.X) + span.Simple(m.Id, f.X) * (h - edge) / (part.Height - edge) }).Where(f => f.My > 0));
    }

    private sealed record InterfaceNeed(string Combination, double X, double Force, double Distance, bool Positive, double Tau, double Steel);

    /// <summary>
    /// Pior trecho entre o momento nulo e o máximo (NBR 9062:2017, 6.3.3): a força do aço, ou a que cabe na capa, dividida pelo
    /// contato, e a costura que a Tabela 10 pede.
    /// </summary>
    private static InterfaceNeed? InterfaceOf(StructuralModel model, Member m, IDesignForces forces, ConcreteCriteria criteria, PrecastPart part, double b, double h, Flange? flange,
        ConcreteDesignParameters concrete)
    {
        if (SpanOf(model, m) is not { } beam)
            return null;
        var pieces = beam.FreeEnd ? [(Member: m, From: 0.0, Along: true)] : PiecesOf(model, m, beam);
        var span = part.Shored ? null : Erection(model, m, forces);
        var (edge, width) = (StageEdge(model, m, forces, criteria), part.InterfaceWidth ?? b);
        var d = h - edge;
        var topping = concrete.RectangleStress() * (flange?.Width ?? b) * (h - part.Height);
        InterfaceNeed? worst = null;
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var lines = pieces.Select(p => (Piece: p, Redistributed(model, p.Member, forces, ultimate, criteria).Lists)).ToList();
        foreach (var combination in ultimate)
        {
            var factors = model.Combinations.FirstOrDefault(c => c.Name == combination)?.Terms.GroupBy(t => t.Case).ToDictionary(g => g.Key, g => g.Sum(t => t.Factor)) ?? [];
            var raw = lines.SelectMany(l => l.Lists.Where(x => x.Combination == combination).SelectMany(x => x.Stations)
                .Select(f => (X: l.Piece.From + (l.Piece.Along ? f.X : l.Piece.Member.Length - f.X), f.My, Chord: span?.Chord(l.Piece.Member.Id, f.X, c => factors.GetValueOrDefault(c)).M ?? 0))).OrderBy(p => p.X).ToList();
            if (raw.Count < 2)
                continue;
            List<(double X, double My)> whole = [.. raw.Select(p => (p.X, p.My))];
            List<(double X, double My)> sagging = [.. raw.Select(p => (p.X, p.My - p.Chord))];
            var top = Enumerable.Range(0, sagging.Count).MaxBy(i => sagging[i].My);
            Look(sagging, top, 1);
            Look(whole, 0, -1);
            Look(whole, whole.Count - 1, -1);

            void Look(List<(double X, double My)> line, int peak, int sign)
            {
                var md = sign * line[peak].My;
                if (md <= 1e-9)
                    return;
                var distance = new[] { Zero(-1), Zero(1) }.Where(v => v > 1e-6).DefaultIfEmpty(0).Min();
                if (distance <= 0)
                    return;
                var pull = FlangedFlexure(flange, sign > 0, b, h, d, edge, md, concrete).AsRequired * Nbr6118.Fyd(500_000);
                var force = sign > 0 ? Math.Min(pull, topping) : pull;
                var tau = force / (distance * width);
                if (worst is null || tau > worst.Tau)
                    worst = new(combination, line[peak].X, force, distance, sign > 0, tau, PrecastInterface.Ratio(tau, concrete) * width);

                // Distância do pico até o momento nulo, ou até a ponta do vão.
                double Zero(int step)
                {
                    for (var i = peak + step; i >= 0 && i < line.Count; i += step)
                        if (sign * line[i].My <= 0)
                        {
                            var (p, q) = (line[i - step], line[i]);
                            return Math.Abs(p.X + (q.X - p.X) * p.My / (p.My - q.My) - line[peak].X);
                        }

                    return Math.Abs((step > 0 ? line[^1] : line[0]).X - line[peak].X);
                }
            }
        }

        return worst;
    }

    /// <summary>Estribos da viga com capa além dos da seção completa, soma dos ramos em m²/m: os da montagem e a costura do contato.</summary>
    private static double StageHoops(StructuralModel model, Member m, IDesignForces forces, ConcreteCriteria criteria, double b, double h, ConcreteDesignParameters concrete)
    {
        if (criteria.Precast is not { } part || part.Height >= h)
            return 0;
        var joint = InterfaceOf(model, m, forces, criteria, part, b, h, FlangeOf(m), concrete)?.Steel ?? 0;
        return part.Shored || Erection(model, m, forces) is not { } span ? joint
            : Math.Max(joint, BeamShear.Design(b, part.Height - StageEdge(model, m, forces, criteria), StageShear(model, m, forces, span, part), concrete, criteria.StrutAngle).AswPerS);
    }

    private static IReadOnlyList<double> StagePoints(Member m, IDesignForces forces) =>
        [.. forces.Combinations.Where(c => c.Ultimate).SelectMany(c => forces.Stations(m.Id, c.Name)).Select(f => f.X).Distinct().Order()];

    private static double StageShear(StructuralModel model, Member m, IDesignForces forces, ErectionSpan span, PrecastPart part) =>
        StagePoints(m, forces).Select(x => span.Design(m.Id, x, part.ConstructionLoad ?? 0).V).DefaultIfEmpty(0).Max();

    /// <summary>Verificações da viga com capa: a peça sozinha na montagem e o deslizamento no contato.</summary>
    private static (List<MemberCheck> Checks, List<CriteriaIssue> Notes) StageChecks(StructuralModel model, Member m, IDesignForces forces, ConcreteCriteria criteria, double b, double h, Flange? flange,
        double edge, ConcreteDesignParameters concrete)
    {
        var (checks, notes) = (new List<MemberCheck>(), new List<CriteriaIssue>());
        if (criteria.Precast is not { } part)
            return (checks, notes);
        void Refuse(string message) => notes.Add(new CriteriaIssue(CriteriaIssueKind.Error, "VIGA_COM_CAPA", message, Precast with { Item = "6.3" }));
        if (part.Height >= h - 1e-9 || part.Height <= 2 * edge + 1e-9)
        {
            Refuse(string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"A altura pré-moldada de {part.Height * 100:0.#} cm precisa ficar entre {2 * edge * 100:0.#} cm, que comporta a armadura nas duas faces, e a altura da viga, {h * 100:0.#} cm (viga com capa não verificada)."));
            return (checks, notes);
        }

        if (!part.Shored)
        {
            if (Erection(model, m, forces) is not { } span)
                Refuse("A montagem sem escora não foi verificada: a viga precisa de apoio nas duas pontas do vão e de um caso de carga com o peso próprio. Marque a viga como escorada se for o caso.");
            else
            {
                var at = StagePoints(m, forces).Select(x => (X: x, F: span.Design(m.Id, x, part.ConstructionLoad ?? 0))).ToList();
                var bend = at.MaxBy(p => p.F.M);
                var vd = at.Max(p => p.F.V);
                var d = part.Height - edge;
                try
                {
                    var flex = RectangularBeamFlexure.Design(b, part.Height, d, edge, Math.Max(bend.F.M, 0), concrete);
                    var shear = BeamShear.Design(b, d, vd, concrete, criteria.StrutAngle);
                    var (steel, max) = (flex.As + flex.AsCompression, 0.04 * b * part.Height);
                    var u = Math.Max(flex.ExceedsMaximum ? Math.Max(steel / max, 1.01) : steel / max, vd / shear.VRd2);
                    checks.Add(new MemberCheck("MONTAGEM", "Peça pré-moldada sozinha na montagem", Precast with { Item = "6.3.1 e 6.3.2" }, "Montagem", bend.X, u,
                        Step("MONTAGEM", "Peça biapoiada com o peso próprio e a obra, antes de a capa endurecer", "As + As' ≤ 0,04·Ac; VSd ≤ VRd2", u,
                            Sym("M1d", bend.F.M, "kN·m", "1,3 no peso próprio e 1,2 na obra"), Sym("V1d", vd, "kN", "cortante da montagem"),
                            Sym("qobra", part.ConstructionLoad ?? double.NaN, "kN/m", "sobrecarga de obra, do critério"), Sym("ℓ", span.Length, "m", "vão entre apoios"),
                            Sym("hp", part.Height, "m", "altura da parte pré-moldada"), Sym("d1", d, "m", "altura útil da peça sozinha"),
                            Sym("As", flex.As * 1e4, "cm²", "embaixo, já com a mínima da peça; as barras da viga cobrem esta também"),
                            Sym("As1'", flex.AsCompression > 1e-9 ? flex.AsCompression * 1e4 : double.NaN, "cm²", "em cima, dentro da peça pré-moldada"),
                            Sym("VRd2", shear.VRd2, "kN", "resistência das bielas da peça sozinha"), Sym("Asw/s", shear.AswPerS * 1e4, "cm²/m", "estribos da peça sozinha"))));
                    if (flex.AsCompression > 1e-9)
                        notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "MONTAGEM_ARMADURA_DE_CIMA", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                            $"A peça pré-moldada precisa de {flex.AsCompression * 1e4:0.0#} cm² de barras na face de cima dela, abaixo da capa, para a montagem. O detalhamento não as desenha: as barras de cima da viga ficam na capa."), Precast with { Item = "6.3.2" }));
                }
                catch (ArgumentException e)
                {
                    Refuse($"A peça pré-moldada sozinha não resiste à montagem: {e.Message} Aumente a altura pré-moldada ou escore a viga.");
                }

                notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "MONTAGEM_SEM_ESCORA", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                    $"Viga sem escora: na montagem entrou a carga {(span.Weights.Count > 1 ? "dos casos" : "do caso")} {string.Join(", ", span.Weights.Select(w => $"\"{w.Case.Name}\""))}, com a laje que já descarrega nela; o peso de laje lançado à mão em outro caso não entra.")
                    + " O tombamento da peça solta no apoio não é verificado.", Precast with { Item = "6.3.1" }));
                if (part.ConstructionLoad is null)
                    notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "MONTAGEM_SEM_SOBRECARGA",
                        "A sobrecarga de obra da viga sem escora não foi informada e não entrou na montagem (usual: 1,5 kN/m² na faixa de laje da viga).", Precast with { Item = "6.3.2" }));
            }
        }

        if (InterfaceOf(model, m, forces, criteria, part, b, h, flange, concrete) is { } joint)
        {
            var (width, limit) = (part.InterfaceWidth ?? b, PrecastInterface.Limit(concrete));
            var (bs, bc) = PrecastInterface.Factors(joint.Steel / width);
            checks.Add(new MemberCheck("INTERFACE_CAPA", "Deslizamento entre a peça pré-moldada e a capa", Precast with { Item = "6.3.3 e Tabela 10" }, joint.Combination, Math.Clamp(joint.X, 0, m.Length), joint.Tau / limit,
                Step("INTERFACE_CAPA", "Tensão no contato e estribos que o costuram", "τSd ≤ βs·fyd·As/(b·s) + βc·fctd < 0,25·fcd", joint.Tau / limit,
                    Sym("Fmd", joint.Force, "kN", joint.Positive ? "força acima do contato no meio do vão" : "força das barras de cima no apoio"), Sym("av", joint.Distance, "m", "do momento nulo ao máximo"),
                    Sym("b", width, "m", "largura do contato"), Sym("τSd", joint.Tau, "kN/m²", "Fmd/(av·b)"), Sym("fctd", PrecastInterface.Fctd(concrete), "kN/m²", "do concreto do material da viga, que deve ser o mais fraco dos dois"),
                    Sym("βs", bs, "", "coeficiente da armadura"), Sym("βc", bc, "", "coeficiente do concreto"),
                    Sym("As/s", joint.Steel * 1e4, "cm²/m", joint.Steel > 0 ? "estribos que atravessam o contato, soma dos ramos" : "basta a mínima dos estribos"), Sym("τlim", limit, "kN/m²", "0,25·fcd"))));
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "INTERFACE_RUGOSA",
                "A conta do contato supõe o topo da peça pré-moldada áspero de propósito, com 5 mm de rugosidade em 30 mm, limpo e saturado, e os estribos ancorados na capa. Com superfície lisa a norma pede ensaio.", Precast with { Item = "6.3.4" }));
        }

        return (checks, notes);
    }

    /// <summary>
    /// Estabilidade lateral da viga pré-moldada ainda solta, no saque, no transporte e na montagem, pelo critério geométrico da
    /// NBR 9062:2017, 6.1.6: L/bf ≤ 50 e L·h/bf² ≤ 500, com a peça sem a capa e a laje que a trava só depois. L é o vão
    /// inteiro, porque a posição das alças não está no modelo (6.1.2).
    /// </summary>
    private static IEnumerable<CriteriaIssue> LoosePieceStability(StructuralModel model, Member m, ConcreteCriteria criteria, double b, double h, Flange? flange)
    {
        if (criteria.Precast is null && m.Material.Kind != MaterialKind.PrecastConcrete)
            yield break;
        var (height, width) = criteria.Precast is { } part && part.Height < h ? (part.Height, b) : (h, flange?.Width ?? b);
        var length = SpanOf(model, m)?.Length ?? m.Length;
        var (slender, deep) = (length / width, length * height / (width * width));
        if (slender > 50 + 1e-9 || deep > 500 + 1e-9)
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "PECA_SOLTA_ESTABILIDADE", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                $"Viga pré-moldada solta, antes da laje e da capa: L/bf = {slender:0} (até 50) e L·h/bf² = {deep:0} (até 500), com L = {length:0.##} m, bf = {width * 100:0.#} cm e h = {height * 100:0.#} cm. Aproxime as alças de içamento e os apoios de transporte, trave a peça ou aumente a largura."),
                Precast with { Item = "6.1.6" });
    }

    /// <summary>
    /// Flecha imediata a mais da viga sem escora, m: o peso próprio deforma a peça sozinha e biapoiada, e não a seção completa e
    /// contínua da análise. shortcut: a fluência do peso próprio segue na seção completa, que a capa endurecida impõe.
    /// </summary>
    private static double ErectionDeflection(StructuralModel model, Member m, IDesignForces forces, ConcreteCriteria criteria, double b, double h, double edge, double steel, ConcreteDesignParameters concrete,
        double ecs, double length, double stiffness, List<(double X, int Member, double At)> points)
    {
        if (criteria.Precast is not { Shored: false } part || part.Height >= h || part.Height <= 2 * edge || Erection(model, m, forces) is not { } span)
            return 0;
        var simple = points.Select(p => (p.X, My: span.Simple(p.Member, p.At))).ToList();
        var analysed = points.Select(p => (p.X, My: span.Analysed(p.Member, p.At))).ToList();
        var ei = BeamDeflection.Stiffness(b, part.Height, part.Height - edge, steel, simple.Max(p => p.My), concrete, ecs).EI;
        return Math.Max(0, Middle(simple) / ei - Middle(analysed) / stiffness);

        // ∫M·(carga unitária no meio do vão) dx, com M e o braço lineares entre duas seções.
        double Middle(List<(double X, double My)> line) => line.Zip(line.Skip(1)).Sum(p => (Arm(p.First.X), Arm(p.Second.X)) is var (a, c)
            ? (p.Second.X - p.First.X) / 6 * (p.First.My * a + p.Second.My * c + (p.First.My + p.Second.My) * (a + c)) : 0);
        double Arm(double x) => Math.Min(x, length - x) / 2;
    }
}
