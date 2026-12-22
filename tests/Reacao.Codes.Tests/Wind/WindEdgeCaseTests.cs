using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Casos de borda do gerador conferidos à mão pela ABNT NBR 6123:2023: V0 = 30 m/s, S1 = 1, categoria III, S3 = 1
/// (grupo 3, Tabela 4), S2 = b·Fr·(z/10)^p (5.3.3, Tabelas 1 e 2) e q = 0,613·Vk² (4.2).
/// </summary>
public class WindEdgeCaseTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private static double Load(WindCase c, int panel) => c.Case.PanelLoads.Single(l => l.Panel == panel).Value;

    /// <summary>
    /// Platibanda de 1 m em volta de um prisma de 40 × 20 × 6 m com cobertura plana. A platibanda não tem ar interno
    /// atrás: em vez de Ce − Cpi, recebe a força de muro de 7.1 (Tabela 23, no solo, ℓ/ha = 40: Cf = 1,2) com q no topo
    /// (7 m; classe B, S2 = 0,94·0,98·0,7^0,105 = 0,8873, q = 0,4344 kN/m²), no sentido do vento, a de barlavento e a de
    /// sotavento. A altura h das Tabelas 6 e 7 continua a da parede (6 m), e as paredes não mudam com a platibanda.
    /// </summary>
    [Fact]
    public void Platibanda_recebe_forca_de_muro_sem_Cpi()
    {
        StructuralModel Box(bool parapet)
        {
            var m = new StructuralModel();
            m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
            m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
            m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 20, 6), P(0, 20, 0)]));
            m.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 0, 6)]));
            m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 20, 6), P(0, 20, 6)]));
            if (!parapet) return m;
            m.SetLoadPanel(new LoadPanel(6, [P(0, 0, 6), P(40, 0, 6), P(40, 0, 7), P(0, 0, 7)]));      // normal −Y
            m.SetLoadPanel(new LoadPanel(7, [P(0, 20, 6), P(0, 20, 7), P(40, 20, 7), P(40, 20, 6)]));  // normal +Y
            m.SetLoadPanel(new LoadPanel(8, [P(0, 0, 6), P(0, 0, 7), P(0, 20, 7), P(0, 20, 6)]));      // paralela ao vento
            return m;
        }

        WindCase Run(StructuralModel m) =>
            WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [-0.3], directions: [90]).Cases.Single();

        var with = Run(Box(true));
        var without = Run(Box(false));
        var q7 = 0.613 * Math.Pow(30 * 0.94 * 0.98 * Math.Pow(0.7, 0.105), 2) / 1000;
        Assert.Equal(0.4344, q7, 4);
        Assert.Equal(-1.2 * q7, Load(with, 6), 4);   // força +Y = −valor na normal −Y
        Assert.Equal(1.2 * q7, Load(with, 7), 4);
        Assert.DoesNotContain(with.Case.PanelLoads, l => l.Panel == 8);
        foreach (var panel in new[] { 1, 2, 3, 4 })
            Assert.Equal(Load(without, panel), Load(with, panel), 9);
    }

    /// <summary>
    /// Uma água com pé-direito desigual: planta 20 × 10 m, parede baixa de 4 m em y = 10 e alta de 4 + 10·tg 10° =
    /// 5,763 m em y = 0, telhado em duas metades ao longo da inclinação. Classe A (20 m), q no topo com
    /// S2 = 0,94·1,00·0,5763^0,10 = 0,8896: q = 0,4366 kN/m². Tabela 8, θ = 10°: vento a 90° vindo do lado alto,
    /// H e I (metade alta) −1,0 e L e J −0,5; a −90°, vindo do lado baixo, H e I −0,4 e L e J −1,0. Cpi = 0.
    /// </summary>
    [Fact]
    public void Uma_agua_com_pe_direito_desigual()
    {
        var hi = 4 + 10 * Math.Tan(10 * Math.PI / 180);
        var mid = (hi + 4) / 2;
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(20, 0, 0), P(20, 0, hi), P(0, 0, hi)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 10, 0), P(0, 10, 4), P(20, 10, 4), P(20, 10, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, hi), P(0, 10, 4), P(0, 10, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(20, 0, 0), P(20, 10, 0), P(20, 10, 4), P(20, 0, hi)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, hi), P(20, 0, hi), P(20, 5, mid), P(0, 5, mid)]));   // metade alta (H e I)
        m.SetLoadPanel(new LoadPanel(6, [P(0, 5, mid), P(20, 5, mid), P(20, 10, 4), P(0, 10, 4)]));   // metade baixa (L e J)
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0], directions: [90, 270]);
        var q = 0.613 * Math.Pow(30 * 0.94 * Math.Pow(hi / 10, 0.10), 2) / 1000;
        Assert.Equal(0.4366, q, 4);

        // Sucção (positiva para fora, e a normal destes panos aponta para cima).
        var fromHigh = g.Cases.Single(c => c.Direction == 90);
        var fromLow = g.Cases.Single(c => c.Direction == 270);
        Assert.Equal(1.0 * q, Load(fromHigh, 5), 4);
        Assert.Equal(0.5 * q, Load(fromHigh, 6), 4);
        Assert.Equal(0.4 * q, Load(fromLow, 5), 4);
        Assert.Equal(1.0 * q, Load(fromLow, 6), 4);
    }
}
