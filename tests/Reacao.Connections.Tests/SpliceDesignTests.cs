using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Emenda de VS 450 × 51 (d 450, b_f 200, t_f 9,5, t_w 6,3 mm) pelo método de Pfeil, 8. ed., item 9.4.2 (p. 244-245),
/// em forma fechada: M = 100 kN·m, V = 50 kN.
/// </summary>
public class SpliceDesignTests
{
    private static (StructuralModel Model, SpliceConnection Splice) Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var n1 = model.AddNode(1, 3, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 3), n1, section, steel));
        model.AddMember(new Member(2, n1, model.AddNode(3, 6, 0, 3), section, steel));
        var c = new SpliceConnection(1, 1, 1, 2,
            new ConnectionPlate(0.0095, 0.40, 0.20, "MR250"), new BoltGroup(0.019, "ASTM F3125 A325", 2, 3, 0.110, 0.070, 0.045, 0.040),
            new ConnectionPlate(0.0063, 0.20, 0.22, "MR250"), new BoltGroup(0.019, "ASTM F3125 A325", 3, 1, 0.070, 0, 0.040, 0.040));
        return (model, c);
    }

    private static CalcStep Step(CalcStep root, string title) => root.Steps.Single(s => s.Title == title);

    [Fact]
    public void Emenda_so_entre_barras_alinhadas_de_mesmo_perfil()
    {
        var (model, c) = Model();
        Assert.Null(SpliceDesign.Misaligned(model, c));
        var b = model.GetMember(2);

        StructuralModel With(double z, Section section, double roll)
        {
            var m = new StructuralModel();
            var n1 = m.AddNode(1, 3, 0, 3);
            m.AddMember(new Member(1, m.AddNode(2, 0, 0, 3), n1, section, b.Material));
            m.AddMember(new Member(2, n1, m.AddNode(3, 6, 0, z), section == b.Section ? b.Section : section, b.Material) { RollAngle = roll });
            if (section != b.Section)
            {
                m.ReplaceMember(new Member(1, m.GetNode(2), n1, b.Section, b.Material));
            }

            return m;
        }

        // Barra B subindo 10% (5,7°): não alinhada.
        Assert.Contains("não estão alinhadas", SpliceDesign.Check(With(3.3, b.Section, 0), c, 0, 50, 100).Problem);
        // Alinhada, mas girada de 90° no eixo.
        Assert.Contains("giradas", SpliceDesign.Misaligned(With(3, b.Section, Math.PI / 2), c));
        // Alinhada, perfil diferente.
        var other = new Section("VS 500 x 61", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 500 x 61") };
        Assert.Contains("perfis diferentes", SpliceDesign.Misaligned(With(3, other, 0), c));
    }

    /// <summary>
    /// Tala larga com poucos furos: A_e fica em 0,85·A_g (NBR 8800:2024, 6.5.3). Tala de 12,5 x 400 mm em A572 grau 50 com
    /// 2 parafusos de 19 mm por seção: A_n/A_g = 0,88.
    /// </summary>
    [Fact]
    public void Tala_larga_tem_a_area_efetiva_limitada_a_85_por_cento()
    {
        var steel = ConnectionMaterials.Steel("ASTM A572 Gr 50");
        var r = SpliceDesign.Core(1, 0.6, 0.4, 0.0125, 0.008, steel,
            new ConnectionPlate(0.0125, 0.44, 0.40, "ASTM A572 Gr 50"), new BoltGroup(0.019, "ASTM F3125 A325", 2, 3, 0.150, 0.070, 0.125, 0.040),
            new ConnectionPlate(0.0063, 0.16, 0.51, "ASTM A572 Gr 50"), new BoltGroup(0.019, "ASTM F3125 A325", 4, 1, 0.140, 0, 0.045, 0.040), 0, 100, 300);
        Assert.Equal(0.85 * 0.0125 * 0.40 * steel.Fu / 1.35, Step(r, "Tração na tala da mesa").Value, 6);
    }

    /// <summary>
    /// Pfeil, 8. ed., problema resolvido 9.10.1 (p. 253-255): VS 600 × 95 em MR250, V_d = 168 kN, M_d = 328 kN·m, 8 parafusos
    /// de 16 mm de cada lado em duas talas de 6,3 × 510 mm. O livro confere a flexão das talas com 66,1 kN·m, pelo módulo
    /// plástico bruto (186 kN·m); aqui pelo elástico líquido, como nas outras chapas: 98,8 kN·m.
    /// </summary>
    [Fact]
    public void Talas_da_alma_conferem_a_flexao_e_o_rasgamento_do_problema_9_10_1_de_Pfeil()
    {
        var steel = ConnectionMaterials.Steel("MR250");
        CalcStep Run(double n) => SpliceDesign.Core(1, 0.6, 0.3, 0.0125, 0.008, steel,
            new ConnectionPlate(0.0125, 0.44, 0.30, "MR250"), new BoltGroup(0.022, "ASTM F3125 A325", 2, 3, 0.150, 0.070, 0.075, 0.040),
            new ConnectionPlate(0.0063, 0.26, 0.51, "MR250"), new BoltGroup(0.016, "ASTM F3125 A325", 4, 2, 0.150, 0.070, 0.030, 0.030), n, 168, 328);
        var root = Run(0);
        var moment = 328 * (46 / 6.0) / (37.5 + 46 / 6.0) + 168 * 0.065;
        Assert.Equal(66.1, moment, 0.6);

        // I_n = 2·0,63·[51³/12 − 2·2,0·(22,5² + 7,5²) − 4·2,0³/12] = 11 090 cm⁴; W_n = 434,9 cm³ (furo de 18 + 2 mm).
        var bending = Step(root, "Flexão das talas da alma na seção líquida");
        Assert.Equal(98.84, bending.Value, 0.05);
        Assert.Equal(moment / 98.84, bending.Verdict!.Utilization, 1e-3);

        // A_gv = 48·1,26; A_nv = (48 − 3,5·2,0)·1,26; A_nt = (10 − 1,5·2,0)·1,26 cm²; C_ts = 0,5: escoamento governa.
        var block = Step(root, "Colapso por rasgamento das talas da alma");
        Assert.Equal((0.6 * 25 * 48 + 0.5 * 40 * 7) * 1.26 / 1.35, block.Value, 0.1);

        // N = 100 kN: A_w/A = 46/121 vai às talas e soma na mesma seção, com o bloco puxado para a junta.
        var axial = 100 * 46 / 121.0;
        var pulled = Run(100);
        Assert.Equal(moment / 98.84 + axial / ((51 - 4 * 2.0) * 1.26 * 25 / 1.10), Step(pulled, "Flexão das talas da alma na seção líquida").Verdict!.Utilization, 1e-3);
        var web = Step(pulled, "Colapso por rasgamento da alma da barra, força normal");
        Assert.Equal(axial / web.Value, web.Verdict!.Utilization, 1e-9);
        Assert.DoesNotContain(root.Steps, s => s.Title.EndsWith("força normal", StringComparison.Ordinal));
    }

    [Fact]
    public void Momento_se_reparte_entre_mesas_e_alma()
    {
        var (model, c) = Model();
        var (trail, problem) = SpliceDesign.Check(model, c, 0, 50, 100);
        Assert.Null(problem);

        const double af = 0.2 * 0.0095, aw = (0.45 - 0.019) * 0.0063;
        var mf = 100 * af / (af + aw / 6);
        var flange = mf / (0.45 - 0.0095);
        Assert.Equal(flange, Step(trail!, "Força na tala da mesa").Value, 1e-9);
        var bolt = Step(trail!, "Parafuso da mesa, corte simples");
        Assert.Equal(flange / 6 / bolt.Value, bolt.Verdict!.Utilization, 1e-9);

        // Mesa da barra na seção dos furos (NBR 8800, 5.2.2 e 5.2.3): 2 furos de 19 + 1,5 + 2 mm na largura de 200 mm;
        // min(A_g·f_y/1,10, A_n·f_u/1,35) em MR250.
        var net = (0.2 - 2 * 0.0225) * 0.0095;
        var own = Step(trail!, "Tração na mesa da barra, seção dos furos");
        Assert.Equal(Math.Min(af * 250e3 / 1.10, net * 400e3 / 1.35), own.Value, 1e-6);
        Assert.Equal(flange / own.Value, own.Verdict!.Utilization, 1e-9);

        // Alma: M_w = 100 − M_f + 50·0,04; 3 parafusos a 70 mm, Σr² = 2·0,07².
        var mw = 100 - mf + 50 * 0.04;
        var expected = Math.Sqrt(Math.Pow(mw * 0.07 / (2 * 0.07 * 0.07), 2) + Math.Pow(50.0 / 3, 2));
        Assert.Equal(expected, Step(trail!, "Força no parafuso mais solicitado da alma").Value, 1e-9);
    }

    private sealed class Forces(double weak = 0) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("A", true), new DesignCombination("B", true) };

        // A barra 1 termina no nó da emenda: a última estação vale.
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => new[]
        {
            new SectionForces(0, 0, 0, 0, 0, 0, 0),
            combination == "A" ? new SectionForces(3, 0, 0, 50, 0, 100, weak) : new SectionForces(3, 0, 0, 20, 0, 30, 0),
        };
    }

    [Fact]
    public void Run_verifica_a_emenda_na_combinacao_que_governa()
    {
        var (model, c) = Model();
        model.Connections = new SteelConnection[] { c };
        var r = Assert.Single(ConnectionChecks.Run(model, new Forces()));
        Assert.Null(r.Problem);
        Assert.Equal("A", r.Combination);
        Assert.Equal(SpliceDesign.Check(model, c, 0, 50, 100).Trail!.Verdict, r.Trail!.Verdict);
    }

    [Fact]
    public void Momento_no_eixo_fraco_reprova_a_emenda_em_vez_de_passar_calado()
    {
        // Achado da ponte OpenSees (22/12): a emenda só lê o eixo forte; M_z de 1000 kN·m não mudava o veredito.
        var (model, c) = Model();
        model.Connections = new SteelConnection[] { c };
        var r = Assert.Single(ConnectionChecks.Run(model, new Forces(weak: 30)));
        Assert.False(r.Trail!.Verdict!.Ok);
        Assert.Equal(30, Assert.Single(r.Trail.All(), x => x.Id == "ligacao.momento-eixo-fraco").Value, 1e-9);

        // Abaixo de 5% do momento forte, nada muda.
        var small = Assert.Single(ConnectionChecks.Run(model, new Forces(weak: 4)));
        Assert.DoesNotContain(small.Trail!.All(), x => x.Id == "ligacao.momento-eixo-fraco");
    }

    [Fact]
    public void Emenda_nos_elementos_finitos_passa_o_momento_pelas_talas()
    {
        // Achado da ponte OpenSees (22/12): sem folga na junta, as cascas das duas barras dividiam os nós e o momento
        // passava direto de uma para a outra (parafusos com 0,1 kN, aproveitamento 0,02 contra 2,36 da verificação).
        // Com as pontas cortadas, o momento de 100 kN·m vai pelas talas e os parafusos das mesas trabalham.
        var (model, c) = Model();
        var g = ConnectionTemplates.ToGeneric(model, c);
        var loads = new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 100, 0)) };
        var checks = ConnectionFem.Check(model, g, ConnectionFem.Analyze(model, g, loads, 0.05));
        var bolts = checks.Where(x => x.Title.StartsWith("Parafuso", StringComparison.Ordinal)).Max(x => x.Utilization);
        Assert.True(bolts > 0.5, $"parafusos a {bolts:F2}");
    }
}
