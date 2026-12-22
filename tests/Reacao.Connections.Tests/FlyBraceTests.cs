using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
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

    private sealed class Hogging(double my) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId <= 2 ? [new(0, 0, 0, 0, 0, my, 0), new(2, 0, 0, 0, 0, my, 0), new(4, 0, 0, 0, 0, my, 0)] : [new(0, 0, 0, 0, 0, 0, 0), new(6, 0, 0, 0, 0, 0, 0)];
    }

    private static StructuralModel Shed()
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
}
