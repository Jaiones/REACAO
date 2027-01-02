using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Extremidade de uma barra.</summary>
public enum MemberEnd
{
    Start = 0,
    End = 1,
}

/// <summary>Esforço local da barra em que a rótula plástica atua.</summary>
public enum HingeComponent
{
    Axial = 0,
    ShearY = 1,
    ShearZ = 2,
    Torsion = 3,
    MomentY = 4,
    MomentZ = 5,
}

/// <summary>
/// Rótula plástica rígido-plástica numa extremidade de barra. A curva dá o esforço em função da deformação plástica
/// (rotação ou deslocamento relativo), igual nos dois sentidos: o primeiro ponto, com deformação zero, é o esforço
/// de escoamento; os seguintes descrevem o encruamento; dois pontos com a mesma deformação são uma queda brusca de
/// resistência. Depois do último ponto o esforço fica constante.
/// </summary>
public sealed record PlasticHinge(
    Member Member, MemberEnd End, HingeComponent Component, IReadOnlyList<(double Deformation, double Force)> Curve)
{
    /// <summary>
    /// Interação com o esforço normal, para rótulas de momento: pontos (N, fator), com N em ordem crescente (tração
    /// positiva) e o fator multiplicando o momento de escoamento da curva; linear entre os pontos e constante fora
    /// deles. É o diagrama de interação N–M da seção dividido pelo momento resistente sem esforço normal. Enquanto a
    /// rótula escoa, o momento acompanha o diagrama conforme o esforço normal muda; a deformação plástica é só de
    /// rotação (a rótula não se alonga). Exige curva de um ponto só (plástica perfeita).
    /// </summary>
    public IReadOnlyList<(double Axial, double Factor)>? Interaction { get; init; }
}

/// <summary>Opções da análise estática não linear com rótulas.</summary>
public sealed record PushoverOptions
{
    /// <summary>Nó cujo deslocamento controla a análise.</summary>
    public required Node ControlNode { get; init; }

    /// <summary>Componente do deslocamento de controle: 0 a 5 = Ux, Uy, Uz, Rx, Ry, Rz.</summary>
    public required int ControlComponent { get; init; }

    /// <summary>
    /// Deslocamento de controle em que a análise para (com sinal), total: com <see cref="ConstantLoad"/>, inclui o
    /// deslocamento que a carga constante já deu.
    /// </summary>
    public required double TargetDisplacement { get; init; }

    /// <summary>Limite do fator de carga.</summary>
    public double MaxLoadFactor { get; init; } = double.PositiveInfinity;

    public int MaxEvents { get; init; } = 500;

    /// <summary>
    /// Carga constante (gravidade) aplicada antes do padrão de carga e mantida durante o empurrão, como o
    /// <c>loadConst</c> do OpenSees. Entra como resposta elástica inicial: as rótulas partem dos esforços que ela dá, e
    /// a análise recusa (<c>PUSHOVER_CARGA_CONSTANTE_PLASTIFICA</c>) se algum deles já passar do escoamento. O fator
    /// de carga mede só o padrão. Nulo = sem carga constante.
    /// </summary>
    public LoadCase? ConstantLoad { get; init; }

    /// <summary>
    /// 2ª ordem (P-Delta): cada trecho entre eventos usa K + K_g com o esforço normal do estado no começo dele (carga
    /// constante mais o padrão até ali), e a carga constante entra no seu próprio equilíbrio de 2ª ordem. Com o normal
    /// mudando ao longo do empurrão, cada trecho avança no máximo 1/<see cref="SecondOrderSteps"/> do deslocamento de
    /// controle. Quando a rigidez tangente deixa de ser positiva (pico da curva de capacidade), a análise para como
    /// mecanismo: o fator de carga do último evento é a carga limite de 2ª ordem.
    /// </summary>
    public bool SecondOrder { get; init; }

    /// <summary>Número mínimo de trechos da 2ª ordem entre a partida e o deslocamento de controle.</summary>
    public int SecondOrderSteps { get; init; } = 50;
}

/// <summary>Estado de uma rótula: esforço atual e deformação plástica acumulada (com sinal).</summary>
public sealed record HingeState(PlasticHinge Hinge, double Force, double PlasticDeformation, bool Yielding)
{
    /// <summary>Esforço normal da barra na extremidade da rótula (tração positiva).</summary>
    public double Axial { get; init; }
}

/// <summary>Estado da estrutura num evento da análise (escoamento, fim de trecho, queda de resistência, parada).</summary>
public sealed record PushoverStep(
    string Event, double LoadFactor, double ControlDisplacement, CombinedResult State, IReadOnlyList<HingeState> Hinges);

/// <summary>
/// Análise estática não linear com rótulas plásticas, evento a evento: entre dois eventos a estrutura é linear, com
/// cada rótula em escoamento trocada por uma mola de rigidez igual à inclinação da sua curva. Numa queda brusca de
/// resistência a estrutura inteira descarrega elasticamente até a rótula chegar ao novo esforço (o método
/// "unload entire structure" do SAP2000), guardando as deformações plásticas. Rótulas de momento podem ter
/// interação com o esforço normal (<see cref="PlasticHinge.Interaction"/>). Deslocamentos pequenos, carregamento
/// monotônico. Referências: Hibbeler, Análise das Estruturas (método da rigidez com ligações); cálculo manual do
/// Exemplo 1-026 do manual de verificação do SAP2000 (carga unitária, Cook e Young, 1985, p. 244).
/// </summary>
public static class PushoverAnalysis
{
    public static IReadOnlyList<PushoverStep> Run(
        StructuralModel model,
        LoadCase pattern,
        IReadOnlyList<PlasticHinge> hinges,
        PushoverOptions options)
    {
        using var scope = AnalysisScope.Enter("pushover");
        return RunCore(model, pattern, hinges, options);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static IReadOnlyList<PushoverStep> Run(
        StructuralModel model,
        LoadCase pattern,
        IReadOnlyList<PlasticHinge> hinges,
        PushoverOptions options,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null)
    {
        using var scope = AnalysisScope.Enter("pushover", cancellationToken, progress);
        return RunCore(model, pattern, hinges, options);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static IReadOnlyList<PushoverStep> RunCore(
        StructuralModel model, LoadCase pattern, IReadOnlyList<PlasticHinge> hinges, PushoverOptions options)
    {
        foreach (var hinge in hinges)
        {
            Validate(hinge);
        }

        var states = hinges.Select(h => new Track(h)).ToArray();
        var parts = new List<(AnalysisResult, double, IReadOnlySet<int>)>();
        var none = new HashSet<int>();
        var steps = new List<PushoverStep>();
        double lambda = 0, control = 0;
        if (options.ConstantLoad is { } constantLoad)
        {
            // Carga constante elástica (todas as rótulas rígidas): é o estado de partida do empurrão.
            var initial = Solve(model, constantLoad, states);
            for (var pass = 0; options.SecondOrder && pass < 30; pass++)
            {
                // Equilíbrio de 2ª ordem da carga constante: K + K_g(N) com o normal da passada anterior.
                var next = Solve(model, constantLoad, states, Axials(model, [(initial, 1.0)]));
                var moved = model.Nodes.Max(n => Math.Abs(next.Displacement(n.Id).Ux - initial.Displacement(n.Id).Ux)
                    + Math.Abs(next.Displacement(n.Id).Uy - initial.Displacement(n.Id).Uy) + Math.Abs(next.Displacement(n.Id).Uz - initial.Displacement(n.Id).Uz));
                initial = next;
                if (moved <= 1e-12)
                {
                    break;
                }
            }

            foreach (var s in states)
            {
                s.Force = EndForce(initial, s.Hinge);
                s.Axial = Axial(initial, s.Hinge);
            }

            if (states.FirstOrDefault(s => s.BeyondYield()) is { } yielded)
            {
                throw new NotSupportedException(
                    $"A carga constante já leva a rótula ({Describe(yielded.Hinge)}) além do escoamento: a análise de rótulas aceita só carga constante elástica. Use a análise com fibras.")
                    .With("PUSHOVER_CARGA_CONSTANTE_PLASTIFICA", EntityRef.Member(yielded.Hinge.Member.Id));
            }

            parts.Add((initial, 1.0, none));
            control = Component(initial.Displacement(options.ControlNode.Id), options.ControlComponent);
        }

        var direction = Math.Sign(options.TargetDisplacement - control);
        var secondStep = options.SecondOrder ? Math.Abs(options.TargetDisplacement - control) / Math.Max(1, options.SecondOrderSteps) : double.PositiveInfinity;

        void Record(string what) => steps.Add(new PushoverStep(
            what,
            lambda,
            control,
            new CombinedResult(pattern.Name, parts.ToList(), none, Array.Empty<Diagnostic>()),
            states.Select(s => new HingeState(s.Hinge, s.Force, s.Plastic, s.Segment >= 0) { Axial = s.Axial }).ToList()));

        var finished = false;
        for (var iteration = 0; iteration < options.MaxEvents; iteration++)
        {
            AnalysisScope.Step(iteration, 0);
            AnalysisResult increment;
            var axial = options.SecondOrder ? Axials(model, parts.Select(p => (p.Item1, p.Item2))) : null;
            try
            {
                increment = Solve(model, pattern, states, axial);
            }
            catch (MechanismException mechanism)
            {
                // As rótulas em patamar ficam com rigidez desprezível; quando formam um mecanismo de colapso em
                // estrutura muito rígida axialmente, essa rigidez cai abaixo da tolerância da fatoração. O fator de
                // carga do último evento é a carga de colapso.
                Record($"Mecanismo de colapso formado ({mechanism.Message}).");
                finished = true;
                break;
            }

            // Rótulas com interação N–M em escoamento: o momento precisa acompanhar o diagrama enquanto o esforço
            // normal muda. A rótula fica liberada e recebe um par de momentos de taxa ṁ (um na barra, o oposto no
            // nó); ṁ sai da condição ṁ = sinal·M0·f'(N)·Ṅ, com Ṅ somando o incremento do carregamento e o efeito
            // dos pares de todas as rótulas (superposição).
            var coupled = states.Where(s => s.Segment >= 0 && s.Hinge.Interaction is not null).ToArray();
            var unit = coupled.Select(s => Solve(model, UnitCouple(s.Hinge), states, axial)).ToArray();
            var couple = new double[coupled.Length];
            double Total(Func<AnalysisResult, double> value)
            {
                var sum = value(increment);
                for (var j = 0; j < coupled.Length; j++)
                {
                    sum += couple[j] * value(unit[j]);
                }

                return sum;
            }

            if (coupled.Length > 0)
            {
                // O lado do diagrama (inclinação) depende do sentido de Ṅ quando N está num vértice: itera.
                var slopes = coupled.Select(s => s.InteractionSlope(s.AxialRate)).ToArray();
                for (var attempt = 0; attempt < 8; attempt++)
                {
                    var system = new double[coupled.Length, coupled.Length];
                    var rhs = new double[coupled.Length];
                    for (var i = 0; i < coupled.Length; i++)
                    {
                        var c = coupled[i].Sign * coupled[i].Hinge.Curve[0].Force * slopes[i];
                        rhs[i] = c * Axial(increment, coupled[i].Hinge);
                        for (var j = 0; j < coupled.Length; j++)
                        {
                            system[i, j] = (i == j ? 1.0 : 0.0) - c * Axial(unit[j], coupled[i].Hinge);
                        }
                    }

                    couple = Linear.DenseLu.Solve(system, rhs);
                    var next = coupled.Select(s => s.InteractionSlope(Total(r => Axial(r, s.Hinge)))).ToArray();
                    if (next.SequenceEqual(slopes))
                    {
                        break;
                    }

                    slopes = next;
                }
            }

            var controlRate = Total(r => Component(r.Displacement(options.ControlNode.Id), options.ControlComponent));
            foreach (var s in states)
            {
                s.ForceRate = Total(r => EndForce(r, s.Hinge));
                var own = Array.IndexOf(coupled, s);
                if (own >= 0)
                {
                    s.ForceRate += couple[own];
                }

                s.AxialRate = Total(r => Axial(r, s.Hinge));
                s.PlasticRate = s.Segment >= 0 ? -Total(r => Jump(r, s.Hinge)) : 0.0;
            }

            // Rótula em escoamento que passaria a descarregar volta a ser rígida; refaz o incremento.
            var reversed = states.Where(s => s.Segment >= 0 && s.Sign * s.PlasticRate * direction * Math.Sign(controlRate) < -1e-12 * Math.Abs(s.PlasticRate)).ToList();
            if (reversed.Count > 0 && controlRate != 0)
            {
                foreach (var s in reversed)
                {
                    s.Unload();
                }

                continue;
            }

            if (controlRate == 0 || Math.Sign(controlRate) != direction)
            {
                Record("O carregamento não desloca o nó de controle no sentido pedido.");
                finished = true;
                break;
            }

            // Menor avanço do fator de carga até o próximo evento.
            var step = (options.TargetDisplacement - control) / controlRate;
            var what = "Deslocamento de controle atingido.";
            Track? trigger = null;
            if (secondStep / Math.Abs(controlRate) < step)
            {
                step = secondStep / Math.Abs(controlRate);
                what = "Passo da 2ª ordem.";
            }

            if (options.MaxLoadFactor - lambda < step)
            {
                step = options.MaxLoadFactor - lambda;
                what = "Fator de carga máximo atingido.";
            }

            foreach (var s in states)
            {
                var candidate = s.NextEvent();
                if (candidate < step)
                {
                    step = candidate;
                    trigger = s;
                }
            }

            step = Math.Max(step, 0);
            parts.Add((increment, step, none));
            for (var j = 0; j < coupled.Length; j++)
            {
                parts.Add((unit[j], step * couple[j], none));
            }

            lambda += step;
            control += step * controlRate;
            foreach (var s in states)
            {
                s.Advance(step);
            }

            if (trigger is null)
            {
                Record(what);
                if (what == "Passo da 2ª ordem.")
                {
                    continue;
                }

                finished = true;
                break;
            }

            if (trigger.Segment < 0)
            {
                trigger.Yield();
                Record($"Escoamento da rótula ({Describe(trigger.Hinge)}).");
                continue;
            }

            if (trigger.Hinge.Interaction is not null)
            {
                Record($"Mudança de trecho do diagrama de interação ({Describe(trigger.Hinge)}).");
                continue;
            }

            trigger.Segment++;
            if (!trigger.AtDrop)
            {
                Record($"Mudança de trecho na rótula ({Describe(trigger.Hinge)}).");
                continue;
            }

            // Queda de resistência: descarga elástica da estrutura inteira até a rótula chegar ao novo esforço.
            Record($"Resistência máxima da rótula ({Describe(trigger.Hinge)}).");
            foreach (var s in states)
            {
                if (!ReferenceEquals(s, trigger))
                {
                    s.Unload();
                }
            }

            var dropTo = trigger.Sign * trigger.Hinge.Curve[trigger.Segment + 1].Force;
            var savedSegment = trigger.Segment + 1;
            trigger.Segment = -1;
            var elastic = Solve(model, pattern, states, options.SecondOrder ? Axials(model, parts.Select(p => (p.Item1, p.Item2))) : null);
            var rate = EndForce(elastic, trigger.Hinge);
            if (Math.Abs(rate) < 1e-14)
            {
                throw new InvalidOperationException("A rótula que perdeu resistência não responde ao carregamento: não há como descarregar a estrutura.").With("PUSHOVER_RECUO_IMPOSSIVEL");
            }

            var unload = (dropTo - trigger.Force) / rate;
            parts.Add((elastic, unload, none));
            lambda += unload;
            control += unload * Component(elastic.Displacement(options.ControlNode.Id), options.ControlComponent);
            foreach (var s in states)
            {
                s.Force += unload * EndForce(elastic, s.Hinge);
                s.Axial += unload * Axial(elastic, s.Hinge);
            }

            trigger.Segment = savedSegment;
            Record($"Queda de resistência da rótula ({Describe(trigger.Hinge)}): estrutura descarregada.");
        }

        // Parada pelo limite de eventos: a curva é parcial e o último passo diz isso (antes terminava sem aviso).
        if (!finished)
        {
            Record($"Limite de {options.MaxEvents} eventos atingido antes do deslocamento de controle ou do fator máximo: curva parcial (aumente MaxEvents).");
        }

        return steps;
    }

    /// <summary>Esforço normal de cada barra (meio do vão, tração positiva) somando as partes com os fatores.</summary>
    private static Dictionary<int, double> Axials(StructuralModel model, IEnumerable<(AnalysisResult Result, double Factor)> parts)
    {
        var list = parts.ToList();
        return model.Members.ToDictionary(m => m.Id, m => list.Sum(p => p.Factor * p.Result.AxialForceAt(m.Id, m.Length / 2)));
    }

    private static AnalysisResult Solve(StructuralModel model, LoadCase pattern, Track[] states, IReadOnlyDictionary<int, double>? axial = null)
    {
        var connections = new Dictionary<int, (EndConnection Start, EndConnection End)>();
        foreach (var group in states.Where(s => s.Segment >= 0).GroupBy(s => s.Hinge.Member))
        {
            var member = group.Key;
            var start = member.ConnectionAtStart.Stiffnesses.ToArray();
            var end = member.ConnectionAtEnd.Stiffnesses.ToArray();
            foreach (var s in group)
            {
                var target = s.Hinge.End == MemberEnd.Start ? start : end;
                target[(int)s.Hinge.Component] = s.TangentStiffness();
            }

            connections[member.Id] = (
                new EndConnection(start[0], start[1], start[2], start[3], start[4], start[5]),
                new EndConnection(end[0], end[1], end[2], end[3], end[4], end[5]));
        }

        return LinearStaticAnalysis.RunOnce(
            model, pattern, new LinearStaticAnalysis.SolveOptions { Connections = connections, AxialForces = axial }, out _);
    }

    private static double EndForce(AnalysisResult r, PlasticHinge hinge)
    {
        var e = r.MemberEnd(hinge.Member.Id);
        var values = new[] { e.FxI, e.FyI, e.FzI, e.MxI, e.MyI, e.MzI, e.FxJ, e.FyJ, e.FzJ, e.MxJ, e.MyJ, e.MzJ };
        return values[6 * (int)hinge.End + (int)hinge.Component];
    }

    /// <summary>Esforço normal da barra na extremidade da rótula (tração positiva).</summary>
    private static double Axial(AnalysisResult r, PlasticHinge hinge)
    {
        var e = r.MemberEnd(hinge.Member.Id);
        return hinge.End == MemberEnd.Start ? -e.FxI : e.FxJ;
    }

    /// <summary>
    /// Par de momentos unitário na rótula: +1 na barra, logo depois da ligação, e −1 no nó, em torno do eixo local
    /// da rótula.
    /// </summary>
    private static LoadCase UnitCouple(PlasticHinge hinge)
    {
        var m = hinge.Member;
        var y = hinge.Component == HingeComponent.MomentY;
        var axes = m.LocalAxes();
        var row = y ? 1 : 2;
        var node = hinge.End == MemberEnd.Start ? m.Start : m.End;
        return new LoadCase("par na rótula")
            .Add(new MemberPointMoment(m, y ? LoadDirection.LocalY : LoadDirection.LocalZ, 1.0, hinge.End == MemberEnd.Start ? 0.0 : m.Length))
            .Add(new NodalLoad(node, Mx: -axes[row, 0], My: -axes[row, 1], Mz: -axes[row, 2]));
    }

    private static double Jump(AnalysisResult r, PlasticHinge hinge) =>
        r.ConnectionJumps.TryGetValue(hinge.Member.Id, out var jump) ? jump[6 * (int)hinge.End + (int)hinge.Component] : 0.0;

    private static double Component(NodeDisplacement d, int component) =>
        new[] { d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz }[component];

    private static string Describe(PlasticHinge h) =>
        $"barra {h.Member.Id}, {(h.End == MemberEnd.Start ? "início" : "fim")}, {h.Component}";

    private static void Validate(PlasticHinge hinge)
    {
        var curve = hinge.Curve;
        if (curve.Count == 0 || curve[0].Deformation != 0 || curve[0].Force <= 0)
        {
            throw new ArgumentException("A curva da rótula precisa começar em deformação zero com esforço de escoamento positivo.");
        }

        if (hinge.Interaction is { } interaction)
        {
            if (hinge.Component is not (HingeComponent.MomentY or HingeComponent.MomentZ) || curve.Count != 1)
            {
                throw new NotSupportedException(
                    "A interação com o esforço normal vale para rótulas de momento fletor com curva de um ponto só (plástica perfeita).");
            }

            if (interaction.Count < 2 || interaction.Any(p => p.Factor < 0)
                || Enumerable.Range(1, interaction.Count - 1).Any(i => interaction[i].Axial <= interaction[i - 1].Axial))
            {
                throw new ArgumentException(
                    "O diagrama de interação precisa de pelo menos dois pontos, com esforço normal crescente e fatores não negativos.");
            }
        }

        for (var i = 1; i < curve.Count; i++)
        {
            var rising = curve[i].Deformation > curve[i - 1].Deformation;
            var drop = curve[i].Deformation == curve[i - 1].Deformation && curve[i].Force < curve[i - 1].Force;
            if (curve[i].Force <= 0 || !(rising || drop) || (rising && curve[i].Force < curve[i - 1].Force))
            {
                throw new NotSupportedException(
                    "Curva de rótula não aceita: a deformação precisa crescer com esforço constante ou crescente; perda de resistência só como queda brusca (dois pontos com a mesma deformação).");
            }
        }
    }

    /// <summary>Acompanhamento de uma rótula durante a análise.</summary>
    private sealed class Track
    {
        public Track(PlasticHinge hinge) => Hinge = hinge;

        public PlasticHinge Hinge { get; }

        /// <summary>−1 = rígida; i = em escoamento no trecho que começa no ponto i da curva.</summary>
        public int Segment { get; set; } = -1;

        /// <summary>Trecho a que a rótula volta quando escoar de novo.</summary>
        private int _resume;

        public double Sign { get; private set; } = 1;
        public double Force { get; set; }
        public double Plastic { get; private set; }
        public double ForceRate { get; set; }
        public double PlasticRate { get; set; }
        public double Axial { get; set; }
        public double AxialRate { get; set; }

        private IReadOnlyList<(double Axial, double Factor)>? Interaction => Hinge.Interaction;

        /// <summary>Rótula rígida com esforço acima do escoamento (o da curva, corrigido pelo diagrama de interação).</summary>
        public bool BeyondYield() => Math.Abs(Force) > Curve[0].Force * InteractionFactor(Axial) * (1 + 1e-9);

        /// <summary>Fator do diagrama de interação para o esforço normal dado (1 sem interação).</summary>
        private double InteractionFactor(double axial)
        {
            if (Interaction is not { } d)
            {
                return 1.0;
            }

            if (axial <= d[0].Axial)
            {
                return d[0].Factor;
            }

            for (var i = 1; i < d.Count; i++)
            {
                if (axial <= d[i].Axial)
                {
                    return d[i - 1].Factor + (d[i].Factor - d[i - 1].Factor) * (axial - d[i - 1].Axial) / (d[i].Axial - d[i - 1].Axial);
                }
            }

            return d[^1].Factor;
        }

        private double AxialTolerance => 1e-9 * Math.Max(Math.Abs(Interaction![0].Axial), Math.Abs(Interaction[^1].Axial));

        /// <summary>
        /// Inclinação do diagrama de interação no esforço normal atual; num vértice, a do lado para onde N caminha.
        /// </summary>
        public double InteractionSlope(double axialRate)
        {
            var d = Interaction!;
            var probe = Axial + Math.Sign(axialRate) * 10 * AxialTolerance;
            if (probe <= d[0].Axial || probe >= d[^1].Axial)
            {
                return 0.0;
            }

            for (var i = 1; i < d.Count; i++)
            {
                if (probe <= d[i].Axial)
                {
                    return (d[i].Factor - d[i - 1].Factor) / (d[i].Axial - d[i - 1].Axial);
                }
            }

            return 0.0;
        }

        /// <summary>Avanço até o esforço normal chegar ao próximo vértice do diagrama, no sentido em que caminha.</summary>
        private double NextVertex()
        {
            var best = double.PositiveInfinity;
            if (AxialRate == 0)
            {
                return best;
            }

            foreach (var (axial, _) in Interaction!)
            {
                var t = (axial - Axial) / AxialRate;
                if (t > 1e-9 && Math.Abs(axial - Axial) > 10 * AxialTolerance && t < best)
                {
                    best = t;
                }
            }

            return best;
        }

        /// <summary>
        /// Avanço até a rótula rígida com interação chegar ao diagrama: |M + t·Ṁ| = M0·f(N + t·Ṅ), trecho a trecho.
        /// </summary>
        private double NextYieldWithInteraction()
        {
            var m0 = Curve[0].Force;
            var strength = m0 * InteractionFactor(Axial);
            var slopeNow = InteractionSlope(AxialRate);
            var outward = Math.Sign(Force) * ForceRate - m0 * slopeNow * AxialRate;
            if (Math.Abs(Force) >= strength * (1 - 1e-12) && outward > 0)
            {
                return 0.0;
            }

            // Instantes em que N cruza os vértices dividem o avanço em trechos de f linear.
            var cuts = new List<double> { 0.0 };
            if (AxialRate != 0)
            {
                cuts.AddRange(Interaction!.Select(p => (p.Axial - Axial) / AxialRate).Where(t => t > 0).OrderBy(t => t));
            }

            cuts.Add(double.PositiveInfinity);
            for (var i = 0; i + 1 < cuts.Count; i++)
            {
                double t0 = cuts[i], t1 = cuts[i + 1];
                var middle = double.IsInfinity(t1) ? t0 + 1 : (t0 + t1) / 2;
                var n0 = Axial + t0 * AxialRate;
                var f0 = m0 * InteractionFactor(n0);
                var beta = m0 * (InteractionFactor(Axial + middle * AxialRate) - InteractionFactor(n0)) / (middle - t0);
                // Resistência no trecho: f0 + beta·(t − t0).
                var best = double.PositiveInfinity;
                foreach (var sign in new[] { 1.0, -1.0 })
                {
                    var denominator = ForceRate - sign * beta;
                    if (denominator == 0)
                    {
                        continue;
                    }

                    var t = (sign * (f0 - beta * t0) - Force) / denominator;
                    if (t > 1e-12 && t >= t0 * (1 - 1e-12) && t <= t1 * (1 + 1e-12) && t < best)
                    {
                        best = t;
                    }
                }

                if (!double.IsInfinity(best))
                {
                    return best;
                }
            }

            return double.PositiveInfinity;
        }

        private IReadOnlyList<(double Deformation, double Force)> Curve => Hinge.Curve;

        public bool AtDrop =>
            Segment + 1 < Curve.Count && Curve[Segment + 1].Deformation == Curve[Segment].Deformation;

        /// <summary>Esforço da curva para a deformação plástica atual.</summary>
        private double Strength()
        {
            var p = Math.Abs(Plastic);
            var i = Math.Min(_resume, Curve.Count - 1);
            if (i + 1 >= Curve.Count || Curve[i + 1].Deformation == Curve[i].Deformation)
            {
                return Curve[i].Force;
            }

            var t = (p - Curve[i].Deformation) / (Curve[i + 1].Deformation - Curve[i].Deformation);
            return Curve[i].Force + Math.Clamp(t, 0, 1) * (Curve[i + 1].Force - Curve[i].Force);
        }

        public double TangentStiffness()
        {
            var slope = 0.0;
            if (Segment + 1 < Curve.Count)
            {
                slope = (Curve[Segment + 1].Force - Curve[Segment].Force)
                    / (Curve[Segment + 1].Deformation - Curve[Segment].Deformation);
            }

            if (slope > 0)
            {
                return slope;
            }

            // Patamar: rigidez desprezível em vez de nula, para o sistema continuar resolvível quando a rótula
            // transforma a estrutura em mecanismo.
            var m = Hinge.Member;
            var moment = Hinge.Component >= HingeComponent.Torsion;
            var reference = moment
                ? m.Material.ElasticModulus * Math.Max(m.Section.InertiaY, m.Section.InertiaZ) / m.Length
                : m.Material.ElasticModulus * m.Section.Area / m.Length;
            return 1e-9 * reference;
        }

        /// <summary>Avanço do fator de carga até o próximo evento desta rótula (infinito se não houver).</summary>
        public double NextEvent()
        {
            if (Segment < 0 && Interaction is not null)
            {
                return NextYieldWithInteraction();
            }

            if (Segment >= 0 && Interaction is not null)
            {
                return NextVertex();
            }

            if (Segment < 0)
            {
                if (ForceRate == 0)
                {
                    return double.PositiveInfinity;
                }

                var strength = Strength();
                var toPositive = (strength - Force) / ForceRate;
                var toNegative = (-strength - Force) / ForceRate;
                var best = double.PositiveInfinity;
                foreach (var candidate in new[] { toPositive, toNegative })
                {
                    if (candidate > 1e-12 && candidate < best)
                    {
                        best = candidate;
                    }
                }

                // Já no limite e carregando para fora: escoa agora.
                if (Math.Abs(Force) >= strength * (1 - 1e-12) && Force * ForceRate > 0)
                {
                    best = 0;
                }

                return best;
            }

            if (Segment + 1 >= Curve.Count)
            {
                return double.PositiveInfinity;
            }

            var rate = Sign * PlasticRate;
            if (rate <= 0)
            {
                return double.PositiveInfinity;
            }

            return Math.Max(0, (Curve[Segment + 1].Deformation - Math.Abs(Plastic)) / rate);
        }

        public void Advance(double step)
        {
            Force += step * ForceRate;
            Axial += step * AxialRate;
            if (Segment >= 0)
            {
                Plastic += step * PlasticRate;
            }
        }

        public void Yield()
        {
            Sign = Math.Sign(Force);
            Segment = _resume;
        }

        public void Unload()
        {
            if (Segment >= 0)
            {
                _resume = Segment;
                Segment = -1;
            }
        }
    }
}
