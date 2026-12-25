using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Codes.Tests;

/// <summary>
/// Carga normal a um pano inclinado (z local do pano): água de telhado de 6 × 4 m com 30° de inclinação, contorno
/// no sentido anti-horário visto de cima, q = 0,8 kN/m² na normal. A resultante é q·A·n = 19,2 kN na normal
/// n = (0; −sen 30°; cos 30°), repartida entre as quatro barras de borda como no pano horizontal.
/// </summary>
public class PanelNormalLoadTests
{
    [Fact]
    public void InclinedPanelGetsTheNormalPressure()
    {
        var steel = new Material("aço", 200e6, 0, 77e6);
        var s = new Section("I", 5e-3, 1e-4, 1e-5, 1e-7);
        double c = Math.Cos(Math.PI / 6) * 4, h = Math.Sin(Math.PI / 6) * 4;
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 6, c, h);
        m.AddNode(4, 0, c, h);
        for (var i = 1; i <= 4; i++)
            m.AddMember(new Member(i, m.GetNode(i), m.GetNode(i % 4 + 1), s, steel));
        var outline = new[] { new Vector3(0, 0, 0), new Vector3(6, 0, 0), new Vector3(6, c, h), new Vector3(0, c, h) };
        var panel = new LoadPanel(1, outline);

        var load = new PanelLoad(1, 0.8, LoadDirection.LocalZ);
        new LoadCase("V").Add(load);
        var r = PanelLoadDistribution.Distribute(m, panel, load);
        double Sum(LoadDirection d) => r.Loads.Where(l => l.Direction == d).Sum(l => l.StartValue * ((l.EndPosition ?? l.Member.Length) - l.StartPosition));
        Assert.Equal(0, r.Unassigned, 9);
        Assert.Equal(0, Sum(LoadDirection.GlobalX), 9);
        Assert.Equal(-0.8 * 24 * 0.5, Sum(LoadDirection.GlobalY), 6);
        Assert.Equal(0.8 * 24 * Math.Cos(Math.PI / 6), Sum(LoadDirection.GlobalZ), 6);

        // Mesma partilha que a carga global: a componente Z é a carga em Z vezes cos 30°.
        var z = PanelLoadDistribution.Distribute(m, panel, new PanelLoad(1, 0.8));
        double Bar(IEnumerable<MemberDistributedLoad> ls, int id) => ls.Where(l => l.Member.Id == id && l.Direction == LoadDirection.GlobalZ).Sum(l => l.StartValue * ((l.EndPosition ?? l.Member.Length) - l.StartPosition));
        Assert.Equal(Bar(z.Loads, 1) * Math.Cos(Math.PI / 6), Bar(r.Loads, 1), 6);
        Assert.Throws<ArgumentException>(() => new LoadCase("X").Add(new PanelLoad(1, 1, LoadDirection.LocalX)));
    }

    /// <summary>
    /// Água de 10 × 6 m com 10% de inclinação e terças a cada 1,667 m, com os nós arredondados a 0,1 mm como a tela grava:
    /// cada terça interna leva a faixa de influência q·(√101/6)·6 (área de influência, à mão). Antes, as terças dos terços
    /// ficavam 0,03 mm fora do plano e não recebiam nada; as vizinhas levavam o triplo.
    /// </summary>
    [Fact]
    public void Tercas_com_no_arredondado_recebem_a_sua_faixa()
    {
        var steel = new Material("aço", 200e6, 0, 77e6);
        var s = new Section("Ue", 1e-3, 6e-6, 1e-6, 1e-9);
        var m = new StructuralModel();
        for (var i = 0; i <= 6; i++)
        {
            double x = Math.Round(10 * i / 6.0, 4), z = Math.Round(8 + i / 6.0, 4);
            var (a, b) = (m.AddNode(2 * i + 1, x, 0, z), m.AddNode(2 * i + 2, x, 6, z));
            m.AddMember(new Member(i + 1, a, b, s, steel));
        }

        var panel = new LoadPanel(1, [new(0, 0, 8), new(0, 6, 8), new(10, 6, 9), new(10, 0, 9)]);
        var r = PanelLoadDistribution.Distribute(m, panel, new PanelLoad(1, -0.25));
        Assert.Equal(0, r.Unassigned, 9);
        var strip = 0.25 * Math.Sqrt(101) / 6 * 6;
        for (var i = 0; i <= 6; i++)
        {
            var got = -r.Loads.Where(l => l.Member.Id == i + 1).Sum(l => l.StartValue * ((l.EndPosition ?? l.Member.Length) - l.StartPosition));
            Assert.Equal(i is 0 or 6 ? strip / 2 : strip, got, strip * 0.02);
        }
    }
}
