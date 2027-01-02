using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Base de pilar montada: CS 250 × 52 (d = 250, b_f = 250, t_w = 8 mm, ABNT NBR 5884) com a base do teste de 6.7 do
/// Codes (4 chumbadores de 19 mm, a_1 = 40 mm, a_2 = 200 mm, placa de 25 mm, f_ck 25 MPa). O resultado tem de ser o
/// da chamada direta de <see cref="Nbr8800ColumnBase"/> na combinação que governa.
/// </summary>
public class ColumnBaseDesignTests
{
    private static (StructuralModel Model, ColumnBaseConnection Base) Model(int type = 1)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("CS 250 x 52", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 250 x 52") };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), section, steel));
        return (model, new ColumnBaseConnection(1, 1, 1, type, 4, 0.019, 0.04, 0.2, 0.025, "MR250", "ASTM A36", 25e3));
    }

    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } =
            new[] { new DesignCombination("C1", true), new DesignCombination("C2", true) };

        // C1: compressão de 800 kN e cortante de 100 kN; C2: 300 kN com M_y = 90 kN·m (caso C3, chumbadores tracionados).
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "C1"
            ? new[] { new SectionForces(0, -800, 60, 80, 0, 0, 0), new SectionForces(3, -800, 0, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, -300, 0, 0, 0, 90, 0), new SectionForces(3, -300, 0, 0, 0, 0, 0) };
    }

    [Fact]
    public void Governa_a_combinacao_de_maior_aproveitamento()
    {
        var (model, c) = Model();
        var (check, problem) = ColumnBaseDesign.Governing(model, new Forces(), c);
        Assert.Null(problem);

        // a = d/2 + a_1 = 165 mm.
        var b = new ColumnBase(0.25, 0.25, 0.008, 1, 4, 0.019, 0.04, 0.2, 0.165, 0.025, ConnectionMaterials.Steel("MR250"), ConnectionMaterials.Steel("ASTM A36"), 25e3);
        var c1 = Nbr8800ColumnBase.Check(b, 800, 0, 100);
        var c2 = Nbr8800ColumnBase.Check(b, 300, 90, 0);
        var expected = c1.Trail.Verdict!.Utilization >= c2.Trail.Verdict!.Utilization ? ("C1", c1) : ("C2", c2);
        Assert.Equal(expected.Item1, check!.Combination);
        Assert.Equal(expected.Item2.Case, check.Result.Case);
        Assert.Equal(expected.Item2.MinPlateThickness, check.Result.MinPlateThickness, 1e-12);
        Assert.Equal(check.Combination == "C1" ? 100 : 0, check.Shear, 1e-9); // √(60² + 80²)
    }

    /// <summary>
    /// Solda do pilar na placa (NBR 8800 6.2.5.1), filete de 6 mm em todo o contorno do CS 250 × 52 (t_f = 9,5 mm): garganta
    /// 4,24 mm, A_w = 4,24·(4·250 + 2·231) = 6203 mm², I_w = 4,24·(2·250·125² + 2·250·115,5² + 2·231³/12) = 7,016·10⁷ mm⁴.
    /// C2 (N_c = 300 kN, M = 90 kN·m): σ_mesa = 90·0,125/I_w − 300/A_w = 112,0 MPa contra f_w,Rd = 0,6·485/1,35 =
    /// 215,6 MPa, 0,52. C1 (só compressão e V = 100 kN): σ = 0, τ = 100/(2·231·4,24) = 51,0 MPa, 0,24.
    /// </summary>
    [Fact]
    public void Solda_do_pilar_na_placa_pelas_linhas_de_solda()
    {
        var (model, c) = Model();
        var each = ColumnBaseDesign.Each(model, new Forces(), c).Checks.ToDictionary(x => x.Combination,
            x => x.Result.Trail.All().Single(s => s.Id == "nbr8800.base.soldapilar").Value);
        Assert.Equal(0.520, each["C2"], 0.002);
        Assert.Equal(0.237, each["C1"], 0.002);
    }

    /// <summary>
    /// Chumbador tracionado (C2, caso C3) deixa o arrancamento do cone como pendência: atende com pendência, não só uma
    /// linha de limitações. Sem tração (só compressão e cortante) não há pendência.
    /// </summary>
    [Fact]
    public void Chumbador_tracionado_deixa_o_cone_como_pendencia()
    {
        var (model, c) = Model();
        model.Connections = [c];
        var pulled = Assert.Single(ConnectionChecks.Run(model, new Forces()));
        Assert.Contains("Pendência: arrancamento do cone de concreto dos chumbadores", pulled.Pending);
        var pressed = Assert.Single(ConnectionChecks.Run(model, new Sliding()));
        Assert.Empty(pressed.Pending);
    }

    /// <summary>
    /// Cone pelo ACI 318-19, 17.6.2 (conta fechada): h_ef = 0,40 m, f'_c = 25 MPa, k_c = 10:
    /// N_b = 10·√25·400^1,5 = 400 000 N = 400 kN (17.6.2.2.1). Quatro chumbadores a s₁ = 0,30 e s₂ = 0,20 m, bordas
    /// longe: A_Nc = (0,30 + 1,2)·(0,20 + 1,2) = 2,10 m², A_Nco = 9·0,40² = 1,44 m² (17.6.2.1), N_cbg = 583,3 kN. Com
    /// c_a,mín = 0,30 m &lt; 1,5·h_ef: h_ef cai para max(0,30/1,5; 0,30/3) = 0,20 m (17.6.2.1.2), N_b = 141,4 kN,
    /// A_Nc = (0,30 + 0,60)·(0,20 + 0,60) = 0,72, A_Nco = 0,36, ψ_ed = 0,7 + 0,3·0,30/0,30 = 1,0: N_cbg = 282,8 kN.
    /// Com e = 0,10 m: ψ_ec = 1/(1 + 0,10/0,60) = 0,857 (17.6.2.3.1).
    /// </summary>
    [Fact]
    public void Cone_do_grupo_pelo_ACI()
    {
        Assert.Equal(583.3, AnchorBreakout.Resistance(25e3, 0.40, 10, new TensionGroup(0.30, 0.20, 0.2, 100)).Rd, 1);
        var near = AnchorBreakout.Resistance(25e3, 0.40, 0.30, new TensionGroup(0.30, 0.20, 0.2, 100));
        Assert.Equal(0.20, near.Hef, 6);
        Assert.Equal(282.8, near.Rd, 1);
        Assert.Equal(0.857, AnchorBreakout.Resistance(25e3, 0.40, 10, new TensionGroup(0.30, 0.20, 0.2, 100, 0.10)).Ecc, 3);
    }

    /// <summary>
    /// Pilar de dois U 203 × 17,1 em caixão com 50 mm de separação (galpão de Pinheiro, Estruturas metálicas, 2ª ed., 2005,
    /// cap. 11: d = 203 e b_f = 164 mm): o gerador faz a base, e a 6.7 a monta como o I equivalente, d = altura do U,
    /// b_f = 2·b_f,U + 50 mm, t_w = 2·t_w,U.
    /// </summary>
    [Fact]
    public void Pilar_de_dois_U_em_caixao_ganha_base_como_I_equivalente()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var reference = new CatalogReference(ProfileCatalogs.Nbr15980.Name, "U 203 x 17,1") { Arrangement = "DoubleBox", Connection = "Battens", Data = new Dictionary<string, double> { ["Separation"] = 50 } };
        var section = new Section("2U 203 x 17,1", 0.0044, 2.8e-5, 1.4e-5, 1e-7) { Profile = reference };
        var n1 = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, n1, model.AddNode(2, 0, 0, 3), section, steel));
        model.AddSupport(Support.Pinned(n1));
        var c = Assert.IsType<ColumnBaseConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections));
        Assert.True(ProfileCatalogs.Nbr15980.TryFind("U 203 x 17,1", out var u));
        var b = ColumnBaseDesign.Build(model, c).Base!;
        Assert.Equal(u["d"] / 1000, b.Depth, 9);
        Assert.Equal((2 * u["bf"] + 50) / 1000, b.FlangeWidth, 9);
        Assert.Equal(2 * u["tw"] / 1000, b.WebThickness, 9);
        Assert.InRange(b.FlangeWidth, 0.160, 0.168);
        Assert.Null(ColumnBaseDesign.Governing(model, new Forces(), c).Problem);
        Assert.Contains(ConnectionTemplates.ToGeneric(model, c).Operations, o => o is PlateOperation);
    }

    /// <summary>
    /// Base do galpão de Pinheiro (Estruturas metálicas, 2ª ed., 2005, cap. 11, p. 199 a 202): placa de 400 × 400 × 15 mm,
    /// 4 chumbadores de 25 mm, f_ck 20 MPa, N 51,3 kN e M 44,9 kN·m no eixo forte, com nervuras de 9 × 200 mm. O pilar
    /// de 2 U 203 vai como o I de dimensões vizinhas W 200 × 35,9 (os elementos finitos só montam perfil I). Lisa, 6.7
    /// pede 44 mm; pelos elementos finitos (8.6b, deformação plástica até 5%) a placa de 15 mm passa, e as nervuras nos
    /// planos das mesas, para fora das pontas, tiram quase toda a flexão dela.
    /// </summary>
    [Fact]
    public void Placa_de_15_mm_com_nervuras_passa_pelos_elementos_finitos()
    {
        var model = new StructuralModel();
        var w = ProfileCatalogs.All.First(x => x.TryFind("W 200 x 35,9", out _));
        var section = new Section("W 200 x 35,9", 0.00457, 3.44e-5, 7.64e-6, 1.4e-7) { Profile = new CatalogReference(w.Name, "W 200 x 35,9") };
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), model.AddNode(1, 0, 0, 3), section, SteelGrades.MR250.ToCoreMaterial()));
        var c = new ColumnBaseConnection(1, 3, 1, 1, 4, 0.025, 0.05, 0.3, 0.015, "MR250", "ASTM A36", 20e3);
        var (d, bf, _, tf, _) = ConnectionChecks.BaseShape(model.Members.First())!.Value;
        var b = ColumnBaseDesign.Build(model, c).Base!;
        Assert.InRange(Nbr8800ColumnBase.Check(b, 51.31, 44.94).MinPlateThickness, 0.040, 0.047);

        var g = ConnectionTemplates.ToGeneric(model, c);
        var ops = g.Operations.ToList();
        const double t = 0.009, h = 0.2, gap = 0.002; // folga na ponta da mesa: encostada, a malha da nervura cai sobre a da mesa
        foreach (var z in new[] { d / 2 - tf / 2, -d / 2 + tf / 2 })
        {
            foreach (var (v0, v1) in new[] { (bf / 2 + gap, b.Ly / 2), (-b.Ly / 2, -bf / 2 - gap) })
            {
                var rib = new PlateOperation(ops.Count + 10, [(0, v0), (h, v0), (h, v1), (0, v1)], t, "MR250", new PartPlacement(1, 0, 0, z - t / 2, PartPlane.XY));
                ops.Add(rib);
                ops.Add(new WeldOperation(ops.Count + 10, rib.Id, 1, false, new FilletWeld(0.005, h, 485e3)));
                ops.Add(new WeldOperation(ops.Count + 10, rib.Id, 1, true, new FilletWeld(0.005, h, 485e3)));
            }
        }

        var load = new[] { new MemberLoad(1, new Vector3(0, 0, -51.31), new Vector3(0, 44.94, 0)) };
        var smooth = ConnectionFem.Plastic(model, g, load);
        var ribbed = ConnectionFem.Plastic(model, new GenericConnection(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, ops), load);
        Assert.True(smooth.Ok && ribbed.Ok);
        var (before, after) = (smooth.Parts.Single(p => p.Part == 1).PlasticStrain, ribbed.Parts.Single(p => p.Part == 1).PlasticStrain);
        Assert.InRange(before, 0.001, 0.05);
        Assert.True(after < before / 10, $"placa: {before:P2} lisa, {after:P2} com nervuras");
    }

    [Fact]
    public void Com_a_fundacao_no_modelo_o_cone_e_verificado()
    {
        var (model, c) = Model();
        model.Connections = [c];
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(c.Node, 0.3, 0.3)], 2.0, 2.0, 0.6, 0.05, 25e3)];
        var r = Assert.Single(ConnectionChecks.Run(model, new Forces()));
        Assert.Empty(r.Pending);
        var cone = r.Trail!.All().Single(s => s.Id == "ligacao.chumbador.cone");
        Assert.Equal(0.50, cone.Symbols!.Single(x => x.Name == "h_ef").Value, 6);
        Assert.NotNull(cone.Verdict);
    }

    /// <summary>
    /// Base de quatro chumbadores (tubo, cantoneira, escada) a s = 0,30 m, 50 kN em cada, sapata 2 × 2 × 0,60 m com
    /// cobrimento de 5 cm: h_ef = 0,50 m, N_b = 10·√25·500^1,5 = 559,0 kN, A_Nc/A_Nco = 1,80²/2,25 = 1,44, borda
    /// 1,0 − 0,15 = 0,85 ≥ 0,75 m (ψ_ed = 1): φ·N_cbg = 0,70·805,0 = 563,5 kN contra 200 kN (ACI 318-19, 17.6.2).
    /// </summary>
    [Fact]
    public void Pendencia_dos_quatro_chumbadores_vira_cone_com_a_fundacao()
    {
        var (model, c) = Model();
        var root = new CalcStep { Id = "base", Title = "Base" };
        root.Add(ConnectionChecks.ConePending(50, 0.30, 0.30));
        ConnectionChecks.Cone(model, c.Node, root);
        Assert.Contains(root.Steps, s => s.Id.StartsWith(ConnectionChecks.PendingPrefix, StringComparison.Ordinal));
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(c.Node, 0.3, 0.3)], 2.0, 2.0, 0.6, 0.05, 25e3)];
        ConnectionChecks.Cone(model, c.Node, root);
        var cone = root.Steps.Single(s => s.Id == "ligacao.chumbador.cone");
        Assert.Equal(563.5, cone.Value, 1);
        Assert.Equal(200 / 563.5, root.Verdict!.Utilization, 3);

        // Piramidal com pilar de 0,30 m, alinhado: borda no topo plano, c_a = 0,175 − 0,15 = 0,025 m, h_ef = s/3 = 0,10 m,
        // A_Nc = 0,35², A_Nco = 9·0,10², ψ_ed = 0,7 + 0,3·0,025/0,15 = 0,75, N_b = 10·5·100^1,5 = 50 kN: φ·N_cbg = 0,7·1,361·0,75·50 = 35,7 kN.
        model.Foundations = [model.Foundations[0] with { EdgeHeight = 0.3 }];
        var pyramid = new CalcStep { Id = "base", Title = "Base" };
        pyramid.Add(ConnectionChecks.ConePending(50, 0.30, 0.30));
        ConnectionChecks.Cone(model, c.Node, pyramid);
        Assert.Equal(35.7, pyramid.Steps.Single(s => s.Id == "ligacao.chumbador.cone").Value, 1);
    }

    /// <summary>
    /// Posição dos chumbadores (ACI 318-19, 17.9.2(a)): φ19 a 0,30 m, 4·d_a = 76 mm; em pilarete de 0,40 m com cobrimento de
    /// 3 cm, c_a = 0,20 − 0,15 = 0,05 m contra 0,03 + 0,0095 = 0,0395 m; no de 0,37 m, 0,035 m não chega.
    /// </summary>
    [Fact]
    public void Chumbadores_guardam_quatro_diametros_entre_si_e_o_cobrimento_da_borda()
    {
        var (model, c) = Model();
        CalcStep Step(double pedestal, double s)
        {
            model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(c.Node, pedestal, pedestal)], 2, 2, 0.6, 0.03, 25e3) { FillHeight = 0.6 }];
            var root = new CalcStep { Id = "base", Title = "Base" };
            root.Add(ConnectionChecks.AnchorShear(new CalcStep { Id = "corte", Title = "corte" }, 0, s, s, 0.019));
            ConnectionChecks.Cone(model, c.Node, root);
            return root.Steps.Single(x => x.Id == "ligacao.chumbador.posicao");
        }

        Assert.True(Step(0.40, 0.30).Verdict is { Ok: true, Utilization: 0 });
        Assert.Equal(0.05, Step(0.40, 0.30).Symbols!.Single(x => x.Name == "c_a").Value, 6);
        Assert.Equal(0.0395 / 0.035, Step(0.37, 0.30).Verdict!.Utilization, 6);
        Assert.Contains("cobrimento pede 40 mm", Step(0.37, 0.30).Comment, StringComparison.Ordinal);
        Assert.Equal(0.076 / 0.07, Step(0.40, 0.07).Verdict!.Utilization, 6);

        // Base de pilar sem fundação no modelo nem tração: só o espaçamento, 72 mm contra 76.
        model.Foundations = [];
        model.Connections = [new ColumnBaseConnection(c.Id, c.Node, c.Column, 1, 4, 0.019, 0.04, 0.072, 0.025, "ASTM A36", "ASTM A36", 25e3)];
        var alone = Assert.Single(ConnectionChecks.Run(model, new Forces())).Trail!.All().Single(x => x.Id == "ligacao.chumbador.posicao");
        Assert.Equal(76.0 / 72, alone.Verdict!.Utilization, 6);

        // Dimensionada, com contato e tração que pedem a escada toda, os chumbadores seguem a 4·d_a.
        var sized = SpliceBaseSizing.Size(model, new Crushing(), (ColumnBaseConnection)model.Connections[0]);
        Assert.True(sized.A2 >= 4 * sized.AnchorDiameter - 1e-9);
    }

    /// <summary>
    /// Cabeça do chumbador (ACI 318-19, 17.6.3 e 17.6.4; modelo em Eligehausen, Mallée e Silva, "Anchorage in Concrete
    /// Construction", 2006, p. 290 a 292 e 334 a 336): quatro φ19 a 0,30 m num bloco de 0,50 × 0,50 × 1,00 m, C25.
    /// h_ef = 0,90 m, c_a1 = 0,10 m. Porca pesada F = 31,5 mm: 0,866·31,5² − 283,5 = 575,8 mm². Com 120 kN em cada:
    /// arrancamento 120 000/(0,7·8·25) = 857,1 mm²; lateral, linha de 240 kN, 1 + 300/600 = 1,5:
    /// [240 000/(0,7·13·100·5·1,5)]² = 1236,6 mm² → chapa √(1236,6 + 283,5) = 39,0 → 40 mm, contra 2·(100 − 50) = 100 mm.
    /// </summary>
    [Fact]
    public void Cabeca_do_chumbador_pelo_arrancamento_e_pelo_rompimento_lateral()
    {
        var (model, c) = Model();
        CalcStep Head(double pull, double side, double cover = 0.05)
        {
            model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(c.Node, 0.3, 0.3)], side, side, 1.0, cover, 25e3)];
            var root = new CalcStep { Id = "base", Title = "Base" };
            root.Add(ConnectionChecks.ConePending(pull, 0.30, 0.30, 0.019));
            ConnectionChecks.Cone(model, c.Node, root);
            return root.Steps.Single(s => s.Id == "ligacao.chumbador.cabeca");
        }

        var head = Head(120, 0.5);
        double At(string name) => head.Symbols!.Single(x => x.Name == name).Value;
        Assert.Equal(0.10, At("c_a,mín"), 6);
        Assert.Equal(5.758, At("A_brg,porca"), 2);
        Assert.Equal(8.571, At("A_brg,17.6.3"), 3);
        Assert.Equal(12.366, At("A_brg,17.6.4"), 2);
        Assert.Equal(0.040, head.Value, 6);
        Assert.Equal(0.40, head.Verdict!.Utilization, 6);
        Assert.Contains("chapa quadrada de 40 mm", head.Comment, StringComparison.Ordinal);

        // Longe da borda (c_a1 = 0,85 m, h_ef < 2,5·c_a1) e com 50 kN, a porca basta; com a borda dentro do cobrimento, reprova.
        head = Head(50, 2.0);
        Assert.Equal(0, At("A_brg,17.6.4"));
        Assert.Contains("Porca sextavada pesada", head.Comment, StringComparison.Ordinal);
        Assert.False(Head(120, 0.38).Verdict!.Ok);
    }

    /// <summary>
    /// Quebra da borda na frente do dente (ACI 318-19, 17.11.3; Eligehausen, Mallée e Silva, 2006, p. 341): dente de
    /// 250 × 150 × 19 mm (25 mm no graute) no centro de sapata 2 × 2 × 0,60 m, C25, V_y = 30 e V_z = 40 kN. Governa V_z:
    /// c_a1 = 1 − 0,125 = 0,875 m; A_Vc = 2,00·0,60 − 0,019·0,125 = 1,1976 m²; A_Vco = 4,5·0,875² = 3,4453 m²;
    /// ψ_ed = 0,7 + 0,3·0,9905/1,3125 = 0,9264; ψ_h = √(1,4375/0,60) = 1,5478; V_b = 3,7·5·875^1,5 = 478,8 kN:
    /// φ·V_cb = 0,65·238,7 = 155,1 kN.
    /// </summary>
    [Fact]
    public void Quebra_da_borda_na_frente_do_dente()
    {
        var (model, c) = Model();
        CalcStep Edge(Foundation f, double vy, double vz)
        {
            model.Foundations = [f];
            return AnchorBreakout.LugEdge(model, c.Node, model.Members.Single(), new ShearLug(0.150, 0.250, 0.019), [(vy, vz)])!;
        }

        var wide = new Foundation(1, FoundationKind.Footing, [new FoundationColumn(c.Node, 0.55, 0.55)], 2.0, 2.0, 0.6, 0.05, 25e3);
        var step = Edge(wide, 30, 40);
        Assert.Equal(155.1, step.Value, 1);
        Assert.Equal(40 / 155.1, step.Verdict!.Utilization, 3);

        // Pilarete de 0,55 × 0,55 m: c_a1 = 0,15; A_Vc = 0,469·0,35 − 0,002375 = 0,16178; /0,10125 = 1,5978; ψ_ed = 1;
        // V_b = 33,99 kN: φ·V_cb = 35,3 kN < 40 → 2 estribos φ6,3 (40/23,4), que cabem em 0,125 + 0,075 m: pendência.
        var pedestal = Edge(wide with { FillHeight = 0.6 }, 0, 40);
        Assert.StartsWith(ConnectionChecks.PendingPrefix, pedestal.Id, StringComparison.Ordinal);
        Assert.Equal(35.3, pedestal.Value, 1);
        Assert.Contains("2 estribos", pedestal.Title, StringComparison.Ordinal);
        Assert.False(Edge(wide with { FillHeight = 0.6 }, 0, 400).Verdict!.Ok);
    }

    /// <summary>
    /// Borda pela cortante dos quatro chumbadores (ACI 318-19, 17.7.2 e 17.8.3; Eligehausen, Mallée e Silva, 2006, p. 293 a
    /// 302): φ19 a 0,20 m em sapata de 0,80 × 0,80 × 0,60 m, C25, 60 kN no total. c_a1 = 0,30 m &gt; s: tudo na linha da
    /// frente. Lateral 0,30 &lt; 0,45 m, altura 0,60: A_Vc = (0,20 + 2·0,30)·0,45 = 0,36 m²; A_Vco = 4,5·0,09 = 0,405 m²;
    /// ψ_ed = 0,7 + 0,3·0,30/0,45 = 0,9; V_b = min(0,6·8^0,2·√19 = 3,964; 3,7)·5·300^1,5 = 96,13 kN:
    /// φ·V_cbg = 0,7·0,8889·0,9·96,13 = 53,83 kN, contra 60. Com 30 kN e tração a 0,8: (0,8 + 0,557)/1,2 = 1,131.
    /// </summary>
    [Fact]
    public void Quebra_da_borda_pela_cortante_dos_chumbadores()
    {
        var (model, c) = Model();
        var footing = new Foundation(1, FoundationKind.Footing, [new FoundationColumn(c.Node, 0.3, 0.3)], 0.8, 0.8, 0.6, 0.05, 25e3);
        model.Foundations = [footing];
        var g = new TensionGroup(0.20, 0.20, 0.10 * Math.Sqrt(2), 0);
        var edge = AnchorBreakout.AnchorShear(model, c.Node, 0.019, g, 60, 0)!;
        Assert.Equal(53.83, edge.Value, 2);
        Assert.Equal(60 / 53.83, edge.Verdict!.Utilization, 3);
        Assert.Equal(1.131, AnchorBreakout.AnchorShear(model, c.Node, 0.019, g, 30, 0.8)!.Verdict!.Utilization, 3);
        Assert.Equal(30 / 53.83, AnchorBreakout.AnchorShear(model, c.Node, 0.019, g, 30, 0.1)!.Verdict!.Utilization, 3);

        // Pela trilha: o corte da base de tubo leva a posição dos chumbadores e ganha a verificação da borda, mesmo sem tração.
        var root = new CalcStep { Id = "base", Title = "Base" };
        root.Add(ConnectionChecks.AnchorShear(new CalcStep { Id = "corte", Title = "corte" }, 15, 0.20, 0.20, 0.019));
        ConnectionChecks.Cone(model, c.Node, root);
        Assert.Equal(60 / 53.83, root.Steps.Single(s => s.Id == "ligacao.chumbador.borda").Verdict!.Utilization, 3);
        Assert.False(root.Verdict!.Ok);
    }

    /// <summary>
    /// Pilarete de 0,30 × 0,30 m e 0,60 m de altura (aterro): a borda é a face dele, 0,15 − 0,15 = 0, e o cone cai para
    /// 0,7·1·0,7·50 = 24,5 kN (ACI 318-19, 17.6.2.1.2). Contra 40 kN, a armadura de suspensão leva a tração inteira
    /// (17.5.2.1(a)): A_s = 40/(0,75·500 000) = 1,067 cm², contra 2 φ10 = 1,571 cm² na face do pilarete (mínima 0,4 % de
    /// 0,09 m², 6 φ10). Ancoragem (NBR 6118:2023, 9.4.2.4 e 9.4.2.5, C25): f_bd = 2,25·0,7·0,3·25^(2/3)/1,4 = 2,693 MPa,
    /// ℓ_b = 10/4·434,8/2,693 = 0,377 m; ℓ_b,nec = 0,377·1,067/1,571 = 0,256 m reta e 0,7·… = 0,179 m com gancho. O pé da
    /// barra fica a 0,60 + 0,60 − 0,05 − 0,005 = 1,145 m: h_ef entre 1,5·(0,256 + 0,05) = 0,459 e 1,5·(1,145 − 0,179) = 1,449 m.
    /// </summary>
    [Fact]
    public void Com_pilarete_o_cone_fica_nas_faces_dele_e_pede_armadura_de_suspensao_ancorada()
    {
        var (model, c) = Model();
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(c.Node, 0.3, 0.3)], 2.0, 2.0, 0.6, 0.05, 25e3) { FillHeight = 0.6 }];
        Assert.Equal((0.15, 0.15), AnchorBreakout.Edges(model, c.Node));
        var root = new CalcStep { Id = "base", Title = "Base" };
        root.Add(ConnectionChecks.ConePending(10, 0.30, 0.30));
        ConnectionChecks.Cone(model, c.Node, root);
        var tie = root.Steps.Single(s => s.Id == "ligacao.chumbador.cone");
        double At(string name) => tie.Symbols!.Single(x => x.Name == name).Value;
        Assert.Equal("cm²", tie.Unit);
        Assert.Equal(1.067, tie.Value, 3);
        Assert.Equal(24.5, At("φ·N_cbg"), 1);
        Assert.Equal(1.571, At("A_s,face"), 3);
        Assert.Equal(0.256, At("ℓ_b,nec"), 3);
        Assert.Equal(0.179, At("ℓ_b,nec,gancho"), 3);
        Assert.Equal(1.145, At("z_pé"), 3);
        Assert.True(tie.Verdict!.Ok);
        Assert.Contains("ancoram dos dois lados", tie.Comment, StringComparison.Ordinal);

        // Com 200 kN, 5,33 cm² não cabem nos 2 φ10 da face: reprova.
        var heavy = new CalcStep { Id = "base", Title = "Base" };
        heavy.Add(ConnectionChecks.ConePending(50, 0.30, 0.30));
        ConnectionChecks.Cone(model, c.Node, heavy);
        Assert.False(heavy.Steps.Single(s => s.Id == "ligacao.chumbador.cone").Verdict!.Ok);
    }

    /// <summary>
    /// A₂/A₁ de 6.6.5 vindo da fundação: sapata de 1,0 × 1,0 m com o pilar no centro, maior lado da placa ℓ: a maior
    /// área homotética tem semilado 0,5 m, A₂/A₁ = (0,5/(ℓ/2))², até 4; o valor informado na ligação vale.
    /// </summary>
    [Fact]
    public void Sem_razao_informada_a_area_do_concreto_vem_da_fundacao()
    {
        var (model, c) = Model();
        var bare = ColumnBaseDesign.Build(model, c).Base!;
        Assert.Equal(1, bare.ConcreteAreaRatio);
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(c.Node, 0.3, 0.3)], 1.0, 1.0, 0.6, 0.05, 25e3)];
        var side = Math.Max(bare.Lx, bare.Ly);
        Assert.Equal(Math.Clamp(Math.Pow(0.5 / (side / 2), 2), 1, 4), ColumnBaseDesign.Build(model, c).Base!.ConcreteAreaRatio, 9);
        Assert.Equal(1.5, ColumnBaseDesign.Build(model, new ColumnBaseConnection(c.Id, c.Node, c.Column, c.Type, c.Anchors, c.AnchorDiameter, c.A1, c.A2, c.PlateThickness, c.PlateSteel, c.AnchorSteel, c.Fck, 1.5)).Base!.ConcreteAreaRatio);
    }

    [Fact]
    public void Tipo_2_sem_braco_diz_por_que()
    {
        var (model, _) = Model();
        var c = new ColumnBaseConnection(1, 1, 1, 2, 4, 0.019, 0.04, 0.2, 0.025, "MR250", "ASTM A36", 25e3);
        Assert.Contains("braço", ColumnBaseDesign.Build(model, c).Problem);
        Assert.NotNull(ColumnBaseDesign.Build(model, c with { AnchorArm = 0.08 }).Base);
    }

    private sealed class Sliding : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        // Pé de pilar de pórtico contraventado: pouca compressão (20 kN) e cortante de 50 kN, que o atrito não leva.
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, -20, 30, 40, 0, 0, 0), new SectionForces(3, -20, 30, 40, 0, 0, 0) };
    }

    /// <summary>
    /// Cortante maior que o atrito (NBR 8800:2024, 6.7.2.3) vai para o dente de cisalhamento (6.7.2.4): com b_v = 150 mm,
    /// b_h = 250 mm, e_n = 25 mm e f_ck = 25 MPa, V_Rd = 1,7·25/1,4·(0,150 − 0,025)·0,250 = 948,7 kN. O dente fica no plano
    /// x–z do pilar: V_y = 30 kN na face, t_pv,min = √(2·30·(0,150 + 0,025)/(0,250·250/1,1)) = 13,6 mm; V_z = 40 kN na borda,
    /// σ_c,Rd·0,125·0,019 = 72,1 kN, 30/948,7 + 40/72,1 = 0,59. Filete de 17 mm (19 − 1,5, 6.2.6.2) dos dois lados, com o
    /// binário de M = 30·(0,025 + 0,0625) = 2,625 kN·m no braço t + 2·d_w/3 e a cortante de 50 kN. Sem dente a base não
    /// passa; o dimensionamento mantém a placa de 25 mm e põe o dente, em vez de subir a placa.
    /// </summary>
    [Fact]
    public void Cortante_acima_do_atrito_vai_para_o_dente()
    {
        var (model, c) = Model();
        var (bare, _) = ColumnBaseDesign.Governing(model, new Sliding(), c);
        Assert.False(bare!.Result.Ok);
        Assert.True(bare.Shear > bare.Result.ShearResistance);
        Assert.Equal(bare.Shear / bare.Result.ShearResistance, bare.Result.Trail.Verdict!.Utilization, 9); // antes "não atende" com menos de 1,00
        Assert.Contains(bare.Result.Trail.Steps, x => x.Verdict is { Ok: false } && x.Title.Contains("atrito", StringComparison.Ordinal));

        var lug = new ShearLug(0.150, 0.250, 0.019);
        var with = new ColumnBaseConnection(1, 1, 1, 1, 4, 0.019, 0.04, 0.2, 0.025, "MR250", "ASTM A36", 25e3) { ShearLug = lug };
        var (check, _) = ColumnBaseDesign.Governing(model, new Sliding(), with);
        Assert.True(check!.Result.Ok, check.Result.Trail.Comment);
        Assert.DoesNotContain(check.Result.Trail.Steps, x => x.Verdict is { Ok: false });
        var step = check.Result.Trail.Steps.Single(x => x.Title == "Placa de cisalhamento");
        Assert.Equal(1.7 * 25e3 / 1.4 * 0.125 * 0.25, step.Value, 6);
        Assert.Equal(948.7, step.Value, 1);
        Assert.Equal(Math.Sqrt(2 * 30 * 0.175 / (0.25 * 250e3 / 1.1)), step.Symbols.Single(x => x.Name == "t_pv,min").Value, 9);
        var edge = check.Result.Trail.Steps.Single(x => x.Id == "nbr8800.base.dente.borda");
        Assert.Equal(1.7 * 25e3 / 1.4 * 0.125 * 0.019, edge.Value, 6);
        Assert.Equal(30 / step.Value + 40 / edge.Value, edge.Verdict!.Utilization, 9);
        var weld = check.Result.Trail.Steps.Single(x => x.Id == "nbr8800.base.soldadente");
        var (qm, qv) = (30 * (0.025 + 0.0625) / ((0.019 + 2 * 0.017 / 3) * 0.25), 50 / 0.5);
        Assert.Equal(Math.Sqrt(qm * qm + qv * qv) * 0.5 / Nbr8800Connections.FilletWeld(0.017, 0.5, 485e3).Resistance, weld.Verdict!.Utilization, 9);

        var sized = SpliceBaseSizing.Size(model, new Sliding(), c);
        Assert.NotNull(sized.ShearLug);
        Assert.Equal(0.025, sized.PlateThickness, 9);
        Assert.True(ColumnBaseDesign.Governing(model, new Sliding(), sized).Check!.Result.Ok);
    }

    private sealed class Crushing : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        // Compressão centrada de 2000 kN, sem cortante nem momento.
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, -2000, 0, 0, 0, 0, 0), new SectionForces(3, -2000, 0, 0, 0, 0, 0) };
    }

    /// <summary>
    /// Contato no concreto (6.7.1.5-d), caso C1: σ_c,Rd = 0,85·25/1,4 = 15,18 MPa. A placa de partida (ℓ_x = 250 + 4·40 =
    /// 410 mm, ℓ_y = 200 + 2·40 = 280 mm) leva 15 179·0,41·0,28 = 1742,5 kN, menos que 2000 kN: o aproveitamento sai pelo
    /// menos 2000/1742,5 = 1,148 (antes ficava só com a espessura) e o dimensionamento aumenta a placa em planta (a_1 de 65 mm:
    /// 510 × 330 mm, 2554,6 kN), porque chumbador e espessura não mudam o contato.
    /// </summary>
    [Fact]
    public void Contato_no_concreto_aumenta_a_placa_em_planta()
    {
        var (model, c) = Model();
        var (bare, _) = ColumnBaseDesign.Governing(model, new Crushing(), c);
        Assert.False(bare!.Result.Ok);
        Assert.Equal(2000 / (0.41 * 0.28), bare.Result.BearingStress, 3);
        Assert.True(bare.Result.Trail.Verdict!.Utilization >= 2000 / (0.85 * 25e3 / 1.4 * 0.41 * 0.28) - 1e-9);

        var sized = SpliceBaseSizing.Size(model, new Crushing(), c);
        Assert.Equal(0.065, sized.A1, 9);
        Assert.True(ColumnBaseDesign.Governing(model, new Crushing(), sized).Check!.Result.Ok);
    }

    private sealed class Uplift : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        // Sucção do vento: tração de 10 kN no pilar e cortante de 50 kN; sem compressão não há atrito.
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 10, 30, 40, 0, 0, 0), new SectionForces(3, 10, 30, 40, 0, 0, 0) };
    }

    /// <summary>
    /// Com tração no pilar não há atrito (6.7.2.3) e a cortante vai toda para o dente. No dente mais raso da escada
    /// (b_v = 100 mm), a cortante no plano dele (V_z = 40 kN) é a que manda: pela borda, σ_c,Rd·0,075·t_pv dá 36,4 kN com
    /// 16 mm (30/569,2 + 40/36,4 = 1,15) e 43,3 kN com 19 mm (0,98), então sai com 19 mm. Um dente fundo pediria chapa mais
    /// grossa que a placa de 25 mm, por isso a escada vai do mais raso ao mais fundo.
    /// </summary>
    [Fact]
    public void Com_tracao_no_pilar_o_dente_mais_raso_que_passa()
    {
        var (model, c) = Model();
        var sized = SpliceBaseSizing.Size(model, new Uplift(), c);
        Assert.Equal(new ShearLug(0.10, 0.25, 0.019), sized.ShearLug);
        Assert.Equal(0.025, sized.PlateThickness, 9);
        Assert.True(ColumnBaseDesign.Governing(model, new Uplift(), sized).Check!.Result.Ok);
    }

    private sealed class SlidingNotGoverning : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("Peso", true), new DesignCombination("Vento", true) };

        // Peso: 3000 kN esmagam o concreto e governam a base; Vento: tração de 10 kN com cortante de 5 kN, sem atrito.
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "Peso"
            ? new[] { new SectionForces(0, -3000, 0, 0, 0, 0, 0), new SectionForces(3, -3000, 0, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, 10, 0, 5, 0, 0, 0), new SectionForces(3, 10, 0, 5, 0, 0, 0) };
    }

    /// <summary>
    /// Formato 53: a base marcada com o pilar girado 90° em torno do eixo (ligação gerada antes de girar o pilar) sai
    /// com a pendência da geometria; com a marca de agora, sem ela.
    /// </summary>
    [Fact]
    public void Pilar_girado_depois_da_geracao_abre_pendencia_na_verificacao()
    {
        var (model, c) = Model();
        CalcStep? Step(SteelConnection b)
        {
            model.Connections = [b];
            return Assert.Single(ConnectionChecks.Run(model, new Forces())).Trail!.All().SingleOrDefault(x => x.Id == "ligacao.pendencia.geometria");
        }

        Assert.Null(Step(ConnectionStamp.Stamp(model, c)));
        var old = c with { Generated = [new GeneratedMember(1, 0, 0, 1, Math.PI / 2)] };
        Assert.Contains("girou", Step(old)!.Comment);
    }

    /// <summary>
    /// O dente aparece na trilha da combinação que governa a base mesmo quando só outra o usa (Testes, 26/12: o memorial do
    /// galpão IBLab mostrava só o atrito). Aqui governa "Peso" e só "Vento" (tração de 10 kN com 5 kN de cortante) passa
    /// para o dente: as contas dele vêm com o nome dessa combinação.
    /// </summary>
    [Fact]
    public void Dente_aparece_na_trilha_mesmo_quando_outra_combinacao_governa()
    {
        var (model, c) = Model();
        var with = SpliceBaseSizing.WithLug(c, new ShearLug(0.10, 0.25, 0.019));
        var (check, _) = ColumnBaseDesign.Governing(model, new SlidingNotGoverning(), with);
        Assert.Equal("Peso", check!.Combination);
        var lug = check.Result.Trail.Steps.Single(x => x.Id == "nbr8800.base.dente");
        Assert.Contains("250 × 100 × 19 mm", lug.Title);
        Assert.Contains("Vento", lug.Title);
        Assert.Contains(lug.Steps, x => x.Id == "nbr8800.base.soldadente");
        Assert.True(lug.Verdict!.Ok);
    }

    /// <summary>
    /// A verificação diz sozinha que falta o dente, com as medidas, também quando a combinação que governa a base é outra
    /// (6.7.2.3 e 6.7.2.4). Com o dente sugerido, o aviso some.
    /// </summary>
    [Fact]
    public void A_verificacao_sugere_o_dente_que_falta()
    {
        var (model, c) = Model();
        CalcStep? Step(IDesignForces forces, ColumnBaseConnection b)
        {
            model.Connections = new SteelConnection[] { b };
            return Assert.Single(ConnectionChecks.Run(model, forces)).Trail!.All().SingleOrDefault(x => x.Id == "ligacao.base.dente");
        }

        // Tração: o mesmo dente da escada (19 mm, pela solda e pela borda; V_y = 30 kN na face, V_z = 40 kN na borda).
        Assert.Contains("100 × 250 × 19 mm", Step(new Uplift(), c)!.Title);
        Assert.Null(Step(new Uplift(), SpliceBaseSizing.WithLug(c, new ShearLug(0.10, 0.25, 0.019))));

        var hidden = Step(new SlidingNotGoverning(), c)!;
        Assert.Contains("Vento", hidden.Comment);
        Assert.Contains("5,0 kN", hidden.Comment);

        // Placa de 12,5 mm: só V_y apoia na face, t_pv,min fica abaixo dela e a sugestão não engrossa a placa.
        var thin = new ColumnBaseConnection(1, 1, 1, 1, 4, 0.019, 0.04, 0.2, 0.0125, "MR250", "ASTM A36", 25e3);
        var need = SpliceBaseSizing.SuggestLug(model, new Uplift(), thin)!.Value;
        Assert.Equal((new ShearLug(0.10, 0.25, 0.019), 0.0125), (need.Lug!, need.PlateThickness));
        Assert.DoesNotContain("placa de base", Step(new Uplift(), thin)!.Title);

        Assert.Null(SpliceBaseSizing.SuggestLug(model, new Forces(), c)); // o atrito basta
    }

    private sealed class Biaxial(double weak, double n = -100) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, 0, 0, 0, 5, weak), new SectionForces(3, n, 0, 0, 0, 0, 0) };
    }

    /// <summary>
    /// Momento no eixo fraco do pé do pilar (a 6.7 da NBR 8800 só lê o eixo forte): a base vai aos elementos finitos com
    /// todos os esforços, em vez de reprovar sem conta. Com 3 kN·m passa; com 60 kN·m reprova.
    /// </summary>
    [Fact]
    public void Momento_no_eixo_fraco_da_base_vai_aos_elementos_finitos()
    {
        var (model, c) = Model();
        model.Connections = new SteelConnection[] { c };
        var light = Assert.Single(ConnectionChecks.Run(model, new Biaxial(3))).Trail!;
        var step = Assert.Single(light.All(), x => x.Id == "ligacao.momento-eixo-fraco");
        Assert.Equal(3, step.Value, 1e-9);
        Assert.Contains(step.All(), x => x.Title.StartsWith("Chumbador", StringComparison.Ordinal));
        Assert.True(light.Verdict!.Ok, string.Join("; ", light.All().Where(x => x.Verdict is { Ok: false }).Select(x => $"{x.Title} {x.Verdict!.Utilization:F2}")));

        Assert.False(Assert.Single(ConnectionChecks.Run(model, new Biaxial(60))).Trail!.Verdict!.Ok);
    }

    /// <summary>
    /// Na malha, como na conta fechada da base e em AISC 360-22, J1.4(a), a compressão do pilar passa por contato e o filete leva
    /// só tração e cortante: com 1000 kN comprimindo a solda fica com menos da metade do que leva com 1000 kN puxando (antes o filete levava tudo, e o pé do pilar central
    /// de um prédio com vãos de 9 m reprovava a 1,18 com filete de 16 mm e placa de 75 mm);
    /// puxando, ela leva a força inteira, no mínimo 1000/(0,7071·a·L·0,6·485 MPa/1,35).
    /// </summary>
    [Fact]
    public void Compressao_do_pe_do_pilar_nao_passa_pelo_filete_na_malha()
    {
        var (model, c) = Model();
        double Weld(double n)
        {
            var trail = Assert.Single(ConnectionChecks.Run(model.WithConnections([c]), new Biaxial(3, n))).Trail!;
            return trail.All().Where(x => x.Title.StartsWith("Solda", StringComparison.Ordinal) && x.Title.Contains("malha", StringComparison.Ordinal)).Max(x => x.Value);
        }

        var length = Assert.Single(ConnectionTemplates.ToGeneric(model, c).Operations.OfType<WeldOperation>()).Weld.Length;
        var pulled = Weld(1000);
        Assert.True(pulled > 1000 / (0.7071 * c.WeldLeg * length * 0.6 * 485e3 / 1.35), $"{pulled}");
        Assert.InRange(Weld(-1000), 0, 0.4 * pulled);
    }

    /// <summary>
    /// O gerador sobe a base também pelo que a malha reprova: com 45 kN·m no eixo fraco a base do teste passa na conta
    /// fechada (que só lê o eixo forte) e reprova nos elementos finitos; dimensionada, passa nas duas.
    /// </summary>
    [Fact]
    public void Dimensionamento_da_base_passa_tambem_na_malha()
    {
        var (model, c) = Model();
        var forces = new Biaxial(45);
        Assert.True(ColumnBaseDesign.Governing(model, forces, c).Check!.Result.Ok);
        Assert.NotEmpty(ConnectionChecks.MeshFailures(model, forces, c));

        var sized = SpliceBaseSizing.Size(model, forces, c);
        var trail = Assert.Single(ConnectionChecks.Run(model.WithConnections([sized]), forces)).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("; ", trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => $"{x.Title} {x.Verdict!.Utilization:F2}")));
    }

    /// <summary>
    /// Perna mínima do filete pela parte menos espessa (NBR 8800:2024, 6.2.6.2, Tabela 11): mesa e placa de 25 mm pedem
    /// 8 mm; com 6 mm a base reprova a 8/6 = 1,33, mesmo sem esforço na solda. O dimensionamento sobe para 8 mm.
    /// </summary>
    [Fact]
    public void Filete_do_pilar_na_placa_respeita_a_perna_minima()
    {
        var model = new StructuralModel();
        var section = new Section("CS 400 x 201", 0.025, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 400 x 201") };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), section, SteelGrades.MR250.ToCoreMaterial()));
        Assert.Equal(0.025, ConnectionChecks.Dimension(model.Members.First(), "tf")!.Value, 9);
        var c = new ColumnBaseConnection(1, 1, 1, 1, 4, 0.019, 0.05, 0.35, 0.025, "MR250", "ASTM A36", 25e3);
        CalcStep Weld(ColumnBaseConnection x) => ColumnBaseDesign.Governing(model, new Light(), x).Check!.Result.Trail.Find(ColumnBaseDesign.ColumnWeldId)!;
        Assert.Equal(8 / 6.0, Weld(c).Verdict!.Utilization, 9);
        Assert.False(ColumnBaseDesign.Governing(model, new Light(), c).Check!.Result.Ok);

        var sized = SpliceBaseSizing.Size(model, new Light(), c);
        Assert.Equal(0.008, sized.WeldLeg, 9);
        Assert.True(Weld(sized).Verdict!.Ok);
        Assert.Contains(ConnectionTemplates.ToGeneric(model, sized).Operations, o => o is WeldOperation { Weld.Leg: 0.008 });
    }

    private sealed class Light : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, -200, 0, 0, 0, 0, 0), new SectionForces(3, -200, 0, 0, 0, 0, 0) };
    }

    /// <summary>
    /// A cortante que a diagonal entrega no pé do pilar não sobe pelo trecho dele: com 90 kN só na diagonal, a resultante na
    /// fundação é a mesma e o pilar fica sem momento. Antes a carga entrava pela ponta do trecho, a 0,5 m, e o pilar via
    /// 90·0,5 = 45 kN·m no eixo fraco. Com dente, a cortante vai para ele e os chumbadores ficam só com a tração.
    /// </summary>
    [Fact]
    public void Cortante_da_diagonal_no_pe_nao_vira_momento_no_pilar()
    {
        var (model, c) = Model();
        c = SpliceBaseSizing.WithLug(c, new ShearLug(0.1, 0.25, 0.0315), 0.0315);
        var g = ConnectionTemplates.ToGeneric(model, c);
        var force = new Vector3(0, 90, -50);
        var top = ConnectionFem.Analyze(model, g, [new MemberLoad(1, force, default)], 0.05);
        var foot = ConnectionFem.Analyze(model, g, [new MemberLoad(1, force, default) { Feet = [(0, new Vector3(0, 90, 0))] }], 0.05);
        foreach (var r in new[] { top, foot })
        {
            Assert.Equal(-90, r.Result.Reactions.Sum(x => x.Fy), 1e-6);
            Assert.Equal(50, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        }

        double Column(ConnectionFemResult r) => r.Parts.Single(p => p.Part == -1).Utilization;
        Assert.True(Column(top) > 0.7, $"{Column(top)}");
        Assert.True(Column(foot) < 0.5 * Column(top), $"{Column(foot)} de {Column(top)}");
        Assert.All(foot.BoltLinks, l => Assert.Equal(0, Math.Abs(foot.Result.MemberEnd(l.Member).FyJ) + Math.Abs(foot.Result.MemberEnd(l.Member).FzJ), 1e-6));
    }

    /// <summary>
    /// A diagonal chega 5 cm acima da base, num nó que parte o pilar (como no galpão gerado): os 30 kN que só existem abaixo
    /// dela saem como força a 5 cm do nó, e a que desce do pilar de cima continua nele.
    /// </summary>
    [Fact]
    public void Diagonal_acima_da_placa_entra_na_altura_dela()
    {
        var (whole, c) = Model();
        var m = whole.Members.First();
        var model = new StructuralModel();
        var (a, b, top) = (model.AddNode(1, 0, 0, 0), model.AddNode(3, 0, 0, 0.05), model.AddNode(2, 0, 0, 3));
        model.AddMember(new Member(1, a, b, m.Section, m.Material));
        model.AddMember(new Member(2, b, top, m.Section, m.Material));
        var end = Assert.Single(ConnectionForces.AtSupport(model, new Split(), model.Members.First(), 1));
        var (height, force) = Assert.Single(end.Feet);
        Assert.Equal(0.05, height, 9);
        Assert.Equal(30, force.Length, 1e-9);
        Assert.Equal(0, force.Z, 1e-9);
    }

    private sealed class Split : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var f = new SectionForces(0, -100, memberId == 1 ? 40 : 10, 0, 0, 0, 0);
            return new[] { f, f };
        }
    }

    /// <summary>Só compressão: o equilíbrio pede pressão máxima acima da média N/(ℓ_x·ℓ_y), com ℓ_x = 410 e ℓ_y = 280 mm.</summary>
    [Fact]
    public void Pressao_no_concreto_equilibra_a_compressao()
    {
        var (model, c) = Model();
        var fem = ConnectionFem.Analyze(model, ConnectionTemplates.ToGeneric(model, c), new[] { new MemberLoad(1, new Vector3(0, 0, -100), default) }, 0.05);
        var mean = 100 / (0.41 * 0.28);
        Assert.InRange(fem.ConcretePressure, mean, 6 * mean);

        // A verificação pelos elementos finitos confere essa pressão contra σ_c,Rd = 0,85·f_ck/1,4·√(A_2/A_1) (6.6.5):
        // f_ck de 25 MPa da base com A_2/A_1 = 2 e, sem f_ck informado, 20 MPa com A_2/A_1 = 1.
        var g = ConnectionTemplates.ToGeneric(model, c);
        var given = Assert.Single(ConnectionFem.Check(model, g, fem, concreteFck: 25e3, concreteAreaRatio: 2), x => x.Title.StartsWith("Contato no concreto", StringComparison.Ordinal));
        Assert.Equal(fem.ConcretePressure / (0.85 * 25e3 / 1.4 * Math.Sqrt(2)), given.Utilization, 9);
        var bare = Assert.Single(ConnectionFem.Check(model, g, fem), x => x.Title.StartsWith("Contato no concreto", StringComparison.Ordinal));
        Assert.Equal(fem.ConcretePressure / (0.85 * 20e3 / 1.4), bare.Utilization, 9);
    }

    /// <summary>Pilar com N = −200 kN e M_y = 12 kN·m; diagonal com N = +400 kN; baldrame de concreto com cortante de 50 kN.</summary>
    private sealed class Braced : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var f = memberId switch
            {
                1 => new SectionForces(0, -200, 0, 0, 0, 12, 0),
                2 => new SectionForces(0, 400, 0, 0, 0, 0, 0),
                _ => new SectionForces(0, 0, 0, 50, 0, 0, 0),
            };
            return new[] { f, f };
        }
    }

    /// <summary>
    /// Equilíbrio do nó com a diagonal a 45° presa no pé: a base leva N = −200 + 400/√2 = +82,8 kN (arrancamento, e não os
    /// 200 kN de compressão do pilar) e V = 400/√2 = 282,8 kN, com o pilar lançado de baixo para cima ou de cima para baixo.
    /// O baldrame de concreto, que apoia direto no bloco, e a diagonal com base própria ficam de fora.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_diagonal_no_pe_do_pilar_entra_na_base(bool downwards)
    {
        var (model, c) = Model();
        var column = model.Members.First(m => m.Id == 1);
        model = new StructuralModel();
        var foot = model.AddNode(1, 0, 0, 0);
        var top = model.AddNode(2, 0, 0, 3);
        model.AddMember(new Member(1, downwards ? top : foot, downwards ? foot : top, column.Section, column.Material));
        model.AddMember(new Member(2, foot, model.AddNode(3, 3, 0, 3), column.Section, column.Material));
        model.AddMember(new Member(3, foot, model.AddNode(4, 0, 3, 0), column.Section, column.Material with { Kind = MaterialKind.CastInPlaceConcrete }));

        var n = -200 + 400 / Math.Sqrt(2);
        var forces = new Braced();
        var end = Assert.Single(ConnectionForces.At(model, forces, c, ForceFilter.All));
        Assert.Equal(n, end.Forces.N, 6);
        Assert.Equal(12, end.Forces.My, 6); // a diagonal só tem força normal: o momento segue o do pilar
        // A resultante, vista como carga no nó, é a soma vetorial das duas barras.
        var load = ConnectionFem.At(model, 1, end).Force;
        Assert.Equal(0, (load - new Vector3(400 / Math.Sqrt(2), 0, n)).Length, 6);

        var check = ColumnBaseDesign.Governing(model, forces, c).Check!;
        Assert.Equal(-n, check.Axial, 6);
        Assert.Equal(400 / Math.Sqrt(2), check.Shear, 6);
        Assert.False(check.Result.Ok); // sem compressão não há atrito para a cortante

        model.Connections = [new ColumnBaseConnection(9, 1, 2, 1, 4, 0.019, 0.04, 0.2, 0.025, "MR250", "ASTM A36", 25e3)];
        Assert.Equal(-200, Assert.Single(ConnectionForces.At(model, forces, c, ForceFilter.All)).Forces.N, 6);
        Assert.True(ColumnBaseDesign.Governing(model, forces, c).Check!.Result.Ok); // só com a força do pilar a mesma base passa
    }

    /// <summary>
    /// Barra rígida no pé: o momento dela soma com o do pilar no equilíbrio do nó. Viga em +X com M_y = −30 kN·m no nó inicial
    /// aplica o momento global −M_y·y_viga; o pilar de mesmo eixo local y recebe a parcela projetada nele.
    /// </summary>
    [Fact]
    public void O_momento_da_outra_barra_soma_no_pe()
    {
        var (model, c) = Model();
        var foot = model.Nodes.First(x => x.Id == 1);
        var column = model.Members.First(m => m.Id == 1);
        model.AddMember(new Member(2, foot, model.AddNode(3, 3, 0, 0), column.Section, column.Material));
        var forces = new Moments();
        var total = ConnectionFem.At(model, 1, new MemberEndForces(1, "C1", forces.Stations(1, "C1")[0])).Moment
            + ConnectionFem.At(model, 1, new MemberEndForces(2, "C1", forces.Stations(2, "C1")[0])).Moment;
        var read = ConnectionFem.At(model, 1, Assert.Single(ConnectionForces.At(model, forces, c, ForceFilter.All))).Moment;
        Assert.Equal(0, (total - read).Length, 9);
        Assert.True((read - ConnectionFem.At(model, 1, new MemberEndForces(1, "C1", forces.Stations(1, "C1")[0])).Moment).Length > 29);
    }

    private sealed class Moments : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var f = memberId == 1 ? new SectionForces(0, -200, 3, 5, 1, 12, 2) : new SectionForces(0, 4, 6, 7, 2, -30, 3);
            return new[] { f, f };
        }
    }

    [Fact]
    public void Base_goes_to_Revit_with_plate_and_anchors()
    {
        // NBR 8800, 6.7.2.1: ℓx = d + 4·a1 e ℓy = (0,5·nb − 1)·a2 + 2·a1; os chumbadores ficam a a1 da mesa, então a d + 2·a1 um do outro (d = 250 mm).
        var (model, c) = Model();
        var v = RevitConnections.Map(model, c).Values;
        Assert.Equal((0.025, 0.28, 0.41), (v["plate.thickness"], Math.Round(v["plate.width"], 9), Math.Round(v["plate.height"], 9)));
        Assert.Equal((0.019, 2.0, 2.0, 0.2), (v["anchor.diameter"], v["anchor.rows"], v["anchor.columns"], v["anchor.gauge"]));
        Assert.Equal((0.33, 0.04), (Math.Round(v["anchor.pitch"], 9), Math.Round(v["anchor.end"], 9)));
    }

    // Base de galpão com vento: 47 kN de compressão e momento (caso C3).
    private sealed class Uplifted(double m) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => [new(0, -47, 0, 5, 0, m, 0), new(4, -47, 0, 5, 0, 0, 0)];
    }

    /// <summary>
    /// A sapata lançada depois da base folga o concreto (A₂/A₁ até 4, NBR 8800:2024, 6.6.5), encurta a faixa comprimida do caso C3 e pede mais
    /// placa: a base dimensionada antes dela tem de servir aos dois extremos.
    /// </summary>
    [Fact]
    public void Base_dimensionada_antes_da_sapata_atende_depois_dela()
    {
        var (model, c) = Model();
        static ColumnBaseConnection With(ColumnBaseConnection b, double ratio) => new(b.Id, b.Node, b.Column, b.Type, b.Anchors, b.AnchorDiameter, b.A1, b.A2, b.PlateThickness, b.PlateSteel, b.AnchorSteel, b.Fck, ratio) { ShearLug = b.ShearLug, WeldLeg = b.WeldLeg };
        var failed = 0;
        for (var m = 20.0; m <= 90; m += 10)
        {
            var forces = new Uplifted(m);
            bool Ok(ColumnBaseConnection b) => ColumnBaseDesign.Governing(model, forces, b).Check!.Result.Ok;
            var sized = SpliceBaseSizing.Size(model, new Reserve(forces), c);
            Assert.All(new[] { 1.0, 2, 4 }, ratio => Assert.True(Ok(With(sized, ratio)), $"M = {m}, A₂/A₁ = {ratio}"));
            // A placa que só olha o concreto sem folga às vezes não serve depois.
            failed += Ok(With(SpliceBaseSizing.Size(model, forces, c), 4)) ? 0 : 1;
        }

        Assert.True(failed > 0);
    }
}
