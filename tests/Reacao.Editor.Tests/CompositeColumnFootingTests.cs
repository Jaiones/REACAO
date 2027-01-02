using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Sapata sob pilar em L: o tirante sai do equilíbrio com a carga no contorno do pilar, e não no retângulo em volta dele.</summary>
public sealed class CompositeColumnFootingTests
{
    private static StructuralModel Model(string section, double side, double h, double n = 2000)
    {
        Assert.True(ConcreteSections.TryParse(section, out var profile));
        var model = new StructuralModel();
        var (foot, top) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3));
        var column = model.AddMember(new Member(1, foot, top, profile!.ToCoreSection(BendingAxis.X), Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
            { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddSupport(Support.Fixed(foot));
        var dead = model.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        dead.Add(new NodalLoad(top, Fz: -n));
        model.AddCombination(new LoadCombination("ELU", [(dead, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        model.AddCombination(new LoadCombination("ELS", [(dead, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var (ap, bp) = PropertyEdits.ColumnSides(column)!.Value;
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new(1, ap, bp)], side, side, h, 0.05, 30_000) { SoilPressure = 300, FillHeight = 0 }];
        return model;
    }

    [Fact]
    public void Equal_rectangle_gives_the_moment_of_the_column_outline()
    {
        // L de 100 × 100 com lâminas de 20: A = 0,36 m², centroide a 1,0·0,2·0,5 + 0,8·0,2·0,1 = 0,116/0,36 = 0,3222 m da face de fora; alcance 0,6778 m.
        // Com a = 1,3556 m, M(x)/N = (a/2 − x)²/(2a) − S(x)/A é máximo onde V = 0: 0,16 + 1,0·(−0,1222 − x) = 0,36·(1/2 − x/a), x = −0,1936 m.
        // S = 0,16·0,4714 + 0,0714²/2 = 0,0780 m³ e M/N = 0,2801 − 0,2166 = 0,0635 m: ap = 1,3556 − 8·0,0635 = 0,848 m.
        var equal = ConcreteMemberDesigner.EqualColumn(Model("L 20x100 mesa 100x20", 3, 0.9).Members.Single(), 0)!.Value;
        Assert.Equal(0.848, equal.Ap, 2);
        Assert.Equal(0.848, equal.Bp, 2);
        Assert.Equal(0.6778, equal.ReachA, 3);
    }

    [Fact]
    public void The_tie_grows_with_the_equal_rectangle()
    {
        var model = Model("L 20x100 mesa 100x20", 2.8, 0.8, 7000);
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken, null, false);
        double Tie(StructuralModel m) => FoundationChecks.Run(m, set).Single().Result.Checks.SelectMany(c => c.Trail.Symbols).First(s => s.Name == "As,a").Value;
        var result = FoundationChecks.Run(model, set).Single().Result;
        Assert.Contains(result.Notes, n => n.Id == "PILAR_COMPOSTO");
        var tie = Tie(model);
        // T = N·(a − ap)/(8·d): 2,8 − 0,848 contra 2,8 − 1,01 com as medidas da caixa digitadas à mão (fora da seção por 1 cm).
        model.Foundations = [model.Foundations[0] with { Columns = [new(1, 1.01, 1.01)] }];
        Assert.Equal((2.8 - 0.848) / (2.8 - 1.01), tie / Tie(model), 2);
    }

    [Fact]
    public void A_footing_that_does_not_cover_the_outline_is_refused_and_grows()
    {
        // A caixa de 1,00 m cabe em 1,20 m, mas o L chega a 0,68 m do nó: pede 1,36 m.
        var model = Model("L 20x100 mesa 100x20", 1.2, 0.6);
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken, null, false);
        Assert.Contains(FoundationChecks.Run(model, set).Single().Result.Notes, n => n.Id == "SAPATA_DESLOCADA");
        var proposed = FoundationChecks.Resize(model, set, sloped: false).Single();
        Assert.True(proposed.Ok);
        Assert.True(proposed.After.A > 1.36);
        Assert.Equal(1.0, proposed.After.Columns[0].Ap, 6);
        model.Foundations = [proposed.After];
        Assert.NotEqual(CheckStatus.Fails, FoundationChecks.Run(model, set).Single().Result.Status);
    }
}
