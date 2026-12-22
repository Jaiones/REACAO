using Reacao.Codes.Timber;

namespace Reacao.Codes.Tests.Timber;

/// <summary>
/// Peças compostas pela NBR 7190-1:2022: viga I e T pregadas pelo método γ (6.7.2), com K da Tabela 17 (7.1.12), e
/// pilar com espaçadores (6.8.2, Tabela 12). Contas à mão com as expressões dos itens, E = 12 GPa em todos os elementos;
/// pregos de 4 mm sem pré-furação, ρ_med = 600 kg/m³: K_ser = 600^1,5·4^0,8/30 = 1 485,1 N/mm, K_u = 990,1 N/mm.
/// </summary>
public class Nbr7190CompositeTests
{
    private const double E = 12e6;
    private static readonly double Ku = Nbr7190Composite.UltimateSlip(Nbr7190Composite.SlipModulus(600, 0.004, SlipConnector.NailWithoutPredrilling));

    [Fact]
    public void Modulo_de_deslizamento_da_Tabela_17()
    {
        Assert.Equal(1_485.09, Nbr7190Composite.SlipModulus(600, 0.004, SlipConnector.NailWithoutPredrilling), 2);
        Assert.Equal(990.06, Ku, 2);
        Assert.Equal(Math.Pow(600, 1.5) * 10 / 23, Nbr7190Composite.SlipModulus(600, 0.010, SlipConnector.Dowel), 6);
        Assert.Equal(0.75 * 0.05 + 0.25 * 0.15, Nbr7190Composite.EffectiveSpacing(0.05, 0.15), 12);
        Assert.Throws<ArgumentOutOfRangeException>(() => Nbr7190Composite.EffectiveSpacing(0.05, 0.25));
    }

    [Fact]
    public void Viga_I_pregada_pelo_metodo_gama()
    {
        // Mesas 12 × 4 cm, alma 4 × 20 cm, pregos a cada 10 cm, L = 5 m. Simétrica: a_2 = 0, a_1 = a_3 = 12 cm;
        // γ = 1/(1 + π²·12e6·0,0048·0,10/(990,06·25)) = 0,30333; (EI)_ef = 838,54 kN·m².
        var flange = new CompositeLayer(E, 0.12, 0.04, 0.10, Ku);
        var beam = Nbr7190Composite.GammaMethod(flange, new CompositeLayer(E, 0.04, 0.20), flange, 5);
        Assert.Equal(0.303326, beam.Gamma[0], 6);
        Assert.Equal(0, beam.Distance[1], 12);
        Assert.Equal(0.12, beam.Distance[0], 12);
        Assert.Equal(838.5415, beam.Stiffness, 4);
        // M = 10 kN·m e V = 8 kN: σ_mesa = 8 071,0 kN/m², σ_alma = 14 310,6 kN/m², τ_2 = 1 072,5 kN/m², F_1 = 2,000 kN.
        var s = beam.MaxStress(10);
        Assert.Equal(8_071.03, s[0], 2);
        Assert.Equal(14_310.56, s[1], 2);
        Assert.Equal(1_072.48, beam.WebShear(8), 2);
        Assert.Equal(2.0002, beam.ConnectorForce(1, 8), 4);
    }

    [Fact]
    public void Viga_T_e_ligacao_rigida()
    {
        // Mesa 30 × 4 cm, alma 6 × 20 cm, L = 4 m: γ_1 = 0,100283, a_2 = 1,0937 cm, (EI)_ef = 688,19 kN·m², τ_2 = 858,39 kN/m² com V = 8 kN.
        var t = Nbr7190Composite.GammaMethod(new CompositeLayer(E, 0.30, 0.04, 0.10, Ku), new CompositeLayer(E, 0.06, 0.20), null, 4);
        Assert.Equal(0.100283, t.Gamma[0], 6);
        Assert.Equal(0.010937, t.Distance[1], 6);
        Assert.Equal(688.193, t.Stiffness, 3);
        Assert.Equal(858.39, t.WebShear(8), 2);
        // Conector rígido (K enorme): γ → 1 e a seção vira maciça, I = 12 × 28³/12 sem vazios na I simétrica.
        var rigid = new CompositeLayer(E, 0.04, 0.04, 0.10, 1e15);
        var solid = Nbr7190Composite.GammaMethod(rigid, new CompositeLayer(E, 0.04, 0.20), rigid, 5);
        Assert.Equal(E * 0.04 * Math.Pow(0.28, 3) / 12, solid.Stiffness, 3);
    }

    [Fact]
    public void Pilar_com_espacadores_pregados()
    {
        // Dois elementos 6 × 16 cm afastados de 6 cm, L = 3 m, L_1 = 60 cm, η = 4 (pregados, longa duração):
        // I_tot = 0,16·(0,18³ − 0,06³)/12, λ = 48,04, λ_1 = √12·0,6/0,06 = 34,64, λ_ef = √(λ² + 4·λ_1²) = 84,31.
        var c = Nbr7190Composite.Spaced(2, 0.06, 0.16, 0.06, 3, 0.6, Nbr7190Composite.Eta(true, "pregado", true));
        Assert.Equal(48.038, c.Lambda, 3);
        Assert.Equal(34.641, c.Lambda1, 3);
        Assert.Equal(84.307, c.Effective, 3);
        Assert.True(c.LocalExempt);
        Assert.Equal(2.5, Nbr7190Composite.Eta(true, "parafusado", false));
        // λ_ef ≥ 60: V_d = N/(60·k_cy); F_v,d = V_d·L_1/a_1.
        Assert.Equal(50 / (60 * 0.4) * 0.6 / 0.06, Nbr7190Composite.SpacerForce(-50, 0.4, 84.3, 0.6, 0.06), 9);
        Assert.Equal(50 * 45 / (3_600 * 0.4) * 0.6 / 0.06, Nbr7190Composite.SpacerForce(-50, 0.4, 45, 0.6, 0.06), 9);
    }
}
