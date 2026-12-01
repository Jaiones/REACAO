using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Material elastoplástico de um sólido: critério de von Mises com tensão de escoamento <paramref name="YieldStress"/>
/// e encruamento isótropo linear de módulo plástico <paramref name="HardeningModulus"/> (dσ/dε_p; zero = patamar). As
/// constantes elásticas são as do material do elemento.
/// </summary>
public sealed record SolidPlasticMaterial(double YieldStress, double HardeningModulus = 0)
{
    /// <summary>
    /// Resistência à tração uniaxial. Quando informada, o critério passa a ser o de Drucker–Prager (resistência
    /// dependente da pressão, para concreto, rocha e solo), com <see cref="YieldStress"/> como resistência à
    /// compressão uniaxial. <see cref="HardeningModulus"/> passa a ser a variação da resistência à tração com a
    /// deformação plástica na tração uniaxial (positivo = encruamento, negativo = amolecimento), e a razão fc/ft se
    /// mantém.
    /// </summary>
    public double? TensileStrength { get; init; }

    /// <summary>
    /// Drucker–Prager com amolecimento: fração das resistências iniciais que resta depois de toda a queda (0 a 1).
    /// O amolecimento representa a perda de coesão do concreto ou do solo de forma distribuída; o resultado depende
    /// do tamanho dos elementos na zona que amolece.
    /// </summary>
    public double ResidualStrength { get; init; } = 0.1;

    /// <summary>
    /// Drucker–Prager com amolecimento regularizado: energia de fratura Gf (força por comprimento). Em cada sólido
    /// o módulo de amolecimento na tração uniaxial passa a ser −ft²·h/(2·Gf), com h a raiz cúbica do volume, de modo
    /// que a energia gasta até a resistência se anular não depende da malha (faixa de fissuração; Bažant e Oh,
    /// 1983). Substitui <see cref="HardeningModulus"/>.
    /// </summary>
    public double FractureEnergy { get; init; }

    /// <summary>
    /// Concreto com fissura distribuída de direção fixa (modelo de deformação total com fissura fixa; Rots e
    /// Blaauwendraad, "Crack models for concrete: discrete or smeared? Fixed, multi-directional or rotating?", Heron,
    /// 1989; Feenstra, tese, TU Delft, 1993). Elástico até a maior tensão principal chegar a <see cref="TensileStrength"/>;
    /// aí os eixos principais ficam fixos e, em cada um, a tensão normal segue a lei uniaxial da deformação
    /// equivalente ε̃ = σ_elástica/E: tração linear até ft, abertura de fissura com amolecimento linear e energia
    /// <see cref="FractureEnergy"/> na faixa de tamanho h (raiz cúbica do volume do sólido; Bažant e Oh, 1983),
    /// descarga secante para a origem; compressão elástica. O
    /// cortante nos planos de uma direção fissurada fica com a fração <see cref="ShearRetention"/> do módulo G.
    /// </summary>
    public bool FixedCrack { get; init; }

    /// <summary>Fissura fixa: fração do módulo de cisalhamento que fica nos planos fissurados (0 a 1).</summary>
    public double ShearRetention { get; init; } = 0.2;

    /// <summary>Tamanho h da faixa de fissuração (raiz cúbica do volume do sólido); preenchido por elemento.</summary>
    internal double CharacteristicLength { get; init; }

    /// <summary>Tamanho do estado guardado em cada ponto de integração.</summary>
    internal int StateSize => FixedCrack ? 13 : 7;

    /// <summary>
    /// Concreto com fissura distribuída de direção fixa (ver <see cref="FixedCrack"/>): resistências à compressão
    /// (só para conferência; a compressão fica elástica) e à tração, energia de fratura (força por comprimento) e
    /// retenção de cortante.
    /// </summary>
    public static SolidPlasticMaterial SmearedCrack(double compressiveStrength, double tensileStrength, double fractureEnergy, double shearRetention = 0.2) =>
        new(compressiveStrength) { TensileStrength = tensileStrength, FractureEnergy = fractureEnergy, FixedCrack = true, ShearRetention = shearRetention };

    /// <summary>O material de um sólido dado (com a energia de fratura, o amolecimento depende do tamanho dele).</summary>
    internal SolidPlasticMaterial ForElement(SolidElement solid) =>
        FixedCrack
            ? this with { CharacteristicLength = Math.Cbrt(solid.Volume) }
            : FractureEnergy > 0 && TensileStrength is { } ft
                ? this with { HardeningModulus = -ft * ft * Math.Cbrt(solid.Volume) / (2 * FractureEnergy) }
                : this;

    /// <summary>
    /// Dilatância no critério de Drucker–Prager, de 0 (escoamento sem variação de volume) a 1 (fluxo associado).
    /// </summary>
    public double Dilatancy { get; init; } = 1;

    /// <summary>
    /// Drucker–Prager ajustado às resistências uniaxiais: α·I1 + √J2 = k, com α = (fc − ft)/(√3·(fc + ft)) e
    /// k = 2·fc·ft/(√3·(fc + ft)); sem <paramref name="hardeningModulus"/> é elástico perfeitamente plástico.
    /// </summary>
    public static SolidPlasticMaterial DruckerPrager(
        double compressiveStrength, double tensileStrength, double dilatancy = 1, double hardeningModulus = 0, double residualStrength = 0.1) =>
        new(compressiveStrength, hardeningModulus) { TensileStrength = tensileStrength, Dilatancy = dilatancy, ResidualStrength = residualStrength };

    internal void Check()
    {
        if (YieldStress <= 0 || (TensileStrength is null && HardeningModulus < 0))
        {
            throw new ArgumentException("Tensão de escoamento positiva e módulo de encruamento não negativo.");
        }

        if (FixedCrack && (TensileStrength is not > 0 || FractureEnergy <= 0 || ShearRetention < 0 || ShearRetention > 1))
        {
            throw new ArgumentException("Fissura fixa: resistência à tração e energia de fratura positivas, retenção de cortante entre 0 e 1.");
        }

        if (FractureEnergy < 0 || (FractureEnergy > 0 && TensileStrength is null))
        {
            throw new ArgumentException("A energia de fratura vale para o Drucker–Prager e precisa ser positiva.");
        }

        if (TensileStrength is { } tensile && (tensile <= 0 || tensile > YieldStress || Dilatancy < 0 || Dilatancy > 1 || ResidualStrength < 0 || ResidualStrength > 1))
        {
            throw new ArgumentException(
                "Drucker–Prager: resistência à tração positiva e não maior que a de compressão, dilatância e resistência residual entre 0 e 1.");
        }
    }
}

/// <summary>Estado convergido de um passo da análise elastoplástica de sólidos.</summary>
/// <param name="Stresses">Tensão média de cada sólido plástico.</param>
/// <param name="PlasticStrains">Deformação plástica equivalente média de cada sólido plástico.</param>
public sealed record SolidPlasticStep(
    double LoadFactor,
    IReadOnlyDictionary<int, NodeDisplacement> Displacements,
    IReadOnlyDictionary<int, SupportReaction> Reactions,
    IReadOnlyDictionary<int, SolidStress> Stresses,
    IReadOnlyDictionary<int, double> PlasticStrains,
    int Iterations);

/// <summary>
/// Análise estática com plasticidade nos sólidos (pequenos deslocamentos): os sólidos listados seguem o critério de
/// von Mises com retorno radial e tangente consistente; o resto do modelo (barras, cascas, sólidos não listados,
/// restrições entre nós) entra pela sua rigidez linear. A carga cresce em passos e cada passo é equilibrado por
/// Newton-Raphson; com <c>path</c> o fator de carga visita uma sequência de valores (descarga, ciclos); com
/// <c>control</c> o deslocamento de um nó segue o alvo e o fator de carga é incógnita (ramo descendente). Com
/// <see cref="SolidPlasticMaterial.SmearedCrack"/> o concreto fissura com direção fixa.
/// Referências: Simo e Hughes, Computational Inelasticity, 1998, cap. 3; Hughes, "Generalization of selective
/// integration procedures to anisotropic and nonlinear media", IJNME, 1980 (B-barra).
/// </summary>
/// <remarks>
/// Controle de carga: perto da carga de colapso com patamar perfeito a rigidez fica singular e a análise para com
/// mensagem. O hexaedro usa B-barra e não tem os modos incompatíveis: em flexão, prefira tetraedros de 10 nós ou
/// várias camadas de elementos. O tetraedro de 4 nós trava com escoamento a volume constante.
/// </remarks>
public static class SolidPlasticityAnalysis
{
    public static IReadOnlyList<SolidPlasticStep> Run(
        StructuralModel model,
        LoadCase loadCase,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial> materials,
        int steps = 10,
        double tolerance = 1e-8,
        int maxIterations = 40,
        IReadOnlyList<double>? path = null,
        (Node Node, int Component, double Target)? control = null)
    {
        if (loadCase.SupportDisplacements.Any(d => d.Values.Any(v => v != 0)) || loadCase.SolidTemperatures.Count > 0)
        {
            throw new NotSupportedException("A análise elastoplástica de sólidos não aceita recalques impostos nem temperatura nos sólidos.");
        }

        if (model.Supports.Any(s => s.Axes is not null))
        {
            throw new NotSupportedException("A análise elastoplástica de sólidos não aceita apoios inclinados.");
        }

        foreach (var m in materials.Values)
        {
            m.Check();
        }

        // Os sólidos plásticos saem da rigidez linear (fator zero) e entram pela sua força interna.
        var scale = materials.Keys.ToDictionary(so => so.Id, _ => 0.0);
        LinearStaticAnalysis.SolveOptions Options(double[]? imposed) => new() { SolidScale = scale, AssembleOnly = imposed is null, Imposed = imposed };
        LinearStaticAnalysis.RunOnce(model, loadCase, Options(null), out var snapshot);
        var k = snapshot.Stiffness;
        var load = snapshot.ReducedLoad;
        var n = load.Length;
        var position = NonlinearLinkAnalysis.Positions(snapshot);
        var elements = materials.Select(kv =>
        {
            var matrices = new SolidMatrices(kv.Key);
            var rows = kv.Key.Nodes
                .SelectMany(node => Enumerable.Range(0, 3).Select(c => NonlinearLinkAnalysis.Row(snapshot, position, node, c)))
                .ToArray();
            var count = matrices.PointCount;
            return (
                Solid: kv.Key, Law: kv.Value.ForElement(kv.Key), Matrices: matrices, Rows: rows,
                Committed: Enumerable.Range(0, count).Select(_ => new double[kv.Value.StateSize]).ToArray(),
                Trial: Enumerable.Range(0, count).Select(_ => new double[kv.Value.StateSize]).ToArray());
        }).ToList();

        var q = new double[n];
        var zeros = new double[n];
        var homogeneous = new LoadCase(loadCase.Name);
        var fixedState = LinearStaticAnalysis.RunOnce(model, loadCase, Options(zeros), out _);
        var nodeIndex = snapshot.Nodes.Select((node, i) => (node.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var forceScale = Math.Max(load.Max(Math.Abs), double.Epsilon);
        var results = new List<SolidPlasticStep>();
        var origin = 0.0;
        // Controle de deslocamento (Batoz e Dhatt, 1979): o fator de carga é incógnita e o deslocamento do nó de
        // controle segue o alvo; permite seguir o ramo descendente do amolecimento.
        var controlRow = control is { } ctl ? NonlinearLinkAnalysis.Row(snapshot, position, ctl.Node, ctl.Component) : null;
        double Controlled(double[] v) => controlRow!.Sum(t => t.Coefficient * v[t.Q]);
        var lambdaState = 0.0;
        foreach (var destination in path ?? new[] { 1.0 })
        {
            for (var step = 1; step <= steps; step++)
            {
                var lambda = controlRow is null ? origin + (destination - origin) * step / steps : lambdaState;
                var controlTarget = control is { } c0 ? c0.Target * destination * step / steps : 0.0;
                var parts = new (double[] Force, double[,] Tangent, SolidStress Mean, double Plastic)[elements.Count];
                var converged = false;
                var iterations = 0;
                for (var iteration = 1; iteration <= maxIterations; iteration++)
                {
                    iterations = iteration;
                    var residual = k.Multiply(q);
                    for (var i = 0; i < n; i++)
                    {
                        residual[i] = lambda * load[i] - residual[i];
                    }

                    var current = q;
                    Parallel.For(0, elements.Count, e =>
                    {
                        var element = elements[e];
                        var u = element.Rows.Select(row => row.Sum(t => t.Coefficient * current[t.Q])).ToArray();
                        parts[e] = element.Matrices.Plasticity(u, element.Law, element.Committed, element.Trial);
                    });
                    var largest = 0.0;
                    for (var e = 0; e < elements.Count; e++)
                    {
                        var rows = elements[e].Rows;
                        for (var i = 0; i < rows.Length; i++)
                        {
                            largest = Math.Max(largest, Math.Abs(parts[e].Force[i]));
                            foreach (var (a, ca) in rows[i])
                            {
                                residual[a] -= ca * parts[e].Force[i];
                            }
                        }
                    }

                    forceScale = Math.Max(forceScale, Math.Abs(lambda) * load.Max(Math.Abs));
                    var controlError = controlRow is null ? 0.0 : Math.Abs(controlTarget - Controlled(q));
                    if (residual.Max(Math.Abs) <= tolerance * Math.Max(forceScale, 1e-3 * largest)
                        && controlError <= 1e-9 * Math.Max(Math.Abs(controlTarget), 1e-12) && (controlRow is null || iteration > 1))
                    {
                        converged = true;
                        break;
                    }

                    var tangent = new SparseMatrix(n);
                    for (var i = 0; i < n; i++)
                    {
                        foreach (var (j, value) in k.Row(i))
                        {
                            tangent[i, j] = value;
                        }
                    }

                    for (var e = 0; e < elements.Count; e++)
                    {
                        var rows = elements[e].Rows;
                        for (var i = 0; i < rows.Length; i++)
                        {
                            for (var j = 0; j < rows.Length; j++)
                            {
                                var value = parts[e].Tangent[i, j];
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

                    // Com amolecimento a tangente deixa de ser positiva definida: aí vai a eliminação densa.
                    Func<double[], double[]>? solve = Cholesky.TryFactor(tangent, out _) is { } chol ? chol.Solve : null;
                    if (solve is null && n <= 3000)
                    {
                        solve = Linear.DenseLu.Factor(tangent.ToDense())?.Solve;
                    }

                    if (solve is null)
                    {
                        throw new InvalidOperationException(
                            $"A estrutura ficou sem rigidez no fator de carga {lambda:G4}: a plastificação chegou à carga de colapso.");
                    }

                    var delta = solve(residual);
                    if (controlRow is not null)
                    {
                        var byLoad = solve(load);
                        var increment = (controlTarget - Controlled(q) - Controlled(delta)) / Controlled(byLoad);
                        lambda += increment;
                        for (var i = 0; i < n; i++)
                        {
                            delta[i] += increment * byLoad[i];
                        }
                    }

                    for (var i = 0; i < n; i++)
                    {
                        q[i] += delta[i];
                    }
                }

                if (!converged)
                {
                    throw new InvalidOperationException(
                        $"A análise elastoplástica de sólidos não convergiu no fator de carga {lambda:G4}. Aumente o número de passos.");
                }

                foreach (var element in elements)
                {
                    for (var g = 0; g < element.Committed.Length; g++)
                    {
                        element.Trial[g].CopyTo(element.Committed[g], 0);
                    }
                }

                // Deslocamentos e reações: parte linear mais as forças internas dos sólidos plásticos nos apoios.
                var deformed = LinearStaticAnalysis.RunOnce(model, homogeneous, Options((double[])q.Clone()), out _);
                var solidForce = new Dictionary<int, double[]>();
                for (var e = 0; e < elements.Count; e++)
                {
                    var nodes = elements[e].Solid.Nodes;
                    for (var i = 0; i < nodes.Count; i++)
                    {
                        if (!solidForce.TryGetValue(nodes[i].Id, out var sum))
                        {
                            solidForce[nodes[i].Id] = sum = new double[3];
                        }

                        for (var c = 0; c < 3; c++)
                        {
                            sum[c] += parts[e].Force[3 * i + c];
                        }
                    }
                }

                var reactions = model.Supports.ToDictionary(s => s.Node.Id, s =>
                {
                    var a = deformed.Reaction(s.Node.Id);
                    var b = fixedState.Reaction(s.Node.Id);
                    var extra = solidForce.GetValueOrDefault(s.Node.Id) ?? new double[3];
                    return new SupportReaction(
                        s.Node.Id,
                        a.Fx + lambda * b.Fx + (s.Fixes[0] ? extra[0] : 0),
                        a.Fy + lambda * b.Fy + (s.Fixes[1] ? extra[1] : 0),
                        a.Fz + lambda * b.Fz + (s.Fixes[2] ? extra[2] : 0),
                        a.Mx + lambda * b.Mx, a.My + lambda * b.My, a.Mz + lambda * b.Mz);
                });
                lambdaState = lambda;
                results.Add(new SolidPlasticStep(
                    lambda,
                    model.Nodes.ToDictionary(node => node.Id, node => deformed.Displacement(node.Id)),
                    reactions,
                    Enumerable.Range(0, elements.Count).ToDictionary(e => elements[e].Solid.Id, e => parts[e].Mean),
                    Enumerable.Range(0, elements.Count).ToDictionary(e => elements[e].Solid.Id, e => parts[e].Plastic),
                    iterations));
            }

            origin = destination;
        }

        return results;
    }
}
