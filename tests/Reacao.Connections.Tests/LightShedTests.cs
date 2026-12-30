using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Connections.Tests.ShedAccessoriesTests;

namespace Reacao.Connections.Tests;

/// <summary>
/// Galpão leve de treliça com banzos U formados a frio (varredura do galpão 10 × 20 de 25/12): terça sobre o banzo
/// estreito, mão-francesa de cantoneira modelada até a terça e X de barra redonda no banzo U deitado.
/// </summary>
public class LightShedTests
{
    private sealed class Axial(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, 0, 0, 0, 0, 0), new SectionForces(1, n, 0, 0, 0, 0, 0) };
    }

    /// <summary>
    /// Conta fechada: a chapa de apoio de 0,12 m sobre um apoio de 0,05 m (aba do banzo U 150 × 50) fica engastada só
    /// nessa largura. M_Rd = 0,05·0,0063²/4·250 MPa/1,10 = 0,1128 kN·m (NBR 8800:2024, 5.4.2.2), e a solda tem os dois
    /// filetes de 0,05 m em vez de 0,12 m.
    /// </summary>
    [Fact]
    public void Chapa_de_apoio_sobre_banzo_estreito_fica_na_largura_do_apoio()
    {
        var ue = new PurlinSection(0.150, 0.002, 0.018);
        var l = new PurlinLayout(2, 0.012, 0.040, 0.025, 0.0063, 0.005);
        var wide = PurlinDesign.Check(ue, l, "ASTM A36", 6, 8, 1);
        var narrow = PurlinDesign.Check(ue, l, "ASTM A36", 6, 8, 1, seat: 0.05);
        var plate = narrow.All().Single(s => s.Title == "Chapa de apoio à flexão fora do plano");
        Assert.Equal(0.05 * 0.0063 * 0.0063 / 4 * 250e3 / 1.10, plate.Value, 6);
        double Weld(CalcStep t) => t.All().Single(s => s.Title == "Solda da chapa de apoio na mesa, por cordão").Value;
        Assert.True(Weld(narrow) < Weld(wide) / 2);
    }

    /// <summary>
    /// X de barra redonda na cobertura entre duas tesouras de banzo U 150 × 50 × 4,75 deitado (alma na horizontal, abas
    /// para baixo, como no galpão 10 × 20): a barra chega quase ao longo da terça e fura a aba vertical do banzo. A
    /// verificação é a da corrente (NBR 14762 10.5.3.2 por analogia, 1,5·t·d_w·f_u/2,00) com a aba de 4,75 mm.
    /// </summary>
    [Fact]
    public void X_de_barra_redonda_fura_a_aba_do_banzo_U_deitado()
    {
        var model = new StructuralModel();
        var chord = S("U 150 x 50 x 4,75") with { AxisOnLocalY = SectionAxis.Y };
        var (purlin, rod) = (S("Ue 200 x 75 x 20 x 2,00"), S("Redondo 12,70"));
        var n = new Dictionary<(int, int), Node>();
        var id = 0;
        foreach (var y in new[] { 0, 6 })
        {
            foreach (var x in new[] { 0, 3, 6 })
            {
                n[(x, y)] = model.AddNode(++id, x, y, 6);
            }
        }

        var m = 0;
        var beam = new MemberDesign { Role = MemberRole.Beam };
        foreach (var y in new[] { 0, 6 })
        {
            model.AddMember(new Member(++m, n[(0, y)], n[(3, y)], chord, Steel) { Design = beam });
            model.AddMember(new Member(++m, n[(3, y)], n[(6, y)], chord, Steel) { Design = beam });
        }

        foreach (var x in new[] { 0, 3, 6 })
        {
            model.AddMember(new Member(++m, n[(x, 0)], n[(x, 6)], purlin, Steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        }

        var tie = new MemberDesign { Role = MemberRole.Tie };
        model.AddMember(new Member(++m, n[(0, 0)], n[(3, 6)], rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(++m, n[(3, 0)], n[(0, 6)], rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Axial(8)).Connections.OfType<GenericConnection>().ToList();
        var through = made.Where(c => c.Template == nameof(PurlinTemplates.SagRod)).ToList();
        Assert.Equal(4, through.Count);
        Assert.All(through, c => Assert.Equal(MemberRole.Beam, model.Members.First(x => x.Id == c.SupportingMember).Design!.Role));

        model.Connections = [.. made];
        var checks = ConnectionChecks.Run(model, new Axial(8)).Where(r => through.Contains(r.Connection)).ToList();
        Assert.Equal(4, checks.Count);
        Assert.All(checks, r => Assert.True(r.Trail!.Verdict!.Ok, r.Problem));
        var web = checks[0].Trail!.All().Single(s => s.Title == "Rasgamento da alma sob a arruela");
        Assert.Equal(1.5 * 0.00475 * 0.0254 * 400e3 / 2.00, web.Value, 2);
    }

    /// <summary>
    /// Diagonal da cobertura ancorada na terça no meio do vão (sem tesoura no nó): a barra inclinada no plano da
    /// cobertura fura a alma da terça e entra na linha de corrente.
    /// </summary>
    [Fact]
    public void Diagonal_de_barra_redonda_ancorada_na_terça()
    {
        var model = new StructuralModel();
        var (purlin, rod) = (S("Ue 200 x 75 x 20 x 2,00"), S("Redondo 12,70"));
        var role = new MemberDesign { Role = MemberRole.Purlin };
        var tie = new MemberDesign { Role = MemberRole.Tie };
        var mid = model.AddNode(2, 3, 1.5, 6);
        model.AddMember(new Member(1, model.AddNode(1, 3, 0, 6), mid, purlin, Steel) { Design = role });
        model.AddMember(new Member(2, mid, model.AddNode(3, 3, 3, 6), purlin, Steel) { Design = role });
        model.AddMember(new Member(3, mid, model.AddNode(4, 4.5, 0, 6), rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Axial(8)).Connections.OfType<GenericConnection>().ToList();
        var sag = Assert.Single(made, c => c.Template == nameof(PurlinTemplates.SagRod) && c.Node == 2);
        Assert.Equal(3, sag.SupportedMember);
        Assert.Contains(sag.SupportingMember, new[] { 1, 2 });
    }

    /// <summary>
    /// Mão-francesa de cantoneira L 50,8 × 3,17 modelada da terça Ue 200 (contínua no nó) até a tesoura W 250, no plano
    /// da alma da terça: parafusada direto na alma, sem chapa. O esmagamento da alma de 2 mm sai pela NBR 14762:2010,
    /// 10.3.5: α_e·d·t·f_u/1,55, α_e = 0,183·2 + 1,53 = 1,896.
    /// </summary>
    [Fact]
    public void Mão_francesa_modelada_vai_direto_na_alma_da_terça()
    {
        var model = new StructuralModel();
        var (purlin, angle, rafter) = (S("Ue 200 x 75 x 25 x 3,00"), S("L 63,50 x 6,35"), S("W 250 x 25,3"));
        var p = model.AddNode(2, 0, 0.5, 5.5);
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(1, model.AddNode(1, 0, -1, 5.5), p, purlin, Steel) { Design = role });
        model.AddMember(new Member(2, p, model.AddNode(3, 0, 2, 5.5), purlin, Steel) { Design = role });
        var foot = model.AddNode(4, 0, 0, 5.0);
        model.AddMember(new Member(3, model.AddNode(5, -1, 0, 5.0), foot, rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(4, foot, model.AddNode(6, 1, 0, 5.0), rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(5, p, foot, angle, Steel) { Design = new MemberDesign { Role = MemberRole.Brace } });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Axial(5)).Connections.OfType<GenericConnection>().ToList();
        var direct = Assert.Single(made, c => c.Node == 2 && c.SupportedMember == 5);
        Assert.Equal(nameof(BracingTemplates.Direct), direct.Template);
        Assert.Contains(direct.SupportingMember, new[] { 1, 2 });

        model.Connections = [.. made];
        var check = ConnectionChecks.Run(model, new Axial(5)).Single(r => r.Connection == direct);
        Assert.True(check.Trail!.Verdict!.Ok, check.Problem);
        var bearing = check.Trail.All().Single(s => s.Title == "Esmagamento da alma do apoio (NBR 14762)");
        var d = bearing.Symbols!.Single(s => s.Name == "d").Value;
        Assert.Equal((0.183 * 3 + 1.53) * d * 0.003 * 400e3 / 1.55, bearing.Value, 3);
    }
    /// <summary>
    /// A mesma mão-francesa com a terça girada como na cobertura a 10% (5,7°): a aba vertical da cantoneira não deita na
    /// alma inclinada (achado da frente Revit no galpão IBLab), e a ponta vai na cartela soldada na terça.
    /// </summary>
    [Fact]
    public void Mão_francesa_vertical_na_terça_inclinada_vai_na_cartela()
    {
        var model = new StructuralModel();
        var (purlin, angle, rafter) = (S("Ue 200 x 75 x 20 x 2,00"), S("L 50,80 x 3,17"), S("W 250 x 25,3"));
        var p = model.AddNode(2, 0, 0.5, 5.5);
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(1, model.AddNode(1, 0, -1, 5.5), p, purlin, Steel) { Design = role, RollAngle = -0.0997 });
        model.AddMember(new Member(2, p, model.AddNode(3, 0, 2, 5.5), purlin, Steel) { Design = role, RollAngle = -0.0997 });
        var foot = model.AddNode(4, 0, 0, 5.0);
        model.AddMember(new Member(3, model.AddNode(5, -1, 0, 5.0), foot, rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(4, foot, model.AddNode(6, 1, 0, 5.0), rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(5, p, foot, angle, Steel) { Design = new MemberDesign { Role = MemberRole.Brace } });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Axial(5)).Connections.OfType<GenericConnection>().ToList();
        var gusset = Assert.Single(made, c => c.Node == 2 && c.SupportedMember == 5);
        Assert.Equal(nameof(BracingTemplates.Gusset), gusset.Template);
        model.Connections = [.. made];
        var check = ConnectionChecks.Run(model, new Axial(5)).Single(r => r.Connection == gusset);
        Assert.True(check.Trail!.Verdict!.Ok, check.Problem);
    }
}
