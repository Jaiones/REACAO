using Reacao.Codes.Nbr;
using Reacao.Codes.Stability;

namespace Reacao.Codes.Tests;

/// <summary>
/// Quinta parte da v0.4, o que exigia análise: faixas finitas para N_dist (NBR 14762, 9.7.3 e C.2), barra composta
/// por análise (NBR 8800, 5.3.6.4), torção com empenamento (5.5.2.3) e ligações mistas (Anexo O). As faixas finitas
/// são conferidas com soluções clássicas (placa apoiada, k = 4; Euler) e com a Tabela 9 da NBR 14762; o resto, com
/// cálculo à mão feito à parte e com a equação diferencial.
/// </summary>
public class StabilityAndConnectionsTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);
    private static readonly ISection W460 = new(0.450, 0.152, 0.0108, 0.0076, 0.404, 66.6e-4, 21370e-8, 634e-8, 21.79e-8, 950e-6, 1096e-6);

    /// <summary>
    /// Maior autovalor da matriz de segunda diferença (2 na diagonal, −1 ao lado): 2 − 2·cos(nπ/(n+1)); e de uma cheia,
    /// J + 3·I (J só de uns): n + 3. Golub e Van Loan, Matrix Computations, 4ª ed., 4.8.
    /// </summary>
    [Fact]
    public void Largest_eigenvalue_matches_the_closed_forms()
    {
        const int n = 25;
        var (tri, full) = (new double[n, n], new double[n, n]);
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                tri[i, j] = i == j ? 2 : Math.Abs(i - j) == 1 ? -1 : 0;
                full[i, j] = i == j ? 4 : 1;
            }

        Assert.Equal(2 - 2 * Math.Cos(n * Math.PI / (n + 1)), FiniteStrip.LargestEigenvalue(tri), 12);
        Assert.Equal(n + 3, FiniteStrip.LargestEigenvalue(full), 11);
        Assert.Equal(-7, FiniteStrip.LargestEigenvalue(new double[,] { { -7 } }), 12);
    }

    /// <summary>
    /// Placa de 100 × 2 mm apoiada nas bordas, meia onda igual à largura: σ_cr = 4·π²·E/(12·(1 − ν²))·(t/b)² =
    /// 289,22 MPa (Timoshenko e Gere, 1961, seção 9.2). Tubo quadrado 100 × 4 (linha média) com 5 m: Euler
    /// π²·E·I/(A·L²) = 131,6 MPa.
    /// </summary>
    [Fact]
    public void FiniteStripClassicalSolutions()
    {
        var plate = FiniteStrip.CriticalStress(StripSection.SupportedPlate(0.1, 0.002), 0.1);
        var theory = 4 * Math.PI * Math.PI * 200e6 / (12 * (1 - 0.09)) * Math.Pow(0.002 / 0.1, 2);
        Assert.InRange(plate / theory, 0.999, 1.002);

        var box = FiniteStrip.CriticalStress(StripSection.RectangularTube(0.1, 0.1, 0.004), 5);
        var euler = Math.PI * Math.PI * 200e6 * (2.0 / 3 * 0.004 * 1e-3) / (1.6e-3 * 25);
        Assert.InRange(box / euler, 0.99, 1.01);
    }

    /// <summary>
    /// U enrijecido 200 × 75 × 20 × 2 mm (linha média): o mínimo local bate com k_ℓ da Tabela 9 da NBR 14762
    /// (η = 0,375 → k_ℓ = 5,60, σ_ℓ = 101,3 MPa) a menos de 2 %, e há um segundo mínimo, distorcional, com meia onda
    /// maior e tensão maior. N_dist alimenta 9.7.3.
    /// </summary>
    [Fact]
    public void LippedChannelSignatureCurve()
    {
        var section = StripSection.LippedChannel(0.2, 0.075, 0.02, 0.002);
        var sig = FiniteStrip.Signature(section, 0.02, 3, points: 40);
        var kl = Nbr14762.LocalCoefficient(LocalBucklingCase.LippedChannelZOrHat, 0.375, 0.1);
        var table = kl * Math.PI * Math.PI * 200e6 / (12 * 0.91) * Math.Pow(0.002 / 0.2, 2);
        Assert.NotNull(sig.Local);
        Assert.InRange(sig.Local!.CriticalStress / table, 0.98, 1.02);
        Assert.NotNull(sig.Distortional);
        Assert.True(sig.Distortional!.HalfWavelength > 2 * sig.Local.HalfWavelength);
        Assert.True(sig.Distortional.CriticalStress > sig.Local.CriticalStress);

        var r = Nbr14762.Distortional(section.Area, sig.DistortionalForce!.Value, Mr250);
        Assert.True(r.Value > 0 && r.Value < section.Area * 250e3 / 1.2);
    }

    /// <summary>
    /// Barra composta por análise (5.3.6.4, Timoshenko e Gere, seção 2.18): presilhas a 0,6 m, perfis a 0,2 m,
    /// I1 = 50 cm⁴, duas chapas 8 × 150 → γ1 = 1,611·10⁻⁴ 1/kN; N_e0 = 1000 kN → N_e = 861,2 kN. Treliçado com
    /// diagonais de 2 cm² a 45° em dois planos → γ1 = 3,536·10⁻⁵ e N_e = 965,9 kN.
    /// </summary>
    [Fact]
    public void BuiltUpByAnalysis()
    {
        var batten = BuiltUpAnalysis.BattenFlexibility(0.6, 0.2, 50e-8, 2 * 0.008 * Math.Pow(0.15, 3) / 12);
        Assert.Equal(1.6111e-4, batten, 8);
        Assert.Equal(861.24, BuiltUpAnalysis.ShearFlexible(1000, batten).Value, 2);
        var lacing = BuiltUpAnalysis.LacingFlexibility(2e-4, Math.PI / 4);
        Assert.Equal(965.85, BuiltUpAnalysis.ShearFlexible(1000, lacing).Value, 2);

        var section = new CompressionSection(30e-4, 2000e-8, 1500e-8, 5e-8, 0);
        var step = BuiltUpAnalysis.ShearFlexible(1000, batten);
        var r = Nbr8800Compression.ResistanceFromNe(section, step.Value, "análise (5.3.6.4)", Mr250, detail: step);
        Assert.Equal(861.24, r.Ne, 2);
        Assert.NotNull(r.Trail.Find("nbr8800.compressao.composta.analise"));
    }

    /// <summary>
    /// Torção com empenamento (Vlasov): as soluções fechadas satisfazem G·J·θ' − E·C_w·θ''' = torção interna em todo o
    /// vão, nos quatro casos; com λ·L grande, o meio vão de garfo com torque concentrado tende a T·L/(4·G·J).
    /// </summary>
    [Theory]
    [InlineData(TorsionLoad.Uniform, WarpingEnds.Free)]
    [InlineData(TorsionLoad.Uniform, WarpingEnds.Fixed)]
    [InlineData(TorsionLoad.Midspan, WarpingEnds.Free)]
    [InlineData(TorsionLoad.Midspan, WarpingEnds.Fixed)]
    public void WarpingTorsionEquilibrium(TorsionLoad load, WarpingEnds ends)
    {
        var gj = 77e6 * W460.J;
        var ecw = 200e6 * W460.Cw;
        var lambda = Math.Sqrt(gj / ecw);
        const double l = 6;
        foreach (var z in new[] { 0.0, 0.7, 1.9, 2.8, 3.4, 4.6, 6.0 })
        {
            var (_, d1, _, d3) = WarpingTorsion.Derivatives(gj, lambda, l, load, 10, ends, z);
            var internalTorque = load == TorsionLoad.Uniform ? 10 * (l / 2 - z) : (z < l / 2 ? 5 : -5);
            Assert.Equal(internalTorque, gj * d1 - ecw * d3, 6);
        }

        var (th0, _, _, _) = WarpingTorsion.Derivatives(gj, lambda, l, load, 10, ends, 0);
        Assert.Equal(0, th0, 12);
    }

    /// <summary>
    /// W 460 × 52 com 6 m e 10 kN·m no meio, garfos: σ_w máxima no meio do vão e τ_t máxima nos apoios; a verificação
    /// de 5.5.2.3 soma as tensões de flexão e cortante.
    /// </summary>
    [Fact]
    public void WarpingStressesAndCheck()
    {
        var r = WarpingTorsion.ISection(W460, Mr250, 6, TorsionLoad.Midspan, 10, WarpingEnds.Free);
        var gj = 77e6 * W460.J;
        var lambda = Math.Sqrt(gj / (200e6 * W460.Cw));
        var (_, _, d2, _) = WarpingTorsion.Derivatives(gj, lambda, 6, TorsionLoad.Midspan, 10, WarpingEnds.Free, 3);
        Assert.Equal(200e6 * W460.Ho * W460.Bf / 4 * Math.Abs(d2), r.WarpingNormal, 3);
        var check = WarpingTorsion.Combined(r, 100e3, 20e3, Mr250);
        Assert.Equal(Math.Max((100e3 + r.WarpingNormal) / (250e3 / 1.1), (20e3 + r.SaintVenantShear + r.WarpingShear) / (0.6 * 250e3 / 1.1)), check.Value, 9);
    }

    /// <summary>
    /// Ligação mista (Anexo O), W 460 × 52, 10 cm² de CA-50 a 5 cm, h_a = 300 mm, A_c = 500 cm², f_ck 25, 16 pinos com
    /// k_r = 100 kN/mm e Q_Rd = 70 kN, L1 = 1,35 m. Chapa de extremidade: k_s = 1,4·10⁶ kN/m, ε_smu = 0,0455,
    /// Δ_us = 9,10 mm, k_cs = 6,447·10⁵ kN/m, s(B) = 1,55 mm, S_i = 110 354 kN·m/rad, M_Rd⁻ = 217,4 kN·m,
    /// θ_u = 21,3 mrad. Cantoneira parafusada (2 linhas de Ø 19): k_i = 1,749·10⁵ kN/m, S_i = 31 322 kN·m/rad,
    /// θ_u = 27,3 mrad, y_LNP = 110 mm. Rotação necessária (Tabela O.2, f_y 250, DL, L/d_t = 22,5): 29,5 mrad.
    /// </summary>
    [Fact]
    public void CompositeConnection()
    {
        var c = new CompositeConnection(W460, Mr250, 10e-4, 500e3, 0.05, 0.3, 0.05, 25e3, 24e6, 16, 100000, 70, 1.35, LowerFlangeConnection.EndPlate);
        var r = Nbr8800CompositeConnection.Resistance(c, moment: 200);
        Assert.Equal(110354, r.InitialStiffness, 0);
        Assert.Equal(217.39, r.Resistance, 2);
        Assert.Equal(0.021309, r.RotationCapacity, 6);
        Assert.True(r.Ok);

        var bolted = Nbr8800CompositeConnection.Resistance(c with
        {
            Lower = LowerFlangeConnection.BoltedAngle,
            Angle = new BoltedAngle(2, 0.019, 0.07, 0.0125, 400e3, 250e3, 825e3, 150, 0.1 * 0.0125 * 2),
        });
        Assert.Equal(31322, bolted.InitialStiffness, 0);
        Assert.Equal(0.027309, bolted.RotationCapacity, 6);
        Assert.Equal(0.10985, bolted.PlasticAxis, 5);

        Assert.Equal(0.0295, Nbr8800CompositeConnection.RequiredRotation(22.5, 250e3, 0.90, RotationLoading.UniformOrCentral, shored: false), 9);
        Assert.Equal(0.0295 * 0.7, Nbr8800CompositeConnection.RequiredRotation(22.5, 250e3, 0.90, RotationLoading.UniformOrCentral, shored: true), 9);
        var check = Nbr8800CompositeConnection.RotationCheck(bolted, 22.5, 0.90, RotationLoading.UniformOrCentral, shored: false, fy: 250e3);
        Assert.True(check.Verdict!.Ok); // 1,10·27,3 = 30,0 ≥ 29,5
        Assert.Throws<ArgumentException>(() => Nbr8800CompositeConnection.Resistance(c with { SlabArea = 0.5 })); // taxa baixa
    }
}
