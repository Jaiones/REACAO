using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Faixas das zonas (NBR 6123:2023, Tabelas 6 e 7) levadas até as barras. Mesmo galpão de <see cref="WindCaseGeneratorTests"/>
/// (40 × 20 m, beiral a 6 m, cumeeira a 8 m; V0 = 30 m/s, categoria III, grupo 3, q no topo = 0,446745 kN/m²), vento a 180°
/// (ao longo da cumeeira, α = 0°): x = min(max(b/3, a/4), 2h) = 10 m, então a água leva EG de x = 40 a 30, FH de 30 a 20
/// e IJ de 20 a 0 (Tabela 7), e a parede lateral A1, A2 e A3 nas mesmas faixas (Tabela 6). Antes, o pano inteiro levava a
/// média, e a terça do vão da ponta ficava com a sucção de IJ e FH misturada à de EG.
/// </summary>
public class WindBandTests
{
    private const double Q = 0.446745;

    private static StructuralModel Shed(bool purlins)
    {
        var m = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 10, 8), P(0, 20, 6), P(0, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 10, 8), P(40, 0, 6)]));
        // Água y = 0 a 10 numa direção, com três terças de 40 m (y = 0, 5 e 10).
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 10, 8), P(0, 10, 8)])
        {
            Distribution = PanelDistribution.OneWay, SpanDirection = new Vector3(0, 1, 0.2),
        });
        m.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 20, 6), P(0, 20, 6)]));
        if (purlins)
        {
            var section = new Section("T", 1e-3, 1e-6, 1e-6, 1e-6);
            var steel = new Material("A", 200e6, 77, 77e6);
            for (var i = 0; i < 3; i++)
            {
                var (y, z) = (5.0 * i, 6 + 0.2 * 5 * i);
                var a = m.AddNode(10 + 2 * i, 0, y, z);
                var b = m.AddNode(11 + 2 * i, 40, y, z);
                m.AddMember(new Member(1 + i, a, b, section, steel));
            }
        }
        return m;
    }

    private static LoadCase Along(StructuralModel m) =>
        WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0]).Cases.Single(c => c.Direction == 180).Case;

    [Fact]
    public void Roof_and_side_wall_carry_the_zone_steps()
    {
        var load = Along(Shed(false));
        var roof = Nbr6123.Edition2023.Coefficients.TwoSlopeRoof(6, 20, 40, Math.Atan(0.2) * 180 / Math.PI);
        var water = load.PanelLoads.Single(l => l.Panel == 5);
        Assert.NotNull(water.Bands);
        // Normal da água para cima (contorno anti-horário visto de cima): sucção = valor positivo na normal.
        Assert.Equal(-roof.Ce["0:EG"] * Q, water.At(-35), 4);
        Assert.Equal(-roof.Ce["0:FH"] * Q, water.At(-25), 4);
        Assert.Equal(-roof.Ce["0:IJ"] * Q, water.At(-5), 4);
        // A média continua a do pano (a resultante não muda).
        Assert.Equal(-(10 * roof.Ce["0:EG"] + 10 * roof.Ce["0:FH"] + 20 * roof.Ce["0:IJ"]) / 40 * Q, water.Value, 4);

        var walls = Nbr6123.Edition2023.Coefficients.Walls(6, 20, 40);
        var side = load.PanelLoads.Single(l => l.Panel == 1);
        Assert.NotNull(side.Bands);
        Assert.Equal(walls.A1B1 / walls.A2B2, side.At(-35) / side.At(-25), 3);
        // O oitão de barlavento é uma faixa só.
        Assert.Null(load.PanelLoads.Single(l => l.Panel == 4).Bands);
    }

    [Fact]
    public void Purlin_of_the_end_bay_gets_the_edge_suction()
    {
        var m = Shed(true);
        var load = Along(m);
        var water = load.PanelLoads.Single(l => l.Panel == 5);
        var panel = m.FindLoadPanel(5)!;
        var result = PanelLoadDistribution.Distribute(m, panel, water);
        // Intensidade (kN/m, na normal) da terça do meio, cuja faixa é 5 m ao longo da água (5·√1,04 m).
        double At(double x) => result.Loads.Where(l => l.Member.Id == 2 && l.StartPosition <= x && (l.EndPosition ?? 40) >= x)
            .Aggregate(Vector3.Zero, (sum, l) => sum + Unit(l.Direction) * l.StartValue).Length;
        var strip = 5 * Math.Sqrt(1.04);
        var roof = Nbr6123.Edition2023.Coefficients.TwoSlopeRoof(6, 20, 40, Math.Atan(0.2) * 180 / Math.PI);
        Assert.Equal(Math.Abs(roof.Ce["0:EG"]) * Q * strip, At(35), 2);
        Assert.Equal(Math.Abs(roof.Ce["0:IJ"]) * Q * strip, At(5), 2);
        Assert.True(At(35) > 1.2 * Math.Abs(water.Value) * strip);

        // A força total nas barras é a mesma da carga uniforme do pano (mesma média).
        var uniform = PanelLoadDistribution.Distribute(m, panel, water with { Bands = null });
        Assert.Equal(Force(uniform).X, Force(result).X, 3);
        Assert.Equal(Force(uniform).Y, Force(result).Y, 3);
        Assert.Equal(Force(uniform).Z, Force(result).Z, 3);
        Assert.Equal(uniform.Unassigned, result.Unassigned, 3);
    }

    private static Vector3 Force(PanelDistributionResult r) => r.Loads.Aggregate(Vector3.Zero, (sum, l) =>
        sum + Unit(l.Direction) * ((l.StartValue + l.EndValue) / 2 * ((l.EndPosition ?? l.Member.Length) - l.StartPosition)));

    private static Vector3 Unit(LoadDirection d) => d switch
    {
        LoadDirection.GlobalX => new Vector3(1, 0, 0),
        LoadDirection.GlobalY => new Vector3(0, 1, 0),
        _ => new Vector3(0, 0, 1),
    };
}
