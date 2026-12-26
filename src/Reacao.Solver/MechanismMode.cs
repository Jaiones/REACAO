using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Causa provável de um mecanismo pelo modo sem rigidez: o vetor x com K·x ≈ 0, achado por iteração inversa sobre
/// K + ε·diag(K) (Bathe, Finite Element Procedures, 2ª ed., seção 11.2.1; o deslocamento de corpo rígido é o
/// autovetor de autovalor zero). O modo é comparado com os seis movimentos de corpo rígido do modelo inteiro e com o
/// movimento de um nó só, para dizer se falta apoio, se um nó está solto ou se uma parte não tem travamento.
/// </summary>
internal static class MechanismMode
{
    private static readonly string[] Translation = { "X", "Y", "Z" };

    /// <summary>
    /// Texto com a causa provável, ou nulo se o modo não sair. <paramref name="dofs"/> é o grau de liberdade global
    /// (nó·6 + grau) de cada incógnita de <paramref name="k"/>.
    /// </summary>
    public static string? Explain(SparseMatrix k, IReadOnlyList<int> dofs, IReadOnlyList<Node> nodes)
    {
        var mode = Mode(k);
        if (mode is null)
        {
            return null;
        }

        // Deslocamento de cada nó (graus fora das incógnitas, como os apoios, ficam zero).
        var u = new double[nodes.Count, 6];
        for (var i = 0; i < mode.Length; i++)
        {
            u[dofs[i] / 6, dofs[i] % 6] = mode[i];
        }

        var size = Size(nodes);
        var moved = Enumerable.Range(0, nodes.Count).Select(n => Magnitude(u, n, size)).ToArray();
        var peak = moved.Max();
        if (!(peak > 0))
        {
            return null;
        }

        var top = Array.IndexOf(moved, peak);
        var count = moved.Count(m => m > 0.05 * peak);
        var direction = Dominant(u, top, size);

        if (count >= 2 && Rigid(u, nodes, size, out var rigid))
        {
            return rigid < 3
                ? $"A estrutura inteira se desloca em {Translation[rigid]} sem resistência: falta apoio que segure {Translation[rigid]} (ou contraventamento que leve essa direção até um apoio)."
                : $"A estrutura inteira gira em torno de {Translation[rigid - 3]}: os apoios não seguram esse giro (estão alinhados ou só um segura a direção); falta apoio afastado ou contraventamento.";
        }

        var id = nodes[top].Id;
        if (count == 1)
        {
            return direction < 3
                ? $"Só o nó {id} se desloca em {Translation[direction]}: nenhuma barra, mola ou apoio o segura nessa direção (barras de treliça alinhadas, tirante frouxo ou nó sem barra)."
                : $"Só o nó {id} gira em torno de {Translation[direction - 3]}: todas as barras chegam a ele rotuladas nesse giro (ou são de treliça); prenda o giro do nó ou tire uma das rótulas.";
        }

        var name = direction < 3 ? $"em {Translation[direction]}" : $"girando em torno de {Translation[direction - 3]}";
        return $"Uma parte do modelo ({count} nós, o que mais anda é o {id}, {name}) se move sem resistência: falta travamento ou contraventamento nessa parte, ou há rótulas demais.";
    }

    /// <summary>Modo sem rigidez normalizado, por três passos de iteração inversa.</summary>
    internal static double[]? Mode(SparseMatrix k)
    {
        var n = k.Size;
        var max = 0.0;
        for (var i = 0; i < n; i++)
        {
            max = Math.Max(max, Math.Abs(k[i, i]));
        }

        if (n == 0 || !(max > 0))
        {
            return null;
        }

        var shifted = k.Clone();
        for (var i = 0; i < n; i++)
        {
            var d = k[i, i];
            shifted.Add(i, i, 1e-10 * (d > 0 ? d : max));
        }

        var chol = Cholesky.TryFactor(shifted, out _);
        if (chol is null)
        {
            return null;
        }

        // Partida sem simetria nenhuma, para não ser ortogonal ao modo.
        var x = new double[n];
        for (var i = 0; i < n; i++)
        {
            x[i] = 1 + ((i * 0.6180339887) % 1);
        }

        for (var pass = 0; pass < 3; pass++)
        {
            x = chol.Solve(x);
            var norm = Math.Sqrt(x.Sum(v => v * v));
            if (!(norm > 0) || double.IsInfinity(norm))
            {
                return null;
            }

            for (var i = 0; i < n; i++)
            {
                x[i] /= norm;
            }
        }

        return x;
    }

    private static double Size(IReadOnlyList<Node> nodes)
    {
        double Span(Func<Node, double> c) => nodes.Max(c) - nodes.Min(c);
        var d = Math.Sqrt(Math.Pow(Span(n => n.X), 2) + Math.Pow(Span(n => n.Y), 2) + Math.Pow(Span(n => n.Z), 2));
        return d > 0 ? d : 1;
    }

    // Giros pesam pelo tamanho do modelo, para comparar com translações.
    private static double Magnitude(double[,] u, int n, double size)
    {
        var m = 0.0;
        for (var d = 0; d < 6; d++)
        {
            m = Math.Max(m, Math.Abs(u[n, d]) * (d < 3 ? 1 : size));
        }

        return m;
    }

    private static int Dominant(double[,] u, int n, double size)
    {
        var best = 0;
        for (var d = 1; d < 6; d++)
        {
            if (Math.Abs(u[n, d]) * (d < 3 ? 1 : size) > Math.Abs(u[n, best]) * (best < 3 ? 1 : size))
            {
                best = d;
            }
        }

        return best;
    }

    /// <summary>
    /// O modo é movimento de corpo rígido do modelo inteiro (resto do ajuste por mínimos quadrados abaixo de 10%)?
    /// Devolve a parcela que mais pesa: 0–2 translação em X/Y/Z, 3–5 giro em torno de X/Y/Z pelo centro dos nós.
    /// </summary>
    private static bool Rigid(double[,] u, IReadOnlyList<Node> nodes, double size, out int component)
    {
        component = -1;
        var cx = nodes.Average(n => n.X);
        var cy = nodes.Average(n => n.Y);
        var cz = nodes.Average(n => n.Z);

        // Coluna k do movimento rígido k no nó n, grau d; giros medidos em comprimento (× tamanho).
        double Basis(int k, int n, int d)
        {
            if (k < 3)
            {
                return d == k ? 1 : 0;
            }

            if (d >= 3)
            {
                return d - 3 == k - 3 ? size : 0;
            }

            var r = new[] { nodes[n].X - cx, nodes[n].Y - cy, nodes[n].Z - cz };
            var a = k - 3;
            // (e_a × r)_d
            return (a, d) switch
            {
                (0, 1) => -r[2], (0, 2) => r[1],
                (1, 0) => r[2], (1, 2) => -r[0],
                (2, 0) => -r[1], (2, 1) => r[0],
                _ => 0,
            };
        }

        double Value(int n, int d) => u[n, d] * (d < 3 ? 1 : size);

        var normal = new double[6, 6];
        var rhs = new double[6];
        var total = 0.0;
        for (var n = 0; n < nodes.Count; n++)
        {
            for (var d = 0; d < 6; d++)
            {
                var v = Value(n, d);
                total += v * v;
                for (var i = 0; i < 6; i++)
                {
                    var bi = Basis(i, n, d);
                    rhs[i] += bi * v;
                    for (var j = 0; j < 6; j++)
                    {
                        normal[i, j] += bi * Basis(j, n, d);
                    }
                }
            }
        }

        // Movimento que o modelo não tem (plano, ou giro de nós alinhados): diagonal mínima para a conta sair.
        for (var i = 0; i < 6; i++)
        {
            normal[i, i] += 1e-12 * (1 + normal[i, i]);
        }

        double[] c;
        try
        {
            c = DenseLu.Solve(normal, rhs);
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        // Resto e peso de cada parcela.
        var rest = 0.0;
        var weight = new double[6];
        for (var n = 0; n < nodes.Count; n++)
        {
            for (var d = 0; d < 6; d++)
            {
                var fit = 0.0;
                for (var i = 0; i < 6; i++)
                {
                    var part = c[i] * Basis(i, n, d);
                    fit += part;
                    weight[i] += part * part;
                }

                var e = Value(n, d) - fit;
                rest += e * e;
            }
        }

        if (rest > 0.01 * total)
        {
            return false;
        }

        component = Array.IndexOf(weight, weight.Max());
        return true;
    }
}
