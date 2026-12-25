using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Esforços para o dimensionamento com a imperfeição h/333: a barra calculada fica um pouco mais longa (6,000027 m num
/// pilar de 6 m), e as seções precisam continuar no comprimento do documento.
/// </summary>
public class ImperfectDesignForcesTests
{
    /// <summary>
    /// Pilar de 6 m engastado no topo, com 10 kN horizontais no pé: M cresce de 0 a F·L = 60 kN·m, e o diagrama linear dá
    /// C_b = 12,5/(2,5 + 3·0,25 + 4·0,5 + 3·0,75) = 1,667 (ABNT NBR 8800, 5.4.2.3). Com o desaprumo a seção do topo caía
    /// fora do trecho destravado e a interação usava C_b = 1: aproveitamento 67% maior.
    /// </summary>
    [Fact]
    public void Checks_with_the_sway_imperfection_match_the_plumb_column()
    {
        var plumb = Check(null);
        var swayed = Check(new SwayImperfection(1, 0));
        Assert.NotEqual(CheckStatus.NotChecked, plumb.Status);
        Assert.Contains(plumb.Checks, c => c.Id == "nbr8800.flexao.x" && c.X == 6);
        Assert.Contains(plumb.Checks, c => c.Id == "nbr8800.interacao");
        Assert.Equal(plumb.Checks.Select(c => c.Id), swayed.Checks.Select(c => c.Id));
        foreach (var (a, b) in plumb.Checks.Zip(swayed.Checks))
        {
            Assert.Equal(a.X, b.X, 9);
            Assert.Equal(a.Utilization, b.Utilization, 0.005);
        }
    }

    private static MemberCheckResult Check(SwayImperfection? sway)
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 360 x 32,9", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        var foot = m.AddNode(1, 0, 0, 0);
        var top = m.AddNode(2, 0, 0, 6);
        m.AddMember(new Member(1, foot, top, profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()));
        m.AddSupport(Support.Fixed(top));
        var q = new LoadCase("Q").Add(new NodalLoad(foot, Fx: 10, Fz: 5));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        m.Analysis = m.Analysis with { Imperfection = sway };
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        return Assert.Single(new SteelMemberDesigner().Check(m, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Barra dividida no cálculo e encurtada pelo desaprumo: a ponta do trecho não pode sair da barra.</summary>
    [Fact]
    public void Split_rafters_shortened_by_the_sway_can_be_read_to_the_end()
    {
        var model = new StructuralModel();
        var n = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 6), model.AddNode(3, 10, 0, 7.8), model.AddNode(4, 20, 0, 6), model.AddNode(5, 20, 0, 0) };
        for (var i = 0; i < 4; i++)
            model.AddMember(new Member(i + 1, n[i], n[i + 1], SampleModels.W, SampleModels.Steel));
        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(Support.Fixed(n[4]));
        var g = new LoadCase("G", includeSelfWeight: true);
        model.AddLoadCase(g);
        model.AddCombination("ELU", (g, 1.0));
        model.Analysis = model.Analysis with { Imperfection = new SwayImperfection(1, 0), MemberDivisions = 4 };
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var forces = new ResultDesignForces(set);
        foreach (var m in model.Members)
            Assert.Equal(m.Length, forces.Stations(m.Id, "ELU")[^1].X, 9);
        Assert.Equal(set.Sway, set.Append(new ResultSet(1, set.Model, [], [])).Sway); // a modal não apaga o desaprumo
    }
}
