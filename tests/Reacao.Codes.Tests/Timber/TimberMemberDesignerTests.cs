using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Codes.Timber;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Timber;

/// <summary>
/// Barras de madeira pela ABNT NBR 7190-1:2022. Cálculos à mão com as expressões dos itens citados (k_mod 5.8.4,
/// γ_w 5.8.5, compressão 6.3.3, esbeltez 6.5.3 e 6.5.4, estabilidade 6.5.5, flexão 6.3.4, cisalhamento 6.4.2,
/// estabilidade lateral 6.5.6) e β_M conferido com a Tabela 8 da norma.
/// </summary>
public class TimberMemberDesignerTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static Section Rectangle(double b, double h) => new($"{b}x{h}", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.0);

    private static MemberCheckResult Check(TimberClass timber, Section section, double length, params SectionForces[] stations)
    {
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, length, 0, 0), section, timber.ToCoreMaterial(timber.E0Mean / 16)));
        return Assert.Single(new TimberMemberDesigner().Check(model, new Forces(stations)));
    }

    [Theory]
    [InlineData(1, 6.0)]
    [InlineData(2, 8.8)]
    [InlineData(3, 12.3)]
    [InlineData(4, 15.9)]
    [InlineData(10, 37.6)]
    [InlineData(20, 74.0)]
    public void Beta_M_reproduz_a_Tabela_8(double ratio, double table) =>
        Assert.Equal(table, Nbr7190.BetaM(ratio, 1), 0);

    [Fact]
    public void Resistencias_de_calculo_das_classes()
    {
        // D30, longa duração, umidade 1: k_mod = 0,70; f_c0,d = 0,7·30/1,4 = 15 MPa; f_v0,d = 0,7·5/1,8; E_0,05 = 0,7·12 000.
        var d = Nbr7190.Strengths(TimberClasses.D30, TimberLoadClass.Long, 1, TimberProduct.Solid);
        Assert.Equal(15_000, d.Fc0d, 6);
        Assert.Equal(15_000, d.Ft0d, 6);
        Assert.Equal(15_000, d.Fmd, 6);
        Assert.Equal(0.7 * 5_000 / 1.8, d.Fvd, 6);
        Assert.Equal(8_400_000, d.E005, 6);

        // C24 (Tabela 3), média duração, umidade 2, MLC sem emendas (k_mod3 = 1): k_mod = 0,8·0,9 = 0,72.
        var c = Nbr7190.Strengths(TimberClasses.C24, TimberLoadClass.Medium, 2, TimberProduct.Glued, 1);
        Assert.Equal(0.72, c.Kmod, 12);
        Assert.Equal(0.72 * 14_000 / 1.4, c.Ft0d, 6);
        Assert.Equal(0.72 * 24_000 / 1.4, c.Fmd, 6);
        Assert.Equal(7_400_000, c.E005, 6);
        Assert.Equal(0.1, c.BetaC);

        // MLC com emendas dentadas (6.7.4.9): k_mod3 = 0,95 nas resistências, não no E_0,ef de 5.8.7.
        var joined = Nbr7190.Strengths(TimberClasses.C24, TimberLoadClass.Medium, 2, TimberProduct.Glued);
        Assert.Equal(0.95 * c.Fmd, joined.Fmd, 6);
        Assert.Equal(0.95 * c.Fvd, joined.Fvd, 6);
        Assert.Equal(c.E0ef, joined.E0ef, 6);
    }

    /// <summary>
    /// NBR 7190-1:2022, 9.3: peça tracionada com L_0 até 50 vezes a dimensão transversal. 6 × 12 cm: 3,00 m é o limite.
    /// </summary>
    [Theory]
    [InlineData(2.99, true)]
    [InlineData(3.6, false)]
    public void Peca_tracionada_tem_esbeltez_maxima(double length, bool ok)
    {
        var r = Check(TimberClasses.C40, Rectangle(0.06, 0.12), length, new(0, 10, 0, 0, 0, 0, 0), new(length, 10, 0, 0, 0, 0, 0));
        var c = r.Checks.Single(x => x.Id == "nbr7190.esbeltez-tracao");
        Assert.Equal(length / (50 * 0.06), c.Utilization, 1e-9);
        Assert.Equal(ok, c.Utilization <= 1);
    }

    [Fact]
    public void Viga_a_flexao_com_tracao_residual_nao_e_peca_tracionada()
    {
        var r = Check(TimberClasses.C40, Rectangle(0.06, 0.12), 4, new(0, 1e-6, 0, 1, 0, 0, 0), new(2, 1e-6, 0, 0, 0, 1, 0));
        Assert.DoesNotContain(r.Checks, x => x.Id == "nbr7190.esbeltez-tracao");
    }

    /// <summary>NBR 7190-1:2022, 9.2.1: 50 cm² e 5 cm na peça principal, 18 cm² e 2,5 cm na secundária.</summary>
    [Theory]
    [InlineData(0.05, 0.10, MemberRole.Beam, false)]
    [InlineData(0.04, 0.15, MemberRole.Beam, true)]
    [InlineData(0.06, 0.08, MemberRole.Beam, true)]
    [InlineData(0.04, 0.05, MemberRole.Purlin, false)]
    [InlineData(0.02, 0.10, MemberRole.Purlin, true)]
    public void Secao_abaixo_do_minimo_sai_com_pendencia(double b, double h, MemberRole role, bool note)
    {
        var model = new StructuralModel();
        // Até 70 cm a peça não leva a força de 1 kN de obra (10.2.1), que reprovaria a de 2 × 10 cm.
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0.6, 0, 0), Rectangle(b, h), TimberClasses.C40.ToCoreMaterial(TimberClasses.C40.E0Mean / 16))
        {
            Design = new MemberDesign { Role = role },
        });
        var r = Assert.Single(new TimberMemberDesigner().Check(model, new Forces([new(0, 0, 0, 0.1, 0, 0, 0), new(0.6, 0, 0, 0.1, 0, 0.05, 0)])));
        Assert.Equal(note, r.Pending().Any(n => n.Id == "MADEIRA_SECAO_MINIMA"));
    }

    [Fact]
    public void Pilar_de_D30_comprimido_com_estabilidade()
    {
        // 15 × 15 cm, L = 3 m, N_d = 100 kN. λ = 3/(0,15/√12) = 69,28; λ_rel = (λ/π)·√(30/8 400) = 1,318;
        // k = 0,5·[1 + 0,2·(λ_rel − 0,3) + λ_rel²]; k_c = 1/(k + √(k² − λ_rel²)) = 0,471.
        var r = Check(TimberClasses.D30, Rectangle(0.15, 0.15), 3, new(0, -100, 0, 0, 0, 0, 0), new(3, -100, 0, 0, 0, 0, 0));
        var lambdaRel = 3 / (0.15 / Math.Sqrt(12)) / Math.PI * Math.Sqrt(30.0 / 8_400);
        var k = 0.5 * (1 + 0.2 * (lambdaRel - 0.3) + lambdaRel * lambdaRel);
        var kc = 1 / (k + Math.Sqrt(k * k - lambdaRel * lambdaRel));
        Assert.Equal(1.318, lambdaRel, 3);
        Assert.Equal(0.471, kc, 3);
        var sigma = 100 / 0.0225;
        Assert.Equal(sigma / 15_000, r.Checks.Single(c => c.Id == "nbr7190.compressao").Utilization, 9);
        Assert.Equal(sigma / (kc * 15_000), r.Checks.Single(c => c.Id == "nbr7190.estabilidade").Utilization, 9);
        Assert.Equal(69.28, r.Checks.Single(c => c.Id == "nbr7190.esbeltez").Trail.Value, 2);
    }

    [Fact]
    public void Viga_de_C24_flexao_cisalhamento_e_estabilidade_lateral()
    {
        // 6 × 16 cm, L = 4 m sem travamentos, M_d = 2,5 kN·m e V_d = 5 kN; k_mod = 0,70.
        var r = Check(TimberClasses.C24, Rectangle(0.06, 0.16), 4,
            new(0, 0, 0, 5, 0, 0, 0), new(2, 0, 0, 0, 0, 2.5, 0), new(4, 0, 0, -5, 0, 0, 0));
        var fmd = 0.7 * 24_000 / 1.4;
        var sigma = 2.5 / (0.06 * 0.16 * 0.16 / 6);
        Assert.Equal(sigma / fmd, r.Checks.Single(c => c.Id == "nbr7190.flexao").Utilization, 9);
        Assert.Equal(1.5 * 5 / 0.0096 / (0.7 * 4_000 / 1.8), r.Checks.Single(c => c.Id == "nbr7190.cisalhamento").Utilization, 9);
        // L_1/b = 66,7 > E_0,ef/(β_M·f_m,d): σ_c,d ≤ E_0,ef/((L_1/b)·β_M), com E_0,ef = 0,7·11 000 MPa.
        var limit = 0.7 * 11_000_000 / (4 / 0.06 * Nbr7190.BetaM(0.16, 0.06));
        Assert.True(limit < fmd);
        Assert.Equal(sigma / limit, r.Checks.Single(c => c.Id == "nbr7190.estabilidade.lateral").Utilization, 9);
    }

    [Fact]
    public void Classe_desconhecida_e_secao_nao_macica_voltam_sem_verificar()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 0, 0);
        model.AddMember(new Member(1, a, b, Rectangle(0.1, 0.2), new Material("Ipê", 1e7, 10, 6e5) { Kind = MaterialKind.Timber }));
        model.AddMember(new Member(2, a, b, new Section("I", 0.01, 1e-4, 1e-5, 1e-7), TimberClasses.D40.ToCoreMaterial(9e5)));
        var r = new TimberMemberDesigner().Check(model, new Forces([new(0, -10, 0, 0, 0, 0, 0)]));

        Assert.Contains(r[0].Notes, n => n.Id == "MADEIRA_SEM_CLASSE");
        Assert.Contains(r[1].Notes, n => n.Id == "SECAO_NAO_MACICA");
    }

    private sealed class ByCombination(Dictionary<string, double> moments) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [.. moments.Keys.Select(k => new DesignCombination(k, true))];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new(0, 0, 0, 0, 0, 0, 0), new(1.5, 0, 0, 0, 0, moments[combination], 0), new(3, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>
    /// NBR 7190-1:2022, 5.8.4.1 e Tabela 4: a combinação com o vento principal é de carregamento instantâneo (k_mod1 = 1,10) e
    /// as outras seguem na longa duração (0,70). Viga 6 × 16 de D30 (W = 256 cm³): f_m,d = 0,70·30/1,4 = 15 MPa e
    /// 1,10·30/1,4 = 23,57 MPa. Com 3 kN·m (11,72 MPa), 0,781 e 0,497. Com o vento secundário, ou quando só as
    /// combinações de vento trazem a permanente cheia, tudo fica na longa duração.
    /// </summary>
    [Theory]
    [InlineData(2.0, 3.0, 0.75, 1.4, 1.25, 0.521)] // vento principal: governa 2 kN·m a 0,70 (0,521) sobre 3 a 1,10 (0,497)
    [InlineData(2.0, 4.0, 0.75, 1.4, 1.25, 0.663)] // vento principal governa: 4 kN·m, 15,63/23,57
    [InlineData(2.0, 3.0, 1.50, 0.84, 1.25, 0.781)] // vento secundário
    [InlineData(2.0, 3.0, 0.75, 1.4, 1.00, 0.781)] // sem a permanente cheia fora das combinações de vento
    public void Vento_principal_usa_a_classe_instantanea(double common, double windy, double live, double wind, double dead, double utilization)
    {
        var model = new StructuralModel();
        var d30 = TimberClasses.Find("D30")!;
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), Rectangle(0.06, 0.16), d30.ToCoreMaterial(d30.E0Mean / 16)));
        var g = model.AddLoadCase(new LoadCase("G", false) { Nature = LoadNature.Permanent });
        var q = model.AddLoadCase(new LoadCase("Q", false) { Nature = LoadNature.Variable });
        var w = model.AddLoadCase(new LoadCase("V", false) { Nature = LoadNature.Wind });
        model.AddCombination(new LoadCombination("GQ", [(g, dead), (q, 1.5)]));
        model.AddCombination(new LoadCombination("GQV", [(g, 1.25), (q, live), (w, wind)]));

        var r = Assert.Single(new TimberMemberDesigner().Check(model, new ByCombination(new() { ["GQ"] = common, ["GQV"] = windy })));

        Assert.Equal(utilization, r.Checks.Single(c => c.Id == "nbr7190.flexao").Utilization, 0.001);
    }

    // Madeira criada fora do catálogo: a classe numa palavra do nome vale como a do catálogo.
    [Fact]
    public void Classe_numa_palavra_do_nome_vale_como_a_do_catalogo()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 0, 0);
        model.AddMember(new Member(1, a, b, Rectangle(0.1, 0.2), TimberClasses.D40.ToCoreMaterial(9e5)));
        model.AddMember(new Member(2, a, b, Rectangle(0.1, 0.2), TimberClasses.D40.ToCoreMaterial(9e5) with { Name = "Eucalipto (D40)" }));
        var r = new TimberMemberDesigner().Check(model, new Forces([new(0, -10, 0, 0, 0, 0, 0)]));

        Assert.NotEmpty(r[1].Checks);
        Assert.Equal(r[0].Checks.Select(c => c.Utilization), r[1].Checks.Select(c => c.Utilization));
    }

    // Formato 48: a classe dos dados do material vem antes do nome; se os dois discordam, vale o dado, com aviso.
    [Fact]
    public void Classe_dos_dados_do_material_vem_antes_do_nome()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 0, 0);
        model.AddMember(new Member(1, a, b, Rectangle(0.1, 0.2), TimberClasses.D40.ToCoreMaterial(9e5)));
        model.AddMember(new Member(2, a, b, Rectangle(0.1, 0.2), TimberClasses.D40.ToCoreMaterial(9e5) with { Name = "Madeira da obra", Grade = "D40" }));
        model.AddMember(new Member(3, a, b, Rectangle(0.1, 0.2), TimberClasses.D40.ToCoreMaterial(9e5) with { Name = "Eucalipto D30", Grade = "D40" }));
        var r = new TimberMemberDesigner().Check(model, new Forces([new(0, -10, 0, 0, 0, 0, 0)]));

        Assert.Equal(r[0].Checks.Select(c => c.Utilization), r[1].Checks.Select(c => c.Utilization));
        Assert.Equal(r[0].Checks.Select(c => c.Utilization), r[2].Checks.Select(c => c.Utilization));
        Assert.DoesNotContain(r[1].Notes, n => n.Id == "MADEIRA_CLASSE_DIVERGE");
        Assert.Contains("D30", Assert.Single(r[2].Notes, n => n.Id == "MADEIRA_CLASSE_DIVERGE").Message, StringComparison.Ordinal);
    }

    // f_c0,k dado abaixo do da classe: f_v0,k, E_0 e G não ficam nos da classe (contra a segurança). Vale o menor entre a
    // proporção do f_c0,k e a classe mais forte da família que não passa dele (NBR 7190-1:2022, classes D e C).
    // D40 com 30 MPa: f_v0,k = min(6 · 0,75; 5) = 4,5 MPa e E_0 = min(14 500 · 0,75; 12 000) = 10 875 MPa.
    // C50 (29 MPa) com 23 MPa: E_0 = min(16 000 · 23/29; 12 000 da C30) = 12 000 MPa. Acima da classe, ficam os dela.
    [Fact]
    public void Fck_abaixo_da_classe_reduz_cortante_e_modulo()
    {
        const double MPa = 1000;
        var d40 = TimberMemberDesigner.ClassOf(TimberClasses.D40.ToCoreMaterial(9e5) with { Fck = 30 * MPa })!;
        Assert.Equal((30 * MPa, 4.5 * MPa, 10_875 * MPa), (d40.Fc0k, d40.Fv0k, d40.E0Mean));
        var c50 = TimberMemberDesigner.ClassOf(TimberClasses.C50.ToCoreMaterial(9e5) with { Fck = 23 * MPa })!;
        Assert.Equal(12_000 * MPa, c50.E0Mean, 6);
        Assert.Equal(Math.Min(1000 * MPa * 23 / 29, 800 * MPa), c50.ShearModulus, 6);
        var up = TimberMemberDesigner.ClassOf(TimberClasses.D40.ToCoreMaterial(9e5) with { Fck = 45 * MPa })!;
        Assert.Equal((45 * MPa, 6 * MPa, 14_500 * MPa), (up.Fc0k, up.Fv0k, up.E0Mean));
    }

    [Fact]
    public void Criterio_le_as_classes_e_recusa_valor_invalido()
    {
        var c = TimberCriteria.FromOptions(new Dictionary<string, string> { [TimberCriteriaKeys.LoadClass] = "4", [TimberCriteriaKeys.MoistureClass] = "3", [TimberCriteriaKeys.Glued] = "true" });
        Assert.Equal(new TimberCriteria(TimberLoadClass.Short, 3, TimberProduct.Glued), c);
        Assert.Throws<FormatException>(() => TimberCriteria.FromOptions(new Dictionary<string, string> { [TimberCriteriaKeys.MoistureClass] = "5" }));
    }

    private sealed class ServiceForces(SectionForces[] stations, double deflection) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("QP", false)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;

        public double? Deflection(int memberId, string combination) => combination == "QP" ? deflection : null;
    }

    /// <summary>
    /// Flecha final com fluência (NBR 7190-1:2022, 8.1 e Tabela 20): viga biapoiada D30 6 × 16 cm, 4 m, carga de serviço
    /// 1 kN/m. δ_inst = 5qL⁴/(384·E_0,med·I) (solução fechada, Martha, Análise de Estruturas, 2. ed., 2017, cap. 3);
    /// δ_fin = δ_inst·(1 + 0,6) na classe de umidade 1, contra L/300.
    /// </summary>
    [Fact]
    public void Flecha_final_soma_a_fluencia_da_Tabela_20()
    {
        var section = Rectangle(0.06, 0.16);
        var e = TimberClasses.D30.E0Mean;
        var delta = 5 * 1.0 * Math.Pow(4, 4) / (384 * e * section.InertiaY);
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), section, TimberClasses.D30.ToCoreMaterial(e / 16))
        {
            Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new() { Total = new(Ratio: 300) } },
        });

        var r = Assert.Single(new TimberMemberDesigner().Check(model, new ServiceForces([new(0, 0, 0, 0, 0, 0, 0), new(2, 0, 0, 0, 0, 2, 0), new(4, 0, 0, 0, 0, 0, 0)], delta)));

        var check = r.Checks.Single(c => c.Id == "nbr7190.flecha.final");
        Assert.Equal(delta * 1.6 / (4.0 / 300), check.Utilization, 9);
        Assert.Equal(0.8, Nbr7190.Creep(2));
        Assert.Equal(2.0, Nbr7190.Creep(4));
    }

    /// <summary>
    /// Compressão normal às fibras no apoio (NBR 7190-1:2022, 6.3.3 e 6.2.4): D30, longa duração, umidade 1 (f_c0,d = 15 MPa),
    /// viga 6 × 16 cm com reação de 5 kN na ponta. Força a menos de 7,5 cm da extremidade: α_n = 1, f_c90,d = 3,75 MPa.
    /// Com a' = 10 cm, σ = 5/(0,06·0,10) = 833 kPa; sem a', a nota dá a' mínimo = 5/(0,06·3 750) = 2,2 cm.
    /// </summary>
    [Fact]
    public void Compressao_normal_as_fibras_no_apoio()
    {
        var section = Rectangle(0.06, 0.16);
        SectionForces[] stations = [new(0, 0, 0, 5, 0, 0, 0), new(2, 0, 0, 0, 0, 5, 0), new(4, 0, 0, -5, 0, 0, 0)];
        MemberCheckResult Run(string? bearing)
        {
            var model = new StructuralModel();
            var link = new CriterionLink("Madeira") { Options = bearing is null ? null : new Dictionary<string, string> { [TimberCriteriaKeys.BearingLength] = bearing } };
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), section, TimberClasses.D30.ToCoreMaterial(TimberClasses.D30.E0Mean / 16)) { Criterion = link });
            return Assert.Single(new TimberMemberDesigner().Check(model, new Forces(stations)));
        }

        var r = Run("0.10");
        Assert.Equal(5 / (0.06 * 0.10) / 3_750, r.Checks.Single(c => c.Id == "nbr7190.compressao.normal").Utilization, 9);
        var note = Run(null).Notes.Single(n => n.Id == "MADEIRA_APOIO_MINIMO");
        Assert.Contains("2,2 cm", note.Message.Replace('.', ','));
    }
}
