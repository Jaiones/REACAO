using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Tensão normal elástica nas barras (vista 3D das tensões). Fontes: σ = M/W na viga biapoiada (M = qL²/8; Hibbeler,
// Resistência dos Materiais, 7. ed., 2010, cap. 6) e flexão assimétrica pelos eixos principais (mesmo livro, 6.5).
public class MemberStressesTests
{
    [Fact]
    public void Simply_supported_W_beam_gives_M_over_W_at_midspan()
    {
        const double l = 6, q = 20;
        var p = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var w) ? w : throw new InvalidOperationException();
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, l, 0, 0);
        var beam = m.AddMember(new Member(1, a, b, p.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var load = new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q));
        m.AddLoadCase(load);
        var doc = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);

        var s = Assert.Single(MemberStresses.Of(m, set.States.First(x => x.Name == "q")));
        var expected = q * l * l / 8 / p.Properties.Wx;
        Assert.Equal(expected, s.Tension, expected * 1e-3);
        Assert.Equal(-expected, s.Compression, expected * 1e-3);
    }

    [Fact]
    public void Angle_bending_matches_the_principal_axes()
    {
        var angle = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(x => x.Properties.Ixy != 0 && x.Properties.Contour is not null);
        var section = angle.ToCoreSection();
        var g = MemberStresses.Geometry(section)!.Value;
        const double my = 1.0; // kN·m em torno de y local (= x do perfil em pé)

        var (t, c) = MemberStresses.At(section, g, 0, my, 0);

        // Pelos eixos principais: M_y decomposto em u e v; σ = −M_u·v/I1 + M_v·u/I2 nos pontos do contorno.
        var pr = angle.Properties;
        var th = pr.PrincipalAngle;
        var (mu, mv) = (my * Math.Cos(th), -my * Math.Sin(th));
        var sigmas = pr.Contour!.Loops.SelectMany(l => l.Points).Select(q =>
        {
            var u = q.X * Math.Cos(th) + q.Y * Math.Sin(th);
            var v = -q.X * Math.Sin(th) + q.Y * Math.Cos(th);
            return -mu * v / pr.I1 + mv * u / pr.I2;
        }).ToList();
        Assert.Equal(sigmas.Max(), t, Math.Abs(sigmas.Max()) * 1e-6 + 1e-9);
        Assert.Equal(sigmas.Min(), c, Math.Abs(sigmas.Min()) * 1e-6 + 1e-9);
        // M/W pelo eixo geométrico daria outro valor: a assimetria importa.
        Assert.NotEqual(my / pr.Wx, Math.Max(t, -c), 3);
    }
}
