using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Deslocamento (eixos globais) de um ponto do eixo de uma barra.</summary>
public sealed record MemberPointDisplacement(int MemberId, double X, double Ux, double Uy, double Uz);

/// <summary>
/// Deslocamentos ao longo da barra pela integração das deformações da seção: alongamento N/EA, curvaturas
/// w'' = My/EIy e v'' = Mz/EIz (convenção de <see cref="InternalForces"/>: momento positivo traciona a face do
/// lado negativo do eixo) e distorções −V/GAs. A parcela linear é ajustada para coincidir com os deslocamentos dos
/// nós (a curvatura livre do gradiente de temperatura soma-se à de flexão), de modo que a rotação das pontas não é necessária (vale também com rótulas e ligações semirrígidas).
/// Com trecho rígido, a ponta da parte deformável se desloca com o nó como corpo rígido: u + θ × r, sendo r o
/// trecho rígido (as rótulas ficam entre o trecho rígido e a parte deformável e não mudam as translações).
/// Referência: equação da linha elástica (Martha, Métodos Básicos da Análise de Estruturas, cap. 4; Gere, Mecânica
/// dos Materiais, cap. 9).
/// </summary>
internal static class MemberDeflection
{
    private static readonly double[] GaussPoints = { -0.861136311594053, -0.339981043584856, 0.339981043584856, 0.861136311594053 };
    private static readonly double[] GaussWeights = { 0.347854845137454, 0.652145154862546, 0.652145154862546, 0.347854845137454 };

    public static MemberPointDisplacement At(
        Member member, double x, NodeDisplacement start, NodeDisplacement end, Func<double, InternalForces> forces, int pieces = 32,
        double freeCurvatureXY = 0, double freeCurvatureXZ = 0, IEnumerable<double>? breaks = null, double freeStrainVariation = 0, bool polynomialForces = false) =>
        Along(member, [x], start, end, forces, pieces, freeCurvatureXY, freeCurvatureXZ, breaks, freeStrainVariation, polynomialForces)[0];

    /// <summary>
    /// Os mesmos deslocamentos de <see cref="At"/> em vários pontos da barra, numa varredura só (a deformada na tela e a flecha
    /// da verificação pedem 21 pontos por barra). <paramref name="polynomialForces"/>: os esforços são polinômios entre as
    /// quebras, sem o N·δ do vão da 2ª ordem.
    /// </summary>
    public static MemberPointDisplacement[] Along(
        Member member, IReadOnlyList<double> xs, NodeDisplacement start, NodeDisplacement end, Func<double, InternalForces> forces, int pieces = 32,
        double freeCurvatureXY = 0, double freeCurvatureXZ = 0, IEnumerable<double>? breaks = null, double freeStrainVariation = 0, bool polynomialForces = false)
    {
        start = Shifted(start, member.OffsetAtStart);
        end = Shifted(end, member.OffsetAtEnd);

        var length = member.Length;
        foreach (var x in xs)
        {
            if (!(x >= 0 && x <= length * (1 + 1e-12)))
            {
                throw new ArgumentOutOfRangeException("x", "O ponto precisa estar dentro da barra.");
            }
        }

        var axes = member.LocalAxes();
        double[] Local(NodeDisplacement d) => new[]
        {
            axes[0, 0] * d.Ux + axes[0, 1] * d.Uy + axes[0, 2] * d.Uz,
            axes[1, 0] * d.Ux + axes[1, 1] * d.Uy + axes[1, 2] * d.Uz,
            axes[2, 0] * d.Ux + axes[2, 1] * d.Uy + axes[2, 2] * d.Uz,
        };

        var a = Local(start);
        var b = Local(end);
        var stiffness = MemberMatrices.Stiffness(member);
        var truss = member.Behavior == MemberBehavior.Truss;
        // Cantoneira e Z: My = E·(Iy·w″ + Iyz·v″) e Mz = E·(Iz·v″ + Iyz·w″), invertidas abaixo.
        var skew = stiffness.EIyz;

        // Numa varredura só, de 0 a L, acumula ∫N/EA − distorções e os momentos de ordem 0 e 1 das curvaturas. Pela fórmula
        // de Cauchy, ∫₀ˢ∫₀^τ κ = ∫₀ˢ (s − t)·κ(t) dt = s·∫₀ˢκ dt − ∫₀ˢt·κ dt, e a integral até cada ponto sai do acumulado.
        // A varredura para em cada carga concentrada ou ponta de carga parcial: os esforços têm salto ou quina ali, e a
        // quadratura de Gauss só é exata em trechos lisos.
        var kinks = (breaks ?? []).Concat(stiffness.Breaks).Where(c => c > 0 && c < length).Append(0).Append(length).Distinct().Order().ToArray();
        // Barra prismática com esforços polinomiais (até o 3º grau): 4 pontos de Gauss são exatos até o 7º, e um pedaço por trecho basta.
        // Nas outras, os pedaços se repartem pelo comprimento: cada um fica com o tamanho que teria na barra inteira.
        var divisions = polynomialForces && stiffness.IsPrismatic ? 1 : pieces;
        var stops = new double[xs.Count + 1];
        for (var i = 0; i < xs.Count; i++)
        {
            stops[i] = Math.Min(xs[i], length);
        }

        stops[^1] = length;
        Array.Sort(stops);
        var integrals = new (double Axial, double Z, double Y)[stops.Length];
        var stop = 0;
        var (axial, shearZ, shearY, k0Z, k1Z, k0Y, k1Y) = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0);
        // Guarda o acumulado em s para as paradas que estão ali.
        void Store(double s)
        {
            for (; stop < stops.Length && stops[stop] == s; stop++)
            {
                integrals[stop] = (axial, s * k0Z - k1Z - shearZ, s * k0Y - k1Y - shearY);
            }
        }

        void Sweep(double from, double to, int count)
        {
            var h = (to - from) / count;
            for (var p = 0; p < count; p++)
            {
                for (var g = 0; g < 4; g++)
                {
                    var t = from + h * (p + 0.5 * (1 + GaussPoints[g]));
                    var weight = 0.5 * h * GaussWeights[g];
                    var f = forces(t);
                    var r = stiffness.At(t);
                    axial += weight * f.N / r[0];
                    if (truss)
                    {
                        continue;
                    }

                    var (curvatureZ, curvatureY) = skew == 0 ? (weight * f.My / r[1], weight * f.Mz / r[2])
                        : (weight * (r[2] * f.My - skew * f.Mz) / (r[1] * r[2] - skew * skew), weight * (r[1] * f.Mz - skew * f.My) / (r[1] * r[2] - skew * skew));
                    k0Z += curvatureZ;
                    k1Z += t * curvatureZ;
                    k0Y += curvatureY;
                    k1Y += t * curvatureY;
                    shearZ += r[5] > 0 ? weight * f.Vz / r[5] : 0;
                    shearY += r[4] > 0 ? weight * f.Vy / r[4] : 0;
                }
            }
        }

        Store(0);
        for (var c = 0; c + 1 < kinks.Length; c++)
        {
            var (from, next) = (kinks[c], kinks[c + 1]);
            while (from < next)
            {
                var to = stops[stop] < next ? stops[stop] : next;
                Sweep(from, to, Math.Max(1, (int)Math.Ceiling(divisions * (to - from) / length - 1e-9)));
                Store(to);
                from = to;
            }
        }

        var atEnd = integrals[^1];
        var points = new MemberPointDisplacement[xs.Count];
        for (var i = 0; i < xs.Count; i++)
        {
            var x = xs[i];
            var atX = integrals[Array.BinarySearch(stops, Math.Min(x, length))];
            var ratio = x / length;
            // Deformação livre que varia linearmente no eixo, Δε·(x/L − 1/2): integrada e ajustada aos nós dá
            // Δε·x·(x − L)/(2L) (a parte média já está no deslocamento dos nós).
            var u = a[0] + atX.Axial + ratio * (b[0] - a[0] - atEnd.Axial) + freeStrainVariation * x * (x - length) / (2 * length);
            // Curvatura livre κ (gradiente de temperatura), constante na barra: soma-se a M/EI. A integral dupla dá
            // κ·x²/2 e o ajuste linear aos nós tira κ·L·x/2; sobra −κ·x·(L − x)/2.
            var free = -x * (length - x) / 2;
            var w = a[2] + atX.Z + ratio * (b[2] - a[2] - atEnd.Z) + freeCurvatureXZ * free;
            var v = a[1] + atX.Y + ratio * (b[1] - a[1] - atEnd.Y) + freeCurvatureXY * free;
            points[i] = new MemberPointDisplacement(
                member.Id, x,
                axes[0, 0] * u + axes[1, 0] * v + axes[2, 0] * w,
                axes[0, 1] * u + axes[1, 1] * v + axes[2, 1] * w,
                axes[0, 2] * u + axes[1, 2] * v + axes[2, 2] * w);
        }

        return points;
    }

    /// <summary>Translação da ponta do trecho rígido r preso ao nó: u + θ × r.</summary>
    private static NodeDisplacement Shifted(NodeDisplacement d, Vector3 r) =>
        r == Vector3.Zero
            ? d
            : d with
            {
                Ux = d.Ux + d.Ry * r.Z - d.Rz * r.Y,
                Uy = d.Uy + d.Rz * r.X - d.Rx * r.Z,
                Uz = d.Uz + d.Rx * r.Y - d.Ry * r.X,
            };
}
