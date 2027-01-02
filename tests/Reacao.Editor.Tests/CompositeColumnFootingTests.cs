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
        Assert.Equal([0.3222, 0.6778], new[] { -equal.EndsA.From, equal.EndsA.To }.Order(), new Near());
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

    private sealed class Near : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-3;
        public int GetHashCode(double v) => 0;
    }

    // Segundo pilar, de 40 × 40, a 5 m do L em X.
    private static (StructuralModel Model, ResultSet Set, (double From, double To) Ends) Pair(double n = 1000)
    {
        var model = Model("L 20x100 mesa 100x20", 3, 0.9, n);
        Assert.True(ConcreteSections.TryParse("Ret 40x40", out var square));
        var (foot, top) = (model.AddNode(3, 5, 0, 0), model.AddNode(4, 5, 0, 3));
        model.AddMember(new Member(2, foot, top, square!.ToCoreSection(BendingAxis.X), Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddSupport(Support.Fixed(foot));
        model.LoadCases[0].Add(new NodalLoad(top, Fz: -n));
        return (model, AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken, null, false), ConcreteMemberDesigner.EqualColumn(model.Members.First(), 0)!.Value.EndsA);
    }

    private static double Of(MemberCheckResult r, string check, string symbol) => r.Checks.First(c => c.Id == check).Trail.Symbols.First(s => s.Name == symbol).Value;

    [Fact]
    public void An_edge_footing_uses_the_node_position_and_the_equal_rectangle()
    {
        var (model, set, ends) = Pair();
        // A face do L do lado da divisa fica a −From do nó, e a borda da sapata 3 cm além dela: e = a/2 − borda.
        var rim = -ends.From + 0.03;
        var (a, e) = (1.6, 0.8 - rim);
        var f = new Foundation(1, FoundationKind.EdgeFooting, [new(1, 1, 1)], a, 2.6, 0.8, 0.05, 30_000) { SoilPressure = 500, FillHeight = 0, LeverNode = 3, OffsetX = e };
        MemberCheckResult Check(Foundation g) { model.Foundations = [g]; return FoundationChecks.Run(model, set).Single().Result; }
        var r = Check(f);
        Assert.Contains(r.Notes, n => n.Id == "PILAR_COMPOSTO" && n.Message.Contains("fica a 3 cm"));
        // Viga invertida: R1 = N·ℓ/(ℓ − e), momento máximo em x = N·a/R1 a partir da divisa, M = N·(x − borda) − R1·x²/(2a).
        var (n, r1) = (Of(r, "BIELA_PILAR", "N1d"), Of(r, "BIELA_PILAR", "R1d"));
        Assert.Equal(n * 5 / (5 - e), r1, 3);
        var x = n * a / r1;
        Assert.Equal(n * (x - rim) - r1 * x * x / (2 * a), Of(r, "BIELA_PILAR", "Md,viga"), 2);
        // O tirante transversal com 0,848 m no lugar de 1,01 m (caixa digitada à mão, 1 cm fora da seção).
        var box = Check(f with { Columns = [new(1, 1.01, 1.01)] });
        Assert.Equal((2.6 - 0.848) / (2.6 - 1.01) * r1 / Of(box, "BIELA_PILAR", "R1d"), Of(r, "BIELA_PILAR", "As,b") / Of(box, "BIELA_PILAR", "As,b"), 2);
        // Com a borda 5 cm para dentro da face, o pilar sai da sapata; a proposta a leva até a face.
        var bad = f with { OffsetX = a / 2 + ends.From + 0.05 };
        Assert.Contains(Check(bad).Notes, x => x.Id == "SAPATA_DESLOCADA");
        var after = FoundationChecks.Resize(model, set).Single();
        Assert.True(after.Ok);
        Assert.Equal(-ends.From, after.After.A / 2 - after.After.OffsetX, 3);
    }

    [Fact]
    public void A_combined_footing_uses_the_equal_rectangle_across()
    {
        var (model, set, _) = Pair();
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 1, 1), new(3, 0.4, 0.4)], 7, 2.8, 0.8, 0.05, 30_000) { SoilPressure = 300, FillHeight = 0, OffsetX = 2.5 };
        double Tie(Foundation g) { model.Foundations = [g]; return Of(FoundationChecks.Run(model, set).Single().Result, "VIGA_ASSOCIADA", "As,b"); }
        // Soma dos tirantes dos dois pilares, com a mesma carga: N·(b − b⊥)/(8d).
        Assert.Equal((2.8 - 0.848 + 2.4) / (2.8 - 1.01 + 2.4), Tie(f) / Tie(f with { Columns = [new(1, 1.01, 1.01), f.Columns[1]] }), 2);
        // Com a base parando 10 cm antes da face do L, ele sai da sapata.
        model.Foundations = [f with { B = 1.2 }];
        Assert.Contains(FoundationChecks.Run(model, set).Single().Result.Notes, n => n.Id == "SAPATA_DESLOCADA");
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
