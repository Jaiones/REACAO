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
        MemberCheckResult Run(bool pretensioned)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 8, 0, 0), profile.ToCoreSection(), SteelGrades.A36.ToCoreMaterial())
            {
                Design = new MemberDesign { Pretensioned = pretensioned },
                AxialLimit = AxialLimit.TensionOnly,
            });
            return Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, 1, 0, 0, 0, 0, 0), new(8, 1, 0, 0, 0, 0, 0)])));
        }

        Assert.True(Run(false).Checks.Single(c => c.Id == "nbr8800.esbeltez").Utilization > 1);
        var tight = Run(true);
        Assert.DoesNotContain(tight.Checks, c => c.Id == "nbr8800.esbeltez");
        Assert.Contains(tight.Notes, n => n.Id == "BARRA_PRETENSIONADA");
    }
}

