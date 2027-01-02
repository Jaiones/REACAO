using Reacao.Codes.Nbr;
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

/// <summary>
/// Mão-francesa da terça na tesoura (AISC 360-22, Apêndice 6, 6.3.2a, contenção nodal; cantoneira pela NBR 8800 5.3.5.4.2).
/// Tesoura W 250 × 25,3 de 8 m em duas barras (uma peça), terças Ue 150 nas pontas e no meio, momento negativo de
/// 20 kN·m em toda a tesoura (mesa inferior comprimida).
/// </summary>
public class FlyBraceTests
{
    private static Section S(string designation) => ProfileCatalogs.FindAll(designation).First().ToCoreSection();

    private static readonly Material Steel = SteelGrades.MR250.ToCoreMaterial();

    internal sealed class Hogging(double my) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId <= 2 ? [new(0, 0, 0, 0, 0, my, 0), new(2, 0, 0, 0, 0, my, 0), new(4, 0, 0, 0, 0, my, 0)] : [new(0, 0, 0, 0, 0, 0, 0), new(6, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>M_y no nó 2 igual a −20 kN·m, com troca de sinal na barra 2.</summary>
    private sealed class Inflection : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 1 ? [new(0, 0, 0, 0, 0, -60, 0), new(4, 0, 0, 0, 0, -20, 0)] : [new(0, 0, 0, 0, 0, -20, 0), new(4, 0, 0, 0, 0, 20, 0)];
    }

    /// <summary>
    /// NBR 8800:2024, 4.12.3.3: C_d = 2 na contenção junto do ponto de inflexão, mesmo com a inflexão na barra ao lado; rigidez
    /// 10·γ_r·M·C_d/(L_bb·h_o) com γ_r = 1,35.
    /// </summary>
    [Fact]
    public void Travamento_dobra_junto_do_ponto_de_inflexao()
    {
        var model = Shed();
        Assert.Equal(("ELU", -20.0, 2.0), FlyBraceDesign.Hogging(model, new Inflection(), model.GetMember(1), 2));
        Assert.Equal(("ELU", -20.0, 1.0), FlyBraceDesign.Hogging(model, new Hogging(-20), model.GetMember(1), 2));
        var steps = FlyBraceDesign.Check(new FlyBraceLayout("L 50,80 x 4,76", 0.016), 0.5, 0.35, 0.246, 20, 4, 0.00225, "MR250", cd: 2).All().ToList();
        Assert.Equal(2 * 0.02 * 20 / 0.246 * 0.5 / 0.35, steps.Single(s => s.Title == "Força do travamento nodal").Value, 1e-9);
        var stiffness = steps.Single(s => s.Title == "Rigidez do travamento nodal");
        Assert.Equal(10 * 1.35 * 20 * 2 / (4 * 0.246), stiffness.Value * stiffness.Verdict!.Utilization, 1e-6);
    }

    internal static StructuralModel Shed()
    {
        var m = new StructuralModel();
        var (rafter, purlin) = (S("W 250 x 25,3"), S("Ue 150 x 60 x 20 x 2,25"));
        var a = m.AddNode(1, 0, 0, 6);
        var mid = m.AddNode(2, 0, 4, 6);
        var b = m.AddNode(3, 0, 8, 6);
        var beam = new MemberDesign { Role = MemberRole.Beam };
        m.AddMember(new Member(1, a, mid, rafter, Steel) { Design = beam });
        m.AddMember(new Member(2, mid, b, rafter, Steel) { Design = beam });
        m.SetPiece(new MemberPiece("Tesoura", [1, 2]));
        var id = 3;
        foreach (var n in new[] { a, mid, b })
        {
            m.AddMember(new Member(id++, m.AddNode(10 + n.Id, -6, n.Y, 6), n, purlin, Steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        }

        return m;
    }

    /// <summary>
    /// Conta fechada: h_o = d − t_f da W 250 × 25,3 do catálogo, P_br = 0,02·20/0,246 = 1,626 kN e, a 45°, N = P_br·√2.
    /// </summary>
    [Fact]
    public void Mao_francesa_sai_onde_a_mesa_inferior_comprime_e_trava_a_peca()
    {
        var model = Shed();
        var forces = new Hogging(-20);
        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), forces).Connections.OfType<GenericConnection>().ToList();
        var fly = made.Where(c => c.Template == nameof(PurlinTemplates.FlyBrace)).ToList();
        Assert.NotEmpty(fly);
        Assert.Contains(fly, c => c.Node == 2);
        Assert.All(fly, c => Assert.Single(c.Operations.OfType<ProfileOperation>()));

        model.Connections = [.. made];
        var check = ConnectionChecks.Run(model, forces).Single(r => r.Connection.Node == 2 && fly.Contains(r.Connection));
        Assert.True(check.Trail!.Verdict!.Ok, check.Problem);
        var h0 = ConnectionChecks.Dimension(model.Members.First(), "d")!.Value - ConnectionChecks.Dimension(model.Members.First(), "tf")!.Value;
        var force = check.Trail.All().Single(s => s.Title == "Força do travamento nodal");
        Assert.Equal(0.02 * 20 / h0 * Math.Sqrt(2), force.Value, 6);

        // A cantoneira a 45° flete a terça de 6 m com P = P_br: M = P·a·(6 − a)/6, em a = projeção da cantoneira, contra o M_Rd da
        // própria terça nos 6 m destravados.
        var purlin = check.Trail.All().Single(s => s.Title.StartsWith("Flexão da terça", StringComparison.Ordinal));
        var a = PurlinTemplates.ReadFlyBrace(model, (GenericConnection)check.Connection)!.Value.Reach;
        Assert.Equal(0.02 * 20 / h0 * a * (6 - a) / 6, purlin.Value, 1e-6);
        Assert.InRange(purlin.Verdict!.Utilization, 0.05, 1);
        // Com o momento da tesoura que leva a terça ao limite, mais 1 %, a terça não aguenta, e a ligação deixa de atender.
        var heavy = ConnectionChecks.Run(model, new Hogging(-20 / purlin.Verdict.Utilization * 1.01)).Single(r => r.Connection == check.Connection).Trail!;
        Assert.False(heavy.All().Single(s => s.Title == purlin.Title).Verdict!.Ok);
        Assert.False(heavy.Verdict!.Ok);

        // A peça de 8 m passa a ter a mesa inferior travada no meio: L_b = 4 m em vez de 8 m.
        var with = new SteelMemberDesigner(new ConnectionNetSections(model)).Check(model, forces, [1], TestContext.Current.CancellationToken).Single();
        var without = new SteelMemberDesigner().Check(model, forces, [1], TestContext.Current.CancellationToken).Single();
        Assert.Contains(with.Notes, n => n.Id == "MAO_FRANCESA");
        var (uWith, uWithout) = (with.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, without.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization);
        Assert.True(uWith < uWithout, $"{uWith} ≥ {uWithout}");
    }

    [Fact]
    public void Sem_momento_negativo_nao_ha_mao_francesa()
    {
        var made = BracingTemplates.Generate(Shed(), new ConnectionPreference(false, false), new Hogging(20)).Connections.OfType<GenericConnection>();
        Assert.DoesNotContain(made, c => c.Template == nameof(PurlinTemplates.FlyBrace));
    }

    /// <summary>
    /// O parafuso fica no eixo da alma da terça, a d/2 da mesa: o l_f do rasgamento na alma (NBR 8800:2024 6.3.3.3) é
    /// d/2 − d_furo/2, e não a borda da cantoneira. Ue 150 × 2,25 e parafuso de 16 mm.
    /// </summary>
    [Fact]
    public void Rasgamento_na_alma_da_terca_usa_a_distancia_ate_a_mesa()
    {
        var l = new FlyBraceLayout("L 50,80 x 4,76", 0.016);
        var step = FlyBraceDesign.Check(l, 0.5, 0.35, 0.246, 600, 4, 0.00225, "MR250", purlinDepth: 0.150).All()
            .Single(s => s.Title == "Pressão de contato na alma da terça");
        var force = 0.02 * 600 / 0.246 * 0.5 / 0.35; // acima da força mínima de 45 kN
        var hole = Nbr8800Connections.Hole(0.016, HoleKind.Standard).Width;
        var direct = Nbr8800Connections.Bearing(0.075 - hole / 2, 0.016, 0.00225, ConnectionMaterials.Steel("MR250"), force: force).Trail;
        Assert.Equal(direct.Verdict!.Utilization, step.Verdict!.Utilization, 12);
    }

    /// <summary>
    /// Força mínima (NBR 8800:2024, 6.1.5.2): a do travamento, 0,02·20/0,246·0,5/0,35 = 2,3 kN, sobe a 45 kN na ligação, com
    /// aviso; a cantoneira comprimida segue com a da análise. Dois parafusos de 16 mm na alma de 2,25 mm da terça, a 48 mm:
    /// l_f = 48 − 17,5 = 30,5 mm, 1,2·30,5·2,25·400/1,35 = 24,4 kN em cada um, contra 22,5 kN.
    /// </summary>
    [Fact]
    public void Ligacao_da_mao_francesa_para_45_kN()
    {
        var steps = FlyBraceDesign.Check(new FlyBraceLayout("L 50,80 x 4,76", 0.016, 2, 0.040), 0.5, 0.35, 0.246, 20, 4, 0.00225, "MR250", purlinDepth: 0.150, finEdge: 0.034).All().ToList();
        double Force(string title) => steps.Single(s => s.Title == title) is var s ? s.Verdict!.Utilization * s.Value : 0;
        Assert.Equal(45, Force("Parafuso, corte simples"), 6);
        Assert.Equal(45, Force("Pressão de contato na cantoneira"), 6);
        Assert.Equal(0.02 * 20 / 0.246 * 0.5 / 0.35, Force("Cantoneira comprimida"), 6);
        Assert.Equal(22.5, Force("Pressão de contato na alma da terça"), 6);
        Assert.Equal(24.4, steps.Single(s => s.Title == "Pressão de contato na alma da terça").Value, 24.4 * 0.02);
        Assert.Contains("6.1.5.2", steps.Single(s => s.Id.StartsWith("ligacao.forca-minima", StringComparison.Ordinal)).Comment, StringComparison.Ordinal);
        Assert.True(steps[0].Verdict!.Ok);
    }

    /// <summary>Com diagonal de cantoneira no nó, a cartela dela ocupa a mesa inferior: a mão-francesa não sai ali.</summary>
    [Fact]
    public void Sem_mao_francesa_onde_chega_diagonal_de_cartela()
    {
        var model = Shed();
        var far = model.AddNode(30, 6, 0, 6);
        model.AddMember(new Member(30, model.Nodes.Single(n => n.Id == 2), far, S("L 50,80 x 4,76"), Steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Hogging(-20)).Connections.OfType<GenericConnection>();
        // Sem a diagonal o mesmo nó tem mão-francesa (Mao_francesa_sai_onde_a_mesa_inferior_comprime_e_trava_a_peca).
        Assert.DoesNotContain(made, c => c.Template == nameof(PurlinTemplates.FlyBrace) && c.Node == 2);
    }

    /// <summary>
    /// A força do travamento troca de sentido, então a cantoneira também vai tracionada (NBR 8800 5.2): L 38,10 × 4,76
    /// (A = 4,76·(2·38,10 − 4,76) = 340 mm²) com um parafuso de 16 mm, furo 17,5 + 2 mm (5.2.4): A_n = 340 − 19,5·4,76 =
    /// 247 mm², C_t = 0,60 (AISC 360-22, Tab. D3.1, caso 8), A_e = 148 mm². A36: 148·400/1,35 = 44,0 kN contra
    /// 340·250/1,10 = 77,3 kN no escoamento.
    /// </summary>
    [Fact]
    public void Cantoneira_tambem_tracionada_pela_secao_liquida()
    {
        var step = FlyBraceDesign.Check(new FlyBraceLayout("L 38,10 x 4,76", 0.016), 0.5, 0.35, 0.246, 20, 4, 0.00225, "MR250").All()
            .Single(s => s.Title == "Cantoneira tracionada");
        Assert.Equal(44.0, step.Value, 44.0 * 0.02);
    }

    /// <summary>
    /// A escolha vale pelos 45 kN de 6.1.5.2 mesmo com momento de ruído na análise: a L 38,10 × 4,76 com um parafuso (44,0 kN
    /// na seção líquida, teste acima) não sai, porque reprovaria a 1,02 assim que o momento da tesoura crescesse.
    /// </summary>
    [Fact]
    public void Escolha_da_cantoneira_vale_pelos_45_kN_mesmo_com_momento_quase_nulo()
    {
        var layout = FlyBraceDesign.Size(0.5, 0.35, 0.246, 1e-6, 4, 0.00225, "MR250", purlinDepth: 0.150, finEdge: 0.034);
        Assert.NotEqual("L 38,10 x 4,76", layout.Angle);
        Assert.True(FlyBraceDesign.Check(layout, 0.5, 0.35, 0.246, 20, 4, 0.00225, "MR250", purlinDepth: 0.150, finEdge: 0.034).Verdict!.Ok);
    }

    /// <summary>
    /// A terça apoia sobre a mesa de cima, então a cantoneira a 45° sobe do furo da chapa (55 mm acima da mesa inferior) até a
    /// meia altura da terça: a = d − t_f − 0,055 + 0,150/2. Gravada curta, só até o eixo da tesoura (antes de 02/01/2027), é
    /// verificada com o comprimento que precisa ter.
    /// </summary>
    [Fact]
    public void Cantoneira_vai_ate_a_meia_altura_da_terca_sobre_a_mesa()
    {
        var model = Shed();
        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Hogging(-20)).Connections.OfType<GenericConnection>()
            .First(c => c.Template == nameof(PurlinTemplates.FlyBrace) && c.Node == 2);
        var (d, tf) = (ConnectionChecks.Dimension(model.GetMember(1), "d")!.Value, ConnectionChecks.Dimension(model.GetMember(1), "tf")!.Value);
        var length = (d - tf - 0.055 + 0.075) * Math.Sqrt(2);
        var fly = PurlinTemplates.ReadFlyBrace(model, made)!.Value;
        Assert.Equal(length, fly.Length, 1e-6);
        Assert.Equal(length + 2 * fly.Layout.Edge, made.Operations.OfType<ProfileOperation>().Single().Length, 1e-6);

        var old = new GenericConnection(made.Id, made.Node, made.SupportingMember, made.SupportedMember, made.Face,
            made.Operations.Select(o => o is ProfileOperation p ? p with { Length = 0.10 + 2 * fly.Layout.Edge } : o).ToList(), made.OtherMembers) { Template = made.Template };
        Assert.Equal(length, PurlinTemplates.ReadFlyBrace(model, old)!.Value.Length, 1e-6);
    }

    /// <summary>
    /// Rigidez com a terça: a cantoneira em série com a viga biapoiada sob carga no ponto a, δ = P·a²·b²/(3·E·I·L) (tabelas de
    /// flechas, por exemplo Hibbeler, Resistência dos Materiais, 7. ed., Apêndice C); os lados com cantoneira somam.
    /// E·I = 500 kN·m², L = 6 m, a = 0,35 m: 3·500·6/(0,35·5,65)² = 2301,5 kN/m.
    /// </summary>
    [Fact]
    public void Rigidez_conta_a_flexao_da_terca()
    {
        CalcStep Stiffness(params (double, double)[] purlins) => FlyBraceDesign.Check(new FlyBraceLayout("L 50,80 x 4,76", 0.016), 0.5, 0.35, 0.246, 20, 4, 0.00225, "MR250", purlins: purlins)
            .All().Single(s => s.Title == "Rigidez do travamento nodal");
        var bar = Stiffness().Value;
        var one = 1 / (1 / bar + 1 / 2301.5);
        Assert.Equal(one, Stiffness((500, 6)).Value, one * 1e-4);
        Assert.Equal(2 * one, Stiffness((500, 6), (500, 6)).Value, one * 2e-4);
        Assert.Equal((Steel.ElasticModulus * S("Ue 150 x 60 x 20 x 2,25").InertiaY, 6.0), FlyBraceDesign.Purlins(Shed(), [Shed().GetMember(4)], 2).Single());
    }
}
