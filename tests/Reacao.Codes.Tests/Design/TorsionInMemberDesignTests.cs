using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Timber;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Torção na verificação por barra: antes, qualquer momento de torção era ignorado e a barra saía "atende" (achado da
/// varredura de omissões). Perfil aberto pela tensão de Saint-Venant τ = T·t_máx/J (Timoshenko e Goodier, Teoria da
/// Elasticidade, 3. ed., cap. 10, perfis de paredes finas), tubos por 5.5.2.1 e madeira por 6.4.5 da NBR 7190-1:2022.
/// </summary>
public class TorsionInMemberDesignTests
{
    private sealed class Forces(SectionForces[] stations, double? deflection = null) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = deflection is null ? [new("ELU", true)] : [new("ELU", true), new("ELS", false)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;

        public double? Deflection(int memberId, string combination) => combination == "ELS" ? deflection : null;
    }

    private static MemberCheckResult Steel(CatalogProfile profile, Material material, IMemberDesigner designer, params SectionForces[] stations)
    {
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), profile.ToCoreSection(), material)
        {
            Design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 3 }, Bottom = new() { UnbracedLength = 3 } } },
        });
        return Assert.Single(designer.Check(model, new Forces(stations)));
    }

    private static readonly CodeSteel Mr250 = new(250e3, 400e3, 200e6, 77e6);

    [Fact]
    public void Perfil_I_com_torcao_verifica_a_tensao_de_Saint_Venant_e_nao_atende()
    {
        // Balanço de 3 m da varredura: T = 5,6 kN·m no W 200 × 26,6; τ = T·t_f/J várias vezes 0,6·f_y/γ_a1.
        var w = ProfileCatalogs.Gerdau.TryFind("W 200 x 26,6", out var p) ? p : throw new InvalidOperationException();
        var r = Steel(w, SteelGrades.MR250.ToCoreMaterial(), new SteelMemberDesigner(),
            new(0, 0, 0, 0.5, 5.6, 1.5, 0), new(3, 0, 0, 0.5, 5.6, 0, 0));

        var i = (Reacao.Catalogs.Sections.ISection)w.Section;
        var q = w.Properties;
        var tau = 5.6 * Math.Max(i.Tf, i.Tw) / q.J;
        // σ_w pelo limite superior do bimomento, B ≤ T/λ (conta à mão; conferido contra o I em cascas no OpenSees,
        // WarpingTorsionBridgeTests): σ_w = T·W_n/(λ·C_w), W_n = h_o·b_f/4, λ = √(G·J/(E·C_w)).
        var cw = q.Cw!.Value;
        var sw = 5.6 * ((i.D - i.Tf) * i.Bf / 4) / (Math.Sqrt(Mr250.G * q.J / (Mr250.E * cw)) * cw);
        // A τ da força cortante (V/V_Rd da barra, 0,5 kN) soma à da torção.
        tau += r.Checks.Single(c => c.Id == "nbr8800.cortante.z" || c.Id == "nbr8800.cortante.alma").Utilization * 0.6 * 250e3 / 1.10;
        var expected = Nbr8800Torsion.Stresses(1.5 / q.Wx + sw, tau, Mr250).Value;
        var torsion = r.Checks.Single(c => c.Id == "nbr8800.torcao");
        Assert.Equal(expected, torsion.Utilization, 9);
        Assert.True(torsion.Utilization > 1);
        Assert.Equal(CheckStatus.Fails, r.Status);
        Assert.Contains(r.Notes, n => n.Id == "TORCAO_EMPENAMENTO_LIMITE");
    }

    /// <summary>
    /// I de mesas inclinadas (IPN) com torção: antes voltava não verificado ("sem a espessura das chapas"); agora pela mesma
    /// conta do I de mesas paralelas, com a espessura média da mesa das tabelas dos fabricantes (achado do sorteio de 26/12).
    /// </summary>
    [Fact]
    public void Perfil_I_de_mesas_inclinadas_com_torcao_pela_espessura_media()
    {
        var ipn = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(x => x.Shape == ProfileShape.TaperedFlangeI && x.Properties.Cw is > 0);
        var r = Steel(ipn, SteelGrades.MR250.ToCoreMaterial(), new SteelMemberDesigner(), new(0, 0, 0, 0, 0.2, 1, 0), new(3, 0, 0, 0, 0.2, 0, 0));

        var i = (Reacao.Catalogs.Sections.TaperedISection)ipn.Section;
        var q = ipn.Properties;
        var cw = q.Cw!.Value;
        var tau = 0.2 * Math.Max(i.Tf, i.Tw) / q.J;
        var sw = 0.2 * ((i.D - i.Tf) * i.Bf / 4) / (Math.Sqrt(Mr250.G * q.J / (Mr250.E * cw)) * cw);
        Assert.Equal(Nbr8800Torsion.Stresses(1 / q.Wx + sw, tau, Mr250).Value, r.Checks.Single(c => c.Id == "nbr8800.torcao").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "TORCAO_NAO_VERIFICADA");
        Assert.Contains(r.Notes, n => n.Id == "TORCAO_EMPENAMENTO_LIMITE");
    }

    /// <summary>
    /// U laminado com torção: o empenamento entra pelo mesmo limite do bimomento, com W_n da ponta da mesa pela linha média
    /// (Seaburg e Carter, AISC Design Guide 9, apêndice C). À mão, com b = b_f − t_w/2 e h = d − t_f: e = 3·b²·t_f/(6·b·t_f + h·t_w)
    /// e W_n = h·(b − e)/2.
    /// </summary>
    [Fact]
    public void Perfil_U_com_torcao_soma_o_empenamento()
    {
        var upn = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(x => x.Shape == ProfileShape.TaperedFlangeChannel && x.Properties.Cw is > 0);
        var r = Steel(upn, SteelGrades.MR250.ToCoreMaterial(), new SteelMemberDesigner(), new(0, 0, 0, 0, 0.05, 0.5, 0), new(3, 0, 0, 0, 0.05, 0, 0));

        var u = (Reacao.Catalogs.Sections.TaperedChannelSection)upn.Section;
        var q = upn.Properties;
        var (b, h, cw) = (u.Bf - u.Tw / 2, u.D - u.Tf, q.Cw!.Value);
        var e = 3 * b * b * u.Tf / (6 * b * u.Tf + h * u.Tw);
        var sw = 0.05 * (h * (b - e) / 2) / (Math.Sqrt(Mr250.G * q.J / (Mr250.E * cw)) * cw);
        Assert.True(b > 2 * e);
        Assert.Equal(Nbr8800Torsion.Stresses(0.5 / q.Wx + sw, 0.05 * Math.Max(u.Tf, u.Tw) / q.J, Mr250).Value, r.Checks.Single(c => c.Id == "nbr8800.torcao").Utilization, 9);
        Assert.Contains(r.Notes, n => n.Id == "TORCAO_EMPENAMENTO_LIMITE");
        Assert.DoesNotContain(r.Notes, n => n.Id == PendingChecks.TorsionWarpingUnchecked);
    }

    /// <summary>
    /// I monossimétrico: antes voltava não verificado. Mesas de larguras diferentes, ω_n na ponta da mesa mais longe do centro
    /// de cisalhamento.
    /// </summary>
    [Fact]
    public void Perfil_I_monossimetrico_com_torcao_soma_o_empenamento()
    {
        var vsm = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(x => x.Section is Reacao.Catalogs.Sections.MonosymmetricISection);
        var r = Steel(vsm, SteelGrades.MR250.ToCoreMaterial(), new SteelMemberDesigner(), new(0, 0, 0, 0, 0.1, 1, 0), new(3, 0, 0, 0, 0.1, 0, 0));

        var s = (Reacao.Catalogs.Sections.MonosymmetricISection)vsm.Section;
        var q = vsm.Properties;
        var (h0, sc) = (s.D - (s.Tfs + s.Tfi) / 2, q.ShearCenterY!.Value - s.Tfi / 2);
        var wn = Math.Max(sc * s.Bfi / 2, (h0 - sc) * s.Bfs / 2);
        var sw = 0.1 * wn * Math.Sqrt(Mr250.E / (Mr250.G * q.J * q.Cw!.Value));
        Assert.Equal(Nbr8800Torsion.Stresses(1 / q.Wx + sw, 0.1 * new[] { s.Tfs, s.Tfi, s.Tw }.Max() / q.J, Mr250).Value, r.Checks.Single(c => c.Id == "nbr8800.torcao").Utilization, 9);
        Assert.Contains(r.Notes, n => n.Id == "TORCAO_EMPENAMENTO_LIMITE");
    }

    [Fact]
    public void Ruido_de_torcao_nao_cria_verificacao()
    {
        var w = ProfileCatalogs.Gerdau.TryFind("W 200 x 26,6", out var p) ? p : throw new InvalidOperationException();
        var r = Steel(w, SteelGrades.MR250.ToCoreMaterial(), new SteelMemberDesigner(), new(0, 0, 0, 1, 1e-9, 1, 0), new(3, 0, 0, 1, 1e-9, 0, 0));

        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr8800.torcao");
    }

    [Fact]
    public void Tubo_circular_com_torcao_usa_5_5_2_1()
    {
        var tube = ProfileCatalogs.ArcelorMittalTubesAndColdFormed.TryFind("Tubo Ø 114,30 x 3,00", out var p) ? p : throw new InvalidOperationException();
        var r = Steel(tube, SteelGrades.A572Grade50.ToCoreMaterial(), new SteelMemberDesigner(), new(0, 0, 0, 0, 2, 0, 0), new(3, 0, 0, 0, 2, 0, 0));

        var c = (Reacao.Catalogs.Sections.CircularTubeSection)tube.Section;
        var trd = Nbr8800Torsion.CircularTube(c.D, c.T, 3, new CodeSteel(345e3, 450e3, 200e6, 77e6)).Value;
        Assert.Equal(2 / trd, r.Checks.Single(x => x.Id == "nbr8800.torcao").Utilization, 9);
    }

    [Fact]
    public void Formado_a_frio_com_torcao_volta_nao_verificado()
    {
        var ue = ProfileCatalogs.All.SelectMany(c => c.Families).First(f => f.Shape == ProfileShape.ColdFormedLippedChannel).Profiles.MaxBy(q => q["bw"])!;
        var r = Steel(ue, SteelGrades.A572Grade50.ToCoreMaterial(), new SteelMemberDesigner(), new(0, 0, 0, 0.5, 0.3, 1, 0), new(3, 0, 0, 0.5, 0.3, 0, 0));

        Assert.Contains(r.Notes, n => n.Id == "TORCAO_NAO_VERIFICADA" && n.Kind == CriteriaIssueKind.Error);
        Assert.Equal(CheckStatus.NotChecked, r.Status);
    }

    [Fact]
    public void Formado_a_frio_com_torcao_de_ruido_do_portico_3D_e_verificado()
    {
        var ue = ProfileCatalogs.All.SelectMany(c => c.Families).First(f => f.Shape == ProfileShape.ColdFormedLippedChannel).Profiles.MaxBy(q => q["bw"])!;
        var r = Steel(ue, SteelGrades.A572Grade50.ToCoreMaterial(), new SteelMemberDesigner(), new(0, 0, 0, 0.5, 3e-4, 1, 0), new(3, 0, 0, 0.5, 3e-4, 0, 0));

        Assert.DoesNotContain(r.Notes, n => n.Id == "TORCAO_NAO_VERIFICADA");
        Assert.NotEqual(CheckStatus.NotChecked, r.Status);
    }

    [Fact]
    public void Formado_a_frio_esbelto_falha_pelo_limite_de_200()
    {
        // Balanço de 10 m comprimido da varredura: KL/r ≫ 200 deve reprovar, não só aparecer na trilha.
        var ue = ProfileCatalogs.All.SelectMany(c => c.Families).First(f => f.Shape == ProfileShape.ColdFormedLippedChannel).Profiles.MinBy(q => q["bw"])!;
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 10, 0, 0), ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { BucklingY = new BucklingAxis { Factor = 2 }, BucklingZ = new BucklingAxis { Factor = 2 } },
        });
        var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, -0.3, 0, 0, 0, 0, 0), new(10, -0.3, 0, 0, 0, 0, 0)])));

        var slender = r.Checks.Single(c => c.Id == "nbr14762.esbeltez.compressao");
        Assert.True(slender.Utilization > 1);
        Assert.Equal(CheckStatus.Fails, r.Status);
    }

    [Fact]
    public void Madeira_quadrada_com_torcao_pela_elasticidade()
    {
        // Seção quadrada: τ_máx = T/(0,208·b³) (Timoshenko e Goodier, 3. ed., Tabela 10.1); a fórmula de Roark dá o mesmo a 0,1 %.
        var model = new StructuralModel();
        var b = 0.15;
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), new Section("15x15", b * b, Math.Pow(b, 4) / 12, Math.Pow(b, 4) / 12, 0.0),
            TimberClasses.D30.ToCoreMaterial(TimberClasses.D30.E0Mean / 16)));
        var r = Assert.Single(new TimberMemberDesigner().Check(model, new Forces([new(0, 0, 0, 0, 1, 0, 0), new(3, 0, 0, 0, 1, 0, 0)])));

        var fvd = Nbr7190.Strengths(TimberClasses.D30, TimberLoadClass.Long, 1, TimberProduct.Solid).Fvd;
        var torsion = r.Checks.Single(c => c.Id == "nbr7190.torcao");
        Assert.Equal(1 / (0.208 * b * b * b) / fvd, torsion.Utilization, 2);
    }

    [Fact]
    public void Viga_sem_combinacao_de_servico_fica_pendente()
    {
        // Projeto real (02/01/2027) sem nenhuma combinação de serviço: a viga de aço saía "atende" só com nota; agora é
        // pendência SEM_SERVICO, como no concreto (NBR 8800, Anexo B: a flecha é do estado-limite de serviço).
        var w = ProfileCatalogs.Gerdau.TryFind("W 200 x 26,6", out var p) ? p : throw new InvalidOperationException();
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), w.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 3 }, Bottom = new() { UnbracedLength = 3 } } },
        });
        var beam = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, 0, 0, 1, 0, 0, 0), new(1.5, 0, 0, 0, 0, 1, 0)])));

        Assert.DoesNotContain(beam.Notes, n => n.Id == "FLECHA_NAO_VERIFICADA");
        Assert.Contains(beam.Notes, n => n.Id == "SEM_SERVICO" && PendingChecks.IsPending(n));
    }

    [Fact]
    public void Viga_sem_limite_de_flecha_avisa_que_a_flecha_nao_foi_verificada()
    {
        // Sem limite no critério a flecha não é inventada (o exemplo completo tem vigas sem limite): a barra recebe a nota,
        // e a viga também a de vibração.
        var w = ProfileCatalogs.Gerdau.TryFind("W 200 x 26,6", out var p) ? p : throw new InvalidOperationException();
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), w.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 3 }, Bottom = new() { UnbracedLength = 3 } } },
        });
        var beam = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, 0, 0, 1, 0, 0, 0), new(1.5, 0, 0, 0, 0, 1, 0)], 0.010)));

        Assert.DoesNotContain(beam.Checks, c => c.Id == "nbr8800.flecha.total");
        Assert.Contains(beam.Notes, n => n.Id == "FLECHA_NAO_VERIFICADA");
        Assert.Contains(beam.Notes, n => n.Id == "VIBRACAO_NAO_VERIFICADA");
    }

    [Fact]
    public void Viga_tubular_nao_recebe_as_notas_de_fadiga_e_vibracao()
    {
        // As notas genéricas de fadiga e vibração são das vigas de piso em perfil I; em tubo (banzo de treliça, torre) só
        // poluíam a lista (varredura dos modelos de teste, 25/12).
        var tube = ProfileCatalogs.ArcelorMittalTubesAndColdFormed.TryFind("Tubo 100 x 50 x 2,00", out var t) ? t : throw new InvalidOperationException();
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), tube.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
        });
        var beam = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, 0, 0, 1, 0, 0, 0), new(1.5, 0, 0, 0, 0, 1, 0)])));

        Assert.NotEmpty(beam.Checks);
        Assert.DoesNotContain(beam.Notes, n => n.Id is "FADIGA_NAO_VERIFICADA" or "VIBRACAO_NAO_VERIFICADA");
    }
}
