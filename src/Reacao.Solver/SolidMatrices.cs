using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Tensões no centro de um sólido, em eixos globais: normais Sx, Sy, Sz e cisalhantes Sxy, Syz, Szx.
/// </summary>
public sealed record SolidStress(int SolidId, double Sx, double Sy, double Sz, double Sxy, double Syz, double Szx)
{
    /// <summary>Tensão equivalente de von Mises.</summary>
    public double VonMises => Math.Sqrt(
        0.5 * ((Sx - Sy) * (Sx - Sy) + (Sy - Sz) * (Sy - Sz) + (Sz - Sx) * (Sz - Sx)) + 3 * (Sxy * Sxy + Syz * Syz + Szx * Szx));

    /// <summary>Tensões principais em ordem decrescente.</summary>
    public (double S1, double S2, double S3) Principal
    {
        get
        {
            var (values, _) = Linear.SymmetricEigen.Decompose(new[,] { { Sx, Sxy, Szx }, { Sxy, Sy, Syz }, { Szx, Syz, Sz } });
            var sorted = values.OrderByDescending(x => x).ToArray();
            return (sorted[0], sorted[1], sorted[2]);
        }
    }
}

/// <summary>
/// Elementos sólidos isoparamétricos com três translações por nó: hexaedro de 8 nós com modos incompatíveis
/// (Wilson, Taylor, Doherty e Ghaboussi, 1973, com a correção de Taylor, Beresford e Wilson, 1976, que usa o jacobiano
/// do centro para passar no teste da malha), tetraedro linear de 4 nós e tetraedro quadrático de 10 nós.
/// Referências: Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., seções 6.5
/// (sólidos isoparamétricos), 8.3 (modos incompatíveis) e 5.9 (tetraedros).
/// </summary>
internal sealed class SolidMatrices
{
    private static readonly double[] Hx = { -1, 1, 1, -1, -1, 1, 1, -1 };
    private static readonly double[] Hy = { -1, -1, 1, 1, -1, -1, 1, 1 };
    private static readonly double[] Hz = { -1, -1, -1, -1, 1, 1, 1, 1 };
    private static readonly (int A, int B)[] TetEdges = { (0, 1), (1, 2), (2, 0), (0, 3), (1, 3), (2, 3) };

    private readonly SolidElement _solid;
    private readonly int _count;
    private readonly double[][] _x;
    private readonly double[,] _d = new double[6, 6];
    private double[,]? _recover;
    private double[]? _enhanced;

    public SolidMatrices(SolidElement solid)
        : this(solid, null)
    {
    }

    /// <param name="positions">Posição dos nós que serve de referência sem tensão (nulo = a do modelo).</param>
    internal SolidMatrices(SolidElement solid, double[][]? positions)
    {
        _solid = solid;
        _count = solid.Nodes.Count;
        _x = positions ?? solid.Nodes.Select(n => new[] { n.X, n.Y, n.Z }).ToArray();
        var e = solid.Material.ElasticModulus;
        var nu = solid.PoissonRatio;
        var lambda = e * nu / ((1 + nu) * (1 - 2 * nu));
        var g = e / (2 * (1 + nu));
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                _d[i, j] = lambda + (i == j ? 2 * g : 0);
            }

            _d[3 + i, 3 + i] = g;
        }
    }

    public int Size => 3 * _count;

    /// <summary>Pontos de integração: coordenadas naturais e peso.</summary>
    private IEnumerable<(double[] P, double W)> Points()
    {
        if (_count == 8)
        {
            var g = 1 / Math.Sqrt(3);
            foreach (var a in new[] { -g, g })
            {
                foreach (var b in new[] { -g, g })
                {
                    foreach (var c in new[] { -g, g })
                    {
                        yield return (new[] { a, b, c }, 1.0);
                    }
                }
            }
        }
        else if (_count == 4)
        {
            yield return (new[] { 0.25, 0.25, 0.25 }, 1.0 / 6);
        }
        else
        {
            const double a = 0.5854101966249685, b = 0.1381966011250105;
            foreach (var p in new[] { new[] { b, b, b }, new[] { a, b, b }, new[] { b, a, b }, new[] { b, b, a } })
            {
                yield return (p, 1.0 / 24);
            }
        }
    }

    /// <summary>Funções de forma e derivadas naturais [nó, direção].</summary>
    private (double[] N, double[,] D) Natural(double[] p)
    {
        var n = new double[_count];
        var d = new double[_count, 3];
        if (_count == 8)
        {
            for (var i = 0; i < 8; i++)
            {
                double a = 1 + Hx[i] * p[0], b = 1 + Hy[i] * p[1], c = 1 + Hz[i] * p[2];
                n[i] = a * b * c / 8;
                d[i, 0] = Hx[i] * b * c / 8;
                d[i, 1] = Hy[i] * a * c / 8;
                d[i, 2] = Hz[i] * a * b / 8;
            }

            return (n, d);
        }

        // Tetraedro: L1 = 1 − r − s − t, L2 = r, L3 = s, L4 = t.
        double[] l = { 1 - p[0] - p[1] - p[2], p[0], p[1], p[2] };
        double[,] dl = { { -1, -1, -1 }, { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        if (_count == 4)
        {
            for (var i = 0; i < 4; i++)
            {
                n[i] = l[i];
                for (var c = 0; c < 3; c++)
                {
                    d[i, c] = dl[i, c];
                }
            }

            return (n, d);
        }

        for (var i = 0; i < 4; i++)
        {
            n[i] = l[i] * (2 * l[i] - 1);
            for (var c = 0; c < 3; c++)
            {
                d[i, c] = (4 * l[i] - 1) * dl[i, c];
            }
        }

        for (var e = 0; e < 6; e++)
        {
            var (a, b) = TetEdges[e];
            n[4 + e] = 4 * l[a] * l[b];
            for (var c = 0; c < 3; c++)
            {
                d[4 + e, c] = 4 * (dl[a, c] * l[b] + l[a] * dl[b, c]);
            }
        }

        return (n, d);
    }

    /// <summary>Jacobiano J[a, b] = ∂x_b/∂ξ_a, a sua inversa e o determinante.</summary>
    private (double[,] Inverse, double Det) Jacobian(double[,] d)
    {
        var j = new double[3, 3];
        for (var i = 0; i < _count; i++)
        {
            for (var a = 0; a < 3; a++)
            {
                for (var b = 0; b < 3; b++)
                {
                    j[a, b] += d[i, a] * _x[i][b];
                }
            }
        }

        var det = j[0, 0] * (j[1, 1] * j[2, 2] - j[1, 2] * j[2, 1])
            - j[0, 1] * (j[1, 0] * j[2, 2] - j[1, 2] * j[2, 0])
            + j[0, 2] * (j[1, 0] * j[2, 1] - j[1, 1] * j[2, 0]);
        var inv = new double[3, 3];
        inv[0, 0] = (j[1, 1] * j[2, 2] - j[1, 2] * j[2, 1]) / det;
        inv[0, 1] = (j[0, 2] * j[2, 1] - j[0, 1] * j[2, 2]) / det;
        inv[0, 2] = (j[0, 1] * j[1, 2] - j[0, 2] * j[1, 1]) / det;
        inv[1, 0] = (j[1, 2] * j[2, 0] - j[1, 0] * j[2, 2]) / det;
        inv[1, 1] = (j[0, 0] * j[2, 2] - j[0, 2] * j[2, 0]) / det;
        inv[1, 2] = (j[0, 2] * j[1, 0] - j[0, 0] * j[1, 2]) / det;
        inv[2, 0] = (j[1, 0] * j[2, 1] - j[1, 1] * j[2, 0]) / det;
        inv[2, 1] = (j[0, 1] * j[2, 0] - j[0, 0] * j[2, 1]) / det;
        inv[2, 2] = (j[0, 0] * j[1, 1] - j[0, 1] * j[1, 0]) / det;
        return (inv, det);
    }

    /// <summary>Matriz deformação–deslocamento (6 × 3·funções) a partir das derivadas cartesianas das funções.</summary>
    private static double[,] StrainRows(double[,] dx, int functions)
    {
        var b = new double[6, 3 * functions];
        for (var i = 0; i < functions; i++)
        {
            b[0, 3 * i] = dx[i, 0];
            b[1, 3 * i + 1] = dx[i, 1];
            b[2, 3 * i + 2] = dx[i, 2];
            b[3, 3 * i] = dx[i, 1];
            b[3, 3 * i + 1] = dx[i, 0];
            b[4, 3 * i + 1] = dx[i, 2];
            b[4, 3 * i + 2] = dx[i, 1];
            b[5, 3 * i] = dx[i, 2];
            b[5, 3 * i + 2] = dx[i, 0];
        }

        return b;
    }

    private (double[,] B, double Det) StrainMatrix(double[] p, bool incompatible)
    {
        var (_, d) = Natural(p);
        var (inv, det) = Jacobian(d);
        var functions = _count + (incompatible ? 3 : 0);
        var dx = new double[functions, 3];
        for (var i = 0; i < _count; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                dx[i, c] = inv[c, 0] * d[i, 0] + inv[c, 1] * d[i, 1] + inv[c, 2] * d[i, 2];
            }
        }

        if (incompatible)
        {
            // Modos 1 − ξ², 1 − η², 1 − ζ², com o jacobiano do centro e o fator det J0/det J.
            var (_, d0) = Natural(new double[3]);
            var (inv0, det0) = Jacobian(d0);
            for (var m = 0; m < 3; m++)
            {
                for (var c = 0; c < 3; c++)
                {
                    dx[_count + m, c] = inv0[c, m] * (-2 * p[m]) * det0 / det;
                }
            }
        }

        return (StrainRows(dx, functions), det);
    }

    public double[,] Stiffness()
    {
        var incompatible = _count == 8;
        var total = Size + (incompatible ? 9 : 0);
        var k = new double[total, total];
        foreach (var (p, w) in Points())
        {
            var (b, det) = StrainMatrix(p, incompatible);
            var db = new double[6, total];
            for (var r = 0; r < 6; r++)
            {
                for (var c = 0; c < total; c++)
                {
                    var sum = 0.0;
                    for (var q = 0; q < 6; q++)
                    {
                        sum += _d[r, q] * b[q, c];
                    }

                    db[r, c] = sum;
                }
            }

            for (var i = 0; i < total; i++)
            {
                for (var j = i; j < total; j++)
                {
                    var sum = 0.0;
                    for (var r = 0; r < 6; r++)
                    {
                        sum += b[r, i] * db[r, j];
                    }

                    k[i, j] += sum * det * w;
                }
            }
        }

        for (var i = 0; i < total; i++)
        {
            for (var j = 0; j < i; j++)
            {
                k[i, j] = k[j, i];
            }
        }

        if (!incompatible)
        {
            return k;
        }

        // Condensa os nove modos incompatíveis: K = Kuu − Kua·Kaa⁻¹·Kau.
        var kaa = new double[9, 9];
        for (var i = 0; i < 9; i++)
        {
            for (var j = 0; j < 9; j++)
            {
                kaa[i, j] = k[Size + i, Size + j];
            }
        }

        var x = new double[9, Size];
        var rhs = new double[9];
        for (var c = 0; c < Size; c++)
        {
            for (var i = 0; i < 9; i++)
            {
                rhs[i] = k[Size + i, c];
            }

            var solution = Linear.DenseLu.Solve(kaa, rhs);
            for (var i = 0; i < 9; i++)
            {
                x[i, c] = solution[i];
            }
        }

        _recover = x;
        var condensed = new double[Size, Size];
        for (var i = 0; i < Size; i++)
        {
            for (var j = 0; j < Size; j++)
            {
                var value = k[i, j];
                for (var a = 0; a < 9; a++)
                {
                    value -= k[i, Size + a] * x[a, j];
                }

                condensed[i, j] = value;
            }
        }

        return condensed;
    }

    /// <summary>∫ N_i dV de cada nó (para força de volume consistente).</summary>
    private double[] ShapeVolumes()
    {
        var v = new double[_count];
        foreach (var (p, w) in Points())
        {
            var (n, d) = Natural(p);
            var (_, det) = Jacobian(d);
            for (var i = 0; i < _count; i++)
            {
                v[i] += n[i] * det * w;
            }
        }

        return v;
    }

    /// <summary>Forças nodais de uma força por volume (vetor global).</summary>
    public double[] BodyForce(double[] perVolume)
    {
        var shares = ShapeVolumes();
        var f = new double[Size];
        for (var i = 0; i < _count; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                f[3 * i + c] = shares[i] * perVolume[c];
            }
        }

        return f;
    }

    /// <summary>
    /// Massa concentrada por nó: diagonal da massa consistente escalada para somar a massa total (método HRZ; Cook,
    /// Malkus e Plesha, 3ª ed., seção 13.3), que dá massas positivas também no tetraedro de 10 nós.
    /// </summary>
    public double[] LumpedMass(double density)
    {
        var diagonal = new double[_count];
        var volume = 0.0;
        foreach (var (p, w) in Points())
        {
            var (n, d) = Natural(p);
            var (_, det) = Jacobian(d);
            volume += det * w;
            for (var i = 0; i < _count; i++)
            {
                diagonal[i] += n[i] * n[i] * det * w;
            }
        }

        var sum = diagonal.Sum();
        return diagonal.Select(x => density * volume * x / sum).ToArray();
    }

    /// <summary>Forças nodais de uma força por área uniforme numa face.</summary>
/// <summary>Normal de fora de uma face (unitária), pela face tomada como plana.</summary>
    public double[] OutwardNormal(int face)
    {
        var nodes = _solid.Faces[face];
        double[] a = { _x[nodes[1]][0] - _x[nodes[0]][0], _x[nodes[1]][1] - _x[nodes[0]][1], _x[nodes[1]][2] - _x[nodes[0]][2] };
        double[] b = { _x[nodes[2]][0] - _x[nodes[0]][0], _x[nodes[2]][1] - _x[nodes[0]][1], _x[nodes[2]][2] - _x[nodes[0]][2] };
        double[] n = { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        var length = Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
        var corners = _count == 10 ? 4 : _count;
        var outward = 0.0;
        for (var c = 0; c < 3; c++)
        {
            n[c] /= length;
            outward += n[c] * (_x[nodes[0]][c] - Enumerable.Range(0, corners).Average(i => _x[i][c]));
        }

        return outward >= 0 ? n : new[] { -n[0], -n[1], -n[2] };
    }

    /// <summary>
    /// Forças nodais da pressão numa face (positiva comprime, contra a normal de fora), integrando a normal ponto a
    /// ponto: na face curva do tetraedro de 10 nós (ou na face empenada do hexaedro) a normal muda ao longo da face.
    /// </summary>
    public double[] FacePressure(int face, double pressure)
    {
        var nodes = _solid.Faces[face];
        var x = nodes.Select(i => _x[i]).ToArray();
        var local = FollowerPressure.Forces(x, Enumerable.Repeat(-pressure, nodes.Length).ToArray());
        var f = new double[Size];
        for (var i = 0; i < nodes.Length; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                f[3 * nodes[i] + c] = local[3 * i + c];
            }
        }

        return f;
    }

    public double[] FaceLoad(int face, double[] traction)
    {
        var nodes = _solid.Faces[face];
        var f = new double[Size];
        static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        static double Norm(double[] a) => Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
        double[] Sub(int a, int b) => new[] { _x[a][0] - _x[b][0], _x[a][1] - _x[b][1], _x[a][2] - _x[b][2] };

        var share = new double[nodes.Length];
        if (nodes.Length == 4)
        {
            // Face bilinear: Gauss 2 × 2.
            var g = 1 / Math.Sqrt(3);
            double[] sx = { -1, 1, 1, -1 }, sy = { -1, -1, 1, 1 };
            foreach (var a in new[] { -g, g })
            {
                foreach (var b in new[] { -g, g })
                {
                    var tangentA = new double[3];
                    var tangentB = new double[3];
                    var shape = new double[4];
                    for (var i = 0; i < 4; i++)
                    {
                        shape[i] = (1 + sx[i] * a) * (1 + sy[i] * b) / 4;
                        for (var c = 0; c < 3; c++)
                        {
                            tangentA[c] += sx[i] * (1 + sy[i] * b) / 4 * _x[nodes[i]][c];
                            tangentB[c] += sy[i] * (1 + sx[i] * a) / 4 * _x[nodes[i]][c];
                        }
                    }

                    var area = Norm(Cross(tangentA, tangentB));
                    for (var i = 0; i < 4; i++)
                    {
                        share[i] += shape[i] * area;
                    }
                }
            }
        }
        else
        {
            var area = Norm(Cross(Sub(nodes[1], nodes[0]), Sub(nodes[2], nodes[0]))) / 2;
            if (nodes.Length == 3)
            {
                share[0] = share[1] = share[2] = area / 3;
            }
            else
            {
                // Triângulo quadrático, curvo se os nós de meio de lado saem do plano dos vértices: ∫ N·|∂x/∂r × ∂x/∂s|
                // pela regra de 6 pontos de grau 4 (no triângulo plano: nada nos cantos, um terço em cada meio de lado).
                foreach (var (shape, dr, ds, weight) in FollowerPressure.Quadratic6())
                {
                    var g1 = new double[3];
                    var g2 = new double[3];
                    for (var i = 0; i < 6; i++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            g1[c] += dr[i] * _x[nodes[i]][c];
                            g2[c] += ds[i] * _x[nodes[i]][c];
                        }
                    }

                    var jacobian = Norm(Cross(g1, g2));
                    for (var i = 0; i < 6; i++)
                    {
                        share[i] += weight * shape[i] * jacobian;
                    }
                }
            }
        }

        for (var i = 0; i < nodes.Length; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                f[3 * nodes[i] + c] = share[i] * traction[c];
            }
        }

        return f;
    }

    /// <summary>
    /// Rigidez geométrica (tensão inicial): g[i, j] = ∫ ∇Nᵢᵀ·σ·∇Nⱼ dV, o mesmo coeficiente nas três translações
    /// (Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, cap. de rigidez de tensão).
    /// </summary>
    public double[,] Geometric(SolidStress stress)
    {
        double[,] sigma =
        {
            { stress.Sx, stress.Sxy, stress.Szx },
            { stress.Sxy, stress.Sy, stress.Syz },
            { stress.Szx, stress.Syz, stress.Sz },
        };
        var g = new double[_count, _count];
        foreach (var (p, w) in Points())
        {
            var (_, d) = Natural(p);
            var (inv, det) = Jacobian(d);
            var dx = new double[_count, 3];
            for (var i = 0; i < _count; i++)
            {
                for (var c = 0; c < 3; c++)
                {
                    dx[i, c] = inv[c, 0] * d[i, 0] + inv[c, 1] * d[i, 1] + inv[c, 2] * d[i, 2];
                }
            }

            for (var i = 0; i < _count; i++)
            {
                for (var j = 0; j < _count; j++)
                {
                    var sum = 0.0;
                    for (var a = 0; a < 3; a++)
                    {
                        for (var b = 0; b < 3; b++)
                        {
                            sum += dx[i, a] * sigma[a, b] * dx[j, b];
                        }
                    }

                    g[i, j] += sum * det * w;
                }
            }
        }

        return g;
    }

    /// <summary>
    /// Menor det F (razão entre o volume deformado e o inicial) entre os pontos de integração na última chamada de
    /// <see cref="LargeDisplacement"/>, e o índice do ponto. Valor nulo ou negativo é elemento esmagado ou invertido:
    /// a lei de Saint-Venant–Kirchhoff não distingue F de −F (a energia depende só de FᵀF), de modo que o equilíbrio
    /// pode convergir num estado invertido com a tensão de sinal trocado; quem chama deve rejeitar o passo.
    /// </summary>
    internal (double Det, int Point) LargestCompression { get; private set; } = (1, -1);

    /// <summary>
    /// Grandes deslocamentos e grandes rotações com deformações moderadas (formulação lagrangiana total, material de
    /// Saint-Venant–Kirchhoff): em cada ponto de integração F = I + ∂u/∂X, E = ½·(Fᵀ·F − I) e S = D·E; a força
    /// interna é ∫ F·S·∇N dV e a tangente soma a parcela do material (Bᵀ·D·B com B dependente de F) e a geométrica
    /// (∇Nᵢ·S·∇Nⱼ). Bathe, Finite Element Procedures, 1996, cap. 6. No hexaedro o gradiente de deslocamentos recebe
    /// os mesmos modos incompatíveis da análise linear (gradiente melhorado; Simo e Armero, "Geometrically non-linear
    /// enhanced strain mixed methods and the method of incompatible modes", IJNME, 1992): os nove parâmetros internos
    /// são achados por Newton dentro do elemento, a cada avaliação, e condensados da tangente.
    /// Devolve também a tensão de Cauchy no centro do elemento. Com <paramref name="free"/>, a deformação livre de cada
    /// ponto (fluência e retração, nas componentes de Green) é descontada antes da lei do material; com
    /// <paramref name="strains"/>, a deformação de Green total de cada ponto é gravada. O menor det F dos pontos fica em
    /// <see cref="LargestCompression"/>.
    /// </summary>
    public (double[] Force, double[,] Tangent, SolidStress Center) LargeDisplacement(
        double[] u, SolidPlasticMaterial? law = null, double[][]? committed = null, double[][]? trial = null,
        double[][]? free = null, double[][]? strains = null)
    {
        var elasticModulus = _solid.Material.ElasticModulus;
        var poisson = _solid.PoissonRatio;
        var enhanced = _count == 8;
        var functions = _count + (enhanced ? 3 : 0);
        var total = 3 * functions;
        _enhanced ??= new double[9];
        var (_, d0) = Natural(new double[3]);
        var (inv0, det0) = Jacobian(d0);
        (double Det, int Point) minDet = (double.PositiveInfinity, -1);

        (double[,] B, double[] S, double[,] Dx, double[,] F, double Det, double[,] D) At(double[] p, double[] all, int index = -1)
        {
            var (_, d) = Natural(p);
            var (inv, det) = Jacobian(d);
            var dx = new double[functions, 3];
            for (var i = 0; i < _count; i++)
            {
                for (var c = 0; c < 3; c++)
                {
                    dx[i, c] = inv[c, 0] * d[i, 0] + inv[c, 1] * d[i, 1] + inv[c, 2] * d[i, 2];
                }
            }

            if (enhanced)
            {
                // Modos 1 − ξ², 1 − η², 1 − ζ², com o jacobiano do centro e o fator det J0/det J.
                for (var m = 0; m < 3; m++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        dx[_count + m, c] = inv0[c, m] * (-2 * p[m]) * det0 / det;
                    }
                }
            }

            var f = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (var i = 0; i < functions; i++)
            {
                for (var a = 0; a < 3; a++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        f[a, c] += all[3 * i + a] * dx[i, c];
                    }
                }
            }

            if (index >= 0)
            {
                var detF = f[0, 0] * (f[1, 1] * f[2, 2] - f[1, 2] * f[2, 1])
                    - f[0, 1] * (f[1, 0] * f[2, 2] - f[1, 2] * f[2, 0])
                    + f[0, 2] * (f[1, 0] * f[2, 1] - f[1, 1] * f[2, 0]);
                if (!(detF >= minDet.Det))
                {
                    minDet = (detF, index);
                }
            }

            // Deformação de Green (cisalhamentos de engenharia) e 2ª tensão de Piola-Kirchhoff.
            double C(int a, int b) => f[0, a] * f[0, b] + f[1, a] * f[1, b] + f[2, a] * f[2, b];
            double[] strain = { 0.5 * (C(0, 0) - 1), 0.5 * (C(1, 1) - 1), 0.5 * (C(2, 2) - 1), C(0, 1), C(1, 2), C(2, 0) };
            if (index >= 0)
            {
                if (strains is not null)
                {
                    strains[index] = (double[])strain.Clone();
                }

                if (free is not null)
                {
                    for (var r = 0; r < 6; r++)
                    {
                        strain[r] -= free[index][r];
                    }
                }
            }

            var stress = new double[6];
            var tangentModuli = _d;
            if (law is not null && index >= 0)
            {
                // Plasticidade nas medidas de Green e de Piola-Kirchhoff: grandes rotações, deformações pequenas.
                (stress, tangentModuli) = ConstitutiveUpdate(strain, committed![index], trial![index], law, elasticModulus, poisson);
            }
            else
            {
                for (var r = 0; r < 6; r++)
                {
                    for (var c = 0; c < 6; c++)
                    {
                        stress[r] += _d[r, c] * strain[c];
                    }
                }
            }

            var b = new double[6, total];
            for (var i = 0; i < functions; i++)
            {
                for (var a = 0; a < 3; a++)
                {
                    var column = 3 * i + a;
                    b[0, column] = f[a, 0] * dx[i, 0];
                    b[1, column] = f[a, 1] * dx[i, 1];
                    b[2, column] = f[a, 2] * dx[i, 2];
                    b[3, column] = f[a, 0] * dx[i, 1] + f[a, 1] * dx[i, 0];
                    b[4, column] = f[a, 1] * dx[i, 2] + f[a, 2] * dx[i, 1];
                    b[5, column] = f[a, 2] * dx[i, 0] + f[a, 0] * dx[i, 2];
                }
            }

            return (b, stress, dx, f, det, tangentModuli);
        }

        (double[] Force, double[,] Tangent) Integrate(double[] all)
        {
            var force = new double[total];
            var tangent = new double[total, total];
            var point = 0;
            minDet = (double.PositiveInfinity, -1);
            foreach (var (p, w) in Points())
            {
                var (b, stress, dx, _, det, moduli) = At(p, all, point++);
                var weight = det * w;
                double[,] s3 =
                {
                    { stress[0], stress[3], stress[5] },
                    { stress[3], stress[1], stress[4] },
                    { stress[5], stress[4], stress[2] },
                };
                var db = new double[6, total];
                for (var r = 0; r < 6; r++)
                {
                    for (var c = 0; c < total; c++)
                    {
                        for (var q = 0; q < 6; q++)
                        {
                            db[r, c] += moduli[r, q] * b[q, c];
                        }
                    }
                }

                for (var i = 0; i < total; i++)
                {
                    for (var r = 0; r < 6; r++)
                    {
                        force[i] += b[r, i] * stress[r] * weight;
                    }

                    for (var j = 0; j < total; j++)
                    {
                        var sum = 0.0;
                        for (var r = 0; r < 6; r++)
                        {
                            sum += b[r, i] * db[r, j];
                        }

                        tangent[i, j] += sum * weight;
                    }
                }

                for (var i = 0; i < functions; i++)
                {
                    for (var j = 0; j < functions; j++)
                    {
                        var g = 0.0;
                        for (var a = 0; a < 3; a++)
                        {
                            for (var c = 0; c < 3; c++)
                            {
                                g += dx[i, a] * s3[a, c] * dx[j, c];
                            }
                        }

                        for (var a = 0; a < 3; a++)
                        {
                            tangent[3 * i + a, 3 * j + a] += g * weight;
                        }
                    }
                }
            }

            return (force, tangent);
        }

        var all = new double[total];
        u.CopyTo(all, 0);
        double[] forceAll;
        double[,] tangentAll;
        if (!enhanced)
        {
            (forceAll, tangentAll) = Integrate(all);
        }
        else
        {
            // Newton local nos parâmetros dos modos incompatíveis: a força conjugada a eles tem de ser nula.
            _enhanced.CopyTo(all, Size);
            var iteration = 0;
            while (true)
            {
                (forceAll, tangentAll) = Integrate(all);
                var scale = Math.Max(forceAll.Take(Size).Max(Math.Abs), 1e-300);
                var worst = 0.0;
                for (var i = 0; i < 9; i++)
                {
                    worst = Math.Max(worst, Math.Abs(forceAll[Size + i]));
                }

                if (worst <= 1e-11 * scale + 1e-14 * Math.Abs(tangentAll[0, 0]))
                {
                    break;
                }

                // Sem convergência local a força do elemento não corresponde a modos incompatíveis em equilíbrio: o estado
                // não pode ser aceito como convergido (o laço global confere o sinal).
                if (++iteration > 25)
                {
                    LocalConvergence.Fail($"modos incompatíveis do sólido {_solid.Id} (resíduo {worst:G3} contra {scale:G3})");
                    break;
                }

                var kaa = new double[9, 9];
                var rhs = new double[9];
                for (var i = 0; i < 9; i++)
                {
                    rhs[i] = -forceAll[Size + i];
                    for (var j = 0; j < 9; j++)
                    {
                        kaa[i, j] = tangentAll[Size + i, Size + j];
                    }
                }

                var step = Linear.DenseLu.Solve(kaa, rhs);
                for (var i = 0; i < 9; i++)
                {
                    all[Size + i] += step[i];
                }
            }

            Array.Copy(all, Size, _enhanced, 0, 9);
        }

        var force = forceAll.Take(Size).ToArray();
        var tangent = new double[Size, Size];
        if (!enhanced)
        {
            tangent = tangentAll;
        }
        else
        {
            // Condensação: K = Kuu − Kua·Kaa⁻¹·Kau.
            var kaa = new double[9, 9];
            for (var i = 0; i < 9; i++)
            {
                for (var j = 0; j < 9; j++)
                {
                    kaa[i, j] = tangentAll[Size + i, Size + j];
                }
            }

            var x = new double[9, Size];
            var column = new double[9];
            for (var c = 0; c < Size; c++)
            {
                for (var i = 0; i < 9; i++)
                {
                    column[i] = tangentAll[Size + i, c];
                }

                var solution = Linear.DenseLu.Solve(kaa, column);
                for (var i = 0; i < 9; i++)
                {
                    x[i, c] = solution[i];
                }
            }

            for (var i = 0; i < Size; i++)
            {
                for (var j = 0; j < Size; j++)
                {
                    var value = tangentAll[i, j];
                    for (var m = 0; m < 9; m++)
                    {
                        value -= tangentAll[i, Size + m] * x[m, j];
                    }

                    tangent[i, j] = value;
                }
            }
        }

        LargestCompression = minDet;

        // Tensão de Cauchy, σ = F·S·Fᵀ/det F (o passo com det F ≤ 0 é rejeitado por quem chama): no centro do elemento; com plasticidade, a média dos pontos de integração
        // (o centro não tem estado guardado), e também com deformação livre (que é dada por ponto).
        var cauchy = new double[3, 3];
        void Push(double[] sc, double[,] fc, double share)
        {
            double[,] s = { { sc[0], sc[3], sc[5] }, { sc[3], sc[1], sc[4] }, { sc[5], sc[4], sc[2] } };
            var detF = fc[0, 0] * (fc[1, 1] * fc[2, 2] - fc[1, 2] * fc[2, 1])
                - fc[0, 1] * (fc[1, 0] * fc[2, 2] - fc[1, 2] * fc[2, 0])
                + fc[0, 2] * (fc[1, 0] * fc[2, 1] - fc[1, 1] * fc[2, 0]);
            for (var a = 0; a < 3; a++)
            {
                for (var c = 0; c < 3; c++)
                {
                    for (var m = 0; m < 3; m++)
                    {
                        for (var n = 0; n < 3; n++)
                        {
                            cauchy[a, c] += share * fc[a, m] * s[m, n] * fc[c, n] / detF;
                        }
                    }
                }
            }
        }

        if (law is null && free is null)
        {
            var (_, sc, _, fc, _, _) = At(_count == 8 ? new double[3] : new[] { 0.25, 0.25, 0.25 }, all);
            Push(sc, fc, 1);
        }
        else
        {
            var sampled = Points().Select((pw, i) => (At(pw.P, all, i), pw.W)).ToList();
            var volume = sampled.Sum(x => x.Item1.Det * x.W);
            foreach (var (at, w) in sampled)
            {
                Push(at.S, at.F, at.Det * w / volume);
            }
        }

        return (force, tangent, new SolidStress(_solid.Id, cauchy[0, 0], cauchy[1, 1], cauchy[2, 2], cauchy[0, 1], cauchy[1, 2], cauchy[2, 0]));
    }

    /// <summary>
    /// Fissura distribuída de direção fixa (ver <see cref="SolidPlasticMaterial.FixedCrack"/>). Estado: eixos da fissura
    /// (n1, n2; n3 = n1 × n2), indicador de fissuração e a maior deformação equivalente de cada eixo. A tangente é a das
    /// diferenças centrais da própria atualização.
    /// </summary>
    internal static (double[] Stress, double[,] Tangent) FixedCrackUpdate(
        double[] strain, double[] old, double[] state, SolidPlasticMaterial law, double e, double nu)
    {
        var stress = CrackStress(strain, old, state, law, e, nu);
        var tangent = new double[6, 6];
        var scratch = new double[state.Length];
        var step = 1e-7 * Math.Max(strain.Max(Math.Abs), law.TensileStrength!.Value / e);
        for (var c = 0; c < 6; c++)
        {
            var plus = (double[])strain.Clone();
            var minus = (double[])strain.Clone();
            plus[c] += step;
            minus[c] -= step;
            var sp = CrackStress(plus, old, scratch, law, e, nu);
            var sm = CrackStress(minus, old, scratch, law, e, nu);
            for (var r = 0; r < 6; r++)
            {
                tangent[r, c] = (sp[r] - sm[r]) / (2 * step);
            }
        }

        return (stress, tangent);
    }

    private static double[] CrackStress(double[] strain, double[] old, double[] state, SolidPlasticMaterial law, double e, double nu)
    {
        var lame = e * nu / ((1 + nu) * (1 - 2 * nu));
        var g = e / (2 * (1 + nu));
        double[,] Tensor(double[] v, double shearFactor) =>
            new[,] { { v[0], shearFactor * v[3], shearFactor * v[5] }, { shearFactor * v[3], v[1], shearFactor * v[4] }, { shearFactor * v[5], shearFactor * v[4], v[2] } };

        // Tensão elástica (tensor) da deformação (tensor, com metade dos cisalhamentos de engenharia).
        double[,] Elastic(double[,] eps)
        {
            var trace = eps[0, 0] + eps[1, 1] + eps[2, 2];
            var s = new double[3, 3];
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                {
                    s[i, j] = 2 * g * eps[i, j] + (i == j ? lame * trace : 0);
                }
            }

            return s;
        }

        var epsilon = Tensor(strain, 0.5);
        var elastic = Elastic(epsilon);
        old.CopyTo(state, 0);
        var ft = law.TensileStrength!.Value;
        if (law.RotatingCrack)
        {
            return RotatingCrackStress(elastic, old, state, law, e);
        }

        double[] n1, n2;
        if (old[6] == 0)
        {
            var (values, vectors) = Symmetric3(elastic);
            if (values[0] <= ft)
            {
                return new[] { elastic[0, 0], elastic[1, 1], elastic[2, 2], elastic[0, 1], elastic[1, 2], elastic[2, 0] };
            }

            n1 = vectors[0];
            n2 = vectors[1];
            state[0] = n1[0]; state[1] = n1[1]; state[2] = n1[2];
            state[3] = n2[0]; state[4] = n2[1]; state[5] = n2[2];
            state[6] = 1;
        }
        else
        {
            n1 = new[] { old[0], old[1], old[2] };
            n2 = new[] { old[3], old[4], old[5] };
        }

        var n3 = new[] { n1[1] * n2[2] - n1[2] * n2[1], n1[2] * n2[0] - n1[0] * n2[2], n1[0] * n2[1] - n1[1] * n2[0] };
        var axes = new[] { n1, n2, n3 };
        // Tensões nos eixos da fissura: s_ij = ni·σ·nj.
        var local = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                for (var a = 0; a < 3; a++)
                {
                    for (var b = 0; b < 3; b++)
                    {
                        local[i, j] += axes[i][a] * elastic[a, b] * axes[j][b];
                    }
                }
            }
        }

        // Faixa de fissuração: ε = σ/E + ε_cr, com σ = ft·(1 − ε_cr/Δ) e Δ = 2·Gf/(ft·h); logo, na deformação total,
        // σ = ft·(1 − ε/Δ)/(1 − ft/(E·Δ)) até zerar em ε = Δ. Com h grande demais (Δ ≤ ft/E) o ramo voltaria para trás:
        // aí a queda fica vertical.
        var et = ft / e;
        var delta = 2 * law.FractureEnergy / (ft * law.CharacteristicLength);
        double Soft(double x) => x <= et ? e * x : delta <= et ? 0 : Math.Max(ft * (1 - x / delta) / (1 - et / delta), 0);
        var cracked = new bool[3];
        for (var i = 0; i < 3; i++)
        {
            var equivalent = local[i, i] / e;
            var max = old[7 + i];
            if (equivalent >= max && equivalent > et)
            {
                local[i, i] = Soft(equivalent);
                state[7 + i] = equivalent;
            }
            else if (max > et && equivalent > 0)
            {
                local[i, i] = Soft(max) / max * equivalent;
            }

            cracked[i] = Math.Max(max, state[7 + i]) > et;
        }

        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                if (i != j && (cracked[i] || cracked[j]))
                {
                    local[i, j] *= law.ShearRetention;
                }
            }
        }

        // De volta aos eixos globais: σ = Σ s_ij·ni ⊗ nj.
        var global = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                for (var a = 0; a < 3; a++)
                {
                    for (var b = 0; b < 3; b++)
                    {
                        global[a, b] += axes[i][a] * local[i, j] * axes[j][b];
                    }
                }
            }
        }

        return new[] { global[0, 0], global[1, 1], global[2, 2], global[0, 1], global[1, 2], global[2, 0] };
    }

    /// <summary>
    /// Fissura girante: eixos principais da tensão elástica (os da deformação, no material isótropo) a cada chamada;
    /// em cada eixo, a lei uniaxial da deformação equivalente ε̃ = σ_elástica/E, com o maior valor de tração
    /// (posições 7 a 9) e de compressão (10 a 12) já atingido por eixo.
    /// </summary>
    private static double[] RotatingCrackStress(double[,] elastic, double[] old, double[] state, SolidPlasticMaterial law, double e)
    {
        var ft = law.TensileStrength!.Value;
        var fc = law.YieldStress;
        var h = law.CharacteristicLength;
        var et = ft / e;
        var delta = 2 * law.FractureEnergy / (ft * h);
        double Soft(double x) => x <= et ? e * x : delta <= et ? 0 : Math.Max(ft * (1 - x / delta) / (1 - et / delta), 0);
        double Crush(double x, double f)
        {
            var peak = 2 * f / e;
            if (x <= peak)
            {
                var r = x / peak;
                return f * (2 * r - r * r);
            }

            var crushing = law.CompressiveFractureEnergy > 0 ? 2 * law.CompressiveFractureEnergy / (f * h) : 0;
            return crushing <= peak ? 0 : Math.Max(f * (crushing - x) / (crushing - peak), 0);
        }

        var (values, vectors) = Symmetric3(elastic);
        var strength = new double[3];
        for (var i = 0; i < 3; i++)
        {
            strength[i] = fc;
            if (law.CompressionSoftening)
            {
                // Tração transversal: maior deformação equivalente positiva dos outros eixos (Vecchio e Collins, 1986).
                var tension = Enumerable.Range(0, 3).Where(j => j != i).Max(j => Math.Max(values[j] / e, 0));
                strength[i] *= Math.Min(1, 1 / (0.8 + 0.34 * tension / (2 * fc / e)));
            }
        }

        double[] Principal(double[] f)
        {
            var principal = new double[3];
            for (var i = 0; i < 3; i++)
            {
                var equivalent = values[i] / e;
                if (equivalent >= 0)
                {
                    var max = old[7 + i];
                    if (equivalent >= max && equivalent > et)
                    {
                        principal[i] = Soft(equivalent);
                        state[7 + i] = equivalent;
                    }
                    else
                    {
                        principal[i] = max > et ? Soft(max) / max * equivalent : e * equivalent;
                    }
                }
                else if (law.CompressiveFractureEnergy <= 0)
                {
                    principal[i] = e * equivalent;
                }
                else
                {
                    var x = -equivalent;
                    var max = old[10 + i];
                    if (x >= max)
                    {
                        principal[i] = -Crush(x, f[i]);
                        state[10 + i] = x;
                    }
                    else
                    {
                        principal[i] = -Crush(max, f[i]) / max * x;
                    }
                }
            }

            return principal;
        }

        var principal = Principal(strength);
        if (law.Confinement && law.CompressiveFractureEnergy > 0)
        {
            // Confinamento pela tensão lateral da primeira passada (Richart, Brandtzaeg e Brown, 1928).
            var first = principal;
            for (var i = 0; i < 3; i++)
            {
                strength[i] += 4.1 * Enumerable.Range(0, 3).Where(j => j != i).Min(j => Math.Max(-first[j], 0));
            }

            principal = Principal(strength);
        }

        state[6] = 1;
        var global = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var a = 0; a < 3; a++)
            {
                for (var b = 0; b < 3; b++)
                {
                    global[a, b] += principal[i] * vectors[i][a] * vectors[i][b];
                }
            }
        }

        return new[] { global[0, 0], global[1, 1], global[2, 2], global[0, 1], global[1, 2], global[2, 0] };
    }

    /// <summary>Autovalores (decrescentes) e autovetores de uma matriz simétrica 3 × 3, pelo método de Jacobi.</summary>
    internal static (double[] Values, double[][] Vectors) Symmetric3(double[,] m)
    {
        var a = (double[,])m.Clone();
        var v = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        for (var sweep = 0; sweep < 50; sweep++)
        {
            var off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
            if (off < 1e-15 * (Math.Abs(a[0, 0]) + Math.Abs(a[1, 1]) + Math.Abs(a[2, 2]) + 1e-300))
            {
                break;
            }

            foreach (var (p, q) in new[] { (0, 1), (0, 2), (1, 2) })
            {
                if (a[p, q] == 0)
                {
                    continue;
                }

                var theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                var t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                var c = 1 / Math.Sqrt(t * t + 1);
                var s = t * c;
                for (var k = 0; k < 3; k++)
                {
                    var akp = a[k, p];
                    var akq = a[k, q];
                    a[k, p] = c * akp - s * akq;
                    a[k, q] = s * akp + c * akq;
                }

                for (var k = 0; k < 3; k++)
                {
                    var apk = a[p, k];
                    var aqk = a[q, k];
                    a[p, k] = c * apk - s * aqk;
                    a[q, k] = s * apk + c * aqk;
                }

                for (var k = 0; k < 3; k++)
                {
                    var vkp = v[k, p];
                    var vkq = v[k, q];
                    v[k, p] = c * vkp - s * vkq;
                    v[k, q] = s * vkp + c * vkq;
                }
            }
        }

        var order = new[] { 0, 1, 2 }.OrderByDescending(i => a[i, i]).ToArray();
        return (order.Select(i => a[i, i]).ToArray(), order.Select(i => new[] { v[0, i], v[1, i], v[2, i] }).ToArray());
    }

    /// <summary>Número de pontos de integração do elemento.</summary>
    public int PointCount => Points().Count();

    /// <summary>
    /// Atualização da tensão num ponto: deformação total → tensão e matriz tangente, com o estado guardado
    /// (seis deformações plásticas, cisalhamentos de engenharia, e a deformação plástica acumulada). Von Mises:
    /// retorno radial com tangente consistente. Drucker–Prager (α·I1 + √J2 = k, com k linear na plastificação): retorno ao cone
    /// ou ao vértice, fluxo com dilatância β = ψ·α, tangente por diferenças centrais da própria atualização.
    /// </summary>
    internal static (double[] Stress, double[,] Tangent) ConstitutiveUpdate(
        double[] strain, double[] old, double[] state, SolidPlasticMaterial law, double e, double nu)
    {
        if (law.SmearedCrackModel)
        {
            return FixedCrackUpdate(strain, old, state, law, e, nu);
        }

        var g = e / (2 * (1 + nu));
        var bulk = e / (3 * (1 - 2 * nu));
        var d = new double[6, 6];
        for (var r = 0; r < 6; r++)
        {
            for (var c = 0; c < 6; c++)
            {
                d[r, c] = r < 3 && c < 3 ? bulk + 2 * g * ((r == c ? 1.0 : 0.0) - 1.0 / 3) : r == c ? g : 0.0;
            }
        }

        (double[] Stress, bool Plastic, double Theta, double ThetaBar, double[] Deviator, double Norm) Return(double[] total, double[] target)
        {
            var elastic = new double[6];
            for (var r = 0; r < 6; r++)
            {
                elastic[r] = total[r] - old[r];
            }

            var trace = elastic[0] + elastic[1] + elastic[2];
            var deviator = new[]
            {
                2 * g * (elastic[0] - trace / 3), 2 * g * (elastic[1] - trace / 3), 2 * g * (elastic[2] - trace / 3),
                g * elastic[3], g * elastic[4], g * elastic[5],
            };
            var norm = Math.Sqrt(
                deviator[0] * deviator[0] + deviator[1] * deviator[1] + deviator[2] * deviator[2]
                + 2 * (deviator[3] * deviator[3] + deviator[4] * deviator[4] + deviator[5] * deviator[5]));
            var stress = new double[6];
            old.CopyTo(target, 0);
            if (law.TensileStrength is { } tensile)
            {
                // Drucker–Prager pelas resistências uniaxiais: α = (fc − ft)/(√3·(fc + ft)), k = 2·fc·ft/(√3·(fc + ft)).
                var compressive = law.YieldStress;
                var alpha = (compressive - tensile) / (Math.Sqrt(3) * (compressive + tensile));
                var initial = 2 * compressive * tensile / (Math.Sqrt(3) * (compressive + tensile));
                var beta = law.Dilatancy * alpha;
                // Encruamento (ou amolecimento) da coesão: k = k0 + h·λ, limitado embaixo pela fração residual. O
                // módulo informado é dft/dεp na tração uniaxial, em que ft = k/(α + 1/√3) e dεp = dλ·(1/√3 + β).
                var root = 1 / Math.Sqrt(3);
                var h = law.HardeningModulus * (alpha + root) * (root + beta);
                var floor = law.ResidualStrength * initial;
                var k = Math.Max(floor, initial + h * old[6]);
                var first = 3 * bulk * trace;
                var q = norm / Math.Sqrt(2);
                var f = alpha * first + q - k;
                if (f <= 0)
                {
                    for (var r = 0; r < 6; r++)
                    {
                        stress[r] = deviator[r] + (r < 3 ? bulk * trace : 0);
                    }

                    return (stress, false, 1, 0, deviator, norm);
                }

                var active = k > floor || h > 0 ? h : 0.0;
                if (g + 9 * bulk * alpha * beta + active <= 0)
                {
                    throw new ArgumentException("Drucker–Prager: o amolecimento é mais brusco que a descarga elástica; reduza o módulo de amolecimento.");
                }

                var slip = f / (g + 9 * bulk * alpha * beta + active);
                if (k + active * slip < floor)
                {
                    // Chegou ao valor residual dentro do passo: o resto do retorno é com a coesão residual.
                    slip = (alpha * first + q - floor) / (g + 9 * bulk * alpha * beta);
                    k = floor;
                }
                else
                {
                    k += active * slip;
                }

                double factor, invariant;
                if (q - g * slip >= 0)
                {
                    factor = q > 0 ? 1 - g * slip / q : 0;
                    invariant = first - 9 * bulk * beta * slip;
                }
                else
                {
                    // Vértice do cone: tensão hidrostática k/α.
                    factor = 0;
                    invariant = k / alpha;
                }

                for (var r = 0; r < 6; r++)
                {
                    stress[r] = factor * deviator[r] + (r < 3 ? invariant / 3 : 0);
                    // Δεp = C⁻¹·(σ_tentativa − σ).
                    target[r] = old[r] + (1 - factor) * deviator[r] / (r < 3 ? 2 * g : g) + (r < 3 ? (first - invariant) / (9 * bulk) : 0);
                }

                target[6] = old[6] + slip;
                return (stress, true, 1, 0, deviator, norm);
            }

            var equivalent = Math.Sqrt(1.5) * norm;
            var excess = equivalent - (law.YieldStress + law.HardeningModulus * old[6]);
            double theta = 1, thetaBar = 0, gamma = 0;
            if (excess > 0)
            {
                gamma = excess / (3 * g + law.HardeningModulus);
                theta = 1 - 3 * g * gamma / equivalent;
                thetaBar = 3 * g / (3 * g + law.HardeningModulus) - (1 - theta);
            }

            for (var r = 0; r < 6; r++)
            {
                stress[r] = theta * deviator[r] + (r < 3 ? bulk * trace : 0);
                // Δεp = Δγ·(3/2)·s/q; nos cisalhamentos de engenharia, o dobro.
                target[r] = old[r] + (excess > 0 ? gamma * 1.5 * deviator[r] / equivalent * (r < 3 ? 1 : 2) : 0);
            }

            target[6] = old[6] + gamma;
            return (stress, excess > 0, theta, thetaBar, deviator, norm);
        }

        var (result, plastic, th, thBar, dev, devNorm) = Return(strain, state);
        if (!plastic)
        {
            return (result, d);
        }

        if (law.TensileStrength is null)
        {
            for (var r = 0; r < 6; r++)
            {
                for (var c = 0; c < 6; c++)
                {
                    var value = r < 3 && c < 3 ? bulk + 2 * g * th * ((r == c ? 1.0 : 0.0) - 1.0 / 3) : r == c ? g * th : 0.0;
                    d[r, c] = value - 2 * g * thBar * dev[r] * dev[c] / (devNorm * devNorm);
                }
            }

            return (result, d);
        }

        var scratch = new double[7];
        var step = 1e-8 * Math.Max(1.0, law.YieldStress / e * 1e4);
        for (var c = 0; c < 6; c++)
        {
            var plus = (double[])strain.Clone();
            var minus = (double[])strain.Clone();
            plus[c] += step;
            minus[c] -= step;
            var up = Return(plus, scratch).Stress;
            var down = Return(minus, scratch).Stress;
            for (var r = 0; r < 6; r++)
            {
                d[r, c] = (up[r] - down[r]) / (2 * step);
            }
        }

        // Com fluxo não associado a tangente não é simétrica; fica a parte simétrica (as resoluções são simétricas),
        // o que custa iterações, não precisão: o resíduo é o exato.
        for (var r = 0; r < 6; r++)
        {
            for (var c = r + 1; c < 6; c++)
            {
                d[r, c] = d[c, r] = 0.5 * (d[r, c] + d[c, r]);
            }
        }

        return (result, d);
    }

    /// <summary>
    /// Plasticidade de von Mises com encruamento isótropo linear, em pequenas deformações: em cada ponto de integração
    /// a tensão é obtida pelo retorno radial e a tangente é a consistente (Simo e Hughes, Computational Inelasticity,
    /// 1998, cap. 3). O estado de cada ponto são as seis deformações plásticas (cisalhamentos de engenharia) e a
    /// deformação plástica equivalente. No hexaedro a parte volumétrica da deformação é a média do elemento (B-barra;
    /// Hughes, 1980), para o escoamento a volume constante não travar o elemento.
    /// Devolve a força interna, a tangente, a tensão média e a deformação plástica equivalente média.
    /// </summary>
    public (double[] Force, double[,] Tangent, SolidStress Mean, double Plastic) Plasticity(
        double[] u, SolidPlasticMaterial law, double[][] committed, double[][] trial)
    {
        var force = new double[Size];
        var tangent = new double[Size, Size];
        var e = _solid.Material.ElasticModulus;
        var nu = _solid.PoissonRatio;
        var points = Points().ToList();
        var matrices = points.Select(p => StrainMatrix(p.P, false)).ToList();
        if (_count == 8)
        {
            // B-barra: troca o traço da deformação de cada ponto pela média no volume.
            var mean = new double[Size];
            var volume = 0.0;
            foreach (var ((b, det), (_, w)) in matrices.Zip(points))
            {
                volume += det * w;
                for (var c = 0; c < Size; c++)
                {
                    mean[c] += (b[0, c] + b[1, c] + b[2, c]) * det * w;
                }
            }

            foreach (var (b, _) in matrices)
            {
                for (var c = 0; c < Size; c++)
                {
                    var correction = (mean[c] / volume - (b[0, c] + b[1, c] + b[2, c])) / 3;
                    b[0, c] += correction;
                    b[1, c] += correction;
                    b[2, c] += correction;
                }
            }
        }

        var sum = new double[6];
        double total = 0, plastic = 0;
        for (var index = 0; index < points.Count; index++)
        {
            var (b, det) = matrices[index];
            var weight = det * points[index].W;
            var strain = new double[6];
            for (var r = 0; r < 6; r++)
            {
                for (var c = 0; c < Size; c++)
                {
                    strain[r] += b[r, c] * u[c];
                }
            }

            var state = trial[index];
            var (stress, d) = ConstitutiveUpdate(strain, committed[index], state, law, e, nu);

            var db = new double[6, Size];
            for (var r = 0; r < 6; r++)
            {
                for (var c = 0; c < Size; c++)
                {
                    for (var q = 0; q < 6; q++)
                    {
                        db[r, c] += d[r, q] * b[q, c];
                    }
                }

                sum[r] += stress[r] * weight;
            }

            total += weight;
            plastic += state[6] * weight;
            for (var i = 0; i < Size; i++)
            {
                for (var r = 0; r < 6; r++)
                {
                    force[i] += b[r, i] * stress[r] * weight;
                }

                for (var j = 0; j < Size; j++)
                {
                    var value = 0.0;
                    for (var r = 0; r < 6; r++)
                    {
                        value += b[r, i] * db[r, j];
                    }

                    tangent[i, j] += value * weight;
                }
            }
        }

        return (
            force, tangent,
            new SolidStress(_solid.Id, sum[0] / total, sum[1] / total, sum[2] / total, sum[3] / total, sum[4] / total, sum[5] / total),
            plastic / total);
    }

    /// <summary>Forças nodais equivalentes de uma deformação térmica uniforme ε0 = α·ΔT: ∫ Bᵀ·D·ε0 dV.</summary>
    public double[] ThermalLoad(double thermalStrain)
    {
        var f = new double[Size];
        var stress = new double[6];
        for (var r = 0; r < 6; r++)
        {
            stress[r] = thermalStrain * (_d[r, 0] + _d[r, 1] + _d[r, 2]);
        }

        foreach (var (p, w) in Points())
        {
            var (b, det) = StrainMatrix(p, false);
            for (var c = 0; c < Size; c++)
            {
                for (var r = 0; r < 6; r++)
                {
                    f[c] += b[r, c] * stress[r] * det * w;
                }
            }
        }

        return f;
    }

    /// <summary>Tensões no centro do elemento a partir dos deslocamentos (3 por nó).</summary>
    public SolidStress Stress(double[] u, double thermalStrain = 0.0) =>
        StressAt(_count == 8 ? new double[3] : new[] { 0.25, 0.25, 0.25 }, u, thermalStrain);

    /// <summary>
    /// Tensões em cada nó do elemento. No hexaedro entram os modos incompatíveis, recuperados dos deslocamentos
    /// (α = −Kaa⁻¹·Kau·u), que são os que dão a variação linear da tensão na flexão.
    /// </summary>
    public SolidStress[] StressAtNodes(double[] u, double thermalStrain = 0.0)
    {
        var result = new SolidStress[_count];
        for (var i = 0; i < _count; i++)
        {
            double[] p;
            if (_count == 8)
            {
                p = new[] { Hx[i], Hy[i], Hz[i] };
            }
            else if (i < 4)
            {
                p = new[] { i == 1 ? 1.0 : 0.0, i == 2 ? 1.0 : 0.0, i == 3 ? 1.0 : 0.0 };
            }
            else
            {
                // Nó de meio de aresta: média dos dois vértices.
                var (a, b) = TetEdges[i - 4];
                p = new[] { 0.5 * ((a == 1 ? 1 : 0) + (b == 1 ? 1 : 0)), 0.5 * ((a == 2 ? 1 : 0) + (b == 2 ? 1 : 0)), 0.5 * ((a == 3 ? 1 : 0) + (b == 3 ? 1 : 0)) };
            }

            result[i] = StressAt(p, u, thermalStrain);
        }

        return result;
    }

    private SolidStress StressAt(double[] p, double[] u, double thermalStrain)
    {
        var incompatible = _count == 8;
        var full = u;
        if (incompatible)
        {
            if (_recover is null)
            {
                Stiffness();
            }

            full = new double[Size + 9];
            u.CopyTo(full, 0);
            for (var a = 0; a < 9; a++)
            {
                for (var c = 0; c < Size; c++)
                {
                    full[Size + a] -= _recover![a, c] * u[c];
                }
            }
        }

        var (b, _) = StrainMatrix(p, incompatible);
        var strain = new double[6];
        for (var r = 0; r < 6; r++)
        {
            for (var c = 0; c < full.Length; c++)
            {
                strain[r] += b[r, c] * full[c];
            }
        }

        for (var r = 0; r < 3; r++)
        {
            strain[r] -= thermalStrain;
        }

        var s = new double[6];
        for (var r = 0; r < 6; r++)
        {
            for (var c = 0; c < 6; c++)
            {
                s[r] += _d[r, c] * strain[c];
            }
        }

        return new SolidStress(_solid.Id, s[0], s[1], s[2], s[3], s[4], s[5]);
    }
}
