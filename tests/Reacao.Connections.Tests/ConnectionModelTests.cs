using Reacao.Codes.Nbr;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Modelo da ligação em memória (ADR 0160): o que ele aceita e o que recusa.</summary>
public class ConnectionModelTests
{
    private static readonly BoltGroup Bolts = new(0.019, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.035, 0.040);
    private static readonly ConnectionPlate Plate = new(0.0095, 0.100, 0.220, "ASTM A36");
    private static readonly FilletWeld Weld = new(0.006, 0.220, 485e3);

    [Fact]
    public void Chapa_de_cisalhamento_guarda_as_partes()
    {
        var c = new ShearPlateConnection(1, 10, 3, 7, SupportFace.ColumnFlange, Plate, Bolts, Weld);
        Assert.Equal((1, 10, 3, 7, SupportFace.ColumnFlange), (c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face));
        Assert.Equal(3, c.Bolts.Count);
        Assert.Same(Plate, c.Plate);
    }

    [Fact]
    public void Cantoneiras_e_chapa_de_extremidade()
    {
        var angles = new AngleCleat(0.076, 0.076, 0.0064, 0.220, "ASTM A36");
        var support = Bolts with { Columns = 1 };
        var a = new DoubleAngleConnection(2, 10, 3, 7, SupportFace.GirderWeb, angles, Bolts, support);
        Assert.Same(angles, a.Angles);
        var e = new EndPlateConnection(3, 10, 3, 7, SupportFace.ColumnWeb, Plate with { Width = 0.180 }, Bolts with { Columns = 2, Gauge = 0.100 }, Weld, Weld);
        Assert.Equal(6, e.Bolts.Count);
    }

    [Fact]
    public void Dados_impossiveis_sao_recusados()
    {
        Assert.Throws<ArgumentException>(() => new ShearPlateConnection(1, 10, 7, 7, SupportFace.ColumnFlange, Plate, Bolts, Weld));
        Assert.Throws<ArgumentException>(() => new ShearPlateConnection(1, 10, 3, 7, SupportFace.ColumnFlange, Plate with { Thickness = 0 }, Bolts, Weld));
        Assert.Throws<ArgumentException>(() => new ShearPlateConnection(1, 10, 3, 7, SupportFace.ColumnFlange, Plate, Bolts with { Rows = 0 }, Weld));
        Assert.Throws<ArgumentException>(() => new ShearPlateConnection(1, 10, 3, 7, SupportFace.ColumnFlange, Plate, Bolts with { Pitch = 0 }, Weld));
        Assert.Throws<ArgumentException>(() => new ShearPlateConnection(1, 10, 3, 7, SupportFace.ColumnFlange, Plate, Bolts, Weld with { Leg = double.NaN }));
        Assert.Throws<ArgumentException>(() => new ShearPlateConnection(1, 10, 3, 7, SupportFace.ColumnFlange, Plate with { Steel = " " }, Bolts, Weld));
        Assert.Throws<ArgumentException>(() => new DoubleAngleConnection(2, 10, 3, 7, SupportFace.ColumnWeb, new AngleCleat(0.050, 0.050, 0.050, 0.2, "ASTM A36"), Bolts, Bolts));
        Assert.Throws<ArgumentException>(() => new EndPlateConnection(3, 10, 3, 7, SupportFace.GirderWeb, Plate, Bolts, Weld, Weld));
    }

    [Fact]
    public void Materiais_pelo_nome()
    {
        Assert.Same(BoltMaterial.A325, ConnectionMaterials.Bolt("astm f3125 a325"));
        Assert.Throws<ArgumentException>(() => ConnectionMaterials.Bolt("A999"));
        var a36 = ConnectionMaterials.Steel("ASTM A36");
        Assert.Equal(250e3, a36.Fy);
        Assert.Equal(400e3, a36.Fu);
        Assert.Throws<ArgumentException>(() => ConnectionMaterials.Steel("aço nenhum"));
    }
}
