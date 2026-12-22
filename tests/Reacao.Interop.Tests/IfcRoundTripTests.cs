using Reacao.Core.Model;
using Reacao.Interop.Ifc;
using Reacao.Solver;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// Ida e volta pelo IFC4 (ADR 0150, roteiro 6.1b): exportar, ler de volta e calcular os dois modelos no motor do
/// Reação. A referência é o próprio motor: o modelo lido precisa dar os mesmos deslocamentos, reações e esforços.
/// </summary>
public class IfcRoundTripTests
{
    private static readonly Material Steel = new("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);

    /// <summary>
    /// Pórtico espacial com barra girada, rótula, mola de rotação, treliça, tirante, apoios rígidos e de mola, e
    /// cargas nodais, uniforme global projetada, uniforme local, trapezoidal em trecho, concentrada, momento
    /// concentrado, temperatura uniforme e peso próprio.
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) SpaceFrame()
    {
        var model = new StructuralModel();
        var column = new Section("pilar", 0.012, 2.1e-4, 0.9e-4, 3e-6, 0.006, 0.004, 1.5e-7);
        var beam = new Section("viga", 0.009, 1.6e-4, 0.5e-4, 2e-6);
        var bar = new Section("barra", 0.0008, 1e-8, 1e-8, 1e-9);
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7, 1e-5, 2.5);
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3.5);
        var n3 = model.AddNode(3, 4, 3, 4.5);
        var n4 = model.AddNode(4, 4, 3, 0);
        var n5 = model.AddNode(5, 8, 3, 4.5);
        var n6 = model.AddNode(6, 8, 3, 0);
        model.AddMember(new Member(1, n1, n2, column, Steel));
        var skew = model.AddMember(new Member(2, n2, n3, beam, Steel)
        {
            RollAngle = 0.3,
            ConnectionAtEnd = new EndConnection(My: 0, Mz: 2500),
        });
        model.AddMember(new Member(3, n4, n3, column, concrete));
        var second = model.AddMember(new Member(4, n3, n5, beam, Steel) { ConnectionAtEnd = EndConnection.Pinned });
        model.AddMember(new Member(5, n6, n5, column, Steel));
        model.AddMember(new Member(6, n1, n3, bar, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(7, n4, n2, bar, Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        model.AddSupport(new Support(n6, new[] { true, true, true, false, false, false }, new[] { 0, 0, 0, 800.0, 1200.0, 500.0 }));
        var load = new LoadCase("q", includeSelfWeight: true) { SelfWeightFactor = 1.1, Nature = LoadNature.Variable }
            .Add(new NodalLoad(n3, Fx: 8, Fy: -5, Mz: 3))
            .Add(new MemberUniformLoad(skew, LoadDirection.GlobalZ, -10, Projected: true))
            .Add(new MemberUniformLoad(second, LoadDirection.LocalY, 2.5))
            .Add(new MemberDistributedLoad(second, LoadDirection.GlobalZ, -8, -20, 0.5, 3.5))
            .Add(new MemberPointLoad(skew, LoadDirection.LocalY, 6, 2.0))
            .Add(new MemberPointMoment(skew, LoadDirection.LocalZ, -4, 1.3))
            .Add(new MemberTemperatureLoad(second, 25));
        model.AddLoadCase(load);
        return (model, load);
    }

    [Fact]
    public void Portico_espacial_ida_e_volta()
    {
        var (model, load) = SpaceFrame();
        var export = IfcExporter.Export(model);
        Assert.Empty(export.Warnings);
        Assert.Contains("FILE_SCHEMA (('IFC4'))", export.Text);
        var import = IfcImporter.Import(export.Text);
        Assert.Empty(import.Warnings);
        var copy = import.Model;

        Assert.Equal(ModelSpace.Space, copy.Space);
        Assert.Equal(model.Nodes.Count, copy.Nodes.Count);
        foreach (var m in model.Members)
        {
            var c = copy.Members.Single(x => x.Id == m.Id);
            Assert.Equal(m.Start.Id, c.Start.Id);
            Assert.Equal(m.End.Id, c.End.Id);
            Assert.Equal(m.Section with { }, c.Section);
            Assert.Equal(m.Material, c.Material);
            Assert.Equal(m.Behavior, c.Behavior);
            Assert.Equal(m.AxialLimit, c.AxialLimit);
            Assert.Equal(m.RollAngle, c.RollAngle, 12);
            Assert.Equal(m.ConnectionAtStart, c.ConnectionAtStart);
            Assert.Equal(m.ConnectionAtEnd, c.ConnectionAtEnd);
        }

        var copied = copy.LoadCases.Single();
        Assert.Equal(load.Name, copied.Name);
        Assert.True(copied.IncludeSelfWeight);
        Assert.Equal(1.1, copied.SelfWeightFactor, 12);
        Assert.Equal(LoadNature.Variable, copied.Nature);
        AssertSameResults(model, load, copy, copied);
    }

    /// <summary>Pórtico plano: o modelo plano volta plano e dá o mesmo resultado.</summary>
    [Fact]
    public void Portico_plano_ida_e_volta()
    {
        var model = StructuralModel.Plane();
        var section = new Section("perfil", 0.008, 1.2e-4, 1.2e-4, 1e-6);
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 4);
        var n3 = model.AddPlaneNode(3, 6, 4.3);
        var n4 = model.AddPlaneNode(4, 6, 0);
        model.AddMember(new Member(1, n1, n2, section, Steel));
        var beam = model.AddMember(new Member(2, n2, n3, section, Steel) { ConnectionAtStart = new EndConnection(My: 6000) });
        model.AddMember(new Member(3, n4, n3, section, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Pinned(n4));
        var load = model.AddLoadCase(new LoadCase("G", includeSelfWeight: true) { Nature = LoadNature.Permanent }
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -15))
            .Add(new NodalLoad(n2, Fx: 20)));

        var import = IfcImporter.Import(IfcExporter.Export(model).Text);
        Assert.Empty(import.Warnings);
        Assert.Equal(ModelSpace.PlaneXZ, import.Model.Space);
        Assert.Equal(LoadNature.Permanent, import.Model.LoadCases[0].Nature);
        AssertSameResults(model, load, import.Model, import.Model.LoadCases[0]);
    }

    /// <summary>O que não tem equivalente no IFC fica de fora e é avisado, sem derrubar a exportação.</summary>
    [Fact]
    public void O_que_fica_de_fora_e_avisado()
    {
        var (model, load) = SpaceFrame();
        var second = model.Members.Single(m => m.Id == 4);
        load.Add(new MemberTemperatureLoad(second, 0, GradientZ: 30))
            .Add(new MemberElongation(second, 0.002));
        model.AddCombination("ELU", (load, 1.4));
        var export = IfcExporter.Export(model);
        Assert.Contains(export.Warnings, w => w.Contains("só a parte uniforme", StringComparison.Ordinal));
        Assert.Contains(export.Warnings, w => w.Contains("alongamento imposto", StringComparison.Ordinal));
        Assert.DoesNotContain(export.Warnings, w => w.Contains("combinação", StringComparison.Ordinal)); // combinações vão desde a robustez da troca
        var back = IfcImporter.Import(export.Text);
        Assert.Empty(back.Warnings);
        Assert.Equal(1.4, back.Model.Combinations.Single().Terms.Single().Factor);
    }

    /// <summary>
    /// Unidades do arquivo: o mesmo texto com o comprimento em milímetros e a força em quilonewtons é lido convertido
    /// (coordenadas × 10⁻³, áreas × 10⁻⁶, módulo de elasticidade em kN/mm², forças já em kN).
    /// </summary>
    [Fact]
    public void Unidades_do_arquivo_sao_convertidas()
    {
        var (model, _) = SpaceFrame();
        var text = IfcExporter.Export(model).Text
            .Replace("IFCSIUNIT(*,.LENGTHUNIT.,$,.METRE.)", "IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.)", StringComparison.Ordinal)
            .Replace("IFCSIUNIT(*,.FORCEUNIT.,$,.NEWTON.)", "IFCSIUNIT(*,.FORCEUNIT.,.KILO.,.NEWTON.)", StringComparison.Ordinal);
        var copy = IfcImporter.Import(text).Model;
        var n3 = copy.Nodes.Single(n => n.Id == 3);
        Assert.Equal(4e-3, n3.X, 15);
        Assert.Equal(4.5e-3, n3.Z, 15);
        var column = copy.Members.Single(m => m.Id == 1);
        Assert.Equal(0.012e-6, column.Section.Area, 1e-21);
        Assert.Equal(2.0e17, column.Material.ElasticModulus, 1e3);
        var nodal = copy.LoadCases[0].NodalLoads.Single();
        Assert.Equal(8000, nodal.Fx, 9);
        Assert.Equal(3000 * 1e-3, nodal.Mz, 9);
    }

    [Fact]
    public void Arquivo_sem_modelo_analitico_e_recusado()
    {
        var text = IfcExporter.Export(new StructuralModel()).Text.Replace("IFCSTRUCTURALANALYSISMODEL", "IFCGROUP", StringComparison.Ordinal);
        Assert.ThrowsAny<Exception>(() => IfcImporter.Import(text));
    }

    private static void AssertSameResults(StructuralModel a, LoadCase ca, StructuralModel b, LoadCase cb)
    {
        var ra = LinearStaticAnalysis.Run(a, ca);
        var rb = LinearStaticAnalysis.Run(b, cb);
        var scale = ra.Displacements.Max(d => new[] { d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz }.Max(Math.Abs));
        Assert.True(scale > 0);
        foreach (var d in ra.Displacements)
        {
            var e = rb.Displacement(d.NodeId);
            foreach (var (x, y) in new[] { (d.Ux, e.Ux), (d.Uy, e.Uy), (d.Uz, e.Uz), (d.Rx, e.Rx), (d.Ry, e.Ry), (d.Rz, e.Rz) })
            {
                Assert.Equal(x, y, scale * 1e-10);
            }
        }

        var forces = ra.EndForces.Max(f => new[] { f.FxI, f.FyI, f.FzI, f.MxI, f.MyI, f.MzI }.Max(Math.Abs));
        foreach (var f in ra.EndForces)
        {
            var g = rb.MemberEnd(f.MemberId);
            Assert.Equal(f.FxI, g.FxI, forces * 1e-10);
            Assert.Equal(f.FzI, g.FzI, forces * 1e-10);
            Assert.Equal(f.MyJ, g.MyJ, forces * 1e-10);
            Assert.Equal(f.MzJ, g.MzJ, forces * 1e-10);
        }
    }
}
