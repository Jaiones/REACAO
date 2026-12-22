using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Redução dos casos de vento sem perder envoltória. A pressão de cada pano é q·(Ce − Cpi), afim no Cpi (NBR 6123:2023,
/// 6.2.2 e 6.3.2): um Cpi intermediário c dá L(c) = w·L(c_max) + (1 − w)·L(c_min), com w = (c − c_min)/(c_max − c_min),
/// então qualquer esforço linear dele fica entre os dos dois extremos. O gerador só emite os extremos.
/// </summary>
public class WindCaseReductionTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private static StructuralModel Prism()
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 20, 6), P(0, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 20, 6), P(0, 20, 6)]));
        return m;
    }

    private static WindGeneration Run(StructuralModel m, double[] cpi, bool eccentric = false) =>
        WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, cpi, eccentric: eccentric);

    private static double[] Vector(WindCase c, StructuralModel m) =>
        m.LoadPanels.OrderBy(p => p.Id).Select(p => c.Case.PanelLoads.Where(l => l.Panel == p.Id).Sum(l => l.Value)).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cpi_intermediario_nao_gera_caso_e_a_envoltoria_se_mantem(bool eccentric)
    {
        var m = Prism();
        var reduced = Run(m, [0.2, 0, -0.1, -0.3], eccentric);
        var sides = eccentric ? 2 : 1;
        Assert.Equal(4 * 2 * sides, reduced.Cases.Count);   // 4 direções × 2 Cpi × lados, contra 4 × 4 × lados
        Assert.Contains(reduced.Warnings, w => w.Contains("nunca governa"));
        Assert.Equal(Run(m, [0.2, -0.3], eccentric).Cases.Select(c => c.Case.Name), reduced.Cases.Select(c => c.Case.Name));

        // Os casos descartados são a média ponderada dos extremos, pano a pano, em cada direção e lado.
        foreach (var c in new[] { 0.0, -0.1 })
        {
            var w = (c + 0.3) / 0.5;
            foreach (var dropped in Run(m, [c], eccentric).Cases)
            {
                var tag = dropped.Case.Name[dropped.Case.Name.IndexOf("Cpi", StringComparison.Ordinal)..].Split(' ').Skip(2).FirstOrDefault() ?? "";
                WindCase Kept(double cpi) => reduced.Cases.Single(k => k.Direction == dropped.Direction && k.Cpi == cpi && (tag == "" || k.Case.Name.EndsWith(tag)));
                var (hi, lo, got) = (Vector(Kept(0.2), m), Vector(Kept(-0.3), m), Vector(dropped, m));
                for (var i = 0; i < got.Length; i++) Assert.Equal(w * hi[i] + (1 - w) * lo[i], got[i], 9);
            }
        }

        // Qualquer esforço linear (pesos de sinal qualquer nos panos): o máximo e o mínimo entre todos saem dos casos mantidos.
        var all = Run(m, [0.2, 0, -0.1, -0.3], eccentric).Cases.Concat(Run(m, [0, -0.1], eccentric).Cases).ToList();
        var random = new Random(7);
        for (var trial = 0; trial < 50; trial++)
        {
            var c = Enumerable.Range(0, 5).Select(_ => random.NextDouble() * 2 - 1).ToArray();
            double Effect(WindCase k) => Vector(k, m).Zip(c, (v, ci) => v * ci).Sum();
            Assert.Equal(all.Max(Effect), reduced.Cases.Max(Effect), 9);
            Assert.Equal(all.Min(Effect), reduced.Cases.Min(Effect), 9);
        }
    }
}
