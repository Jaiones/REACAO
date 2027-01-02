using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Contraventamento com cartela e emenda de tubo (catálogo de ligações clássicas, itens 4 e 5; ADR 0165).</summary>
public class BracingDesignTests
{
    /// <summary>
    /// SCI P358 (2014), item 6.9, exemplo 5 (emenda de tubo CHS 273 × 6,3 à tração, p. 231-235): chapa de 20 mm com
    /// f_y = 265 MPa, e₁ = 53,5 mm, e₂ = 50 mm, 8 parafusos M24 8.8 (F_t,Rd = 203 kN), γ_M0 = 1,0. O livro dá f₃ = 6,19,
    /// chapa 1030 kN e chapa com parafusos 1061 kN.
    /// </summary>
    /// <summary>
    /// Cartela comprimida soldada numa borda, na largura de Whitmore, com K = 1,2 (elemento comprimido, NBR 8800:2024
    /// 6.5.4 com 5.3): conferida com o colapso no OpenSees da ponte do Reação (cascas J2, grandes deslocamentos, desvio
    /// inicial livre/200, f_y/1,1), em quatro cartelas de diagonal tubular (espessura, comprimento livre, largura de
    /// Whitmore, colapso): 8 mm, 140, 270 mm, 348 kN; 8 mm, 177, 390 mm, 462 kN; 8 mm, 213, 520 mm, 495 kN;
    /// 12,5 mm, 213, 290 mm, 673 kN. Com o A36 da cartela fica de 6% abaixo a 7% acima; com K = 0,65 passava até 56% acima.
    /// </summary>
    [Theory]
    [InlineData(0.008, 0.140, 0.270, 348)]
    [InlineData(0.008, 0.177, 0.390, 462)]
    [InlineData(0.008, 0.213, 0.520, 495)]
    [InlineData(0.0125, 0.213, 0.290, 673)]
    public void Cartela_comprimida_com_K_1_2_confere_com_o_OpenSees(double t, double free, double width, double collapse)
    {
        var steel = ConnectionMaterials.Steel(BracingDesign.Steel);
        var rd = Nbr8800Connections.ElementCompression(width * t, BracingDesign.WhitmoreK * free, t / Math.Sqrt(12), steel).Resistance;
        Assert.InRange(rd / collapse, 0.90, 1.07);
        Assert.True(Nbr8800Connections.ElementCompression(width * t, 0.65 * free, t / Math.Sqrt(12), steel).Resistance / collapse > 1.08);
    }

    [Fact]
    public void Emenda_de_tubo_confere_com_o_exemplo_5_do_P358()
    {
        var f3 = BracingDesign.TubeEndPlateFactor(0.273, 0.0063, 0.0535);
        Assert.Equal(6.19, f3, 2);
        Assert.Equal(1030, BracingDesign.TubeEndPlate(0.020, 265e3, f3, 1.0), 1.5); // o livro arredonda f₃ e trunca
        Assert.Equal(1061, BracingDesign.TubeEndPlateBolts(8, 203, f3, 0.273, 0.0535, 0.050), 1.5);
    }

    /// <summary>
    /// SCI P358 (2014), item 6.9, exemplo 4 (emenda de tubo RHS 200 × 100 × 8 à tração, p. 227-230): chapa de 25 mm com
    /// f_y = 265 MPa, 6 parafusos M24 8.8 (F_t,Rd = 203 kN, furo de 26 mm), p = 90 mm, e₁ = 55 mm, e₂ = 50 mm, γ_M0 = 1,0.
    /// O livro dá δ = 0,711, K = 8,55, α = 1,374 e F_Rd = 867 kN.
    /// </summary>
    [Fact]
    public void Emenda_de_tubo_retangular_confere_com_o_exemplo_4_do_P358()
    {
        Assert.Equal(867, BracingDesign.BoxEndPlate(6, 0.025, 265e3, 0.024, 0.026, 0.090, 0.055, 0.050, 0.008, 203), 1.5);
    }

    /// <summary>
    /// SCI P358 (2014), item 8.5, passos 1 a 5, conta fechada: chapa 100 × 8 mm com L_tab = 0, cartela 200 × 10 mm com
    /// L_guss = 50 mm, sobreposição de 150 mm, f_y = 250 MPa. I_tab = 4,267e−9, I_lap = 7,29e−8, I_guss = 1,667e−8 m⁴;
    /// β_tab = 0,7966; e = 9 mm; N_tab = 0,1·250e3·0,008²/[(5·1,2·0,009·0,7966 + 0,008)·1,10] = 28,51 kN e
    /// N_guss = 216,6 kN. Só a cartela (β = 1): 0,2·250e3·0,01²/[(0,054 + 0,01)·1,10] = 71,02 kN.
    /// </summary>
    [Fact]
    public void Flambagem_da_cartela_pelas_linhas_de_plastificacao()
    {
        var s = new Codes.Nbr.SteelGrade(250e3, 400e3);
        var both = BracingDesign.LapBuckling(0.1, 0.008, 0, s, 0.2, 0.010, 0.05, s, 0.15, 20);
        Assert.Equal(28.51, both.Value, 2);
        Assert.True(both.Verdict!.Ok);
        var gusset = BracingDesign.LapBuckling(0.1, 0.008, 0, s, 0.2, 0.010, 0.05, s, 0.15, 80, gussetOnly: true);
        Assert.Equal(71.02, gusset.Value, 2);
        Assert.False(gusset.Verdict!.Ok);
    }

    private static readonly BraceSection Angle = new(BraceShape.Angle, 0.00118, 0.0635, 0.00635, 0.0175, 0.0635);
    private static readonly BraceGeometry Simple = new(0.1, 0.135, 0.26, 0.1, 0.11, 0.11, 0.12, 0.02);

    /// <summary>
    /// Parafuso A325 de 16 mm em corte simples com rosca (NBR 8800:2024, 6.3.3.2-a): 0,45·π·0,016²/4·830 MPa/1,35 =
    /// 55,6 kN; duas unidades passam com 100 kN e não com 120 kN.
    /// </summary>
    [Fact]
    public void Diagonal_parafusada_confere_o_corte_dos_parafusos()
    {
        var l = new BraceLayout(2, 0.016, 0.05, 0.035, 0.0125, 0, 0, 0.008);
        var trail = BracingDesign.Check(Angle, l, Simple, "MR 250", 100, 0);
        var bolt = trail.All().First(x => x.Title == "Parafuso, corte simples");
        Assert.Equal(55.6, bolt.Value, 1);
        Assert.True(bolt.Verdict!.Ok);
        Assert.False(BracingDesign.Check(Angle, l, Simple, "MR 250", 120, 0).All().First(x => x.Title == "Parafuso, corte simples").Verdict!.Ok);
    }

    [Fact]
    public void Escada_sobe_ate_passar()
    {
        BraceGeometry G(BraceLayout l) => new(0.05, 0.05 + l.EndDistance, 0.05 + 2 * l.EndDistance + (l.Bolts - 1) * l.Pitch, 0.05, 0.12,
            Math.Min(0.12, 2 * (l.Bolts - 1) * l.Pitch * Math.Tan(Math.PI / 6)), 0.13, 0.02);
        var light = BracingDesign.Size(Angle, G, "MR 250", 30, 10, welded: false);
        var heavy = BracingDesign.Size(Angle, G, "MR 250", 150, 30, welded: false);
        Assert.True(BracingDesign.Check(Angle, heavy, G(heavy), "MR 250", 150, 30).Verdict!.Ok);
        Assert.True(heavy.Bolts * heavy.Diameter * heavy.Diameter > light.Bolts * light.Diameter * light.Diameter);
    }

    internal static Section Profile(ProfileShape shape, double min, double max, string key)
    {
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .Where(x => x.p.Shape == shape && x.p.Dimensions.TryGetValue(key, out var v) && v >= min && v <= max && x.p.Dimensions.GetValueOrDefault("t", 10) >= 4).OrderBy(x => x.p.Dimensions[key]).First();
        return new Section(p.Designation, 0.0015, 1e-6, 1e-6, 1e-8) { Profile = new CatalogReference(catalog.Name, p.Designation) };
    }

    /// <summary>Pilar e viga I com uma diagonal do pé do pilar vizinho até o nó viga-pilar.</summary>
    internal static StructuralModel Frame(Section brace, MemberDesign? design = null)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section I(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var top = model.AddNode(1, 0, 0, 4);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), top, I("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(3, 6, 0, 4), I("VS 450 x 51"), steel));
        var diagonal = new Member(3, model.AddNode(4, 6, 0, 0), top, brace, steel) { Design = design };
        model.AddMember(diagonal);
        return model;
    }

    /// <summary>
    /// Cantoneira simples L 63,5 × 6,35 parafusada na cartela: a linha de furos fica no meio da aba ligada (31,75 mm do
    /// dorso), e não no centroide (uns 17,6 mm), onde a porca de 16 mm (27 mm entre faces) bateria na outra aba. É o furo
    /// que o rasgamento da aba já supunha (achado da frente Revit no galpão da v1.0, 27/12).
    /// </summary>
    [Fact]
    public void Parafusos_da_cantoneira_ficam_no_meio_da_aba()
    {
        var angle = ProfileCatalogs.FindAll("L 63,50 x 6,35").First().ToCoreSection();
        var model = Frame(angle, new MemberDesign { Role = MemberRole.Brace });
        var c = Assert.IsType<GenericConnection>(BracingTemplates.Generate(model, new ConnectionPreference()).Connections.Single(x => x.SupportedMember == 3 || x.SupportingMember == 3
            || (x as GenericConnection)?.OtherMembers?.Contains(3) == true));
        var bolts = c.Operations.OfType<BoltOperation>().Single(b => b.Parts.Contains(-3));
        var s = BracingDesign.Section(model.GetMember(3))!;
        Assert.Equal(0.0635 / 2 - (0.0635 * 0.0635 / 2 + (0.0635 - 0.00635) * 0.00635 / 2) / (2 * 0.0635 - 0.00635), s.LegOffset, 9);
        var b = angle.Bounds!;
        var (v, heel, tip) = bolts.At.Plane == PartPlane.XZ ? (bolts.At.Z, Math.Min(Math.Abs(b.ZMin), Math.Abs(b.ZMax)), Math.Max(Math.Abs(b.ZMin), Math.Abs(b.ZMax)))
            : (bolts.At.Y, Math.Min(Math.Abs(b.YMin), Math.Abs(b.YMax)), Math.Max(Math.Abs(b.YMin), Math.Abs(b.YMax)));
        Assert.Equal(s.LegOffset, Math.Abs(v), 3);
        Assert.Equal(0.0635 / 2, heel + Math.Abs(v), 9);
        Assert.True(heel + Math.Abs(v) - 0.00635 > 0.027 / 2, "a porca bate na outra aba");
    }

    private sealed class Bent(double n, double m) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 3 ? [new SectionForces(0, n, 0, 0, 0, 0, m), new SectionForces(1, n, 0, 0, 0, 0, m)] : [new SectionForces(0, 0, 0, 0, 0, 0, 0), new SectionForces(1, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>
    /// A cartela só lê a força normal da diagonal. Diagonal I sem rótula, com 150 kN e 6 kN·m na ponta (acima de
    /// 0,02 m·150 = 3 kN·m): a verificação reprova com "Esforços não verificados" em vez de atender calada; com 2 kN·m, atende.
    /// </summary>
    [Theory]
    [InlineData(6.0, false)]
    [InlineData(2.0, true)]
    public void Momento_na_ponta_da_diagonal_nao_passa_calado(double moment, bool ok)
    {
        var w = new Section("W 150 x 13,0", 0.00166, 1e-6, 1e-6, 1e-8) { Profile = new CatalogReference(ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == "W 150 x 13,0")).Name, "W 150 x 13,0") };
        var model = Frame(w, new MemberDesign { Role = MemberRole.Brace });
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(150)).Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, new Bent(150, moment)));
        Assert.Equal(ok, result.Trail!.Verdict!.Ok);
        Assert.Equal(!ok, result.Trail.All().Any(x => x.Id == "ligacao.nao-verificado"));
    }

    private sealed class Axial(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true), new DesignCombination("ELU2", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var f = combination == "ELU1" ? n : -n / 2;
            return new[] { new SectionForces(0, f, 0, 0, 0, 0, 0), new SectionForces(1, f, 0, 0, 0, 0, 0) };
        }
    }

    /// <summary>
    /// Diagonal I emendada na cartela, conta fechada: I com d = 148, b_f = 100, t_w = 4,3, t_f = 4,9 mm e A = 16,6 cm²,
    /// MR250 (f_u = 400 MPa); 2 parafusos de 16 mm por linha, p = 50 mm. Meio perfil: e_c = (4,9e−4·0,025 + 2,971e−4·0,001075)/7,871e−4
    /// = 15,97 mm; C_t = 1 − 15,97/50 = 0,6806; A_n = 16,6e−4 − 0,020·0,0043 = 15,74e−4 m²; ruptura 0,6806·15,74e−4·400e3/1,35 = 317,4 kN
    /// (abaixo do escoamento, 377,3 kN). Chapas de emenda com h = 148 − 2·4,9 − 20 = 118,2 mm.
    /// </summary>
    [Fact]
    public void Diagonal_I_emendada_na_cartela_conta_fechada()
    {
        var fl = 0.1 * 0.0049;
        var web = (0.148 - 2 * 0.0049) * 0.0043 / 2;
        var s = new BraceSection(BraceShape.ISection, 16.6e-4, 0.148, 0.0043, (fl * 0.025 + web * 0.0043 / 4) / (fl + web), 0.100, 0.0049);
        Assert.Equal(0.01597, s.Eccentricity, 5);
        Assert.Equal(0.1182, BracingDesign.ISplicePlateHeight(s), 9);
        var l = new BraceLayout(2, 0.016, 0.050, 0.035, 0.0095, 0, 0, 0.008, 0.0095, true);
        var g = new BraceGeometry(0.1, 0.135, 0.22, 0.235, 0.2, 0.06, 0.3, 0.08);
        var trail = BracingDesign.Check(s, l, g, SteelGrades.MR250.ToCoreMaterial().Name, 200, 100);
        var diagonal = trail.All().Single(x => x.Title == "Diagonal à tração");
        Assert.Equal(317.4, diagonal.Value, 1);
        Assert.Equal(200 / diagonal.Value, diagonal.Verdict!.Utilization, 3);
        Assert.Contains(trail.All(), x => x.Title == "Parafuso, corte duplo");
        Assert.Contains(trail.All(), x => x.Title == "Cada chapa de emenda à tração");
    }

    /// <summary>
    /// Calço da diferença entre a cartela e a alma de 4,3 mm (NBR 8800:2024, 6.5.7.2-a): até 6,3 mm o parafuso não perde
    /// nada; com cartela de 12,5 mm, 1 − 0,0154·(8,2 − 6,3) = 0,971 de 2·0,45·201,1·830/1,35 = 111,3 kN; acima de 19 mm reprova.
    /// </summary>
    [Theory]
    [InlineData(0.0095, 111.3, false)]
    [InlineData(0.0125, 108.0, false)]
    [InlineData(0.0250, 89.5, true)]
    public void Calco_entre_a_cartela_e_a_alma_reduz_o_parafuso(double gusset, double bolt, bool tooThick)
    {
        var s = new BraceSection(BraceShape.ISection, 16.6e-4, 0.148, 0.0043, 0.016, 0.100, 0.0049);
        var trail = BracingDesign.Check(s, new BraceLayout(2, 0.016, 0.050, 0.035, gusset, 0, 0, 0.008, 0.0095, true),
            new BraceGeometry(0.1, 0.135, 0.22, 0.235, 0.2, 0.06, 0.3, 0.08), SteelGrades.MR250.ToCoreMaterial().Name, 50, 30);
        Assert.Equal(bolt, trail.All().Single(x => x.Title == "Parafuso, corte duplo").Value, 0.1);
        Assert.Equal(tooThick, trail.Find("ligacao.contraventamento.emenda-i.calco") is not null);
        Assert.Equal(!tooThick, trail.Verdict!.Ok);
    }

    /// <summary>Diagonal I (marcada como contraventamento) gerada com chapas de emenda, lida de volta e verificada pelo modelo.</summary>
    [Fact]
    public void Gera_diagonal_I_emendada_na_cartela()
    {
        var w = new Section("W 150 x 13,0", 0.00166, 1e-6, 1e-6, 1e-8) { Profile = new CatalogReference(ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == "W 150 x 13,0")).Name, "W 150 x 13,0") };
        var model = Frame(w, new MemberDesign { Role = MemberRole.Brace });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(150));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(nameof(BracingTemplates.Gusset), c.Template);
        Assert.Equal(2, c.Operations.OfType<BoltOperation>().Count());
        Assert.Equal(3, ConnectionGeometry.Plates(model, c).Count);
        // Cada parafuso cai dentro das chapas de emenda (as duas têm o mesmo retângulo, uma de cada lado).
        var splice = ConnectionGeometry.Plates(model, c).Where(x => x.Part != 2).SelectMany(x => x.Faces.SelectMany(f => f)).ToList();
        foreach (var bolt in ConnectionGeometry.Bolts(model, c))
        {
            var v = bolt.Faces.SelectMany(f => f).ToList();
            var (x, y, z) = (v.Average(q => q.X), v.Average(q => q.Y), v.Average(q => q.Z));
            Assert.InRange(x, splice.Min(q => q.X) - 1e-6, splice.Max(q => q.X) + 1e-6);
            Assert.InRange(y, splice.Min(q => q.Y) - 1e-6, splice.Max(q => q.Y) + 1e-6);
            Assert.InRange(z, splice.Min(q => q.Z) - 1e-6, splice.Max(q => q.Z) + 1e-6);
        }

        var read = Assert.Single(BracingTemplates.ReadAll(model, c));
        Assert.True(read.Layout.Sandwich);
        model.Connections = made.Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, new Axial(150)));
        Assert.True(result.Trail!.Verdict!.Ok, string.Join("\n", result.Trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
        Assert.Contains(result.Trail.All(), x => x.Title == "Pressão de contato na alma");
    }

    /// <summary>
    /// Diagonal I no pé do pilar (nó com apoio): a cartela e as chapas de emenda param no nível do nó, sobre a placa de base,
    /// que é de outra ligação (no prédio de aço gerado, as chapas de emenda desciam 56 mm e colidiam com a placa).
    /// </summary>
    [Fact]
    public void Diagonal_I_no_pe_do_pilar_fica_acima_da_placa_de_base()
    {
        var w = new Section("W 150 x 13,0", 0.00166, 1e-6, 1e-6, 1e-8) { Profile = new CatalogReference(ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == "W 150 x 13,0")).Name, "W 150 x 13,0") };
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var foot = model.AddNode(1, 0, 0, 0);
        model.AddSupport(new Support(foot, new[] { true, true, true, false, false, false }));
        model.AddMember(new Member(1, foot, model.AddNode(2, 0, 0, 4), new Section("CS 300 x 62", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") }, steel)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(new Member(2, model.AddNode(3, 6, 0, 4), foot, w, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });

        var c = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(150)).Connections.OfType<GenericConnection>().Single(x => x.Node == 1);
        Assert.Equal(nameof(BracingTemplates.Gusset), c.Template);
        var plates = ConnectionGeometry.Plates(model, c);
        Assert.Equal(3, plates.Count);
        Assert.All(plates, p => Assert.True(p.Faces.SelectMany(f => f).Min(q => q.Z) >= -1e-6, $"peça {p.Part} abaixo do nó"));
    }

    /// <summary>
    /// A cartela no pé do pilar é cortada no nível do nó, e a solda no pilar fica só com o trecho de cima. Diagonal de
    /// tubo deitada (10 m por 3,2 m, como no prédio de 8 pavimentos da varredura): com 450 kN, o filete dimensionado com a
    /// cartela inteira ficava a 1,15 depois do corte. A geração aumenta a perna e, se preciso, a cartela, até a solda passar
    /// (NBR 8800:2024, 6.2.5) na ligação já cortada.
    /// </summary>
    [Theory]
    [InlineData(200.0)]
    [InlineData(450.0)]
    public void Solda_da_cartela_no_pe_do_pilar_e_dimensionada_depois_do_corte(double F)
    {
        var tube = ProfileCatalogs.FindAll("Tubo Ø 114,30 x 4,75").First().ToCoreSection();
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var foot = model.AddNode(1, 0, 0, 0);
        model.AddSupport(new Support(foot, new[] { true, true, true, false, false, false }));
        model.AddMember(new Member(1, foot, model.AddNode(2, 0, 0, 3.2), new Section("CS 300 x 62", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") }, steel)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(new Member(2, model.AddNode(3, 10, 0, 3.2), foot, tube, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });

        var c = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(F)).Connections.OfType<GenericConnection>().Single(x => x.Node == 1);
        var trail = BracingDesign.Governing(model, new Axial(F), c)!.Value.Trail!;
        var weld = trail.All().Where(x => x.Title.StartsWith("Solda da cartela no apoio", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(weld);
        Assert.All(weld, x => Assert.True(x.Verdict!.Ok, $"{x.Title}: {x.Verdict.Utilization:0.00} {string.Join(",", x.Symbols?.Select(y => y.Name + "=" + y.Value) ?? [])}"));
    }

    public static TheoryData<ProfileShape, double, double, string, bool> Shapes => new()
    {
        { ProfileShape.Angle, 60, 80, "b", false },
        { ProfileShape.Angle, 60, 80, "b", true },
        { ProfileShape.FlatBar, 60, 100, "b", true },
        { ProfileShape.CircularTube, 80, 120, "d", false },
        { ProfileShape.CircularTube, 80, 120, "d", true },
        { ProfileShape.RectangularTube, 80, 120, "h", false },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Gera_cartela_dimensionada_e_verifica_pelo_modelo(ProfileShape shape, double min, double max, string key, bool welded)
    {
        var model = Frame(Profile(shape, min, max, key));
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Welded: welded), new Axial(120));
        var brace = Assert.IsType<GenericConnection>(Assert.Single(made.Connections, c => c.SupportedMember == 3));
        Assert.Equal(1, brace.Node);
        Assert.Equal(2, brace.SupportingMember); // a viga vem antes do pilar
        Assert.Contains(brace.Operations, o => o is PlateOperation { Name: "Cartela" });
        Assert.Equal(welded, !brace.Operations.Any(o => o is BoltOperation));

        // A 3D sai sem erro e a leitura devolve as mesmas dimensões.
        Assert.NotEmpty(ConnectionGeometry.Plates(model, brace));
        Assert.NotEmpty(ConnectionGeometry.Welds(model, brace));
        Assert.Equal(welded, ConnectionGeometry.Bolts(model, brace).Count == 0);
        var read = BracingTemplates.Read(model, brace);
        Assert.NotNull(read);
        Assert.Equal(welded, read.Layout.Welded);

        // Verificação pelo modelo: despacha para a diagonal e passa na envoltória (120 kN de tração, 60 de compressão).
        model.Connections = made.Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, new Axial(120)), r => r.Connection.Id == brace.Id);
        Assert.Null(result.Problem);
        Assert.Equal("ELU1", result.Combination);
        Assert.True(result.Trail!.Verdict!.Ok, string.Join("\n", result.Trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
    }

    /// <summary>
    /// Tubo entre duas chapas (sanduíche): os parafusos trabalham em corte duplo (NBR 8800:2024, 6.3.3.2, dois planos
    /// dobram a resistência) e cada chapa leva metade da força. Forma fechada: com a mesma furação, o aproveitamento
    /// ao corte e o de cada chapa caem à metade dos da chapa única.
    /// </summary>
    [Fact]
    public void Tubo_com_chapas_sanduiche_usa_corte_duplo()
    {
        var model = Frame(Profile(ProfileShape.CircularTube, 100, 150, "d"));
        var single = new BraceLayout(3, 0.016, 0.050, 0.035, 0.0125, 0.006, 0.20, 0.009, 0.0125);
        double Use(BraceLayout l, string title)
        {
            var c = BracingTemplates.Brace(model, 1, 1, 3, 2, l);
            model.Connections = new[] { c };
            var trail = Assert.Single(ConnectionChecks.Run(model, new Axial(150))).Trail!;
            return trail.All().Single(s => s.Title == title).Verdict!.Utilization;
        }

        var sandwich = single with { Sandwich = true };
        Assert.Equal(Use(single, "Parafuso, corte simples") / 2, Use(sandwich, "Parafuso, corte duplo"), 6);
        Assert.Equal(Use(single, "Chapa do tubo à tração") / 2, Use(sandwich, "Cada chapa do tubo à tração"), 6);

        var c = BracingTemplates.Brace(model, 1, 1, 3, 2, sandwich);
        Assert.Equal(3, c.Operations.OfType<PlateOperation>().Count());
        Assert.Equal(new[] { 4, 2, 6 }, c.Operations.OfType<BoltOperation>().Single().Parts);
        Assert.Equal(3, ConnectionGeometry.Plates(model, c).Count);
        Assert.True(BracingTemplates.Read(model, c)!.Layout.Sandwich);
    }

    /// <summary>
    /// O rasgo do tubo aparece na vista: no trecho do rasgo nenhum vértice do tubo fica dentro da faixa da cartela (a meia
    /// espessura dela, com 1 mm de folga, do eixo); depois do rasgo o tubo volta inteiro.
    /// </summary>
    [Fact]
    public void Tubo_soldado_mostra_o_rasgo_da_cartela()
    {
        var model = Frame(Profile(ProfileShape.CircularTube, 100, 150, "d"));
        var l = new BraceLayout(0, 0, 0, 0, 0.0125, 0.006, 0.20, 0.009);
        var c = BracingTemplates.Brace(model, 1, 1, 3, 2, l);
        var tube = ConnectionGeometry.Members(model, c).Single(x => x.Part == -3);
        var brace = model.Members.Single(m => m.Id == 3);
        var axis = new Vector3(brace.Start.X - brace.End.X, brace.Start.Y - brace.End.Y, brace.Start.Z - brace.End.Z).Normalized();
        var top = new Vector3(brace.End.X, brace.End.Y, brace.End.Z);
        var normal = new Vector3(0, 1, 0); // a cartela fica no plano x–z do pórtico
        var points = tube.Faces.SelectMany(f => f).Select(q => (Along: Vector3.Dot(q - top, axis), Across: Vector3.Dot(q - top, normal))).ToList();
        var start = points.Min(q => q.Along);
        Assert.DoesNotContain(points, q => q.Along < start + 0.2 - 1e-6 && Math.Abs(q.Across) < 0.0125 / 2 + 0.001 - 1e-6);
        Assert.Contains(points, q => q.Along > start + 0.2 + 1e-6 && Math.Abs(q.Across) < 0.0125 / 2);
    }

    /// <summary>
    /// Duas diagonais em V invertido no meio da viga dividem uma cartela (formato 31, barras adicionais). Cada uma é
    /// verificada como se chegasse sozinha, e a solda comum no apoio leva a soma das forças: (120 + 120)/2 = 120 kN por
    /// cordão, conta fechada sobre a resistência do filete (NBR 8800:2024, 6.2.5).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Duas_diagonais_no_mesmo_apoio_dividem_a_cartela(bool welded)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var beam = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var angle = Profile(ProfileShape.Angle, 60, 80, "b");
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, beam, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), beam, steel));
        model.AddMember(new Member(3, model.AddNode(4, 0, 0, 0), mid, angle, steel));
        model.AddMember(new Member(4, model.AddNode(5, 6, 0, 0), mid, angle, steel));

        var made = BracingTemplates.Generate(model, new ConnectionPreference(Welded: welded), new Axial(120));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal((1, 3), (c.SupportingMember, c.SupportedMember));
        Assert.Equal(new[] { 4 }, c.OtherMembers);
        Assert.Single(c.Operations.OfType<PlateOperation>(), p => p.Name == "Cartela");
        Assert.Equal(2, c.Operations.OfType<CutOperation>().Count());
        Assert.Equal(2, BracingTemplates.ReadAll(model, c).Count);
        Assert.NotEmpty(ConnectionGeometry.Plates(model, c));
        Assert.Equal(welded ? 0 : 2, ConnectionGeometry.Bolts(model, c).Select(b => b.Part).Distinct().Count());

        model.Connections = made.Connections;
        var trail = Assert.Single(ConnectionChecks.Run(model, new Axial(120))).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.Equal(new[] { "Diagonal 3", "Diagonal 4" }, trail.Steps.Take(2).Select(s => s.Title));
        var weld = trail.Steps.Single(s => s.Title == "Solda da cartela no apoio, todas as diagonais, por cordão");
        Assert.Equal(120 / weld.Value, weld.Verdict!.Utilization, 6);

        // Gerar de novo não repete nenhuma das duas diagonais.
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);
    }

    /// <summary>
    /// Cruzamento em X no meio do painel: as quatro metades das diagonais numa chapa central, sem barra de apoio nem solda
    /// no apoio. Cada diagonal para fora da faixa da outra reta (folga de 15 mm além da aba da cantoneira, do eixo à ponta).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cruzamento_em_X_com_chapa_central(bool welded)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var angle = Profile(ProfileShape.Angle, 60, 80, "b");
        var center = model.AddNode(5, 3, 0, 2);
        var corners = new[] { (0.0, 0.0), (6.0, 4.0), (6.0, 0.0), (0.0, 4.0) };
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, model.AddNode(i + 1, corners[i].Item1, 0, corners[i].Item2), center, angle, steel));
        }

        var made = BracingTemplates.Generate(model, new ConnectionPreference(Welded: welded), new Axial(80));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(new[] { 1, 2, 3, 4 }, new[] { c.SupportingMember, c.SupportedMember }.Concat(c.OtherMembers!).Order());
        Assert.Single(c.Operations.OfType<PlateOperation>(), p => p.Name == "Chapa central");
        Assert.DoesNotContain(c.Operations, o => o is WeldOperation { Name: "Solda da cartela no apoio" });
        Assert.Equal(4, c.Operations.OfType<CutOperation>().Count());
        var leg = BracingDesign.Section(model.Members.First())!;
        var half = leg.Width - leg.Eccentricity;
        Assert.All(c.Operations.OfType<CutOperation>(), cut => Assert.True(cut.Distance > half + BracingTemplates.Gap - 1e-9));
        Assert.Equal(4, BracingTemplates.ReadAll(model, c).Count);
        Assert.NotEmpty(ConnectionGeometry.Plates(model, c));

        model.Connections = made.Connections;
        var trail = Assert.Single(ConnectionChecks.Run(model, new Axial(80))).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.Equal(4, trail.Steps.Count(s => s.Title.StartsWith("Diagonal ", StringComparison.Ordinal)));
        Assert.DoesNotContain(trail.All(), s => s.Title.StartsWith("Solda da cartela no apoio", StringComparison.Ordinal));
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);
    }

    /// <summary>
    /// Pilar que segue pelo nó, com vigas alinhadas dos dois lados terminando nele (galpão de naves, pilar do meio): a viga
    /// alinhada do outro lado não é continuação, então a cartela na viga também recua da face do pilar e da chapa de
    /// extremidade (antes cruzava a chapa de extremidade em 8 mm).
    /// </summary>
    [Fact]
    public void Contravento_em_pilar_continuo_com_vigas_alinhadas_fica_alem_da_face()
    {
        var model = Frame(Profile(ProfileShape.Angle, 60, 80, "b"));
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var top = model.Nodes.First(n => n.Id == 1);
        var (column, beam) = (model.Members.First(m => m.Id == 1), model.Members.First(m => m.Id == 2));
        model.AddMember(new Member(5, top, model.AddNode(6, 6, 6, 4), model.Members.First(m => m.Id == 3).Section, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.RemoveMember(3);
        model.AddMember(new Member(7, top, model.AddNode(7, 0, 0, 5), column.Section, steel));
        model.AddMember(new Member(8, top, model.AddNode(8, -6, 0, 4), beam.Section, steel));

        var made = BracingTemplates.Generate(model, new ConnectionPreference(Welded: true), new Axial(40));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(2, c.SupportingMember);
        var outline = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 2).Faces[0];
        Assert.True(outline.Where(v => Math.Abs(v.Y) <= 0.15).All(v => v.X >= 0.15 + BracingTemplates.EndPlateAllowance + BracingTemplates.Gap - 1e-6),
            string.Join(" ", outline.Select(v => $"({v.X:F3},{v.Y:F3})")));
    }

    /// <summary>
    /// Contravento de cobertura no beiral: a viga termina no nó, encostada no pilar (CS 300, d = b_f = 300 mm). Na faixa
    /// do pilar a cartela só começa depois da face dele e da maior chapa de extremidade: 150 + 31,5 + 15 = 196,5 mm do nó, com
    /// pelo menos 100 mm de solda; a ponta da diagonal passa desse ponto.
    /// </summary>
    [Fact]
    public void Contravento_no_beiral_fica_alem_da_face_do_pilar()
    {
        var model = Frame(Profile(ProfileShape.Angle, 60, 80, "b"));
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var top = model.Nodes.First(n => n.Id == 1);
        model.AddMember(new Member(5, top, model.AddNode(6, 6, 6, 4), model.Members.First(m => m.Id == 3).Section, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.RemoveMember(3);

        var made = BracingTemplates.Generate(model, new ConnectionPreference(Welded: true), new Axial(40)); // soldada: sem a ligação direta na mesa
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(2, c.SupportingMember);
        // Na faixa do pilar (|y| ≤ b_f/2 = 150 mm) a cartela fica toda além da face e da chapa de extremidade.
        var outline = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 2).Faces[0];
        var inside = outline.Where(v => v.Y <= 0.15).Select(v => v.X).ToList();
        for (var i = 0; i < outline.Length; i++)
        {
            var (p, q) = (outline[i], outline[(i + 1) % outline.Length]);
            if ((p.Y - 0.15) * (q.Y - 0.15) < 0)
            {
                inside.Add(p.X + (0.15 - p.Y) / (q.Y - p.Y) * (q.X - p.X));
            }
        }

        Assert.True(inside.Min() >= 0.15 + BracingTemplates.EndPlateAllowance + BracingTemplates.Gap - 1e-6, $"x mín {inside.Min()}");
        var weld = c.Operations.OfType<WeldOperation>().Single(w => w.Name == "Solda da cartela no apoio").Weld.Length;
        Assert.True(weld >= 0.1 - 1e-9, $"solda {weld}");
        var read = BracingTemplates.Read(model, c)!;
        Assert.True(read.Geometry.Start * 0.7 > 0.15, $"início {read.Geometry.Start}"); // diagonal a 45° em planta: cos 45° ≈ 0,7
        model.Connections = made.Connections;
        Assert.Null(Assert.Single(ConnectionChecks.Run(model, new Axial(40))).Problem);
    }

    /// <summary>Pé de pilar com diagonal de parede: ganha a placa de base e a cartela da diagonal, que para no nível da placa.</summary>
    [Fact]
    public void Pe_de_pilar_com_diagonal_ganha_base_e_cartela()
    {
        var angle = Profile(ProfileShape.Angle, 60, 80, "b");
        var model = Frame(angle);
        var foot = model.Nodes.First(n => n.Id == 2);
        model.AddMember(new Member(4, foot, model.AddNode(5, 6, 0, 1.2), angle, SteelGrades.MR250.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddSupport(Support.Fixed(foot));
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference());
        Assert.Single(made.Connections.OfType<ColumnBaseConnection>(), b => b.Node == 2 && b.SupportedMember == 1);
        Assert.Single(made.Connections.OfType<GenericConnection>(), g => g.Node == 2 && g.SupportedMember == 4);
    }

    /// <summary>
    /// Escora de beiral em tubo (papel de viga) no topo do pilar, num nó com diagonal: vai para uma cartela no pilar (a
    /// viga termina na face dele e a escora é perpendicular a ela), sem cruzar outra peça, e a verificação passa.
    /// </summary>
    [Fact]
    public void Escora_de_beiral_em_tubo_vai_para_cartela_no_pilar()
    {
        var model = Frame(Profile(ProfileShape.Angle, 60, 80, "b"), new MemberDesign { Role = MemberRole.Brace });
        var tube = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == "Tubo 100 x 100 x 4,75").ToCoreSection();
        model.AddMember(new Member(4, model.Nodes.First(n => n.Id == 1), model.AddNode(5, 0, 6, 4), tube, SteelGrades.MR250.ToCoreMaterial())
            { Design = new MemberDesign { Role = MemberRole.Beam } });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(Welded: true), new Axial(30));
        var strut = Assert.Single(made.Connections.OfType<GenericConnection>(), c => c.SupportedMember == 4 || (c.OtherMembers ?? []).Contains(4));
        Assert.Equal(1, strut.SupportingMember);
        model.Connections = made.Connections;
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.All(ConnectionChecks.Run(model, new Axial(30)), r => Assert.True(r.Problem is null && r.Trail!.Verdict!.Ok, r.Problem));
    }

    /// <summary>
    /// Contravento de cobertura: duas cantoneiras no plano horizontal chegando do mesmo lado de uma viga I (em V). A cartela
    /// passa entre as mesas e é soldada na face da alma (t_w/2 do eixo), não na ponta das mesas, e a solda tem o
    /// comprimento dos cantos das duas cartelas na face, mesmo com a segunda diagonal projetada no plano da primeira.
    /// </summary>
    [Fact]
    public void Contravento_de_cobertura_solda_a_cartela_na_alma_da_viga()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var beam = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var angle = Profile(ProfileShape.Angle, 60, 80, "b");
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, beam, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), beam, steel));
        // Plano da cobertura levemente torto (1 cm em 6 m), como numa água com caimento.
        model.AddMember(new Member(3, model.AddNode(4, 0, 6, 4.01), mid, angle, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(4, model.AddNode(5, 6, 6, 4), mid, angle, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(Welded: false), new Axial(40));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        var tw = ConnectionChecks.Dimension(model.Members.First(m => m.Id == 1), "tw")!.Value;
        var plate = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 2).Faces.SelectMany(f => f).ToList();
        Assert.Equal(tw / 2, plate.Min(v => v.Y), 3);
        Assert.True(c.Operations.OfType<WeldOperation>().Single(w => w.Name == "Solda da cartela no apoio").Weld.Length > 0.1);
        model.Connections = made.Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, new Axial(40)));
        Assert.Null(result.Problem);
    }

    /// <summary>
    /// Diagonal pouco inclinada (marcada) no pé do pilar apoiado: a cartela no pilar para no nível do nó, onde fica a placa de base, e a solda no
    /// pilar só conta o trecho que sobra (a leitura usa o comprimento da operação).
    /// </summary>
    [Fact]
    public void Cartela_no_pe_do_pilar_para_na_placa_de_base()
    {
        var angle = Profile(ProfileShape.Angle, 60, 80, "b");
        var model = Frame(angle);
        var foot = model.Nodes.First(n => n.Id == 2);
        model.AddMember(new Member(4, foot, model.AddNode(5, 6, 0, 1.2), angle, SteelGrades.MR250.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var free = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(60)).Connections.OfType<GenericConnection>().Single(c => c.Node == 2);
        model.AddSupport(Support.Fixed(foot));
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(60));
        var c = made.Connections.OfType<GenericConnection>().Single(x => x.Node == 2);
        Assert.Equal(1, c.SupportingMember);

        var gusset = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 2).Faces.SelectMany(f => f).ToList();
        Assert.Equal(0, gusset.Min(v => v.Z), 9);
        double Weld(GenericConnection x) => x.Operations.OfType<WeldOperation>().Single(w => w.Name == "Solda da cartela no apoio").Weld.Length;
        Assert.True(Weld(c) < Weld(free));
        Assert.Equal(Weld(c), BracingTemplates.Read(model, c)!.Geometry.SupportWeld, 9);

        model.Connections = made.Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, new Axial(60)), r => r.Connection.Id == c.Id);
        Assert.True(result.Trail!.Verdict!.Ok);
    }

    /// <summary>
    /// Contraventamento de cobertura: cantoneira no plano da mesa de cima da viga, parafusada direto nela (item "Direct
    /// bolt" da lista do Revit). A furação cabe na meia mesa (100 mm): (35 + 50)·sen 45° = 60 mm ≤ 100 − 35 mm. Com força
    /// grande, a furação não cabe e volta a cartela.
    /// </summary>
    [Fact]
    public void Diagonal_no_plano_da_mesa_e_parafusada_direto()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var beam = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var node = model.AddNode(1, 0, 0, 4);
        model.AddMember(new Member(1, node, model.AddNode(2, 6, 0, 4), beam, steel));
        model.AddMember(new Member(2, model.AddNode(3, 6, 6, 4), node, Profile(ProfileShape.Angle, 60, 80, "b"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(30));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.DoesNotContain(c.Operations, o => o is PlateOperation);
        var bolts = Assert.Single(c.Operations.OfType<BoltOperation>());
        Assert.Equal(new[] { -1, -2 }, bolts.Parts);
        var read = BracingTemplates.ReadDirect(model, c);
        Assert.NotNull(read);
        Assert.Equal(ConnectionChecks.Dimension(model.Members.First(), "tf"), read.Value.Layout.Gusset);

        // Os parafusos ficam na face de cima da mesa (z = 4 + d/2).
        var z = ConnectionGeometry.Bolts(model, c).Single().Faces.SelectMany(f => f).Average(v => v.Z);
        Assert.Equal(4 + ConnectionChecks.Dimension(model.Members.First(), "d")!.Value / 2, z, 1e-6);

        model.Connections = made.Connections;
        var trail = Assert.Single(ConnectionChecks.Run(model, new Axial(30))).Trail!;
        Assert.True(trail.Verdict!.Ok);
        Assert.Contains(trail.All(), s => s.Title == "Pressão de contato na mesa");

        model.Connections = [];
        var big = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(150)).Connections));
        Assert.Contains(big.Operations, o => o is PlateOperation { Name: "Cartela" });
    }

    [Fact]
    public void Diagonal_marcada_horizontal_e_sem_apoio_e_ignorada()
    {
        var angle = Profile(ProfileShape.Angle, 60, 80, "b");
        // Sem esforços: valores iniciais (2 parafusos de 16 mm).
        var g = BracingTemplates.Generate(Frame(angle), new ConnectionPreference());
        var c = Assert.Single(g.Connections);
        Assert.Equal(2, ((GenericConnection)c).Operations.OfType<BoltOperation>().Single().Layout.Count);

        // A ponta no pé (nó 4) não tem outra barra: sem ligação. Já existente: não gera de novo.
        var model = Frame(angle);
        model.Connections = g.Connections;
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);
    }

    /// <summary>
    /// Emenda do banzo de cantoneira na chapa de nó com um montante: no nó, a chapa vai da faixa do banzo até a ponta do
    /// montante, fora do eixo do banzo, e a seção leva N e M = N·e (NBR 8800:2024, 5.2.2 e 5.4.2). Conta à mão com a altura
    /// e o meio lidos do sólido da chapa: N/(h·t·f_y/1,10) + N·e/(t·h²/4·f_y/1,10).
    /// </summary>
    [Fact]
    public void Chapa_de_no_na_emenda_do_banzo_leva_a_forca_excentrica()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var angle = Profile(ProfileShape.Angle, 60, 80, "b");
        var mid = model.AddNode(2, 0, 0, 0);
        model.AddMember(new Member(1, model.AddNode(1, -2, 0, 0), mid, angle, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 2, 0, 0), angle, steel));
        model.AddMember(new Member(3, mid, model.AddNode(4, 0, 0, 2), angle, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var layout = new BraceLayout(3, 0.016, 0.05, 0.035, 0.008, 0, 0, 0.006);
        var c = BracingTemplates.Crossing(model, 1, 2, [(1, layout), (2, layout), (3, layout)]);
        model.Connections = [c];

        var step = ConnectionChecks.Run(model, new Axial(100)).Single().Trail!.All().Single(s => s.Id == "ligacao.contraventamento.chapa-no");
        var z = ConnectionGeometry.Plates(model, c).Single().Faces.SelectMany(f => f).Select(p => p.Z).ToList();
        var (h, e) = (z.Max() - z.Min(), (z.Max() + z.Min()) / 2);
        Assert.InRange(e, 0.02, 0.2);
        Assert.Equal(100 / (h * 0.008 * 250e3 / 1.10) + 100 * e / (0.008 * h * h / 4 * 250e3 / 1.10), step.Verdict!.Utilization, 6);
    }

    [Fact]
    public void Emenda_de_tubo_com_chapas_de_topo()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var tube = Profile(ProfileShape.CircularTube, 150, 300, "d");
        var mid = model.AddNode(2, 3, 0, 0);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), mid, tube, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 0), tube, steel));
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections); // emendas só se pedidas

        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(200), splices: true);
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.True(c.Operations.OfType<BoltOperation>().Count() >= 4);
        Assert.Equal(2, ConnectionGeometry.Plates(model, c).Count);
        Assert.NotEmpty(ConnectionGeometry.Bolts(model, c));
        model.Connections = made.Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, new Axial(200)));
        Assert.True(result.Trail!.Verdict!.Ok);
        Assert.Contains(result.Trail.All(), s => s.Title == "Chapa de topo à tração");
    }

    /// <summary>Emenda de tubo retangular gerada no nó, lida de volta com as mesmas medidas e verificada pelo modelo.</summary>
    [Fact]
    public void Emenda_de_tubo_retangular_com_chapas_de_topo()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var tube = Profile(ProfileShape.RectangularTube, 150, 250, "h");
        var mid = model.AddNode(2, 3, 0, 0);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), mid, tube, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 0), tube, steel));

        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Axial(150), splices: true);
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(nameof(BracingTemplates.BoxSplice), c.Template);
        var read = BracingTemplates.ReadBoxSplice(model, c)!;
        var size = BracingDesign.Section(model.Members.First())!;
        Assert.Equal(BracingDesign.SizeBoxSplice(size.Width, size.Depth, size.Thickness, size.Area, steel.Name, 150), read.Layout);
        Assert.Equal(2, ConnectionGeometry.Plates(model, c).Count);
        Assert.Equal(read.Layout.Bolts, ConnectionGeometry.Bolts(model, c).Count);
        model.Connections = made.Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, new Axial(150)));
        Assert.True(result.Trail!.Verdict!.Ok);
        Assert.Contains(result.Trail.All(), s => s.Title == "Chapa de topo e parafusos (efeito de alavanca)");
    }

    /// <summary>
    /// U 140 x 50 x 2,25 dobrado (f_u = 400 MPa) com 2 parafusos de 16 mm a cada 50 mm e 35 mm até a ponta: a parede segue a
    /// NBR 14762:2010, conta à mão. Esmagamento (10.3.5): α_e = 0,183·2,25 + 1,53 = 1,9418 e 1,9418·16·2,25·400/1,55 =
    /// 18,04 kN; rasgamento (10.3.4): 2,25·35·400/1,45 = 21,72 kN. A borda máxima de 12·t = 27 mm (NBR 8800, 6.3.12)
    /// reprovava qualquer furação; agora vale só para a cartela (galpão conferido com memorial externo).
    /// </summary>
    [Fact]
    public void Diagonal_dobrada_fina_parafusada_segue_a_NBR_14762()
    {
        var l = new BraceLayout(2, 0.016, 0.05, 0.035, 0.008, 0, 0, 0.006);
        var u = new BraceSection(BraceShape.Channel, 5.23e-4, 0.140, 0.00225, 0.0113, 0.050, ColdFormed: true);
        var trail = BracingDesign.Check(u, l, Simple, "MR 250", 25, 5);
        Assert.Equal(18.04, trail.All().Single(x => x.Title == "Esmagamento da parede da diagonal").Value, 2);
        Assert.Equal(21.72, trail.All().Single(x => x.Title.StartsWith("Rasgamento da diagonal", StringComparison.Ordinal)).Value, 2);
        // A mesma parede laminada continua na NBR 8800, com a borda máxima.
        Assert.Contains(BracingDesign.Check(u with { ColdFormed = false }, l, Simple, "MR 250", 25, 5).All(),
            x => x.Title == "Distância máxima à borda" && x.Verdict is { Ok: false });
    }
}
