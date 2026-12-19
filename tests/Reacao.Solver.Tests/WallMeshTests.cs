using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Parede como objeto (formato 17, ADR 0241) no modelo de análise: malha de quadriláteros no plano vertical, com
/// abertura, ligada aos pilares e à viga do quadro e apoiada na base entre os apoios lançados.
/// </summary>
public class WallMeshTests
{
    private const double Length = 6, Height = 3, T = 0.15, Gamma = 25;
    private static readonly Material Concrete = new("concreto", 30e6, Gamma, 12.5e6);

    private static StructuralModel Frame(bool wall = true, bool springAt4 = false)
    {
        var model = new StructuralModel();
        var n = new[]
        {
            model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, Height), model.AddNode(3, Length, 0, Height), model.AddNode(4, Length, 0, 0),
        };
        model.AddMember(Frame3(1, n[0], n[1]));
        model.AddMember(Frame3(2, n[1], n[2]));
        model.AddMember(Frame3(3, n[3], n[2]));
        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(springAt4 ? new Support(n[3], [true, true, false, true, true, true], [0, 0, 1e5, 0, 0, 0]) : Support.Fixed(n[3]));
        if (wall)
        {
            Vector3[] outline = [new(0, 0, 0), new(Length, 0, 0), new(Length, 0, Height), new(0, 0, Height)];
            Vector3[] window = [new(2, 0, 1), new(4, 0, 1), new(4, 0, 2), new(2, 0, 2)];
            model.SetPlate(new Plate(1, outline, T, Concrete, 0.5) { Kind = PlateKind.Wall, Openings = [window] });
        }

        return model;
    }

    /// <summary>
    /// Quadriláteros com a área da parede menos a janela (18 − 2 = 16 m²); pilares e viga divididos nos nós da malha;
    /// os 11 nós da base entre os dois apoios engastados ficam engastados. Peso próprio: a soma das reações verticais
    /// é o peso da parede, γ·t·área (equilíbrio), e o vento no topo volta inteiro pela base.
    /// </summary>
    [Fact]
    public void Parede_com_janela_sai_em_quadrilateros_ligada_ao_quadro_e_apoiada_na_base()
    {
        var model = Frame();
        model.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        model.AddLoadCase(new LoadCase("V")).Add(new NodalLoad(model.GetNode(2), Fx: 20));
        var analysis = AnalysisModel.Build(model);
        var a = analysis.Model;

        Assert.All(a.Shells, s => Assert.Equal(4, s.Nodes.Count));
        Near(Length * Height - 2, a.Shells.Sum(s => s.Area), relative: 1e-9);
        Assert.Equal(6, analysis.MemberPieces[1].Count);
        Assert.Equal(12, analysis.MemberPieces[2].Count);
        Assert.Equal(6, analysis.MemberPieces[3].Count);
        var basis = a.Nodes.Where(x => Math.Abs(x.Z) < 1e-9).ToList();
        Assert.Equal(13, basis.Count);
        Assert.All(basis, x => Assert.Contains(a.Supports, s => ReferenceEquals(s.Node, x) && s.Fixes.All(f => f)));
        Assert.Contains(analysis.Notes, note => note.Contains("Parede 1: 11 nós"));

        var g = LinearStaticAnalysis.Run(a, a.LoadCases[0]);
        Assert.True(g.Equilibrium.IsSatisfied());
        var weight = Gamma * T * (Length * Height - 2) + Frame().Members.Sum(m => m.Material.UnitWeight * m.Section.Area * m.Length);
        Near(weight, basis.Sum(x => g.Reaction(x.Id).Fz), relative: 1e-6);

        var v = LinearStaticAnalysis.Run(a, a.LoadCases[1]);
        Near(-20, basis.Sum(x => v.Reaction(x.Id).Fx), relative: 1e-6);
        // A parede enrijece o quadro: o topo desloca bem menos que no pórtico sozinho.
        var bare = Frame(wall: false);
        bare.AddLoadCase(new LoadCase("V")).Add(new NodalLoad(bare.GetNode(2), Fx: 20));
        Assert.True(v.Displacement(2).Ux < 0.1 * LinearStaticAnalysis.Run(bare, bare.LoadCases[0]).Displacement(2).Ux);
    }

    /// <summary>Apoio com mola numa das pontas: a base não é apoiada (a mola não se reparte pelos nós).</summary>
    [Fact]
    public void Base_sem_dois_apoios_iguais_e_simples_fica_como_esta()
    {
        var a = AnalysisModel.Build(Frame(springAt4: true)).Model;
        Assert.Equal(2, a.Supports.Count);
    }
}
