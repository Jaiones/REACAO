using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Barra com centenas de pedaços de carga (vento repartido pelos panos): a soma por trecho entre cortes tem de dar a
/// mesma resultante e o mesmo momento que cada pedaço somado à parte (estática do trecho à esquerda da seção).
/// </summary>
public sealed class ManyMemberLoadsTests
{
    [Fact]
    public void Summed_pieces_match_each_piece_alone()
    {
        var random = new Random(7);
        var all = new LocalLoadSet();
        var alone = new List<LocalLoadSet>();
        for (var k = 0; k < 60; k++)
        {
            var a = Math.Round(random.NextDouble() * 5, 2);
            var b = Math.Min(6, a + Math.Round(0.05 + random.NextDouble() * 2, 2));
            double[] V() => [random.NextDouble() * 4 - 2, random.NextDouble() * 4 - 2, random.NextDouble() * 4 - 2];
            var (v1, v2, isMoment) = (V(), V(), k % 7 == 0);
            all.AddDistributed(a, b, v1, v2, isMoment);
            var one = new LocalLoadSet();
            one.AddDistributed(a, b, v1, v2, isMoment);
            alone.Add(one);
        }

        all.AddPoint(2.5, [1, 2, 3], isMoment: false);
        foreach (var x in new[] { 0, 0.3, 1.27, 2.5, 3.333, 5.9, 6 })
        {
            var expected = new double[6];
            foreach (var one in alone)
            {
                var r = one.Before(x);
                for (var i = 0; i < 6; i++)
                    expected[i] += r[i];
            }

            if (x > 2.5)
            {
                // Carga concentrada (1, 2, 3) em 2,5 m: momento (0, (x − a)·Fz, −(x − a)·Fy).
                expected[0] += 1; expected[1] += 2; expected[2] += 3;
                expected[4] += (x - 2.5) * 3; expected[5] -= (x - 2.5) * 2;
            }

            var got = all.Before(x);
            for (var i = 0; i < 6; i++)
                Assert.Equal(expected[i], got[i], 9);
        }
    }
}
