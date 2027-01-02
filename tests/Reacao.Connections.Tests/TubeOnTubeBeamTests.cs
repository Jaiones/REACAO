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
/// Viga secundária de tubo soldada de lado na viga principal de tubo, as duas em pé (mezanino de metalon). Antes o nó só lia a normal,
/// e a ligação de uma viga rotulada saía atendendo com zero.
/// </summary>
public class TubeOnTubeBeamTests
{
    private static Section S(string d) => ProfileCatalogs.FindAll(d).First().ToCoreSection();

    private sealed class Shear(double v) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 3 ? [new(0, 0, 0, v, 0, 0, 0), new(3, 0, 0, -v, 0, 0, 0)] : [new(0, 0, 0, 0, 0, 0, 0), new(2, 0, 0, 0, 0, 0, 0)];
    }

    private static StructuralModel Floor(string girder, string secondary, MemberRole role = MemberRole.Beam)
    {
        var (m, steel) = (new StructuralModel(), SteelGrades.MR250.ToCoreMaterial());
        var node = m.AddNode(1, 0, 0, 3);
        m.AddMember(new Member(1, m.AddNode(2, -2, 0, 3), node, S(girder), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(2, node, m.AddNode(3, 2, 0, 3), S(girder), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(3, node, m.AddNode(4, 0, 3, 3), S(secondary), steel) { Design = new MemberDesign { Role = role }, ConnectionAtStart = EndConnection.Pinned });
        return m;
    }

    /// <summary>
    /// À mão, MR250, principal 200 × 100 × 6,35 e secundária 100 × 50 × 3 com V = 60 kN: a face é a de 200 mm (β = 0,5) e a rótula fica no
    /// eixo da principal, a 50 mm dela, M_op = 3,0 kN·m. EN 1993-1-8, tabela 7.14: f_y·t₀²/γ = 9,16 kN; M_op,Rd = 9,16·[0,05·1,5/(2·0,5) +
    /// √(2·0,2·0,1·1,5/0,5)] = 3,86 kN·m. Cortante: 60/(2·0,1) = 300 kN/m contra 0,6·250e3·0,00635/1,1 = 866 kN/m. Filete de 4 mm:
    /// W_op = 0,1²/3 + 0,1·0,05 = 0,00833 m², √(360² + 300²) = 469 kN/m contra 0,6·0,7071·0,004·485e3/1,35 = 610 kN/m.
    /// </summary>
    [Fact]
    public void Secundaria_de_tubo_rotulada_leva_cortante_e_o_momento_ate_o_eixo_da_principal()
    {
        var model = Floor("Tubo 200 x 100 x 6,35", "Tubo 100 x 50 x 3,00");
        var c = BracingTemplates.TubeJoint(model, 1, 1, 1, [(3, 0.004)]);
        model.Connections = [c];
        var steps = ConnectionChecks.Run(model, new Shear(60)).Single().Trail!.All().ToList();
        double U(string title) => steps.Single(s => s.Title.StartsWith(title, StringComparison.Ordinal)).Verdict!.Utilization;
        Assert.Equal(3.0 / 3.862, U("Parede do tubo de apoio sob a viga"), 1e-3);
        Assert.Equal(300 / 865.9, U("Cortante da viga na parede"), 1e-3);
        Assert.Equal(468.6 / 609.7, U("Solda da viga com cortante e momento"), 1e-3);
        Assert.True(steps[0].Verdict!.Ok, string.Join("; ", steps.Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.False(ConnectionChecks.Run(model, new Shear(90)).Single().Trail!.Verdict!.Ok);
        // A viga é cortada na face da principal, a 50 mm do eixo.
        Assert.Equal(0.050, Math.Abs(c.Operations.OfType<ReferencePlaneOperation>().Single().At.Y), 1e-9);
    }

    /// <summary>EN 1993-1-8, tabela 7.8: h₁/t₁ até 35 e h₁/b₁ de 0,5 a 2. A viga de 150 × 50 × 3 mm em pé sai dele pelos dois (h₁ = 50 e b₁ = 150, de lado na principal; 0,5·150/50 é o pior).</summary>
    [Fact]
    public void Viga_esbelta_sai_do_dominio_do_no_soldado()
    {
        var model = Floor("Tubo 200 x 100 x 6,35", "Tubo 150 x 50 x 3,00");
        model.Connections = [BracingTemplates.TubeJoint(model, 1, 1, 1, [(3, 0.004)])];
        var range = ConnectionChecks.Run(model, new Shear(10)).Single().Trail!.All().Single(s => s.Title == "Domínio de validade do nó");
        Assert.Equal(0.5 * 150 / 50, range.Verdict!.Utilization, 1e-9);
    }

    /// <summary>O gerador soma a viga à conta da solda, e a diagonal de treliça segue só com a normal.</summary>
    [Fact]
    public void Gerador_dimensiona_a_solda_da_viga_e_a_diagonal_segue_so_com_a_normal()
    {
        var model = Floor("Tubo 200 x 100 x 6,35", "Tubo 100 x 50 x 3,00");
        var made = Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), new Shear(70)).Connections.OfType<GenericConnection>(), c => c.Template == nameof(BracingTemplates.TubeJoint));
        model.Connections = [made];
        Assert.DoesNotContain(ConnectionChecks.Run(model, new Shear(70)).Single().Trail!.All(), s => s.Verdict is { Ok: false });
        var brace = Floor("Tubo 200 x 100 x 6,35", "Tubo 100 x 50 x 3,00", MemberRole.Brace);
        brace.Connections = [BracingTemplates.TubeJoint(brace, 1, 1, 1, [(3, 0.004)])];
        Assert.DoesNotContain(ConnectionChecks.Run(brace, new Shear(0.3)).Single().Trail!.All(), s => s.Title.StartsWith("Solda da viga", StringComparison.Ordinal));
    }
}
