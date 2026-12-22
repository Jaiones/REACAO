using Reacao.Codes.Timber;

namespace Reacao.Codes.Tests.Timber;

/// <summary>
/// Ligações de madeira pela NBR 7190-1:2022 (6.2.5, 6.2.8, 7.1.4, 7.1.7, 7.2, Tabelas 18 e 19). Geometria do nó de
/// tesoura do exemplo de Calil Jr. e Molina (Coberturas em Estruturas de Madeira: Exemplos de Cálculo, PINI, 2010,
/// cap. 2, nós 01 e 06, p. 81 a 83): parafusos de 10 mm em peças de 3 cm. O livro segue a NBR 7190:1997, de modo que
/// só a fórmula de Hankinson, igual nas duas edições, é conferida contra os números dele; os modos de falha de 2022
/// são contas à mão com as expressões das tabelas, para conífera com ρ_k = 350 kg/m³ e parafuso com f_u,k = 400 MPa:
/// f_e0,k = 0,082·(1 − 0,01·10)·350 = 25,83 N/mm² e M_y,k = 0,3·400·10^2,6 = 47 773 N·mm.
/// </summary>
public class Nbr7190ConnectionsTests
{
    private const double D = 0.010;
    private static readonly double Fe0 = Nbr7190Connections.BoltEmbedment(350, D, 0, TimberSpecies.Softwood);
    private static readonly double My = Nbr7190Connections.PinMoment(400e3, D);

    [Fact]
    public void Embutimento_e_momento_do_pino()
    {
        Assert.Equal(25_830, Fe0, 6);
        Assert.Equal(47_772.86e-6, My, 8);
        // A 90° das fibras: k_90 = 1,35 + 0,015·10 = 1,5 na conífera.
        Assert.Equal(25_830 / 1.5, Nbr7190Connections.BoltEmbedment(350, D, Math.PI / 2, TimberSpecies.Softwood), 6);
        Assert.Equal(350, Nbr7190Connections.CharacteristicDensity(420), 9);
        // Prego de 4 mm sem pré-furação: 0,082·350·4^−0,3.
        Assert.Equal(0.082 * 350 * Math.Pow(4, -0.3) * 1000, Nbr7190Connections.NailEmbedment(350, 0.004, false), 6);
    }

    [Fact]
    public void Corte_simples_governa_o_modo_4()
    {
        // t1 = 30 mm, t2 = 60 mm, β = 1. Modos: 7 749; 15 498; 5 265,1; 4 184,4; 6 230,4; 5 713,0 N.
        var r = Nbr7190Connections.SingleShear(Fe0, Fe0, 0.030, 0.060, D, My);
        Assert.Equal(4, r.Mode);
        Assert.Equal(4.1844, r.Value, 4);
        Assert.Equal(new[] { 7.749, 15.498, 5.2651, 4.1844, 6.2304, 5.7130 }, r.Modes.Select(v => Math.Round(v, 4)));
    }

    [Fact]
    public void Corte_duplo_com_a_peca_central_a_90_graus()
    {
        // Mesmas espessuras: modos 7 749; 7 749; 4 184,4; 5 713,0 N (β = 1). Peça central a 90°: f_e90 = 17,22 N/mm²,
        // β = 2/3 e modos 7 749; 5 166; 3 821,9; 5 109,9 N.
        var paralela = Nbr7190Connections.DoubleShear(Fe0, Fe0, 0.030, 0.060, D, My);
        Assert.Equal(3, paralela.Mode);
        Assert.Equal(4.1844, paralela.Value, 4);
        var fe90 = Nbr7190Connections.BoltEmbedment(350, D, Math.PI / 2, TimberSpecies.Softwood);
        var normal = Nbr7190Connections.DoubleShear(Fe0, fe90, 0.030, 0.060, D, My);
        Assert.Equal(3, normal.Mode);
        Assert.Equal(3.8219, normal.Value, 4);
        Assert.Equal(5.166, normal.Modes[1], 4);
    }

    [Fact]
    public void Ligacao_soma_os_pinos_e_limita_o_diametro()
    {
        // 4 parafusos em corte duplo, k_mod1 = 0,7 e k_mod2 = 1: R_d = 0,7·4,1844·2·4/1,4 = 16,74 kN.
        var pin = Nbr7190Connections.DoubleShear(Fe0, Fe0, 0.030, 0.060, D, My);
        var j = Nbr7190Connections.Joint(pin, 2, 4, 0.7, 1.0, 10, D, 0.030);
        Assert.Equal(10 / (0.7 * pin.Value * 2 * 4 / 1.4), j.Value, 9);
        Assert.True(j.Verdict!.Ok);
        // k_mod1 de ação instantânea (1,1) fica limitado a 1 nos conectores de aço (7.1.2).
        Assert.Equal(10 / (pin.Value * 2 * 4 / 1.4), Nbr7190Connections.Joint(pin, 2, 4, 1.1, 1.0, 10, D, 0.030).Value, 9);
        // 10 pinos em linha: n_ef = 8 + 2/3·2 (7.1.7).
        Assert.Equal(8 + 4.0 / 3, Nbr7190Connections.EffectiveCount(10), 12);
        // Parafuso de 16 mm em peça de 3 cm passa de t/2 (7.2 a): ligação não resistente.
        Assert.False(Nbr7190Connections.Joint(pin, 2, 4, 0.7, 1.0, 1, 0.016, 0.030).Verdict!.Ok);
    }

    [Fact]
    public void Hankinson_confere_com_o_no_01_do_livro()
    {
        // Calil Jr. e Molina (2010), nó 01: f_e0,d = 1,60 e f_e90,d = 0,73 kN/cm², θ = 15° → f_eθ,d = 1,49 kN/cm².
        Assert.Equal(1.49, Nbr7190Connections.Hankinson(1.60, 0.73, 15 * Math.PI / 180), 1);
        Assert.Equal(1.60, Nbr7190Connections.Hankinson(1.60, 0.73, 5 * Math.PI / 180), 12);
    }

    [Fact]
    public void Entalhe_do_no_de_apoio()
    {
        // N_d = 30 kN, α = 20°, b = 6 cm, e = 4 cm, f = 20 cm, f_c0,d = 15 MPa, f_v0,d = 1,94 MPa.
        // f_c90,d = 3,75 MPa; f_c20,d = 15·3,75/(15·sen²20° + 3,75·cos²20°); σ = 30·cos 20°/(0,06·0,04); τ = 30·cos 20°/(0,06·0,20).
        var a = 20 * Math.PI / 180;
        var (c, v) = Nbr7190Connections.Notch(30, a, 0.06, 0.04, 0.20, 15_000, 1_940);
        var fca = 15_000 * 3_750 / (15_000 * Math.Pow(Math.Sin(a), 2) + 3_750 * Math.Pow(Math.Cos(a), 2));
        Assert.Equal(30 * Math.Cos(a) / 0.0024 / fca, c.Value, 9);
        Assert.Equal(30 * Math.Cos(a) / 0.012 / 1_940, v.Value, 9);
    }
}
