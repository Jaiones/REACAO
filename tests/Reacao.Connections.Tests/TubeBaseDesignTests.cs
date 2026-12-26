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

/// <summary>Placa de base de pilar tubular pela área efetiva (SCI P358 cap. 7; ADR 0165).</summary>
public class TubeBaseDesignTests
{
    /// <summary>
    /// SCI P358 (2014), item 7, exemplo 3 (RHS 200 × 100 × 10, N_Ed = 900 kN, f_jd = 17 MPa, p. 252-254): a área efetiva
    /// sobrepõe e c = 43 mm; t_p,mín = 19 mm com f_y = 265 MPa e γ_M0 = 1,0. Exemplo 4 (CHS 273 × 10, 1400 kN, p. 255-257):
    /// c = 45 mm e t_p,mín = 20 mm.
    /// </summary>
    [Fact]
    public void Confere_com_os_exemplos_3_e_4_do_P358()
    {
        var rhs = new BraceSection(BraceShape.RectangularTube, 0.0056, 0.200, 0.010, 0, 0.100);
        var c3 = TubeBaseDesign.Outstand(rhs, 900 / 17e3);
        Assert.Equal(0.043, c3, 3);
        Assert.Equal(0.019, TubeBaseDesign.MinThickness(c3, 17e3, 265e3, 1.0), 3);

        var chs = new BraceSection(BraceShape.CircularTube, 0.0083, 0.273, 0.010, 0, 0.273);
        var c4 = TubeBaseDesign.Outstand(chs, 1400 / 17e3);
        Assert.Equal(0.045, c4, 3);
        Assert.Equal(0.020, TubeBaseDesign.MinThickness(c4, 17e3, 265e3, 1.0), 3);
    }

    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true), new DesignCombination("ELU2", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU1"
            ? new[] { new SectionForces(0, -600, 30, 0, 0, 0, 0), new SectionForces(4, -600, 30, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, 80, 0, 20, 0, 0, 0), new SectionForces(4, 80, 0, 20, 0, 0, 0) };
    }

    [Theory]
    [InlineData(ProfileShape.CircularTube, "d")]
    [InlineData(ProfileShape.RectangularTube, "h")]
    public void Gera_e_verifica_a_base_do_pilar_tubular(ProfileShape shape, string key)
    {
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .Where(x => x.p.Shape == shape && x.p.Dimensions.TryGetValue(key, out var v) && v >= 150 && v <= 250 && x.p.Dimensions.GetValueOrDefault("t", 0) >= 6)
            .OrderBy(x => x.p.Dimensions[key]).First();
        var section = new Section(p.Designation, 0.005, 1e-5, 1e-5, 1e-7) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var model = new StructuralModel();
        var foot = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, foot, model.AddNode(2, 0, 0, 4), section, SteelGrades.MR250.ToCoreMaterial()));
        model.AddSupport(Support.Fixed(foot));

        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Forces());
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(0, c.SupportingMember);
        Assert.Single(c.Operations.OfType<AnchorOperation>());
        Assert.NotEmpty(ConnectionGeometry.Plates(model, c));

        model.Connections = made.Connections;
        var r = Assert.Single(ConnectionChecks.Run(model, new Forces()));
        Assert.Null(r.Problem);
        Assert.True(r.Trail!.Verdict!.Ok);
        Assert.Contains(r.Trail.All(), s => s.Title == "Espessura da placa");

        // Com bloco de concreto na ligação, a leitura leva o f_ck e o A_2 dele.
        var withBlock = c.With(new ConcreteBlockOperation(99, 1, 1, 0.5, 30e3));
        var read = BracingTemplates.ReadTubeBase(model, withBlock)!.Value.Layout;
        Assert.Equal(30e3, read.Fck);
        Assert.True(read.SupportArea > read.Length * read.Width);
        Assert.Equal(0, BracingTemplates.ReadTubeBase(model, c)!.Value.Layout.SupportArea);
    }

    /// <summary>
    /// Ganho do bloco de concreto, NBR 8800:2008 6.6.5 (forma fechada): σ_c,Rd = 0,85·f_ck/γ_c·√(A_2/A_1) ≤ 1,7·f_ck/γ_c.
    /// Placa 350 × 350 com f_ck = 30 MPa: sem bloco, 0,85·30/1,4 = 18,21 MPa; bloco 525 × 525 (A_2/A_1 = 2,25), 27,32 MPa;
    /// bloco de 1 m (A_2/A_1 = 8,2), o teto 1,7·30/1,4 = 36,43 MPa. Placa 300 × 200 num bloco 900 × 400 de giro
    /// desconhecido: o pior alinhamento cabe 400/300 = 1,333 vezes, A_2 = 1,778·0,06 = 0,1067 m².
    /// </summary>
    [Fact]
    public void Bloco_de_concreto_conhecido_aumenta_a_pressao_resistente()
    {
        static double Sigma(CalcStep step) => step.All().First(x => x.Id == "nbr8800.ligacao.contato.concreto").Value;
        var s = new BraceSection(BraceShape.CircularTube, 0.00542, 0.1683, 0.01097, 0, 0.1683);
        var l = new TubeBaseLayout(0.35, 0.35, 0.0315, 0.0222, 0.04, 0.010, 30e3);
        Assert.Equal(18214, Sigma(TubeBaseDesign.Check(s, l, 1000, 0, 0)), 0);
        var mid = l with { SupportArea = TubeBaseLayout.HomotheticArea(0.35, 0.35, 0.525, 0.525) };
        Assert.Equal(2.25 * 0.35 * 0.35, mid.SupportArea, 6);
        Assert.Equal(27321, Sigma(TubeBaseDesign.Check(s, mid, 1000, 0, 0)), 0);
        Assert.Equal(36429, Sigma(TubeBaseDesign.Check(s, l with { SupportArea = TubeBaseLayout.HomotheticArea(0.35, 0.35, 1, 1) }, 1000, 0, 0)), 0);

        Assert.Equal(0.1067, TubeBaseLayout.HomotheticArea(0.30, 0.20, 0.90, 0.40), 4);
        Assert.Equal(0.06, TubeBaseLayout.HomotheticArea(0.30, 0.20, 0.25, 0.25), 6); // bloco menor que a placa: sem ganho
    }

    /// <summary>
    /// Conta à mão da placa 350 × 350 com 4 chumbadores a 40 mm da borda, tubo Ø 168,3 × 10,97 e T = 313,6 kN (78,4 kN em
    /// cada um), f_y = 250 MPa e γ_a1 = 1,10. Tangente no canto: braço √2·135 − 84,15 = 106,8 mm e largura 2·84,15 = 168,3 mm
    /// (faixa do chumbador vizinho), M = 8,37 kN·m, t = √(4·8,37·1,1/(0,1683·250 000)) = 29,6 mm. Linha reta a 0,80·d: braço
    /// 135 − 67,3 = 67,7 mm, M = 10,61 kN·m em 350 mm, t = 23,1 mm. Vale a maior.
    /// </summary>
    [Fact]
    public void Placa_no_arrancamento_confere_com_a_conta_a_mao()
    {
        var s = new BraceSection(BraceShape.CircularTube, 0.00542, 0.1683, 0.01097, 0, 0.1683);
        var l = new TubeBaseLayout(0.35, 0.35, 0.0315, 0.0222, 0.04, 0.010, 30e3);
        Assert.Equal(0.0296, TubeBaseDesign.UpliftThickness(s, l, 313.6, 250e3, 1.10), 4);

        // Tubo quadrado 150 na mesma placa: do canto do tubo ao chumbador 60·√2 = 84,9 mm, largura 2·84,9 = 169,7 mm:
        // t = √(4·78,4·0,0849·1,1/(0,1697·250 000)) = 26,3 mm; a linha reta a 0,95·h (braço 63,75 mm) dá 22,4 mm.
        var box = new BraceSection(BraceShape.RectangularTube, 0.005, 0.150, 0.008, 0, 0.150);
        Assert.Equal(0.0263, TubeBaseDesign.UpliftThickness(box, l, 313.6, 250e3, 1.10), 4);

        Assert.True(TubeBaseDesign.Check(s, l, 0, 313.6, 33).Verdict!.Ok);
        var thin = TubeBaseDesign.Check(s, l with { Plate = 0.0125 }, 0, 313.6, 33);
        Assert.False(thin.Verdict!.Ok); // antes passava: só os chumbadores eram conferidos
        Assert.Equal(0.0296 / 0.0125, thin.Verdict.Utilization, 1);
        Assert.True(TubeBaseDesign.Check(s, TubeBaseDesign.Size(s, new BaseForces("", 0, 313.6, 33)), 0, 313.6, 33).Verdict!.Ok);
    }

    /// <summary>
    /// Conta à mão, com o tubo Ø 168,3 na placa de 350 e os chumbadores a a = 270 mm; h_c = 0,80·168,3 = 134,64 mm.
    /// N = −100 kN e M = 10 kN·m: concreto 100 + 4·10/0,1683 = 337,7 kN; chumbadores 4·(10/0,40464 − 100·0,13464/(2·0,40464))
    /// = 32,3 kN; solda 237,7 − 100 = 137,7 kN. N = +50 e M = 2: e = 40 mm &lt; a/2, as duas linhas puxam,
    /// 50 + 2·2/0,27 = 64,8 kN. Equilíbrio de uma linha só: T·(a + h_c)/2 + N_c·h_c/2 = M.
    /// </summary>
    [Fact]
    public void Momento_na_base_vira_forca_axial_equivalente()
    {
        var s = new BraceSection(BraceShape.CircularTube, 0.00542, 0.1683, 0.01097, 0, 0.1683);
        var l = new TubeBaseLayout(0.35, 0.35, 0.0315, 0.0222, 0.04, 0.010, 30e3);
        var e = TubeBaseDesign.Equivalent(s, l, -100, 10, 0);
        Assert.Equal(337.67, e.Compression, 2);
        Assert.Equal(32.31, e.Anchors, 2);
        Assert.Equal(137.67, e.Weld, 2);
        Assert.Equal(10, e.Anchors / 2 * (0.27 + 0.13464) / 2 + 100 * 0.13464 / 2, 6);
        Assert.Equal(e, TubeBaseDesign.Equivalent(s, l, -100, 0, -10));
        Assert.Equal(64.81, TubeBaseDesign.Equivalent(s, l, 50, 2, 0).Anchors, 2);

        // Só força axial: nada muda.
        Assert.Equal((100, 0, 0), TubeBaseDesign.Equivalent(s, l, -100, 0, 0));
        Assert.Equal((0, 50, 50), TubeBaseDesign.Equivalent(s, l, 50, 0, 0));

        // Tubo quadrado de parede fina: A/W = 2·2h/(4h²/3) = 3/h.
        var box = new BraceSection(BraceShape.RectangularTube, 0.005, 0.150, 0.008, 0, 0.150);
        Assert.Equal(100 + 3 * 10 / 0.150, TubeBaseDesign.Equivalent(box, l, -100, 10, 0).Compression, 6);
    }

    /// <summary>Pilar engastado: compressão e momento em torno de y na mesma combinação.</summary>
    private sealed class Bent(double n, double my) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, 0, 10, 0, my, 0), new SectionForces(4, n, 0, 10, 0, 0, 0) };
    }

    [Fact]
    public void Base_engastada_verifica_o_momento()
    {
        var section = Tube(168, 11);
        var model = new StructuralModel();
        var foot = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, foot, model.AddNode(2, 0, 0, 4), section, SteelGrades.MR250.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddSupport(Support.Fixed(foot));

        // A placa dimensionada só para N reprova quando o momento aparece (antes passava, sem aviso).
        model.Connections = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Bent(-100, 0)).Connections;
        Assert.True(Assert.Single(ConnectionChecks.Run(model, new Bent(-100, 0))).Trail!.Verdict!.Ok);
        var bent = Assert.Single(ConnectionChecks.Run(model, new Bent(-100, 40))).Trail!;
        Assert.False(bent.Verdict!.Ok);
        Assert.Contains(bent.All(), x => x.Id == "ligacao.base-tubo.momento");

        // Gerada com o momento, a base passa.
        model.Connections = [];
        model.Connections = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Bent(-100, 40)).Connections;
        Assert.True(Assert.Single(ConnectionChecks.Run(model, new Bent(-100, 40))).Trail!.Verdict!.Ok);
    }

    /// <summary>Pilar com N e diagonal a 45° com tração D: a placa recebe a reação do nó, não só a do pilar.</summary>
    private sealed class Braced(double column, double brace) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, memberId == 1 ? column : brace, 0, 0, 0, 0, 0), new SectionForces(4, memberId == 1 ? column : brace, 0, 0, 0, 0, 0) };
    }

    private static StructuralModel BracedFoot(Material steel)
    {
        var section = Tube(168, 11);
        var model = new StructuralModel();
        var foot = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, foot, model.AddNode(2, 0, 0, 4), section, steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(new Member(2, foot, model.AddNode(3, 4, 0, 4), Tube(88, 4), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddSupport(Support.Fixed(foot));
        return model;
    }

    private static Section Tube(double d, double t)
    {
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .Where(x => x.p.Shape == ProfileShape.CircularTube && x.p.Dimensions.ContainsKey("t"))
            .MinBy(x => Math.Abs(x.p.Dimensions["d"] - d) + Math.Abs(x.p.Dimensions["t"] - t));
        return p.ToCoreSection();
    }

    [Fact]
    public void Pilar_tubular_com_diagonal_no_apoio_ganha_placa_com_a_reacao_do_no()
    {
        var model = BracedFoot(SteelGrades.MR250.ToCoreMaterial());
        var forces = new Braced(-200, 100);
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(true, true), forces);
        var plate = Assert.Single(made.Connections, c => c is GenericConnection { Template: nameof(BracingTemplates.TubeBase) });
        Assert.Contains(made.Connections, c => c.SupportedMember == 2); // a diagonal segue com a ligação dela no pilar

        // Equilíbrio do nó: N = 200 − 100/√2 = 129,3 kN de compressão e V = 100/√2 = 70,7 kN.
        var f = TubeBaseDesign.AtSupport(model, forces, model.Members.First(m => m.Id == 1), 1);
        Assert.Equal(200 - 100 / Math.Sqrt(2), f.Compression, 6);
        Assert.Equal(0, f.Tension, 6);
        Assert.Equal(100 / Math.Sqrt(2), f.Shear, 6);

        model.Connections = made.Connections;
        var results = ConnectionChecks.Run(model, forces);
        Assert.All(results, r => Assert.Null(r.Problem));
        Assert.True(results.First(r => r.Connection.Id == plate.Id).Trail!.Verdict!.Ok);

        // Gerar de novo não repete a base; e a base entra quando só a diagonal já tinha ligação.
        Assert.DoesNotContain(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(true, true), forces).Connections, c => c.SupportingMember == 0);
        model.Connections = [.. made.Connections.Where(c => c.Id != plate.Id)];
        Assert.Contains(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(true, true), forces).Connections, c => c.SupportingMember == 0);
    }

    /// <summary>
    /// Aço que não está no catálogo, com f_y e f_u no material: as ligações são verificadas com ele. Sem f_y e f_u, ou com
    /// material que não é aço, a ligação diz por quê.
    /// </summary>
    [Fact]
    public void Aco_do_usuario_vale_nas_ligacoes()
    {
        var own = SteelGrades.MR250.ToCoreMaterial() with { Name = "Aço da obra", Fy = 290e3, Fu = 400e3 };
        var model = BracedFoot(own);
        var forces = new Braced(-200, 100);
        model.Connections = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(true, true), forces).Connections;
        Assert.NotEmpty(model.Connections);
        Assert.All(ConnectionChecks.Run(model, forces), r => Assert.Null(r.Problem));

        Assert.Equal(290e3, ConnectionMaterials.Steel(own).Fy);
        // O f_y digitado vale também no aço que tem nome de catálogo.
        Assert.Equal(230e3, ConnectionMaterials.Steel(SteelGrades.A36.ToCoreMaterial() with { Fy = 230e3 }).Fy);
        Assert.Throws<ArgumentException>(() => ConnectionMaterials.Steel(own with { Fy = null, Fu = null }));
        Assert.Throws<ArgumentException>(() => ConnectionMaterials.Steel(own with { Kind = MaterialKind.Aluminum }));
    }
}
