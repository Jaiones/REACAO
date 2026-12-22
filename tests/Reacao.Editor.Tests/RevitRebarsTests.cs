using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Editor.Tests;

// Armadura do pilar calculada no Reação e levada ao pacote do Revit (ADR 0180, 10.1e). É também o pilar de exemplo do
// detalhamento: dois lances de 3 m, 30 × 30 cm, C30, com esforços só de demonstração.
public class RevitRebarsTests
{
    internal static StructuralModel Column()
    {
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, 3).Select(i => model.AddNode(i + 1, 0, 0, 3 * i)).ToList();
        var (section, material) = (new RectangleSection(0.30, 0.30).ToCoreSection(), Concrete.FromFck(30).ToCoreMaterial());
        for (var i = 0; i < 2; i++)
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, material) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddSupport(Support.Fixed(nodes[0]));
        var load = new LoadCase("G", includeSelfWeight: true);
        load.Add(new NodalLoad(nodes[1], Fz: -300));
        load.Add(new NodalLoad(nodes[2], Fx: 5, Fz: -300, My: 20));
        model.AddLoadCase(load);
        model.AddCombination(new LoadCombination("ELU 1", [(load, 1.4)]));
        return model;
    }

    [Fact]
    public void Column_rebars_go_to_the_package_in_metres_and_radians()
    {
        var document = ModelBridge.FromModel(Column());
        var model = ModelBridge.ToModel(document);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var package = RevitPackage.FromJson(RevitRebars.AddTo(RevitExchange.Export(model).Package, model, new ResultDesignForces(set)).ToJson());

        Assert.Equal([1, 2], package.Rebars.Select(r => r.Bar).Distinct());
        var stirrups = package.Rebars.Where(r => r.Stirrup).ToList();
        Assert.All(stirrups, s => Assert.Equal((3 * Math.PI / 4, 1.0), (s.HookAngle, s.Direction.Z)));
        // O lance de baixo sobe acima do nó 2 (espera); o de cima termina no topo. Grampos (18.2.4) são abertos com ganchos.
        Assert.True(package.Rebars.Where(r => r is { Bar: 1, Stirrup: false, HookAngle: 0 }).All(r => r.Points[^1].Z > 3.2));
        Assert.All(package.Rebars.Where(r => r is { Bar: 2, Stirrup: false, HookAngle: 0 }), r => Assert.Equal(6, r.Points[^1].Z, 9));
    }

    [Fact]
    public void Without_results_the_package_says_why_it_has_no_rebars()
    {
        var model = Column();
        var package = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null);

        Assert.Empty(package.Rebars);
        Assert.Contains(package.Warnings, w => w.Contains("calcule o modelo"));
    }

    [Fact]
    public void Equal_beam_bars_side_by_side_become_one_set()
    {
        // Três ø16 em y = 0, 5 e 10 cm, com os cantos primeiro, e uma na segunda camada: um conjunto de 3 a cada 5 cm e a outra solta.
        static RebarPlacement Bar(string mark, double y, double z) =>
            new(mark, RebarKind.Longitudinal, 0.016, [new(0, y, z + 0.2), new(0, y, z), new(5, y, z)], 0, 0, 0.08);
        var sets = RevitRebars.Together([Bar("N1", 0, 0), Bar("N1", 0.10, 0), Bar("N1", 0.05, 0), Bar("N1", 0, 0.04) with { Layer = 2 }, Bar("N2", 0.05, 0.04)]);

        Assert.Equal([("N1", 3), ("N1", 1), ("N2", 1)], sets.Select(b => (b.Mark, b.Count)));
        Assert.Equal((0.05, 1.0), (Math.Round(sets[0].Spacing, 9), Math.Round(sets[0].Direction.Y, 9)));
    }
}
