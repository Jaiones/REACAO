using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Ancoragem (ABNT NBR 6118:2023, 9.3.2.1, 9.4.2.4 e 9.4.2.5) e lista de ferros, em conta fechada. O ℓb de 38φ para
/// C25 e CA-50 em boa aderência é o valor clássico das tabelas de ancoragem (L. M. Pinheiro, EESC-USP).
/// </summary>
public class DetailingTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void BondStrengthAndBasicLength()
    {
        // fctd = 0,7·2,565/1,4 = 1,2825 MPa; fbd = 2,25·1,2825 = 2,8856 MPa; ℓb = (10/4)·434,78/2,886 = 376,7 mm ≈ 38φ.
        Assert.Equal(2885.6, Anchorage.Fbd(0.010, C25), 1);
        Assert.Equal(0.3767, Anchorage.Basic(0.010, C25), 4);
        Assert.Equal(0.7 * Anchorage.Fbd(0.010, C25), Anchorage.Fbd(0.010, C25, goodBond: false), 9);
        // φ 40: η3 = (132 − 40)/100 = 0,92.
        Assert.Equal(0.92 * Anchorage.Fbd(0.020, C25), Anchorage.Fbd(0.040, C25), 9);
        // CA-60: η1 = 1,00 (Tabela 8.2, 2023) → ℓb maior.
        Assert.True(Anchorage.Basic(0.008, C25, 600_000) > Anchorage.Basic(0.008, C25));
    }

    [Fact]
    public void FiveMillimetreBarUsesCa60Bond()
    {
        // φ 5 é CA-60: η1 = 1,00 (NBR 6118:2023, Tabela 8.2) e fyd = 600/1,15 = 521,7 MPa. fbd = fctd = 1,2825 MPa (9.3.2.1);
        // ℓb = (5/4)·521,7/1,2825 = 508,5 mm (9.4.2.4); traspasse com 100 % das barras, 2·ℓb = 1017 mm (9.5.2.2).
        Assert.Equal(1282.5, Anchorage.Fbd(0.005, C25), 1);
        Assert.Equal(0.5085, Anchorage.Basic(0.005, C25), 4);
        Assert.Equal(1.017, Laps.Tension(0.005, C25, 100, 1, 1), 3);
        // Fissuração (17.3.3.2): φ/(12,5·η1), 2,25 vezes a da mesma barra em CA-50.
        Assert.Equal(2.25 * BeamCracking.Width(0.005, 250_000, 0.01, C25, 2.25).Wk, BeamCracking.Width(0.005, 250_000, 0.01, C25).Wk, 12);
        // φ 6,3 segue CA-50.
        Assert.Equal(Anchorage.Basic(0.0063, C25, 500_000), Anchorage.Basic(0.0063, C25), 12);
    }

    [Fact]
    public void NecessaryLengthRespectsMinimum()
    {
        var lb = Anchorage.Basic(0.016, C25);
        Assert.Equal(0.7 * lb * 0.8, Anchorage.Necessary(0.016, C25, 8e-4, 1e-3, AnchorageEnd.Hook), 12);
        // As,calc muito menor que As,ef: vale ℓb,mín = máx(0,3·ℓb; 10φ; 100 mm) = 0,3·ℓb.
        Assert.Equal(0.3 * lb, Anchorage.Necessary(0.016, C25, 1e-5, 1e-3), 12);
        // 9.4.2.5: 0,7 com 3φ de cobrimento lateral; abaixo disso, 1,0 nas barras dos cantos (4 barras, 2 nos cantos: 4/(2 + 2/0,7)).
        Assert.Equal(0.7, Anchorage.HookAlpha(0.016, 0.048, 4, 2), 12);
        Assert.Equal(1.0, Anchorage.HookAlpha(0.016, 0.035, 2, 2), 12);
        Assert.Equal(4 / (2 + 2 / 0.7), Anchorage.HookAlpha(0.016, 0.035, 4, 2), 12);
    }

    [Fact]
    public void ScheduleSummaryByDiameter()
    {
        // φ 10: 0,6165 kg/m; φ 16: 1,5783 kg/m.
        Assert.Equal(0.6165, BarSchedule.LinearMass(0.010), 4);
        var marks = new[]
        {
            new BarMark("N1", 0.016, 4, 5.0),
            new BarMark("N2", 0.010, 10, 1.5),
            new BarMark("N3", 0.016, 2, 3.0),
        };
        var s = BarSchedule.Summary(marks);
        Assert.Equal(2, s.Count);
        Assert.Equal(0.010, s[0].Diameter);
        Assert.Equal(15, s[0].Length, 12);
        Assert.Equal(26, s[1].Length, 12);
        Assert.Equal(26 * BarSchedule.LinearMass(0.016), s[1].Mass, 9);
        Assert.Equal(marks.Sum(m => m.Mass) / 0.5, BarSchedule.Rate(marks, 0.5), 9);
    }

    [Fact]
    public void LapLengthsFollowTables93And94()
    {
        Assert.Equal(1.2, Laps.Alpha0t(20));
        Assert.Equal(1.6, Laps.Alpha0t(30));
        Assert.Equal(2.0, Laps.Alpha0t(100));
        Assert.Equal(100, Laps.MaxSplicedPercent(ribbed: true));
        Assert.Equal(25, Laps.MaxSplicedPercent(ribbed: false, diameter: 0.020));

        // φ 16, C25, todas as barras emendadas (α0t = 2,0), As,calc = As,ef: ℓ0t = 2·ℓb = 2·0,6027 = 1,205 m.
        var lb = Anchorage.Basic(0.016, C25);
        Assert.Equal(2 * lb, Laps.Tension(0.016, C25, 100, 1e-3, 1e-3), 12);
        // Distância livre de 10 cm > 4φ: soma-se ao traspasse (9.5.2.2.2).
        Assert.Equal(2 * lb + 0.10, Laps.Tension(0.016, C25, 100, 1e-3, 1e-3, clearDistance: 0.10), 12);
        // Comprimido com As,calc pequeno: vale ℓ0c,mín = 0,6·ℓb.
        Assert.Equal(0.6 * lb, Laps.Compression(0.016, C25, 1e-5, 1e-3), 12);
    }
}
