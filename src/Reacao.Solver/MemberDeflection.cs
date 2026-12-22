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
        double freeCurvatureXY = 0, double freeCurvatureXZ = 0, IEnumerable<double>? breaks = null, double freeStrainVariation = 0) =>
        Along(member, [x], start, end, forces, pieces, freeCurvatureXY, freeCurvatureXZ, breaks, freeStrainVariation)[0];

    /// <summary>
    /// Os mesmos deslocamentos de <see cref="At"/> em vários pontos da barra, com a integral até a ponta feita uma vez só
    /// (a deformada na tela pede 21 pontos por barra).
    /// </summary>
    public static MemberPointDisplacement[] Along(
        Member member, IReadOnlyList<double> xs, NodeDisplacement start, NodeDisplacement end, Func<double, InternalForces> forces, int pieces = 32,
        double freeCurvatureXY = 0, double freeCurvatureXZ = 0, IEnumerable<double>? breaks = null, double freeStrainVariation = 0)
    {
        start = Shifted(start, member.OffsetAtStart);
        end = Shifted(end, member.OffsetAtEnd);

        var length = member.Length;
        if (xs.Any(x => x < 0 || x > length * (1 + 1e-12)))
        {
            throw new ArgumentOutOfRangeException("x", "O ponto precisa estar dentro da barra.");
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

        // [∫ N/EA, ∫∫ curvatura em z + ∫ distorção em z, idem em y] de 0 a s.
        double[] Integrals(double s)
        {
            var sum = new double[3];
            if (s <= 0)
            {
                return sum;
            }

            // A integração para em cada carga concentrada ou ponta de carga parcial: os esforços têm salto ou quina
            // ali, e a quadratura de Gauss só é exata em trechos lisos.
            var cuts = (breaks ?? []).Concat(stiffness.Breaks).Where(c => c > 0 && c < s).Append(0).Append(s).Distinct().Order().ToArray();
            for (var c = 0; c + 1 < cuts.Length; c++)
            {
                // Os pedaços se repartem pelo comprimento: a barra com centenas de cargas do vento (cada uma um corte)
                // fazia 32 pedaços em cada trecho e levava segundos; entre cortes o esforço é liso e cada pedaço
                // continua com o tamanho que teria na barra inteira.
                var n = Math.Max(1, (int)Math.Ceiling(pieces * (cuts[c + 1] - cuts[c]) / length - 1e-9));
                var h = (cuts[c + 1] - cuts[c]) / n;
                for (var p = 0; p < n; p++)
                {
                    for (var g = 0; g < 4; g++)
                    {
                        var t = cuts[c] + h * (p + 0.5 * (1 + GaussPoints[g]));
                        var weight = 0.5 * h * GaussWeights[g];
                        var f = forces(t);
                        var r = stiffness.At(t);
                        sum[0] += weight * f.N / r[0];
                        if (truss)
                        {
                            continue;
                        }

                        // Fórmula de Cauchy: ∫₀ˢ∫₀^τ κ = ∫₀ˢ (s − t)·κ(t) dt.
                        sum[1] += weight * ((s - t) * f.My / r[1] - (r[5] > 0 ? f.Vz / r[5] : 0));
                        sum[2] += weight * ((s - t) * f.Mz / r[2] - (r[4] > 0 ? f.Vy / r[4] : 0));
                    }
                }
            }

            return sum;
        }

        var atEnd = Integrals(length);
        var points = new MemberPointDisplacement[xs.Count];
        for (var i = 0; i < xs.Count; i++)
        {
            var x = xs[i];
            var atX = Integrals(x);
            var ratio = x / length;
            // Deformação livre que varia linearmente no eixo, Δε·(x/L − 1/2): integrada e ajustada aos nós dá
            // Δε·x·(x − L)/(2L) (a parte média já está no deslocamento dos nós).
            var u = a[0] + atX[0] + ratio * (b[0] - a[0] - atEnd[0]) + freeStrainVariation * x * (x - length) / (2 * length);
            // Curvatura livre κ (gradiente de temperatura), constante na barra: soma-se a M/EI. A integral dupla dá
            // κ·x²/2 e o ajuste linear aos nós tira κ·L·x/2; sobra −κ·x·(L − x)/2.
            var free = -x * (length - x) / 2;
            var w = a[2] + atX[1] + ratio * (b[2] - a[2] - atEnd[1]) + freeCurvatureXZ * free;
            var v = a[1] + atX[2] + ratio * (b[1] - a[1] - atEnd[2]) + freeCurvatureXY * free;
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
