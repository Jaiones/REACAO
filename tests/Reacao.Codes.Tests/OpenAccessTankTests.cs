using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Tanks;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Codes.Tests;

/// <summary>
/// Reservatório enterrado de acesso aberto refeito no Reação: C. O. Pacheco, "Projeto de uma caixa d'água enterrada",
/// projeto de graduação, UFRJ, 2005 (pantheon.ufrj.br, 11422/9660). Células de 10,20 × 5,20 m com 3,97 m de altura,
/// paredes e fundo de 20 cm, tampa de 12 cm, C20. Placas isoladas (itens 3.1 e 3.2, p. 6 a 24) e armaduras (p. 45).
/// Diferenças aceitas e causas: "Quarta rodada de projetos de acesso aberto" em docs/validacao.md.
/// </summary>
public class OpenAccessTankTests
{
    // Momentos do trabalho pelas tabelas de lajes, kN·m/m (nulo = não dado): apoio e vão na direção horizontal ou longa (x)
    // e na vertical ou curta (y). q0 na borda y = 0 e q1 na oposta; bordas y = 0, x = a, y = b, x = 0: e engastada, a apoiada.
    // Com uma borda longa engastada (eaaa) a tabela dá o momento da curta no centro da placa; o maior fica fora dele, 11 %
    // acima (1,11 também por diferenças finitas na equação da placa). Fora da comparação: os vãos longos da parede com
    // água (tabela 6,08, diferenças finitas 4,9) e do fundo com terra (4,62 e 4,1), em que a tabela é a favor da segurança.
    [Theory]
    [InlineData("parede longa, terra", 10.2, 3.97, 18.83, 0, "eeee", null, null, -14.84, 6.4)]
    [InlineData("parede curta, terra", 5.2, 3.97, 18.83, 0, "eeee", -8.58, 2.02, -12.74, 4.51)]
    [InlineData("parede longa, água", 10.2, 3.97, 33, 0, "aeae", -31.26, null, null, null)]
    [InlineData("parede curta, água", 5.2, 3.97, 33, 0, "aeae", -25.95, 8.32, null, 11.70)]
    [InlineData("tampa, terra", 10.2, 5.2, 6.5, 6.5, "eeee", -10.04, 1.67, -14.65, 6.97)]
    [InlineData("tampa, água", 10.2, 5.2, 6.5, 6.5, "eaaa", null, 2.97, -21.18, 10.21)]
    [InlineData("fundo, terra", 10.2, 5.2, 16.16, 16.16, "eeee", -24.97, null, -36.41, 17.34)]
    [InlineData("fundo, água", 10.2, 5.2, 16.16, 16.16, "eaaa", null, 7.39, -52.65, 25.41)]
    public void Isolated_plates_match_the_published_slab_tables(string name, double a, double b, double q0, double q1, string edges,
        double? xSupport, double? xSpan, double? ySupport, double? ySpan)
    {
        var m = new StructuralModel();
        // As tabelas do trabalho são de placa com ν = 0.
        var material = new Material("C20", 21.28737e6, 0, 21.28737e6 / 2);
        var mesh = PanelMesher.Quadrilateral(m, new(0, 0, 0), new(a, 0, 0), new(a, b, 0), new(0, b, 0),
            (int)Math.Round(a / 0.25), (int)Math.Round(b / 0.25), new PanelProperties(0.20, material) { ThinPlate = true });
        var held = new Dictionary<int, (Node Node, bool Clamped)>();
        for (var e = 0; e < 4; e++)
            foreach (var n in mesh.Edge(e))
                held[n.Id] = (n, edges[e] == 'e' || held.GetValueOrDefault(n.Id).Clamped);
        foreach (var (n, clamped) in held.Values)
            m.AddSupport(clamped ? Support.Fixed(n) : Support.Pinned(n));
        var load = m.AddLoadCase(new LoadCase("q"));
        foreach (var s in mesh.Shells)
            load.Add(new ShellPressure(s, 0) { NodeValues = [.. s.Nodes.Select(n => -(q0 + (q1 - q0) * n.Y / b))] });
        var r = LinearStaticAnalysis.Run(m, load);
        var nodes = mesh.Shells.SelectMany(s => s.Nodes).DistinctBy(n => n.Id).ToList();
        var f = nodes.Select(n => r.ShellAtNode(n.Id)).ToList();

        void Near(double? published, double value, double relative, double absolute)
        {
            if (published is { } p)
                Assert.True(Math.Abs(value - p) <= Math.Max(relative * Math.Abs(p), absolute), $"{name}: {value:0.00} contra {p:0.00} kN·m/m");
        }

        Near(xSupport, f.Min(k => k.Mx), 0.05, 0);
        Near(ySupport, f.Min(k => k.My), 0.05, 0);
        Near(xSpan, f.Max(k => k.Mx), 0.05, 0.5);
        var spanMax = f.Max(k => k.My);
        if (edges == "eaaa")
        {
            // Divisões ímpares: o centro é a média dos nós à mesma distância dele.
            double ToCenter(Node n) => Math.Abs(n.X - a / 2) + Math.Abs(n.Y - b / 2);
            var closest = nodes.Min(ToCenter);
            var middle = nodes.Where(n => ToCenter(n) < closest + 1e-6).Average(n => r.ShellAtNode(n.Id).My);
            Near(ySpan, middle, 0.05, 0.5);
            Assert.Equal(1.11, spanMax / middle, 0.03);
        }
        else
        {
            Near(ySpan, spanMax, 0.05, 0.5);
        }
    }

    [Theory] // M de serviço, h, d e As1 da tabela da p. 45 (γf = 1,4, sem a mínima)
    [InlineData(28.61, 0.20, 0.18, 5.4)]
    [InlineData(42.12, 0.20, 0.18, 8.2)]
    [InlineData(33.36, 0.20, 0.18, 6.4)]
    [InlineData(19.98, 0.20, 0.18, 3.7)]
    [InlineData(16.94, 0.12, 0.10, 6.1)]
    [InlineData(10.21, 0.12, 0.10, 3.5)]
    public void Flexural_steel_matches_and_the_crack_limit_asks_for_more(double moment, double h, double d, double published)
    {
        var c20 = new ConcreteDesignParameters(20);
        Assert.Equal(published, RectangularBeamFlexure.DesignSingly(1, h, d, 1.4 * moment, c20).AsRequired * 1e4, 0.11);
        // O trabalho não verifica a fissuração: com wk ≤ 0,1 mm (estanqueidade, 13.4.2) a armadura é bem maior.
        Assert.True(WaterTankWall.Steel(moment, h, d, 0.010, c20, ultimateMoment: 1.4 * moment).As * 1e4 > 1.5 * published);
    }
}
