using Reacao.Core.Loading;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Pós-tração da laje (formato 35, ADR 0259): cargas equivalentes dos cabos no modelo de análise.</summary>
public class SlabTendonTests
{
    private const double L = 8, B = 2, P = 500, Sag = 0.05;
    private static readonly Material Concrete = new("concreto", 30e6, 0, 15e6); // ν = 0: faixa de laje = viga

    private static StructuralModel Slab(SlabTendon tendon)
    {
        var model = new StructuralModel();
        var outline = new[] { new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, B, 0), new Vector3(0, B, 0) };
        model.SetPlate(new Plate(1, outline, 0.20, Concrete, 0.5) { Tendons = new[] { tendon } });
        model.AddLoadCase(new LoadCase("protensão"));
        return model;
    }

    /// <summary>Cabo parabólico de flecha f abaixo do plano médio, de ponta a ponta no meio da faixa.</summary>
    private static SlabTendon Parabolic(string loadCase = "protensão") => new(
        "C1",
        Enumerable.Range(0, 17).Select(i => new Vector3(i * 0.5, B / 2, 0)).ToList(),
        Enumerable.Range(0, 17).Select(i => -4 * Sag * (i * 0.5) * (L - i * 0.5) / (L * L)).ToList(),
        P,
        loadCase);

    /// <summary>
    /// Laje em uma direção, biapoiada nos lados x = 0 e x = L, com cabo parabólico e ancoragens no centro da seção: é
    /// isostática, então no meio do vão a seção inteira tem N = −P e M = P·f, tracionando o topo (balanceamento de
    /// cargas; Lin e Burns, Design of Prestressed Concrete Structures, 3ª ed., seção 4-3). Sem carga externa, as
    /// reações somam zero.
    /// </summary>
    [Fact]
    public void Cabo_parabolico_da_laje_da_momento_P_vezes_f_no_meio_do_vao()
    {
        var built = AnalysisModel.Build(Slab(Parabolic()));
        var analysis = built.Model;
        foreach (var n in analysis.Nodes.Where(n => n.X < 1e-9 || n.X > L - 1e-9))
        {
            var corner = n.Y < 1e-9;
            analysis.AddSupport(new Support(n, new[] { corner && n.X < 1e-9, corner, true, false, false, false }));
        }

        var lc = analysis.LoadCases.Single();
        Assert.Equal(17, lc.NodalLoads.Count);
        var r = LinearStaticAnalysis.Run(analysis, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(0, analysis.Supports.Sum(s => r.Reaction(s.Node.Id).Fz), absolute: 1e-6 * P);

        // Resultantes na seção do meio pela regra do trapézio nos nós (por metro → seção inteira).
        var section = analysis.Nodes.Where(n => Math.Abs(n.X - L / 2) < 1e-9).OrderBy(n => n.Y).ToList();
        double Integral(Func<Node, double> perMetre) =>
            section.Zip(section.Skip(1), (a, b) => (perMetre(a) + perMetre(b)) / 2 * (b.Y - a.Y)).Sum();
        Near(-P, Integral(n => r.ShellAtNode(n.Id).Nx), relative: 0.02);
        Near(-P * Sag, Integral(n => r.ShellAtNode(n.Id).Mx), relative: 0.03);
    }

    [Fact]
    public void Caso_que_nao_existe_e_cravacao_sem_area_viram_notas()
    {
        var built = AnalysisModel.Build(Slab(Parabolic("outro")));
        Assert.Contains(built.Notes, n => n.Contains("\"outro\" não existe"));
        Assert.Empty(built.Model.LoadCases.Single().NodalLoads);

        built = AnalysisModel.Build(Slab(Parabolic() with { AnchorSlip = 0.006 }));
        Assert.Contains(built.Notes, n => n.Contains("cravação"));
        Assert.Equal(17, built.Model.LoadCases.Single().NodalLoads.Count);
    }

    /// <summary>
    /// Cravação δ em cabo reto com perda por ondulação k: perto da ancoragem a força perde p ≈ P0·k por metro, e a
    /// cravação recua até w = √(Ep·Ap·δ / p), onde a força volta à curva de atrito; na ancoragem fica P0 − 2·p·w
    /// (Collins e Mitchell, Prestressed Concrete Structures, 1991, seção 3.4; NBR 6118:2023, item 9.6.3.3.2.3).
    /// </summary>
    [Fact]
    public void Cravacao_recua_a_forca_ate_w()
    {
        const double p0 = 1000, k = 0.005, rigidity = 195e6 * 1.4e-4, slip = 0.006;
        var nodes = Enumerable.Range(0, 301).Select(i => new Node(i + 1, i * 0.1, 0, 0)).ToList();
        var straight = new ShellTendon(nodes, new Vector3(0, 0, 1), new double[301], p0) { Wobble = k };
        var w = Math.Sqrt(rigidity * slip / (p0 * k));
        var forces = ShellTendonLoads.AddTo(new LoadCase("a"), straight with { AnchorSlip = slip, AxialRigidity = rigidity });
        Near(p0 - 2 * p0 * k * w, forces[0], relative: 2e-3);
        var beyond = (int)(w / 0.1) + 2;
        Near(p0 * Math.Exp(-k * (beyond + 0.5) * 0.1), forces[beyond], relative: 1e-12);

        // Macaco nas duas pontas: forças simétricas.
        var both = ShellTendonLoads.AddTo(new LoadCase("b"), straight with { AnchorSlip = slip, AxialRigidity = rigidity, BothEnds = true });
        for (var i = 0; i < both.Count; i++)
        {
            Near(both[i], both[both.Count - 1 - i], relative: 1e-12);
        }

        Near(forces[0], both[0], relative: 1e-12);
    }
}
