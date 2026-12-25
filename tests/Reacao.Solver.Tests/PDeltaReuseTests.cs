using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// P-Delta das combinações sem fatorar de novo: a 1ª ordem pega a fatoração dos casos no cache e as iterações a
/// refinam (refinamento iterativo, Golub e Van Loan, Matrix Computations, 4ª ed., seção 3.5.3). O resultado é o
/// mesmo da fatoração direta.
/// </summary>
public class PDeltaReuseTests
{
    private static (StructuralModel Model, LoadCase Gravity, LoadCase Wind) Frame()
    {
        var model = new StructuralModel();
        var id = 0;
        Node N(double x, double y, double z) => model.AddNode(++id, x, y, z);
        var bases = new[] { N(0, 0, 0), N(6, 0, 0), N(0, 6, 0), N(6, 6, 0) };
        var tops = bases.Select(b => N(b.X, b.Y, 4)).ToArray();
        var m = 0;
        foreach (var (b, t) in bases.Zip(tops))
        {
            model.AddSupport(Support.Fixed(b));
            model.AddMember(Frame3(++m, b, t));
        }

        model.AddMember(Frame3(++m, tops[0], tops[1]));
        model.AddMember(Frame3(++m, tops[2], tops[3]));
        model.AddMember(Frame3(++m, tops[0], tops[2]));
        model.AddMember(Frame3(++m, tops[1], tops[3]));
        var g = model.AddLoadCase(new LoadCase("G"));
        var w = model.AddLoadCase(new LoadCase("V"));
        foreach (var t in tops)
        {
            g.Add(new NodalLoad(t, Fz: -400));
            w.Add(new NodalLoad(t, Fx: 5, Fy: 2));
        }

        return (model, g, w);
    }

    [Fact]
    public void Combinacao_em_P_Delta_reaproveita_a_fatoracao_dos_casos()
    {
        var (model, g, w) = Frame();
        var combination = LoadCase.FromCombination(new LoadCombination("ELU", [(g, 1.4), (w, 1.4)]));
        var direct = PDeltaAnalysis.Run(model, combination);

        var factors = new LinearStaticAnalysis.FactorCache();
        LinearStaticAnalysis.Run(model, g, factors);
        Assert.Equal(1, factors.Factored);
        var reused = PDeltaAnalysis.Run(model, combination, CancellationToken.None, factors: factors);
        Assert.Equal(1, factors.Factored); // nenhuma fatoração nova: a dos casos resolve a 1ª ordem e as iterações

        foreach (var node in model.Nodes)
        {
            var (a, b) = (direct.Displacement(node.Id), reused.Displacement(node.Id));
            Near(a.Ux, b.Ux, relative: 1e-9, absolute: 1e-15);
            Near(a.Uy, b.Uy, relative: 1e-9, absolute: 1e-15);
            Near(a.Uz, b.Uz, relative: 1e-9, absolute: 1e-15);
        }

        // E o efeito de 2ª ordem existe: o deslocamento lateral passa o da 1ª ordem.
        var first = LinearStaticAnalysis.Run(model, combination);
        Assert.True(reused.Displacement(5).Ux > first.Displacement(5).Ux * 1.001);
    }

    [Fact]
    public void Primeira_ordem_pela_soma_dos_casos_da_o_mesmo_resultado()
    {
        // A 1ª ordem de um pórtico linear é a soma dos casos: o P-Delta parte dela sem montar e resolver de novo.
        var (model, g, w) = Frame();
        var combination = LoadCase.FromCombination(new LoadCombination("ELU", [(g, 1.4), (w, 1.4)]));
        var direct = PDeltaAnalysis.Run(model, combination);

        var factors = new LinearStaticAnalysis.FactorCache();
        var rg = LinearStaticAnalysis.Run(model, g, factors);
        var rw = LinearStaticAnalysis.Run(model, w, factors);
        var summed = PDeltaAnalysis.Run(model, combination, CancellationToken.None, null, 1e-9, 50, factors, [(rg, 1.4), (rw, 1.4)]);
        // Caso de outro modelo não serve: resolve a 1ª ordem como sempre.
        var other = Frame();
        var foreign = LinearStaticAnalysis.Run(other.Model, other.Gravity, new LinearStaticAnalysis.FactorCache());
        var fallback = PDeltaAnalysis.Run(model, combination, CancellationToken.None, null, 1e-9, 50, factors, [(foreign, 1.4), (rw, 1.4)]);
        Assert.Equal(1, factors.Factored);

        foreach (var node in model.Nodes)
        {
            foreach (var r in new[] { summed, fallback })
            {
                var (a, b) = (direct.Displacement(node.Id), r.Displacement(node.Id));
                Near(a.Ux, b.Ux, relative: 1e-9, absolute: 1e-15);
                Near(a.Uy, b.Uy, relative: 1e-9, absolute: 1e-15);
                Near(a.Uz, b.Uz, relative: 1e-9, absolute: 1e-15);
            }
        }
    }

    [Fact]
    public void Primeira_ordem_pela_soma_dos_casos_vale_com_laje()
    {
        // Laje de 2 × 2 cascas sobre quatro pilares: a membrana das cascas também é a soma dos casos.
        var model = new StructuralModel();
        var concrete = new Material("concreto", 30e6, 25, 12.5e6);
        var top = new Node[3, 3];
        var id = 0;
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                top[i, j] = model.AddNode(++id, 3.0 * i, 3.0 * j, 3.5);
        var m = 0;
        foreach (var (i, j) in new[] { (0, 0), (2, 0), (0, 2), (2, 2) })
        {
            var b = model.AddNode(++id, 3.0 * i, 3.0 * j, 0);
            model.AddSupport(Support.Fixed(b));
            model.AddMember(Frame3(++m, b, top[i, j]));
        }

        var s = 0;
        for (var i = 0; i < 2; i++)
            for (var j = 0; j < 2; j++)
                model.AddShell(new ShellElement(++s, top[i, j], top[i + 1, j], top[i + 1, j + 1], top[i, j + 1], 0.15, concrete));
        var g = model.AddLoadCase(new LoadCase("G"));
        var w = model.AddLoadCase(new LoadCase("V"));
        foreach (var n in top)
        {
            g.Add(new NodalLoad(n, Fz: -150));
            w.Add(new NodalLoad(n, Fx: 4, Fy: 1));
        }

        var combination = LoadCase.FromCombination(new LoadCombination("ELU", [(g, 1.4), (w, 1.4)]));
        var direct = PDeltaAnalysis.Run(model, combination);
        var factors = new LinearStaticAnalysis.FactorCache();
        var rg = LinearStaticAnalysis.Run(model, g, factors);
        var rw = LinearStaticAnalysis.Run(model, w, factors);
        var summed = PDeltaAnalysis.Run(model, combination, CancellationToken.None, null, 1e-9, 50, factors, [(rg, 1.4), (rw, 1.4)]);
        Assert.Equal(1, factors.Factored);
        foreach (var node in model.Nodes)
        {
            var (a, b) = (direct.Displacement(node.Id), summed.Displacement(node.Id));
            Near(a.Ux, b.Ux, relative: 1e-9, absolute: 1e-15);
            Near(a.Uy, b.Uy, relative: 1e-9, absolute: 1e-15);
            Near(a.Uz, b.Uz, relative: 1e-9, absolute: 1e-15);
        }

        Assert.True(summed.Displacement(top[1, 1].Id).Ux > LinearStaticAnalysis.Run(model, combination).Displacement(top[1, 1].Id).Ux * 1.001);
    }

    /// <summary>
    /// Pilar perfeito em balanço com 1,5 vez a carga crítica de Euler π²·EI/(4·L²) (Timoshenko e Gere, Theory of
    /// Elastic Stability, 2ª ed., seção 2.1) e só carga axial: o refinamento não excita o modo de flambagem e
    /// convergiria; a confirmação com a fatoração direta acusa a perda de rigidez, como antes.
    /// </summary>
    [Fact]
    public void Pilar_perfeito_acima_da_critica_continua_acusado()
    {
        const double length = 4;
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, 5).Select(i => model.AddNode(i + 1, 0, 0, length * i / 4)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(Frame3(i + 1, nodes[i], nodes[i + 1]));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var critical = Math.PI * Math.PI * E * Math.Min(Iy, Iz) / (4 * length * length);
        var axial = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -1.5 * critical)));
        var factors = new LinearStaticAnalysis.FactorCache();
        LinearStaticAnalysis.Run(model, axial, factors);

        var error = Assert.Throws<InvalidOperationException>(() => PDeltaAnalysis.Run(model, axial, CancellationToken.None, factors: factors));
        Assert.Equal("PDELTA_PERDA_DE_RIGIDEZ", Reacao.Core.Diagnostics.DiagnosticExceptions.GetDiagnostic(error).Code);
    }

    private static (StructuralModel Model, LoadCase Load, double Critical) Cantilever(double ratio, double lateral)
    {
        const double length = 4;
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, 5).Select(i => model.AddNode(i + 1, 0, 0, length * i / 4)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(Frame3(i + 1, nodes[i], nodes[i + 1]));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var critical = Math.PI * Math.PI * E * Math.Min(Iy, Iz) / (4 * length * length);
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -ratio * critical, Fx: lateral, Fy: lateral)));
        return (model, load, critical);
    }

    /// <summary>
    /// Pilar em balanço com força lateral e 1,5 vez a carga crítica (Timoshenko e Gere, 2ª ed., seção 2.1): com a
    /// fatoração dos casos reaproveitada, o refinamento diverge e a fatoração direta acusa a perda de rigidez; não há
    /// equilíbrio falso.
    /// </summary>
    [Fact]
    public void Pilar_com_forca_lateral_acima_da_critica_continua_acusado()
    {
        var (model, load, _) = Cantilever(1.5, 1);
        var factors = new LinearStaticAnalysis.FactorCache();
        LinearStaticAnalysis.Run(model, load, factors);

        var error = Assert.Throws<InvalidOperationException>(() => PDeltaAnalysis.Run(model, load, CancellationToken.None, factors: factors));
        Assert.Equal("PDELTA_PERDA_DE_RIGIDEZ", Reacao.Core.Diagnostics.DiagnosticExceptions.GetDiagnostic(error).Code);
    }

    /// <summary>
    /// A 0,9 da carga crítica, o refinamento converge devagar (razão perto de 0,9) e cai na fatoração direta: o
    /// resultado com a fatoração reaproveitada é o mesmo sem ela, e a flecha lateral é a de 1ª ordem amplificada por
    /// cerca de 1/(1 − P/Pcr) = 10 (Timoshenko e Gere, 2ª ed., seção 1.11; o fator exato do balanço é um pouco menor).
    /// </summary>
    [Fact]
    public void Perto_da_critica_o_resultado_nao_muda_com_a_fatoracao_reaproveitada()
    {
        var (model, load, _) = Cantilever(0.9, 1);
        var direct = PDeltaAnalysis.Run(model, load);
        var factors = new LinearStaticAnalysis.FactorCache();
        LinearStaticAnalysis.Run(model, load, factors);
        var reused = PDeltaAnalysis.Run(model, load, CancellationToken.None, factors: factors);

        foreach (var node in model.Nodes)
        {
            var (a, b) = (direct.Displacement(node.Id), reused.Displacement(node.Id));
            Near(a.Ux, b.Ux, relative: 1e-9, absolute: 1e-15);
            Near(a.Uy, b.Uy, relative: 1e-9, absolute: 1e-15);
            Near(a.Uz, b.Uz, relative: 1e-9, absolute: 1e-15);
        }

        // A carga crítica é a do eixo de menor inércia: amplifica a flecha nessa direção.
        var (top, first) = (reused.Displacement(5), LinearStaticAnalysis.Run(model, load).Displacement(5));
        var amplification = Math.Max(top.Ux / first.Ux, top.Uy / first.Uy);
        Assert.InRange(amplification, 8.5, 10.5);
    }
}
