using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Casca corrotacional para a análise de grandes deslocamentos: o elemento plano (quadrilátero ou triângulo) tem um
/// sistema de eixos que acompanha a sua posição atual; nele os deslocamentos e as rotações dos nós, descontado o
/// movimento de corpo rígido, são pequenos e vale a rigidez linear do elemento. A matriz que liga as deformações
/// locais aos deslocamentos e giros dos nós e a rigidez tangente saem por diferenças centrais, como no pórtico
/// espacial, o que não altera o equilíbrio convergido.
/// Com seção em camadas, a resposta local é a das camadas (fissuração, plastificação), somada como diferença para o
/// material homogêneo: a formulação corrotacional independe do elemento e do material locais (Felippa e Haugen, "A
/// unified formulation of small-strain corotational finite elements", CMAME, 2005), desde que as deformações locais
/// sejam pequenas.
/// Referências: Rankin e Brogan, "An element independent corotational procedure for the treatment of large
/// rotations", Journal of Pressure Vessel Technology, 1986; Crisfield, Non-linear Finite Element Analysis of Solids
/// and Structures, vol. 2, cap. 18 (cascas corrotacionais).
/// </summary>
internal sealed class LargeDisplacementShell
{
    private const int Dof = 6;
    private readonly int _count;
    private readonly int _size;
    private readonly int[] _nodes;
    private readonly double[][] _initial;      // posição inicial de cada nó
    private readonly double[][] _initialLocal; // E0·(X − Xc)
    private readonly double[,] _axes0 = new double[3, 3];
    private readonly double[,] _stiffness;     // rigidez nos eixos locais, nos graus de liberdade dos nós
    private readonly IShellMatrices _matrices;
    private readonly double _length;
    private readonly LayeredPart.Element? _layers;

    public LargeDisplacementShell(ShellElement shell, IReadOnlyDictionary<int, int> index, LayeredSection? layers = null)
    {
        _layers = layers is null ? null : new LayeredPart.Element(shell, layers, null, null);
        Shell = shell;
        _count = shell.Nodes.Count;
        _size = Dof * _count;
        _nodes = shell.Nodes.Select(n => index[n.Id]).ToArray();
        _initial = shell.Nodes.Select(n => new[] { n.X, n.Y, n.Z }).ToArray();
        Frame(_initial, _axes0, out var center);
        _initialLocal = _initial.Select(p => ToLocal(_axes0, p, center)).ToArray();
        _length = Math.Sqrt(shell.Area);
        _matrices = shell.IsTriangle ? new TriangleShellMatrices(shell) : new ShellMatrices(shell);

        // K local = T·K global·Tᵀ, com T formado pelos eixos iniciais em cada bloco de três graus de liberdade.
        var global = _matrices.GlobalStiffness();
        var blocks = 2 * _count;
        var half = new double[_size, _size];
        _stiffness = new double[_size, _size];
        for (var b = 0; b < blocks; b++)
        {
            for (var j = 0; j < _size; j++)
            {
                for (var a = 0; a < 3; a++)
                {
                    half[3 * b + a, j] = _axes0[a, 0] * global[3 * b, j] + _axes0[a, 1] * global[3 * b + 1, j] + _axes0[a, 2] * global[3 * b + 2, j];
                }
            }
        }

        for (var b = 0; b < blocks; b++)
        {
            for (var i = 0; i < _size; i++)
            {
                for (var a = 0; a < 3; a++)
                {
                    _stiffness[i, 3 * b + a] = half[i, 3 * b] * _axes0[a, 0] + half[i, 3 * b + 1] * _axes0[a, 1] + half[i, 3 * b + 2] * _axes0[a, 2];
                }
            }
        }
    }

    public ShellElement Shell { get; }

    /// <summary>Passo aceito: o estado das camadas e a deformação local passam a ser o ponto de partida do seguinte.</summary>
    public void Commit()
    {
        _layers?.Commit();
        _committedDeformation = (double[])_trialDeformation.Clone();
    }

    // Fluência (método passo a passo, como nas fibras, com o corretor do ponto médio): a deformação local tem uma
    // parte livre (fluência e retração) e a lei elástica atua sobre o resto, e = d − d_livre. A fluência de um
    // intervalo é Σ Δe_k·[φ(t_b, τ_k) − φ(t_a, τ_k)], com Δe_k as variações da deformação elástica registradas nas
    // idades τ_k (viscoelasticidade linear com módulo constante: a fluência é φ vezes a deformação elástica).
    private double[] _trialDeformation = Array.Empty<double>();
    private double[] _committedDeformation = Array.Empty<double>();
    private double[]? _free;
    private double[]? _freeBase;
    private double[]? _freeIncrement;
    private double[]? _recorded;
    private readonly List<(double Time, double[] Change)> _history = new();

    /// <summary>Fração (0 a 1) do acréscimo de deformação livre do intervalo já aplicada.</summary>
    public double CreepFraction
    {
        get => _creepFraction;
        set
        {
            _creepFraction = value;
            if (_layers is not null)
            {
                _layers.CreepFraction = value;
            }
        }
    }

    private double _creepFraction;

    private double[] Elastic(double[] d)
    {
        if (_free is null)
        {
            return d;
        }

        var e = new double[_size];
        for (var i = 0; i < _size; i++)
        {
            var free = _freeIncrement is null ? _free[i] : _freeBase![i] + CreepFraction * _freeIncrement[i];
            e[i] = d[i] - free;
        }

        return e;
    }

    private double[] CommittedElastic()
    {
        var d = _committedDeformation.Length == 0 ? new double[_size] : _committedDeformation;
        var e = new double[_size];
        for (var i = 0; i < _size; i++)
        {
            e[i] = d[i] - (_free?[i] ?? 0);
        }

        return e;
    }

    /// <summary>Registra a variação da deformação elástica desde o último registro, com a idade dada.</summary>
    public void RecordStress(double time)
    {
        if (_layers is not null)
        {
            // Cascas em camadas: cada camada que flui tem a sua deformação livre.
            _layers.RecordStress(time);
            return;
        }

        var now = CommittedElastic();
        _recorded ??= new double[_size];
        var change = new double[_size];
        var any = false;
        for (var i = 0; i < _size; i++)
        {
            change[i] = now[i] - _recorded[i];
            any |= change[i] != 0;
        }

        _recorded = now;
        if (any)
        {
            _history.Add((time, change));
        }
    }

    /// <summary>Começa um intervalo: acréscimo de deformação livre da fluência das variações anteriores e da retração.</summary>
    public void BeginCreep(TimeProperties properties, double from, double to)
    {
        if (_layers is not null)
        {
            _layers.BeginCreep(properties, from, to);
            return;
        }

        _free ??= new double[_size];
        _freeBase = (double[])_free.Clone();
        _freeIncrement = new double[_size];
        foreach (var (time, change) in _history)
        {
            var coefficient = properties.Creep(to, time) - properties.Creep(Math.Max(from, time), time);
            for (var i = 0; i < _size; i++)
            {
                _freeIncrement[i] += coefficient * change[i];
            }
        }

        if (properties.Shrinkage is { } shrinkage)
        {
            // Retração: deformação de membrana uniforme, os nós se aproximam do centro no plano do elemento.
            var strain = shrinkage(to) - shrinkage(from);
            for (var i = 0; i < _count; i++)
            {
                _freeIncrement[Dof * i] += strain * _initialLocal[i][0];
                _freeIncrement[Dof * i + 1] += strain * _initialLocal[i][1];
            }
        }

        CreepFraction = 0;
    }

    /// <summary>Corretor do ponto médio (ver <see cref="FiberLaw.BeginCorrection"/>); falso sem variação no intervalo.</summary>
    public bool BeginCorrection(TimeProperties properties, double from, double to)
    {
        if (_layers is not null)
        {
            return _layers.BeginCorrection(properties, from, to);
        }

        var middle = (from + to) / 2;
        if (_history.Count == 0 || _history[^1].Time != middle)
        {
            return false;
        }

        _freeBase = (double[])_free!.Clone();
        var factor = properties.Creep(to, middle);
        _freeIncrement = _history[^1].Change.Select(c => c * factor).ToArray();
        CreepFraction = 0;
        return true;
    }

    /// <summary>Fim do intervalo: o acréscimo entra na deformação livre e a variação elástica entra na história.</summary>
    public void EndCreep(double from, double to)
    {
        if (_layers is not null)
        {
            _layers.EndCreep(from, to);
            return;
        }

        for (var i = 0; i < _size; i++)
        {
            _free![i] = _freeBase![i] + _freeIncrement![i];
        }

        _freeBase = null;
        _freeIncrement = null;
        CreepFraction = 0;
        RecordStress((from + to) / 2);
    }

    /// <summary>
    /// Correção das camadas para as deformações locais d (nos eixos locais, bloco a bloco): força e tangente da
    /// diferença para o material homogêneo, também nos eixos locais. O estado de tentativa das camadas fica o de d.
    /// </summary>
    private (double[] Force, double[,] Tangent) Layers(double[] local)
    {
        var blocks = 2 * _count;
        var global = new double[_size];
        for (var b = 0; b < blocks; b++)
        {
            for (var c = 0; c < 3; c++)
            {
                global[3 * b + c] = _axes0[0, c] * local[3 * b] + _axes0[1, c] * local[3 * b + 1] + _axes0[2, c] * local[3 * b + 2];
            }
        }

        _layers!.Compute(global);
        var fg = _layers.Force;
        var kg = _layers.Tangent;
        var force = new double[_size];
        var half = new double[_size, _size];
        var tangent = new double[_size, _size];
        for (var b = 0; b < blocks; b++)
        {
            for (var a = 0; a < 3; a++)
            {
                force[3 * b + a] = _axes0[a, 0] * fg[3 * b] + _axes0[a, 1] * fg[3 * b + 1] + _axes0[a, 2] * fg[3 * b + 2];
                for (var j = 0; j < _size; j++)
                {
                    half[3 * b + a, j] = _axes0[a, 0] * kg[3 * b, j] + _axes0[a, 1] * kg[3 * b + 1, j] + _axes0[a, 2] * kg[3 * b + 2, j];
                }
            }
        }

        for (var b = 0; b < blocks; b++)
        {
            for (var i = 0; i < _size; i++)
            {
                for (var a = 0; a < 3; a++)
                {
                    tangent[i, 3 * b + a] = half[i, 3 * b] * _axes0[a, 0] + half[i, 3 * b + 1] * _axes0[a, 1] + half[i, 3 * b + 2] * _axes0[a, 2];
                }
            }
        }

        return (force, tangent);
    }

    /// <summary>Índices dos nós do elemento na malha da análise.</summary>
    public IReadOnlyList<int> NodeIndices => _nodes;

    /// <summary>Falso = a casca não está na estrutura (construção em etapas).</summary>
    public bool Active { get; set; } = true;

    // Deformações locais no instante em que a casca entrou: são a sua referência sem esforço.
    private double[]? _birth;

    /// <summary>A casca entra na estrutura sem esforço, na posição atual dos seus nós.</summary>
    public void Activate(double[] u, double[][,] rotations)
    {
        Active = true;
        _birth = null;
        var position = new double[_count][];
        var r = new double[_count][,];
        for (var i = 0; i < _count; i++)
        {
            var a = Dof * _nodes[i];
            position[i] = new[] { _initial[i][0] + u[a], _initial[i][1] + u[a + 1], _initial[i][2] + u[a + 2] };
            r[i] = rotations[_nodes[i]];
        }

        _birth = Deformations(position, r);
    }

    /// <summary>Esforços no centro do elemento, nos eixos que o acompanham.</summary>
    public ShellForces Forces { get; private set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>
    /// Rigidez de membrana E·t, para o piso de arredondamento do resíduo. Com camadas, dez vezes: a força delas é a
    /// diferença entre a soma das camadas e a resposta homogênea, o que perde mais dígitos.
    /// </summary>
    public double MembraneRigidity => Shell.Material.ElasticModulus * Shell.Thickness * _length * (_layers is null ? 1 : 10);

    /// <summary>Força interna (6 por nó, eixos globais) e rigidez tangente do elemento no estado dado.</summary>
    public (double[] Force, double[,] Tangent, int[] Map) Compute(double[] u, double[][,] rotations, bool exact = false)
    {
        var position = new double[_count][];
        var r = new double[_count][,];
        var map = new int[_size];
        for (var i = 0; i < _count; i++)
        {
            var a = Dof * _nodes[i];
            position[i] = new[] { _initial[i][0] + u[a], _initial[i][1] + u[a + 1], _initial[i][2] + u[a + 2] };
            r[i] = rotations[_nodes[i]];
            for (var c = 0; c < Dof; c++)
            {
                map[Dof * i + c] = a + c;
            }
        }

        if (!Active)
        {
            Forces = new ShellForces(0, 0, 0, 0, 0, 0, 0, 0, 0);
            return (new double[_size], new double[_size, _size], map);
        }

        if (!exact)
        {
            // Tangente rápida: parcela material Bᵀ·K·B com B = ∂d/∂u por diferenças centrais (uma vez) e parcela
            // geométrica dos esforços de membrana atuais (matriz de tensões iniciais do elemento linear). O resíduo é
            // o exato; se o Newton demorar, a análise passa à tangente completa por diferenças.
            var d0 = Deformations(position, r);
            _trialDeformation = d0;
            var e0 = Elastic(d0);
            var b = new double[_size, _size];
            for (var j = 0; j < _size; j++)
            {
                var step = j % Dof < 3 ? 1e-5 * _length : 1e-5;
                var (pp, rp) = Perturb(position, r, j, step);
                var (pm, rm) = Perturb(position, r, j, -step);
                var plus = Deformations(pp, rp);
                var minus = Deformations(pm, rm);
                for (var i = 0; i < _size; i++)
                {
                    b[i, j] = (plus[i] - minus[i]) / (2 * step);
                }
            }

            var kb = new double[_size, _size];
            var fl = new double[_size];
            var material = _stiffness;
            if (_layers is not null)
            {
                var (correction, correctionTangent) = Layers(e0);
                material = (double[,])_stiffness.Clone();
                for (var i = 0; i < _size; i++)
                {
                    fl[i] = correction[i];
                    for (var j = 0; j < _size; j++)
                    {
                        material[i, j] += correctionTangent[i, j];
                    }
                }
            }

            for (var i = 0; i < _size; i++)
            {
                for (var q = 0; q < _size; q++)
                {
                    var kiq = material[i, q];
                    if (kiq == 0)
                    {
                        continue;
                    }

                    fl[i] += _stiffness[i, q] * e0[q];
                    for (var j = 0; j < _size; j++)
                    {
                        kb[i, j] += kiq * b[q, j];
                    }
                }
            }

            var fastForce = new double[_size];
            var fast = new double[_size, _size];
            for (var i = 0; i < _size; i++)
            {
                for (var q = 0; q < _size; q++)
                {
                    var bqi = b[q, i];
                    if (bqi == 0)
                    {
                        continue;
                    }

                    fastForce[i] += bqi * fl[q];
                    for (var j = 0; j < _size; j++)
                    {
                        fast[i, j] += bqi * kb[q, j];
                    }
                }
            }

            Forces = _layers?.Forces ?? LocalForces(e0);
            var g = _matrices.GeometricIntegrals(Forces.Nx, Forces.Ny, Forces.Nxy);
            for (var i = 0; i < _count; i++)
            {
                for (var j = 0; j < _count; j++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        fast[Dof * i + c, Dof * j + c] += g[i, j];
                    }
                }
            }

            return (fastForce, fast, map);
        }

        var force = InternalForce(position, r, out var local);
        _trialDeformation = local;
        Forces = LocalForces(Elastic(local));
        // Rigidez tangente por diferenças centrais da força interna. As diferenças à frente custam a metade, mas
        // pioram a convergência nas grandes rotações (a faixa dobrada em semicírculo deixa de convergir).
        var tangent = new double[_size, _size];
        for (var j = 0; j < _size; j++)
        {
            var step = j % Dof < 3 ? 3e-5 * _length : 3e-5;
            var plus = Perturbed(position, r, j, step);
            var minus = Perturbed(position, r, j, -step);
            for (var i = 0; i < _size; i++)
            {
                tangent[i, j] = (plus[i] - minus[i]) / (2 * step);
            }
        }

        if (_layers is not null)
        {
            // As perturbações mudaram o estado de tentativa das camadas: volta ao do estado atual.
            force = InternalForce(position, r, out _);
            Forces = _layers.Forces;
        }

        return (force, tangent, map);
    }

    private ShellForces LocalForces(double[] local)
    {
        // Os esforços saem da rotina linear do elemento, que espera o vetor nos eixos globais iniciais.
        var global = new double[_size];
        for (var b = 0; b < 2 * _count; b++)
        {
            for (var c = 0; c < 3; c++)
            {
                global[3 * b + c] = _axes0[0, c] * local[3 * b] + _axes0[1, c] * local[3 * b + 1] + _axes0[2, c] * local[3 * b + 2];
            }
        }

        return _matrices.Forces(_matrices.ToLocal(global));
    }

    private double[] Perturbed(double[][] position, double[][,] r, int dof, double step)
    {
        var (p, q) = Perturb(position, r, dof, step);
        return InternalForce(p, q, out _);
    }

    private static (double[][] Position, double[][,] R) Perturb(double[][] position, double[][,] r, int dof, double step)
    {
        var node = dof / Dof;
        var component = dof % Dof;
        if (component < 3)
        {
            var p = (double[][])position.Clone();
            p[node] = (double[])position[node].Clone();
            p[node][component] += step;
            return (p, r);
        }

        var spin = new double[3];
        spin[component - 3] = step;
        var q = (double[][,])r.Clone();
        q[node] = Rotations.Multiply(Rotations.Exponential(spin), r[node]);
        return (position, q);
    }

    /// <summary>Força interna: Bᵀ·(K·d), com B = ∂d/∂(deslocamentos e giros dos nós) por diferenças centrais.</summary>
    private double[] InternalForce(double[][] position, double[][,] r, out double[] local)
    {
        local = Deformations(position, r);
        var elastic = Elastic(local);
        var fl = _layers is null ? new double[_size] : Layers(elastic).Force;
        for (var i = 0; i < _size; i++)
        {
            var sum = fl[i];
            for (var j = 0; j < _size; j++)
            {
                sum += _stiffness[i, j] * elastic[j];
            }

            fl[i] = sum;
        }

        var force = new double[_size];
        for (var j = 0; j < _size; j++)
        {
            var step = j % Dof < 3 ? 1e-5 * _length : 1e-5;
            var (pp, rp) = Perturb(position, r, j, step);
            var (pm, rm) = Perturb(position, r, j, -step);
            var plus = Deformations(pp, rp);
            var minus = Deformations(pm, rm);
            var sum = 0.0;
            for (var i = 0; i < _size; i++)
            {
                sum += (plus[i] - minus[i]) * fl[i];
            }

            force[j] = sum / (2 * step);
        }

        return force;
    }

    /// <summary>
    /// Deformações locais: posição de cada nó nos eixos atuais menos a posição nos eixos iniciais, e rotação de cada
    /// nó em relação aos eixos atuais (parte antissimétrica de E·R·E0ᵀ).
    /// </summary>
    private double[] Deformations(double[][] position, double[][,] r)
    {
        var axes = new double[3, 3];
        Frame(position, axes, out var center);
        var d = new double[_size];
        var m = new double[3, 3];
        var t = new double[3, 3];
        for (var i = 0; i < _count; i++)
        {
            var p = ToLocal(axes, position[i], center);
            d[Dof * i] = p[0] - _initialLocal[i][0];
            d[Dof * i + 1] = p[1] - _initialLocal[i][1];
            d[Dof * i + 2] = p[2] - _initialLocal[i][2];

            // t = E·R; m = t·E0ᵀ.
            var ri = r[i];
            for (var a = 0; a < 3; a++)
            {
                for (var b = 0; b < 3; b++)
                {
                    t[a, b] = axes[a, 0] * ri[0, b] + axes[a, 1] * ri[1, b] + axes[a, 2] * ri[2, b];
                }
            }

            for (var a = 0; a < 3; a++)
            {
                for (var b = 0; b < 3; b++)
                {
                    m[a, b] = t[a, 0] * _axes0[b, 0] + t[a, 1] * _axes0[b, 1] + t[a, 2] * _axes0[b, 2];
                }
            }

            d[Dof * i + 3] = Math.Asin(Math.Clamp(0.5 * (m[2, 1] - m[1, 2]), -1, 1));
            d[Dof * i + 4] = Math.Asin(Math.Clamp(0.5 * (m[0, 2] - m[2, 0]), -1, 1));
            d[Dof * i + 5] = Math.Asin(Math.Clamp(0.5 * (m[1, 0] - m[0, 1]), -1, 1));
        }

        if (_birth is not null)
        {
            for (var i = 0; i < _size; i++)
            {
                d[i] -= _birth[i];
            }
        }

        return d;
    }

    private static double[] ToLocal(double[,] axes, double[] p, double[] center)
    {
        double x = p[0] - center[0], y = p[1] - center[1], z = p[2] - center[2];
        return new[]
        {
            axes[0, 0] * x + axes[0, 1] * y + axes[0, 2] * z,
            axes[1, 0] * x + axes[1, 1] * y + axes[1, 2] * z,
            axes[2, 0] * x + axes[2, 1] * y + axes[2, 2] * z,
        };
    }

    /// <summary>Eixos do elemento pela mesma regra do modelo: z normal, x na direção do nó 1 para o 2, y = z × x.</summary>
    private void Frame(double[][] p, double[,] axes, out double[] center)
    {
        static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        var size = 0.0;
        for (var i = 1; i < p.Length; i++)
        {
            size = Math.Max(size, Math.Sqrt(Math.Pow(p[i][0] - p[0][0], 2) + Math.Pow(p[i][1] - p[0][1], 2) + Math.Pow(p[i][2] - p[0][2], 2)));
        }

        // Casca deformada degenerada (nós alinhados ou sobrepostos): erro controlado, para o passo ser dividido, em vez
        // de NaN propagado.
        void Normalize(double[] a)
        {
            var n = Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
            if (!(n > 1e-10 * size) || !double.IsFinite(n))
            {
                throw new InvalidOperationException($"A casca {Shell.Id} ficou degenerada na geometria deformada (nós alinhados ou sobrepostos).").With("CASCA_DEGENERADA_DEFORMADA", EntityRef.Shell(Shell.Id));
            }

            a[0] /= n;
            a[1] /= n;
            a[2] /= n;
        }

        var z = _count == 3 ? Cross(Sub(p[1], p[0]), Sub(p[2], p[0])) : Cross(Sub(p[2], p[0]), Sub(p[3], p[1]));
        Normalize(z);
        var edge = Sub(p[1], p[0]);
        var along = edge[0] * z[0] + edge[1] * z[1] + edge[2] * z[2];
        var x = new[] { edge[0] - along * z[0], edge[1] - along * z[1], edge[2] - along * z[2] };
        Normalize(x);
        var y = Cross(z, x);
        for (var c = 0; c < 3; c++)
        {
            axes[0, c] = x[c];
            axes[1, c] = y[c];
            axes[2, c] = z[c];
        }

        center = new double[3];
        foreach (var q in p)
        {
            center[0] += q[0] / _count;
            center[1] += q[1] / _count;
            center[2] += q[2] / _count;
        }
    }
}
