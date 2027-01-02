using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Matrizes de um elemento de casca nos eixos globais, qualquer que seja o número de nós.</summary>
internal interface IShellMatrices
{
    /// <summary>Número de graus de liberdade do elemento (6 por nó).</summary>
    int Size { get; }

    /// <summary>Cópia rasa: as matrizes prontas são as mesmas; a temperatura e a deformação livre são de cada cópia.</summary>
    IShellMatrices Copy();

    double[,] Axes { get; }

    double[] Normal { get; }

    double[,] GlobalStiffness();

    double[] ToLocal(double[] global);

    double[] UniformLoad(double[] direction, double value);

    /// <summary>Forças nodais de uma carga por área que varia linearmente entre os valores dos nós.</summary>
    double[] VaryingLoad(double[] direction, IReadOnlyList<double> nodeValues);

    /// <summary>Forças nodais de uma força concentrada num ponto do elemento; nulo quando o ponto cai fora dele.</summary>
    double[]? PointLoad(double[] point, double[] force);

    /// <summary>Verdadeiro quando o material tem dilatação térmica.</summary>
    bool HasThermalExpansion { get; }

    ShellForces Forces(double[] local);

    ShellForces ForcesAtNode(double[] local, int node);

    /// <summary>Rigidez da base elástica sobre as flechas w dos nós (n × n, eixos locais); nulo sem base.</summary>
    double[,]? FoundationStiffness();

    /// <summary>
    /// Define a variação de temperatura do elemento (média e gradiente na espessura) e devolve as forças nodais
    /// equivalentes (globais). Os esforços calculados depois já descontam a deformação térmica livre.
    /// </summary>
    double[] ThermalLoad(double temperature, double gradient);

    /// <summary>Deformação livre de membrana (retração), considerada na próxima chamada de <see cref="ThermalLoad"/>.</summary>
    void SetFreeStrain(double strain);

    /// <summary>
    /// Rigidez geométrica dos esforços de membrana (eixos locais): g[i, j] = ∫ ∇Nᵢᵀ·[[Nx, Nxy], [Nxy, Ny]]·∇Nⱼ dA,
    /// a aplicar às três translações de cada par de nós (Cook, Malkus e Plesha, 3ª ed., seções 14.3 e 14.4).
    /// </summary>
    double[,] GeometricIntegrals(double nx, double ny, double nxy);

    /// <summary>∫ Nᵢ·Nⱼ dA entre os nós do elemento (para a massa consistente e a base elástica).</summary>
    double[,] ShapeIntegrals();
}

/// <summary>
/// Elemento de casca plano triangular de três nós: membrana de deformação constante (CST), flexão de
/// Reissner-Mindlin com interpolação mista das distorções de cortante (MITC3 de Lee e Bathe, 2004) e a mesma
/// rigidez de rotação em torno da normal do quadrilátero. Serve para fechar malhas e contornos irregulares; onde
/// der, o quadrilátero é mais preciso (a membrana do triângulo é mais rígida na flexão no plano).
/// Referências: Lee e Bathe, "Development of MITC isotropic triangular shell finite elements", Computers and
/// Structures, 2004; Cook, Malkus e Plesha, 3ª ed., seções 5.4 (triângulo linear) e 12.3.
/// </summary>
internal sealed class TriangleShellMatrices : IShellMatrices
{
    private const double ShearFactor = 5.0 / 6.0;
    private const double DrillingFactor = 0.1;

    /// <summary>
    /// α do cortante estabilizado, k·G·t / (1 + α·h²/t²), com h o maior lado (Lyly, Stenberg e Vihinen, "A stable bilinear
    /// element for the Reissner-Mindlin plate model", Computer Methods in Applied Mechanics and Engineering 110, 1993): sem
    /// ele o MITC3 trava em placa fina (placa engastada de 5 m, t = 0,12 m, malha de 0,5 m: flecha 10% baixa e, com
    /// <see cref="ShellElement.ThinPlate"/>, 98%). O termo some ao refinar a malha. Com 0,05 o momento no vão fica pior; com
    /// 0,1 a flecha da torção pura sobe uns 5% na malha grossa, a favor da segurança.
    /// </summary>
    private const double ShearStabilization = 0.1;

    private readonly ShellElement _shell;
    private readonly double[] _x = new double[3];
    private readonly double[] _y = new double[3];
    private readonly double[,] _axes = new double[3, 3];
    private readonly double _det;
    private readonly double[] _dx = new double[3];
    private readonly double[] _dy = new double[3];
    private readonly double[,] _local;
    private readonly ShellConstitutive _material;
    private readonly double[] _center = new double[3];

    public bool HasThermalExpansion => _material.HasThermalExpansion;

    public TriangleShellMatrices(ShellElement shell)
    {
        _shell = shell;
        _material = ShellConstitutive.For(shell);
        var (ex, ey, ez, center) = shell.LocalAxes();
        _center[0] = center.X;
        _center[1] = center.Y;
        _center[2] = center.Z;
        var rows = new[] { ex, ey, ez };
        for (var i = 0; i < 3; i++)
        {
            _axes[i, 0] = rows[i].X;
            _axes[i, 1] = rows[i].Y;
            _axes[i, 2] = rows[i].Z;
            var p = new Vector3(shell.Nodes[i].X, shell.Nodes[i].Y, shell.Nodes[i].Z) - center;
            _x[i] = Vector3.Dot(p, ex);
            _y[i] = Vector3.Dot(p, ey);
        }

        // Derivadas das funções de forma lineares (constantes) e determinante (2 × área).
        _det = (_x[1] - _x[0]) * (_y[2] - _y[0]) - (_x[2] - _x[0]) * (_y[1] - _y[0]);
        for (var i = 0; i < 3; i++)
        {
            var j = (i + 1) % 3;
            var k = (i + 2) % 3;
            _dx[i] = (_y[j] - _y[k]) / _det;
            _dy[i] = (_x[k] - _x[j]) / _det;
        }

        _local = BuildLocalStiffness();
    }

    public int Size => 18;

    public double[,] Axes => _axes;

    public double[] Normal => new[] { _axes[2, 0], _axes[2, 1], _axes[2, 2] };

    public double[,] GlobalStiffness()
    {
        var result = new double[18, 18];
        // Lᵀ·K·L com L = diag(T, …) em blocos 3×3.
        for (var bi = 0; bi < 6; bi++)
        {
            for (var bj = 0; bj < 6; bj++)
            {
                for (var c = 0; c < 3; c++)
                {
                    for (var d = 0; d < 3; d++)
                    {
                        var s = 0.0;
                        for (var a = 0; a < 3; a++)
                        {
                            for (var b = 0; b < 3; b++)
                            {
                                s += _axes[a, c] * _local[3 * bi + a, 3 * bj + b] * _axes[b, d];
                            }
                        }

                        result[3 * bi + c, 3 * bj + d] = s;
                    }
                }
            }
        }

        return result;
    }

    public double[] ToLocal(double[] global)
    {
        var local = new double[18];
        for (var b = 0; b < 6; b++)
        {
            for (var a = 0; a < 3; a++)
            {
                for (var c = 0; c < 3; c++)
                {
                    local[3 * b + a] += _axes[a, c] * global[3 * b + c];
                }
            }
        }

        return local;
    }

    public double[] UniformLoad(double[] direction, double value) => VaryingLoad(direction, new[] { value, value, value });

    public double[] VaryingLoad(double[] direction, IReadOnlyList<double> nodeValues)
    {
        // ∫ Nᵢ·(Σ Nⱼ·pⱼ) dA = A/12·(pᵢ + Σ pⱼ).
        var f = new double[18];
        var sum = nodeValues[0] + nodeValues[1] + nodeValues[2];
        for (var i = 0; i < 3; i++)
        {
            var share = _det / 2 / 12 * (nodeValues[i] + sum);
            for (var c = 0; c < 3; c++)
            {
                f[6 * i + c] = share * direction[c];
            }
        }

        return f;
    }

    public double[]? PointLoad(double[] point, double[] force)
    {
        double px = 0, py = 0;
        for (var c = 0; c < 3; c++)
        {
            px += _axes[0, c] * (point[c] - _center[c]);
            py += _axes[1, c] * (point[c] - _center[c]);
        }

        // Coordenadas de área: Nᵢ = 1/3 + ∂Nᵢ/∂x·x + ∂Nᵢ/∂y·y (origem no centro).
        var n = new double[3];
        for (var i = 0; i < 3; i++)
        {
            n[i] = 1.0 / 3 + _dx[i] * px + _dy[i] * py;
            if (n[i] < -1e-6)
            {
                return null;
            }
        }

        var f = new double[18];
        for (var i = 0; i < 3; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                f[6 * i + c] = n[i] * force[c];
            }
        }

        return f;
    }

    public double[,]? FoundationStiffness()
    {
        if (_shell.FoundationModulus <= 0)
        {
            return null;
        }

        var k = ShapeIntegrals();
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                k[i, j] *= _shell.FoundationModulus;
            }
        }

        return k;
    }

    private double _temperature;
    private double _gradient;

    private double _free;

    /// <summary>Deformação livre de membrana, igual nas duas direções (retração), somada à térmica.</summary>
    public void SetFreeStrain(double strain) => _free = strain;

    public IShellMatrices Copy() => (IShellMatrices)MemberwiseClone();

    public double[] ThermalLoad(double temperature, double gradient)
    {
        _temperature = temperature;
        _gradient = gradient;
        var mod = _shell.Modifiers ?? new ShellModifiers();
        var t = _shell.Thickness * mod.Membrane;
        var tb = _shell.BendingThickness ?? _shell.Thickness;
        var area = _det / 2;
        // Deformação de membrana imposta: α·T mais a deformação livre.
        var imposed = _material.Stress(new[] { _material.Alpha[0] * temperature + _free, _material.Alpha[1] * temperature + _free, _material.Alpha[2] * temperature });
        var stress = _material.Moment(_material.Alpha, mod);
        var nt = new[] { t * imposed[0] * area, t * imposed[1] * area, t * imposed[2] * area };
        var bend = (mod.Bending * tb * tb * tb / 12) * gradient * area;
        var mt = new[] { bend * stress[0], bend * stress[1], bend * stress[2] };
        var local = new double[18];
        for (var i = 0; i < 3; i++)
        {
            local[6 * i] = _dx[i] * nt[0] + _dy[i] * nt[2];
            local[6 * i + 1] = _dy[i] * nt[1] + _dx[i] * nt[2];
            local[6 * i + 3] = -(_dy[i] * mt[1] + _dx[i] * mt[2]);
            local[6 * i + 4] = _dx[i] * mt[0] + _dy[i] * mt[2];
        }

        var global = new double[18];
        for (var b = 0; b < 6; b++)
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
        var g = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                g[i, j] = (_dx[i] * (nx * _dx[j] + nxy * _dy[j]) + _dy[i] * (nxy * _dx[j] + ny * _dy[j])) * _det / 2;
            }
        }

        return g;
    }

    /// <summary>Triângulo linear: A/12·[[2, 1, 1], [1, 2, 1], [1, 1, 2]].</summary>
    public double[,] ShapeIntegrals()
    {
        var c = _det / 2 / 12;
        return new[,] { { 2 * c, c, c }, { c, 2 * c, c }, { c, c, 2 * c } };
    }

    public ShellForces Forces(double[] d) => Forces(d, 1.0 / 3, 1.0 / 3);

    public ShellForces ForcesAtNode(double[] d, int node) =>
        Forces(d, node == 1 ? 1 : 0, node == 2 ? 1 : 0);

    private ShellForces Forces(double[] d, double r, double s)
    {
        var mod = _shell.Modifiers ?? new ShellModifiers();
        var t = _shell.Thickness * mod.Membrane;
        var tb = _shell.BendingThickness ?? _shell.Thickness;
        double ex = 0, ey = 0, gxy = 0, kx = 0, ky = 0, kxy = 0;
        for (var i = 0; i < 3; i++)
        {
            ex += _dx[i] * d[6 * i];
            ey += _dy[i] * d[6 * i + 1];
            gxy += _dy[i] * d[6 * i] + _dx[i] * d[6 * i + 1];
            kx += _dx[i] * d[6 * i + 4];
            ky -= _dy[i] * d[6 * i + 3];
            kxy += _dy[i] * d[6 * i + 4] - _dx[i] * d[6 * i + 3];
        }

        var shear = ShearRows(r, s);
        double gxz = 0, gyz = 0;
        for (var j = 0; j < 9; j++)
        {
            var value = d[6 * (j / 3) + 2 + j % 3];
            gxz += shear[0, j] * value;
            gyz += shear[1, j] * value;
        }

        var alpha = _material.Alpha;
        var membrane = _material.Stress(new[] { ex - alpha[0] * _temperature - _free, ey - alpha[1] * _temperature - _free, gxy - alpha[2] * _temperature });
        var moment = _material.Moment(new[] { kx - alpha[0] * _gradient, ky - alpha[1] * _gradient, kxy - alpha[2] * _gradient }, mod);
        var bend = (mod.Bending * tb * tb * tb / 12);
        var factor = ShearRigidity();
        var gs = _material.G;
        return new ShellForces(
            _shell.Id,
            t * membrane[0], t * membrane[1], t * membrane[2],
            -bend * moment[0], -bend * moment[1], -bend * moment[2],
            factor * (gs[0, 0] * gxz + gs[0, 1] * gyz), factor * (gs[1, 0] * gxz + gs[1, 1] * gyz));
    }

    /// <summary>Distorções [γxz; γyz] num ponto (r, s), em função de (w, θx, θy) dos nós (análises não lineares).</summary>
    internal double[,] ShearRowsAt(double r, double s) => ShearRows(r, s);

    /// <summary>Rigidez ao cortante transversal por unidade de comprimento, k·G·t (material isotrópico).</summary>
    internal double ShearRigidityValue => ShearRigidity() * _material.G[0, 0];

    /// <summary>Fator k·t do cortante transversal (multiplica os módulos G).</summary>
    private double ShearRigidity()
    {
        var t = _shell.BendingThickness ?? _shell.Thickness;
        var h2 = Enumerable.Range(0, 3).Max(i => Math.Pow(_x[(i + 1) % 3] - _x[i], 2) + Math.Pow(_y[(i + 1) % 3] - _y[i], 2));
        return ShearFactor * (_shell.Modifiers?.Shear ?? 1.0) * t / ((_shell.ThinPlate ? 1e-3 : 1.0) + ShearStabilization * h2 / (t * t));
    }

    /// <summary>
    /// Distorções [γxz; γyz] em função de (w, θx, θy) dos nós (2 × 9), pela interpolação MITC3: as distorções
    /// covariantes são avaliadas no meio dos lados e combinadas num campo linear sem modos espúrios.
    /// </summary>
    private double[,] ShearRows(double r, double s)
    {
        // Jacobiano constante: linhas (x,r; y,r) e (x,s; y,s).
        double xr = _x[1] - _x[0], yr = _y[1] - _y[0], xs = _x[2] - _x[0], ys = _y[2] - _y[0];

        // Distorção covariante num ponto: e_rt = w,r + x,r·βx + y,r·βy, com βx = θy e βy = −θx.
        double[] Covariant(bool alongR, double pr, double ps)
        {
            double[] h = { 1 - pr - ps, pr, ps };
            double[] dw = alongR ? new[] { -1.0, 1, 0 } : new[] { -1.0, 0, 1 };
            var (ax, ay) = alongR ? (xr, yr) : (xs, ys);
            var row = new double[9];
            for (var i = 0; i < 3; i++)
            {
                row[3 * i] = dw[i];
                row[3 * i + 1] = -ay * h[i];
                row[3 * i + 2] = ax * h[i];
            }

            return row;
        }

        var ert1 = Covariant(true, 0.5, 0);
        var est2 = Covariant(false, 0, 0.5);
        var ert3 = Covariant(true, 0.5, 0.5);
        var est3 = Covariant(false, 0.5, 0.5);
        var rows = new double[2, 9];
        for (var c = 0; c < 9; c++)
        {
            var coefficient = est2[c] - ert1[c] - est3[c] + ert3[c];
            var ert = ert1[c] + coefficient * s;
            var est = est2[c] - coefficient * r;
            rows[0, c] = (ys * ert - yr * est) / _det;
            rows[1, c] = (-xs * ert + xr * est) / _det;
        }

        return rows;
    }

    private double[,] BuildLocalStiffness()
    {
        var mod = _shell.Modifiers ?? new ShellModifiers();
        var t = _shell.Thickness * mod.Membrane;
        var tb = _shell.BendingThickness ?? _shell.Thickness;
        var area = _det / 2;
        var k = new double[18, 18];

        void Add(double[,] b, int[] dofs, double[,] d, double weight)
        {
            var rows = d.GetLength(0);
            var n = dofs.Length;
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    var sum = 0.0;
                    for (var p = 0; p < rows; p++)
                    {
                        for (var q = 0; q < rows; q++)
                        {
                            sum += b[p, i] * d[p, q] * b[q, j];
                        }
                    }

                    k[dofs[i], dofs[j]] += sum * weight;
                }
            }
        }

        // Membrana (deformação constante).
        var dm = ShellConstitutive.Scale(_material.Q, t);
        var bm = new double[3, 6];
        var membraneDofs = new int[6];
        for (var i = 0; i < 3; i++)
        {
            bm[0, 2 * i] = _dx[i];
            bm[1, 2 * i + 1] = _dy[i];
            bm[2, 2 * i] = _dy[i];
            bm[2, 2 * i + 1] = _dx[i];
            membraneDofs[2 * i] = 6 * i;
            membraneDofs[2 * i + 1] = 6 * i + 1;
        }

        Add(bm, membraneDofs, dm, area);

        // Flexão (curvatura constante) e cortante (três pontos no meio dos lados).
        var db = _material.Bending(mod.Bending * tb * tb * tb / 12, mod);
        var bb = new double[3, 9];
        var bendingDofs = new int[9];
        for (var i = 0; i < 3; i++)
        {
            bb[0, 3 * i + 2] = _dx[i];
            bb[1, 3 * i + 1] = -_dy[i];
            bb[2, 3 * i + 2] = _dy[i];
            bb[2, 3 * i + 1] = -_dx[i];
            for (var c = 0; c < 3; c++)
            {
                bendingDofs[3 * i + c] = 6 * i + 2 + c;
            }
        }

        Add(bb, bendingDofs, db, area);
        var ds = ShellConstitutive.Scale(_material.G, ShearRigidity());
        foreach (var (r, s) in new[] { (0.5, 0.0), (0.5, 0.5), (0.0, 0.5) })
        {
            Add(ShearRows(r, s), bendingDofs, ds, area / 3);
        }

        var rotational = 0.0;
        for (var i = 0; i < 3; i++)
        {
            rotational = Math.Max(rotational, (k[6 * i + 3, 6 * i + 3] + k[6 * i + 4, 6 * i + 4]) / 2);
        }

        // Rotação em torno da normal: mesmas duas parcelas do quadrilátero (ver ShellMatrices).
        var row = new double[18];
        for (var i = 0; i < 3; i++)
        {
            row[6 * i + 5] = 1.0 / 3;
            row[6 * i] = 0.5 * _dy[i];
            row[6 * i + 1] = -0.5 * _dx[i];
        }

        var penalty = DrillingFactor * _material.Q[2, 2] * t * area;
        for (var i = 0; i < 18; i++)
        {
            for (var j = 0; j < 18; j++)
            {
                k[i, j] += penalty * row[i] * row[j];
            }
        }

        var drilling = 1e-3 * rotational;
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                k[6 * i + 5, 6 * j + 5] += drilling * ((i == j ? 1.0 : 0.0) - 1.0 / 3);
            }
        }

        return k;
    }
}
