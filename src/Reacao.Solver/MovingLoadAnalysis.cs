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

/// <summary>Linha de influência de uma grandeza: valor produzido por uma carga unitária para baixo em cada estação da faixa.</summary>
public sealed record InfluenceLine(IReadOnlyList<double> Stations, IReadOnlyList<double> Values)
{
    /// <summary>Valor na posição s (interpolação linear; zero fora da faixa).</summary>
    public double At(double s)
    {
        if (s < Stations[0] || s > Stations[^1])
        {
            return 0.0;
        }

        for (var i = 1; i < Stations.Count; i++)
        {
            if (s <= Stations[i])
            {
                var t = (s - Stations[i - 1]) / (Stations[i] - Stations[i - 1]);
                return Values[i - 1] + t * (Values[i] - Values[i - 1]);
            }
        }

        return Values[^1];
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
            for (var i = 0; i <= count; i++)
            {
                var lead = first + i * step;
                double forward = 0, backward = 0;
                foreach (var (distance, load) in vehicle.Axles)
                {
                    forward += load * At(lead - distance);
                    backward += load * At(last + first - lead + distance);
                }

                axleMax = Math.Max(axleMax, Math.Max(forward, backward));
                axleMin = Math.Min(axleMin, Math.Min(forward, backward));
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
        var origin = 0.0;
        for (var k = 0; k < lane.Count; k++)
        {
            var member = lane[k];
            var divisions = Math.Max(1, (int)Math.Ceiling(member.Length / spacing - 1e-9));
            for (var i = k == 0 ? 0 : 1; i <= divisions; i++)
            {
                var position = member.Length * i / divisions;
                var unit = new LoadCase("carga unitária").Add(new MemberPointLoad(member, LoadDirection.GlobalZ, -1.0, position));
                var result = LinearStaticAnalysis.RunOnce(model, unit, new LinearStaticAnalysis.SolveOptions(), out _);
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
