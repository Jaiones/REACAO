using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Peça definida à mão (ADR 00197): viga biapoiada de 6 m lançada em duas barras de 3 m, a segunda desenhada ao contrário
/// (do apoio para o meio). Na peça, K·L, L_b e o vão da flecha são os 6 m; o C_b sai do diagrama da peça inteira:
/// M(x) = q·x·(L − x)/2, com M_A = M_C = 0,75·M_max e M_B = M_max, C_b = 12,5/11 (5.4.2.3; solução fechada, Martha,
/// Análise de Estruturas, 2. ed., 2017, cap. 3).
/// </summary>
public class SteelMemberDesignerPieceTests
{
    private const double Q = 40, L = 6;

    private static readonly CatalogProfile W460 = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();

    private static readonly CodeSteel A572 = new(345e3, 450e3, 200e6, 77e6);

    /// <summary>Esforços da viga inteira em x da peça; a barra 2 corre de x = 6 para x = 3.</summary>
    private sealed class Forces(double axial, params DesignCombination[] combinations) : IDesignForces
    {
        public double? Delta { get; init; }

        public IReadOnlyList<DesignCombination> Combinations => combinations;

        private static double PieceX(int member, double x) => member == 1 ? x : L - x;

        private SectionForces At(int member, double x)
        {
            var px = PieceX(member, x);
            return new(x, axial, 0, Q * (L / 2 - px), 0, Q * px * (L - px) / 2, 0);
        }

        public double? Deflection(int memberId, string combination) => combination == "ELS" ? Delta : null;

        public SectionForces? ForcesAt(int memberId, string combination, double x) => combination == "ELU" ? At(memberId, x) : null;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            combination == "ELU" ? [At(memberId, 0), At(memberId, 1.5), At(memberId, 3)] : [];
    }

    private static StructuralModel Beam(MemberDesign design, bool piece = true, double kinkZ = 0)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 0, kinkZ);
        var c = model.AddNode(3, 6, 0, 0);
        var section = W460.ToCoreSection();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        model.AddMember(new Member(1, a, b, section, steel) { Design = design });
        model.AddMember(new Member(2, c, b, section, steel) { Design = design });
        if (piece)
            model.SetPiece(new MemberPiece("V1", [1, 2]));
        return model;
    }

    private static Reacao.Codes.Nbr.ISection Codes(CatalogProfile profile)
    {
        var s = (Reacao.Catalogs.Sections.ISection)profile.Section;
        var q = profile.Properties;
        return new(s.D, s.Bf, s.Tf, s.Tw, s.D - 2 * s.Tf - 2 * s.R, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx);
    }

    [Fact]
    public void Flexao_usa_Lb_e_Cb_da_peca_inteira_nas_duas_barras()
    {
        var model = Beam(new MemberDesign { Role = MemberRole.Beam });
        var results = new SteelMemberDesigner().Check(model, new Forces(0, new DesignCombination("ELU", true)));

        var expected = 180 / Nbr8800Flexure.Resistance(Codes(W460), A572, L, 12.5 / 11).Resistance;
        foreach (var r in results)
        {
            var flexure = r.Checks.Single(c => c.Id == "nbr8800.flexao.x");
            Assert.Equal(expected, flexure.Utilization, 9);
            Assert.Equal(3, flexure.X); // o meio do vão é a ponta x = 3 das duas barras
            Assert.Contains(r.Notes, n => n.Id == "PECA");
        }

        // Sem a peça, cada barra tem L_b = 3 m.
        var alone = new SteelMemberDesigner().Check(Beam(new MemberDesign { Role = MemberRole.Beam }, piece: false), new Forces(0, new DesignCombination("ELU", true)));
        Assert.All(alone, r => Assert.True(r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization < expected));
    }

    [Fact]
    public void Compressao_usa_KL_da_peca()
    {
        var model = Beam(new MemberDesign { Role = MemberRole.Column });
        var r = new SteelMemberDesigner().Check(model, new Forces(-300, new DesignCombination("ELU", true)))[1];

        var w = W460.Properties;
        var nc = Nbr8800Compression.Resistance(
            new CompressionSection(w.Area, w.Ix, w.Iy, w.J, Codes(W460).Cw)
            {
                Elements = [new PlateElement("mesa", 0.152 / 2, 0.0108, PlateGroup.AL4, 4), new PlateElement("alma", Codes(W460).H, 0.0076, PlateGroup.AA2)],
            },
            new UnbracedLengths(L, L, L), A572).Resistance;
        Assert.Equal(300 / nc, r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 9);
        var slenderness = r.Checks.Single(c => c.Id == "nbr8800.esbeltez");
        Assert.Equal(L / Math.Sqrt(w.Iy / w.Area), slenderness.Trail.Value, 6);
    }

    [Fact]
    public void Flecha_usa_o_vao_da_peca()
    {
        var model = Beam(new MemberDesign { Role = MemberRole.Beam, Deflection = new() { Total = new(Ratio: 350) } });
        var forces = new Forces(0, new DesignCombination("ELU", true), new DesignCombination("ELS", false)) { Delta = 0.01 };

        var check = new SteelMemberDesigner().Check(model, forces)[0].Checks.Single(c => c.Id == "nbr8800.flecha.total");

        Assert.Equal(0.01 / (L / 350), check.Utilization, 9);
        Assert.Equal(L, check.Trail.Symbols.Single(s => s.Name == "L").Value, 9);
    }

    [Fact]
    public void Peca_recusada_volta_para_a_barra_sozinha_com_nota()
    {
        var model = Beam(new MemberDesign { Role = MemberRole.Beam }, kinkZ: 0.5);
        var r = new SteelMemberDesigner().Check(model, new Forces(0, new DesignCombination("ELU", true)))[0];

        Assert.Contains(r.Notes, n => n.Id == "PECA_RECUSADA");
        Assert.DoesNotContain(r.Notes, n => n.Id == "PECA");
        var sheet = CheckSheet.Build(model, r);
        Assert.Equal(model.GetMember(1).Length, sheet.Header.Buckling[0].Value!.Value, 9);
    }

    [Fact]
    public void Ficha_mostra_os_comprimentos_da_peca()
    {
        var model = Beam(new MemberDesign { Role = MemberRole.Beam });
        var r = new SteelMemberDesigner().Check(model, new Forces(0, new DesignCombination("ELU", true)))[0];

        var sheet = CheckSheet.Build(model, r);

        Assert.All(sheet.Header.Buckling.Take(4), b => Assert.Equal(L, b.Value!.Value, 9));
    }
}
