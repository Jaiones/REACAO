using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Tração com os furos da ligação (NBR 8800:2024, 5.2.3 a 5.2.5). W 460 x 52,0 tracionado, ligado pelas mesas com
/// quatro parafusos de 19 mm por seção (furo padrão de 20,5 mm, mais 2,0 mm de 5.2.4.1-a), e ℓ_c = 0,20 m com
/// e_c = 0,05 m: A_n = A_g − 4·d_h·t_f e C_t = 1 − e_c/ℓ_c (5.2.5-c). A diagonal soma s²/(4g)·t (5.2.4.1-b).
/// </summary>
public class SteelMemberDesignerNetSectionTests
{
    private static readonly CatalogProfile W460 = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();

    private static readonly CodeSteel A572 = new(345e3, 450e3, 200e6, 77e6);

    private sealed class Forces(double n = 500) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => [new(0, n, 0, 0, 0, 0, 0), new(6, n, 0, 0, 0, 0, 0)];
    }

    private sealed class Holes(NetSectionData? start, NetSectionData? end) : INetSections
    {
        public NetSectionData? At(int member, bool atStart) => atStart ? start : end;
    }

    private static MemberCheckResult Check(INetSections? net, Dictionary<string, string>? options = null, double n = 500)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        model.AddMember(new Member(1, a, b, W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) {
            Design = new MemberDesign { Role = MemberRole.Tie },
            Criterion = options is null ? null : new CriterionLink("tirante") { Options = options },
        });
        return Assert.Single(new SteelMemberDesigner(net).Check(model, new Forces(n)));
    }

    [Fact]
    public void Area_liquida_efetiva_da_pior_ponta()
    {
        var ag = W460.Properties.Area;
        var tf = ((Reacao.Catalogs.Sections.ISection)W460.Section).Tf;
        var straight = new NetChain([tf, tf, tf, tf], []);
        var zigzag = new NetChain([tf, tf, tf, tf, tf, tf], [(0.05, 0.06, tf), (0.05, 0.06, tf)]);
        var bolted = new NetSectionData(0.0205, [straight, zigzag], ConnectionLength: 0.20, Eccentricity: 0.05);

        var r = Check(new Holes(bolted, new NetSectionData(0, [], Welded: true)));

        var dh = 0.0205 + 0.002;
        var an = Math.Min(ag - 4 * dh * tf, ag - 6 * dh * tf + 2 * 0.05 * 0.05 / (4 * 0.06) * tf);
        var expected = Nbr8800Tension.Resistance(ag, an, 1 - 0.05 / 0.20, A572, 500).Resistance;
        Assert.Equal(500 / expected, r.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "TRACAO_SEM_FUROS");
    }

    [Fact]
    public void Sem_ligacao_conhecida_vale_a_area_bruta_com_nota()
    {
        var r = Check(new Holes(null, null));

        Assert.Equal(500 / Nbr8800Tension.Resistance(W460.Properties.Area, W460.Properties.Area, 1, A572).Resistance, r.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization, 9);
        Assert.Contains(r.Notes, n => n.Id == "TRACAO_SEM_FUROS");
    }

    [Fact]
    public void Tracao_desprezivel_sem_ligacao_nao_fica_pendente()
    {
        // N_t,Sd abaixo de 5% de A_g·f_y/γ_a1: a ruptura só governaria com A_e < 0,05·(γ_a2/γ_a1)·(f_y/f_u)·A_g ≈ 0,05·A_g.
        var yield = W460.Properties.Area * 345e3 / 1.10;
        var small = Check(new Holes(null, null), n: 0.04 * yield);
        Assert.Contains(small.Notes, n => n.Id == "TRACAO_SEM_FUROS_DESPREZIVEL");
        Assert.Empty(small.Pending());

        var larger = Check(new Holes(null, null), n: 0.06 * yield);
        Assert.Contains(larger.Pending(), n => n.Id == "TRACAO_SEM_FUROS");
    }

    [Fact]
    public void Formado_a_frio_pela_NBR_14762()
    {
        // NBR 14762:2010, 9.6.2, conta à mão: A = 12 cm², t = 4,75 mm.
        const double a = 0.0012, t = 0.00475;
        // Cantoneira com três parafusos de 12 mm na direção da força (ℓ_c = 0,10 m, x = 0,015 m): C_t = 1 − 1,2·x/ℓ_c = 0,82.
        var angle = new NetSectionData(0.0135, [new NetChain([t], [])], 0.10, 0.015) { BoltDiameter = 0.012 };
        var (an, ct) = angle.ColdFormed(a, t, angle: true);
        Assert.Equal(0.9 * (a - 0.0135 * t), an, 12);
        Assert.Equal(0.82, ct, 12);
        // Um parafuso só: chapa equivalente com g = A/t (largura desenvolvida), C_t = 2,5·0,012/0,2526 = 0,119.
        Assert.Equal(2.5 * 0.012 / (a / t), new NetSectionData(0.0135, [new NetChain([t], [])]) { BoltDiameter = 0.012 }.ColdFormed(a, t, true).Ct, 12);
        // U soldado pela alma (ℓ_c = 0,10 m, x = 0,015 m): A_n = A e C_t = 1 − 0,36·x/ℓ_c = 0,946, limitado a 0,9.
        Assert.Equal((a, 0.9), new NetSectionData(0, [], 0.10, 0.015, Welded: true).ColdFormed(a, t, angle: false));
        // Cantoneira soldada com ℓ_c = 0,05 m: 1 − 1,2·0,015/0,05 = 0,64.
        Assert.Equal(0.64, new NetSectionData(0, [], 0.05, 0.015, Welded: true).ColdFormed(a, t, angle: true).Ct, 12);
    }

    [Fact]
    public void Soldada_com_todos_os_elementos_ligados_nao_reduz()
    {
        var welded = new NetSectionData(0, [], Welded: true);
        Assert.Equal(1.0, welded.Ct(1.0));
        Assert.Equal(1.0, welded.NetArea(1.0));
        Assert.Equal(0.4, new NetSectionData(0, [], 0.1, 0.09, 0.4).Ct(1.0), 12); // piso A_c/A_g
    }

    [Fact]
    public void Ligacao_fora_do_modelo_informada_no_criterio()
    {
        // A_n/A_g = 0,85 e C_t = 0,75 informados: A_e = 0,75·0,85·A_g na 5.2.2 b), sem a pendência.
        var options = new Dictionary<string, string> { [TensionKeys.NetRatio] = "0.85", [TensionKeys.Ct] = "0.75" };
        var r = Check(new Holes(null, null), options);

        var ag = W460.Properties.Area;
        Assert.Equal(500 / Nbr8800Tension.Resistance(ag, 0.85 * ag, 0.75, A572).Resistance, r.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "TRACAO_SEM_FUROS");
        Assert.Contains(r.Notes, n => n.Id == "TRACAO_PELO_CRITERIO");
        Assert.Empty(r.Pending());
    }

    [Fact]
    public void Criterio_de_tracao_fora_de_0_a_1_e_recusado()
    {
        var r = Check(new Holes(null, null), new Dictionary<string, string> { [TensionKeys.Ct] = "1.2" });
        Assert.Contains(r.Notes, n => n.Id == "CRITERIO_INVALIDO" && n.Kind == CriteriaIssueKind.Error);
        Assert.Contains(r.Notes, n => n.Id == "TRACAO_SEM_FUROS");
    }

    [Fact]
    public void Ligacao_do_modelo_vence_o_criterio_e_avisa_quando_divergem()
    {
        // Mesma ligação do primeiro teste (C_t = 1 − 0,05/0,20 = 0,75); o critério diz C_t = 0,9: vale a ligação, com pendência.
        var tf = ((Reacao.Catalogs.Sections.ISection)W460.Section).Tf;
        var bolted = new NetSectionData(0.0205, [new NetChain([tf, tf, tf, tf], [])], ConnectionLength: 0.20, Eccentricity: 0.05);
        var ag = W460.Properties.Area;
        var an = ag - 4 * (0.0205 + 0.002) * tf;
        var expected = Nbr8800Tension.Resistance(ag, an, 0.75, A572, 500).Resistance;

        var welded = new NetSectionData(0, [], Welded: true);
        var differs = Check(new Holes(bolted, welded), new() { [TensionKeys.Ct] = "0.9" });
        Assert.Equal(500 / expected, differs.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization, 9);
        Assert.Contains(differs.Pending(), n => n.Id == "TRACAO_CRITERIO_DIVERGE");

        var agrees = Check(new Holes(bolted, welded), new() { [TensionKeys.Ct] = "0.75" });
        Assert.DoesNotContain(agrees.Notes, n => n.Id == "TRACAO_CRITERIO_DIVERGE");
    }

    [Fact]
    public void Ponta_sem_ligacao_no_modelo_fica_pendente_ou_usa_o_criterio()
    {
        // Ponta inicial soldada (A_n = A_g, C_t = 1), ponta final sem ligação: a final pode ser a pior, então fica a pendência.
        var welded = new NetSectionData(0, [], Welded: true);
        var ag = W460.Properties.Area;
        var open = Check(new Holes(welded, null));
        Assert.Contains(open.Pending(), n => n.Id == "TRACAO_SEM_FUROS");

        // Com o critério (C_t = 0,8 na ponta sem ligação), vale a pior das duas: A_e = 0,8·A_g, sem pendência.
        var given = Check(new Holes(welded, null), new() { [TensionKeys.Ct] = "0.8" });
        Assert.Equal(500 / Nbr8800Tension.Resistance(ag, ag, 0.8, A572).Resistance, given.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization, 9);
        Assert.Empty(given.Pending());
    }

    [Fact]
    public void Ponta_onde_a_barra_continua_reta_nao_fica_pendente()
    {
        // Banzo dividido no nó 2 (barras 1 e 2 alinhadas, mesma seção): só as pontas externas têm ligação soldada. No nó 2
        // não há furo, então nenhuma das duas barras fica com pendência.
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 0, 0);
        var c = model.AddNode(3, 6, 0, 0);
        model.AddMember(new Member(1, a, b, W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Tie } });
        model.AddMember(new Member(2, b, c, W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Tie } });
        var welded = new NetSectionData(0, [], Welded: true);
        var results = new SteelMemberDesigner(new OuterEnds(welded)).Check(model, new Forces());

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Empty(r.Pending()));
    }

    [Fact]
    public void Ponta_livre_do_balanco_nao_fica_pendente()
    {
        // Balanço de 0,4 m soldado no pilar (nó 1, apoio aqui): no nó 2 não há barra, apoio nem ligação, nada passa por ali.
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0.4, 0, 0);
        model.AddSupport(new Support(a, [true, true, true, true, true, true]));
        model.AddMember(new Member(1, a, model.Nodes.First(n => n.Id == 2), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Tie } });
        var welded = new NetSectionData(0, [], Welded: true);
        var r = Assert.Single(new SteelMemberDesigner(new Holes(welded, null)).Check(model, new Forces()));
        Assert.Empty(r.Pending());
    }

    private sealed class OuterEnds(NetSectionData data) : INetSections
    {
        public NetSectionData? At(int member, bool atStart) => (member, atStart) is (1, true) or (2, false) ? data : null;
    }
}
