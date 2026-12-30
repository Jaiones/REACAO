using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Codes.Timber;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Timber;

/// <summary>Força de 1 kN de obra (NBR 7190-1:2022, 10.2.1) e contraventamento das peças comprimidas (6.6.2 e 6.6.3).</summary>
public class TimberRoofTests
{
    private sealed class Forces(Func<int, double, SectionForces>? dead, Func<int, IReadOnlyList<SectionForces>> stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations(memberId);

        public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) => dead?.Invoke(memberId, x);
    }

    private static Section Rectangle(double b, double h) => new($"{b}x{h}", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.0);

    private static Material Wood(TimberClass t) => t.ToCoreMaterial(t.E0Mean / 16);

    /// <summary>
    /// Terça 6 × 12 cm de C40 com 3,25 m, em telhado de 15°, permanente de 0,37 kN/m (Calil e Molina, Coberturas em estruturas
    /// de madeira, PINI, 2010, 2.2.2): M_x,d = 1,76 kN·m e M_y,d = 0,47 kN·m com 1,4·G + 1,4·1 kN. A resistência do livro é a
    /// da norma de 1997 (16 MPa e k_M = 0,5); aqui, 0,7·40/1,4 = 20 MPa e k_M = 0,7.
    /// </summary>
    [Fact]
    public void Terca_de_Calil_e_Molina_com_uma_pessoa_no_meio_do_vao()
    {
        const double length = 3.25, p = 0.37;
        var (cos, sin) = (Math.Cos(Math.PI / 12), Math.Sin(Math.PI / 12));
        SectionForces Dead(int _, double x) => new(x, 0, p * sin * (length / 2 - x), p * cos * (length / 2 - x), 0, p * cos * x * (length - x) / 2, p * sin * x * (length - x) / 2);

        MemberCheckResult Check(MemberRole role, double span, bool cases = true)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, span, 0), Rectangle(0.06, 0.12), Wood(TimberClasses.C40)) { RollAngle = Math.PI / 12, Design = new MemberDesign { Role = role } });
            model.AddSupport(Support.Pinned(model.GetNode(1)));
            model.AddSupport(Support.Pinned(model.GetNode(2)));
            model.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
            return Assert.Single(new TimberMemberDesigner().Check(model, new Forces(cases ? Dead : null, id => [Dead(id, 0), Dead(id, span / 2), Dead(id, span)])));
        }

        var c = Check(MemberRole.Purlin, length).Checks.Single(x => x.Id == "nbr7190.obra");
        Assert.Equal(1.76, c.Forces!.My, 0.01);
        Assert.Equal(0.47, c.Forces.Mz, 0.01);
        Assert.Equal((c.Forces.My / 144e-6 + 0.7 * c.Forces.Mz / 72e-6) / 20_000, c.Utilization, 1e-9);
        Assert.True(c.Utilization > 0.8);

        // Viga de piso em nível e vão até 70 cm: sem a força de obra. Fonte sem os casos de carga: pendência.
        Assert.DoesNotContain(Check(MemberRole.Beam, length).Checks, x => x.Id == "nbr7190.obra");
        Assert.DoesNotContain(Check(MemberRole.Purlin, 0.7).Checks, x => x.Id == "nbr7190.obra");
        Assert.Contains(Check(MemberRole.Purlin, length, cases: false).Pending(), n => n.Id == TimberRoof.Pending);
    }

    /// <summary>Balanço: a força vai para a ponta livre, M_d = 1,4·1 kN·L.</summary>
    [Fact]
    public void Balanco_recebe_a_pessoa_na_ponta()
    {
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 1, 0, 0), Rectangle(0.06, 0.12), Wood(TimberClasses.C40)) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        model.AddSupport(Support.Fixed(model.GetNode(1)));
        var r = Assert.Single(new TimberMemberDesigner().Check(model, new Forces(null, _ => [new(0, 0, 0, 0.1, 0, -0.05, 0), new(1, 0, 0, 0, 0, 0, 0)])));
        Assert.Equal(1.4, r.Checks.Single(x => x.Id == "nbr7190.obra").Forces!.My, 1e-9);
    }

    /// <summary>
    /// Pilar de 6 m travado no meio por uma escora: F_1d = 90/150 = 0,6 kN e, com m = 2 (α_m = 1, Tabela 9),
    /// K = 2·π²·E_0,ef·I/L_1³.
    /// </summary>
    [Fact]
    public void Escora_recebe_a_compressao_do_pilar_sobre_150()
    {
        MemberCheckResult Strut(double n, double braced)
        {
            var model = new StructuralModel();
            var (a, b, c, d) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), model.AddNode(3, 0, 0, 6), model.AddNode(4, 2, 0, 3));
            var design = new MemberDesign { Role = MemberRole.Column, BucklingY = new() { Length = braced }, BucklingZ = new() { Length = braced } };
            model.AddMember(new Member(1, a, b, Rectangle(0.15, 0.15), Wood(TimberClasses.D30)) { Design = design });
            model.AddMember(new Member(2, b, c, Rectangle(0.15, 0.15), Wood(TimberClasses.D30)) { Design = design });
            model.AddMember(new Member(3, b, d, Rectangle(0.05, 0.10), Wood(TimberClasses.D30)) { Design = new MemberDesign { Role = MemberRole.Brace } });
            model.AddSupport(Support.Pinned(a));
            model.AddSupport(Support.Pinned(c));
            model.AddSupport(Support.Pinned(d));
            return new TimberMemberDesigner().Check(model, new Forces(null, id => id == 3 ? [new(0, n, 0, 0, 0, 0, 0), new(2, n, 0, 0, 0, 0, 0)] : [new(0, -90, 0, 0, 0, 0, 0), new(3, -90, 0, 0, 0, 0, 0)])).Single(r => r.MemberId == 3);
        }

        // Sem esforço nenhum a escora segue não verificada: pode faltar a direção de vento.
        Assert.Empty(Strut(0, 3).Checks);

        var c = Strut(1, 3).Checks.Single(x => x.Id == "nbr7190.contraventamento");
        Assert.Equal(0.6, c.Trail.Value, 1e-9);
        var e = 0.7 * TimberClasses.D30.E0Mean;
        Assert.Equal(2 * Math.PI * Math.PI * e * Math.Pow(0.15, 4) / 12 / 27, c.Trail.Find("nbr7190.contraventamento.rigidez")!.Symbols.Single().Value, 1e-6);

        // Soma-se ao esforço próprio (6.6.4): com 5 kN de compressão a escora passa a 5,6 kN.
        var loaded = Strut(-5, 3).Checks;
        Assert.Equal(5.6 / 5, loaded.Single(x => x.Id == "nbr7190.contraventamento").Utilization / loaded.Single(x => x.Id == "nbr7190.estabilidade").Utilization, 1e-9);

        // Pilar calculado com o comprimento inteiro não conta com a escora.
        Assert.DoesNotContain(Strut(-5, 6).Checks, x => x.Id == "nbr7190.contraventamento");
    }
}
