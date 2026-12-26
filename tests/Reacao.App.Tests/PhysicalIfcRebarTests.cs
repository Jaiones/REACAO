using GeometryGym.Ifc;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// IFC físico de um pórtico de concreto calculado: as armaduras do detalhamento (as mesmas do pacote do Revit) saem como
/// IfcReinforcingBar dentro de cada pilar e viga (pedido do coordenador, 25/12).
/// </summary>
public sealed class PhysicalIfcRebarTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("reacao-ifc-armadura-").FullName;

    public void Dispose()
    {
        _s.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task Calculated_concrete_frame_exports_its_bars()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddNode(3, 5, 0, 3);
        m.AddNode(4, 5, 0, 0);
        var column = new RectangleSection(0.25, 0.25).ToCoreSection();
        foreach (var (id, a, b) in new[] { (1, 1, 2), (3, 4, 3) })
            m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), column, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), new RectangleSection(0.2, 0.5).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(4), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));

        // Sem cálculo não há detalhamento: nenhuma barra.
        var path = Path.Combine(_dir, "portico-fisico.ifc");
        await _s.Vm.ExportModelAsync("ifc-fisico", path);
        Assert.DoesNotContain("IFCREINFORCINGBAR(", File.ReadAllText(path), StringComparison.Ordinal);

        _s.Vm.RunAnalysisNow();
        await _s.Vm.ExportModelAsync("ifc-fisico", path);
        var db = new DatabaseIfc(path);
        var bars = db.OfType<IfcReinforcingBar>().ToList();
        Assert.NotEmpty(bars);
        var hosts = bars.Select(b => ((IfcProduct)b.Decomposes!.RelatingObject).Name).Distinct().Order().ToList();
        Assert.Equal(["Barra 1", "Barra 2", "Barra 3"], hosts);
        Assert.Contains(bars, b => b.PredefinedType == IfcReinforcingBarTypeEnum.LIGATURE);
        // Toda barra dentro da caixa do seu elemento (cobrimento > 0): o pórtico vai de x = −0,125 a 5,125 e de z = 0 a 3,25.
        foreach (var d in bars.SelectMany(b => b.Representation.Representations[0].Items.OfType<IfcSweptDiskSolid>()))
            foreach (var p in ((IfcPolyline)d.Directrix).Points)
            {
                Assert.InRange(p.CoordinateX, -0.125, 5.125);
                Assert.InRange(p.CoordinateZ, 0, 3.25);
            }
    }
}
