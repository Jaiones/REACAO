using Reacao.Catalogs.Materials;

namespace Reacao.Catalogs.Tests;

/// <summary>ASTM A500/A500M-23, Tabela 2 (Tensile Requirements): os mesmos mínimos para tubo circular e retangular.</summary>
public class SteelGradeA500Tests
{
    [Fact]
    public void Circular_e_retangular_tem_os_mesmos_minimos()
    {
        Assert.Equal((315e3, 400e3), (SteelGrades.A500GradeBRound.Fy, SteelGrades.A500GradeBRound.Fu));
        Assert.Equal((SteelGrades.A500GradeBRound.Fy, SteelGrades.A500GradeBRound.Fu), (SteelGrades.A500GradeBShaped.Fy, SteelGrades.A500GradeBShaped.Fu));
        Assert.Equal((345e3, 425e3), (SteelGrades.A500GradeCRound.Fy, SteelGrades.A500GradeCRound.Fu));
        Assert.Equal((SteelGrades.A500GradeCRound.Fy, SteelGrades.A500GradeCRound.Fu), (SteelGrades.A500GradeCShaped.Fy, SteelGrades.A500GradeCShaped.Fu));
    }
}
