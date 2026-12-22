using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Aisc;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using AngleSection = Reacao.Catalogs.Sections.AngleSection;
using SteelGrade = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Aisc;

/// <summary>
/// Flexão de cantoneira simples pela ANSI/AISC 360-22, F10 (F10.1 escoamento, F10.2 flambagem lateral com torção, F10.3
/// flambagem local da aba), com γ_a1 = 1,10 da NBR 8800. Conta à mão com propriedades fixas: A = 10 cm², r_z = 1 cm,
/// t = 6 mm, abas de 100 mm, W1 = 10 cm³, β_w = 0, f_y = 250 MPa, E = 200 GPa, L_b = 3 m, C_b = 1:
/// M_y = 2,5 kN·m; M_cr = 9·E·A·r_z·t/(8·L_b) = 4,5 kN·m; M_y/M_cr = 0,5556 e M_n = (1,92 − 1,17·√0,5556)·2,5 = 2,6197;
/// b/t = 16,67 entre 0,54·√(E/f_y) = 15,27 e 0,91·√(E/f_y) = 25,74: M_n = 2,5·(2,43 − 1,72·16,67·√(f_y/E)) = 3,5411.
/// </summary>
public class Aisc360SingleAngleTests
{
    private static readonly SteelGrade Steel = new(250e3, 400e3, 200e6, 77e6);

    private static readonly SingleAngleProperties Props = new(0.001, 0.01, 0.006, 0.1, 0.1, 1e-5, 5e-6, 0);

    [Fact]
    public void Flambagem_lateral_governa_o_eixo_maior()
    {
        var r = Aisc360SingleAngle.Major(Props, Steel, 3);

        var my = 2.5;
        var mcr = 4.5;
        Assert.Equal((1.92 - 1.17 * Math.Sqrt(my / mcr)) * my / 1.10, r.Resistance, 9);
        Assert.Equal("FLT", r.Governing);
        var leg = r.States.Single(s => s.Name == "FLA").Resistance;
        Assert.Equal(2.5 * (2.43 - 1.72 * (0.1 / 0.006) * Math.Sqrt(250e3 / 200e6)) / 1.10, leg, 9);
    }

    [Fact]
    public void Barra_curta_fica_no_limite_do_escoamento_ou_da_aba()
    {
        var r = Aisc360SingleAngle.Major(Props, Steel, 0);

        Assert.Equal("FLA", r.Governing);
        Assert.True(r.Resistance < 1.5 * 2.5 / 1.10);
        Assert.Equal("Escoamento", Aisc360SingleAngle.Minor(Props with { LongLeg = 0.05 }, Steel).Governing);
    }

    [Fact]
    public void Fachada_verifica_a_cantoneira_com_momento_nos_eixos_principais()
    {
        var (catalog, profile) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (Catalog: c, Profile: p)))
            .First(t => t.Profile.Shape == ProfileShape.Angle && t.Catalog.Family(t.Profile.Family).Fabrication == Fabrication.Rolled
                && t.Profile.Section is AngleSection { A: > 0.06 and < 0.08 } && t.Profile.Properties.W1 is not null);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 2, 0, 0);
        model.AddMember(new Member(1, a, b, profile.ToCoreSection(), SteelGrades.A36.ToCoreMaterial()));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, -10, 0, 0, 0, 0, 0), new(1, -10, 0, 0, 0, 0.2, 0), new(2, -10, 0, 0, 0, 0, 0)])));

        Assert.Contains(r.Checks, c => c.Id == "aisc360.flexao.maior");
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.interacao");
        Assert.Contains(r.Notes, n => n.Id == "CANTONEIRA_FLEXAO_AISC");
        Assert.DoesNotContain(r.Notes, n => n.Id == "CANTONEIRA_FLEXAO");
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }
}
