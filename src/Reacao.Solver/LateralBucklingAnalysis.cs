using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Contenção lateral num ponto da viga, medido ao longo da linha de barras a partir do início.
/// <paramref name="Lateral"/> impede o deslocamento lateral, <paramref name="Twist"/> o giro de torção,
/// <paramref name="Warping"/> o empenamento e <paramref name="LateralRotation"/> a rotação no plano lateral.
/// O apoio de garfo é deslocamento lateral e torção impedidos, com empenamento livre.
/// </summary>
public sealed record LateralRestraint(
    double Position, bool Lateral = true, bool Twist = true, bool Warping = false, bool LateralRotation = false);

/// <summary>Opções da análise de flambagem lateral com torção.</summary>
public sealed record LateralBucklingOptions
{
    /// <summary>Contenções; nulo = apoio de garfo nas duas pontas da linha de barras.</summary>
    public IReadOnlyList<LateralRestraint>? Restraints { get; init; }

    /// <summary>
    /// Altura do ponto de aplicação das cargas transversais acima do centro de cisalhamento, no sentido de +z local
    /// (positivo na mesa de cima, numa viga horizontal). Carga para baixo na mesa de cima desestabiliza.
    /// </summary>
    public double LoadHeight { get; init; }

    /// <summary>
    /// Parâmetro de monossimetria βx da seção (comprimento; zero na seção duplamente simétrica), positivo quando a
    /// mesa comprimida por momento My positivo (a do lado +z) é a maior. Entra como o termo de Wagner M·βx·∫φ′² dx
    /// (Trahair, Flexural-Torsional Buckling of Structures, cap. 5). Com seção monossimétrica, Iz, J e Cw da seção e
    /// <see cref="PolarRadiusSquared"/> devem ser os referidos ao centro de cisalhamento.
    /// </summary>
    public double Monosymmetry { get; init; }

    /// <summary>
    /// Verdadeiro (padrão) = o esforço normal das barras entra na estabilidade (viga-coluna): a compressão reduz o
    /// momento crítico e, sozinha, dá a flambagem por flexão em torno de z e a flambagem por torção.
    /// </summary>
    public bool IncludeAxialForce { get; init; } = true;

    /// <summary>
    /// Quadrado do raio de giração polar em relação ao centro de cisalhamento, r0² = (Iy + Iz)/A + y0² + z0²; nulo =
    /// (Iy + Iz)/A da seção (centro de cisalhamento no centroide).
    /// </summary>
    public double? PolarRadiusSquared { get; init; }

    /// <summary>Número mínimo de elementos por barra.</summary>
    public int Divisions { get; init; } = 16;
}

/// <summary>Resultado da flambagem lateral com torção.</summary>
/// <param name="Factor">Fator pelo qual o carregamento do caso precisa ser multiplicado para a viga flambar.</param>
/// <param name="CriticalMoment">Maior momento fletor (em módulo) ao longo da viga, multiplicado pelo fator.</param>
/// <param name="Mode">Modo de flambagem: posição, deslocamento lateral (y local) e giro de torção.</param>
public sealed record LateralBucklingResult(
    double Factor, double CriticalMoment, IReadOnlyList<(double Position, double Lateral, double Twist)> Mode);

/// <summary>
/// Flambagem lateral com torção (flambagem lateral de vigas): momento crítico elástico de uma viga de seção
/// duplamente simétrica, para o diagrama de momentos de um caso de carga já calculado, com contenções quaisquer e
/// com a altura de aplicação da carga. Elemento de viga de parede fina com quatro graus de liberdade por nó
/// (deslocamento lateral, sua derivada, giro de torção e sua derivada, que é o empenamento — o 7º grau de liberdade
/// da barra), interpolados por polinômios cúbicos. Energia: ½∫(E·Iz·v″² + E·Cw·φ″² + G·J·φ′²) dx, com a parcela
/// geométrica ∫My·v″·φ dx e, para carga fora do centro de cisalhamento, ½·Σ P·a·φ².
/// Referências: Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 6; Barsoum e Gallagher, "Finite element
/// analysis of torsional and torsional-flexural stability problems", IJNME, 1970.
/// </summary>
/// <remarks>
/// A análise é feita à parte do modelo global (que continua com 6 graus de liberdade por nó): usa os momentos My e o
/// esforço normal do resultado e devolve o fator crítico. Cobre a viga-coluna e, com o parâmetro βx informado, a
/// seção monossimétrica. A flambagem por flexão em torno de y (no plano do carregamento) é a da análise de
/// flambagem global, não desta.
/// </remarks>
public static class LateralBucklingAnalysis
{
    /// <param name="line">Barras da viga, alinhadas e em sequência (o fim de uma é o início da seguinte).</param>
    /// <param name="result">Resultado do caso de carga (análise linear) com os momentos da viga.</param>
    public static LateralBucklingResult Run(
        IReadOnlyList<Member> line, AnalysisResult result, LateralBucklingOptions? options = null)
    {
        options ??= new LateralBucklingOptions();
        if (line.Count == 0)
        {
            throw new ArgumentException("A viga precisa de pelo menos uma barra.", nameof(line));
        }

        for (var i = 0; i < line.Count; i++)
        {
            var m = line[i];
            if (m.Behavior != MemberBehavior.Frame || m.SectionAtEnd is not null)
            {
                throw new NotSupportedException($"Barra {m.Id}: a flambagem lateral aceita barras de pórtico prismáticas.");
            }

            if (m.Material.ShearModulus <= 0 || m.Section.InertiaZ <= 0 || m.Section.TorsionConstant <= 0)
            {
                throw new ArgumentException($"Barra {m.Id}: a flambagem lateral precisa de G, Iz e J positivos.");
            }

            if (i > 0 && !ReferenceEquals(line[i - 1].End, m.Start))
            {
                throw new ArgumentException("As barras da viga precisam estar em sequência (fim de uma no início da seguinte).");
            }
        }

        var total = line.Sum(m => m.Length);
        var restraints = options.Restraints ?? new[] { new LateralRestraint(0), new LateralRestraint(total) };
        var tolerance = 1e-9 * total;

        // Estações: pontas das barras, contenções e a subdivisão entre elas.
        var stations = new List<double> { 0.0 };
        var owner = new List<(Member Member, double Origin)>(); // barra de cada elemento
        var origin = 0.0;
        foreach (var m in line)
        {
            var breaks = new List<double> { origin, origin + m.Length };
            breaks.AddRange(restraints.Select(r => r.Position).Where(p => p > origin + tolerance && p < origin + m.Length - tolerance));
            breaks.Sort();
            var size = m.Length / Math.Max(1, options.Divisions);
            for (var piece = 0; piece + 1 < breaks.Count; piece++)
            {
                var parts = Math.Max(1, (int)Math.Ceiling((breaks[piece + 1] - breaks[piece]) / size - 1e-9));
                for (var part = 1; part <= parts; part++)
                {
                    stations.Add(breaks[piece] + (breaks[piece + 1] - breaks[piece]) * part / parts);
                    owner.Add((m, origin));
                }
            }

            origin += m.Length;
        }

        var count = stations.Count;
        var n = 4 * count;
        var ke = new double[n, n];
        var kg = new double[n, n];
        double[] gauss = { -0.8611363115940526, -0.3399810435848563, 0.3399810435848563, 0.8611363115940526 };
        double[] weights = { 0.3478548451374538, 0.6521451548625461, 0.6521451548625461, 0.3478548451374538 };
        var maxMoment = 0.0;
        var maxAxial = 0.0;
        var midShear = new double[count - 1];
        for (var e = 0; e < count - 1; e++)
        {
            var (m, start) = owner[e];
            var x0 = stations[e];
            var h = stations[e + 1] - x0;
            var eiz = m.Material.ElasticModulus * m.Section.InertiaZ;
            var ecw = m.Material.ElasticModulus * m.Section.WarpingConstant;
            var gj = m.Material.ShearModulus * m.Section.TorsionConstant;
            midShear[e] = result.InternalForcesAt(m.Id, Math.Clamp(x0 + h / 2 - start, 0, m.Length)).Vz;
            int[] lateral = { 4 * e, 4 * e + 1, 4 * e + 4, 4 * e + 5 };
            int[] twist = { 4 * e + 2, 4 * e + 3, 4 * e + 6, 4 * e + 7 };
            for (var g = 0; g < 4; g++)
            {
                var t = 0.5 * (1 + gauss[g]);
                var w = 0.5 * weights[g] * h;
                double[] shape =
                {
                    1 - 3 * t * t + 2 * t * t * t, h * (t - 2 * t * t + t * t * t), 3 * t * t - 2 * t * t * t, h * (t * t * t - t * t),
                };
                double[] d1 =
                {
                    (-6 * t + 6 * t * t) / h, 1 - 4 * t + 3 * t * t, (6 * t - 6 * t * t) / h, 3 * t * t - 2 * t,
                };
                double[] d2 =
                {
                    (-6 + 12 * t) / (h * h), (-4 + 6 * t) / h, (6 - 12 * t) / (h * h), (6 * t - 2) / h,
                };
                var internalForces = result.InternalForcesAt(m.Id, Math.Clamp(x0 + t * h - start, 0, m.Length));
                var moment = internalForces.My;
                maxMoment = Math.Max(maxMoment, Math.Abs(moment));
                var axial = options.IncludeAxialForce ? internalForces.N : 0.0;
                maxAxial = Math.Max(maxAxial, Math.Abs(axial));
                var polar = options.PolarRadiusSquared ?? (m.Section.InertiaY + m.Section.InertiaZ) / m.Section.Area;
                var torsional = axial * polar + moment * options.Monosymmetry;
                for (var i = 0; i < 4; i++)
                {
                    for (var j = 0; j < 4; j++)
                    {
                        ke[lateral[i], lateral[j]] += w * eiz * d2[i] * d2[j];
                        ke[twist[i], twist[j]] += w * (ecw * d2[i] * d2[j] + gj * d1[i] * d1[j]);
                        // Esforço normal (tração positiva) e termo de Wagner da seção monossimétrica.
                        kg[lateral[i], lateral[j]] += w * axial * d1[i] * d1[j];
                        kg[twist[i], twist[j]] += w * torsional * d1[i] * d1[j];
                        var coupling = w * moment * d2[i] * shape[j];
                        kg[lateral[i], twist[j]] += coupling;
                        kg[twist[j], lateral[i]] += coupling;
                    }
                }
            }
        }

        // Pontas das barras também contam para o maior momento.
        origin = 0.0;
        foreach (var m in line)
        {
            maxMoment = Math.Max(maxMoment, Math.Max(
                Math.Abs(result.InternalForcesAt(m.Id, 0).My), Math.Abs(result.InternalForcesAt(m.Id, m.Length).My)));
        }

        if (maxMoment == 0 && maxAxial == 0)
        {
            throw new InvalidOperationException("A viga não tem momento fletor My nem esforço normal neste caso de carga.").With("FLT_SEM_ESFORCO");
        }

        // Carga fora do centro de cisalhamento: força transversal de cada estação (salto do cortante) vezes a altura.
        if (options.LoadHeight != 0)
        {
            for (var i = 0; i < count; i++)
            {
                var before = i == 0 ? 0.0 : midShear[i - 1];
                var after = i == count - 1 ? 0.0 : midShear[i];
                kg[4 * i + 2, 4 * i + 2] += (after - before) * options.LoadHeight;
            }
        }

        // Contenções.
        var locked = new bool[n];
        foreach (var r in restraints)
        {
            var node = Enumerable.Range(0, count).OrderBy(i => Math.Abs(stations[i] - r.Position)).First();
            if (Math.Abs(stations[node] - r.Position) > 1e-6 * total)
            {
                throw new ArgumentException($"A contenção em {r.Position} está fora da viga (comprimento {total}).");
            }

            locked[4 * node] |= r.Lateral;
            locked[4 * node + 1] |= r.LateralRotation;
            locked[4 * node + 2] |= r.Twist;
            locked[4 * node + 3] |= r.Warping;
        }

        // Sem rigidez ao empenamento (Cw = 0) em todas as barras, φ′ só tem a rigidez de G·J: continua bem posto.
        var free = Enumerable.Range(0, n).Where(i => !locked[i]).ToArray();
        var k = new double[free.Length, free.Length];
        var b = new double[free.Length, free.Length];
        for (var i = 0; i < free.Length; i++)
        {
            for (var j = 0; j < free.Length; j++)
            {
                k[i, j] = ke[free[i], free[j]];
                b[i, j] = -kg[free[i], free[j]];
            }
        }

        var chol = Cholesky.TryFactor(k, out _)
            ?? throw new InvalidOperationException(
                "A viga não está contida: faltam contenções ao deslocamento lateral ou à torção (corpo rígido no plano lateral).").With("FLT_VIGA_NAO_CONTIDA");
        var (values, vectors) = GeneralizedEigen.Solve(chol, b);
        if (values[0] <= 0)
        {
            throw new InvalidOperationException("Este carregamento não provoca flambagem lateral.").With("FLT_SEM_FLAMBAGEM");
        }

        var factor = 1 / values[0];
        var full = new double[n];
        for (var i = 0; i < free.Length; i++)
        {
            full[free[i]] = vectors[0][i];
        }

        var scale = Enumerable.Range(0, count).Max(i => Math.Max(Math.Abs(full[4 * i]), Math.Abs(full[4 * i + 2])));
        var mode = Enumerable.Range(0, count)
            .Select(i => (stations[i], full[4 * i] / scale, full[4 * i + 2] / scale))
            .ToList();
        return new LateralBucklingResult(factor, factor * maxMoment, mode);
    }
}
