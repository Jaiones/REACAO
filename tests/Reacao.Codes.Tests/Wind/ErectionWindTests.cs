using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Vento na montagem: galpão de dois pórticos (vão 12 m, pilares de 6 m, 6 m entre pórticos) ainda sem fechamento.
/// Conta de mão: o caso é o de barra isolada da Tabela 26 com o S3 do Grupo 5 da Tabela 4 da ABNT NBR 6123:2023 (0,83);
/// como q cresce com S3², a força é (0,83 / S3 do Grupo 3, 1,00)² = 0,6889 da força com o S3 da edificação pronta.
/// </summary>
public class ErectionWindTests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;
    private static readonly Material Steel = new("aço", 200e6, 0, 77e6);
    private static readonly Section Box = Section.Plane("caixa", 1e-3, 1e-5) with { Bounds = new SectionBounds(-0.05, 0.05, -0.1, 0.1) };

    private static List<Member> Shed(bool braced)
    {
        var list = new List<Member>();
        var id = 0;
        void Bar(double x0, double y0, double z0, double x1, double y1, double z1, MemberRole role = MemberRole.Generic) =>
            list.Add(new Member(++id, new Node(2 * id, x0, y0, z0), new Node(2 * id + 1, x1, y1, z1), Box, Steel)
                { Design = MemberDesign.Default with { Role = role } });
        foreach (var x in new[] { 0.0, 6 })
        {
            Bar(x, 0, 0, x, 0, 6, MemberRole.Column);
            Bar(x, 12, 0, x, 12, 6, MemberRole.Column);
            Bar(x, 0, 6, x, 12, 6, MemberRole.Beam);
        }
        Bar(0, 0, 6, 6, 0, 6, MemberRole.Beam);
        Bar(0, 12, 6, 6, 12, 6, MemberRole.Beam);
        if (braced)
        {
            // X na parede y = 0: diagonais no plano XZ, seguram o vento ao longo de X.
            Bar(0, 0, 0, 6, 0, 6, MemberRole.Tie);
            Bar(6, 0, 0, 0, 0, 6, MemberRole.Tie);
        }
        return list;
    }

    private static double Total(MemberWindCase c) => c.Case.UniformLoads.Sum(l => Math.Abs(l.Value) * l.Member.Length);

    [Fact]
    public void Erection_case_uses_the_construction_S3()
    {
        var bars = Shed(braced: false);
        var erection = ErectionWind.Cases(bars, Code, 30, 1, TerrainCategory.III, BuildingClass.A, [90]).Single();
        var finished = MemberWindLoads.IsolatedBars("V", bars, Code, MemberWindLoads.Pressure(Code, 30, 1, TerrainCategory.III, BuildingClass.A, 3), 90);
        Assert.Equal(0.83, Code.S3(ErectionWind.S3Group).Value, 9);
        Assert.Equal(1.00, Code.S3(3).Value, 9);
        Assert.Equal(0.6889 * Total(finished), Total(erection), 1e-6 * Total(finished));
        Assert.Equal("Vento montagem 90°", erection.Case.Name);
        Assert.Equal(LoadOccurrence.SpecialOrConstruction, erection.Case.Occurrence);   // só nas combinações de construção
    }

    [Fact]
    public void Direction_without_a_brace_in_the_wind_plane_warns()
    {
        var bare = ErectionWind.Cases(Shed(braced: false), Code, 30, 1, TerrainCategory.III, BuildingClass.A, [0, 90]);
        Assert.All(bare, c => Assert.Contains(c.Warnings, w => w.Contains("contraventamento provisório")));
        var braced = ErectionWind.Cases(Shed(braced: true), Code, 30, 1, TerrainCategory.III, BuildingClass.A, [0, 90]);
        Assert.DoesNotContain(braced[0].Warnings, w => w.Contains("contraventamento provisório"));   // X no plano XZ
        Assert.Contains(braced[1].Warnings, w => w.Contains("contraventamento provisório"));          // nada no plano YZ
    }
}
