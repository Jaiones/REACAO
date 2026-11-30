using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Esforços de um elemento de casca no seu centro, por unidade de comprimento, nos eixos locais do elemento.
/// Membrana: Nx, Ny (tração positiva) e Nxy. Flexão: Mx é o momento das tensões σx (flexão na direção x) e My o das
/// tensões σy; positivos quando tracionam a face −z, a mesma convenção das barras. Mxy é o momento de torção e
/// Qx, Qy os cortantes transversais.
/// </summary>
public sealed record ShellForces(
    int ShellId, double Nx, double Ny, double Nxy, double Mx, double My, double Mxy, double Qx, double Qy);

/// <summary>
/// Elemento de casca plano de quatro nós, com 6 graus de liberdade por nó:
/// membrana bilinear com modos incompatíveis (QM6 de Taylor, Beresford e Wilson, 1976), que passa no teste da
/// malha e representa a flexão no plano; flexão de Reissner-Mindlin com interpolação mista das distorções de
/// cortante (MITC4 de Bathe e Dvorkin, 1985), sem travamento por cortante em placas finas; e rigidez fictícia de
/// rotação em torno da normal (Hughes e Brezzi; Zienkiewicz e Taylor), nula em movimentos de corpo rígido.
/// Referências: Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., seções 11.3
/// (elementos de placa de Mindlin) e 12.3 (elementos planos para cascas); Taylor, Beresford e Wilson, "A
/// non-conforming element for stress analysis", IJNME, 1976; Bathe e Dvorkin, "A four-node plate bending element
/// based on Mindlin/Reissner plate theory and a mixed interpolation", IJNME, 1985.
/// </summary>
internal sealed class ShellMatrices : IShellMatrices
{
    private const int Size = 24;

    int IShellMatrices.Size => Size;
    private const double ShearFactor = 5.0 / 6.0;

    /// <summary>
    /// Fator da penalidade de rotação em torno da normal, como fração de G·t·A. Entre 0,1 e 1 os problemas-padrão
    /// não mudam (viga torcida, Scordelis-Lo, hemisfério); abaixo de 0,01 a viga torcida fica flexível demais.
    /// </summary>
    private const double DrillingFactor = 0.1;
    private static readonly double[] Xi = { -1, 1, 1, -1 };
    private static readonly double[] Eta = { -1, -1, 1, 1 };
    private static readonly double Gauss = 1 / Math.Sqrt(3);

    private readonly ShellElement _shell;
    private readonly double[] _x = new double[4];
    private readonly double[] _y = new double[4];
    private readonly double[] _h = new double[4]; // distância de cada nó ao plano médio (elemento empenado)
    private readonly double[,] _axes = new double[3, 3];
    private double[,]? _membraneRecover; // 4 × 8: modos incompatíveis em função de (u, v) dos nós

    public ShellMatrices(ShellElement shell)
    {
        _shell = shell;
        var (ex, ey, ez, center) = shell.LocalAxes();
        var rows = new[] { ex, ey, ez };
        for (var i = 0; i < 3; i++)
        {
            _axes[i, 0] = rows[i].X;
            _axes[i, 1] = rows[i].Y;
            _axes[i, 2] = rows[i].Z;
        }

        for (var i = 0; i < 4; i++)
        {
            var p = new Vector3(shell.Nodes[i].X, shell.Nodes[i].Y, shell.Nodes[i].Z) - center;
            _x[i] = Vector3.Dot(p, ex);
            _y[i] = Vector3.Dot(p, ey);
            _h[i] = Vector3.Dot(p, ez);
        }

        LocalStiffness = BuildLocalStiffness();
    }

    /// <summary>Rigidez 24×24 nos eixos locais; por nó: u, v, w, θx, θy, θz.</summary>
    public double[,] LocalStiffness { get; }

    /// <summary>Eixos locais (linhas x, y, z) em coordenadas globais.</summary>
    public double[,] Axes => _axes;

    /// <summary>Rigidez nos eixos globais.</summary>
    public double[,] GlobalStiffness()
    {
        var k = WithOffsets(LocalStiffness);
        var result = new double[Size, Size];
        var temp = new double[Size, Size];
        // temp = K·L e result = Lᵀ·temp, com L = diag(T, T, ...) em blocos 3×3.
        for (var i = 0; i < Size; i++)
        {
            for (var b = 0; b < 8; b++)
            {
                for (var c = 0; c < 3; c++)
                {
                    var s = 0.0;
                    for (var a = 0; a < 3; a++)
                    {
                        s += k[i, 3 * b + a] * _axes[a, c];
                    }

                    temp[i, 3 * b + c] = s;
                }
            }
        }

        for (var j = 0; j < Size; j++)
        {
            for (var b = 0; b < 8; b++)
            {
                for (var c = 0; c < 3; c++)
                {
                    var s = 0.0;
                    for (var a = 0; a < 3; a++)
                    {
                        s += _axes[a, c] * temp[3 * b + a, j];
                    }

                    result[3 * b + c, j] = s;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Elemento empenado: o elemento plano fica no plano médio e cada nó se liga à sua projeção por um trecho
    /// rígido de comprimento h na direção da normal: u_proj = u_nó + θ × (−h·z), isto é, Δu = −h·θy e Δv = h·θx.
    /// Devolve Eᵀ·K·E.
    /// </summary>
    private double[,] WithOffsets(double[,] k)
    {
        if (_h.All(h => h == 0))
        {
            return k;
        }

        var result = (double[,])k.Clone();
        // Colunas: K·E.
        for (var i = 0; i < Size; i++)
        {
            for (var n = 0; n < 4; n++)
            {
                result[i, 6 * n + 3] += _h[n] * k[i, 6 * n + 1];
                result[i, 6 * n + 4] -= _h[n] * k[i, 6 * n];
            }
        }

        var temp = (double[,])result.Clone();
        for (var j = 0; j < Size; j++)
        {
            for (var n = 0; n < 4; n++)
            {
                result[6 * n + 3, j] += _h[n] * temp[6 * n + 1, j];
                result[6 * n + 4, j] -= _h[n] * temp[6 * n, j];
            }
        }

        return result;
    }

    /// <summary>Deslocamentos globais dos quatro nós (24) levados aos eixos locais (nas projeções dos nós no plano médio).</summary>
    public double[] ToLocal(double[] global)
    {
        var local = new double[Size];
        for (var b = 0; b < 8; b++)
        {
            for (var a = 0; a < 3; a++)
            {
                for (var c = 0; c < 3; c++)
                {
                    local[3 * b + a] += _axes[a, c] * global[3 * b + c];
                }
            }
        }

        for (var n = 0; n < 4; n++)
        {
            local[6 * n] -= _h[n] * local[6 * n + 4];
            local[6 * n + 1] += _h[n] * local[6 * n + 3];
        }

        return local;
    }

    /// <summary>Forças nodais (globais, 24) de uma carga uniforme por área na direção dada (vetor global).</summary>
    public double[] UniformLoad(double[] direction, double value)
    {
        var f = new double[Size];
        foreach (var (xi, eta, weight) in Points())
        {
            var (n, _, _, det) = Shape(xi, eta);
            for (var i = 0; i < 4; i++)
            {
                for (var c = 0; c < 3; c++)
                {
                    f[6 * i + c] += n[i] * value * direction[c] * det * weight;
                }
            }
        }

        // Elemento empenado: a força atua na projeção do nó; o trecho rígido leva ao nó o momento r × F.
        for (var i = 0; i < 4; i++)
        {
            if (_h[i] == 0)
            {
                continue;
            }

            var r = new[] { -_h[i] * _axes[2, 0], -_h[i] * _axes[2, 1], -_h[i] * _axes[2, 2] };
            f[6 * i + 3] += r[1] * f[6 * i + 2] - r[2] * f[6 * i + 1];
            f[6 * i + 4] += r[2] * f[6 * i] - r[0] * f[6 * i + 2];
            f[6 * i + 5] += r[0] * f[6 * i + 1] - r[1] * f[6 * i];
        }

        return f;
    }

    /// <summary>Direção global do eixo z local.</summary>
    public double[] Normal => new[] { _axes[2, 0], _axes[2, 1], _axes[2, 2] };

    public double[,]? FoundationStiffness()
    {
        if (_shell.FoundationModulus <= 0)
        {
            return null;
        }

        var k = ShapeIntegrals();
        for (var i = 0; i < 4; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                k[i, j] *= _shell.FoundationModulus;
            }
        }

        return k;
    }

    private double _thermalStrain;
    private double _thermalCurvature;

    public double[] ThermalLoad(double strain, double curvature)
    {
        if (_shell.Orthotropy is not null)
        {
            throw new NotSupportedException($"Casca {_shell.Id}: carga de temperatura em material ortotrópico ainda não é suportada.");
        }

        _thermalStrain = strain;
        _thermalCurvature = curvature;
        var e = _shell.Material.ElasticModulus;
        var nu = _shell.PoissonRatio;
        var t = _shell.Thickness;
        var membrane = e * t / (1 - nu) * strain;
        var bending = e * t * t * t / (12 * (1 - nu)) * curvature;
        var local = new double[Size];
        foreach (var (xi, eta, weight) in Points())
        {
            var (_, dx, dy, det) = Shape(xi, eta);
            for (var i = 0; i < 4; i++)
            {
                local[6 * i] += dx[i] * membrane * det * weight;
                local[6 * i + 1] += dy[i] * membrane * det * weight;
                local[6 * i + 3] -= dy[i] * bending * det * weight;
                local[6 * i + 4] += dx[i] * bending * det * weight;
            }
        }

        var global = new double[Size];
        for (var b = 0; b < 8; b++)
        {
            for (var c = 0; c < 3; c++)
            {
                for (var a = 0; a < 3; a++)
                {
                    global[3 * b + c] += _axes[a, c] * local[3 * b + a];
                }
            }
        }

        return global;
    }

    public double[,] GeometricIntegrals(double nx, double ny, double nxy)
    {
        var g = new double[4, 4];
        foreach (var (xi, eta, weight) in Points())
        {
            var (_, dx, dy, det) = Shape(xi, eta);
            for (var i = 0; i < 4; i++)
            {
                for (var j = 0; j < 4; j++)
                {
                    g[i, j] += (dx[i] * (nx * dx[j] + nxy * dy[j]) + dy[i] * (nxy * dx[j] + ny * dy[j])) * det * weight;
                }
            }
        }

        return g;
    }

    public double[,] ShapeIntegrals()
    {
        var k = new double[4, 4];
        foreach (var (xi, eta, weight) in Points())
        {
            var (n, _, _, det) = Shape(xi, eta);
            for (var i = 0; i < 4; i++)
            {
                for (var j = 0; j < 4; j++)
                {
                    k[i, j] += n[i] * n[j] * det * weight;
                }
            }
        }

        return k;
    }

    /// <summary>Esforços no centro do elemento a partir dos deslocamentos locais.</summary>
    public ShellForces Forces(double[] d) => Forces(d, 0, 0);

    /// <summary>Esforços no nó local <paramref name="node"/> (0 a 3) do elemento.</summary>
    public ShellForces ForcesAtNode(double[] d, int node) => Forces(d, Xi[node], Eta[node]);

    /// <summary>Esforços num ponto (ξ, η) do elemento.</summary>
    private ShellForces Forces(double[] d, double xi, double eta)
    {
        var e = _shell.Material.ElasticModulus;
        var nu = _shell.PoissonRatio;
        var t = _shell.Thickness;
        var (_, dx, dy, det) = Shape(xi, eta);

        double ex = 0, ey = 0, gxy = 0, kx = 0, ky = 0, kxy = 0;
        for (var i = 0; i < 4; i++)
        {
            ex += dx[i] * d[6 * i];
            ey += dy[i] * d[6 * i + 1];
            gxy += dy[i] * d[6 * i] + dx[i] * d[6 * i + 1];
            kx += dx[i] * d[6 * i + 4];
            ky -= dy[i] * d[6 * i + 3];
            kxy += dy[i] * d[6 * i + 4] - dx[i] * d[6 * i + 3];
        }

        // Modos incompatíveis da membrana: amplitudes a = −X·(u, v) e derivadas com o jacobiano do centro.
        if ((xi != 0 || eta != 0) && _membraneRecover is not null)
        {
            var (_, _, _, j0) = Natural(0, 0);
            var amplitude = new double[4];
            for (var a = 0; a < 4; a++)
            {
                for (var i = 0; i < 4; i++)
                {
                    amplitude[a] -= _membraneRecover[a, 2 * i] * d[6 * i] + _membraneRecover[a, 2 * i + 1] * d[6 * i + 1];
                }
            }

            double[] pxi = { -2 * xi, 0 };
            double[] peta = { 0, -2 * eta };
            for (var m = 0; m < 2; m++)
            {
                var px = (j0[1, 1] * pxi[m] - j0[0, 1] * peta[m]) / det;
                var py = (-j0[1, 0] * pxi[m] + j0[0, 0] * peta[m]) / det;
                ex += px * amplitude[m];
                gxy += py * amplitude[m] + px * amplitude[2 + m];
                ey += py * amplitude[2 + m];
            }
        }

        ex -= _thermalStrain;
        ey -= _thermalStrain;
        kx -= _thermalCurvature;
        ky -= _thermalCurvature;
        var q = Elasticity();
        var bend = t * t * t / 12;
        var shear = ShearRows(xi, eta);
        double gxz = 0, gyz = 0;
        for (var j = 0; j < 12; j++)
        {
            var value = d[BendingDof(j)];
            gxz += shear[0, j] * value;
            gyz += shear[1, j] * value;
        }

        var factor = ShearFactor * t * (_shell.ThinPlate ? 1000.0 : 1.0);
        return new ShellForces(
            _shell.Id,
            t * (q.Q11 * ex + q.Q12 * ey), t * (q.Q12 * ex + q.Q22 * ey), t * q.Q66 * gxy,
            -bend * (q.Q11 * kx + q.Q12 * ky), -bend * (q.Q12 * kx + q.Q22 * ky), -bend * q.Q66 * kxy,
            factor * q.G13 * gxz, factor * q.G23 * gyz);
    }


    private static int BendingDof(int j) => 6 * (j / 3) + 2 + j % 3;

    /// <summary>
    /// Rigidezes reduzidas do estado plano de tensões [Q11, Q12, Q22, Q66] e módulos transversais [G13, G23]:
    /// isotrópico (E, ν) ou ortotrópico nos eixos locais (Timoshenko e Woinowsky-Krieger, art. 85).
    /// </summary>
    private (double Q11, double Q12, double Q22, double Q66, double G13, double G23) Elasticity()
    {
        if (_shell.Orthotropy is { } o)
        {
            var denominator = 1 - o.Nu12 * o.Nu12 * o.E2 / o.E1;
            return (o.E1 / denominator, o.Nu12 * o.E2 / denominator, o.E2 / denominator, o.G12, o.G13, o.G23);
        }

        var e = _shell.Material.ElasticModulus;
        var nu = _shell.PoissonRatio;
        var g = _shell.Material.ShearModulus;
        var c = e / (1 - nu * nu);
        return (c, c * nu, c, c * (1 - nu) / 2, g, g);
    }

    private static IEnumerable<(double Xi, double Eta, double Weight)> Points()
    {
        foreach (var a in new[] { -Gauss, Gauss })
        {
            foreach (var b in new[] { -Gauss, Gauss })
            {
                yield return (a, b, 1.0);
            }
        }
    }

    /// <summary>Funções de forma, derivadas em x e y e determinante do jacobiano.</summary>
    private (double[] N, double[] Dx, double[] Dy, double Det) Shape(double xi, double eta)
    {
        var (n, dxi, deta, j) = Natural(xi, eta);
        var det = j[0, 0] * j[1, 1] - j[0, 1] * j[1, 0];
        var dx = new double[4];
        var dy = new double[4];
        for (var i = 0; i < 4; i++)
        {
            dx[i] = (j[1, 1] * dxi[i] - j[0, 1] * deta[i]) / det;
            dy[i] = (-j[1, 0] * dxi[i] + j[0, 0] * deta[i]) / det;
        }

        return (n, dx, dy, det);
    }

    private (double[] N, double[] DXi, double[] DEta, double[,] J) Natural(double xi, double eta)
    {
        var n = new double[4];
        var dxi = new double[4];
        var deta = new double[4];
        var j = new double[2, 2];
        for (var i = 0; i < 4; i++)
        {
            n[i] = 0.25 * (1 + Xi[i] * xi) * (1 + Eta[i] * eta);
            dxi[i] = 0.25 * Xi[i] * (1 + Eta[i] * eta);
            deta[i] = 0.25 * Eta[i] * (1 + Xi[i] * xi);
            j[0, 0] += dxi[i] * _x[i];
            j[0, 1] += dxi[i] * _y[i];
            j[1, 0] += deta[i] * _x[i];
            j[1, 1] += deta[i] * _y[i];
        }

        return (n, dxi, deta, j);
    }

    /// <summary>
    /// Distorções de cortante [γxz; γyz] em função de (w, θx, θy) dos nós (2 × 12), pela interpolação MITC4: as
    /// distorções covariantes são calculadas no meio dos lados e interpoladas linearmente.
    /// </summary>
    private double[,] ShearRows(double xi, double eta)
    {
        // γξ nos pontos A (0, 1) e C (0, −1); γη nos pontos D (1, 0) e B (−1, 0).
        var gXi = new double[12];
        var gEta = new double[12];
        foreach (var (s, weight) in new[] { (1.0, 0.5 * (1 + eta)), (-1.0, 0.5 * (1 - eta)) })
        {
            var (n, dxi, _, j) = Natural(0, s);
            for (var i = 0; i < 4; i++)
            {
                gXi[3 * i] += weight * dxi[i];
                gXi[3 * i + 1] += weight * -j[0, 1] * n[i];
                gXi[3 * i + 2] += weight * j[0, 0] * n[i];
            }
        }

        foreach (var (s, weight) in new[] { (1.0, 0.5 * (1 + xi)), (-1.0, 0.5 * (1 - xi)) })
        {
            var (n, _, deta, j) = Natural(s, 0);
            for (var i = 0; i < 4; i++)
            {
                gEta[3 * i] += weight * deta[i];
                gEta[3 * i + 1] += weight * -j[1, 1] * n[i];
                gEta[3 * i + 2] += weight * j[1, 0] * n[i];
            }
        }

        var (_, _, _, jac) = Natural(xi, eta);
        var det = jac[0, 0] * jac[1, 1] - jac[0, 1] * jac[1, 0];
        var rows = new double[2, 12];
        for (var c = 0; c < 12; c++)
        {
            rows[0, c] = (jac[1, 1] * gXi[c] - jac[0, 1] * gEta[c]) / det;
            rows[1, c] = (-jac[1, 0] * gXi[c] + jac[0, 0] * gEta[c]) / det;
        }

        return rows;
    }

    private double[,] BuildLocalStiffness()
    {
        var e = _shell.Material.ElasticModulus;
        var g = _shell.Material.ShearModulus;
        var nu = _shell.PoissonRatio;
        var t = _shell.Thickness;
        var k = new double[Size, Size];

        // ----- Membrana com modos incompatíveis -----
        var q = Elasticity();
        double[,] dm = { { t * q.Q11, t * q.Q12, 0 }, { t * q.Q12, t * q.Q22, 0 }, { 0, 0, t * q.Q66 } };
        var km = new double[12, 12];
        var (_, _, _, j0) = Natural(0, 0);
        foreach (var (xi, eta, weight) in Points())
        {
            var (_, dx, dy, det) = Shape(xi, eta);
            var b = new double[3, 12];
            for (var i = 0; i < 4; i++)
            {
                b[0, 2 * i] = dx[i];
                b[1, 2 * i + 1] = dy[i];
                b[2, 2 * i] = dy[i];
                b[2, 2 * i + 1] = dx[i];
            }

            // Modos 1 − ξ² e 1 − η², com o jacobiano do centro (condição para passar no teste da malha).
            double[] pxi = { -2 * xi, 0 };
            double[] peta = { 0, -2 * eta };
            for (var m = 0; m < 2; m++)
            {
                var px = (j0[1, 1] * pxi[m] - j0[0, 1] * peta[m]) / det;
                var py = (-j0[1, 0] * pxi[m] + j0[0, 0] * peta[m]) / det;
                b[0, 8 + m] = px;
                b[2, 8 + m] = py;
                b[1, 10 + m] = py;
                b[2, 10 + m] = px;
            }

            Accumulate(km, b, dm, det * weight, 12);
        }

        // Condensa os quatro modos incompatíveis.
        var kaa = new double[4, 4];
        var kau = new double[4, 8];
        for (var i = 0; i < 4; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                kaa[i, j] = km[8 + i, 8 + j];
            }

            for (var j = 0; j < 8; j++)
            {
                kau[i, j] = km[8 + i, j];
            }
        }

        var x = SolveMany(kaa, kau);
        _membraneRecover = x;
        for (var i = 0; i < 8; i++)
        {
            for (var j = 0; j < 8; j++)
            {
                var value = km[i, j];
                for (var a = 0; a < 4; a++)
                {
                    value -= km[i, 8 + a] * x[a, j];
                }

                k[6 * (i / 2) + i % 2, 6 * (j / 2) + j % 2] += value;
            }
        }

        // ----- Flexão (Mindlin) e cortante (MITC4) -----
        var bend = t * t * t / 12;
        double[,] db = { { bend * q.Q11, bend * q.Q12, 0 }, { bend * q.Q12, bend * q.Q22, 0 }, { 0, 0, bend * q.Q66 } };
        var shearFactor = ShearFactor * t * (_shell.ThinPlate ? 1000.0 : 1.0);
        double[,] ds = { { shearFactor * q.G13, 0 }, { 0, shearFactor * q.G23 } };
        var kb = new double[12, 12];
        foreach (var (xi, eta, weight) in Points())
        {
            var (_, dx, dy, det) = Shape(xi, eta);
            var b = new double[3, 12];
            for (var i = 0; i < 4; i++)
            {
                // Rotações da normal: βx = θy e βy = −θx.
                b[0, 3 * i + 2] = dx[i];
                b[1, 3 * i + 1] = -dy[i];
                b[2, 3 * i + 2] = dy[i];
                b[2, 3 * i + 1] = -dx[i];
            }

            Accumulate(kb, b, db, det * weight, 12);
            Accumulate(kb, ShearRows(xi, eta), ds, det * weight, 12);
        }

        var rotational = 0.0;
        for (var i = 0; i < 12; i++)
        {
            for (var j = 0; j < 12; j++)
            {
                k[BendingDof(i), BendingDof(j)] += kb[i, j];
            }

            if (i % 3 != 0)
            {
                rotational = Math.Max(rotational, kb[i, i]);
            }
        }

        // ----- Rotação em torno da normal -----
        // Duas parcelas, ambas nulas num movimento de corpo rígido (não perturbam o equilíbrio):
        // (1) penalidade que liga a média das rotações dos nós à rotação do contínuo no centro do elemento,
        //     ω = (∂v/∂x − ∂u/∂y)/2 (Hughes e Brezzi, 1989), com rigidez DrillingFactor·G·t·A;
        // (2) rigidez à diferença entre as rotações dos nós (Zienkiewicz e Taylor), para os modos restantes.
        var (_, cx, cy, det0) = Shape(0, 0);
        var area = 4 * det0;
        var row = new double[Size];
        for (var i = 0; i < 4; i++)
        {
            row[6 * i + 5] = 0.25;
            row[6 * i] = 0.5 * cy[i];
            row[6 * i + 1] = -0.5 * cx[i];
        }

        var penalty = DrillingFactor * q.Q66 * t * area;
        for (var i = 0; i < Size; i++)
        {
            for (var j = 0; j < Size; j++)
            {
                k[i, j] += penalty * row[i] * row[j];
            }
        }

        var drilling = 1e-3 * rotational;
        for (var i = 0; i < 4; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                k[6 * i + 5, 6 * j + 5] += drilling * ((i == j ? 1.0 : 0.0) - 0.25);
            }
        }

        return k;
    }

    /// <summary>K += Bᵀ·D·B·peso.</summary>
    private static void Accumulate(double[,] k, double[,] b, double[,] d, double weight, int size)
    {
        var rows = d.GetLength(0);
        var db = new double[rows, size];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < size; c++)
            {
                var s = 0.0;
                for (var q = 0; q < rows; q++)
                {
                    s += d[r, q] * b[q, c];
                }

                db[r, c] = s;
            }
        }

        for (var i = 0; i < size; i++)
        {
            for (var j = 0; j < size; j++)
            {
                var s = 0.0;
                for (var r = 0; r < rows; r++)
                {
                    s += b[r, i] * db[r, j];
                }

                k[i, j] += s * weight;
            }
        }
    }

    /// <summary>Resolve A·X = B para várias colunas (A pequena, simétrica positiva definida).</summary>
    private static double[,] SolveMany(double[,] a, double[,] b)
    {
        var n = a.GetLength(0);
        var columns = b.GetLength(1);
        var x = new double[n, columns];
        var rhs = new double[n];
        for (var c = 0; c < columns; c++)
        {
            for (var i = 0; i < n; i++)
            {
                rhs[i] = b[i, c];
            }

            var solution = Linear.DenseLu.Solve(a, rhs);
            for (var i = 0; i < n; i++)
            {
                x[i, c] = solution[i];
            }
        }

        return x;
    }
}
