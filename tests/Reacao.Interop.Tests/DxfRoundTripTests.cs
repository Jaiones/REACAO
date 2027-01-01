using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Types.Units;
using CSMath;
using Reacao.Core.Model;
using Reacao.Interop.Dxf;
using Reacao.Solver;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// O fio do modelo em DXF (roteiro 6.2, ADR 0152). Um pórtico com barra de treliça sai em DXF e volta com os mesmos nós,
/// barras, seções (pela camada) e tipo; com os apoios repostos, o solver dá os mesmos deslocamentos. Um desenho em
/// milímetros, com polilinha e linha repetida, vira metros e pula o que não é barra.
/// </summary>
public sealed class DxfRoundTripTests
{
    private static readonly Material Steel = new("A572", 2e8, 78.5, 7.7e7);
    private static readonly Section Column = new("W 200 x 26,6", 3.4e-3, 2.6e-5, 3.3e-6, 6.6e-8);
    private static readonly Section Beam = new("W 250 x 32,7", 4.2e-3, 4.9e-5, 4.7e-6, 1.0e-7);

    // A camada leva o ponto decimal (o AutoCAD recusa vírgula no nome); o catálogo acha "26.6" como "26,6".
    private static Section? Find(string name) => name.Replace('.', ',') is var n && n == Column.Name ? Column : n == Beam.Name ? Beam : null;

    private static StructuralModel Frame()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 2, 3.5);
        m.AddNode(4, 6, 2, 3.5);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(3), Column, Steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(4), Column, Steel));
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), Beam, Steel));
        m.AddMember(new Member(4, m.GetNode(1), m.GetNode(4), Beam, Steel, MemberBehavior.Truss));
        return m;
    }

    /// <summary>
    /// Galpão da v1.0 (01/01/2027): 372 barras giradas e 407 com ponta liberada voltavam do DXF em pé e engastadas. Giro,
    /// ligação das pontas e tirante/escora vão nos dados estendidos da linha (aplicação REACAO) e voltam; linha sem eles
    /// (desenho de outro programa) fica no padrão, e dado ilegível vira aviso.
    /// </summary>
    [Fact]
    public void Giro_ligacoes_e_tirante_voltam_nos_dados_da_linha()
    {
        var original = new StructuralModel();
        original.AddNode(1, 0, 0, 0);
        original.AddNode(2, 0, 0, 4);
        original.AddNode(3, 6, 0, 4);
        var pinned = new EndConnection(EndConnection.RigidStiffness, EndConnection.RigidStiffness, EndConnection.RigidStiffness, EndConnection.RigidStiffness, 0, 1500);
        original.AddMember(new Member(1, original.GetNode(1), original.GetNode(2), Column, Steel) { RollAngle = Math.PI / 2 });
        original.AddMember(new Member(2, original.GetNode(2), original.GetNode(3), Beam, Steel) { ConnectionAtStart = pinned, AxialLimit = AxialLimit.TensionOnly });
        original.AddMember(new Member(3, original.GetNode(1), original.GetNode(3), Beam, Steel, MemberBehavior.Truss));

        var text = DxfModel.Export(original);
        var back = DxfModel.Import(text, Find, Steel);

        Assert.Empty(back.Warnings);
        Assert.Equal(Math.PI / 2, back.Model.GetMember(1).RollAngle);
        Assert.Equal((pinned, EndConnection.Rigid, AxialLimit.TensionOnly),
            (back.Model.GetMember(2).ConnectionAtStart, back.Model.GetMember(2).ConnectionAtEnd, back.Model.GetMember(2).AxialLimit));
        Assert.Equal((0.0, EndConnection.Rigid, AxialLimit.None), (back.Model.GetMember(3).RollAngle, back.Model.GetMember(3).ConnectionAtStart, back.Model.GetMember(3).AxialLimit));

        var bad = DxfModel.Import(text.Replace("giro=", "giro=x", StringComparison.Ordinal), Find, Steel);
        Assert.Contains(bad.Warnings, w => w.StartsWith("1 linha(s) com dados do Reação", StringComparison.Ordinal));
        Assert.Equal(0.0, bad.Model.GetMember(1).RollAngle);
    }

    [Fact]
    public void Ida_e_volta_guarda_o_fio_a_secao_e_o_tipo()
    {
        var original = Frame();

        var read = DxfModel.Import(DxfModel.Export(original), Find, Steel);

        Assert.Empty(read.Warnings);
        var m = read.Model;
        Assert.Equal(original.Nodes.Count, m.Nodes.Count);
        Assert.Equal(original.Members.Count, m.Members.Count);
        foreach (var (a, b) in original.Members.Zip(m.Members))
        {
            Assert.Equal((a.Start.X, a.Start.Y, a.Start.Z, a.End.X, a.End.Y, a.End.Z), (b.Start.X, b.Start.Y, b.Start.Z, b.End.X, b.End.Y, b.End.Z));
            Assert.Same(a.Section, b.Section);
            Assert.Equal(a.Behavior, b.Behavior);
        }

        // Mesmos apoios e carga nos dois: os deslocamentos têm de ser os mesmos.
        double Top(StructuralModel x)
        {
            foreach (var n in x.Nodes.Where(n => n.Z == 0))
                x.AddSupport(Support.Fixed(n));
            var q = x.AddLoadCase(new LoadCase("H"));
            q.Add(new NodalLoad(x.Nodes.Single(n => n.X == 0 && n.Z == 3.5), Fx: 10));
            return LinearStaticAnalysis.Run(x, q).Displacement(x.Nodes.Single(n => n.X == 6 && n.Z == 3.5).Id).Ux;
        }

        Assert.Equal(Top(Frame()), Top(m), 12);
    }

    [Fact]
    public void Desenho_em_milimetros_vira_metros_e_pula_o_que_nao_e_barra()
    {
        var doc = new CadDocument();
        doc.Header.InsUnits = UnitsType.Millimeters;
        var layer = new ACadSharp.Tables.Layer(Beam.Name);
        doc.Layers.Add(layer);
        var other = new ACadSharp.Tables.Layer("cotas");
        doc.Layers.Add(other);
        var lw = new LwPolyline { Layer = layer };
        lw.Vertices.Add(new LwPolyline.Vertex(new XY(0, 0)));
        lw.Vertices.Add(new LwPolyline.Vertex(new XY(5000, 0)));
        lw.Vertices.Add(new LwPolyline.Vertex(new XY(5000, 3000)));
        doc.Entities.Add(lw);
        doc.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(5000.4, 0, 0)) { Layer = layer }); // repetida, 0,4 mm fora
        doc.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(0, 9000, 0)) { Layer = other });
        using var stream = new MemoryStream();
        using (var w = new DxfWriter(stream, doc, false))
            w.Write();

        var read = DxfModel.Import(System.Text.Encoding.UTF8.GetString(stream.ToArray()), Find, Steel);

        Assert.Equal(3, read.Model.Nodes.Count);
        Assert.Equal(2, read.Model.Members.Count);
        Assert.Equal(5.0, read.Model.GetMember(1).Length, 12);
        Assert.Equal(3.0, read.Model.GetMember(2).Length, 12);
        Assert.Contains(read.Warnings, w => w.Contains("cotas"));
        Assert.Contains(read.Warnings, w => w.Contains("repetidas"));
    }

    /// <summary>
    /// Arco de polilinha (bulge = tan(θ/4); bulge 1 é meia volta no sentido anti-horário) e ARC viram barras retas de até
    /// 15° com os nós sobre a circunferência: meia volta dá 12 barras, um quarto de volta dá 6.
    /// </summary>
    [Fact]
    public void Arcos_viram_barras_retas_sobre_a_circunferencia()
    {
        var doc = new CadDocument();
        doc.Header.InsUnits = UnitsType.Meters;
        var layer = new ACadSharp.Tables.Layer(Beam.Name);
        doc.Layers.Add(layer);
        var lw = new LwPolyline { Layer = layer };
        lw.Vertices.Add(new LwPolyline.Vertex(new XY(0, 0)) { Bulge = 1 });
        lw.Vertices.Add(new LwPolyline.Vertex(new XY(10, 0)));
        doc.Entities.Add(lw);
        doc.Entities.Add(new Arc { Center = new XYZ(20, 0, 3), Radius = 2, StartAngle = 0, EndAngle = Math.PI / 2, Layer = layer });
        using var stream = new MemoryStream();
        using (var w = new DxfWriter(stream, doc, false))
            w.Write();

        var read = DxfModel.Import(System.Text.Encoding.UTF8.GetString(stream.ToArray()), Find, Steel);

        Assert.Equal(18, read.Model.Members.Count);
        Assert.Empty(read.Warnings);
        var semi = read.Model.Nodes.Where(n => n.Z == 0).ToList();
        Assert.Equal(13, semi.Count);
        Assert.All(semi, n => Assert.Equal(5, Math.Sqrt((n.X - 5) * (n.X - 5) + n.Y * n.Y), 9));
        Assert.Contains(semi, n => Math.Abs(n.X - 5) < 1e-9 && Math.Abs(n.Y + 5) < 1e-9); // anti-horário de (0, 0) a (10, 0) passa por baixo
        var quarter = read.Model.Nodes.Where(n => n.Z == 3).ToList();
        Assert.Equal(7, quarter.Count);
        Assert.Contains(quarter, n => Math.Abs(n.X - 20) < 1e-9 && Math.Abs(n.Y - 2) < 1e-9);
    }

    [Fact]
    public void LayerNamesOpenInAutoCadAndKeepAccents()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 4, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), Beam with { Name = "Seção soldada `VS` 300, ø 38,7" }, Steel));
        var dxf = DxfModel.Export(m);

        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(dxf));
        var layer = DxfReader.Read(stream).Layers.Single(l => l.Name.StartsWith("Se", StringComparison.Ordinal)).Name;
        Assert.Equal("Seção soldada _VS_ 300_ ø 38.7", layer);
        Assert.DoesNotContain(layer, c => "<>/\\\":;?*|=',`".Contains(c));
    }
}
