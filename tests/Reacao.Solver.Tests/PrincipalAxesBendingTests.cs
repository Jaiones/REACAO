using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Barra de seção sem eixo de simetria (cantoneira, Z) com produto de inércia Iyz nos eixos locais: a flexão é nos eixos
/// principais. Flexão assimétrica (Boresi e Schmidt, Advanced Mechanics of Materials, 6ª ed., 7.1): com
/// J = [[Iz, Iyz], [Iyz, Iy]], a flecha (v, w) do balanço com força (Fy, Fz) na ponta é L³/(3E)·J⁻¹·F, e a da viga
/// biengastada com carga uniforme q é L⁴/(384E)·J⁻¹·q no meio, com os momentos de engastamento q·L²/12 só no plano da
/// carga. Barra ao longo de X: y local = Y e z local = Z.
/// </summary>
public sealed class PrincipalAxesBendingTests
{
    private const double E = 200e9;
    private const double L = 2.0;
    private static readonly Material Steel = new("aço", E, 0, 77e9);
    private static readonly Section Skew = new Section("L", 1e-3, 2e-7, 3e-7, 1e-9) { ProductOfInertia = 1.2e-7 };

    // J⁻¹·F, com J = [[Iz, Iyz], [Iyz, Iy]].
    private static (double V, double W) Solve(double fy, double fz)
    {
        var (iy, iz, iyz) = (Skew.InertiaY, Skew.InertiaZ, Skew.ProductOfInertia);
        var det = iz * iy - iyz * iyz;
        return ((iy * fy - iyz * fz) / det, (iz * fz - iyz * fy) / det);
    }

    private static StructuralModel Line(int pieces, bool fixedEnd)
    {
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, pieces + 1).Select(i => model.AddNode(i + 1, L * i / pieces, 0, 0)).ToList();
        for (var i = 0; i < pieces; i++)
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Skew, Steel));
        model.AddSupport(Support.Fixed(nodes[0]));
        if (fixedEnd)
            model.AddSupport(Support.Fixed(nodes[^1]));
        return model;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Cantilever_tip_load_deflects_along_the_principal_axes(int pieces)
    {
        foreach (var (fy, fz) in new[] { (0.0, -1000.0), (1000.0, 0.0) })
        {
            var model = Line(pieces, fixedEnd: false);
            var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(model.Nodes.Single(n => n.Id == pieces + 1), 0, fy, fz)));
            var r = LinearStaticAnalysis.Run(model, lc);
            var (v, w) = Solve(fy, fz);
            var tip = r.Displacement(pieces + 1);
            Assert.Equal(L * L * L / (3 * E) * v, tip.Uy, 1e-9);
            Assert.Equal(L * L * L / (3 * E) * w, tip.Uz, 1e-9);

            // No meio do balanço de um elemento: x²(3L − x)/6 = 0,3125 da flecha da ponta em L³/3.
            if (pieces == 1)
            {
                var mid = r.DeflectionAt(1, L / 2);
                Assert.Equal(0.3125 * L * L * L / (3 * E) * v, mid.Uy, 1e-9);
                Assert.Equal(0.3125 * L * L * L / (3 * E) * w, mid.Uz, 1e-9);
            }
        }
    }

    [Fact]
    public void Fixed_beam_uniform_load_keeps_the_end_moments_in_the_load_plane()
    {
        const double q = -2000;
        var model = Line(1, fixedEnd: true);
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(model.Members.Single(), LoadDirection.GlobalZ, q)));
        var r = LinearStaticAnalysis.Run(model, lc);
        var end = r.InternalForcesAt(1, 0);
        Assert.Equal(Math.Abs(q) * L * L / 12, Math.Abs(end.My), 1e-6);
        Assert.Equal(0, end.Mz, 1e-6);
        var (v, w) = Solve(0, q);
        var mid = r.DeflectionAt(1, L / 2);
        Assert.Equal(L * L * L * L / (384 * E) * v, mid.Uy, 1e-9);
        Assert.Equal(L * L * L * L / (384 * E) * w, mid.Uz, 1e-9);
    }

    [Fact]
    public void File_keeps_the_product_of_inertia_and_omits_it_when_zero()
    {
        var model = Line(1, fixedEnd: false);
        var json = Reacao.Core.IO.ModelFile.ToJson(model);
        Assert.Contains("\"productOfInertia\"", json);
        Assert.Equal(Skew.ProductOfInertia, Reacao.Core.IO.ModelFile.FromJson(json).Members.Single().Section.ProductOfInertia);
        var plain = new StructuralModel();
        plain.AddMember(new Member(1, plain.AddNode(1, 0, 0, 0), plain.AddNode(2, 1, 0, 0), Skew with { ProductOfInertia = 0 }, Steel));
        Assert.DoesNotContain("productOfInertia", Reacao.Core.IO.ModelFile.ToJson(plain));
    }
}
