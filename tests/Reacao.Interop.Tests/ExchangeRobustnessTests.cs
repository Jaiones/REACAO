using Xunit;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Interop.Ifc;

namespace Reacao.Interop.Tests;

/// <summary>
/// Ida e volta dos exemplos e de um pórtico grande pelo CSV e pelo IFC: o que vai tem de voltar igual, e a leitura tem
/// de crescer em linha com o tamanho (a busca de nó por lista deixava o IFC de 47 mil barras em 7 minutos).
/// </summary>
public class ExchangeRobustnessTests
{
    private static StructuralModel Example(string name, [CallerFilePath] string here = "") =>
        ModelFile.Load(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", name)));

    /// <summary>Pórtico espacial de <paramref name="n"/>×<paramref name="n"/> pilares e 10 andares, vigas com carga.</summary>
    private static StructuralModel Grid(int n)
    {
        var m = new StructuralModel();
        var sec = new Section("W 310 x 32,7", 0.0042, 6.57e-5, 7.3e-6, 1e-7);
        var steel = new Material("ASTM A572 G50", 200e6, 0.3, 77);
        int Id(int i, int j, int k) => 1 + i + j * n + k * n * n;
        for (var k = 0; k <= 10; k++)
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                    m.AddNode(Id(i, j, k), i * 6, j * 6, k * 3);
        var lc = new LoadCase("Permanente", true);
        var id = 1;
        for (var k = 0; k <= 10; k++)
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                {
                    if (k == 0)
                    {
                        m.AddSupport(Support.Fixed(m.GetNode(Id(i, j, k))));
                        continue;
                    }

                    m.AddMember(new Member(id++, m.GetNode(Id(i, j, k - 1)), m.GetNode(Id(i, j, k)), sec, steel) { RollAngle = 0.5 });
                    if (i > 0)
                        lc.Add(new MemberUniformLoad(m.AddMember(new Member(id++, m.GetNode(Id(i - 1, j, k)), m.GetNode(Id(i, j, k)), sec, steel)),
                            LoadDirection.GlobalZ, -10));
                    if (j > 0)
                        m.AddMember(new Member(id++, m.GetNode(Id(i, j - 1, k)), m.GetNode(Id(i, j, k)), sec, steel));
                }

        m.AddLoadCase(lc);
        return m;
    }

    private static void SameFrame(StructuralModel a, StructuralModel b)
    {
        Assert.Equal(a.Nodes.Count, b.Nodes.Count);
        Assert.Equal(a.Members.Count, b.Members.Count);
        Assert.Equal(a.Supports.Count, b.Supports.Count);
        foreach (var m in a.Members)
        {
            var o = b.GetMember(m.Id);
            Assert.Equal((m.Start.Id, m.End.Id), (o.Start.Id, o.End.Id));
            Assert.Equal(m.Section.Area, o.Section.Area, 12);
            Assert.Equal(m.Section.InertiaY, o.Section.InertiaY, 12);
            Assert.Equal(m.Material.ElasticModulus, o.Material.ElasticModulus, 6);
            Assert.Equal(m.RollAngle, o.RollAngle, 9);
            Assert.Equal(m.Behavior, o.Behavior);
        }
    }

    [Theory]
    [InlineData("galpao-20x18.reacao")]
    [InlineData("galpao-mezanino.reacao")]
    public void Csv_brings_back_cases_combinations_plates_panels_releases_and_tension_only_members(string name)
    {
        var model = Example(name);
        var read = ModelCsv.Read(ModelCsv.Write(model));
        Assert.True(read.Succeeded, string.Join(" ", read.Errors.Select(e => e.Message)));
        var back = read.Model!;
        SameFrame(model, back);
        foreach (var m in model.Members)
        {
            var o = back.GetMember(m.Id);
            Assert.Equal(m.AxialLimit, o.AxialLimit);
            Assert.Equal(m.ConnectionAtStart, o.ConnectionAtStart);
            Assert.Equal(m.ConnectionAtEnd, o.ConnectionAtEnd);
        }

        Assert.Equal(model.LoadCases.Select(c => (c.Name, c.Nature, c.IncludeSelfWeight, c.SelfWeightFactor, c.PanelLoads.Count, c.PlatePressures.Count)),
            back.LoadCases.Select(c => (c.Name, c.Nature, c.IncludeSelfWeight, c.SelfWeightFactor, c.PanelLoads.Count, c.PlatePressures.Count)));
        SameCombinations(model, back);
        Assert.Equal(model.Plates.Select(p => (p.Id, p.Kind, p.Thickness, p.Material.Name, p.MeshSize, p.StiffnessFactor)),
            back.Plates.Select(p => (p.Id, p.Kind, p.Thickness, p.Material.Name, p.MeshSize, p.StiffnessFactor)));
        foreach (var p in model.Plates)
            Assert.Equal(p.Outline, back.FindPlate(p.Id)!.Outline);
        Assert.Equal(model.LoadPanels.Select(p => (p.Id, p.Distribution, p.SpanDirection)), back.LoadPanels.Select(p => (p.Id, p.Distribution, p.SpanDirection)));
    }

    /// <summary>Fator de torção (formato 55), laje apoiada sem continuidade (56) e alinhamento (52) mudam o cálculo ou o desenho: voltam pelo CSV.</summary>
    [Fact]
    public void Csv_brings_back_twist_hinged_and_alignment_of_plates()
    {
        var model = new StructuralModel();
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7);
        Vector3[] outline = [new(0, 0, 3), new(5, 0, 3), new(5, 4, 3), new(0, 4, 3)];
        model.SetPlate(new Plate(1, outline, 0.12, concrete, 0.5) { TwistFactor = 0.6, Hinged = true, Alignment = PlateAlignment.Top });
        model.SetPlate(new Plate(2, [.. outline.Select(v => v with { Z = 6 })], 0.12, concrete, 0.5));

        var read = ModelCsv.Read(ModelCsv.Write(model));
        Assert.True(read.Succeeded, string.Join(" ", read.Errors.Select(e => e.Message)));
        var back = read.Model!;
        Assert.Equal((0.6, true, PlateAlignment.Top), (back.FindPlate(1)!.TwistFactor, back.FindPlate(1)!.Hinged, back.FindPlate(1)!.Alignment));
        Assert.Equal((1.0, false, PlateAlignment.Middle), (back.FindPlate(2)!.TwistFactor, back.FindPlate(2)!.Hinged, back.FindPlate(2)!.Alignment));
    }

    /// <summary>Solo sob o radier (formato 71) é o apoio do prédio: sem ele na volta, o modelo fica solto.</summary>
    [Fact]
    public void Ifc_brings_back_the_soil_under_the_raft()
    {
        var model = new StructuralModel();
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7);
        model.SetPlate(new Plate(1, [new(0, 0, 0), new(5, 0, 0), new(5, 4, 0), new(0, 4, 0)], 0.4, concrete, 0.5) { FoundationModulus = 20_000, SoilPressure = 150 });
        var file = IfcExporter.Export(model);
        Assert.Contains(file.Warnings, w => w.Contains("base elástica de solo", StringComparison.Ordinal));
        var plate = Assert.Single(IfcImporter.Import(file.Text).Model.Plates);
        Assert.Equal((20_000.0, 150.0), (plate.FoundationModulus, plate.SoilPressure));
    }

    private static void SameCombinations(StructuralModel a, StructuralModel b) =>
        Assert.Equal(
            a.Combinations.Select(c => (c.Name, c.Kind, c.Description, string.Join("|", c.Terms.Select(t => $"{t.Case.Name}*{t.Factor:R}")))),
            b.Combinations.Select(c => (c.Name, c.Kind, c.Description, string.Join("|", c.Terms.Select(t => $"{t.Case.Name}*{t.Factor:R}")))));

    [Fact]
    public void Ifc_brings_back_the_combinations_with_their_factors()
    {
        var model = Example("galpao-mezanino.reacao");
        var ifc = IfcExporter.Export(model);
        Assert.DoesNotContain(ifc.Warnings, w => w.Contains("combinação"));
        var back = IfcImporter.Import(ifc.Text).Model;
        Assert.Equal(model.Combinations.Count, back.Combinations.Count);
        foreach (var (c, o) in model.Combinations.Zip(back.Combinations))
        {
            Assert.Equal((c.Name, c.Kind, c.Description), (o.Name, o.Kind, o.Description));
            Assert.Equal(c.Terms.Select(t => t.Case.Name), o.Terms.Select(t => t.Case.Name));
            Assert.Equal(c.Terms.Select(t => t.Factor), o.Terms.Select(t => t.Factor), (x, y) => Math.Abs(x - y) < 1e-9);
        }
    }

    [Fact]
    public void Csv_carries_shells_and_their_loads()
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", 30e6, 12.5e6, 25);
        var n = new[] { m.AddNode(1, 0, 0, 0), m.AddNode(2, 1, 0, 0), m.AddNode(3, 1, 1, 0), m.AddNode(4, 0, 1, 0) };
        foreach (var x in n)
            m.AddSupport(Support.Pinned(x));
        var quad = m.AddShell(new ShellElement(1, n[0], n[1], n[2], n[3], 0.1, concrete));
        m.AddShell(new ShellElement(2, n[0], n[2], n[3], 0.12, concrete));
        m.AddLoadCase(new LoadCase("Q")).Add(new ShellPressure(quad, -2));
        var csv = ModelCsv.Write(m);
        var back = ModelCsv.Read(csv);
        Assert.True(back.Succeeded, string.Join(" ", back.Errors.Select(e => e.Message)));
        Assert.Equal(2, back.Model!.Shells.Count);
        Assert.Equal(3, back.Model.Shells.Single(s => s.Id == 2).Nodes.Count);
        Assert.Single(back.Model.LoadCases.Single().ShellPressures);
        Assert.Equal(csv, ModelCsv.Write(back.Model));
    }

    [Fact]
    public void Csv_carries_springs_at_member_ends_and_compression_only_members()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 4, 0, 0);
        var sec = new Section("S", 0.01, 1e-4, 1e-4, 1e-5);
        var steel = new Material("Aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, a, b, sec, steel)
        {
            AxialLimit = AxialLimit.CompressionOnly,
            ConnectionAtStart = EndConnection.Pinned,
            ConnectionAtEnd = new EndConnection(My: 1234.5),
        });
        m.AddSupport(Support.Fixed(a));
        m.AddLoadCase(new LoadCase("PP", true) { SelfWeightFactor = 1.1 });
        var csv = ModelCsv.Write(m);
        Assert.Contains("1;1;2;S;Aço;portico;0;compressao;r/r/r/r/0/0;r/r/r/r/1234,5/r", csv);

        var back = ModelCsv.Read(csv).Model!;
        Assert.Equal(EndConnection.Pinned, back.GetMember(1).ConnectionAtStart);
        Assert.Equal(1234.5, back.GetMember(1).ConnectionAtEnd.My);
        Assert.Equal(AxialLimit.CompressionOnly, back.GetMember(1).AxialLimit);
        Assert.Equal(1.1, back.LoadCases.Single().SelfWeightFactor);
        Assert.Equal(csv, ModelCsv.Write(back));
    }

    [Fact]
    public void Csv_refuses_a_malformed_end_connection()
    {
        var csv = ModelCsv.Write(Grid(2)).Replace("0,5;;;", "0,5;;r/0;", StringComparison.Ordinal);
        var read = ModelCsv.Read(csv);
        Assert.False(read.Succeeded);
        Assert.Contains("seis valores", read.Errors[0].Message);
    }

    [Fact]
    public void Large_frame_goes_through_csv_and_ifc_in_linear_time()
    {
        // 20×20 pilares × 10 andares: 4.400 nós e 11.600 barras. Com a busca quadrática, o IFC levava ~30 s aqui.
        // O tempo se compara com o do pórtico de 1/4 do tamanho na mesma hora (linear: perto de 4 vezes; quadrático: 16), e não
        // com um limite em segundos, que falhava com a máquina cheia.
        var model = Grid(20);
        var small = Grid(10);
        ModelCsv.Read(ModelCsv.Write(small)); // aquecimento
        IfcImporter.Import(IfcExporter.Export(small).Text);

        var (csvSmall, _) = Timed(() => ModelCsv.Read(ModelCsv.Write(small)));
        var (csvTime, csv) = Timed(() => ModelCsv.Read(ModelCsv.Write(model)));
        Assert.True(csv.Succeeded);
        SameFrame(model, csv.Model!);

        var (ifcSmall, _) = Timed(() => IfcImporter.Import(IfcExporter.Export(small).Text));
        var (ifcTime, ifc) = Timed(() => IfcImporter.Import(IfcExporter.Export(model).Text));
        SameFrame(model, ifc.Model);
        Assert.Equal(model.LoadCases.Single().UniformLoads.Count, ifc.Model.LoadCases.Single().UniformLoads.Count);

        // A folga de 2 s é para tempos pequenos, em que uma pausa do coletor de memória pesa mais que a conta.
        Assert.True(csvTime < 7 * csvSmall + 2, $"CSV levou {csvTime:0.0} s, contra {csvSmall:0.0} s do pequeno");
        Assert.True(ifcTime < 7 * ifcSmall + 2, $"IFC levou {ifcTime:0.0} s, contra {ifcSmall:0.0} s do pequeno");
    }

    private static (double Seconds, T Result) Timed<T>(Func<T> run)
    {
        var clock = Stopwatch.StartNew();
        var result = run();
        return (clock.Elapsed.TotalSeconds, result);
    }
}
