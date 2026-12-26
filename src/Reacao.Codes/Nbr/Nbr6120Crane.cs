using Reacao.Core.Model;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Ponte rolante sobre dois caminhos de rolamento, para montar as posições (NBR 6120:2019, Anexo C). Cargas em kN,
/// distâncias em m.
/// </summary>
/// <param name="WheelOffsets">Posição de cada roda de um lado, medida a partir da primeira, ao longo do caminho.</param>
/// <param name="MaxWheelLoad">Carga máxima por roda, do lado do trole, sem impacto.</param>
/// <param name="MinWheelLoad">Carga por roda do lado oposto ao trole (mínima concomitante), sem impacto.</param>
/// <param name="Impact">Acréscimo de impacto vertical (C.1, <see cref="Nbr6120Annexes.CraneVerticalImpact"/>); 0 para pilares e fundações.</param>
/// <param name="TransversePerSide">Força transversal por lado (C.2, <see cref="Nbr6120Annexes.CraneTransverseForce"/>), repartida entre as rodas.</param>
/// <param name="LongitudinalPerSide">Força longitudinal por lado (C.2, <see cref="Nbr6120Annexes.CraneLongitudinalForce"/>), repartida entre as rodas; 0 para não gerar.</param>
public sealed record CraneWheels(
    IReadOnlyList<double> WheelOffsets, double MaxWheelLoad, double MinWheelLoad, double Impact = 0,
    double TransversePerSide = 0, double LongitudinalPerSide = 0);

/// <summary>
/// Posições de ponte rolante (NBR 6120:2019, Anexo C): cria um caso de carga por posição da ponte, por lado do trole e
/// por sentido das forças horizontais, e reúne todos num grupo de casos alternativos. As combinações da NBR 8681 tomam
/// uma posição de cada vez, e a envoltória das combinações é a envoltória da ponte.
/// </summary>
public static class Nbr6120Crane
{
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>
    /// Monta as posições ao longo dos dois caminhos de rolamento, a cada <paramref name="step"/>, com todas as rodas
    /// dentro do caminho. Cargas verticais para baixo (−Z), a transversal no plano horizontal, perpendicular ao caminho,
    /// e a longitudinal ao longo dele.
    /// </summary>
    /// <param name="model">Modelo, que recebe os casos e o grupo.</param>
    /// <param name="runwayA">Barras do primeiro caminho, em sequência e alinhadas.</param>
    /// <param name="runwayB">Barras do segundo caminho, paralelo ao primeiro, no mesmo sentido.</param>
    /// <param name="crane">Rodas e forças da ponte.</param>
    /// <param name="step">Passo entre posições (m).</param>
    /// <param name="name">Prefixo dos nomes dos casos e nome do grupo.</param>
    /// <returns>O grupo de casos alternativos.</returns>
    public static LoadGroup AddPositions(StructuralModel model, IReadOnlyList<Member> runwayA, IReadOnlyList<Member> runwayB, CraneWheels crane, double step, string name = "Ponte")
    {
        Nbr8800.Positive(step);
        return AddPositions(model, runwayA, runwayB, crane, travel =>
        {
            var positions = new List<double>();
            for (var s = 0.0; s <= travel + 1e-9; s += step)
                positions.Add(Math.Min(s, travel));
            if (travel - positions[^1] > 1e-9)
                positions.Add(travel);
            var supports = Supports(runwayA);
            return positions.SelectMany(x => OffSupports(x, supports, crane.WheelOffsets, travel)).Distinct().Order().ToList();
        }, name);
    }

    /// <summary>
    /// Afastamento da roda ao apoio, m. Em cima do apoio a carga vai direto para ele e não corta a viga: a cortante máxima é
    /// a da roda logo ao lado.
    /// </summary>
    private const double Beside = 0.01;

    // A posição com roda sobre apoio vira a de roda logo ao lado: a primeira roda depois do apoio, a última antes (as outras
    // ficam no vão), e as do meio dos dois lados.
    private static IEnumerable<double> OffSupports(double x, IReadOnlyList<double> supports, IReadOnlyList<double> offsets, double travel)
    {
        var on = Enumerable.Range(0, offsets.Count).Where(i => supports.Any(s => Math.Abs(x + offsets[i] - s) < 1e-6)).ToList();
        if (on.Count == 0)
            yield return x;
        if (on.Any(i => i < offsets.Count - 1 || i == 0))
            yield return Math.Round(Math.Min(x + Beside, travel), 9);
        if (on.Any(i => i > 0 || offsets.Count == 1))
            yield return Math.Round(Math.Max(x - Beside, 0), 9);
    }

    private static List<double> Supports(IReadOnlyList<Member> runway)
    {
        ArgumentNullException.ThrowIfNull(runway);
        var supports = new List<double> { 0 };
        foreach (var m in runway)
            supports.Add(supports[^1] + m.Length);
        return supports;
    }

    /// <summary>
    /// Monta só as posições críticas da ponte (<see cref="CriticalPositions"/>); os apoios são as pontas das barras do
    /// primeiro caminho. Poucas posições mantêm as combinações da NBR 8681 abaixo do limite, ao contrário de um passo fino.
    /// </summary>
    public static LoadGroup AddCriticalPositions(StructuralModel model, IReadOnlyList<Member> runwayA, IReadOnlyList<Member> runwayB, CraneWheels crane,
        string name = "Ponte")
    {
        var supports = Supports(runwayA);
        return AddPositions(model, runwayA, runwayB, crane, travel => CriticalPositions(supports, crane.WheelOffsets, travel), name);
    }

    /// <summary>
    /// Posições críticas da primeira roda (m, de 0 a <paramref name="travel"/>, sem repetir), com as vigas biapoiadas e as
    /// rodas de carga igual: as que dão o maior momento e a maior cortante em cada ponta de cada vão e a maior reação de cada
    /// apoio. As candidatas são cada roda logo ao lado de cada apoio e, para cada grupo de rodas seguidas, o meio do vão a
    /// meia distância entre uma roda e a resultante do grupo (teorema de Barré; com rodas afastadas só parte delas cabe no
    /// vão, e o grupo que governa pode ser uma roda só).
    /// </summary>
    public static IReadOnlyList<double> CriticalPositions(IReadOnlyList<double> supports, IReadOnlyList<double> wheelOffsets, double travel)
    {
        var candidates = new List<double>();
        foreach (var s in supports)
            foreach (var off in wheelOffsets)
                candidates.AddRange([s - off + Beside, s - off - Beside]);
        foreach (var (s0, s1) in supports.Zip(supports.Skip(1)))
            for (var i = 0; i < wheelOffsets.Count; i++)
                for (var j = i + 1; j <= wheelOffsets.Count; j++)
                {
                    var group = wheelOffsets.Skip(i).Take(j - i).ToList();
                    candidates.AddRange(group.Select(off => (s0 + s1) / 2 - (group.Average() + off) / 2));
                }

        var positions = candidates.Where(x => x >= -2 * Beside && x <= travel + 2 * Beside).Select(x => Math.Round(Math.Clamp(x, 0, travel), 9))
            .Order().Aggregate(new List<double>(), (list, x) => { if (list.Count == 0 || x - list[^1] > 1e-3) list.Add(x); return list; });
        var effects = positions.Select(x => Effects(x, supports, wheelOffsets)).ToList();
        var largest = Enumerable.Range(0, effects[0].Length).Select(k => effects.Max(e => e[k])).ToList();
        bool Reaches(int p, int k, double slack = 1e-6) => largest[k] > 0 && effects[p][k] >= largest[k] * (1 - slack);
        // Todas as posições de maior momento e cortante; para a reação, só o apoio que nenhuma delas já leva ao máximo, a
        // menos de 0,5% (a roda de um lado ou do outro do apoio muda a reação em 1 cm sobre o vão).
        var spans = supports.Count - 1;
        var kept = Enumerable.Range(0, positions.Count).Where(p => Enumerable.Range(0, 3 * spans).Any(k => Reaches(p, k))).ToHashSet();
        foreach (var k in Enumerable.Range(3 * spans, supports.Count).Where(k => largest[k] > 0 && !kept.Any(p => Reaches(p, k, 0.005))))
            kept.Add(Enumerable.Range(0, positions.Count).First(p => Reaches(p, k)));
        return kept.Order().Select(p => positions[p]).ToList();
    }

    // Momento, cortante nas duas pontas de cada vão e reação de cada apoio, com rodas de carga 1 e vigas biapoiadas.
    private static double[] Effects(double x, IReadOnlyList<double> supports, IReadOnlyList<double> wheelOffsets)
    {
        var spans = supports.Count - 1;
        var effects = new double[3 * spans + supports.Count];
        for (var i = 0; i < spans; i++)
        {
            var l = supports[i + 1] - supports[i];
            var on = wheelOffsets.Select(off => x + off - supports[i]).Where(a => a > 1e-6 && a < l - 1e-6).ToList();
            var (left, right) = (on.Sum(a => (l - a) / l), on.Sum(a => a / l));
            effects[3 * i] = on.Select(a => left * a - on.Where(b => b < a).Sum(b => a - b)).DefaultIfEmpty(0).Max();
            (effects[3 * i + 1], effects[3 * i + 2]) = (left, right);
            effects[3 * spans + i] += left;
            effects[3 * spans + i + 1] += right;
        }

        return effects;
    }

    private static LoadGroup AddPositions(StructuralModel model, IReadOnlyList<Member> runwayA, IReadOnlyList<Member> runwayB, CraneWheels crane,
        Func<double, IReadOnlyList<double>> positionsFor, string name)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(crane);
        if (crane.WheelOffsets.Count == 0 || crane.WheelOffsets[0] != 0 || crane.WheelOffsets.Zip(crane.WheelOffsets.Skip(1)).Any(p => p.Second <= p.First))
            throw new ArgumentException("As rodas começam em 0 e seguem em ordem crescente.", nameof(crane));
        if (crane.MaxWheelLoad < 0 || crane.MinWheelLoad < 0 || crane.Impact < 0 || crane.TransversePerSide < 0 || crane.LongitudinalPerSide < 0)
            throw new ArgumentException("Cargas e impacto não podem ser negativos.", nameof(crane));
        var a = Chain(runwayA);
        var b = Chain(runwayB);
        if (Math.Abs(a.Length - b.Length) > 1e-6 || Math.Abs(a.Ux * b.Ux + a.Uy * b.Uy - 1) > 1e-6)
            throw new ArgumentException("Os dois caminhos precisam ser paralelos, de mesmo comprimento e no mesmo sentido.");
        var travel = a.Length - crane.WheelOffsets[^1];
        if (travel < -1e-9)
            throw new ArgumentException("A ponte não cabe no caminho de rolamento.");

        var positions = positionsFor(Math.Max(0, travel));

        var n = crane.WheelOffsets.Count;
        var factor = 1 + crane.Impact;
        var senses = crane.TransversePerSide > 0 || crane.LongitudinalPerSide > 0 ? new[] { 1, -1 } : new[] { 1 };
        var cases = new List<LoadCase>();
        foreach (var x in positions)
        {
            foreach (var trolleyOnA in new[] { true, false })
            {
                foreach (var sense in senses)
                {
                    var side = trolleyOnA ? "A" : "B";
                    var label = senses.Length == 1 ? "" : sense > 0 ? ", H+" : ", H−";
                    var lc = new LoadCase($"{name} x = {x:0.###} m, trole em {side}{label}")
                    {
                        Nature = LoadNature.Variable,
                        // Quem assina precisa ver as cargas adotadas (Anexo C da NBR 6120): rodas, impacto e forças horizontais.
                        Description = string.Create(PtBr, $"Ponte rolante (NBR 6120, Anexo C): {n} rodas por lado, {crane.MaxWheelLoad:0.##} kN por roda no lado do trole e {crane.MinWheelLoad:0.##} kN no outro, mais o impacto de {crane.Impact * 100:0.#}% nas rodas; transversal {crane.TransversePerSide:0.##} kN e longitudinal {crane.LongitudinalPerSide:0.##} kN por lado."),
                    };
                    foreach (var (chain, max) in new[] { (a, trolleyOnA), (b, !trolleyOnA) })
                    {
                        var v = factor * (max ? crane.MaxWheelLoad : crane.MinWheelLoad);
                        // Transversal perpendicular ao caminho no plano horizontal; longitudinal ao longo dele.
                        var ht = sense * crane.TransversePerSide / n;
                        var hl = sense * crane.LongitudinalPerSide / n;
                        foreach (var off in crane.WheelOffsets)
                        {
                            var (member, at) = chain.Locate(x + off);
                            Add(lc, member, LoadDirection.GlobalZ, -v, at);
                            Add(lc, member, LoadDirection.GlobalX, -ht * chain.Uy + hl * chain.Ux, at);
                            Add(lc, member, LoadDirection.GlobalY, ht * chain.Ux + hl * chain.Uy, at);
                        }
                    }

                    model.AddLoadCase(lc);
                    cases.Add(lc);
                }
            }
        }

        return model.AddLoadGroup(name, LoadGroupRelation.Alternative, cases.ToArray());
    }

    private static void Add(LoadCase lc, Member member, LoadDirection d, double value, double at)
    {
        if (Math.Abs(value) > 1e-12)
            lc.Add(new MemberPointLoad(member, d, value, at));
    }

    private sealed record RunwayChain(IReadOnlyList<Member> Members, double Length, double Ux, double Uy)
    {
        public (Member Member, double At) Locate(double s)
        {
            foreach (var m in Members)
            {
                if (s <= m.Length + 1e-9)
                    return (m, Math.Clamp(s, 0, m.Length));
                s -= m.Length;
            }

            return (Members[^1], Members[^1].Length);
        }
    }

    /// <summary>Confere que as barras formam um caminho reto e horizontal, ligadas em sequência e no mesmo sentido.</summary>
    private static RunwayChain Chain(IReadOnlyList<Member> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        if (members.Count == 0)
            throw new ArgumentException("O caminho de rolamento precisa de barras.");
        var first = members[0];
        var len = first.Length;
        double ux = (first.End.X - first.Start.X) / len, uy = (first.End.Y - first.Start.Y) / len;
        for (var i = 0; i < members.Count; i++)
        {
            var m = members[i];
            var l = m.Length;
            if (Math.Abs(m.End.Z - m.Start.Z) > 1e-6 || Math.Abs((m.End.X - m.Start.X) / l - ux) > 1e-6 || Math.Abs((m.End.Y - m.Start.Y) / l - uy) > 1e-6)
                throw new ArgumentException($"A barra {m.Id} não está alinhada nem horizontal no caminho de rolamento.");
            if (i > 0 && members[i - 1].End.Id != m.Start.Id)
                throw new ArgumentException($"A barra {m.Id} não continua a barra {members[i - 1].Id} no caminho de rolamento.");
        }

        return new RunwayChain(members, members.Sum(m => m.Length), ux, uy);
    }
}
