using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Validation;

namespace Reacao.Solver.Tests;

/// <summary>
/// Estacas em grupo (ADR 0268): interação ψ·ξ de Randolph e Wroth, "An analysis of the vertical deformation of pile
/// groups", Géotechnique 29(4), 1979, com o fator ξ de Mylonakis e Gazetas, Géotechnique 48(1), 1998. Soluções fechadas:
/// w = N·(1 + α)/k no par igual; bloco rígido em 3 estacas em linha com N_ponta/N_centro = (1 − α₁)/(1 + α₂ − 2·α₁) em que
/// α₁ e α₂ são as interações a um e a dois espaçamentos.
/// </summary>
public class PileGroupTests
{
    private const double K = 200_000, D = 0.8, Rm = 17.5, Xi = 0.78;

    private static double Alpha(double s) => Xi * Math.Log(Rm / s) / Math.Log(Rm / 0.4);

    /// <summary>Viga quase rígida sobre n estacas em linha, com a carga P no centro.</summary>
    private static (StructuralModel Model, LoadCase Case) Row(int n, double spacing, double p, bool grouped = true, double inertia = 1e3)
    {
        var m = new StructuralModel();
        var mat = new Material("rígido", 2e8, 0, 8e7);
        var section = new Section("viga", 10, inertia, inertia, inertia);
        for (var i = 0; i < n; i++)
        {
            var node = m.AddNode(i + 1, i * spacing, 0, 0);
            m.AddSupport(new Support(node, [i == 0, true, false, true, false, true], [0, 0, K, 0, 0, 0]));
            if (i > 0) m.AddMember(new Member(i, m.GetNode(i), node, section, mat));
        }

        if (grouped) m.PileGroups = [new PileGroup(1, Enumerable.Range(1, n).ToList(), D, Rm, Xi)];
        var c = m.AddLoadCase(new LoadCase("Q"));
        if (n % 2 == 1) c.Add(new NodalLoad(m.GetNode(n / 2 + 1), 0, 0, -p));
        else foreach (var node in m.Nodes) c.Add(new NodalLoad(node, 0, 0, -p / n));
        return (m, c);
    }

    [Fact]
    public void Par_de_estacas_iguais_afunda_mais()
    {
        var (m, c) = Row(2, 2.6, 800);
        var r = LinearStaticAnalysis.Run(m, c);
        Assert.Equal(-400 * (1 + Alpha(2.6)) / K, r.Displacement(1).Uz, 1e-9);
        Assert.Equal(400, r.Reaction(1).Fz, 1e-6);
        Assert.Equal(400, r.Reaction(2).Fz, 1e-6);
    }

    [Fact]
    public void Bloco_rigido_carrega_mais_as_estacas_de_ponta()
    {
        var (m, c) = Row(3, 2.6, 900);
        var r = LinearStaticAnalysis.Run(m, c);
        var (a1, a2) = (Alpha(2.6), Alpha(5.2));
        var ratio = (1 - a1) / (1 + a2 - 2 * a1);
        var center = 900 / (1 + 2 * ratio);
        Assert.InRange(r.Reaction(2).Fz, center * 0.9999, center * 1.0001);
        Assert.InRange(r.Reaction(1).Fz, ratio * center * 0.9999, ratio * center * 1.0001);
        Assert.Equal(900, r.Reaction(1).Fz + r.Reaction(2).Fz + r.Reaction(3).Fz, 1e-5);

        // Independentes, as três dividem por igual.
        var (alone, q) = Row(3, 2.6, 900, grouped: false);
        Assert.InRange(LinearStaticAnalysis.Run(alone, q).Reaction(1).Fz, 299.9, 300.1);
    }

    [Fact]
    public void Alem_do_raio_de_influencia_as_estacas_sao_independentes()
    {
        var (m, c) = Row(3, 18, 900, inertia: 1);
        var (alone, q) = Row(3, 18, 900, grouped: false, inertia: 1);
        var (a, b) = (LinearStaticAnalysis.Run(m, c), LinearStaticAnalysis.Run(alone, q));
        Assert.Equal(b.Reaction(2).Fz, a.Reaction(2).Fz, 1e-6);
        Assert.Equal(b.Displacement(1).Uz, a.Displacement(1).Uz, 1e-9);
    }

    [Fact]
    public void Recalque_do_terreno_igual_em_todas_nao_gera_reacao()
    {
        var (m, _) = Row(3, 2.6, 0);
        var c = m.AddLoadCase(new LoadCase("terreno"));
        foreach (var n in m.Nodes) c.Add(new SupportDisplacement(n, Uz: -0.01));
        var r = LinearStaticAnalysis.Run(m, c);
        Assert.All(m.Nodes, n => Assert.Equal(-0.01, r.Displacement(n.Id).Uz, 1e-9));
        Assert.All(m.Nodes, n => Assert.Equal(0, r.Reaction(n.Id).Fz, 1e-4));
    }

    [Fact]
    public void Arquivo_guarda_o_grupo_e_o_formato_43_abre_sem_ele()
    {
        var (m, _) = Row(3, 2.6, 900);
        m.PileGroups = [m.PileGroups[0] with { Capacity = 686 }];
        var json = ModelFile.ToJson(m);
        var g = ModelFile.FromJson(json).PileGroups.Single();
        Assert.Equal([1, 2, 3], g.Nodes);
        Assert.Equal((D, Rm, Xi, 686d), (g.Diameter, g.InfluenceRadius, g.Interaction, g.Capacity));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"interaction\": 0.78", "\"interaction\": 1.78")));

        m.PileGroups = [];
        var flat = ModelFile.ToJson(m);
        Assert.DoesNotContain("pileGroups", flat);
        Assert.Empty(ModelFile.FromJson(flat.Replace("\"format\": 44", "\"format\": 43")).PileGroups);
    }

    [Fact]
    public void Grupo_errado_impede_o_calculo()
    {
        string Text(Func<StructuralModel, IReadOnlyList<PileGroup>> change)
        {
            var (m, _) = Row(3, 2.6, 900);
            m.PileGroups = change(m);
            var issue = Assert.Single(ModelValidator.Validate(m), i => i.Code == "GRUPO_DE_ESTACAS_INVALIDO");
            Assert.Equal(IssueSeverity.Error, issue.Severity);
            return issue.Message;
        }

        Assert.Contains("outro grupo", Text(m => [m.PileGroups[0], m.PileGroups[0] with { Id = 2 }]));
        Assert.Contains("repetir", Text(m => [m.PileGroups[0] with { Nodes = [1, 1] }]));
        Assert.Contains("mola vertical", Text(m => [m.PileGroups[0] with { Nodes = [1, 99] }]));
    }

    [Fact]
    public void Molas_sob_laje_sem_grupo_geram_aviso()
    {
        var m = new StructuralModel();
        var mat = new Material("C30", 27e6, 0, 11.25e6);
        m.AddShell(new ShellElement(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 3, 0, 0), m.AddNode(3, 3, 3, 0), m.AddNode(4, 0, 3, 0), 1, mat));
        foreach (var n in m.Nodes) m.AddSupport(new Support(n, [true, true, false, false, false, true], [0, 0, K, 0, 0, 0]));
        Assert.Contains(ModelValidator.Validate(m), i => i.Code == "ESTACAS_SEM_GRUPO" && i.Severity == IssueSeverity.Warning);
        m.PileGroups = [new PileGroup(1, [1, 2, 3, 4], D, Rm, Xi)];
        Assert.Empty(ModelValidator.Validate(m));
    }
}
