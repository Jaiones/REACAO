using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Varredura do contorno da cartela: pilar (contínuo ou acabando no nó, com viga), escora horizontal e diagonal da parede
/// em vários ângulos e perfis. Toda cartela soldada no apoio precisa de pelo menos 90 mm de solda (a cartela de uma
/// diagonal começa em 2·(largura/2) e a que recua começa em 100 mm); o erro de arredondamento do contorno deixava 4 mm.
/// </summary>
public class GussetSweepTests
{
    private static Section S(string d) => ProfileCatalogs.FindAll(d).First().ToCoreSection();

    public static TheoryData<string, string, string, bool> Cases()
    {
        var data = new TheoryData<string, string, string, bool>();
        foreach (var column in new[] { "W 200 x 15,0", "W 360 x 51,0", "W 610 x 101,0" })
            foreach (var brace in new[] { "L 50,80 x 4,76", "L 63,50 x 4,76", "Tubo 100 x 100 x 4,75" })
                foreach (var strut in new[] { "", "Tubo 100 x 100 x 4,75", "L 63,50 x 4,76" })
                    foreach (var top in new[] { false, true })
                        data.Add(column, brace, strut, top);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Cartela_sempre_tem_solda_no_apoio(string column, string brace, string strut, bool top)
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var problems = new List<string>();
        var welded = 0;
        foreach (var height in new[] { 1.0, 2.0, 3.0, 4.5, 6.0, 9.0, 15.0 })
        {
            var m = new StructuralModel();
            var node = m.AddNode(1, 0, 0, 6);
            m.AddMember(new Member(1, m.AddNode(2, 0, 0, 0), node, S(column), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
            if (top)
                m.AddMember(new Member(2, node, m.AddNode(3, 5, 0, 6.9), S("W 410 x 46,1"), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
            else
                m.AddMember(new Member(2, node, m.AddNode(3, 0, 0, 12), S(column), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
            if (strut.Length > 0)
                m.AddMember(new Member(3, node, m.AddNode(4, 0, 6, 6), S(strut), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
            // Diagonal de 6 m na horizontal, subindo ou descendo até o nó.
            var z = 6 - height < 0 ? 6 + height : 6 - height;
            m.AddMember(new Member(4, m.AddNode(5, 0, 6, z), node, S(brace), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
            foreach (var c in BracingTemplates.Generate(m, new ConnectionPreference(false, false)).Connections.OfType<GenericConnection>())
            {
                if (c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == c.SupportingMember && w.Part > 0) is not { } weld)
                    continue;
                welded++;
                if (weld.Weld.Length < 0.09)
                    problems.Add($"altura {height}: lig {c.Template} apoio {c.SupportingMember} solda {weld.Weld.Length * 1000:F0} mm");
            }
        }

        Assert.Empty(problems);
        Assert.True(welded > 0, "nenhuma cartela soldada no apoio");
    }

    /// <summary>Cobertura: viga contínua (ou acabando no nó, na cumeeira) com duas diagonais em ângulos de 10° a 80° em planta.</summary>
    [Theory]
    [InlineData("L 50,80 x 4,76", false)]
    [InlineData("L 50,80 x 4,76", true)]
    [InlineData("Tubo 100 x 100 x 4,75", false)]
    public void Cartela_da_cobertura_sempre_tem_solda_no_apoio(string brace, bool ends)
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var problems = new List<string>();
        var welded = 0;
        foreach (var degrees in new[] { 10.0, 20, 30, 45, 60, 70, 80 })
        {
            var m = new StructuralModel();
            var node = m.AddNode(1, 5, 0, 6.75);
            var rafter = S("W 410 x 46,1");
            m.AddMember(new Member(1, m.AddNode(2, 0, 0, 6), node, rafter, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
            if (!ends)
                m.AddMember(new Member(2, node, m.AddNode(3, 10, 0, 7.5), rafter, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
            var a = degrees * Math.PI / 180;
            m.AddMember(new Member(4, m.AddNode(5, 5 - 6 * Math.Cos(a), 6 * Math.Sin(a), 6.75 - 0.9 * Math.Cos(a)), node, S(brace), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
            m.AddMember(new Member(5, m.AddNode(6, 5 + 6 * Math.Cos(a), 6 * Math.Sin(a), 6.75 + 0.9 * Math.Cos(a)), node, S(brace), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
            foreach (var c in BracingTemplates.Generate(m, new ConnectionPreference(false, false)).Connections.OfType<GenericConnection>())
            {
                if (c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == c.SupportingMember && w.Part > 0) is not { } weld)
                    continue;
                welded++;
                if (weld.Weld.Length < 0.09)
                    problems.Add($"{degrees}°: lig {c.Template} apoio {c.SupportingMember} solda {weld.Weld.Length * 1000:F0} mm");
            }
        }

        Assert.Empty(problems);
        Assert.True(welded > 0, "nenhuma cartela soldada no apoio");
    }
}
