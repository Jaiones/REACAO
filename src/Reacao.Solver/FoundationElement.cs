using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Barra sobre base elástica de Winkler, tratada como superelemento: a barra é dividida em trechos iguais,
/// cada trecho recebe a matriz de rigidez da barra mais a matriz consistente da base (funções de forma cúbicas
/// de Hermite na flexão, lineares no eixo), e os nós internos são eliminados por condensação estática.
/// O resultado é uma rigidez 12×12 e um vetor de engastamento perfeito que entram na montagem como os de
/// qualquer barra. Depois da solução, os deslocamentos internos são recuperados para dar a reação da base.
/// <para>
/// Fontes: matriz consistente — Cook et al., Concepts and Applications of Finite Element Analysis (base elástica
/// em vigas); modelo de Winkler — Hetényi, Beams on Elastic Foundation. Validação: casos SSLL15 e SSLL16 da AFNOR.
/// </para>
/// </summary>
internal sealed class FoundationElement
{
    /// <summary>Número de trechos. Com 32, os casos da AFNOR fecham com erro abaixo de 0,01%.</summary>
    public const int Segments = 32;

    private const int Dof = 6;
    private readonly ElasticFoundation _foundation;
    private readonly double _h;
    private readonly double[,] _recoverK; // nós internos × 12
    private readonly double[] _recoverF;  // nós internos

    private readonly bool[]? _contact;

    private FoundationElement(ElasticFoundation foundation, double h, double[,] recoverK, double[] recoverF, bool[]? contact)
    {
        _contact = contact;
        _foundation = foundation;
        _h = h;
        _recoverK = recoverK;
        _recoverF = recoverF;
    }

    /// <summary>Monta o superelemento e devolve a rigidez e o engastamento perfeito condensados nas extremidades.</summary>
    /// <remarks>
    /// Com <paramref name="axial"/> (P-Delta), a rigidez geométrica de cada trecho entra antes da condensação: a
    /// deformada entre os nós da base é a do superelemento, não a cúbica da barra inteira.
    /// </remarks>
    public static (double[,] K, double[] F, FoundationElement Element) Build(
        Member m, MemberStiffness stiffness, LocalLoadSet? loads, bool[]? contact = null, double axial = 0)
    {
        var n = Segments;
        var h = stiffness.L / n;
        var sub = stiffness.ForLength(h);
        var ks = MemberMatrices.LocalStiffness(sub);
        if (axial != 0)
        {
            ks = (double[,])ks.Clone();
            var kg = MemberMatrices.GeometricStiffness(h, axial);
            for (var i = 0; i < MemberMatrices.Size; i++)
            {
                for (var j = 0; j < MemberMatrices.Size; j++)
                {
                    ks[i, j] += kg[i, j];
                }
            }
        }

        var size = (n + 1) * Dof;
        var k = new double[size, size];
        var f = new double[size];
        for (var e = 0; e < n; e++)
        {
            var fef = loads is null
                ? new double[MemberMatrices.Size]
                : MemberMatrices.FixedEndForces(sub, ks, loads.Slice(e * h, (e + 1) * h, stiffness.L, includeEnd: e == n - 1));
            // Base com variação linear: cada trecho usa a rigidez do seu ponto médio.
            var kf = SegmentFoundationMatrix(Rigidity(m.Foundation!, contact, e, (e + 0.5) / n), h);
            var o = e * Dof;
            for (var i = 0; i < MemberMatrices.Size; i++)
            {
                f[o + i] += fef[i];
                for (var j = 0; j < MemberMatrices.Size; j++)
                {
                    k[o + i, o + j] += ks[i, j] + kf[i, j];
                }
            }
        }

        // Graus de liberdade das extremidades (b) e internos (i).
        var b = Enumerable.Range(0, Dof).Concat(Enumerable.Range(n * Dof, Dof)).ToArray();
        var inner = Enumerable.Range(Dof, (n - 1) * Dof).ToArray();
        var ni = inner.Length;

        // Resolve K_ii·X = [K_ib | f_i] por eliminação de Gauss (K_ii é simétrica positiva definida).
        var a = new double[ni, ni];
        var rhs = new double[ni, MemberMatrices.Size + 1];
        for (var p = 0; p < ni; p++)
        {
            for (var q = 0; q < ni; q++)
            {
                a[p, q] = k[inner[p], inner[q]];
            }

            for (var j = 0; j < MemberMatrices.Size; j++)
            {
                rhs[p, j] = k[inner[p], b[j]];
            }

            rhs[p, MemberMatrices.Size] = f[inner[p]];
        }

        Solve(a, rhs);

        var kc = new double[MemberMatrices.Size, MemberMatrices.Size];
        var fc = new double[MemberMatrices.Size];
        var recoverK = new double[ni, MemberMatrices.Size];
        var recoverF = new double[ni];
        for (var p = 0; p < ni; p++)
        {
            recoverF[p] = rhs[p, MemberMatrices.Size];
            for (var j = 0; j < MemberMatrices.Size; j++)
            {
                recoverK[p, j] = rhs[p, j];
            }
        }

        for (var i = 0; i < MemberMatrices.Size; i++)
        {
            var fi = f[b[i]];
            for (var p = 0; p < ni; p++)
            {
                fi -= k[b[i], inner[p]] * recoverF[p];
            }

            fc[i] = fi;
            for (var j = 0; j < MemberMatrices.Size; j++)
            {
                var kij = k[b[i], b[j]];
                for (var p = 0; p < ni; p++)
                {
                    kij -= k[b[i], inner[p]] * recoverK[p, j];
                }

                kc[i, j] = kij;
            }
        }

        return (kc, fc, new FoundationElement(m.Foundation!, h, recoverK, recoverF, contact));
    }

    /// <summary>
    /// Deslocamentos locais [u, v, w, θx, θy, θz] de todos os nós do superelemento (extremidades e internos),
    /// a partir dos deslocamentos das extremidades da barra.
    /// </summary>
    public double[][] NodeDisplacements(double[] ends)
    {
        var n = Segments;
        var result = new double[n + 1][];
        result[0] = ends[..Dof];
        result[n] = ends[Dof..];
        for (var node = 1; node < n; node++)
        {
            var d = new double[Dof];
            for (var c = 0; c < Dof; c++)
            {
                var p = (node - 1) * Dof + c;
                var value = -_recoverF[p];
                for (var j = 0; j < MemberMatrices.Size; j++)
                {
                    value -= _recoverK[p, j] * ends[j];
                }

                d[c] = value;
            }

            result[node] = d;
        }

        return result;
    }

    /// <summary>
    /// Soma às cargas da barra a reação da base (−k·deslocamento), linear entre os nós internos, para que os
    /// esforços internos saiam pelo equilíbrio do trecho.
    /// </summary>
    public void AddReactionTo(LocalLoadSet loads, double[][] nodes)
    {
        for (var e = 0; e < Segments; e++)
        {
            loads.AddDistributed(e * _h, (e + 1) * _h, Pressure(e, e, nodes[e]), Pressure(e, e + 1, nodes[e + 1]), isMoment: false);
        }
    }

    /// <summary>
    /// Forças nodais consistentes que a base exerce sobre a barra, em cada nó do superelemento:
    /// (posição ao longo da barra, [Fx, Fy, Fz, Mx, My, Mz] locais). A soma fecha o equilíbrio global exatamente.
    /// </summary>
    public IEnumerable<(double Position, double[] Force)> NodalReactions(double[][] nodes)
    {
        var forces = new double[Segments + 1][];
        for (var i = 0; i <= Segments; i++)
        {
            forces[i] = new double[Dof];
        }

        for (var e = 0; e < Segments; e++)
        {
            var kf = SegmentFoundationMatrix(Rigidity(_foundation, _contact, e, (e + 0.5) / Segments), _h);
            var d = nodes[e].Concat(nodes[e + 1]).ToArray();
            for (var i = 0; i < MemberMatrices.Size; i++)
            {
                var s = 0.0;
                for (var j = 0; j < MemberMatrices.Size; j++)
                {
                    s += kf[i, j] * d[j];
                }

                forces[e + i / Dof][i % Dof] -= s;
            }
        }

        for (var i = 0; i <= Segments; i++)
        {
            yield return (i * _h, forces[i]);
        }
    }

    /// <summary>Rigidezes do trecho; a de z some nos trechos descolados.</summary>
    private static double[] Rigidity(ElasticFoundation foundation, bool[]? contact, int segment, double t)
    {
        var k = foundation.At(t);
        if (contact is not null && !contact[segment])
        {
            k[2] = 0;
        }

        return k;
    }

    /// <summary>
    /// Estado de contato de cada trecho para a base de um só lado: em contato quando o deslocamento médio do
    /// trecho em z local vai contra a base.
    /// </summary>
    public bool[] ContactState(double[][] nodes)
    {
        var sign = _foundation.Contact == FoundationContact.BelowOnly ? -1.0 : 1.0;
        var state = new bool[Segments];
        for (var e = 0; e < Segments; e++)
        {
            state[e] = sign * (nodes[e][2] + nodes[e + 1][2]) > 0;
        }

        return state;
    }

    private double[] Pressure(int segment, int index, double[] node)
    {
        var k = Rigidity(_foundation, _contact, segment, (double)index / Segments);
        return new[] { -k[0] * node[0], -k[1] * node[1], -k[2] * node[2] };
    }

    /// <summary>Matriz consistente da base elástica num trecho de comprimento h (12×12, eixos locais).</summary>
    /// <param name="fd">Rigidezes [Kx, Ky, Kz] do trecho.</param>
    private static double[,] SegmentFoundationMatrix(double[] fd, double h)
    {
        var k = new double[MemberMatrices.Size, MemberMatrices.Size];

        // Axial: funções lineares, k·h/6·[[2, 1], [1, 2]]
        k[0, 0] = k[6, 6] = fd[0] * h / 3;
        k[0, 6] = k[6, 0] = fd[0] * h / 6;

        // Flexão: k·h/420·[[156, 22h, 54, −13h], [22h, 4h², 13h, −3h²], [54, 13h, 156, −22h], [−13h, −3h², −22h, 4h²]]
        // para (v_i, v′_i, v_j, v′_j). No plano x–y, θz = v′; no plano x–z, θy = −w′ (troca o sinal dos termos mistos).
        void Bending(double stiffness, int t1, int r1, int t2, int r2, double sign)
        {
            var c = stiffness * h / 420;
            double[,] m =
            {
                { 156, 22 * h, 54, -13 * h },
                { 22 * h, 4 * h * h, 13 * h, -3 * h * h },
                { 54, 13 * h, 156, -22 * h },
                { -13 * h, -3 * h * h, -22 * h, 4 * h * h },
            };
            int[] dofs = { t1, r1, t2, r2 };
            double[] signs = { 1, sign, 1, sign };
            for (var i = 0; i < 4; i++)
            {
                for (var j = 0; j < 4; j++)
                {
                    k[dofs[i], dofs[j]] += c * m[i, j] * signs[i] * signs[j];
                }
            }
        }

        Bending(fd[1], 1, 5, 7, 11, 1);
        Bending(fd[2], 2, 4, 8, 10, -1);
        return k;
    }

    private static void Solve(double[,] a, double[,] rhs)
    {
        var n = a.GetLength(0);
        var cols = rhs.GetLength(1);
        var scale = 0.0;
        for (var c = 0; c < n; c++)
        {
            scale = Math.Max(scale, Math.Abs(a[c, c]));
        }

        for (var c = 0; c < n; c++)
        {
            // Grau de liberdade sem rigidez (torção numa barra sem GJ): a matriz é positiva semidefinida, então
            // a linha e a coluna inteiras são nulas. Fica desacoplado, com deslocamento zero.
            if (Math.Abs(a[c, c]) <= 1e-14 * scale)
            {
                a[c, c] = 1.0;
                for (var j = 0; j < cols; j++)
                {
                    rhs[c, j] = 0.0;
                }

                continue;
            }

            var d = a[c, c];
            for (var i = c + 1; i < n; i++)
            {
                var factor = a[i, c] / d;
                if (factor == 0)
                {
                    continue;
                }

                for (var j = c; j < n; j++)
                {
                    a[i, j] -= factor * a[c, j];
                }

                for (var j = 0; j < cols; j++)
                {
                    rhs[i, j] -= factor * rhs[c, j];
                }
            }
        }

        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = 0; j < cols; j++)
            {
                var s = rhs[i, j];
                for (var p = i + 1; p < n; p++)
                {
                    s -= a[i, p] * rhs[p, j];
                }

                rhs[i, j] = s / a[i, i];
            }
        }
    }
}
