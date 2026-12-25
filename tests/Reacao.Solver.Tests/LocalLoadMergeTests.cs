using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Numa combinação, os casos trazem cargas nos mesmos trechos da barra; guardadas uma a uma, o resultado de um galpão com
/// 1.315 estados passava de 4 GB. Trechos iguais são somados num só e a resultante não muda.
/// </summary>
public class LocalLoadMergeTests
{
    [Fact]
    public void Trechos_iguais_sao_somados_e_a_resultante_nao_muda()
    {
        double[] zero = [0, 0, 0];
        var loads = new LocalLoadSet();
        for (var load = 1; load <= 3; load++) // três casos com os mesmos dois trechos: 0–2 uniforme e 2–6 triangular
        {
            loads.AddDistributed(0, 2, [0, 0, -load], [0, 0, -load], isMoment: false);
            loads.AddDistributed(2, 6, zero, [0, 0, -2 * load], isMoment: false);
        }

        loads.AddDistributed(0, 2, [1, 0, 0], [1, 0, 0], isMoment: true);  // momento não se soma com força
        loads.AddDistributed(0, 3, [0, 1, 0], [0, 1, 0], isMoment: false); // outro trecho

        Assert.Equal(new[] { 0.0, 2, 2, 6, 0, 2, 0, 3 }, loads.Breakpoints);
        // À mão, em x = 6: Fz = −6·2 − 12·4/2 = −36; My = Σ braço·Fz = −12·5 − 24·(4/3) = −92.
        // Fy = 1·3 = 3; Mz = −3·(6 − 1,5) = −13,5; Mx = 1·2 = 2.
        var r = loads.Before(6);
        double[] expected = [0, 3, -36, 2, -92, -13.5];
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(expected[i], r[i], 12);
        }
    }
}
