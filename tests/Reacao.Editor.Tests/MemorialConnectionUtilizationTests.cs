using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// O quadro do memorial mostra o mesmo aproveitamento da ligação que a tela. No galpão da v1.0 (26/12) a base do pilar saía
// 0,97 na tela (contato no concreto) e 0,61 no memorial. O segundo caso governa pelo chumbador, que só entra na raiz.
public sealed class MemorialConnectionUtilizationTests
{
    [Theory]
    [InlineData(1100, 2, 0.025)]
    [InlineData(5, 8, 0.0127)]
    public void Memorial_shows_the_same_utilization_as_the_screen(double axial, double shear, double anchor)
    {
        var m = new StructuralModel();
        var steel = new Material("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };
        var section = ProfileCatalogs.FindAll("W 200 x 26,6")[0].ToCoreSection();
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3));
        m.AddSupport(Support.Fixed(a));
        m.AddMember(new Member(1, a, b, section, steel));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new NodalLoad(b, Fx: shear, Fz: -axial));
        m.AddLoadCase(g);
        m.AddCombination("ELU", (g, 1.25));
        m.Connections = [new ColumnBaseConnection(1, 1, 1, 1, 4, anchor, 0.05, 0.15, 0.05, "MR250", "ASTM A36", 25e3)];

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var screen = Assert.Single(new ResultDesignForces(set).ConnectionChecks()).Trail!.Verdict!.Utilization;
        var element = Assert.Single(ProjectMemorial.Build(m, set, ApostilaLevel.Technical).Elements, e => e.Group == ProjectMemorial.ConnectionGroup);
        Assert.Equal(screen, element.Checks.Max(c => c.Utilization), 9);
    }
}
