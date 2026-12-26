using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Veículo (trem-tipo): eixos concentrados com distâncias fixas, carga distribuída de faixa e carga concentrada
/// que acompanha a carga de faixa. Forças positivas para baixo.
/// </summary>
public sealed record Vehicle(string Name)
{
    /// <summary>Eixos: distância atrás do eixo dianteiro e carga.</summary>
    public IReadOnlyList<(double Distance, double Load)> Axles { get; init; } = Array.Empty<(double, double)>();

    /// <summary>Carga distribuída por comprimento, aplicada só nos trechos desfavoráveis.</summary>
    public double UniformLoad { get; init; }

    /// <summary>Carga concentrada colocada na posição mais desfavorável.</summary>
    public double FloatingLoad { get; init; }

    /// <summary>Valor da carga concentrada quando a grandeza é um momento fletor (se diferente).</summary>
    public double? FloatingLoadForMoment { get; init; }
}

/// <summary>
/// Veículo sobre um tabuleiro de cascas: rodas com posição em planta em relação ao ponto de referência (distância
/// atrás da frente e afastamento lateral, positivo à esquerda do sentido de marcha) e carga por área de multidão.
/// Forças positivas para baixo.
/// </summary>
public sealed record SurfaceVehicle(string Name, IReadOnlyList<(double Behind, double Left, double Load)> Wheels)
{
    /// <summary>Carga distribuída por área, aplicada só nas regiões desfavoráveis do tabuleiro.</summary>
    public double UniformLoad { get; init; }
}

/// <summary>
/// Superfície de influência de uma grandeza num tabuleiro de cascas: valor produzido por uma carga unitária para
/// baixo em cada nó, interpolado dentro dos elementos pelas funções de forma.
/// </summary>
public sealed class InfluenceSurface
{
    private readonly IReadOnlyDictionary<int, double> _values;
    private readonly List<(ShellElement Shell, IShellMatrices Matrices, double[] Min, double[] Max)> _shells;

    internal InfluenceSurface(IReadOnlyDictionary<int, double> values, IEnumerable<ShellElement> shells)
    {
        _values = values;
        _shells = shells.Select(s =>
        {
            IShellMatrices matrices = s.IsTriangle ? new TriangleShellMatrices(s) : new ShellMatrices(s);
            var min = new[] { s.Nodes.Min(n => n.X), s.Nodes.Min(n => n.Y), s.Nodes.Min(n => n.Z) };
            var max = new[] { s.Nodes.Max(n => n.X), s.Nodes.Max(n => n.Y), s.Nodes.Max(n => n.Z) };
            return (s, matrices, min, max);
        }).ToList();
    }

    /// <summary>
    /// Integrais da parte positiva e da negativa da superfície num elemento. Sem troca de sinal, área × média (exato no
    /// triângulo e no paralelogramo). Com troca de sinal: no triângulo, a parte positiva do campo linear é exata
    /// (recorte pela reta de valor nulo); no quadrilátero, subdivisão em 16 × 16 células, cada uma em dois triângulos
    /// recortados do mesmo modo. Antes, a média das partes truncadas nos nós superestimava as duas áreas.
    /// </summary>
    internal static (double Positive, double Negative) SignedIntegrals(ShellElement shell, double[] v)
    {
        if (v.All(x => x >= 0) || v.All(x => x <= 0))
        {
            var total = shell.Area * v.Average();
            return total >= 0 ? (total, 0) : (0, total);
        }

        var p = shell.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToArray();
        if (shell.IsTriangle)
        {
            return Triangle(p[0], p[1], p[2], v[0], v[1], v[2]);
        }

        const int k = 16;
        double positive = 0, negative = 0;
        (Vector3 X, double V) At(double a, double b)
        {
            double[] w = { (1 - a) * (1 - b), a * (1 - b), a * b, (1 - a) * b };
            var x = p[0] * w[0] + p[1] * w[1] + p[2] * w[2] + p[3] * w[3];
            return (x, v[0] * w[0] + v[1] * w[1] + v[2] * w[2] + v[3] * w[3]);
        }

        for (var i = 0; i < k; i++)
        {
            for (var j = 0; j < k; j++)
            {
                var c00 = At((double)i / k, (double)j / k);
                var c10 = At((double)(i + 1) / k, (double)j / k);
                var c11 = At((double)(i + 1) / k, (double)(j + 1) / k);
                var c01 = At((double)i / k, (double)(j + 1) / k);
                var (p1, n1) = Triangle(c00.X, c10.X, c11.X, c00.V, c10.V, c11.V);
                var (p2, n2) = Triangle(c00.X, c11.X, c01.X, c00.V, c11.V, c01.V);
                positive += p1 + p2;
                negative += n1 + n2;
            }
        }

        return (positive, negative);
    }

    /// <summary>Partes positiva e negativa da integral de um campo linear num triângulo (exato).</summary>
    internal static (double Positive, double Negative) Triangle(Vector3 a, Vector3 b, Vector3 c, double va, double vb, double vc)
    {
        var area = Vector3.Cross(b - a, c - a).Length / 2;
        var total = area * (va + vb + vc) / 3;

        // Parte do sinal minoritário: um vértice isolado (valor s) e os outros dois (u, w) do outro lado; a região
        // dele é o triângulo de lados s/(s − u) e s/(s − w), com integral área·t1·t2·s/3.
        static double Lone(double s, double u, double w, double area) => area * (s / (s - u)) * (s / (s - w)) * s / 3;
        var values = new[] { va, vb, vc };
        var positiveCount = values.Count(x => x > 0);
        var negativeCount = values.Count(x => x < 0);
        if (negativeCount == 0)
        {
            return (total, 0);
        }

        if (positiveCount == 0)
        {
            return (0, total);
        }

        // Um vértice de um sinal e os outros dois do outro (ou zero).
        var lone = positiveCount == 1 ? Array.FindIndex(values, x => x > 0) : Array.FindIndex(values, x => x < 0);
        var s = values[lone];
        var u = values[(lone + 1) % 3];
        var w = values[(lone + 2) % 3];
        var part = Lone(s, u, w, area);
        return positiveCount == 1 ? (part, total - part) : (total - part, part);
    }

    /// <summary>Ordenada em cada nó do tabuleiro.</summary>
    public IReadOnlyDictionary<int, double> NodeValues => _values;

    /// <summary>Ordenada num ponto (projetado no elemento que o contém); zero fora do tabuleiro.</summary>
    public double At(Vector3 point)
    {
        var p = new[] { point.X, point.Y, point.Z };
        double[] unit = { 0, 0, 1 };
        foreach (var (shell, matrices, min, max) in _shells)
        {
            const double margin = 1e-6;
            if (p[0] < min[0] - margin || p[0] > max[0] + margin || p[1] < min[1] - margin || p[1] > max[1] + margin)
            {
                continue;
            }

            var weights = matrices.PointLoad(p, unit);
            if (weights is null)
            {
                continue;
            }

            var value = 0.0;
            for (var i = 0; i < shell.Nodes.Count; i++)
            {
                value += weights[6 * i + 2] * _values[shell.Nodes[i].Id];
            }

            return value;
        }

        return 0.0;
    }

    /// <summary>
    /// Maior e menor valor da grandeza com o veículo percorrendo a reta de <paramref name="start"/> a
    /// <paramref name="end"/> (ponto de referência na frente do veículo), nos dois sentidos e em cada afastamento
    /// lateral da lista (posições da faixa no tabuleiro). A carga distribuída entra onde a superfície tem o sinal
    /// desfavorável.
    /// </summary>
    public (double Max, double Min) Extremes(
        SurfaceVehicle vehicle, Vector3 start, Vector3 end, double step, IReadOnlyList<double>? lateralOffsets = null)
    {
        double max = 0, min = 0;
        if (vehicle.Wheels.Count > 0)
        {
            var axis = end - start;
            var length = axis.Length;
            var forward = axis.Normalized();
            var left = Vector3.Cross(new Vector3(0, 0, 1), forward).Normalized();
            var reach = vehicle.Wheels.Max(w => w.Behind);
            var count = (int)Math.Ceiling((length + reach) / step);
            double wheelMax = double.NegativeInfinity, wheelMin = double.PositiveInfinity;
            foreach (var offset in lateralOffsets ?? new[] { 0.0 })
            {
                for (var i = 0; i <= count; i++)
                {
                    double one = 0, other = 0;
                    foreach (var (behind, side, load) in vehicle.Wheels)
                    {
                        // Sentido de ida e sentido de volta (o veículo gira 180°: frente e esquerda trocam de lado).
                        one += load * At(start + forward * (i * step - behind) + left * (offset + side));
                        other += load * At(end - forward * (i * step - behind) + left * (offset - side));
                    }

                    wheelMax = Math.Max(wheelMax, Math.Max(one, other));
                    wheelMin = Math.Min(wheelMin, Math.Min(one, other));
                }
            }

            max += Math.Max(wheelMax, 0);
            min += Math.Min(wheelMin, 0);
        }

        if (vehicle.UniformLoad != 0)
        {
            double positive = 0, negative = 0;
            foreach (var (shell, _, _, _) in _shells)
            {
                var (p, n) = SignedIntegrals(shell, shell.Nodes.Select(x => _values[x.Id]).ToArray());
                positive += p;
                negative += n;
            }

            max += vehicle.UniformLoad * positive;
            min += vehicle.UniformLoad * negative;
        }

        return (max, min);
    }
}

/// <summary>
/// Linha de influência de uma grandeza: valor produzido por uma carga unitária para baixo em cada estação da faixa.
/// Uma estação repetida guarda os dois lados de um salto (carga no fim de uma barra e no início da seguinte).
/// </summary>
public sealed record InfluenceLine(IReadOnlyList<double> Stations, IReadOnlyList<double> Values)
{
    /// <summary>Valor na posição s (interpolação linear; zero fora da faixa; no salto, o valor da esquerda).</summary>
    public double At(double s) => At(AsArray(Stations), AsArray(Values), s, right: false);

    // O percurso do veículo lê a linha dezenas de milhões de vezes: pela interface da lista custava o dobro.
    private static double[] AsArray(IReadOnlyList<double> list) => list as double[] ?? [.. list];

    /// <summary>Valor na posição s; <paramref name="right"/> pega o lado direito do salto numa estação repetida.</summary>
    private static double At(double[] stations, double[] values, double s, bool right)
    {
        if (s < stations[0] || s > stations[^1])
        {
            return 0.0;
        }

        if (s <= stations[0])
        {
            return values[0];
        }

        // Primeira estação ≥ s (busca binária); na estação repetida, a da esquerda.
        int lo = 1, hi = stations.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (s <= stations[mid]) hi = mid; else lo = mid + 1;
        }

        if (right && lo + 1 < stations.Length && stations[lo + 1] == stations[lo] && stations[lo] - s <= 1e-12 * (1 + Math.Abs(s)))
        {
            return values[lo + 1];
        }

        var h = stations[lo] - stations[lo - 1];
        var t = h > 0 ? (s - stations[lo - 1]) / h : 1;
        return values[lo - 1] + t * (values[lo] - values[lo - 1]);
    }

    /// <summary>
    /// Maior e menor valor da grandeza com o veículo em qualquer posição e nos dois sentidos.
    /// Os eixos percorrem a faixa em passos de <paramref name="step"/>; a carga distribuída entra só onde a linha de
    /// influência tem o sinal desfavorável e a carga concentrada vai para a ordenada extrema.
    /// </summary>
    public (double Max, double Min) Extremes(Vehicle vehicle, double step, bool isMoment = false)
    {
        double max = 0, min = 0;
        if (vehicle.Axles.Count > 0)
        {
            var span = vehicle.Axles.Max(a => a.Distance);
            var first = Stations[0];
            var last = Stations[^1];
            var count = (int)Math.Ceiling((last - first + span) / step);
            double axleMax = double.NegativeInfinity, axleMin = double.PositiveInfinity;
            // Além da grade de passos, cada eixo vai a cada salto da linha (cortante na seção ou no apoio), com os
            // outros eixos do lado esquerdo ou do direito: assim o eixo alcança os dois lados do salto.
            // Só as estações com salto de fato (a linha de momento não tem salto na emenda das barras): com barras de 1 cm o
            // arredondamento do cálculo chega a 4e-8 da maior ordenada, e cada salto falso multiplica as posições.
            var scale = Values.Max(Math.Abs);
            double[] stations = AsArray(Stations), values = AsArray(Values);
            var jumps = Enumerable.Range(0, Stations.Count - 1)
                .Where(i => Stations[i] == Stations[i + 1] && Math.Abs(Values[i] - Values[i + 1]) > 1e-6 * scale)
                .Select(i => Stations[i]).ToList();
            var leads = Enumerable.Range(0, count + 1).Select(i => first + i * step)
                .Concat(jumps.SelectMany(st => vehicle.Axles.Select(a => st + a.Distance)))
                .Concat(jumps.SelectMany(st => vehicle.Axles.Select(a => last + first - st + a.Distance)));
            foreach (var lead in leads)
            {
                foreach (var right in new[] { false, true })
                {
                    double forward = 0, backward = 0;
                    foreach (var (distance, load) in vehicle.Axles)
                    {
                        forward += load * At(stations, values, lead - distance, right);
                        backward += load * At(stations, values, last + first - lead + distance, !right);
                    }

                    axleMax = Math.Max(axleMax, Math.Max(forward, backward));
                    axleMin = Math.Min(axleMin, Math.Min(forward, backward));
                }
            }

            max += Math.Max(axleMax, 0);
            min += Math.Min(axleMin, 0);
        }

        if (vehicle.UniformLoad != 0)
        {
            // Áreas positiva e negativa da linha de influência (trapézios, com o cruzamento de zero).
            double positive = 0, negative = 0;
            for (var i = 1; i < Stations.Count; i++)
            {
                var h = Stations[i] - Stations[i - 1];
                double a = Values[i - 1], b = Values[i];
                if (a * b >= 0)
                {
                    var area = 0.5 * (a + b) * h;
                    if (area > 0) positive += area; else negative += area;
                }
                else
                {
                    var cut = h * Math.Abs(a) / (Math.Abs(a) + Math.Abs(b));
                    var left = 0.5 * a * cut;
                    var right = 0.5 * b * (h - cut);
                    positive += Math.Max(left, 0) + Math.Max(right, 0);
                    negative += Math.Min(left, 0) + Math.Min(right, 0);
                }
            }

            max += vehicle.UniformLoad * positive;
            min += vehicle.UniformLoad * negative;
        }

        var floating = isMoment ? vehicle.FloatingLoadForMoment ?? vehicle.FloatingLoad : vehicle.FloatingLoad;
        if (floating != 0)
        {
            max += floating * Math.Max(Values.Max(), 0);
            min += floating * Math.Min(Values.Min(), 0);
        }

        return (max, min);
    }
}

/// <summary>
/// Cargas móveis por linhas de influência: uma carga unitária vertical para baixo percorre a faixa (uma sequência
/// de barras) e cada posição é resolvida como um caso estático. Com a linha de influência de uma grandeza, o
/// veículo é posicionado para o maior e o menor valor.
/// Referências: Hibbeler, Análise das Estruturas, 8ª ed., cap. 6 (linhas de influência para estruturas isostáticas)
/// e seção 10.10 (hiperestáticas); ABNT NBR 7188:2013 (carga móvel rodoviária) para a definição dos veículos.
/// </summary>
public static class MovingLoadAnalysis
{
    /// <summary>
    /// Maior e menor valor de uma grandeza com várias faixas carregadas ao mesmo tempo. Cada faixa entra com a sua
    /// linha de influência (da mesma grandeza) e o seu veículo, e só é carregada quando piora o resultado.
    /// <paramref name="multiplePresence"/> traz o fator de presença simultânea para 1, 2, 3… faixas carregadas
    /// (o último vale para as demais); sem ele o fator é 1. Com fatores, vale a pior combinação entre carregar só a
    /// faixa mais desfavorável, as duas mais desfavoráveis, e assim por diante.
    /// </summary>
    public static (double Max, double Min) Extremes(
        IReadOnlyList<(InfluenceLine Line, Vehicle Vehicle)> lanes,
        double step,
        bool isMoment = false,
        IReadOnlyList<double>? multiplePresence = null)
    {
        if (lanes.Count == 0)
        {
            throw new ArgumentException("É preciso pelo menos uma faixa.", nameof(lanes));
        }

        var each = lanes.Select(l => l.Line.Extremes(l.Vehicle, step, isMoment)).ToList();
        double Factor(int loaded) =>
            multiplePresence is null || multiplePresence.Count == 0 ? 1.0 : multiplePresence[Math.Min(loaded, multiplePresence.Count) - 1];

        double Worst(IEnumerable<double> effects)
        {
            var ordered = effects.Where(x => x > 0).OrderByDescending(x => x).ToList();
            double best = 0, sum = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                sum += ordered[i];
                best = Math.Max(best, Factor(i + 1) * sum);
            }

            return best;
        }

        return (Worst(each.Select(x => x.Max)), -Worst(each.Select(x => -x.Min)));
    }

    /// <summary>
    /// Um só veículo na pista: os eixos e a carga concentrada ficam na faixa mais desfavorável e a carga distribuída
    /// do veículo entra em todas as faixas, nos trechos desfavoráveis (disposição usual do trem-tipo rodoviário com
    /// carga de multidão nas demais faixas).
    /// </summary>
    public static (double Max, double Min) ExtremesWithSingleVehicle(
        IReadOnlyList<InfluenceLine> lanes, Vehicle vehicle, double step, bool isMoment = false)
    {
        if (lanes.Count == 0)
        {
            throw new ArgumentException("É preciso pelo menos uma faixa.", nameof(lanes));
        }

        var crowd = vehicle with { Axles = Array.Empty<(double, double)>(), FloatingLoad = 0, FloatingLoadForMoment = null };
        var truck = vehicle with { UniformLoad = 0 };
        var distributed = lanes.Select(l => l.Extremes(crowd, step, isMoment)).ToList();
        var concentrated = lanes.Select(l => l.Extremes(truck, step, isMoment)).ToList();
        return (
            distributed.Sum(x => x.Max) + concentrated.Max(x => x.Max),
            distributed.Sum(x => x.Min) + concentrated.Min(x => x.Min));
    }

    /// <summary>
    /// Superfície de influência de uma grandeza num tabuleiro de cascas: uma carga unitária para baixo em cada nó
    /// dos elementos dados. A rigidez é montada e fatorada uma vez só; cada posição da carga custa uma substituição
    /// e a recuperação dos resultados. Modelos com barras de um só sentido, base que descola ou apoio inclinado
    /// usam o caminho geral (uma resolução completa por nó).
    /// </summary>
    public static InfluenceSurface InfluenceSurface(
        StructuralModel model, IReadOnlyList<ShellElement> deck, Func<AnalysisResult, double> quantity)
    {
        if (deck.Count == 0)
        {
            throw new ArgumentException("O tabuleiro precisa de pelo menos um elemento.", nameof(deck));
        }

        var values = new Dictionary<int, double>();
        var deckNodes = deck.SelectMany(s => s.Nodes).DistinctBy(n => n.Id).ToList();
        var nonlinear = model.Members.Any(m => m.AxialLimit != AxialLimit.None || m.Foundation is { IsActive: true, Contact: not FoundationContact.Both })
            || model.Shells.Any(sh => sh.FoundationModulus > 0 && sh.FoundationContact != FoundationContact.Both)
            || model.Supports.Any(s => s.Axes is not null);
        Linear.Cholesky? factor = null;
        LinearStaticAnalysis.Snapshot? snapshot = null;
        if (!nonlinear)
        {
            LinearStaticAnalysis.RunOnce(
                model, new LoadCase("influência"), new LinearStaticAnalysis.SolveOptions { AssembleOnly = true }, out snapshot);
            factor = Linear.Cholesky.TryFactor(snapshot.Stiffness, out _);
        }

        if (factor is null || snapshot is null)
        {
            foreach (var node in deckNodes)
            {
                var unit = new LoadCase("carga unitária").Add(new NodalLoad(node, Fz: -1.0));
                values[node.Id] = quantity(LinearStaticAnalysis.Run(model, unit));
            }

            return new InfluenceSurface(values, deck);
        }

        var nodeIndex = snapshot.Nodes.Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var freeIndex = snapshot.Free.Select((d, i) => (d, i)).ToDictionary(x => x.d, x => x.i);
        foreach (var node in deckNodes)
        {
            // Carga unitária em Uz do nó, levada às incógnitas independentes (Tᵀ·f quando há restrições entre nós).
            var load = new double[snapshot.Independent.Length];
            if (freeIndex.TryGetValue(6 * nodeIndex[node.Id] + 2, out var position))
            {
                if (snapshot.Transform is null)
                {
                    load[position] = -1.0;
                }
                else
                {
                    foreach (var (q, coefficient) in snapshot.Transform[position])
                    {
                        load[q] -= coefficient;
                    }
                }
            }

            var unit = new LoadCase("carga unitária").Add(new NodalLoad(node, Fz: -1.0));
            values[node.Id] = quantity(ModalAnalysis.Recover(model, null, factor.Solve(load), unit));
        }

        return new InfluenceSurface(values, deck);
    }

    /// <param name="lane">Barras da faixa, na ordem do percurso (do início ao fim de cada uma).</param>
    /// <param name="spacing">Distância máxima entre posições da carga unitária.</param>
    /// <param name="quantity">Grandeza de interesse, tirada do resultado de cada posição.</param>
    public static InfluenceLine InfluenceLine(
        StructuralModel model, IReadOnlyList<Member> lane, double spacing, Func<AnalysisResult, double> quantity) =>
        InfluenceLines(model, lane, spacing, new[] { quantity })[0];

    /// <summary>Várias grandezas com as mesmas posições de carga (uma resolução por posição).</summary>
    public static IReadOnlyList<InfluenceLine> InfluenceLines(
        StructuralModel model, IReadOnlyList<Member> lane, double spacing, IReadOnlyList<Func<AnalysisResult, double>> quantities)
    {
        if (lane.Count == 0 || spacing <= 0)
        {
            throw new ArgumentException("A faixa precisa de pelo menos uma barra e o espaçamento precisa ser positivo.");
        }

        var stations = new List<double>();
        var values = quantities.Select(_ => new List<double>()).ToArray();
        var options = new LinearStaticAnalysis.SolveOptions { Factors = new() }; // só a carga muda de posição
        var origin = 0.0;
        for (var k = 0; k < lane.Count; k++)
        {
            var member = lane[k];
            var divisions = Math.Max(1, (int)Math.Ceiling(member.Length / spacing - 1e-9));
            // Na emenda de duas barras a carga entra de novo no início da seguinte: a estação repetida guarda o salto.
            for (var i = 0; i <= divisions; i++)
            {
                var position = member.Length * i / divisions;
                // Nas pontas a carga fica um nada para dentro da barra: na estação repetida, cada lado guarda o limite
                // do seu lado (o esforço na ponta da própria barra conta a carga encostada nela).
                var inside = Math.Clamp(position, 1e-12 * member.Length, member.Length * (1 - 1e-12));
                var unit = new LoadCase("carga unitária").Add(new MemberPointLoad(member, LoadDirection.GlobalZ, -1.0, inside));
                var result = LinearStaticAnalysis.RunOnce(model, unit, options, out _);
                stations.Add(origin + position);
                for (var q = 0; q < quantities.Count; q++)
                {
                    values[q].Add(quantities[q](result));
                }
            }

            origin += member.Length;
        }

        return values.Select(v => new InfluenceLine(stations.ToArray(), v.ToArray())).ToList();
    }
}
