using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Comparação com o SCI P398 (Joints in Steel Construction: Moment-Resisting Joints to Eurocode 3, 2013). As diferenças,
/// com a causa, estão em docs/benchmarks.md ("Ligações de momento: SCI P398").
/// </summary>
public sealed class P398ComparisonTests
{
    [Fact]
    public void Chapa_de_extremidade_estendida_do_exemplo_C1_no_momento_resistente_do_P398_nao_passa_no_Reacao()
    {
        // SCI P398, exemplo C.1 (ligação aparafusada com chapa de extremidade, pilar sem enrijecedor, folha 22 de 23):
        // viga 533 × 210 × 92 UKB em pilar 254 × 254 × 107 UKC, chapa 670 × 250 × 25, M24 8.8, gabarito 100, linhas a
        // 40 mm acima da mesa tracionada e a 100 e 190 mm abaixo dela. M_j,Rd = 416 kN·m. Aqui com os perfis W mais
        // próximos (W 530 × 92,0 e W 250 × 101,0) e a malha de elementos finitos: nesse momento a 1ª linha passa de
        // F_t,Rd (o P398 dá 377 kN à linha 1, limitada pelo T-stub; a malha leva 2 × 242 kN). Do lado da segurança.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.0117, 5.5e-4, 2.8e-5, 7e-7) { Profile = new CatalogReference(ProfileCatalogs.Gerdau.Name, d) };
        var node = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), node, Profile("W 250 x 101,0"), steel));
        model.AddMember(new Member(2, node, model.AddNode(2, 6, 0, 3), Profile("W 530 x 92,0"), steel));
        model.AddMember(new Member(4, node, model.AddNode(4, 0, 0, 6), Profile("W 250 x 101,0"), steel));
        var beam = model.Members.First(m => m.Id == 2);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)!.Value;
        var (h, tf, at) = (D(beam, "d"), D(beam, "tf"), D(model.Members.First(m => m.Id == 1), "d") / 2);
        const double tp = 0.025, top = 0.090;
        var layout = new BoltGroup(0.024, "ISO 4016 classe 8.8", 1, 2, 0.090, 0.100, 0.075, 0.050, ThreadsInShearPlane: true);
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, 2, at + tp),
            PlateOperation.Rectangle(2, 0.250, 0.670, tp, "MR250", new PartPlacement(2, at, 0, (h / 2 + top - (0.670 - h / 2 - top)) / 2, PartPlane.YZ)),
        };
        var rows = new[] { h / 2 + 0.040, h / 2 - 0.060, h / 2 - 0.150, -h / 2 + tf + 0.045 };
        ops.AddRange(rows.Select((z, i) => new BoltOperation(3 + i, layout, new PartPlacement(2, at, 0, z, PartPlane.YZ), new[] { 2, -1 })));
        ops.Add(new WeldOperation(7, 2, 2, true, new FilletWeld(0.012, 2 * 0.2093, 485e3)));
        ops.Add(new WeldOperation(8, 2, 2, true, new FilletWeld(0.008, 2 * (h - 2 * tf), 485e3)));
        var g = new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, ops);

        var loads = new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 416, 0)) };
        var checks = ConnectionFem.Check(model, g, ConnectionFem.Analyze(model, g, loads, meshSize: 0.04));

        var first = checks.Where(c => c.Part == 3 && c.Title.EndsWith(": tração")).Max(c => c.Utilization);
        var second = checks.Where(c => c.Part == 4 && c.Title.EndsWith(": tração")).Max(c => c.Utilization);
        Assert.InRange(first, 1.0, 1.4);
        Assert.True(second < first);
    }

    /// <summary>Exemplo C.1 do SCI P398 (folhas 1 a 23) em m, kN e kN/m², com γ = 1 e F_t,Rd = 203 kN como no livro.</summary>
    internal static EndPlateMomentDesign.Joint C1(EndPlateMomentDesign.ColumnSide? column = null) => new(
        Depth: 0.5331, BeamWidth: 0.2093, BeamFlange: 0.0156, BeamWeb: 0.0101, BeamFy: 275e3, BeamMoment: 649,
        PlateWidth: 0.250, PlateThickness: 0.025, PlateFy: 265e3, Extension: 0.090, Below: 0.670 - 0.090 - 0.5331,
        FlangeWeld: 0.012, WebWeld: 0.008, Gauge: 0.100, BoltTension: 203, HeadWidth: 0.03955,
        Rows: new[] { -0.040, 0.060, 0.150, 0.5331 - 0.0156 - 0.045 },
        Column: column ?? new EndPlateMomentDesign.ColumnSide(0.2667, 0.2588, 0.0205, 0.0128, 0.0127, 265e3, Beta: 0),
        GammaM0: 1, GammaM1: 1, CompressionWeld: 0.008);

    [Fact]
    public void Metodo_dos_componentes_reproduz_o_exemplo_C1_do_P398()
    {
        // SCI P398, exemplo C.1, folhas 8 a 23: linhas 377, 320 e 291 kN (folha 19); compressão da alma do pilar 841 kN
        // (folha 20); equilíbrio corta a linha 3 para 144 kN e M_j,Rd = 416 kN·m (folhas 22 e 23). A 4ª linha (junto da
        // mesa comprimida) fica para a cortante. O α da linha 2 sai 7,4 pelas expressões do apêndice G (o livro lê 7,5
        // no gráfico), o que não muda nenhuma linha: ela é limitada pelo grupo do pilar.
        var r = EndPlateMomentDesign.Resistance(C1(), moment: 400);
        Assert.Equal(3, r.RowForces.Count);
        Assert.Equal(377, r.RowForces[0], 1.0);
        Assert.Equal(320, r.RowForces[1], 1.5);
        Assert.Equal(144, r.RowForces[2], 2.0);
        Assert.Equal(841, r.Compression, 2.0);
        Assert.Equal(416, r.Moment, 1.5);
        Assert.True(r.Trail.Verdict!.Ok);
        Assert.False(EndPlateMomentDesign.Resistance(C1(), moment: 430).Trail.Verdict!.Ok);
    }

    [Fact]
    public void Enrijecedor_de_compressao_do_exemplo_C2_tira_o_corte_das_linhas()
    {
        // SCI P398, exemplo C.2 (folhas 3 e 4): enrijecedores de 110 × 15 com chanfro de 15 mm: N_c,Rd = 1595 kN, nenhuma
        // linha é cortada e M_j,Rd = 565·377 + 465·320 + 375·291 = 471 kN·m.
        var column = new EndPlateMomentDesign.ColumnSide(0.2667, 0.2588, 0.0205, 0.0128, 0.0127, 265e3,
            CompressionStiffener: true, StiffenerWidth: 0.110, StiffenerThickness: 0.015, Beta: 0);
        var r = EndPlateMomentDesign.Resistance(C1(column));
        Assert.Equal(291, r.RowForces[2], 1.5);
        Assert.Equal(1254, r.Compression, 2.0); // a mesa da viga (folha 21) passa a governar
        Assert.Equal(471, r.Moment, 2.0);
    }

    [Theory]
    [InlineData(0.34, 0.31, 7.5)] // exemplo C.1, folha 9
    [InlineData(0.31, 0.30, 7.7)] // exemplo C.3, folha 3
    public void Alfa_pelas_expressoes_do_apendice_G_confere_com_o_grafico(double lambda1, double lambda2, double alpha) =>
        Assert.InRange(EndPlateMomentDesign.Alpha(lambda1, lambda2), alpha - 0.3, alpha + 0.3);

    [Fact]
    public void Rigidez_inicial_do_exemplo_C1_pela_tabela_6_11_em_forma_fechada()
    {
        // EN 1993-1-8:2005, 6.3 e Tabela 6.11, com os ℓ_eff de cada linha sozinha tirados do SCI P398, exemplo C.1
        // (folhas 4 a 13): mesa do pilar 210 mm nas três linhas (m = 33,4); chapa 125 mm na linha estendida (m_x = 30,4) e
        // 243 mm nas outras duas (m = 38,6). β = 0 (sem painel), parafuso A_s = 0,75·A_b e L_b = t_p + t_fc + 8 + 0,75·d.
        static double K(double leff, double t, double m) => 0.9 * leff * t * t * t / (m * m * m);
        const double dc = 0.2667 - 2 * (0.0205 + 0.0127), twc = 0.0128, tfc = 0.0205, tp = 0.025, d = 0.024;
        var kb = 1.6 * 0.75 * Math.PI * d * d / 4 / (tp + tfc + 0.008 + 0.75 * d);
        var plate = new[] { K(0.125, tp, 0.0304), K(0.243, tp, 0.0386), K(0.243, tp, 0.0386) };
        var h = new[] { 0.5331 - 0.0078 + 0.040, 0.5331 - 0.0078 - 0.060, 0.5331 - 0.0078 - 0.150 };
        var keff = plate.Select(kp => 1 / (1 / kp + 1 / kb + 1 / K(0.210, tfc, 0.0334) + dc / (0.7 * 0.210 * twc))).ToArray();
        var zeq = keff.Zip(h, (k, z) => k * z * z).Sum() / keff.Zip(h, (k, z) => k * z).Sum();
        var keq = keff.Zip(h, (k, z) => k * z).Sum() / zeq;
        var beffc = 0.0156 + 2 * 0.008 + 5 * (0.0205 + 0.0127) + 2 * tp;
        var expected = 200e6 * zeq * zeq / (1 / keq + dc / (0.7 * beffc * twc));

        var r = EndPlateMomentDesign.Resistance(C1());
        Assert.Equal(expected, r.Stiffness, expected * 0.01);
    }

    [Fact]
    public void Linhas_mostram_o_modo_que_governa_e_a_montagem_do_exemplo_C1_passa()
    {
        // SCI P398, exemplo C.1, folha 19: linha 1 pela chapa estendida (modo 1 do T equivalente da chapa, 377 kN); o
        // memorial nomeia o modo de cada linha. O detalhe do livro (M24, gabarito 100, 40 mm da mesa) cabe nos limites de
        // montagem: 2,7·d = 64,8 mm, e_mín = 30 mm (NBR 8800, Tabela 16) e meia arruela ISO 7089 = 22 mm até o pé da solda.
        var r = EndPlateMomentDesign.Resistance(C1());
        var row1 = Assert.Single(r.Trail.All(), s => s.Id == "ligacao.momento.linha1");
        Assert.Contains("modo", row1.Comment);
        var assembly = Assert.Single(r.Trail.All(), s => s.Id == "ligacao.momento.montagem");
        Assert.All(assembly.Steps, s => Assert.True(s.Verdict!.Ok, s.Title));
        Assert.Equal(0.028, Assert.Single(assembly.Steps, s => s.Id.EndsWith(".arruela")).Value, 1e-9);

        // Gabarito de 60 mm (menor que 2,7·d) e linha a 30 mm da mesa (arruela bate na solda de 12 mm): reprovam.
        var tight = EndPlateMomentDesign.Resistance(C1() with { Gauge = 0.060, Rows = new[] { -0.030, 0.060, 0.150, 0.5331 - 0.0156 - 0.045 } });
        var failed = Assert.Single(tight.Trail.All(), s => s.Id == "ligacao.momento.montagem").Steps.Where(s => !s.Verdict!.Ok).Select(s => s.Id).ToList();
        Assert.Contains("ligacao.momento.montagem.gabarito", failed);
        Assert.Contains("ligacao.momento.montagem.arruela", failed);
        Assert.False(tight.Trail.Verdict!.Ok);
    }

    [Fact]
    public void Normal_acima_de_5_por_cento_soma_ao_momento_e_cortante_vai_nos_parafusos()
    {
        // EN 1993-1-8, 6.2.7.1(2) e (3), em forma fechada sobre o exemplo C.1 (A = 0,00866 m², f_y = 275 MPa, γ = 1:
        // N_pl = 2381 kN). N = 100 kN de tração (4,2%) fica dispensada; N = 300 kN soma N/N_j,Rd, com N_j,Rd = soma das
        // linhas tracionadas antes do corte (377 + 320 + 291 = 988 kN, folha 19). Cortante (Tabela 3.4): 4 linhas,
        // 3 tracionadas, F_v,Rd = 100 kN: V_j,Rd = 2·100·(1 + 3·0,4/1,4) = 371,4 kN.
        var j = C1() with { BoltShear = 100, BeamArea = 0.00866 };
        var free = EndPlateMomentDesign.Resistance(j, 300, axial: 100, shear: 200);
        var step = Assert.Single(free.Trail.All(), s => s.Id == "ligacao.momento.normal");
        Assert.Equal(300 / free.Moment, step.Value, 1e-9);
        var r = EndPlateMomentDesign.Resistance(j, 300, axial: 300, shear: 200);
        Assert.InRange(r.Tension, 985, 992); // 988 com os valores arredondados do livro
        Assert.Equal(300 / r.Moment + 300 / r.Tension, Assert.Single(r.Trail.All(), s => s.Id == "ligacao.momento.normal").Value, 1e-9);
        Assert.Equal(200 * (1 + 3 * 0.4 / 1.4), r.Shear, 1e-6);
        Assert.Equal(200 / r.Shear, Assert.Single(r.Trail.All(), s => s.Id == "ligacao.momento.cortante").Verdict!.Utilization, 1e-9);
    }
}
