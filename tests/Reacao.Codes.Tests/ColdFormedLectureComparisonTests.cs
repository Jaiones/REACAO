using Reacao.Codes.Nbr;
using Reacao.Codes.Stability;

namespace Reacao.Codes.Tests;

/// <summary>
/// Perfil formado a frio pela NBR 14762:2010 comparado com o exercício da aula 5 de "Dimensionamento de perfis formados
/// a frio" (calculistadeaco.com.br, 2017): Ue 200 × 75 × 25 × 3,00 em CF26, N = 42 kN e M_x = 800 kN·cm, L_x = 500,
/// L_y = L_z = L_b = 250 cm. A aula tira N_dist e M_dist de faixas finitas (CUFSM); o Reação usa as próprias.
/// Diferenças em docs/validacao.md ("Perfis formados a frio").
/// </summary>
public class ColdFormedLectureComparisonTests
{
    private static readonly SteelGrade Cf26 = new(260e3, 410e3);

    [Fact]
    public void Faixas_finitas_do_Reacao_dao_forcas_distorcionais_um_pouco_abaixo_das_da_aula()
    {
        // Aula: N_dist = 434,37 kN e M_dist = 5573 kN·cm. Linha média sem cantos arredondados: 2,4% e 4% abaixo.
        var sec = StripSection.LippedChannel(0.197, 0.0735, 0.0235, 0.003);
        Assert.InRange(FiniteStrip.DistortionalForce(sec, 0.02, 3.0).Value, 0.95 * 434.37, 434.37);
        Assert.InRange(FiniteStrip.BendingMoments(sec, 0.02, 3.0).Value, 0.95 * 55.73, 55.73);
    }

    [Fact]
    public void Resistencias_conferem_com_a_aula()
    {
        // k_ℓ da Tabela 11 = 5,59; distorcional com N_dist = 434,37: λ_dist = 0,82, N_c,Rd = 214,14 kN. Flexão com
        // M_ℓ = 7503,51, M_e = 2726 e M_dist = 5573 kN·cm: governa a FLT, 1475,56 kN·cm. Interação 0,928.
        Assert.Equal(5.59, Nbr14762.LocalCoefficient(LocalBucklingCase.LippedChannelZOrHat, 75.0 / 200, 25.0 / 200), 0.02);
        Assert.Equal(214.14, Nbr14762.Distortional(11.408e-4, 434.37, Cf26).Value, 214.14 * 0.01);

        var f = Nbr14762Members.Flexure(69.441e-6, 69.441e-6, 75.0351, 27.26, 55.73, Cf26);
        // A aula usa χ_FLT = 0,899; por 9.8.2.2 com λ0 = √(W·f_y/M_e) = 0,814 dá 0,906: o Reação fica 0,7% acima.
        Assert.Equal(14.7556, f.Resistance, 14.7556 * 0.01);
        Assert.Equal(0.928, Nbr14762Members.Combined(-42, 108.80, 8, f.Resistance).Value, 0.005);
    }
}
