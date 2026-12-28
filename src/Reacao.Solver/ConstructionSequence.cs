using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Efeito construtivo em prédios: a carga permanente de cada pavimento entra na estrutura construída só até ele, em
/// vez de agir de uma vez sobre o prédio pronto. Assim os pilares de cima não encurtam com o peso dos andares de
/// baixo, que foram concretados (e nivelados) antes deles, e as vigas dos últimos pavimentos não recebem os momentos
/// espúrios do encurtamento diferencial dos pilares (Fintel, Ghosh e Iyengar, Column Shortening in Tall Structures:
/// Prediction and Compensation, PCA, 1987).
/// </summary>
/// <remarks>
/// Etapa k = elementos cujo nó mais alto está no nível k (barras e cascas), com as cargas desses elementos e dos nós
/// do nível; o peso próprio vira carga explícita de cada elemento novo. A soma das etapas é feita pela
/// <see cref="StagedConstructionAnalysis"/> (superposição por etapas, Martha, Métodos Básicos da Análise de
/// Estruturas, cap. 4).
/// </remarks>
public static class ConstructionSequence
{
    /// <summary>
    /// Etapas por pavimento de <paramref name="loadCase"/>: <paramref name="levels"/> são as cotas dos pavimentos em
    /// ordem crescente; o que fica acima da última entra com ela. Modelos com sólidos ou restrições entre nós
    /// (diafragma, corpo rígido) não são divididos: <see cref="NotSupportedException"/>.
    /// </summary>
    public static IReadOnlyList<ConstructionStage> Stages(StructuralModel model, LoadCase loadCase, IReadOnlyList<double> levels, double tolerance = 1e-3)
    {
        if (levels.Count == 0)
        {
            throw new ArgumentException("O efeito construtivo precisa de pelo menos um pavimento.", nameof(levels));
        }

        if (model.Solids.Count > 0 || model.HasConstraints)
        {
            throw new NotSupportedException("O efeito construtivo vale para barras e cascas, sem sólidos nem restrições entre nós.");
        }

        if (loadCase.PlatePressures.Count + loadCase.PlateLineLoads.Count + loadCase.PanelLoads.Count + loadCase.StairLoads.Count > 0)
        {
            throw new NotSupportedException("O efeito construtivo pede as cargas de placa e de painel já distribuídas (modelo de cálculo).");
        }

        var sorted = levels.OrderBy(z => z).ToArray();
        int Level(double z)
        {
            for (var i = 0; i < sorted.Length; i++)
            {
                if (z <= sorted[i] + tolerance)
                {
                    return i;
                }
            }

            return sorted.Length - 1;
        }

        int MemberLevel(Member m) => Level(Math.Max(m.Start.Z, m.End.Z));
        int ShellLevel(ShellElement sh) => Level(sh.Nodes.Max(n => n.Z));
        var count = sorted.Length;
        var members = new List<Member>[count];
        var shells = new List<ShellElement>[count];
        var loads = new LoadCase[count];
        for (var i = 0; i < count; i++)
        {
            members[i] = new List<Member>();
            shells[i] = new List<ShellElement>();
            loads[i] = new LoadCase($"{loadCase.Name} ({i + 1}/{count})");
        }

        var factor = loadCase.SelfWeightFactor;
        foreach (var m in model.Members)
        {
            var k = MemberLevel(m);
            members[k].Add(m);
            if (loadCase.IncludeSelfWeight && m.Material.UnitWeight > 0)
            {
                // Peso próprio como carga da barra (o mesmo γ·A por trecho que o motor gera), só na etapa em que ela entra.
                var profile = m.SectionProfile();
                for (var i = 0; i + 1 < profile.Count; i++)
                {
                    loads[k].Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ,
                        -factor * m.Material.UnitWeight * profile[i].Section.Area, -factor * m.Material.UnitWeight * profile[i + 1].Section.Area,
                        profile[i].Position, profile[i + 1].Position));
                }
            }
        }

        foreach (var sh in model.Shells)
        {
            var k = ShellLevel(sh);
            shells[k].Add(sh);
            if (loadCase.IncludeSelfWeight && sh.Material.UnitWeight > 0)
            {
                loads[k].Add(new ShellPressure(sh, -factor * sh.Material.UnitWeight * sh.Thickness, ShellLoadDirection.GlobalZ));
            }
        }

        foreach (var l in loadCase.NodalLoads) loads[Level(l.Node.Z)].Add(l);
        foreach (var l in loadCase.UniformLoads) loads[MemberLevel(l.Member)].Add(l);
        foreach (var l in loadCase.DistributedLoads) loads[MemberLevel(l.Member)].Add(l);
        foreach (var l in loadCase.PointLoads) loads[MemberLevel(l.Member)].Add(l);
        foreach (var l in loadCase.PointMoments) loads[MemberLevel(l.Member)].Add(l);
        foreach (var l in loadCase.DistributedMoments) loads[MemberLevel(l.Member)].Add(l);
        foreach (var l in loadCase.TemperatureLoads) loads[MemberLevel(l.Member)].Add(l);
        foreach (var l in loadCase.Elongations) loads[MemberLevel(l.Member)].Add(l);
        foreach (var l in loadCase.SupportDisplacements) loads[0].Add(l);
        foreach (var l in loadCase.ShellPressures) loads[ShellLevel(l.Shell)].Add(l);
        foreach (var l in loadCase.ShellPointLoads) loads[ShellLevel(l.Shell)].Add(l);
        foreach (var l in loadCase.ShellEdgeLoads) loads[ShellLevel(l.Shell)].Add(l);
        foreach (var l in loadCase.ShellTemperatures) loads[ShellLevel(l.Shell)].Add(l);

        return Enumerable.Range(0, count)
            .Select(i => new ConstructionStage(loads[i].Name) { Add = members[i], AddShells = shells[i], Loads = loads[i] })
            .ToList();
    }

    /// <summary>Resultado de <paramref name="loadCase"/> com o efeito construtivo: o estado ao fim da última etapa.</summary>
    public static CombinedResult Run(StructuralModel model, LoadCase loadCase, IReadOnlyList<double> levels, double tolerance = 1e-3)
    {
        var states = StagedConstructionAnalysis.Run(model, Stages(model, loadCase, levels, tolerance));
        var notes = states.SelectMany(st => st.Diagnostics).DistinctBy(d => d.Message).ToList();
        return states[^1].With(loadCase.Name, notes);
    }
}
