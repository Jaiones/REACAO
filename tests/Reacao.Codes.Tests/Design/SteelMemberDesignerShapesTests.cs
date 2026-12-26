using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Fachada de dimensionamento com U laminado e cantoneira simples (NBR 8800:2024: 5.2, 5.3.5.2, 5.3.5.4, 5.4.2 e
/// Anexo D). A fachada só monta a seção e chama as funções da norma, que têm testes próprios; aqui se confere que o
/// aproveitamento é o da função chamada direto. Esforços da viga biapoiada: M = qL²/8 no meio e V = qL/2 nas pontas
/// (solução fechada, Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
/// </summary>
public class SteelMemberDesignerShapesTests
{
    private static readonly CodeSteel A36 = new(250e3, 400e3, 200e6, 77e6);

    private static CatalogProfile Find(string designation) =>
        ProfileCatalogs.Nbr15980.TryFind(designation, out var p) || ProfileCatalogs.ArcelorMittalRolled.TryFind(designation, out p) ? p : throw new InvalidOperationException(designation);

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Check(Section section, SectionForces[] stations, double length = 4, AxialLimit limit = AxialLimit.None)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, length, 0, 0);
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = length }, Bottom = new() { UnbracedLength = length } } };
        model.AddMember(new Member(1, a, b, section, SteelGrades.A36.ToCoreMaterial()) { Design = design, AxialLimit = limit });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    [Fact]
    public void U_laminado_em_pe_usa_o_U_do_Anexo_D_e_a_flexo_torcao()
    {
        var profile = Find("U 152 x 12,2");
        var u = (Reacao.Catalogs.Sections.TaperedChannelSection)profile.Section;
        var q = profile.Properties;
        var s = new Reacao.Codes.Nbr.ISection(u.D, u.Bf, u.Tf, u.Tw, u.D - 2 * u.Tf - 2 * u.RootRadius, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx, Channel: true);
        SectionForces[] span = [new(0, -20, 0, 4, 0, 0, 0), new(2, -20, 0, 0, 0, 4, 0), new(4, -20, 0, -4, 0, 0, 0)];

        var r = Check(profile.ToCoreSection() with { AxisOnLocalY = SectionAxis.X }, span);

        Assert.Equal(SteelDesignCode.Nbr8800, r.Code);
        Assert.Equal(4 / Nbr8800Flexure.Resistance(s, A36, 4).Resistance, r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 9);
        Assert.Equal(4 / Nbr8800Flexure.Shear(s, A36).Resistance, r.Checks.Single(c => c.Id == "nbr8800.cortante.alma").Utilization, 9);
        var compression = r.Checks.Single(c => c.Id == "nbr8800.compressao");
        Assert.Contains(compression.Trail.All(), t => t.Norm?.Item == "5.3.5.2");
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.interacao");
    }

    [Fact]
    public void Cantoneira_tirante_escora_e_com_momento_pela_AISC()
    {
        var profile = Find("L 50,80 x 4,76");
        var q = profile.Properties;

        var tie = Check(profile.ToCoreSection(), [new(0, 30, 0, 0, 0, 0, 0), new(2.5, 30, 0, 0, 0, 0, 0)], 2.5);
        Assert.Equal(30 / (q.Area * 250e3 / 1.10), tie.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization, 9);
        // Esbeltez (5.2.8.1) com o raio de giração mínimo, do eixo principal menor, e não com os eixos paralelos às abas.
        Assert.Equal(2.5 / q.Rmin, tie.Checks.Single(c => c.Id == "nbr8800.esbeltez").Trail.Value, 9);
        Assert.Equal(CheckStatus.Ok, tie.Status);

        var strut = Check(profile.ToCoreSection(), [new(0, -10, 0, 0, 0, 0, 0), new(2, -10, 0, 0, 0, 0, 0)], 2);
        var a = (Reacao.Catalogs.Sections.AngleSection)profile.Section;
        var angle = new BuiltUpSections.Angle(q.Area, q.Ix, q.Iy, q.CentroidX, q.CentroidY, q.J, a.A, a.B, a.T, q.Rmin);
        Assert.Equal(10 / Nbr8800Compression.SingleAngle(angle, 2, A36).Resistance, strut.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 9);
        Assert.Contains(strut.Notes, n => n.Id == "CANTONEIRA_UMA_ABA");

        var bent = Check(profile.ToCoreSection(), [new(0, 10, 0, 0, 0, 0.1, 0)], 3);
        // Com momento, a flexão vai pela AISC 360-22, F10 (decisão do João em 22/12; Aisc360SingleAngleTests).
        Assert.Contains(bent.Notes, n => n.Id == "CANTONEIRA_FLEXAO_AISC");
        Assert.Contains(bent.Checks, c => c.Id.StartsWith("aisc360.flexao", StringComparison.Ordinal));
    }

    /// <summary>
    /// L_v do tubo circular (5.4.3.6) é a distância entre a cortante máxima e a nula: na viga biapoiada com carga uniforme
    /// (V = qL/2 nas pontas e zero no meio; Martha, Análise de Estruturas, 2. ed., cap. 3), L_v = L/2. Sem cortante nula
    /// (cortante constante), o comprimento todo.
    /// </summary>
    [Fact]
    public void Tubo_circular_usa_L_v_entre_cortante_maxima_e_nula()
    {
        var tube = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Shape == ProfileShape.CircularTube && p.Designation == "Tubo Ø 114,30 x 3,00");
        var c = (Reacao.Catalogs.Sections.CircularTubeSection)tube.Section;
        var r = Check(tube.ToCoreSection(), [new(0, 0, 0, 20, 0, 0, 0), new(2, 0, 0, 0, 0, 20, 0), new(4, 0, 0, -20, 0, 0, 0)], 4);
        Assert.Equal(20 / Nbr8800Shear.CircularTube(c.D, c.T, 2, A36).Resistance, r.Checks.Single(x => x.Id == "nbr8800.cortante.z").Utilization, 9);

        var constant = Check(tube.ToCoreSection(), [new(0, 0, 0, 20, 0, 0, 0), new(4, 0, 0, 20, 0, 80, 0)], 4);
        Assert.Equal(20 / Nbr8800Shear.CircularTube(c.D, c.T, 4, A36).Resistance, constant.Checks.Single(x => x.Id == "nbr8800.cortante.z").Utilization, 9);
    }

    /// <summary>
    /// Cortante na cantoneira simples, que 5.4.3 não trata: cada componente na aba paralela a ele, como a mesa de 5.4.3.5
    /// (a mesma conta da AISC 360-22, G3): L 50,80 x 4,76 em A36, b/t = 10,7 ≤ λ_p = 1,10·√(1,2·E/f_y) = 34,1, logo
    /// V_Rd = 0,60·b·t·f_y/γ_a1 = 0,60·0,0508·0,00476·250 000/1,10 = 32,97 kN (solução fechada, NBR 8800:2024, 5.4.3.1).
    /// Antes ficava sem verificação e saía "atende" (sorteio de 26/12).
    /// </summary>
    [Fact]
    public void Cantoneira_simples_verifica_o_cortante_em_cada_aba()
    {
        var profile = Find("L 50,80 x 4,76");
        var a = (Reacao.Catalogs.Sections.AngleSection)profile.Section;
        var r = Check(profile.ToCoreSection(), [new(0, 0, 6, -9, 0, 0, 0), new(2, 0, 6, -9, 0, 0, 0)], 2);

        var rd = 0.60 * a.A * a.T * 250e3 / 1.10;
        Assert.Equal(32.97, rd, 2);
        Assert.Equal(9 / rd, r.Checks.Single(c => c.Id == "nbr8800.cortante.z").Utilization, 9);
        Assert.Equal(6 / (0.60 * a.B * a.T * 250e3 / 1.10), r.Checks.Single(c => c.Id == "nbr8800.cortante.y").Utilization, 9);
    }

    private sealed class Tower(bool space) : INetSections
    {
        public NetSectionData? At(int member, bool atStart) => new(0.0175, [new NetChain([0.00476], [])], 0.05, 0.014) { SpaceTruss = space && atStart };
    }

    [Fact]
    public void Cantoneira_de_torre_pela_trelica_espacial_e_perna_pelos_eixos_principais()
    {
        var profile = Find("L 50,80 x 4,76");
        var q = profile.Properties;
        var a = (Reacao.Catalogs.Sections.AngleSection)profile.Section;
        var angle = new BuiltUpSections.Angle(q.Area, q.Ix, q.Iy, q.CentroidX, q.CentroidY, q.J, a.A, a.B, a.T, q.Rmin);
        SectionForces[] push = [new(0, -10, 0, 0, 0, 0, 0), new(2, -10, 0, 0, 0, 0, 0)];
        MemberCheckResult Run(bool space, MemberRole role)
        {
            var model = new StructuralModel();
            var n1 = model.AddNode(1, 0, 0, 0);
            var n2 = model.AddNode(2, 2, 0, 0);
            model.AddMember(new Member(1, n1, n2, profile.ToCoreSection(), SteelGrades.A36.ToCoreMaterial()) { Design = new MemberDesign { Role = role } });
            return Assert.Single(new SteelMemberDesigner(new Tower(space)).Check(model, new Forces(push)));
        }

        // Diagonal de torre (nó com barras em dois planos numa ponta): comprimento equivalente de 5.3.5.4.3.
        var brace = Run(true, MemberRole.Brace);
        Assert.Equal(10 / Nbr8800Compression.SingleAngle(angle, 2, A36, spaceTruss: true).Resistance, brace.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 9);
        Assert.Contains(brace.Checks.Single(c => c.Id == "nbr8800.compressao").Trail.All(), t => t.Norm?.Item == "5.3.5.4.3");
        // Treliça plana: 5.3.5.4.2, como antes.
        var plane = Run(false, MemberRole.Brace);
        Assert.Contains(plane.Checks.Single(c => c.Id == "nbr8800.compressao").Trail.All(), t => t.Norm?.Item == "5.3.5.4.2");

        // Perna: carregada pelas duas abas, sem o comprimento equivalente; flexão e flexo-torção nos eixos principais.
        var leg = Run(true, MemberRole.Column);
        var principal = Nbr8800Compression.AnglePrincipal(angle).Section;
        var expected = Nbr8800Compression.Resistance(principal with
        {
            Elements = [new PlateElement("aba vertical", a.A, a.T, PlateGroup.AL3), new PlateElement("aba horizontal", a.B, a.T, PlateGroup.AL3)],
        }, new UnbracedLengths(2, 2, 2), A36).Resistance;
        Assert.Equal(10 / expected, leg.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 9);
        Assert.DoesNotContain(leg.Checks.Single(c => c.Id == "nbr8800.compressao").Trail.All(), t => t.Norm?.Item?.StartsWith("5.3.5.4", StringComparison.Ordinal) == true);
        Assert.Contains(leg.Notes, n => n.Id == "CANTONEIRA_PERNA");
        // Não passa da flambagem elástica pelo eixo principal menor (Euler, π²·E·A·r_min²/L², raio do catálogo).
        var nLeg = 10 / leg.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization;
        Assert.True(nLeg < Math.PI * Math.PI * 200e6 * q.Area * q.Rmin * q.Rmin / 4 / 1.10 * 1.05);
    }

    [Fact]
    public void Secao_sem_referencia_ao_catalogo_acha_o_perfil_pelo_nome_e_pela_area()
    {
        var profile = Find("U 152 x 12,2");
        var section = profile.ToCoreSection() with { Profile = null };

        var r = Check(section, [new(0, 0, 0, 0, 0, 2, 0)]);

        Assert.Contains(r.Notes, n => n.Id == "PERFIL_PELO_NOME");
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.flexao.x");
        Assert.Equal("SECAO_SEM_CATALOGO", Check(section with { Name = "Perfil inventado" }, [new(0, 0, 0, 0, 0, 2, 0)]).Notes.Single().Id);
    }

    /// <summary>
    /// Barra redonda de linha de corrente, só tração (NBR 8800:2024): escoamento A_g·f_y/1,10 (5.2.2), parte rosqueada
    /// min(0,75·A_b·f_u/1,35; A_b·f_y/1,10) (6.3.3.1) e L/r com r = d/4 (5.2.8.1). Contas à mão com d da área do catálogo.
    /// </summary>
    [Fact]
    public void Barra_redonda_de_corrente_so_tracao()
    {
        var profile = ProfileCatalogs.All.SelectMany(c => c.Families).First(f => f.Shape == ProfileShape.RoundBar).Profiles.MinBy(q => q.Properties.Area)!;
        var area = profile.Properties.Area;
        var d = Math.Sqrt(4 * area / Math.PI);
        var r = Check(profile.ToCoreSection(), [new(0, 3, 0, 0, 0, 0, 0), new(1.5, 3, 0, 0, 0, 0, 0)], 1.5);

        Assert.Equal(3 / (area * 250e3 / 1.10), r.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization, 9);
        Assert.Equal(3 / Math.Min(0.75 * area * 400e3 / 1.35, area * 250e3 / 1.10), r.Checks.Single(c => c.Id == "nbr8800.tracao.rosca").Utilization, 9);
        Assert.Equal(1.5 / (d / 4) / 300, r.Checks.Single(c => c.Id == "nbr8800.esbeltez").Utilization, 9);

        var pushed = Check(profile.ToCoreSection(), [new(0, -1, 0, 0, 0, 0, 0)], 1.5);
        Assert.Contains(pushed.Notes, n => n.Id == "BARRA_REDONDA_SO_TRACAO");
    }

    /// <summary>
    /// Corrente gerada (só de tração) com o peso próprio no vão: a compressão do par frouxo vira zero e o momento entra na
    /// interação 5.5.1.2 com M_Rd da seção circular cheia, Z = d³/6 (D.2.5). N/N_Rd &lt; 0,2: N/(2·N_Rd) + M/M_Rd.
    /// </summary>
    [Fact]
    public void Corrente_so_de_tracao_com_peso_proprio_soma_a_flexao()
    {
        var profile = ProfileCatalogs.All.SelectMany(c => c.Families).First(f => f.Shape == ProfileShape.RoundBar).Profiles.MinBy(q => q.Properties.Area)!;
        var area = profile.Properties.Area;
        var d = Math.Sqrt(4 * area / Math.PI);
        var r = Check(profile.ToCoreSection(), [new(0, -0.2, 0.01, 0, 0, 0, 0), new(0.75, 1, 0, 0, 0, 0.002, 0), new(1.5, 1, -0.01, 0, 0, 0, 0)], 1.5, AxialLimit.TensionOnly);

        Assert.DoesNotContain(r.Notes, n => n.Id == "BARRA_REDONDA_SO_TRACAO");
        var nrd = area * 250e3 / 1.10;
        var mrd = Math.Min(d * d * d / 6, 1.5 * Math.PI * d * d * d / 32) * 250e3 / 1.10;
        Assert.Equal(1 / (2 * nrd) + 0.002 / mrd, r.Checks.Single(c => c.Id == "nbr8800.interacao").Utilization, 9);
        Assert.Contains(r.Notes, n => n.Id == "BARRA_REDONDA_PESO_PROPRIO");

        var plain = Check(profile.ToCoreSection(), [new(0.75, 1, 0, 0, 0, 0.002, 0)], 1.5);
        Assert.Contains(plain.Notes, n => n.Id == "BARRA_REDONDA_SO_TRACAO");
    }
    [Fact]
    public void Barra_redonda_pre_tensionada_fica_fora_do_limite_de_300_com_a_condicao_na_nota()
    {
        // NBR 8800:2024, 5.2.8.1: o limite L/r ≤ 300 não vale para a barra redonda montada com pré-tensão. Barra de 8 m
        // com r = d/4 passa de 300 sem a marca e fica dispensada com ela.
        var profile = ProfileCatalogs.All.SelectMany(c => c.Families).First(f => f.Shape == ProfileShape.RoundBar).Profiles.MinBy(q => q.Properties.Area)!;
        MemberCheckResult Run(bool pretensioned, double moment = 0)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 8, 0, 0), profile.ToCoreSection(), SteelGrades.A36.ToCoreMaterial())
            {
                Design = new MemberDesign { Pretensioned = pretensioned },
                AxialLimit = AxialLimit.TensionOnly,
            });
            return Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, 1, 0, 0, 0, 0, 0), new(4, 1, 0, 0, 0, moment, 0), new(8, 1, 0, 0, 0, 0, 0)])));
        }

        Assert.True(Run(false).Checks.Single(c => c.Id == "nbr8800.esbeltez").Utilization > 1);
        var tight = Run(true);
        Assert.DoesNotContain(tight.Checks, c => c.Id == "nbr8800.esbeltez");
        Assert.Contains(tight.Notes, n => n.Id == "BARRA_PRETENSIONADA");

        // O momento q·L²/8 do peso próprio da análise linear não existe na barra pré-tensionada (ela trabalha como cabo).
        Assert.Contains(Run(false, 0.01).Checks, c => c.Id == "nbr8800.flexao");
        var bent = Run(true, 0.01);
        Assert.DoesNotContain(bent.Checks, c => c.Id is "nbr8800.flexao" or "nbr8800.interacao");
        Assert.Contains(bent.Notes, n => n.Id == "BARRA_PRETENSIONADA_PESO_PROPRIO");
    }
}

