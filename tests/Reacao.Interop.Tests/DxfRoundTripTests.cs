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

    private static Section? Find(string name) => name == Column.Name ? Column : name == Beam.Name ? Beam : null;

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
}
