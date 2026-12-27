using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Perfis de catálogo calculados com a deformação por cortante (viga de Timoshenko, decisão do João em 26/12).</summary>
public sealed class ShearDeformationTests
{
    [Theory]
    [InlineData(3.0)]  // L/h ≈ 10: a cortante leva uns 10% da flecha
    [InlineData(6.0)]  // L/h ≈ 20: uns 3%
    public void Short_catalog_beam_deflects_with_bending_plus_web_shear(double span)
    {
        // Viga biapoiada com carga distribuída: flecha no meio = 5·q·L⁴/(384·E·I) + q·L²/(8·G·As) (Gere, Mecânica dos
        // Materiais, cap. 9; Timoshenko e Gere, Resistência dos Materiais). As do I como a alma entre os centros das mesas,
        // (d − tf)·tw, a aproximação de livro; o catálogo integra o fluxo de cisalhamento (ShearAreas), uns 5% acima disso.
        var profile = ProfileCatalogs.Gerdau.TryFind("W 310 x 32,7", out var p) ? p : throw new InvalidOperationException();
        var steel = SteelGrades.A572Grade50;
        const double q = 20;
        var model = new StructuralModel();
        var (a, m, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, span / 2, 0, 0), model.AddNode(3, span, 0, 0));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var load = new LoadCase("Q");
        foreach (var (id, i, j) in new[] { (1, a, m), (2, m, b) })
            load.Add(new MemberDistributedLoad(model.AddMember(new Member(id, i, j, profile.ToCoreSection(), steel.ToCoreMaterial())), LoadDirection.GlobalZ, -q, -q));
        model.AddLoadCase(load);
        model.AddCombination("ELU", (load, 1.0));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var w = -set.States.First(s => s.Name == "Q").State!.Displacement(2).Uz;
        var bending = 5 * q * Math.Pow(span, 4) / (384 * steel.ElasticModulus * profile.Properties.Ix);
        var web = (profile.Dimensions["d"] - profile.Dimensions["tf"]) * profile.Dimensions["tw"] * 1e-6;
        var shear = q * span * span / (8 * steel.ShearModulus * web);
        Assert.Equal(bending + shear, w, 0.02 * (bending + shear));
        Assert.True(w > bending * 1.02);
    }
}
