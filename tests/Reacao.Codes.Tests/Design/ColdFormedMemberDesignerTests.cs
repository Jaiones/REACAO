using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;
using CompositeConnection = Reacao.Catalogs.Profiles.CompositeConnection;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Fachada pela NBR 14762:2010 para o U enrijecido (roteiro 4.1a). A fachada só monta os dados e chama as funções da
/// norma, que têm testes próprios (ColdFormedAndLocalForcesTests e seguintes); aqui se confere que o aproveitamento é o
/// da função chamada direto com as cotas do catálogo. Esforços de terça biapoiada de 6 m: M = qL²/8 e V = qL/2
/// (solução fechada, Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
/// </summary>
public class ColdFormedMemberDesignerTests
{
    private static readonly CatalogProfile Ue = ProfileCatalogs.All.SelectMany(c => c.Families)
        .First(f => f.Shape == ProfileShape.ColdFormedLippedChannel).Profiles.MaxBy(p => p["bw"])!;

    private static readonly CodeSteel A572 = new(345e3, 450e3, 200e6, 77e6);

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static CatalogProfile Largest(ProfileShape shape) => ProfileCatalogs.All.SelectMany(c => c.Families)
        .First(f => f.Shape == shape).Profiles.MaxBy(p => p["bw"])!;

    private sealed class Ends(NetSectionData data) : INetSections
    {
        public NetSectionData? At(int member, bool atStart) => data;
    }

    private static StructuralModel Purlin(CatalogProfile? profile = null, Material? material = null)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        model.AddMember(new Member(1, a, b, (profile ?? Ue).ToCoreSection(), material ?? SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] }, Bottom = new() { BracePositions = [2.0, 4.0] } } },
        });
        return model;
    }

    [Fact]
    public void Terca_em_U_enrijecido_verifica_flexao_cortante_e_momento_com_cortante()
    {
        const double q = 0.5;
        var forces = new Forces([new(0, 0, 0, q * 3, 0, 0, 0), new(3, 0, 0, 0, 0, q * 36 / 8, 0), new(6, 0, 0, -q * 3, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(), forces));

        Assert.Equal(SteelDesignCode.Nbr14762, r.Code);
        var ue = (ColdFormedLippedChannelSection)Ue.Section;
        var p = Ue.Properties;
        var flexure = r.Checks.Single(c => c.Id == "nbr14762.flexao.x");
        Assert.Equal(3, flexure.X);
        Assert.True(flexure.Utilization > 0 && flexure.Utilization < 1);
        var shear = r.Checks.Single(c => c.Id == "nbr14762.cortante");
        var vrd = Nbr14762Members.Shear(ue.Bw - 2 * (ue.T + ue.InnerRadius), ue.T, A572).Value;
        Assert.Equal(q * 3 / vrd, shear.Utilization, 9);
        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr14762.momento-cortante"); // M e V não coexistem nas seções dadas
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.True(p.Wx > 0);
    }

    private sealed class ParabolicForces(double q, double span) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [.. Enumerable.Range(0, 7).Select(i => ForcesAt(memberId, combination, i * span / 6)!)];

        public SectionForces? ForcesAt(int memberId, string combination, double x) =>
            new(x, 0, 0, q * (span / 2 - x), 0, q * x * (span - x) / 2, 0);
    }

    [Fact]
    public void C_b_da_terca_sai_do_diagrama_do_trecho_destravado()
    {
        // Biapoiada com carga uniforme e sem travamento: nos quartos M = 3/4, 1 e 3/4 de M_máx, então
        // C_b = 12,5/(2,5 + 3·0,75 + 4 + 3·0,75) = 12,5/11 ≈ 1,14 (9.8.2.2, conta à mão pela fórmula da norma).
        StructuralModel Free(double? cb)
        {
            var model = new StructuralModel();
            var a = model.AddNode(1, 0, 0, 0);
            var b = model.AddNode(2, 6, 0, 0);
            model.AddMember(new Member(1, a, b, Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = cb is null ? null : new() { Cb = cb } },
            });
            return model;
        }
        var forces = new ParabolicForces(0.3, 6);
        double U(StructuralModel model, IDesignForces f) =>
            new SteelMemberDesigner().Check(model, f).Single().Checks.Single(c => c.Id == "nbr14762.flexao.x").Utilization;

        var byDiagram = U(Free(null), forces);
        var stations = new Forces([.. forces.Stations(1, "ELU")]);

        Assert.Equal(U(Free(12.5 / 11), stations), byDiagram, 9);
        Assert.True(byDiagram < U(Free(null), stations));
    }

    [Fact]
    public void Momento_com_cortante_usa_o_M_Rd_sem_flambagem_lateral()
    {
        // 9.8.4 da NBR 14762:2010 usa o M_Rd de 9.8.2.1 (escoamento da seção efetiva): com a FLT governando a flexão, a
        // interação fica abaixo de (M/M_Rd,FLT)² + (V/V_Rd)² (achado da thread de testes no galpão).
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Purlin },
        });
        var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(1, 0, 0, 4, 0, 6, 0), new(3, 0, 0, 0, 0, 8, 0)])));

        var flexure = r.Checks.Single(c => c.Id == "nbr14762.flexao.x").Trail.Verdict!.Utilization;
        var ue = (ColdFormedLippedChannelSection)Ue.Section;
        var vrd = Nbr14762Members.Shear(ue.Bw - 2 * (ue.T + ue.InnerRadius), ue.T, A572).Value;
        var withLateral = Math.Pow(6 * flexure / 8, 2) + Math.Pow(4 / vrd, 2);
        Assert.True(r.Checks.Single(c => c.Id == "nbr14762.momento-cortante").Utilization < withLateral);
    }

    [Fact]
    public void Terca_apoiada_pela_mesa_verifica_a_forca_concentrada_na_alma()
    {
        // Anexo D da NBR 14762:2010, Tabela D.2 (U enrijecido, mesa não conectada, uma mesa carregada, força de
        // extremidade: C = 4,3, C_r = 0,14, C_c = 0,35, C_h = 0,02), conta à mão com c = 50 mm e reação de 3 kN.
        StructuralModel Model(string? bearing, Dictionary<string, string>? extra = null)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] }, Bottom = new() { BracePositions = [2.0, 4.0] } } },
                Criterion = bearing is null ? null : new CriterionLink("terça") { Options = new Dictionary<string, string>(extra ?? []) { [ColdFormedKeys.BearingLength] = bearing } },
            });
            return model;
        }
        var forces = new Forces([new(0, 0, 0, 3, 0, 0, 0), new(3, 0, 0, 0, 0, 4.5, 0), new(6, 0, 0, -3, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Model("0.05"), forces));

        var ue = (ColdFormedLippedChannelSection)Ue.Section;
        var t = ue.T;
        var h = ue.Bw - 2 * (t + ue.InnerRadius);
        var frd = 4.3 * t * t * 345e3 * (1 - 0.14 * Math.Sqrt(ue.InnerRadius / t)) * (1 + 0.35 * Math.Sqrt(0.05 / t)) * (1 - 0.02 * Math.Sqrt(h / t)) / 1.35;
        Assert.Equal(3 / frd, r.Checks.Single(c => c.Id == "nbr14762.enrugamento").Utilization, 9);
        Assert.Contains(r.Notes, n => n.Id == "NBR14762_ENRUGAMENTO_SO_PONTAS");

        // Terça contínua (momento negativo na ponta, apoio interno): a fórmula de extremidade sem a interação com o momento
        // fica contra a segurança, então a força no apoio interno vira pendência.
        var continuous = new Forces([new(0, 0, 0, 3, 0, -2, 0), new(3, 0, 0, 0, 0, 3, 0), new(6, 0, 0, -3, 0, -2, 0)]);
        var inner = Assert.Single(new SteelMemberDesigner().Check(Model("0.05"), continuous));
        Assert.Contains(inner.Notes, n => n.Id == PendingChecks.ColdFormedInteriorCrippling && PendingChecks.IsPending(n));

        // Terça tracionada (escora do contraventamento): sem os furos das pontas, a seção líquida fica pendente (9.6.2).
        var pulled = Assert.Single(new SteelMemberDesigner().Check(Model(null), new Forces([new(0, 40, 0, 0, 0, 0, 0), new(6, 40, 0, 0, 0, 0, 0)])));
        Assert.Contains(pulled.Pending(), n => n.Id == "TRACAO_SEM_FUROS");

        // Com A_n/A_g = 0,8 e C_t = 0,9 no critério: N_t,Rd = min(A·f_y/1,10; A_n·f_u/1,35; C_t·A_n·f_u/1,65), sem pendência.
        var holed = Model("0.05", new() { [TensionKeys.NetRatio] = "0.8", [TensionKeys.Ct] = "0.9" });
        var given = Assert.Single(new SteelMemberDesigner().Check(holed, new Forces([new(0, 10, 0, 0, 0, 0, 0), new(6, 10, 0, 0, 0, 0, 0)])));
        var area = Ue.Properties.Area;
        var ntrd = Math.Min(area * 345e3 / 1.10, Math.Min(0.8 * area * 450e3 / 1.35, 0.9 * 0.8 * area * 450e3 / 1.65));
        Assert.Equal(10 / ntrd, given.Checks.Single(x => x.Id == "nbr14762.tracao").Utilization, 9);
        Assert.DoesNotContain(given.Notes, n => n.Id == "TRACAO_SEM_FUROS");

        // Ligação das pontas no modelo (chapa de apoio da terça, dois parafusos de 12 mm na alma, a 60 mm, numa seção só):
        // A_n = 0,9·(A − 2·d_f·t) e C_t = 2,5·d/g da chapa equivalente, com g = A/t − 60 mm (e_1 + e_2 maior que o passo).
        var tw = Ue.Dimensions["t"] / 1000;
        var cleat = new NetSectionData(0.0135, [new NetChain([tw, tw], [])]) { BoltDiameter = 0.012, Gauge = 0.06 };
        var bolted = Assert.Single(new SteelMemberDesigner(new Ends(cleat)).Check(Model(null), new Forces([new(0, 10, 0, 0, 0, 0, 0), new(6, 10, 0, 0, 0, 0, 0)])));
        var an = 0.9 * (area - 2 * 0.0135 * tw);
        var ct = 2.5 * 0.012 / (area / tw - 0.06);
        Assert.Equal(10 / Math.Min(area * 345e3 / 1.10, Math.Min(an * 450e3 / 1.35, ct * an * 450e3 / 1.65)), bolted.Checks.Single(x => x.Id == "nbr14762.tracao").Utilization, 9);
        Assert.Contains(bolted.Notes, n => n.Id == "TRACAO_PELA_LIGACAO");

        // Flexo-tração (9.9) com o momento no meio do vão: fora da região da ligação, A_n0 = A (9.6.2), e o N_t,Rd da
        // interação é o da seção bruta, min(A·f_y/1,10; A·f_u/1,35; A·f_u/1,65); a área líquida só nas pontas.
        var bent = Assert.Single(new SteelMemberDesigner(new Ends(cleat)).Check(Model(null),
            new Forces([new(0, 10, 0, 3, 0, 0, 0), new(3, 10, 0, 0, 0, 4.5, 0), new(6, 10, 0, -3, 0, 0, 0)])));
        var gross = Math.Min(area * 345e3 / 1.10, area * 450e3 / 1.65);
        Assert.Equal(10 / gross + bent.Checks.Single(x => x.Id == "nbr14762.flexao.x").Utilization, bent.Checks.Single(x => x.Id == "nbr14762.interacao").Utilization, 6);
        Assert.DoesNotContain(bolted.Notes, n => n.Id == "TRACAO_SEM_FUROS");

        var web = Assert.Single(new SteelMemberDesigner().Check(Model(null), forces));
        Assert.DoesNotContain(web.Checks, c => c.Id == "nbr14762.enrugamento");
        Assert.Contains(web.Notes, n => n.Id == "NBR14762_APOIO_PELA_ALMA");
    }

    private sealed class EndsBySide(NetSectionData start, NetSectionData end) : INetSections
    {
        public NetSectionData? At(int member, bool atStart) => atStart ? start : end;
    }

    /// <summary>
    /// Flexo-tração (NBR 14762:2010, 9.9) numa terça de 6 m em dois trechos da mesma peça: a área líquida vale só na ponta
    /// que tem a ligação, e o nó do meio, onde a terça segue reta, leva a seção bruta (9.6.2, A_n0 = A).
    /// </summary>
    [Theory]
    [InlineData(0.0, true)] // momento no nó do meio (x = 0 do segundo trecho), ligação na outra ponta
    [InlineData(3.0, false)] // momento na ponta ligada (x = 3 do trecho, não 6 da peça)
    public void Flexotracao_da_peca_usa_o_furo_so_na_ponta_ligada(double at, bool plain)
    {
        var area = Ue.Properties.Area;
        var tw = Ue.Dimensions["t"] / 1000;
        var cleat = new NetSectionData(0.0135, [new NetChain([tw, tw], [])]) { BoltDiameter = 0.012, Gauge = 0.06 };
        var model = new StructuralModel();
        var (section, steel) = (Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial());
        var mid = model.AddNode(2, 3, 0, 0);
        var role = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] }, Bottom = new() { BracePositions = [2.0, 4.0] } } };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), mid, section, steel) { Design = role });
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 0), section, steel) { Design = role });
        model.SetPiece(new MemberPiece("Terça", [1, 2]));
        var forces = new Forces([new(0, 10, 0, 0, 0, at == 0 ? 2 : 0, 0), new(3, 10, 0, 0, 0, at == 0 ? 0 : 2, 0)]);

        var r = new SteelMemberDesigner(new EndsBySide(new NetSectionData(0, []), cleat)).Check(model, forces, [2]).Single();

        var net = 2.5 * 0.012 / (area / tw - 0.06) * 0.9 * (area - 2 * 0.0135 * tw) * 450e3 / 1.65;
        var nRd = plain ? Math.Min(area * 345e3 / 1.10, area * 450e3 / 1.65) : net;
        Assert.Equal(10 / net, r.Checks.Single(x => x.Id == "nbr14762.tracao").Utilization, 6); // a ponta ligada governa a tração pura
        Assert.Equal(10 / nRd + r.Checks.Single(x => x.Id == "nbr14762.flexao.x").Utilization, r.Checks.Single(x => x.Id == "nbr14762.interacao").Utilization, 6);
    }

    [Fact]
    public void Terca_com_telha_na_mesa_de_cima_usa_o_Anexo_F_na_succao()
    {
        // NBR 14762:2010, Anexo F, Tabela F.1: U enrijecido biapoiado, R = 0,70 (b_w ≤ 165 mm), 0,65 (até 216) ou 0,40
        // (até 292); M_Rd = R·W_ef·f_y/1,10. Primeiro Ue do catálogo dentro das condições a) a e) do anexo.
        var ue = ProfileCatalogs.All.SelectMany(c => c.Families).Where(f => f.Shape == ProfileShape.ColdFormedLippedChannel).SelectMany(f => f.Profiles)
            .First(q =>
            {
                var c = (ColdFormedLippedChannelSection)q.Section;
                var flat = c.Bf - 2 * (c.InnerRadius + c.T);
                return c.Bw <= 0.292 && c.Bw / c.T is >= 60 and <= 170 && c.Bw / c.Bf is >= 2.8 and <= 4.5 && flat / c.T is >= 16 and <= 43;
            });
        StructuralModel Model(bool panel)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Purlin },
                Criterion = new CriterionLink("terça") { Options = new Dictionary<string, string> { [ColdFormedKeys.PanelOnTensionFlange] = panel ? "true" : "false" } },
            });
            return model;
        }
        // Sucção: M_y < 0 comprime a mesa de baixo.
        var forces = new Forces([new(0, 0, 0, -1, 0, 0, 0), new(3, 0, 0, 0, 0, -1.5, 0), new(6, 0, 0, 1, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Model(true), forces));
        var free = Assert.Single(new SteelMemberDesigner().Check(Model(false), forces));

        var bw = ((ColdFormedLippedChannelSection)ue.Section).Bw * 1000;
        var expectedR = bw <= 165 ? 0.70 : bw <= 216 ? 0.65 : 0.40;
        var step = r.Checks.Single(c => c.Id == "nbr14762.flexao.x").Trail;
        Assert.Equal("nbr14762.flexao.x.painel", step.Id);
        Assert.Equal(expectedR, step.Symbols.Single(s => s.Name == "R").Value);
        Assert.Equal(expectedR * step.Symbols.Single(s => s.Name == "W_ef·f_y/γ").Value, step.Value, 9);
        Assert.Equal(1.5 / step.Value, r.Checks.Single(c => c.Id == "nbr14762.flexao.x").Utilization, 9);
        // Com a mesa de baixo livre em 6 m, a FLT reduz bem mais que o Anexo F.
        Assert.True(free.Checks.Single(c => c.Id == "nbr14762.flexao.x").Utilization > r.Checks.Single(c => c.Id == "nbr14762.flexao.x").Utilization);
    }

    [Fact]
    public void Terca_em_aco_zincado_ZAR_345_e_verificada_com_o_fy_do_ZAR()
    {
        // ZAR 345 da ABNT NBR 7008-1 (fy = 345 MPa, fu = 430 MPa), o aço das terças galvanizadas dos catálogos.
        const double q = 0.5;
        var forces = new Forces([new(0, 0, 0, q * 3, 0, 0, 0), new(3, 0, 0, 0, 0, q * 36 / 8, 0), new(6, 0, 0, -q * 3, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(material: SteelGrades.ZAR345.ToCoreMaterial()), forces));

        Assert.Equal(SteelDesignCode.Nbr14762, r.Code);
        var ue = (ColdFormedLippedChannelSection)Ue.Section;
        var vrd = Nbr14762Members.Shear(ue.Bw - 2 * (ue.T + ue.InnerRadius), ue.T, new CodeSteel(345e3, 430e3, 200e6, 77e6)).Value;
        Assert.Equal(q * 3 / vrd, r.Checks.Single(c => c.Id == "nbr14762.cortante").Utilization, 9);
    }

    [Fact]
    public void Compressao_inclui_a_distorcional_e_flexao_em_y_entra_na_interacao()
    {
        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(), new Forces([new(0, -5, 0, 0, 0, 0, 0), new(6, -5, 0, 0, 0, 0, 0.1)])));

        Assert.Contains(r.Checks, c => c.Id == "nbr14762.compressao");
        Assert.Contains(r.Checks, c => c.Id == "nbr14762.distorcional");
        var flexY = r.Checks.Single(c => c.Id == "nbr14762.flexao.y");
        var nc = r.Checks.Single(c => c.Id == "nbr14762.compressao").Utilization;
        var dist = r.Checks.Single(c => c.Id == "nbr14762.distorcional").Utilization;
        // 9.9: N/N_Rd + M_y/M_y,Rd na seção de x = 6 m, com N_Rd o menor entre global e distorcional.
        Assert.Equal(Math.Max(nc, dist) + flexY.Utilization, r.Checks.Single(c => c.Id == "nbr14762.interacao").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "NBR14762_FLEXAO_Y");
    }

    /// <summary>
    /// j do U enrijecido e do U simples (NBR 14762:2010, Anexo E, E.2.1.2 a e b) contra a definição de E.2.1 integrada na
    /// linha média, com x no eixo de simetria (horizontal) e o centro de torção (do lado da alma) no lado negativo. UE 200 x
    /// 75 x 25 x 2,65 e U 150 x 50 x 3,00 com raio zero.
    /// </summary>
    [Theory]
    [InlineData(0.200, 0.075, 0.025, 0.00265)]
    [InlineData(0.150, 0.050, 0.0, 0.003)]
    public void U_j_do_anexo_E_confere_com_a_integral(double bw, double bf, double d, double t)
    {
        ColdFormedSectionBase u = d > 0 ? new ColdFormedLippedChannelSection(bw, bf, d, t, 0) : new ColdFormedChannelSection(bw, bf, t, 0);
        var p = u.Properties;
        double am = bw - t, bm = d > 0 ? bf - t : bf - t / 2, cm = d > 0 ? d - t / 2 : 0;
        // Linha média: x da alma (x = 0) para as mesas, y vertical a partir do meio da alma.
        var line = new List<(double X, double Y)>();
        if (cm > 0) line.Add((bm, -am / 2 + cm));
        line.AddRange([(bm, -am / 2), (0, -am / 2), (0, am / 2), (bm, am / 2)]);
        if (cm > 0) line.Add((bm, am / 2 - cm));
        double Integral(Func<double, double, double> f) => Enumerable.Range(0, line.Count - 1).Sum(k =>
        {
            var (a, b) = (line[k], line[k + 1]);
            var len = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
            return t * len / 6 * (f(a.X, a.Y) + 4 * f((a.X + b.X) / 2, (a.Y + b.Y) / 2) + f(b.X, b.Y));
        });
        var xc = Integral((x, _) => x) / Integral((_, _) => 1);
        var iy = Integral((_, y) => y * y);
        var x0 = p.CentroidX - p.ShearCenterX!.Value;
        Assert.True(x0 > 0);
        var numeric = (Integral((x, _) => Math.Pow(x - xc, 3)) + Integral((x, y) => (x - xc) * y * y)) / (2 * iy) + x0;

        Assert.Equal(numeric, Nbr14762Members.ChannelJ(am, bm, cm, t, iy), Math.Abs(numeric) * 0.02);
    }

    /// <summary>
    /// Terça em U enrijecido com M_z (telhado inclinado): M_z verificado pela 9.8.2 nos dois sentidos, com M_ℓ e M_dist
    /// das faixas finitas sob flexão em torno do eixo vertical; vale o menor. Flexão oblíqua pela 9.9 sem força axial.
    /// </summary>
    [Fact]
    public void Terca_com_M_z_verifica_a_flexao_em_y_e_a_flexao_obliqua()
    {
        var forces = new Forces([new(0, 0, 0, 1.5, 0, 0, 0), new(3, 0, 0, 0, 0, 2.25, 0.3), new(6, 0, 0, -1.5, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(), forces));

        var x = r.Checks.Single(c => c.Id == "nbr14762.flexao.x");
        var y = r.Checks.Single(c => c.Id == "nbr14762.flexao.y");
        Assert.InRange(y.Utilization, 0.01, 1);
        Assert.Equal(x.Utilization + y.Utilization, r.Checks.Single(c => c.Id == "nbr14762.interacao").Utilization, 9);
        Assert.Equal(CheckStatus.Ok, r.Status);
    }

    /// <summary>
    /// U simples e Z enrijecido (9.8.2): mesmas funções da norma, com o k_ℓ do caso a ou b da Tabela 12 e, no Z, o M_e
    /// de seção ponto-simétrica (0,5·C_b·r0·√(N_ey·N_ez), 9.8.2.2), que é a metade do da seção simétrica.
    /// </summary>
    [Theory]
    [InlineData(ProfileShape.ColdFormedChannel)]
    [InlineData(ProfileShape.ColdFormedLippedZ)]
    [InlineData(ProfileShape.ColdFormedZ)]
    public void Terca_em_U_simples_e_em_Z(ProfileShape shape)
    {
        var profile = Largest(shape);
        var p = profile.Properties;
        var forces = new Forces([new(0, 0, 0, 1.5, 0, 0, 0), new(3, 0, 0, 0, 0, 2.25, 0), new(6, 0, 0, -1.5, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(profile), forces));

        Assert.Equal(SteelDesignCode.Nbr14762, r.Code);
        var flexure = r.Checks.Single(c => c.Id == "nbr14762.flexao.x");
        var (bw, bf, t, plain) = profile.Section switch
        {
            ColdFormedChannelSection u => (u.Bw, u.Bf, u.T, true),
            ColdFormedZSection z => (z.Bw, Math.Min(z.TopFlange, z.BottomFlange), z.T, true),
            ColdFormedLippedZSection z => (z.Bw, Math.Min(z.TopFlange, z.BottomFlange), z.T, false),
            _ => throw new InvalidOperationException(),
        };
        var zee = shape != ProfileShape.ColdFormedChannel;
        var section = zee
            ? new CompressionSection(p.Area, p.I1, p.I2, p.J, p.Cw ?? 0)
            : new CompressionSection(p.Area, p.Ix, p.Iy, p.J, p.Cw ?? 0, SectionSymmetry.MonoX, X0: (p.ShearCenterX ?? p.CentroidX) - p.CentroidX);
        var me = Nbr14762Members.ElasticLateralMoment(section, 2, 2, A572, zee ? LateralBucklingShape.PointSymmetricZ : LateralBucklingShape.Symmetric);
        if (zee)
            Assert.Equal(Nbr14762Members.ElasticLateralMoment(section, 2, 2, A572, LateralBucklingShape.Symmetric) / 2, me, 9);
        if (plain)
        {
            var ml = Nbr14762Members.LocalMoment(Nbr14762Members.LocalCoefficient(FlexuralLocalCase.PlainChannelOrZ, bf / bw), bw, t, p.Wx);
            Assert.Equal(2.25 / Nbr14762Members.Flexure(p.Wx, p.Wx, ml, me, null, A572).Resistance, flexure.Utilization, 9);
            Assert.DoesNotContain(r.Checks, c => c.Id == "nbr14762.distorcional");
        }
        else
        {
            // Terça Z da Meincol com D/b_w = 0,05, abaixo da Tabela 12: k_ℓ pelas faixas finitas.
            Assert.Contains(r.Notes, n => n.Id == "NBR14762_KL_FAIXAS_12");
            Assert.InRange(flexure.Utilization, 0.01, 1);
        }

        Assert.Contains(r.Checks, c => c.Id == "nbr14762.cortante");
    }

    /// <summary>
    /// j da cartola (NBR 14762:2010, Anexo E, E.2.1.2 c) contra a definição de E.2.1, j = [∫x³dA + ∫x·y²dA]/(2·I_y) + x0,
    /// integrada trecho a trecho na linha média (Simpson, exato para cúbicas), com x no eixo de simetria e o centro de
    /// torção do lado negativo. O x0 da expressão da norma também confere com o centro de cisalhamento da linha média
    /// calculado pelo catálogo. Cr 67 x 134 x 30 x 3,00 da NBR 6355, Tabela A.6, com raio zero.
    /// </summary>
    [Fact]
    public void Cartola_j_do_anexo_E_confere_com_a_integral()
    {
        const double bw = 0.067, bf = 0.134, d = 0.030, t = 0.003;
        var hat = new ColdFormedHatSection(bw, bf, d, t, 0);
        var p = hat.Properties;
        double am = bf - t, bm = bw - t, cm = d - t / 2;
        // Linha média: x para baixo a partir do topo (mesa), y horizontal.
        (double X, double Y)[] line = [(bm, -am / 2 - cm), (bm, -am / 2), (0, -am / 2), (0, am / 2), (bm, am / 2), (bm, am / 2 + cm)];
        double Integral(Func<double, double, double> f) => Enumerable.Range(0, line.Length - 1).Sum(k =>
        {
            var (a, b) = (line[k], line[k + 1]);
            var len = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
            return t * len / 6 * (f(a.X, a.Y) + 4 * f((a.X + b.X) / 2, (a.Y + b.Y) / 2) + f(b.X, b.Y));
        });
        var xc = Integral((x, _) => x) / Integral((_, _) => 1);
        var iy = Integral((x, _) => (x - xc) * (x - xc));
        var x0 = (p.ShearCenterY!.Value - p.CentroidY);
        Assert.True(x0 > 0); // centro de torção acima da mesa, como no U com a alma
        var numeric = (Integral((x, _) => Math.Pow(x - xc, 3)) + Integral((x, y) => (x - xc) * y * y)) / (2 * iy) + x0;

        Assert.Equal(numeric, Nbr14762Members.HatJ(am, bm, cm, t, iy), numeric * 0.02);

        // Com j = 0 o Anexo E volta a M_e = r0·√(N_ex·N_ez), a expressão da seção simétrica.
        var s = new CompressionSection(p.Area, p.Ix, p.Iy, p.J, p.Cw ?? 0, SectionSymmetry.MonoY, Y0: x0);
        Assert.Equal(Nbr14762Members.ElasticLateralMoment(s, 2, 2, A572, LateralBucklingShape.Symmetric),
            Nbr14762Members.MonosymmetricLateralMoment(s, 2, 2, A572, 0, true), 9);
        // C_s = +1 (mesa comprimida, do lado do centro de torção) dá M_e maior com j > 0.
        Assert.True(Nbr14762Members.MonosymmetricLateralMoment(s, 2, 2, A572, 0.05, true) > Nbr14762Members.MonosymmetricLateralMoment(s, 2, 2, A572, 0.05, false));
    }

    /// <summary>
    /// Terça em cartola (9.7, 9.8.2 com o Anexo E, 9.8.3): momento positivo no meio e negativo na ponta verificados cada
    /// um com o seu lado comprimido; o cortante divide-se entre as duas almas.
    /// </summary>
    [Fact]
    public void Terca_em_cartola_verifica_os_dois_sinais_e_as_duas_almas()
    {
        var profile = Largest(ProfileShape.ColdFormedHat);
        var h = (ColdFormedHatSection)profile.Section;
        var forces = new Forces([new(0, -2, 0, 3, 0, -1.0, 0), new(3, -2, 0, 0, 0, 1.5, 0), new(6, -2, 0, -3, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(profile), forces));

        Assert.Equal(SteelDesignCode.Nbr14762, r.Code);
        var pos = r.Checks.Single(c => c.Id == "nbr14762.flexao.x");
        var neg = r.Checks.Single(c => c.Id == "nbr14762.flexao.x.negativo");
        Assert.Equal(3, pos.X);
        Assert.Equal(0, neg.X);
        Assert.InRange(pos.Utilization, 0.01, 5);
        Assert.InRange(neg.Utilization, 0.01, 5);
        Assert.Contains(r.Notes, n => n.Id == "NBR14762_CARTOLA_ANEXO_E");
        Assert.Contains(r.Checks, c => c.Id == "nbr14762.compressao");
        Assert.Contains(r.Checks, c => c.Id == "nbr14762.interacao");
        var shear = r.Checks.Single(c => c.Id == "nbr14762.cortante");
        var vrd = Nbr14762Members.Shear(h.Bw - 2 * (h.T + h.InnerRadius), h.T, A572).Value;
        Assert.Equal(3 / (2 * vrd), shear.Utilization, 9);
    }

    /// <summary>
    /// Cantoneira dobrada de abas iguais (NBR 6355, Tabela A.1) em diagonal de contraventamento: tração (9.6) e compressão
    /// (9.7.2) pelo método da largura efetiva, com as abas como elementos AL (9.2.2). Nos eixos principais a seção é
    /// monossimétrica em relação ao eixo de maior inércia (a bissetriz), e o centro de torção fica no canto: a fachada
    /// deve dar o mesmo que a função da norma chamada com a seção montada à mão (x0 = distância do canto ao centroide
    /// ao longo da bissetriz, √2 vezes a distância do centroide à face da aba, na linha média).
    /// </summary>
    [Fact]
    public void Cantoneira_dobrada_verifica_tracao_e_compressao_pela_largura_efetiva()
    {
        var profile = ProfileCatalogs.All.SelectMany(c => c.Families).First(f => f.Shape == ProfileShape.ColdFormedAngle).Profiles.MaxBy(q => q["a"])!;
        var a = (ColdFormedAngleSection)profile.Section;
        var p = profile.Properties;
        var forces = new Forces([new(0, -8, 0, 0, 0, 0, 0), new(6, 12, 0, 0, 0, 0, 0)]);
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        Assert.Equal(SteelDesignCode.Nbr14762, r.Code);
        Assert.Contains(r.Checks, c => c.Id == "nbr14762.tracao");
        var compression = r.Checks.Single(c => c.Id == "nbr14762.compressao");
        var x0 = Math.Sqrt(Math.Pow(p.ShearCenterX!.Value - p.CentroidX, 2) + Math.Pow(p.ShearCenterY!.Value - p.CentroidY, 2));
        Assert.Equal(Math.Sqrt(2) * (p.CentroidX - a.T / 2), x0, 3);
        var flat = a.A - a.T - a.InnerRadius;
        var section = new CompressionSection(p.Area, p.I1, p.I2, p.J, p.Cw ?? 0, SectionSymmetry.MonoX, X0: x0)
        {
            Elements = [new PlateElement("aba a", flat, a.T, PlateGroup.AL3), new PlateElement("aba b", flat, a.T, PlateGroup.AL3)],
        };
        var expected = Nbr14762.Compression(section, new UnbracedLengths(3, 3, 3), A572).Resistance;
        Assert.Equal(8 / expected, compression.Utilization, 6);
        Assert.Empty(r.Notes.Where(n => n.Kind == CriteriaIssueKind.Error));
    }

    /// <summary>
    /// Terça Z com M_z (9.8.2 em torno do eixo vertical): sem FLT, porque fletida em torno do eixo de menor inércia a
    /// barra não flamba lateralmente; M_ℓ e M_dist das faixas finitas. O M_Rd não passa do escoamento da seção bruta,
    /// W_y·f_y/1,10, e a 9.9 soma as duas flexões.
    /// </summary>
    [Theory]
    [InlineData(ProfileShape.ColdFormedZ)]
    [InlineData(ProfileShape.ColdFormedLippedZ)]
    public void Terca_Z_com_M_z_verifica_a_flexao_em_y(ProfileShape shape)
    {
        var profile = Largest(shape);
        var p = profile.Properties;
        var forces = new Forces([new(0, 0, 0, 1.5, 0, 0, 0), new(3, 0, 0, 0, 0, 2.25, 0.2), new(6, 0, 0, -1.5, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(profile), forces));

        var x = r.Checks.Single(c => c.Id == "nbr14762.flexao.x");
        var y = r.Checks.Single(c => c.Id == "nbr14762.flexao.y");
        Assert.InRange(0.2 / y.Utilization, 0.01, p.Wy * A572.Fy / 1.10 + 1e-9);
        Assert.Equal(x.Utilization + y.Utilization, r.Checks.Single(c => c.Id == "nbr14762.interacao").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "NBR14762_FLEXAO_Y");
    }

    /// <summary>
    /// Perfil deitado (eixo y do perfil no y local): os esforços locais trocam de eixo com os do perfil. Viga biapoiada,
    /// M = qL²/8 e V = qL/2 (solução fechada, Martha, Análise de Estruturas, 2. ed., 2017, cap. 3) fletindo em torno do
    /// eixo x do perfil, que no deitado é o M_z local; deve dar o mesmo aproveitamento do perfil em pé com o mesmo
    /// momento em M_y e sem travamento (L_b = L, C_b = 1).
    /// </summary>
    [Theory]
    [InlineData(ProfileShape.ColdFormedLippedChannel)]
    [InlineData(ProfileShape.ColdFormedHat)]
    public void Perfil_deitado_troca_os_eixos_com_L_b_igual_a_L(ProfileShape shape)
    {
        var profile = Largest(shape);
        StructuralModel Model(SectionAxis axis)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), profile.ToCoreSection() with { AxisOnLocalY = axis },
                SteelGrades.A572Grade50.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
            return model;
        }

        var lying = Assert.Single(new SteelMemberDesigner().Check(Model(SectionAxis.Y),
            new Forces([new(0, 0, 1.5, 0, 0, 0, 0), new(3, 0, 0, 0, 0, 0, 2.25), new(6, 0, -1.5, 0, 0, 0, 0)])));
        var standing = Assert.Single(new SteelMemberDesigner().Check(Model(SectionAxis.X),
            new Forces([new(0, 0, 0, 1.5, 0, 0, 0), new(3, 0, 0, 0, 0, 2.25, 0), new(6, 0, 0, -1.5, 0, 0, 0),
                new(3, 0, 0, 0, 0, -2.25, 0)])));

        Assert.Contains(lying.Notes, n => n.Id == "PERFIL_DEITADO_LB");
        double U(MemberCheckResult r, string id) => r.Checks.Where(c => c.Id.StartsWith(id, StringComparison.Ordinal)).Max(c => c.Utilization);
        Assert.Equal(U(standing, "nbr14762.flexao.x"), U(lying, "nbr14762.flexao.x"), 9);
        Assert.Equal(U(standing, "nbr14762.cortante"), U(lying, "nbr14762.cortante"), 9);
    }

    /// <summary>
    /// Cortante V_y nas mesas: cada mesa tomada como alma pelas expressões de 9.8.3 da NBR 14762:2010, com k_v = 1,2
    /// na mesa de borda livre ou só com enrijecedor (cortante do eixo de menor inércia, AISC 360-22, G6) e k_v = 5 na
    /// mesa da cartola, entre as duas almas. V_Rd conta à mão com h = largura plana da mesa.
    /// </summary>
    [Theory]
    [InlineData(ProfileShape.ColdFormedChannel)]
    [InlineData(ProfileShape.ColdFormedLippedChannel)]
    [InlineData(ProfileShape.ColdFormedHat)]
    public void Cortante_V_y_verifica_as_mesas(ProfileShape shape)
    {
        var profile = Largest(shape);
        var (bf, t, r, corners, kv, flanges) = profile.Section switch
        {
            Reacao.Catalogs.Sections.ColdFormedChannelSection u => (u.Bf, u.T, u.InnerRadius, 1, 1.2, 2),
            Reacao.Catalogs.Sections.ColdFormedLippedChannelSection u => (u.Bf, u.T, u.InnerRadius, 2, 1.2, 2),
            Reacao.Catalogs.Sections.ColdFormedHatSection h => (h.Bf, h.T, h.InnerRadius, 2, 5.0, 1),
            _ => throw new InvalidOperationException(),
        };
        var h0 = bf - corners * (t + r);
        var root = Math.Sqrt(A572.E * kv / A572.Fy);
        var vrd = (h0 / t <= 1.08 * root ? 0.6 * A572.Fy * h0 * t
            : h0 / t <= 1.4 * root ? 0.65 * t * t * Math.Sqrt(kv * A572.Fy * A572.E)
            : 0.905 * A572.E * kv * t * t * t / h0) / 1.10;
        var forces = new Forces([new(0, 0, 0.8, 0, 0, 0, 0), new(3, 0, 0, 0, 0, 0, 1.2), new(6, 0, -0.8, 0, 0, 0, 0)]);

        var res = Assert.Single(new SteelMemberDesigner().Check(Purlin(profile), forces));

        Assert.Equal(0.8 / flanges / vrd, res.Checks.Single(c => c.Id == "nbr14762.cortante.mesas").Utilization, 9);
        Assert.DoesNotContain(res.Notes, n => n.Id == "NBR14762_CORTANTE_Y");
    }

    /// <summary>
    /// Cantoneira dobrada de abas iguais fletida (9.8.2) nos eixos principais. M_y local de 0,3 kN·m vira M_1 = M_2 =
    /// 0,3·cos 45°. Eixo maior (de simetria): M_e = r_0·√(N_ey·N_ez) de 9.8.2.2 com C_b = 1 e L_b = 3 m, N_ey pela inércia
    /// menor; eixo menor sem FLT. M_ℓ = 0,43·π²·E/(12·(1 − ν²)·(b/t)²)·W, aba como elemento AL (Tabela 5). Contas à mão;
    /// a resistência final sai de Nbr14762Members.Flexure, que tem teste próprio.
    /// </summary>
    [Fact]
    public void Cantoneira_dobrada_com_flexao_nos_eixos_principais()
    {
        var profile = ProfileCatalogs.All.SelectMany(c => c.Families).First(f => f.Shape == ProfileShape.ColdFormedAngle).Profiles.MaxBy(q => q["a"])!;
        var a = (ColdFormedAngleSection)profile.Section;
        var p = profile.Properties;
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()));
        var forces = new Forces([new(0, 0, 0, 0.4, 0, 0, 0), new(1.5, 0, 0, 0, 0, 0.3, 0), new(3, 0, 0, -0.4, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var m = 0.3 * Math.Sqrt(0.5);
        var x0 = Math.Sqrt(2) * (p.CentroidX - a.T / 2);
        var r0 = Math.Sqrt((p.I1 + p.I2) / p.Area + x0 * x0);
        var ney = Math.PI * Math.PI * A572.E * p.I2 / 9;
        var nez = (Math.PI * Math.PI * A572.E * (p.Cw ?? 0) / 9 + A572.G * p.J) / (r0 * r0);
        var me = r0 * Math.Sqrt(ney * nez);
        double Ml(double w) => 0.43 * Math.PI * Math.PI * A572.E / (12 * 0.91 * Math.Pow((a.A - a.T - a.InnerRadius) / a.T, 2)) * w;
        var m1Rd = Nbr14762Members.Flexure(p.W1!.Value, p.W1.Value, Ml(p.W1.Value), me, null, A572).Resistance;
        var m2Rd = Nbr14762Members.Flexure(p.W2!.Value, p.W2.Value, Ml(p.W2.Value), null, null, A572).Resistance;

        Assert.Equal(m / m1Rd, r.Checks.Single(c => c.Id == "nbr14762.flexao.maior").Utilization, 6);
        Assert.Equal(m / m2Rd, r.Checks.Single(c => c.Id == "nbr14762.flexao.menor").Utilization, 6);
        Assert.Equal(m / m1Rd + m / m2Rd, r.Checks.Single(c => c.Id == "nbr14762.interacao").Utilization, 6);
        Assert.Contains(r.Checks, c => c.Id == "nbr14762.cortante");
        Assert.Empty(r.Notes.Where(n => n.Kind == CriteriaIssueKind.Error));
    }

    /// <summary>
    /// Terça com correntes só na mesa superior: M_y &gt; 0 (gravidade, mesa de cima comprimida) usa os trechos entre
    /// correntes, M_y &lt; 0 (sucção) usa a mesa de baixo, sem travamento (L_b = L). 9.8.2.2 com C_b = 1.
    /// </summary>
    [Fact]
    public void Terca_com_correntes_so_na_mesa_de_cima()
    {
        double U(MemberDesign design, double moment)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
            var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, 0, 0, 0, 0, moment, 0), new(6, 0, 0, 0, 0, moment, 0)])));
            return r.Checks.Single(c => c.Id == "nbr14762.flexao.x").Utilization;
        }

        FlangeBracing Braced() => new() { BracePositions = [2.0, 4.0] };
        var topOnly = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Top = Braced() } };
        var both = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Top = Braced(), Bottom = Braced() } };
        var none = new MemberDesign { Role = MemberRole.Purlin };
        Assert.Equal(U(both, 2), U(topOnly, 2), 9);
        Assert.Equal(U(none, -2), U(topOnly, -2), 9);
        Assert.True(U(topOnly, -2) > U(topOnly, 2));
    }

    /// <summary>
    /// K·L à torção: com as duas mesas travadas na mesma seção ela não gira, e vale o trecho entre travamentos. Conta com
    /// Nbr14762.Compression para K_z·L_z = 2 m (duas mesas) e 6 m (uma mesa, ou as duas em posições diferentes).
    /// </summary>
    [Fact]
    public void Torcao_na_compressao_usa_o_trecho_com_as_duas_mesas_travadas()
    {
        Assert.Equal(2, BucklingLengths.Torsion(new() { LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] }, Bottom = new() { BracePositions = [2.0, 4.0] } } }, 6), 9);
        Assert.Equal(6, BucklingLengths.Torsion(new() { LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] } } }, 6), 9);
        Assert.Equal(6, BucklingLengths.Torsion(new() { LateralBuckling = new() { Top = new() { BracePositions = [2.0] }, Bottom = new() { BracePositions = [4.0] } } }, 6), 9);
        Assert.Equal(6, BucklingLengths.Torsion(new() { LateralBuckling = new() { Top = new() { UnbracedLength = 9 }, Bottom = new() { UnbracedLength = 9 } } }, 6), 9);

        double Rd(FlangeBracing? bottom)
        {
            var design = new MemberDesign { BucklingZ = BucklingAxis.WithLength(2), LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] }, Bottom = bottom } };
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
            var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, -10, 0, 0, 0, 0, 0), new(6, -10, 0, 0, 0, 0, 0)])));
            return 10 / r.Checks.Single(c => c.Id == "nbr14762.compressao").Utilization;
        }

        // Flexo-torção na mão: N_ex e N_ez com L_x = 6 m e L_z = 2 ou 6 m, N_ey com 2 m.
        var p = Ue.Properties;
        double Ne(double lz)
        {
            const double e = 200e6, g = 77e6;
            var x0 = Math.Abs(p.ShearCenterX!.Value - p.CentroidX);
            var r02 = (p.Ix + p.Iy) / p.Area + x0 * x0;
            var nx = Math.PI * Math.PI * e * p.Ix / 36;
            var nz = (Math.PI * Math.PI * e * p.Cw!.Value / (lz * lz) + g * p.J) / r02;
            var h = 1 - x0 * x0 / r02;
            return Math.Min(Math.PI * Math.PI * e * p.Iy / 4, (nx + nz) / (2 * h) * (1 - Math.Sqrt(1 - 4 * nx * nz * h / Math.Pow(nx + nz, 2))));
        }

        var (one, two) = (Rd(null), Rd(new() { BracePositions = [2.0, 4.0] }));
        Assert.True(Ne(2) > Ne(6));
        Assert.True(two > one);
        // λ0 > 1,5 com L_z = 6 m: χ·A_ef com A_ef = A (tensão baixa), N_c,Rd = 0,877·N_e/1,20.
        Assert.Equal(0.877 * Ne(6) / 1.2, one, 0.02 * one);
    }

    private sealed class PieceForces(double q, double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [new("ELU", true)];

        // Viga de 6 m em duas barras de 3 m: x da peça = x local, mais 3 na barra 2.
        public SectionForces? ForcesAt(int memberId, string combination, double x) =>
            (memberId == 2 ? x + 3 : x) is var px ? new(x, n, 0, q * (3 - px), 0, q * px * (6 - px) / 2, 0) : null;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [.. new[] { 0, 1.5, 3 }.Select(x => ForcesAt(memberId, combination, x)!)];
    }

    private static StructuralModel PieceModel(MemberDesign design)
    {
        var model = new StructuralModel();
        var (a, b, c) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), model.AddNode(3, 6, 0, 0));
        model.AddMember(new Member(1, a, b, Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
        model.AddMember(new Member(2, b, c, Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
        model.SetPiece(new MemberPiece("T1", [1, 2]));
        return model;
    }

    /// <summary>
    /// Terça biapoiada de 6 m dividida em duas barras e unida em peça: L_b = 6 m e C_b = 12,5/11 da parábola inteira
    /// (9.8.2.2, conta à mão pela fórmula da norma), como na barra única.
    /// </summary>
    [Fact]
    public void C_b_da_terca_em_peca_le_o_diagrama_da_peca_inteira()
    {
        var whole = new StructuralModel();
        whole.AddMember(new Member(1, whole.AddNode(1, 0, 0, 0), whole.AddNode(2, 6, 0, 0), Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Cb = 12.5 / 11 } },
        });
        static double U(MemberCheckResult r) => r.Checks.Single(c => c.Id == "nbr14762.flexao.x").Utilization;
        var expected = U(new SteelMemberDesigner().Check(whole, new ParabolicForces(0.3, 6)).Single());

        var piece = new SteelMemberDesigner().Check(PieceModel(new MemberDesign { Role = MemberRole.Purlin }), new PieceForces(0.3, 0));
        Assert.All(piece, r => Assert.Equal(expected, U(r), 9));

        // L_b informado igual ao comprimento é o trecho inteiro: lê o mesmo diagrama.
        var full = new FlangeBracing { UnbracedLength = 6 };
        var given = new SteelMemberDesigner().Check(PieceModel(new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Top = full, Bottom = full } }), new PieceForces(0.3, 0));
        Assert.All(given, r => Assert.Equal(expected, U(r), 9));
    }

    /// <summary>Esbeltez da barra tracionada (9.6.3): comprimento destravado e raio de cada eixo, sem o K da flambagem.</summary>
    [Fact]
    public void Esbeltez_da_tracao_usa_os_travamentos_de_cada_eixo()
    {
        double Ratio(MemberDesign design) => new SteelMemberDesigner().Check(PieceModel(design), new PieceForces(0.1, 10))[0]
            .Checks.Single(c => c.Id == "nbr14762.esbeltez.tracao").Trail.Value;
        var p = Ue.Properties;
        var (rx, ry) = (Math.Sqrt(p.Ix / p.Area), Math.Sqrt(p.Iy / p.Area));

        Assert.Equal(6 / ry, Ratio(new MemberDesign()), 9);
        Assert.Equal(Math.Max(6 / rx, 1.5 / ry), Ratio(new MemberDesign { BucklingZ = BucklingAxis.WithLength(1.5) }), 9);
        Assert.Equal(6 / ry, Ratio(new MemberDesign { BucklingZ = BucklingAxis.WithFactor(2) }), 9);
    }

    /// <summary>Perfil deitado: L_b é o maior trecho entre os travamentos das duas faces; travar só uma não basta.</summary>
    [Fact]
    public void Perfil_deitado_usa_o_L_b_das_duas_faces()
    {
        double U(FlangeBracing? top, FlangeBracing? bottom, SectionAxis axis)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), Ue.ToCoreSection() with { AxisOnLocalY = axis },
                SteelGrades.A572Grade50.ToCoreMaterial()) { Design = new MemberDesign { LateralBuckling = new() { Top = top, Bottom = bottom, Cb = 1 } } });
            SectionForces mid = axis == SectionAxis.Y ? new(3, 0, 0, 0, 0, 0, 2.25) : new(3, 0, 0, 0, 0, 2.25, 0);
            return new SteelMemberDesigner().Check(model, new Forces([mid])).Single().Checks.Single(c => c.Id == "nbr14762.flexao.x").Utilization;
        }

        var braced = new FlangeBracing { BracePositions = [2.0, 4.0] };
        Assert.Equal(U(braced, braced, SectionAxis.X), U(braced, braced, SectionAxis.Y), 9);
        Assert.Equal(U(null, null, SectionAxis.X), U(braced, null, SectionAxis.Y), 9);
        Assert.True(U(braced, braced, SectionAxis.Y) < U(null, null, SectionAxis.Y));
    }

    /// <summary>
    /// Dois U enrijecidos em I: com presilhas, cada peça sozinha com metade dos esforços (mesmo aproveitamento de um U
    /// com metade da carga); soldados, a esbeltez sai do raio de giração da seção composta e o aproveitamento cai.
    /// </summary>
    [Fact]
    public void Dois_U_em_I_levam_metade_dos_esforcos_cada_um()
    {
        MemberCheckResult Check(Section section, double k)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), section, SteelGrades.A572Grade50.ToCoreMaterial()));
            return new SteelMemberDesigner().Check(model, new Forces([new(2, -10 * k, 0, 1 * k, 0, 2 * k, 0)])).Single();
        }

        Section Twin(CompositeConnection connection, CompositeData? data = null)
        {
            var catalog = ProfileCatalogs.All.First(c => c.Profiles.Any(p => ReferenceEquals(p, Ue)));
            return new CompositeSection(Ue, CompositeArrangement.DoubleI, connection, data).ToCoreSection() with
            {
                Profile = new CatalogReference(catalog.Name, Ue.Designation) { Arrangement = nameof(CompositeArrangement.DoubleI), Connection = connection.ToString() },
            };
        }

        static double U(MemberCheckResult r) => r.Checks.Max(c => c.Utilization);

        var single = Check(Ue.ToCoreSection(), 1);
        var battens = Check(Twin(CompositeConnection.BattenPlates, new CompositeData { Separation = 0, BattenSpacing = 1000 }), 2);
        var welded = Check(Twin(CompositeConnection.Welded), 2);

        Assert.Equal(U(single), U(battens), 9);
        Assert.True(U(welded) < U(battens));
        Assert.Contains(welded.Notes, n => n.Id == "NBR14762_DOIS_U");
        var core = Twin(CompositeConnection.Welded);
        Assert.Equal(4 / Math.Sqrt(Math.Min(core.InertiaY, core.InertiaZ) / core.Area),
            welded.Checks.Single(c => c.Id == "nbr14762.esbeltez.compressao").Trail.Value, 9);
    }

    /// <summary>Torção até 10% de 0,6·f_y/γ_a1 (Saint-Venant, τ = T·t/J) é desprezada com nota; acima, não verificada.</summary>
    [Theory]
    [InlineData(0.09, "TORCAO_DESPREZADA")]
    [InlineData(0.11, "TORCAO_NAO_VERIFICADA")]
    public void Torcao_residual_nao_tira_a_verificacao(double share, string note)
    {
        var t = share * 0.6 * 345e3 / Nbr8800.GammaA1 * Ue.Properties.J / ((ColdFormedLippedChannelSection)Ue.Section).T;
        var r = new SteelMemberDesigner().Check(Purlin(), new Forces([new(3, 0, 0, 0, t, 2, 0)])).Single();
        Assert.Equal([note], r.Notes.Select(n => n.Id).Where(id => id.StartsWith("TORCAO", StringComparison.Ordinal)));
    }

    private sealed class PerMember(Dictionary<int, SectionForces[]> stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations.GetValueOrDefault(memberId) ?? [];
    }

    [Fact]
    public void Terca_continua_verifica_o_apoio_interno_pela_forca_interna()
    {
        // NBR 14762:2010, Anexo D, Tabela D.2 (U enrijecido, mesa não conectada, uma mesa carregada): no apoio interno da
        // terça contínua de dois vãos de 6 m, a reação é a soma das cortantes dos dois lados (4,5 + 4,5 = 9 kN) e vale a
        // força interna (C = 15,8; C_r = 0,23; C_c = 0,14; C_h = 0,01); na ponta de fora, a de extremidade com 3 kN.
        var model = new StructuralModel();
        var (a, b, c) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), model.AddNode(3, 12, 0, 0));
        Member Purlin(int id, Node i, Node j) => model.AddMember(new Member(id, i, j, Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] }, Bottom = new() { BracePositions = [2.0, 4.0] } } },
            Criterion = new CriterionLink("terça") { Options = new Dictionary<string, string> { [ColdFormedKeys.BearingLength] = "0.05" } },
        });
        Purlin(1, a, b);
        Purlin(2, b, c);
        var forces = new PerMember(new()
        {
            [1] = [new(0, 0, 0, 3, 0, 0, 0), new(2.25, 0, 0, 0, 0, 3.4, 0), new(6, 0, 0, -4.5, 0, -4.5, 0)],
            [2] = [new(0, 0, 0, 4.5, 0, -4.5, 0), new(3.75, 0, 0, 0, 0, 3.4, 0), new(6, 0, 0, -3, 0, 0, 0)],
        });
        var r = new SteelMemberDesigner().Check(model, forces, [1]).Single();

        var ue = (ColdFormedLippedChannelSection)Ue.Section;
        var h = ue.Bw - 2 * (ue.T + ue.InnerRadius);
        var steel = new CodeSteel(345e3, 450e3, 200e6, 77e6);
        var interior = Nbr14762Members.WebCrippling(Nbr14762Members.CripplingSection.LippedChannel, h, ue.T, ue.InnerRadius, 0.05, steel, 9, interior: true);
        var end = Nbr14762Members.WebCrippling(Nbr14762Members.CripplingSection.LippedChannel, h, ue.T, ue.InnerRadius, 0.05, steel, 3);
        var frd = 15.8 * ue.T * ue.T * 345e3 * (1 - 0.23 * Math.Sqrt(ue.InnerRadius / ue.T)) * (1 + 0.14 * Math.Sqrt(0.05 / ue.T)) * (1 - 0.01 * Math.Sqrt(h / ue.T)) / 1.35;
        Assert.Equal(frd, interior.Value, 6);
        Assert.Equal(Math.Max(9 / interior.Value, 3 / end.Value), r.Checks.Single(x => x.Id == "nbr14762.enrugamento").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == PendingChecks.ColdFormedInteriorCrippling);
    }
}
