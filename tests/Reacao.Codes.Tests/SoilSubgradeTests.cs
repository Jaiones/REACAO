using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests;

/// <summary>Estimativas do solo sob o radier e alívio da punção pela reação dele.</summary>
public sealed class SoilSubgradeTests
{
    // L. C. C. Pires, Determinação da capacidade de carga do solo (especialização, UFMG, 2023), anexo V, p. 36; 1,80 → 3,64 também na p. 22.
    [Theory]
    [InlineData(0.25, 0.65)]
    [InlineData(0.40, 1.04)]
    [InlineData(0.75, 1.75)]
    [InlineData(1.00, 2.20)]
    [InlineData(1.80, 3.64)]
    [InlineData(2.50, 5.00)]
    [InlineData(3.95, 7.90)]
    public void The_modulus_follows_the_table(double allowable, double modulus) =>
        Assert.Equal(modulus, SoilSubgrade.Modulus(allowable * 98.0665)!.Value / 9806.65, 0.005);

    [Theory]
    [InlineData(20)]
    [InlineData(400)]
    public void There_is_no_modulus_outside_the_table(double allowable) => Assert.Null(SoilSubgrade.Modulus(allowable));

    [Theory]
    // Mesma fonte, p. 22: N médio 9 → 1,8 kgf/cm².
    [InlineData(new[] { 8, 8, 11 }, 2, 9, 180)]
    [InlineData(new[] { 6, 6, 6, 30, 30, 30 }, 3, 6, 120)] // a camada fraca de cima manda
    [InlineData(new[] { 30, 30, 30, 6, 6, 6 }, 3, 18, 360)] // a de baixo entra pelo bulbo
    [InlineData(new[] { 40, 40, 40 }, 5, 40, 400)]
    public void The_boring_gives_the_allowable_pressure(int[] n, double width, double mean, double allowable)
    {
        var (got, pressure) = SoilSubgrade.FromSpt([.. n.Select(x => new SptReading(x, SoilType.SiltySand))], width)!.Value;
        Assert.Equal(mean, got, 1e-9);
        Assert.Equal(allowable, pressure, 1e-9);
    }

    [Fact]
    public void Soft_soil_or_a_short_boring_gives_nothing()
    {
        Assert.Null(SoilSubgrade.FromSpt([new(3, SoilType.Clay), new(4, SoilType.Clay), new(4, SoilType.Clay)], 2));
        Assert.Null(SoilSubgrade.FromSpt([new(12, SoilType.Sand), new(12, SoilType.Sand)], 2));
    }

    [Theory]
    [InlineData(20, 1.0)]  // pressão pequena: C' (2d) governa e a área inteira dele alivia
    [InlineData(200, 0.5)] // pressão grande: governa um contorno mais perto da face
    public void The_soil_relieves_the_punching_of_an_interior_column(double pressure, double at)
    {
        // Pilar de 40 × 40, d = 0,50 m, 1000 kN, sem momento: o alívio deixa em C' a maior (a/2d)·(F − p·A(a))/(u(a)·d).
        const double c = 0.4, d = 0.5, f = 1000;
        double U(double a) => 4 * c + 2 * Math.PI * a;
        double Left(double a) => (f - pressure * (c * c + 4 * c * a + Math.PI * a * a)) * a / U(a);
        var worst = Enumerable.Range(1, 1000).Max(i => Left(i / 1000.0));
        var relief = Punching.SoilRelief(c, c, d, f, 0, 0, pressure);
        Assert.Equal(f - worst * U(1), relief, 2.0);
        if (at == 1)
            Assert.Equal(pressure * (c * c + 4 * c + Math.PI), relief, 1e-6);
        else
            Assert.True(relief < 0.9 * pressure * (c * c + 4 * c + Math.PI));
        Assert.Equal(0, Punching.SoilRelief(c, c, d, f, 0, 0, 0));
    }
}
