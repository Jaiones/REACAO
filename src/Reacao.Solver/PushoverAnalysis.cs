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
    Member Member, MemberEnd End, HingeComponent Component, IReadOnlyList<(double Deformation, double Force)> Curve);

/// <summary>Opções da análise estática não linear com rótulas.</summary>
public sealed record PushoverOptions
{
    /// <summary>Nó cujo deslocamento controla a análise.</summary>
    public required Node ControlNode { get; init; }

    /// <summary>Componente do deslocamento de controle: 0 a 5 = Ux, Uy, Uz, Rx, Ry, Rz.</summary>
    public required int ControlComponent { get; init; }

    /// <summary>Deslocamento de controle em que a análise para (com sinal).</summary>
    public required double TargetDisplacement { get; init; }

    /// <summary>Limite do fator de carga.</summary>
    public double MaxLoadFactor { get; init; } = double.PositiveInfinity;

    public int MaxEvents { get; init; } = 500;
}

/// <summary>Estado de uma rótula: esforço atual e deformação plástica acumulada (com sinal).</summary>
public sealed record HingeState(PlasticHinge Hinge, double Force, double PlasticDeformation, bool Yielding);

/// <summary>Estado da estrutura num evento da análise (escoamento, fim de trecho, queda de resistência, parada).</summary>
public sealed record PushoverStep(
    string Event, double LoadFactor, double ControlDisplacement, CombinedResult State, IReadOnlyList<HingeState> Hinges);

/// <summary>
/// Análise estática não linear com rótulas plásticas, evento a evento: entre dois eventos a estrutura é linear, com
/// cada rótula em escoamento trocada por uma mola de rigidez igual à inclinação da sua curva. Numa queda brusca de
/// resistência a estrutura inteira descarrega elasticamente até a rótula chegar ao novo esforço (o método
/// "unload entire structure" do SAP2000), guardando as deformações plásticas. Deslocamentos pequenos, carregamento
/// monotônico. Referências: Hibbeler, Análise das Estruturas (método da rigidez com ligações); cálculo manual do
/// Exemplo 1-026 do manual de verificação do SAP2000 (carga unitária, Cook e Young, 1985, p. 244).
/// </summary>
public static class PushoverAnalysis
{
    public static IReadOnlyList<PushoverStep> Run(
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
        var direction = Math.Sign(options.TargetDisplacement);

        void Record(string what) => steps.Add(new PushoverStep(
            what,
            lambda,
            control,
            new CombinedResult(pattern.Name, parts.ToList(), none, Array.Empty<string>()),
            states.Select(s => new HingeState(s.Hinge, s.Force, s.Plastic, s.Segment >= 0)).ToList()));

        for (var iteration = 0; iteration < options.MaxEvents; iteration++)
        {
            var increment = Solve(model, pattern, states);
            var controlRate = Component(increment.Displacement(options.ControlNode.Id), options.ControlComponent);
            foreach (var s in states)
            {
                s.ForceRate = EndForce(increment, s.Hinge);
                s.PlasticRate = s.Segment >= 0 ? -Jump(increment, s.Hinge) : 0.0;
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
                break;
            }

            // Menor avanço do fator de carga até o próximo evento.
            var step = (options.TargetDisplacement - control) / controlRate;
            var what = "Deslocamento de controle atingido.";
            Track? trigger = null;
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
            lambda += step;
            control += step * controlRate;
            foreach (var s in states)
            {
                s.Advance(step);
            }

            if (trigger is null)
            {
                Record(what);
                break;
            }

            if (trigger.Segment < 0)
            {
                trigger.Yield();
                Record($"Escoamento da rótula ({Describe(trigger.Hinge)}).");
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
            var elastic = Solve(model, pattern, states);
            var rate = EndForce(elastic, trigger.Hinge);
            if (Math.Abs(rate) < 1e-14)
            {
                throw new InvalidOperationException("A rótula que perdeu resistência não responde ao carregamento: não há como descarregar a estrutura.");
            }

            var unload = (dropTo - trigger.Force) / rate;
            parts.Add((elastic, unload, none));
            lambda += unload;
            control += unload * Component(elastic.Displacement(options.ControlNode.Id), options.ControlComponent);
            foreach (var s in states)
            {
                s.Force += unload * EndForce(elastic, s.Hinge);
            }

            trigger.Segment = savedSegment;
            Record($"Queda de resistência da rótula ({Describe(trigger.Hinge)}): estrutura descarregada.");
        }

        return steps;
    }

    private static AnalysisResult Solve(StructuralModel model, LoadCase pattern, Track[] states)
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
            model, pattern, new LinearStaticAnalysis.SolveOptions { Connections = connections }, out _);
    }

    private static double EndForce(AnalysisResult r, PlasticHinge hinge)
    {
        var e = r.MemberEnd(hinge.Member.Id);
        var values = new[] { e.FxI, e.FyI, e.FzI, e.MxI, e.MyI, e.MzI, e.FxJ, e.FyJ, e.FzJ, e.MxJ, e.MyJ, e.MzJ };
        return values[6 * (int)hinge.End + (int)hinge.Component];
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
