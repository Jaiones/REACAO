using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Parte não linear somada a um modelo linear nas incógnitas independentes: dá a sua força interna e a sua rigidez
/// tangente para os deslocamentos de tentativa e guarda a história quando o passo é confirmado.
/// </summary>
internal interface INonlinearPart
{
    void Evaluate(double[] q);

    void SubtractForces(double[] residual);

    void AddTangent(SparseMatrix tangent);

    void Commit();

    /// <summary>Maior força nodal da parte no estado de tentativa (escala da tolerância).</summary>
    double MaxForce { get; }

    /// <summary>Soma as forças internas da parte em cada nó (6 componentes globais), para as reações de apoio.</summary>
    void AddNodeForces(Dictionary<int, double[]> byNode);
}

/// <summary>Montagem comum das partes formadas por elementos com linhas de transformação para as incógnitas.</summary>
internal abstract class ElementPart : INonlinearPart
{
    protected abstract int Count { get; }

    protected abstract List<(int Q, double Coefficient)>[] Rows(int element);

    protected abstract double[] Force(int element);

    protected abstract double[,] Tangent(int element);

    protected abstract void Compute(int element, double[] u);

    public abstract void Commit();

    public abstract void AddNodeForces(Dictionary<int, double[]> byNode);

    public double MaxForce { get; private set; }

    public void Evaluate(double[] q)
    {
        void One(int e)
        {
            var rows = Rows(e);
            var u = new double[rows.Length];
            for (var i = 0; i < rows.Length; i++)
            {
                foreach (var (a, c) in rows[i])
                {
                    u[i] += c * q[a];
                }
            }

            Compute(e, u);
        }

        // Com poucos elementos, repartir entre as threads custa mais que a conta, e muito mais com a máquina ocupada.
        if (Count < 16)
        {
            for (var e = 0; e < Count; e++)
            {
                One(e);
            }
        }
        else
        {
            Parallel.For(0, Count, One);
        }

        var max = 0.0;
        for (var e = 0; e < Count; e++)
        {
            foreach (var value in Force(e))
            {
                max = Math.Max(max, Math.Abs(value));
            }
        }

        MaxForce = max;
    }

    public void SubtractForces(double[] residual)
    {
        for (var e = 0; e < Count; e++)
        {
            var rows = Rows(e);
            var force = Force(e);
            for (var i = 0; i < rows.Length; i++)
            {
                foreach (var (a, c) in rows[i])
                {
                    residual[a] -= c * force[i];
                }
            }
        }
    }

    public void AddTangent(SparseMatrix tangent)
    {
        for (var e = 0; e < Count; e++)
        {
            var rows = Rows(e);
            var k = Tangent(e);
            for (var i = 0; i < rows.Length; i++)
            {
                for (var j = 0; j < rows.Length; j++)
                {
                    var value = k[i, j];
                    if (value == 0)
                    {
                        continue;
                    }

                    foreach (var (a, ca) in rows[i])
                    {
                        foreach (var (b, cb) in rows[j])
                        {
                            tangent[a, b] += value * ca * cb;
                        }
                    }
                }
            }
        }
    }
}

/// <summary>Sólidos elastoplásticos como parte não linear (fora da rigidez linear, que os recebe com fator zero).</summary>
internal sealed class SolidPlasticPart : ElementPart
{
    private readonly (SolidElement Solid, SolidPlasticMaterial Law, SolidMatrices Matrices, List<(int, double)>[] Rows,
        double[][] Committed, double[][] Trial)[] _elements;
    private readonly (double[] Force, double[,] Tangent, SolidStress Mean, double Plastic)[] _parts;

    public SolidPlasticPart(IReadOnlyDictionary<SolidElement, SolidPlasticMaterial> materials, LinearStaticAnalysis.Snapshot snapshot)
    {
        var position = NonlinearLinkAnalysis.Positions(snapshot);
        _elements = materials.Select(kv =>
        {
            kv.Value.Check();
            var matrices = new SolidMatrices(kv.Key);
            var law = kv.Value.ForElement(kv.Key);
            var rows = kv.Key.Nodes
                .SelectMany(node => Enumerable.Range(0, 3).Select(c => NonlinearLinkAnalysis.Row(snapshot, position, node, c)))
                .ToArray();
            var count = matrices.PointCount;
            return (
                kv.Key, law, matrices, rows,
                Enumerable.Range(0, count).Select(_ => new double[law.StateSize]).ToArray(),
                Enumerable.Range(0, count).Select(_ => new double[law.StateSize]).ToArray());
        }).ToArray();
        _parts = new (double[], double[,], SolidStress, double)[_elements.Length];
    }

    /// <summary>Fatores de rigidez (zero) que tiram esses sólidos da montagem linear.</summary>
    public static Dictionary<int, double> LinearScale(IReadOnlyDictionary<SolidElement, SolidPlasticMaterial> materials) =>
        materials.Keys.ToDictionary(so => so.Id, _ => 0.0);

    protected override int Count => _elements.Length;

    protected override List<(int Q, double Coefficient)>[] Rows(int element) => _elements[element].Rows;

    protected override double[] Force(int element) => _parts[element].Force;

    protected override double[,] Tangent(int element) => _parts[element].Tangent;

    protected override void Compute(int element, double[] u)
    {
        var e = _elements[element];
        _parts[element] = e.Matrices.Plasticity(u, e.Law, e.Committed, e.Trial);
    }

    public override void Commit()
    {
        foreach (var e in _elements)
        {
            for (var g = 0; g < e.Committed.Length; g++)
            {
                e.Trial[g].CopyTo(e.Committed[g], 0);
            }
        }
    }

    public override void AddNodeForces(Dictionary<int, double[]> byNode)
    {
        for (var e = 0; e < _elements.Length; e++)
        {
            var nodes = _elements[e].Solid.Nodes;
            for (var i = 0; i < nodes.Count; i++)
            {
                if (!byNode.TryGetValue(nodes[i].Id, out var sum))
                {
                    byNode[nodes[i].Id] = sum = new double[6];
                }

                for (var c = 0; c < 3; c++)
                {
                    sum[c] += _parts[e].Force[3 * i + c];
                }
            }
        }
    }

    public IReadOnlyDictionary<int, SolidStress> Stresses => Enumerable.Range(0, _elements.Length).ToDictionary(e => _elements[e].Solid.Id, e => _parts[e].Mean);

    public IReadOnlyDictionary<int, double> PlasticStrains => Enumerable.Range(0, _elements.Length).ToDictionary(e => _elements[e].Solid.Id, e => _parts[e].Plastic);
}

/// <summary>
/// Cascas com seção em camadas como parte não linear: em cada elemento, a diferença entre a resposta das camadas (e
/// do cortante transversal com resistência limitada) e a do material homogêneo elástico, que continua na rigidez
/// linear do modelo.
/// </summary>
internal sealed class LayeredPart : ElementPart
{
    private const int Dof = 6;
    private readonly Element[] _elements;
    private readonly Dictionary<int, int> _byShell;

    public LayeredPart(IReadOnlyDictionary<ShellElement, LayeredSection> sections, LinearStaticAnalysis.Snapshot snapshot)
    {
        var position = NonlinearLinkAnalysis.Positions(snapshot);
        _elements = sections.OrderBy(kv => kv.Key.Id).Select(kv => new Element(kv.Key, kv.Value, snapshot, position)).ToArray();
        _byShell = _elements.Select((e, i) => (e.Shell.Id, i)).ToDictionary(x => x.Id, x => x.i);
    }

    protected override int Count => _elements.Length;

    protected override List<(int Q, double Coefficient)>[] Rows(int element) => _elements[element].Rows;

    protected override double[] Force(int element) => _elements[element].Force;

    protected override double[,] Tangent(int element) => _elements[element].Tangent;

    protected override void Compute(int element, double[] u) => _elements[element].Compute(u);

    public override void Commit()
    {
        foreach (var e in _elements)
        {
            e.Commit();
        }
    }

    public override void AddNodeForces(Dictionary<int, double[]> byNode)
    {
        foreach (var e in _elements)
        {
            for (var i = 0; i < e.Shell.Nodes.Count; i++)
            {
                var id = e.Shell.Nodes[i].Id;
                if (!byNode.TryGetValue(id, out var sum))
                {
                    byNode[id] = sum = new double[6];
                }

                for (var c = 0; c < Dof; c++)
                {
                    sum[c] += e.Force[Dof * i + c];
                }
            }
        }
    }

    /// <summary>Esforços no centro de uma casca em camadas (média dos pontos de integração); nulo se ela é linear.</summary>
    public ShellForces? Forces(int shellId) => _byShell.TryGetValue(shellId, out var i) ? _elements[i].Forces : null;

    /// <summary>Maior deformação plástica equivalente confirmada de cada casca.</summary>
    public IReadOnlyDictionary<int, double> PlasticStrains => _elements.ToDictionary(e => e.Shell.Id, e => e.PlasticStrain);

    /// <summary>Maior tensão de von Mises confirmada de cada casca.</summary>
    public IReadOnlyDictionary<int, double> VonMises => _elements.ToDictionary(e => e.Shell.Id, e => e.VonMises);

    /// <summary>
    /// Seção em camadas de um elemento de casca: dado o vetor de deslocamentos e giros dos nós (eixos globais),
    /// calcula a diferença entre a resposta das camadas e a do material homogêneo (força e tangente). Usada pela
    /// análise de pequenos deslocamentos (com as linhas para as incógnitas) e pela casca corrotacional.
    /// </summary>
    internal sealed class Element
    {
        private static readonly double Gauss = 1 / Math.Sqrt(3);
        private readonly IShellMatrices _matrices;
        private readonly int _size;
        private readonly double[,] _transform;   // local = T·global
        private readonly LayeredSection _section;
        private readonly double[,] _elastic;     // rigidez 6 × 6 da seção homogênea
        private readonly (double[,] B, double Weight, double[,]? Shear)[] _points;
        private readonly double _shearRigidity;
        // Criados quando a primeira camada escoa: numa ligação, a maior parte das cascas nunca chega lá.
        private double[][][] _committed = [];
        private double[][][] _trial = [];
        private readonly double[][] _shearCommitted;
        private readonly double[][] _shearTrial;

        // Cortante transversal nas camadas (todas de von Mises, sem resistência ao cortante da seção nem placa fina): o
        // cortante entra no critério J2 de cada camada.
        private readonly bool _layerShear;

        // Distorção das camadas = κ·γ com κ = 5/6 (rigidez elástica igual à do modelo linear) e Q = ∫τ dz: toda escoada, a
        // seção chega à área cheia t·fy/√3, como o LayeredShell do OpenSees (Reddy, 2ª ed., §6.2, para o κ).
        private const double ShearStrainFactor = 5.0 / 6;

        public Element(ShellElement shell, LayeredSection section, LinearStaticAnalysis.Snapshot? snapshot, Dictionary<int, int>? position)
        {
            Shell = shell;
            // Tamanho do elemento para a regularização do amolecimento: lado do quadrado de mesma área (no
            // triângulo, do par de triângulos que forma o quadrado).
            var size = Math.Sqrt((shell.IsTriangle ? 2 : 1) * shell.Area);
            // Armaduras com direção global: ângulo da direção do material projetada no plano do elemento.
            var turn = 0.0;
            if (shell.MaterialDirection is { } direction)
            {
                var (ax, ay, _, _) = shell.LocalAxes();
                turn = Math.Atan2(Vector3.Dot(direction, ay), Vector3.Dot(direction, ax));
            }

            _section = section with
            {
                Layers = section.Layers.Select(l => l with { Material = l.Material.ForLength(size).Rotated(turn) }).ToList(),
                ShearSofteningDistortion = section.ShearFractureEnergy > 0 && section.ShearStrength > 0
                    ? 2 * section.ShearFractureEnergy / (Math.Max(1 - Math.Clamp(section.ShearResidual, 0, 1), 1e-9) * section.ShearStrength * size)
                    : section.ShearSofteningDistortion,
            };
            section = _section;
            if (shell.Orthotropy is not null || shell.BendingThickness is not null || (shell.Modifiers ?? new ShellModifiers()) != new ShellModifiers())
            {
                throw new NotSupportedException(
                    $"Casca {shell.Id}: a seção em camadas vale para cascas isotrópicas, sem espessura de flexão própria nem fatores de rigidez.");
            }

            _layerShear = !shell.ThinPlate && section.ShearStrength <= 0 && section.Layers.All(l => l.Material.TransverseShear);
            var count = shell.Nodes.Count;
            _size = Dof * count;
            Rows = snapshot is null
                ? Array.Empty<List<(int, double)>>()
                : shell.Nodes.SelectMany(node => Enumerable.Range(0, Dof).Select(c => NonlinearLinkAnalysis.Row(snapshot, position!, node, c))).ToArray();
            Force = new double[_size];
            Tangent = new double[_size, _size];
            Forces = new ShellForces(shell.Id, 0, 0, 0, 0, 0, 0, 0, 0);
            if (shell.IsTriangle)
            {
                var triangle = new TriangleShellMatrices(shell);
                _matrices = triangle;
                _shearRigidity = triangle.ShearRigidityValue;
                if (section.ShearStrength > 0 && shell.ThinPlate)
                {
                    throw new NotSupportedException($"Casca {shell.Id}: a resistência ao cortante transversal não combina com a opção de placa fina.");
                }

                // Triângulo: deformações de membrana e curvaturas constantes, com as funções de forma lineares.
                var axes = triangle.Axes;
                var x = new double[3];
                var y = new double[3];
                for (var i = 0; i < 3; i++)
                {
                    var n = shell.Nodes[i];
                    x[i] = axes[0, 0] * n.X + axes[0, 1] * n.Y + axes[0, 2] * n.Z;
                    y[i] = axes[1, 0] * n.X + axes[1, 1] * n.Y + axes[1, 2] * n.Z;
                }

                var twice = (x[1] - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (y[1] - y[0]);
                var dx = new[] { (y[1] - y[2]) / twice, (y[2] - y[0]) / twice, (y[0] - y[1]) / twice };
                var dy = new[] { (x[2] - x[1]) / twice, (x[0] - x[2]) / twice, (x[1] - x[0]) / twice };
                var strain = Strain(dx, dy, 3);
                if (section.ShearStrength > 0 || _layerShear)
                {
                    // Com resistência ao cortante (ou cortante nas camadas): os três pontos do cortante MITC3 (meio dos lados), cada um com um
                    // terço da área, como na rigidez linear; membrana e flexão são constantes e dão o mesmo resultado.
                    _points = new[] { (0.5, 0.0), (0.5, 0.5), (0.0, 0.5) }
                        .Select(rs => (strain, Math.Abs(twice) / 6, (double[,]?)triangle.ShearRowsAt(rs.Item1, rs.Item2))).ToArray();
                }
                else
                {
                    _points = new[] { (strain, Math.Abs(twice) / 2, (double[,]?)null) };
                }
            }
            else
            {
                var quad = new ShellMatrices(shell);
                _matrices = quad;
                _shearRigidity = quad.ShearRigidity;
                if (section.ShearStrength > 0 && shell.ThinPlate)
                {
                    throw new NotSupportedException($"Casca {shell.Id}: a resistência ao cortante transversal não combina com a opção de placa fina.");
                }

                var points = new List<(double[,], double, double[,]?)>();
                foreach (var xi in new[] { -Gauss, Gauss })
                {
                    foreach (var eta in new[] { -Gauss, Gauss })
                    {
                        var (_, dx, dy, det) = quad.ShapeAt(xi, eta);
                        points.Add((Enhanced(Strain(dx, dy, 4), quad.IncompatibleAt(xi, eta), quad.MembraneRecover), det,
                            section.ShearStrength > 0 || _layerShear ? quad.ShearRowsAt(xi, eta) : null));
                    }
                }

                _points = points.ToArray();
            }

            _transform = new double[_size, _size];
            var unit = new double[_size];
            for (var j = 0; j < _size; j++)
            {
                unit[j] = 1;
                var local = _matrices.ToLocal(unit);
                unit[j] = 0;
                for (var i = 0; i < _size; i++)
                {
                    _transform[i, j] = local[i];
                }
            }

            // Seção homogênea elástica: membrana C·t e flexão C·t³/12, sem acoplamento.
            var e = shell.Material.ElasticModulus;
            var nu = shell.PoissonRatio;
            var c = e / (1 - nu * nu);
            double[,] plane = { { c, c * nu, 0 }, { c * nu, c, 0 }, { 0, 0, c * (1 - nu) / 2 } };
            var t = shell.Thickness;
            _elastic = new double[6, 6];
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                {
                    _elastic[i, j] = plane[i, j] * t;
                    _elastic[3 + i, 3 + j] = plane[i, j] * t * t * t / 12;
                }
            }

            _elasticSection = ElasticSection();
            _shearCommitted = _points.Select(_ => new double[3]).ToArray();
            _shearTrial = _points.Select(_ => new double[3]).ToArray();
        }

        private double[][][] States() => _points
            .Select(_ => _section.Layers.Select(layer => new double[layer.Material.StateSize]).ToArray()).ToArray();

        // Aço todo do mesmo material: enquanto nada escoou, a resposta das camadas é linear e dispensa o laço por camada.
        private readonly (double[,] Layer, double[,] Section, double Limit, double Bottom, double Top)? _elasticSection;
        private double[,]? _elasticTangent;
        private bool _yielded;      // alguma camada já escoou num passo confirmado
        private bool _elasticTrial; // o estado de tentativa é todo elástico, sem passar pelas camadas

        private (double[,], double[,], double, double, double)? ElasticSection()
        {
            var layers = _section.Layers;
            if (!_layerShear || layers.Count == 0 || layers.Any(l => l.Material.Creeps || l.Material != layers[0].Material)
                || layers[0].Material.ElasticLimit is not { } limit)
            {
                return null;
            }

            var layer = layers[0].Material.Update(new double[5], new double[layers[0].Material.StateSize], new double[layers[0].Material.StateSize]).Tangent;
            var whole = new double[8, 8];
            foreach (var l in layers)
            {
                for (var i = 0; i < 3; i++)
                {
                    for (var j = 0; j < 3; j++)
                    {
                        var value = layer[i, j] * l.Thickness;
                        whole[i, j] += value;
                        whole[i, 3 + j] += value * l.Z;
                        whole[3 + i, j] += value * l.Z;
                        whole[3 + i, 3 + j] += value * l.Z * l.Z;
                    }
                }

                whole[6, 6] += layer[3, 3] * l.Thickness * ShearStrainFactor;
                whole[7, 7] += layer[4, 4] * l.Thickness * ShearStrainFactor;
            }

            return (layer, whole, limit, layers.Min(l => l.Z), layers.Max(l => l.Z));
        }

        /// <summary>
        /// Passo todo elástico: força e tangente pela seção, sem o laço das camadas (mesmos números). Falso se alguma
        /// camada passa do escoamento; σ_vM é convexa em z, então basta olhar a primeira e a última.
        /// </summary>
        private bool ElasticStep(double[] local)
        {
            if (_yielded || _free is not null || _elasticSection is not { } elastic)
            {
                return false;
            }

            var highest = 0.0;
            Span<double> stress = stackalloc double[5];
            Span<double> all = stackalloc double[8 * _points.Length];
            all.Clear();
            for (var p = 0; p < _points.Length; p++)
            {
                var (b, _, shear) = _points[p];
                var strains = all.Slice(8 * p, 8);
                for (var r = 0; r < 6; r++)
                {
                    for (var c = 0; c < _size; c++)
                    {
                        strains[r] += b[r, c] * local[c];
                    }
                }

                for (var j = 0; j < shear!.GetLength(1); j++)
                {
                    var value = local[ShellMatrices.ShearDof(j)];
                    strains[6] += shear[0, j] * value;
                    strains[7] += shear[1, j] * value;
                }

                for (var side = 0; side < 2; side++)
                {
                    var z = side == 0 ? elastic.Bottom : elastic.Top;
                    for (var i = 0; i < 5; i++)
                    {
                        stress[i] = 0;
                        for (var j = 0; j < 5; j++)
                        {
                            stress[i] += elastic.Layer[i, j] * (j < 3 ? strains[j] + z * strains[3 + j] : ShearStrainFactor * strains[3 + j]);
                        }
                    }

                    highest = Math.Max(highest, Math.Sqrt(stress[0] * stress[0] - stress[0] * stress[1] + stress[1] * stress[1]
                        + 3 * (stress[2] * stress[2] + stress[3] * stress[3] + stress[4] * stress[4])));
                }
            }

            if (!(highest <= elastic.Limit))
            {
                return false;
            }

            var fl = new double[_size];
            var kl = _elasticTangent is null ? Scratch(ref _localTangent, _size) : null;
            var mean = new double[8];
            var area = _points.Sum(p => p.Weight);
            var forces = new double[8];
            var d = kl is null ? null : new double[8, 8];
            double Homogeneous(int r, int c) => r < 6 && c < 6 ? _elastic[r, c] : r == c ? _shearRigidity : 0;
            for (var p = 0; p < _points.Length; p++)
            {
                var (b, weight, shear) = _points[p];
                var strains = all.Slice(8 * p, 8);
                for (var r = 0; r < 8; r++)
                {
                    forces[r] = 0;
                    for (var c = 0; c < 8; c++)
                    {
                        mean[r] += elastic.Section[r, c] * strains[c] * weight / area;
                        forces[r] += (elastic.Section[r, c] - Homogeneous(r, c)) * strains[c];
                        if (d is not null)
                        {
                            d[r, c] = elastic.Section[r, c] - (1 - 1e-7) * Homogeneous(r, c);
                        }
                    }
                }

                if (d is not null)
                {
                    AddPoint(WithShear(b, shear!), weight, forces, d, fl, kl);
                    continue;
                }

                // Só a força, sem criar matrizes: é o que roda em cada iteração.
                for (var r = 0; r < 6; r++)
                {
                    for (var i = 0; i < _size; i++)
                    {
                        fl[i] += weight * b[r, i] * forces[r];
                    }
                }

                for (var j = 0; j < shear!.GetLength(1); j++)
                {
                    fl[ShellMatrices.ShearDof(j)] += weight * (shear[0, j] * forces[6] + shear[1, j] * forces[7]);
                }
            }

            _elasticTrial = true;
            _vonMisesTrial = highest;
            Finish(fl, kl, mean, local);
            _elasticTangent ??= Tangent;
            return true;
        }

        // Linhas da membrana e da flexão (6) seguidas das duas do cortante transversal, nos graus de flexão.
        private double[,] WithShear(double[,] b, double[,] shear)
        {
            var b8 = new double[8, _size];
            Array.Copy(b, b8, b.Length);
            for (var j = 0; j < shear.GetLength(1); j++)
            {
                b8[6, ShellMatrices.ShearDof(j)] += shear[0, j];
                b8[7, ShellMatrices.ShearDof(j)] += shear[1, j];
            }

            return b8;
        }

        // f += w·Bᵀ·F e, quando pedida, K += w·Bᵀ·D·B.
        private void AddPoint(double[,] rows, double weight, double[] forces, double[,] d, double[] fl, double[,]? kl)
        {
            var count = forces.Length;
            var db = kl is null ? null : new double[count, _size];
            for (var r = 0; db is not null && r < count; r++)
            {
                for (var j = 0; j < _size; j++)
                {
                    var sum = 0.0;
                    for (var c = 0; c < count; c++)
                    {
                        sum += d[r, c] * rows[c, j];
                    }

                    db[r, j] = sum;
                }
            }

            for (var i = 0; i < _size; i++)
            {
                for (var r = 0; r < count; r++)
                {
                    if (rows[r, i] == 0)
                    {
                        continue;
                    }

                    fl[i] += weight * rows[r, i] * forces[r];
                    for (var j = 0; db is not null && j < _size; j++)
                    {
                        kl![i, j] += weight * rows[r, i] * db[r, j];
                    }
                }
            }
        }

        public ShellElement Shell { get; }

        public List<(int Q, double Coefficient)>[] Rows { get; }

        public double[] Force { get; private set; }

        public double[,] Tangent { get; private set; }

        public ShellForces Forces { get; private set; }

        /// <summary>
        /// B do quadrilátero com os modos incompatíveis da membrana condensados como na rigidez linear (QM6):
        /// B̄ = B + G·X, com as amplitudes a = X·u da condensação elástica. Assim Σ w·B̄ᵀ·D·B̄ é exatamente a rigidez
        /// linear do elemento e a parte em camadas tira dela só o que muda. Com o B bilinear puro, a diferença
        /// K_QM6 − K_Q4 ficava negativa na flexão no plano quando a seção escoava, e a análise convergia para um giro
        /// absurdo perto do colapso (achado da comparação com o OpenSees, chapa em balanço fletida no plano).
        /// </summary>
        private static double[,] Enhanced(double[,] b, double[,] g, double[,] recover)
        {
            for (var r = 0; r < 3; r++)
            {
                for (var i = 0; i < 4; i++)
                {
                    for (var a = 0; a < 4; a++)
                    {
                        b[r, 6 * i] -= g[r, a] * recover[a, 2 * i];
                        b[r, 6 * i + 1] -= g[r, a] * recover[a, 2 * i + 1];
                    }
                }
            }

            return b;
        }

        /// <summary>Deformações de membrana e curvaturas (6 × n) com as rotações da normal βx = θy e βy = −θx.</summary>
        private static double[,] Strain(double[] dx, double[] dy, int count)
        {
            var b = new double[6, Dof * count];
            for (var i = 0; i < count; i++)
            {
                b[0, 6 * i] = dx[i];
                b[1, 6 * i + 1] = dy[i];
                b[2, 6 * i] = dy[i];
                b[2, 6 * i + 1] = dx[i];
                b[3, 6 * i + 4] = dx[i];
                b[4, 6 * i + 3] = -dy[i];
                b[5, 6 * i + 4] = dy[i];
                b[5, 6 * i + 3] = -dx[i];
            }

            return b;
        }

        /// <summary>Maior deformação plástica equivalente confirmada entre pontos e camadas.</summary>
        public double PlasticStrain { get; private set; }

        /// <summary>Maior tensão de von Mises confirmada entre pontos e camadas.</summary>
        public double VonMises { get; private set; }

        private double _vonMisesTrial;

        public void Commit()
        {
            VonMises = _vonMisesTrial;
            PlasticStrain = 0;
            if (_elasticTrial)
            {
                return;
            }

            for (var p = 0; p < _points.Length; p++)
            {
                for (var l = 0; l < _committed[p].Length; l++)
                {
                    PlasticStrain = Math.Max(PlasticStrain, _section.Layers[l].Material.PlasticStrain(_trial[p][l]));
                    _trial[p][l].CopyTo(_committed[p][l], 0);
                    _stressTrial?[p][l].CopyTo(_stress![p][l], 0);
                }

                _shearTrial[p].CopyTo(_shearCommitted[p], 0);
            }

            _yielded = PlasticStrain > 0;
        }

        // Fluência das camadas que fluem (método passo a passo com corretor do ponto médio, como nas fibras): deformação
        // livre de cada camada em cada ponto, [εx, εy, γxy], e a história das variações de tensão.
        private double[][][]? _free;
        private double[][][]? _freeBase;
        private double[][][]? _freeIncrement;
        private double[][][]? _stressTrial;
        private double[][][]? _stress;
        private double[][][]? _recorded;
        private readonly List<(double Time, double[][][] Change)> _history = new();

        /// <summary>Fração (0 a 1) do acréscimo de deformação livre do intervalo já aplicada.</summary>
        public double CreepFraction { get; set; }

        private double[][][] Arrays() => _points.Select(_ => _section.Layers.Select(_ => new double[3]).ToArray()).ToArray();

        private double[]? FreeStrain(int p, int l)
        {
            if (_free is null || !_section.Layers[l].Material.Creeps)
            {
                return null;
            }

            if (_freeIncrement is null)
            {
                return _free[p][l];
            }

            return new[]
            {
                _freeBase![p][l][0] + CreepFraction * _freeIncrement[p][l][0],
                _freeBase[p][l][1] + CreepFraction * _freeIncrement[p][l][1],
                _freeBase[p][l][2] + CreepFraction * _freeIncrement[p][l][2],
            };
        }

        /// <summary>Registra a variação de tensão das camadas que fluem desde o último registro, com a idade dada.</summary>
        public void RecordStress(double time)
        {
            if (_stress is null)
            {
                return;
            }

            _recorded ??= Arrays();
            var change = Arrays();
            var any = false;
            for (var p = 0; p < _points.Length; p++)
            {
                for (var l = 0; l < _section.Layers.Count; l++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        change[p][l][c] = _stress[p][l][c] - _recorded[p][l][c];
                        _recorded[p][l][c] = _stress[p][l][c];
                        any |= change[p][l][c] != 0;
                    }
                }
            }

            if (any)
            {
                _history.Add((time, change));
            }
        }

        /// <summary>Flexibilidade inicial C0⁻¹ (estado plano) de cada camada.</summary>
        private double[][,] Compliances() => _section.Layers.Select(layer =>
        {
            var c = layer.Material.Update(new double[3], new double[layer.Material.StateSize], new double[layer.Material.StateSize]).Tangent;
            var det = c[0, 0] * (c[1, 1] * c[2, 2] - c[1, 2] * c[2, 1]) - c[0, 1] * (c[1, 0] * c[2, 2] - c[1, 2] * c[2, 0])
                + c[0, 2] * (c[1, 0] * c[2, 1] - c[1, 1] * c[2, 0]);
            var inv = new double[3, 3];
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                {
                    int i1 = (j + 1) % 3, i2 = (j + 2) % 3, j1 = (i + 1) % 3, j2 = (i + 2) % 3;
                    inv[i, j] = (c[i1, j1] * c[i2, j2] - c[i1, j2] * c[i2, j1]) / det;
                }
            }

            return inv;
        }).ToArray();

        /// <summary>Começa um intervalo: deformação livre das variações de tensão anteriores e da retração.</summary>
        public void BeginCreep(TimeProperties properties, double from, double to)
        {
            _free ??= Arrays();
            _freeBase = _free.Select(a => a.Select(b => (double[])b.Clone()).ToArray()).ToArray();
            _freeIncrement = Arrays();
            var compliance = Compliances();
            foreach (var (time, change) in _history)
            {
                var coefficient = properties.Creep(to, time) - properties.Creep(Math.Max(from, time), time);
                Add(change, coefficient, compliance);
            }

            if (properties.Shrinkage is { } shrinkage)
            {
                var strain = shrinkage(to) - shrinkage(from);
                for (var p = 0; p < _points.Length; p++)
                {
                    for (var l = 0; l < _section.Layers.Count; l++)
                    {
                        if (_section.Layers[l].Material.Creeps)
                        {
                            _freeIncrement[p][l][0] += strain;
                            _freeIncrement[p][l][1] += strain;
                        }
                    }
                }
            }

            CreepFraction = 0;
        }

        private void Add(double[][][] change, double coefficient, double[][,] compliance)
        {
            for (var p = 0; p < _points.Length; p++)
            {
                for (var l = 0; l < _section.Layers.Count; l++)
                {
                    if (!_section.Layers[l].Material.Creeps)
                    {
                        continue;
                    }

                    for (var i = 0; i < 3; i++)
                    {
                        for (var j = 0; j < 3; j++)
                        {
                            _freeIncrement![p][l][i] += coefficient * compliance[l][i, j] * change[p][l][j];
                        }
                    }
                }
            }
        }

        /// <summary>Corretor do ponto médio; falso sem variação de tensão no intervalo.</summary>
        public bool BeginCorrection(TimeProperties properties, double from, double to)
        {
            var middle = (from + to) / 2;
            if (_history.Count == 0 || _history[^1].Time != middle)
            {
                return false;
            }

            _freeBase = _free!.Select(a => a.Select(b => (double[])b.Clone()).ToArray()).ToArray();
            _freeIncrement = Arrays();
            Add(_history[^1].Change, properties.Creep(to, middle), Compliances());
            CreepFraction = 0;
            return true;
        }

        /// <summary>Fim do intervalo: o acréscimo entra na deformação livre e a variação de tensão entra na história.</summary>
        public void EndCreep(double from, double to)
        {
            for (var p = 0; p < _points.Length; p++)
            {
                for (var l = 0; l < _section.Layers.Count; l++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        _free![p][l][c] = _freeBase![p][l][c] + _freeIncrement![p][l][c];
                    }
                }
            }

            _freeBase = null;
            _freeIncrement = null;
            CreepFraction = 0;
            RecordStress((from + to) / 2);
        }

        /// <summary>
        /// Cortante transversal elastoplástico: a resultante é limitada pela resistência, que pode cair com a
        /// distorção plástica acumulada até o valor residual. Estado: distorção plástica (2) e a acumulada.
        /// </summary>
        private (double[] Q, double[,] D) Shear(double[] gamma, double[] committed, double[] trial)
        {
            var k = _shearRigidity;
            double[] q = { k * (gamma[0] - committed[0]), k * (gamma[1] - committed[1]) };
            committed.CopyTo(trial, 0);
            var strength = _section.ShearStrength;
            var residual = Math.Clamp(_section.ShearResidual, 0, 1);
            var range = _section.ShearSofteningDistortion;
            var slope = residual < 1 && range > 0 ? (1 - residual) / range : 0.0;
            double Capacity(double accumulated) => residual < 1 && range <= 0 && accumulated > 0
                ? strength * residual
                : strength * Math.Max(residual, 1 - slope * accumulated);
            var norm = Math.Sqrt(q[0] * q[0] + q[1] * q[1]);
            if (norm <= Capacity(committed[2]) * (1 + 1e-12))
            {
                return (q, new[,] { { k, 0 }, { 0, k } });
            }

            // Retorno radial com a resistência do fim do passo: v = v0·(1 − s·κ), κ = κ0 + (|Q| − v)/k.
            var softening = strength * slope / k;
            if (softening >= 1)
            {
                throw new ArgumentException(
                    $"Casca {Shell.Id}: a queda da resistência ao cortante é mais brusca que a descarga elástica; aumente a distorção de amolecimento.");
            }

            var reached = (strength * (1 - slope * committed[2]) - softening * norm) / (1 - softening);
            var derivative = -softening / (1 - softening);
            if (reached <= strength * residual || (residual < 1 && range <= 0))
            {
                reached = strength * residual;
                derivative = 0;
            }

            var slip = (norm - reached) / k;
            double[] direction = { q[0] / norm, q[1] / norm };
            trial[0] = committed[0] + slip * direction[0];
            trial[1] = committed[1] + slip * direction[1];
            trial[2] = committed[2] + slip;
            var d = new double[2, 2];
            for (var i = 0; i < 2; i++)
            {
                for (var j = 0; j < 2; j++)
                {
                    // Piso de rigidez (só na tangente): o patamar não deixa a matriz singular.
                    d[i, j] = k * (reached / norm * ((i == j ? 1.0 : 0.0) - direction[i] * direction[j]) + derivative * direction[i] * direction[j]
                        + (i == j ? 1e-7 : 0.0));
                }
            }

            return (new[] { reached * direction[0], reached * direction[1] }, d);
        }

        [ThreadStatic]
        private static double[,]? _localTangent, _halfTurned;

        /// <summary>Matriz de trabalho zerada, uma por thread: a conta passa aqui por elemento em cada iteração.</summary>
        private static double[,] Scratch(ref double[,]? kept, int size)
        {
            if (kept is null || kept.GetLength(0) != size)
            {
                return kept = new double[size, size];
            }

            Array.Clear(kept);
            return kept;
        }

        public void Compute(double[] u)
        {
            var local = new double[_size];
            for (var i = 0; i < _size; i++)
            {
                var sum = 0.0;
                for (var j = 0; j < _size; j++)
                {
                    sum += _transform[i, j] * u[j];
                }

                local[i] = sum;
            }

            if (ElasticStep(local))
            {
                return;
            }

            _elasticTrial = false;
            if (_committed.Length == 0)
            {
                (_committed, _trial) = (States(), States());
            }

            var fl = new double[_size];
            var kl = Scratch(ref _localTangent, _size);
            var mean = new double[8];
            var area = _points.Sum(p => p.Weight);
            _vonMisesTrial = 0;
            // Com o cortante nas camadas, as resultantes têm 8 componentes: N (3), M (3) e Q (2). As matrizes de trabalho
            // são as mesmas em todos os pontos e camadas: criá-las a cada volta custava mais que a conta.
            var n8 = _layerShear ? 8 : 6;
            var d = new double[n8, n8];
            var layerStrain = new double[_layerShear ? 5 : 3];
            var stress = new double[layerStrain.Length];
            var tangent = new double[layerStrain.Length, layerStrain.Length];
            // τ da camada pesa t na resultante Q. A tangente exata (linhas 1, colunas κ) não é simétrica: a
            // aproximação simétrica √κ nas duas é exata no elástico, e o resíduo segue exato.
            var root = Math.Sqrt(ShearStrainFactor);
            double[] rowWeight = [1, 1, 1, 0, 0, 0, root, root];
            for (var p = 0; p < _points.Length; p++)
            {
                var (b, weight, shear) = _points[p];
                var e = new double[6];
                for (var r = 0; r < 6; r++)
                {
                    for (var c = 0; c < _size; c++)
                    {
                        e[r] += b[r, c] * local[c];
                    }
                }

                var gamma8 = new double[2];
                if (_layerShear)
                {
                    for (var j = 0; j < shear!.GetLength(1); j++)
                    {
                        var value = local[ShellMatrices.ShearDof(j)];
                        gamma8[0] += shear[0, j] * value;
                        gamma8[1] += shear[1, j] * value;
                    }
                }

                var forces = new double[n8];
                Array.Clear(d);
                for (var l = 0; l < _section.Layers.Count; l++)
                {
                    var layer = _section.Layers[l];
                    for (var c = 0; c < 3; c++)
                    {
                        layerStrain[c] = e[c] + layer.Z * e[3 + c];
                    }

                    if (_layerShear)
                    {
                        layerStrain[3] = ShearStrainFactor * gamma8[0];
                        layerStrain[4] = ShearStrainFactor * gamma8[1];
                    }

                    if (FreeStrain(p, l) is { } free)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            layerStrain[c] -= free[c];
                        }
                    }

                    layer.Material.Update(layerStrain, _committed[p][l], _trial[p][l], stress, tangent);
                    var shearSquares = 0.0;
                    for (var c = 2; c < stress.Length; c++)
                    {
                        shearSquares += stress[c] * stress[c];
                    }

                    _vonMisesTrial = Math.Max(_vonMisesTrial, Math.Sqrt(stress[0] * stress[0] - stress[0] * stress[1] + stress[1] * stress[1]
                        + 3 * shearSquares));
                    if (_section.Layers[l].Material.Creeps)
                    {
                        _stressTrial ??= Arrays();
                        _stress ??= Arrays();
                        Array.Copy(stress, _stressTrial[p][l], 3);
                    }

                    if (_layerShear)
                    {
                        rowWeight[3] = rowWeight[4] = rowWeight[5] = layer.Z;
                        for (var r = 0; r < 2; r++)
                        {
                            forces[6 + r] += stress[3 + r] * layer.Thickness;
                        }

                        for (var i = 0; i < 8; i++)
                        {
                            for (var j = 0; j < 8; j++)
                            {
                                if (i < 6 && j < 6)
                                {
                                    continue;
                                }

                                var si = i < 6 ? i % 3 : 3 + i - 6;
                                var sj = j < 6 ? j % 3 : 3 + j - 6;
                                d[i, j] += tangent[si, sj] * layer.Thickness * rowWeight[i] * rowWeight[j];
                            }
                        }
                    }
                    for (var i = 0; i < 3; i++)
                    {
                        forces[i] += stress[i] * layer.Thickness;
                        forces[3 + i] += stress[i] * layer.Thickness * layer.Z;
                        for (var j = 0; j < 3; j++)
                        {
                            var value = tangent[i, j] * layer.Thickness;
                            d[i, j] += value;
                            d[i, 3 + j] += value * layer.Z;
                            d[3 + i, j] += value * layer.Z;
                            d[3 + i, 3 + j] += value * layer.Z * layer.Z;
                        }
                    }
                }

                for (var r = 0; r < 6; r++)
                {
                    mean[r] += forces[r] * weight / area;
                    for (var c = 0; c < 6; c++)
                    {
                        forces[r] -= _elastic[r, c] * e[c];
                        // Piso de rigidez de 10⁻⁷ da seção elástica (só na tangente): seção toda no patamar não deixa a
                        // matriz singular.
                        d[r, c] -= (1 - 1e-7) * _elastic[r, c];
                    }
                }

                // Deformações generalizadas: as 6 da membrana e flexão e, com o cortante nas camadas, as 2 distorções
                // (linhas do cortante do modelo linear, nos graus de flexão).
                if (_layerShear)
                {
                    for (var r = 0; r < 2; r++)
                    {
                        mean[6 + r] += forces[6 + r] * weight / area;
                        forces[6 + r] -= _shearRigidity * gamma8[r];
                        d[6 + r, 6 + r] -= (1 - 1e-7) * _shearRigidity;
                    }
                }

                AddPoint(_layerShear ? WithShear(b, shear!) : b, weight, forces, d, fl, kl);
                if (shear is null || _layerShear)
                {
                    continue;
                }

                var gamma = new double[2];
                var columns = shear.GetLength(1);
                for (var j = 0; j < columns; j++)
                {
                    var value = local[ShellMatrices.ShearDof(j)];
                    gamma[0] += shear[0, j] * value;
                    gamma[1] += shear[1, j] * value;
                }

                var (q, dq) = Shear(gamma, _shearCommitted[p], _shearTrial[p]);
                mean[6] += q[0] * weight / area;
                mean[7] += q[1] * weight / area;
                for (var i = 0; i < columns; i++)
                {
                    var row = ShellMatrices.ShearDof(i);
                    for (var r = 0; r < 2; r++)
                    {
                        fl[row] += weight * shear[r, i] * (q[r] - _shearRigidity * gamma[r]);
                        for (var j = 0; j < columns; j++)
                        {
                            var sum = 0.0;
                            for (var c = 0; c < 2; c++)
                            {
                                sum += (dq[r, c] - (r == c ? _shearRigidity : 0)) * shear[c, j];
                            }

                            kl[row, ShellMatrices.ShearDof(j)] += weight * shear[r, i] * sum;
                        }
                    }
                }
            }

            Finish(fl, kl, mean, local);
        }

        // Para os eixos globais: f = Tᵀ·f_l e K = Tᵀ·K_l·T (sem K_l, fica a tangente elástica já guardada).
        private void Finish(double[] fl, double[,]? kl, double[] mean, double[] local)
        {
            var half = kl is null ? null : Scratch(ref _halfTurned, _size);
            for (var i = 0; kl is not null && i < _size; i++)
            {
                for (var q = 0; q < _size; q++)
                {
                    var value = kl[i, q];
                    if (value == 0)
                    {
                        continue;
                    }

                    for (var j = 0; j < _size; j++)
                    {
                        half![i, j] += value * _transform[q, j];
                    }
                }
            }

            var force = new double[_size];
            var tangentGlobal = kl is null ? _elasticTangent! : new double[_size, _size];
            for (var i = 0; i < _size; i++)
            {
                for (var p = 0; p < _size; p++)
                {
                    var t = _transform[p, i];
                    if (t == 0)
                    {
                        continue;
                    }

                    force[i] += t * fl[p];
                    for (var j = 0; kl is not null && j < _size; j++)
                    {
                        tangentGlobal[i, j] += t * half![p, j];
                    }
                }
            }

            Force = force;
            Tangent = tangentGlobal;
            var limited = _points[0].Shear is not null;  // resistência ao cortante ou cortante nas camadas
            var linear = limited ? null : _matrices.Forces(local);
            // Momento positivo traciona a face −z: M = −∫σ·z dz.
            Forces = new ShellForces(
                Shell.Id, mean[0], mean[1], mean[2], -mean[3], -mean[4], -mean[5],
                linear?.Qx ?? mean[6], linear?.Qy ?? mean[7]);
        }
    }
}
