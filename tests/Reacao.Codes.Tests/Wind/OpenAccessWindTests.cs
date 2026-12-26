using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Pressões por zona de dois galpões de acesso aberto. As fontes usam a NBR 6123:1988, e o gerador roda com a de 2023.
/// Diferenças aceitas e a causa de cada uma: seção "Segunda rodada de projetos de acesso aberto" de docs/validacao.md.
/// </summary>
public class OpenAccessWindTests
{
    // Naves de duas águas lado a lado, cumeeiras em X, um pano por módulo de cada parede e de cada água.
    private static StructuralModel Shed(double[] eaves, double rise, double length, double height, double bay)
    {
        var m = new StructuralModel();
        var id = 0;
        void Panel(params Vector3[] o) => m.SetLoadPanel(new LoadPanel(++id, o));
        void Strip(double a, double b, double y0, double z0, double y1, double z1) =>
            Panel(new(a, y0, z0), new(b, y0, z0), new(b, y1, z1), new(a, y1, z1));
        for (var x = 0.0; x < length - 1e-9; x += bay)
        {
            Strip(x, x + bay, eaves[0], 0, eaves[0], height);
            Strip(x, x + bay, eaves[^1], height, eaves[^1], 0);
            for (var i = 0; i + 1 < eaves.Length; i++)
            {
                var ridge = (eaves[i] + eaves[i + 1]) / 2;
                Strip(x, x + bay, eaves[i], height, ridge, height + rise);
                Strip(x, x + bay, ridge, height + rise, eaves[i + 1], height);
            }
        }

        foreach (var x in new[] { 0, length })
        {
            var gable = new List<Vector3> { new(x, eaves[0], 0), new(x, eaves[0], height) };
            for (var i = 0; i + 1 < eaves.Length; i++)
                gable.AddRange([new(x, (eaves[i] + eaves[i + 1]) / 2, height + rise), new(x, eaves[i + 1], height)]);
            gable.Add(new(x, eaves[^1], 0));
            Panel([.. gable]);
        }

        return m;
    }

    private static WindGeneration Generate(StructuralModel m, double v0, TerrainCategory category, double cpi) =>
        WindCaseGenerator.Generate(m, Nbr6123.Edition2023, v0, 1, category, BuildingClass.B, 3, [cpi]);

    // Ce de cada pano de um tipo, na ordem dos panos ao longo da nave.
    private static double[] Ce(WindGeneration g, double direction, bool roof) =>
        [.. g.Memorial!.Panels.Where(p => p.Direction == direction && p.Kind.StartsWith("telhado") == roof).OrderBy(p => p.Panel).Select(p => p.Ce)];

    /// <summary>
    /// "Projeto de um galpão temporário em aço com 40 metros de vão livre", projeto de graduação, UFRJ, 2012
    /// (pantheon.ufrj.br/handle/11422/9654), tabelas 3.1 e 3.2: 40 x 80 m, pé-direito 4 m, águas a 18°, V0 = 33 m/s, Cat. I.
    /// </summary>
    [Fact]
    public void Galpao_de_40_metros_todas_as_zonas()
    {
        var g = Generate(Shed([0, 40], 20 * Math.Tan(18 * Math.PI / 180), 80, 4, 8), 33, TerrainCategory.I, 0.6);
        // 0° (ao longo da nave): três faixas, com os dois lados iguais. Os panos 41 e 42 são os oitões.
        double[] walls = Ce(g, 0, false), roof = Ce(g, 0, true);
        foreach (var (band, wall, water) in new[] { (0..1, -0.8, -0.74), (1..5, -0.4, -0.6), (5..10, -0.2, -0.2) })
        {
            Assert.All(walls[(2 * band.Start.Value)..(2 * band.End.Value)], v => Assert.Equal(wall, v, 0.001));
            Assert.All(roof[(2 * band.Start.Value)..(2 * band.End.Value)], v => Assert.Equal(water, v, 0.001));
        }

        // 90°: barlavento e sotavento.
        (walls, roof) = (Ce(g, 90, false)[..20], Ce(g, 90, true));
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(i % 2 == 0 ? 0.7 : -0.5, walls[i], 0.001);
            Assert.Equal(i % 2 == 0 ? -0.64 : -0.4, roof[i], 0.001);
        }

        // q: a fonte lê S2 = 1,12 na linha de 15 m, para 10,5 m de altura, e usa 0,839 kN/m² em tudo, 5 % acima no telhado.
        Assert.Equal(0.839, 0.613e-3 * Math.Pow(33 * 1.12, 2), 0.002);
        Assert.Equal(0.795, g.Memorial!.Panels.First(p => p.Kind == "telhado").Q, 0.001);
    }

    /// <summary>
    /// E. C. Gomes, monografia de especialização, UFMG, 2017 (repositorio.ufmg.br): duas naves de 16 x 42 m, 9,8 m de pé-direito,
    /// cumeeiras a 11,8 m, V0 = 32 m/s, Cat. III. Vento transversal: águas −0,9; −0,6; −0,4 e −0,3.
    /// </summary>
    [Fact]
    public void Galpao_de_duas_naves_com_vento_transversal()
    {
        var g = Generate(Shed([0, 16, 32], 2, 42, 9.8, 6), 32, TerrainCategory.III, 0);
        var (walls, roof) = (Ce(g, 90, false), Ce(g, 90, true));
        Assert.Equal([0.7, -0.4], walls[..2].Select(v => Math.Round(v, 3)));
        // 3ª água: −0,6 e não −0,4 por decisão da ADR 0120 (20), a favor da segurança, depois do túnel virtual.
        Assert.Equal([-0.939, -0.6, -0.6, -0.44], roof[..4].Select(v => Math.Round(v, 3)));
    }
}
