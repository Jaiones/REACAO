using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Chapa de cisalhamento e chapa de extremidade (roteiro 8.2a, parte 2).</summary>
public class PlateDesignTests
{
    private const double D = 0.0127; // 1/2"

    /// <summary>
    /// Grupo de Pfeil, 8. ed., problema resolvido 3.5.6 (p. 84-85): 6 parafusos de 1/2" em 3 linhas a 60 mm e
    /// 2 colunas a 100 mm, chapa de 12 mm, carga de 30 kN × 1,3 a 200 mm do centro do grupo.
    /// </summary>
    private static ShearPlateConnection Pfeil356() => new(
        1, 1, 1, 2, SupportFace.ColumnFlange,
        new ConnectionPlate(0.012, 0.29, 0.22, "MR250"),
        new BoltGroup(D, "ASTM F3125 A325", 3, 2, 0.060, 0.100, 0.050, 0.040),
        new FilletWeld(0.006, 0.20, 485e3));

    private static CalcStep Step(CalcStep root, string title) => root.Steps.Single(s => s.Title == title);

    [Fact]
    public void Chapa_de_cisalhamento_confere_o_grupo_excentrico_de_Pfeil_3_5_6()
    {
        var root = ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 39);

        // Livro: 1,3·√[(5,0 + 10,2)² + 12,2²] = 25,3 kN no parafuso mais solicitado.
        Assert.Equal(25.3, Step(root, "Força no parafuso mais solicitado").Value, 0.1);

        // Livro: R_d = 2,4·d·t·f_u/1,35 = 2,4 × 1,27 × 1,2 × 40/1,35 = 108 kN.
        var bearing = Step(root, "Pressão de contato na chapa");
        Assert.Equal(2.4 * D * 0.012 * 400e3 / 1.35, bearing.Value, 1e-9);
        Assert.Equal(108, bearing.Value, 0.5);
    }

    /// <summary>
    /// Chapa longa (Tamboli, Handbook of Structural Steel Connection Design and Details, 3. ed., 2017, item 2.4.6, com as
    /// expressões do AISC Manual, 15. ed., parte 10): 4 parafusos de 20 mm A325 numa linha a 75 mm, chapa MR250 de 300 mm
    /// a 200 mm do apoio, V = 60 kN. À mão: braço C' = 2·112,5·0,982 + 2·37,5·0,804 = 281 mm.
    /// </summary>
    [Fact]
    public void Chapa_longa_escoa_antes_do_parafuso_e_nao_flamba()
    {
        static CalcStep Long(double t, double reach, double v = 60, double n = 0) => ShearPlateDesign.Check(new ShearPlateConnection(1, 1, 1, 2, SupportFace.GirderWeb,
            new ConnectionPlate(t, reach + 0.040, 0.300, "MR250"), new BoltGroup(0.020, "ASTM F3125 A325", 4, 1, 0.075, 0, 0.0375, 0.040), new FilletWeld(0.012, 0.300, 485e3)), 0.016, "MR250", v, axial: n);
        const string prefix = "ligacao.chapa-cisalhamento.longa.";

        // Até 89 mm a chapa é a comum.
        Assert.DoesNotContain(Long(0.016, 0.080).All(), s => s.Id.StartsWith(prefix, StringComparison.Ordinal));

        // 10 mm ≤ 20/2 + 1,6: dispensada da espessura máxima.
        Assert.Null(Long(0.010, 0.200).Find(prefix + "espessura"));
        var thick = Long(0.016, 0.200).Find(prefix + "espessura")!;
        var arm = 2 * 0.1125 * Math.Pow(1 - Math.Exp(-3.4), 0.55) + 2 * 0.0375 * Math.Pow(1 - Math.Exp(-3.4 / 3), 0.55);
        var bolt = 0.45 * 830e3 * Math.PI * 0.0001 / 0.9;
        Assert.Equal(bolt * arm, thick.Value, 0.01);
        Assert.Equal(250e3 * 0.016 * 0.09 / 6 / (bolt * arm), thick.Verdict!.Utilization, 1e-3);

        // V_Rd = 0,6·250·300·10/1,1 = 409 kN; sem flambagem M_Rd seria 51,1 kN·m, limitado a menos pela FLT com λ = 200/(10/√12) = 69.
        var buckling = Long(0.010, 0.200).Find(prefix + "flambagem")!;
        var mrd = buckling.Symbols.Single(s => s.Name == "M_Rd").Value;
        Assert.InRange(mrd, 37.5 / 1.1, 51.1);
        Assert.Equal(Math.Pow(60 / 409.09, 2) + Math.Pow(12 / mrd, 2), buckling.Value, 1e-4);
        Assert.True(Long(0.010, 0.200, n: 40).Find(prefix + "flambagem")!.Value > buckling.Value);
        Assert.True(Long(0.010, 0.400).Find(prefix + "flambagem")!.Symbols.Single(s => s.Name == "M_Rd").Value < mrd);

        // Torção: 60·(10 + 16)/2 = 0,78 kN·m contra (136,4 − 20)·10³·0,3·0,01²/2 = 1,745 kN·m.
        var twist = Long(0.010, 0.200).Find(prefix + "torcao")!;
        Assert.Equal(1.7455, twist.Value, 1e-3);
        Assert.Equal(0.78 / 1.7455, twist.Verdict!.Utilization, 1e-3);
    }

    /// <summary>Rasgamento da chapa com V e N juntos (Tamboli, 3. ed., item 2.5.3): soma quadrática dos dois aproveitamentos.</summary>
    [Fact]
    public void Rasgamento_da_chapa_junta_cortante_e_normal()
    {
        var root = ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 100, axial: 80);
        var v = Step(root, "Colapso por rasgamento da chapa").Verdict!.Utilization;
        var n = Step(root, "Colapso por rasgamento da chapa, força normal").Verdict!.Utilization;
        Assert.Equal(Math.Sqrt(v * v + n * n), Step(root, "Colapso por rasgamento da chapa, cortante e normal juntas").Verdict!.Utilization, 1e-9);
    }

    /// <summary>
    /// SCI P358 (2014), chapa de cisalhamento, exemplo 1 (p. 139): 4 parafusos M20 numa linha, p = 70 mm, z = 50 mm,
    /// chapa 290 × 10, alma de 9,5 mm, V = 200 kN; aqui em MR250. A ponta da viga fica a 40 mm do furo (folga de 10 mm),
    /// e o momento empurra o parafuso para ela: ℓ_f = 40 − 11 = 29 mm, não p − d_h = 48 mm (o livro dá 291 kN para o
    /// grupo; com ℓ_f = 29 mm sai 298 kN). Com a altura da viga entra o cisalhamento da alma (Check 4) e, com a solda de
    /// 8 mm, a garganta 5,6 mm passa de 0,5·t_p.
    /// </summary>
    [Fact]
    public void Chapa_de_cisalhamento_confere_a_ponta_da_viga_do_exemplo_1_do_P358()
    {
        var c = new ShearPlateConnection(1, 1, 1, 2, SupportFace.GirderWeb, new ConnectionPlate(0.010, 0.100, 0.290, "MR250"),
            new BoltGroup(0.020, "ISO 4016 classe 8.8", 4, 1, 0.070, 0, 0.040, 0.050), new FilletWeld(0.008, 0.290, 485e3));
        var root = ShearPlateDesign.Check(c, 0.0095, "MR250", 200, beamDepth: 0.4026, supportThickness: 0.0076, supportSteel: "MR250");
        var force = Step(root, "Força no parafuso mais solicitado").Value;
        Assert.Equal(65.85, force, 0.05);
        var web = Step(root, "Pressão de contato na alma da viga");
        Assert.Equal(1.2 * 0.029 * 0.0095 * 400e3 / 1.35, web.Value, 1e-6);
        Assert.Equal(force / web.Value, web.Verdict!.Utilization, 1e-9);
        Assert.InRange(web.Verdict.Utilization, 0.66, 0.68);
        Assert.True(Step(root, "Cisalhamento da alma da viga").Verdict!.Ok);
        Assert.True(Step(root, "Garganta da solda pela espessura da chapa").Verdict!.Ok);
        Assert.NotNull(Step(root, "Cisalhamento local da alma do apoio").Verdict);
        // Solda de 6 mm: garganta 4,2 mm < 5 mm.
        var thin = ShearPlateDesign.Check(new ShearPlateConnection(1, 1, 1, 2, SupportFace.GirderWeb, c.Plate, c.Bolts, new FilletWeld(0.006, 0.290, 485e3)), 0.0095, "MR250", 200);
        Assert.False(Step(thin, "Garganta da solda pela espessura da chapa").Verdict!.Ok);
    }

    [Fact]
    public void Chapa_de_cisalhamento_solda_leva_metade_da_cortante_em_cada_cordao()
    {
        var weld = Step(ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 39), "Solda da chapa no apoio, por cordão");

        // Tabela 9 da NBR 8800: 0,6·(d_w·√2/2·ℓ)·f_w/1,35.
        var rd = 0.6 * Math.Sqrt(0.5) * 0.006 * 0.20 * 485e3 / 1.35;
        Assert.Equal(rd, weld.Value, 1e-6);
        Assert.Equal(19.5 / rd, weld.Verdict!.Utilization, 1e-9);
    }

    /// <summary>
    /// Grupo de Pfeil 3.5.6 (8. ed., p. 84-85, V = 39 kN a 200 mm) com N = 20 kN na viga: forma fechada do método
    /// elástico com N/n somado na direção da viga (Pfeil, item 3.4.2), chapa 220 × 12 à tração (NBR 8800, 6.5.4 e 5.2)
    /// e os cordões com a resultante √(V² + N²)/2.
    /// </summary>
    [Fact]
    public void Chapa_de_cisalhamento_le_a_forca_normal_da_viga()
    {
        var root = ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 39, axial: 20);
        // Σr² = 6·0,05² + 4·0,06² = 0,0294 m²; M = 39·0,2 = 7,8 kN·m; parafuso do canto.
        var fx = 20.0 / 6 + 7.8 * 0.06 / 0.0294;
        var fy = 39.0 / 6 + 7.8 * 0.05 / 0.0294;
        Assert.Equal(Math.Sqrt(fx * fx + fy * fy), Step(root, "Força no parafuso mais solicitado").Value, 1e-6);
        var plate = Step(root, "Chapa à força normal");
        Assert.Equal(20 / plate.Value, plate.Verdict!.Utilization, 1e-9);
        Assert.Equal(0.22 * 0.012 * 250e3 / 1.10, plate.Value, 1e-6); // escoamento da bruta governa
        Assert.NotNull(Step(root, "Alma da viga à força normal, na altura da chapa").Verdict);
        // Blocos na direção da viga (6.5.6): chapa pela borda livre (4 + 10 cm), alma pela ponta da viga (14 + 10 cm); a tração
        // sai pelas bordas da chapa, 2·(5 − 0,814) cm, menor que entre as linhas, 2·(6 − 1,62) cm. Furo de 9/16" + 2 mm.
        double Block(double along, double t) => Math.Min(0.6 * 40 * 2 * (along - 1.5 * 1.62875), 0.6 * 25 * 2 * along) * t / 1.35 + 40 * 2 * 4.185625 * t / 1.35;
        Assert.Equal(Block(14, 1.2), Step(root, "Colapso por rasgamento da chapa, força normal").Value, 1e-6);
        Assert.Equal(Block(24, 0.8), Step(root, "Colapso por rasgamento da alma da viga, força normal").Value, 1e-6);
        // Na chapa, N soma à flexão na seção dos furos.
        CalcStep Bending(CalcStep x) => Step(x, "Flexão da chapa na seção líquida");
        Assert.Equal(20 / ((22 - 3 * 1.62875) * 1.2 * 25 / 1.10),
            Bending(root).Verdict!.Utilization - Bending(ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 39)).Verdict!.Utilization, 1e-9);
        var weld = Step(root, "Solda da chapa no apoio, por cordão");
        Assert.Equal(Math.Sqrt(39 * 39 + 20 * 20) / 2 / weld.Value, weld.Verdict!.Utilization, 1e-9);
        // Sem N, nada de tração na trilha.
        Assert.DoesNotContain(ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 39).Steps, s => s.Title == "Chapa à força normal");
    }

    [Fact]
    public void Chapa_de_cisalhamento_falha_com_a_cortante_grande()
    {
        var root = ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 300);
        Assert.False(root.Verdict!.Ok);
        Assert.True(root.Verdict.Utilization > 1);
    }

    /// <summary>
    /// Solda da alma de Pfeil, 8. ed., problema resolvido 4.6.7 (p. 114-115): VS 850 × 120 na chapa de topo, dois
    /// filetes verticais de 5 mm e 825 mm, E60, V = 250 kN em serviço (× 1,4). Só a parcela da cortante:
    /// τ = 1,4 × 43,3 = 60,6 MPa contra 0,6 × 415/1,35 = 184 MPa.
    /// </summary>
    [Fact]
    public void Chapa_de_extremidade_confere_a_solda_da_alma_de_Pfeil_4_6_7()
    {
        var c = new EndPlateConnection(
            1, 1, 1, 2, SupportFace.ColumnFlange,
            new ConnectionPlate(0.016, 0.35, 0.95, "MR250"),
            new BoltGroup(0.022, "ASTM F3125 A325", 6, 2, 0.150, 0.140, 0.100, 0.050),
            new FilletWeld(0.005, 0.35, 415e3),
            new FilletWeld(0.005, 0.825, 415e3));
        var root = EndPlateDesign.Check(c, 0.008, "MR250", 0.016, "MR250", 350);

        var weld = Step(root, "Solda da alma na chapa, por cordão");
        // O livro arredonda a garganta para 0,7·d_w; a NBR 8800 usa d_w·√2/2 (diferença de 1%).
        Assert.Equal(60.6 / 184, weld.Verdict!.Utilization, 0.005);

        // Parafusos: V/n em corte simples; contato no apoio sem borda: 2,4·d·t·f_u/1,35 por furo.
        var bolt = Step(root, "Parafuso, corte simples");
        Assert.Equal(350.0 / 12 / bolt.Value, bolt.Verdict!.Utilization, 1e-9);
        Assert.Equal(2.4 * 0.022 * 0.016 * 400e3 / 1.35, Step(root, "Pressão de contato no apoio").Value, 1e-9);

        // Borda lateral pela largura: (350 − 140)/2 = 105 mm, abaixo de min(12·t; 150 mm) = 150 mm.
        Assert.True(Step(root, "Distância máxima à borda").Verdict!.Ok);

        // Faixa da chapa por coluna: V/2 na faixa de altura 950 mm.
        var plate = Step(root, "Cisalhamento da chapa, por coluna de parafusos");
        Assert.Equal(175 / plate.Value, plate.Verdict!.Utilization, 1e-9);
        Assert.True(root.Verdict!.Ok);
    }
}
