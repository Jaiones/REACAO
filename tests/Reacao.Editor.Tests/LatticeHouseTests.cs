using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Casa de três panos de laje treliçada biapoiada, de 3, 4 e 5 m, conferida à mão do peso à flecha: viga T de 42 cm por nervura,
/// Md = q·s·ℓ²/8 e a flecha pela integração de M·m/(EI) da biapoiada (carga unitária no meio do vão).
/// </summary>
public sealed class LatticeHouseTests
{
    [Fact]
    public void House_slabs_match_the_hand_calculation_from_weight_to_deflection()
    {
        var c25 = new Material("C25", 24_150_000, 25, 1e7) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        double[] xs = [0, 3, 7, 12], ys = [0, 6];
        static Section R(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        var (col, vig, vig5) = (R(.14, .30), R(.14, .40), R(.14, .50));
        int id = 1; var top = new Node[4, 2];
        for (var i = 0; i < 4; i++) for (var j = 0; j < 2; j++)
        {
            var b = m.AddNode(id++, xs[i], ys[j], 0); top[i, j] = m.AddNode(id++, xs[i], ys[j], 3);
            m.AddSupport(Support.Fixed(b)); m.AddMember(new Member(100 + id, b, top[i, j], col, c25));
        }
        for (var i = 0; i < 4; i++) m.AddMember(new Member(200 + i, top[i, 0], top[i, 1], vig5, c25));
        for (var j = 0; j < 2; j++) for (var i = 0; i < 3; i++) m.AddMember(new Member(210 + 10 * j + i, top[i, j], top[i + 1, j], vig, c25));
        (string P, double H)[] t = [("TB 8L", .13), ("TB 12M", .17), ("TB 16L", .21)];
        var g1 = new LoadCase("PP", true); var g2 = new LoadCase("G2"); var q = new LoadCase("Q");
        for (var i = 0; i < 3; i++)
        {
            m.SetPlate(new Plate(i + 1, [new(xs[i], 0, 3), new(xs[i + 1], 0, 3), new(xs[i + 1], 6, 3), new(xs[i], 6, 3)], t[i].H, c25, 0.5) { Name = $"L{i + 1}",
                System = new SlabSystem(SlabType.Lattice) { Direction = new Vector3(1, 0, 0), RibSpacing = .42, RibWidth = .10, TotalHeight = t[i].H, Topping = .05, Product = t[i].P, PinnedRibs = true, Filler = new[]{"Lajota H8 30x20","Lajota H12 30x20",null}[i] } });
            g2.Add(new PlatePressure(i + 1, -1.5)); q.Add(new PlatePressure(i + 1, -1.5));
        }
        foreach (var c in new[] { g1, g2, q }) m.AddLoadCase(c);
        m.AddCombination(new LoadCombination("ELU", [(g1, 1.4), (g2, 1.4), (q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g1, 1), (g2, 1), (q, .3)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("CF", [(g1, 1), (g2, 1), (q, .4)]) { Kind = CombinationKind.ServiceFrequent });
        var set = SlabChecksTests.Run(m);
        Assert.Contains(set.Messages, x => x.Code == "ENCHIMENTO_PESO");
        var rows = SlabChecks.Ribbed(m, set);
        Assert.Equal([1, 2, 3], rows.Select(r => r.Plate));
        foreach (var r in rows)
        {
            var i = r.Plate - 1;
            var (L, h) = (xs[i + 1] - xs[i], t[i].H);
            // Concreto da capa e da nervura, e a lajota cerâmica de 7,5 kN/m³ no volume que sobra (32 cm por nervura).
            var self = 25 * (.05 + .1 * (h - .05) / .42) + (i < 2 ? 7.5 * .32 * (h - .05) / .42 : 0);
            Assert.Equal(1, r.MdPositive / (1.4 * (self + 3) * .42 * L * L / 8), 0.01);
            Assert.InRange(r.Vd / (1.4 * (self + 3) * .42 * L / 2), 0.90, 1.0); // a carga junto do apoio vai direto à viga
            Assert.InRange(r.AsPositive / (r.MdPositive / (.95 * r.D * 434783)), 0.95, 1.05); // mesa comprimida: z perto de 0,95·d

            var ma = (self + 1.5 + .3 * 1.5) * .42 * L * L / 8;
            var (elastic, cracked) = (0.0, 0.0);
            for (var k = 0; k < 400; k++)
            {
                var x = (k + .5) / 400;
                var (moment, unit) = (4 * x * (1 - x) * ma, Math.Min(x, 1 - x));
                var ei = BeamDeflection.TeeStiffness(.42, .05, .1, h, r.D, r.AsPositive, moment, new ConcreteDesignParameters(25), 24_150_000, flangeCompressed: true);
                (elastic, cracked) = (elastic + moment * unit, cracked + moment * unit * 24_150_000 * ei.Ic / ei.EI);
            }

            Assert.Equal(1, r.Service!.StiffnessFactor / (cracked / elastic), 0.04); // a grelha recebe a carga a cada 50 cm: momento um pouco abaixo da parábola
            Assert.Equal(i == 2, r.Pending!.Any(p => p.Code == "ENCHIMENTO_SEM_PESO")); // só na laje sem o enchimento escolhido
        }
    }
}
