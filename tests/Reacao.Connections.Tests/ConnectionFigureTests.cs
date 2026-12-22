using System.Globalization;
using System.Xml.Linq;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Xunit;

namespace Reacao.Connections.Tests;

public class ConnectionFigureTests
{
    [Fact]
    public void Figura_do_memorial_e_svg_com_barras_chapas_e_parafusos_dentro_da_caixa()
    {
        var model = ClassicTemplatesTests.Top();
        var c = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, Reacao.Core.Model.SupportFace.ColumnFlange);
        var svg = XElement.Parse(ConnectionFigure.Svg(model, c, 400));
        XNamespace ns = "http://www.w3.org/2000/svg";
        Assert.Equal("400", (string?)svg.Attribute("width"));
        var height = double.Parse((string)svg.Attribute("height")!, CultureInfo.InvariantCulture);
        var polygons = svg.Elements(ns + "polygon").ToList();
        // Barra, chapa e parafuso aparecem (cores de cada tipo).
        Assert.Contains(polygons, p => (string?)p.Attribute("fill") == "#d9dde3");
        Assert.Contains(polygons, p => (string?)p.Attribute("fill") == "#7fa7d6");
        Assert.Contains(polygons, p => (string?)p.Attribute("fill") == "#3a3f47");
        var points = polygons.SelectMany(p => ((string)p.Attribute("points")!).Split(' ')).Select(s => s.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToList();
        Assert.All(points, q => Assert.True(q[0] >= 0 && q[0] <= 400 && q[1] >= 0 && q[1] <= height + 1e-6));

        // Registro (chapa de cisalhamento) também desenha, pela genérica equivalente.
        Assert.Contains("<polygon", ConnectionFigure.Svg(model, ConnectionDefaults.ShearPlate(model, 2, 1, 1, 2)));
    }

    [Fact]
    public void Perfil_adicional_aparece_como_prisma_da_secao_e_fica_fora_da_malha()
    {
        var model = ClassicTemplatesTests.Top();
        var at = new Reacao.Core.Model.PartPlacement(2, 0.2, 0, -0.5, Reacao.Core.Model.PartPlane.XZ);
        var c = new Reacao.Core.Model.GenericConnection(1, 1, 1, 2, Reacao.Core.Model.SupportFace.ColumnFlange,
            [new Reacao.Core.Model.ProfileOperation(1, "VS 300 x 23", "ASTM A36", 0.4, at)]);
        var solid = Assert.Single(ConnectionGeometry.Plates(model, c));
        var xs = solid.Faces.SelectMany(f => f).Select(p => p.X).ToList();
        var zs = solid.Faces.SelectMany(f => f).Select(p => p.Z).ToList();
        // Ao longo da viga (x) de 0,2 a 0,6 m; alma no plano x–z com a altura de 300 mm em z, centrada 0,5 m abaixo do nó.
        Assert.Equal(0.2, xs.Min(), 1e-9);
        Assert.Equal(0.6, xs.Max(), 1e-9);
        Assert.Equal(0.3, zs.Max() - zs.Min(), 1e-9);
        Assert.Equal(2.5, (zs.Max() + zs.Min()) / 2, 1e-9);
        Assert.Throws<ArgumentException>(() => ConnectionFem.Analyze(model, c, [], 0.06));
    }
}
